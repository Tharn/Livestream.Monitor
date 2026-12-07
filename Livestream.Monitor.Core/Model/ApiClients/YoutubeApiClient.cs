using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using ExternalAPIs;
using ExternalAPIs.Youtube;
using ExternalAPIs.Youtube.Dto;
using ExternalAPIs.Youtube.Query;
using Livestream.Monitor.Core;
using Livestream.Monitor.Model.Monitoring;

namespace Livestream.Monitor.Model.ApiClients
{
    /// <remarks>
    /// Uses the Data API with the user's key. When <paramref name="usesWebPages"/> returns true, which it does without a key,
    /// YouTube's public pages and feeds are read instead.
    /// </remarks>
    public class YoutubeApiClient(
        IYoutubeReadonlyClient youtubeClient,
        ICacheHandler cacheHandler,
        IYoutubeWebClient webClient = null,
        Func<bool> usesWebPages = null,
        TimeProvider timeProvider = null) : IApiClient
    {
        public const string API_NAME = "youtube";

        // Keep the initial playlist request small to reduce startup delay.
        private const int QuickCheckCandidates = 5;
        // Older entries may still be live, but scanning more than one page can exceed the refresh timeout.
        private const int CompleteCheckCandidates = 50;
        // Channel pages are large, and many requests at once may get the visitor blocked.
        private const int MaxConcurrentPageChecks = 4;
        // The app refreshes more often than pages can safely be read, so refreshes in between repeat the last answer.
        private static readonly TimeSpan PageCheckInterval = TimeSpan.FromMinutes(10);

        private readonly IYoutubeReadonlyClient youtubeClient = youtubeClient ?? throw new ArgumentNullException(nameof(youtubeClient));
        private readonly ICacheHandler cacheHandler = cacheHandler ?? throw new ArgumentNullException(nameof(cacheHandler));
        private readonly HashSet<ChannelIdentifier> monitoredChannels = new();
        private readonly Dictionary<VodQuery, string> vodsPageTokenMap = new();
        private readonly Dictionary<string, KnownVideosLookup> knownVideosLookups = new();
        private readonly SemaphoreSlim pageChecks = new(MaxConcurrentPageChecks);
        private readonly ConcurrentDictionary<string, PageCheck> lastPageChecks = new();
        private readonly TimeProvider timeProvider = timeProvider ?? TimeProvider.System;

        private bool UsesWebPages => webClient != null && usesWebPages?.Invoke() == true;

        public string ApiName => API_NAME;

        public string BaseUrl => @"https://www.youtube.com/";

        public bool HasChatSupport => true;

        public bool HasVodViewerSupport => true;

        public bool HasTopStreamsSupport => false;

        public bool HasTopStreamGameFilterSupport => false;

        public bool HasTopStreamLanguageFilterSupport => false;

        public bool HasFollowedChannelsQuerySupport => false;

        public bool IsAuthorized => true;
        public bool CanAuthorizeWithoutUserInput => true;

        // A page check has no quicker form, and a second one would only download every page twice.
        public bool HasQuickQuerySupport => !UsesWebPages;

        public List<string> VodTypes { get; } = new();

        public Task Authorize(IUserDialogs screen) => Task.FromResult(true);

        public async Task<string> FindChannelIconUrl(ChannelIdentifier channel, CancellationToken cancellationToken)
        {
            if (UsesWebPages) return await webClient.GetChannelIconUrl(channel.ChannelId, cancellationToken);

            var channels = await youtubeClient.GetChannelDetailsFromIds([channel.ChannelId], cancellationToken);
            return channels?.Items?.FirstOrDefault()?.Snippet?.Thumbnails?.Default?.Url;
        }

        public Task<string> GetStreamUrl(LivestreamModel livestreamModel)
        {
            if (livestreamModel == null) throw new ArgumentNullException(nameof(livestreamModel));

            // Channels converted from old files have no handle.
            var channel = livestreamModel.ChannelIdentifier;
            var channelPath = channel.DisplayName?.StartsWith("@", StringComparison.Ordinal) == true ? channel.DisplayName : $"channel/{channel.ChannelId}";
            var streamUrl = livestreamModel.Live
                ? $"{BaseUrl}watch?v={livestreamModel.Id}"
                : $"{BaseUrl}{channelPath}";
            return Task.FromResult(streamUrl);
        }

        public Task<string> GetChatUrl(LivestreamModel livestreamModel)
        {
            if (livestreamModel == null) throw new ArgumentNullException(nameof(livestreamModel));

            // '&from_gaming=1' prevents the annoying popup message at the top of the chat window.
            // Chat can be disabled for a stream, so not every stream has it. Need to see if an api call provides that info.
            return Task.FromResult($"{BaseUrl}live_chat?v={livestreamModel.Id}&dark_theme=1&is_popout=1&from_gaming=1");
        }

        public async Task<List<LivestreamQueryResult>> AddChannel(ChannelIdentifier newChannel)
        {
            var channelId = UsesWebPages
                ? await webClient.GetChannelId(newChannel.ChannelId)
                : (await GetChannelIdByHandle(newChannel.ChannelId)).ChannelId;
            newChannel.DisplayName = newChannel.ChannelId.StartsWith("@") ? newChannel.ChannelId : $"@{newChannel.ChannelId}";
            newChannel.OverrideChannelId(channelId);
            monitoredChannels.Add(newChannel); // if we got this far it means it was a real channel

            // immediately query for livestreams
            var queryResults = await QueryChannels([newChannel], complete: true, forgetOtherChannels: false);
            return queryResults;
        }

        public void AddChannelWithoutQuerying(ChannelIdentifier newChannel)
        {
            monitoredChannels.Add(newChannel);
        }

        public Task RemoveChannel(ChannelIdentifier channelIdentifier)
        {
            monitoredChannels.Remove(channelIdentifier);
            lastPageChecks.TryRemove(channelIdentifier.ChannelId, out _);
            return Task.CompletedTask;
        }

        public Task<List<LivestreamQueryResult>> QueryChannels(CancellationToken cancellationToken)
        {
            return QueryChannels(monitoredChannels, complete: true, forgetOtherChannels: true, cancellationToken);
        }

        /// <summary>
        /// Checks known video IDs, or a few recent playlist entries if the channel has no cache entry.
        /// Channels with cached IDs need a complete check to discover newer livestreams.
        /// </summary>
        public Task<List<LivestreamQueryResult>> QueryChannelsQuickly(CancellationToken cancellationToken)
        {
            return QueryChannels(monitoredChannels, complete: false, forgetOtherChannels: false, cancellationToken);
        }

        public async Task<IReadOnlyCollection<VodDetails>> GetVods(VodQuery vodQuery)
        {
            ChannelsRoot channelsRoot;
            var channelIdentifier = monitoredChannels.FirstOrDefault(x =>
                x.ChannelId == vodQuery.StreamDisplayName || x.DisplayName.IsEqualTo(vodQuery.StreamDisplayName));
            if (UsesWebPages) return await GetFeedVods(vodQuery, channelIdentifier?.ChannelId);

            if (channelIdentifier != null)
            {
                channelsRoot = await youtubeClient.GetChannelDetailsFromIds([channelIdentifier.ChannelId]);
            }
            else
            {
                channelsRoot = await youtubeClient.GetChannelDetailsFromHandle(vodQuery.StreamDisplayName);
            }

            if (channelsRoot?.Items?.Count == 0) return Array.Empty<VodDetails>();

            var channel = channelsRoot!.Items![0];
            var uploadPlaylistId = channel.ContentDetails.RelatedPlaylists.Uploads;

            vodsPageTokenMap.TryGetValue(vodQuery, out var pageToken);
            var query = new PlaylistItemsQuery(uploadPlaylistId)
            {
                PageToken = pageToken,
                ItemsPerPage = vodQuery.Take,
            };
            var playlistItemsRoot = await youtubeClient.GetPlaylistItems(query);

            var nextPageKeyLookup = new VodQuery()
            {
                StreamDisplayName = vodQuery.StreamDisplayName,
                Skip = vodQuery.Skip + vodQuery.Take,
                Take = vodQuery.Take,
                VodTypes = vodQuery.VodTypes,
            };

            if (playlistItemsRoot.NextPageToken != null)
                vodsPageTokenMap[nextPageKeyLookup] = playlistItemsRoot.NextPageToken;

            var videoIds = playlistItemsRoot.Items.Select(x => x.ContentDetails.VideoId).ToArray();
            var videoDetails = await youtubeClient.GetVideosDetails(videoIds);

            var vods = videoDetails.Items.Select(x =>
            {
                var singleLineTitle = x.Snippet.Title.Replace("\r\n", " ").Replace('\n', ' ').TrimEnd();
                var duration = XmlConvert.ToTimeSpan(x.ContentDetails.Duration); // didn't wanna bother writing my own parser

                var vodDetails = new VodDetails()
                {
                    Url = "https://www.youtube.com/watch?v=" + x.Id,
                    Length = duration,
                    Views = x.Statistics.ViewCount,
                    Description = VodDetails.NormalizeDescription(x.Snippet.Description),
                    Title = singleLineTitle,
                    PreviewImage = x.Snippet.Thumbnails.High.Url,
                    IsUpcoming = x.Snippet.LiveBroadcastContent == "upcoming",
                    ApiClient = this,
                };

                if (x.Snippet.PublishedAt != null)
                    vodDetails.RecordedAt = x.Snippet.PublishedAt.Value;

                return vodDetails;
            }).ToList();

            return vods;
        }

        public Task<TopStreamsResponse> GetTopStreams(TopStreamQuery topStreamQuery)
        {
            throw new NotImplementedException();
        }

        public Task<List<KnownGame>> GetKnownGameNames(string filterGameName)
        {
            throw new NotImplementedException();
        }

        public Task<List<LivestreamQueryResult>> GetFollowedChannels(string userName)
        {
            throw new NotImplementedException();
        }

        public Task<InitializeApiClientResult> Initialize(CancellationToken cancellationToken = default) =>
            Task.FromResult(new InitializeApiClientResult());

        private async Task<ChannelIdentifier> GetChannelIdByHandle(string handle, CancellationToken cancellationToken = default)
        {
            if (handle == null) throw new ArgumentNullException(nameof(handle));

            var channelsRoot = await youtubeClient.GetChannelDetailsFromHandle(handle, cancellationToken);

            var channelDetails = channelsRoot.Items[0];
            return new ChannelIdentifier(this, channelDetails.Id);
        }

        private async Task<List<LivestreamQueryResult>> QueryChannels(
            IReadOnlyCollection<ChannelIdentifier> identifiers,
            bool complete,
            bool forgetOtherChannels,
            CancellationToken cancellationToken = default)
        {
            if (UsesWebPages) return await CheckLivePages(identifiers, cancellationToken);

            var knownVideoIds = cacheHandler.Cache.YouTubeLivestreamVideoIds;
            var tasks = identifiers.Select(async channelIdentifier =>
            {
                var queryResults = new List<LivestreamQueryResult>();
                List<string> playlistVideoIds = null;

                try
                {
                    // Ignore cache entries that exceed the video lookup limit.
                    var checkedBefore = knownVideoIds.TryGetValue(channelIdentifier.ChannelId, out var known) &&
                                        known.Count <= CompleteCheckCandidates;
                    if (!checkedBefore) known = [];

                    // A quick check skips the playlist for channels with a cache entry and looks up only the IDs in it, so a livestream
                    // whose video was not on the playlist at the last complete check is not found until the next complete check.
                    var candidates = complete ? CompleteCheckCandidates : checkedBefore ? 0 : QuickCheckCandidates;
                    var videos = await GetLivestreamVideos(channelIdentifier.ChannelId, candidates, known, cancellationToken);
                    playlistVideoIds = videos.PlaylistVideoIds;

                    // Complete checks report only broadcasts on the playlist page they read.
                    // Quick checks read too little of the playlist to rule out known videos.
                    var liveVideos = complete ? videos.LiveVideos.Where(x => playlistVideoIds.Contains(x.Id)).ToList() : videos.LiveVideos;
                    var livestreamModels = MapLivestreamModels(channelIdentifier, liveVideos);

                    // Keep an offline placeholder when the playlist contains no active broadcasts.
                    if (livestreamModels.Count == 0)
                    {
                        queryResults.Add(OfflineResult(channelIdentifier));
                        return new ChannelCheck(channelIdentifier.ChannelId, queryResults, playlistVideoIds);
                    }

                    queryResults.AddRange(livestreamModels.Select(x => new LivestreamQueryResult(channelIdentifier)
                    {
                        LivestreamModel = x,
                    }));
                }
                catch (Exception ex)
                {
                    queryResults.Add(new LivestreamQueryResult(channelIdentifier)
                    {
                        FailedQueryException = new FailedQueryException(channelIdentifier, ex)
                    });
                }

                return new ChannelCheck(channelIdentifier.ChannelId, queryResults, playlistVideoIds);
            });
            var checks = await Task.WhenAll(tasks);

            if (complete) cacheHandler.Update(KeepPlaylistEntries);

            return checks.SelectMany(x => x.QueryResults).ToList();

            // Keep the previous IDs for channels whose check failed.
            Cache KeepPlaylistEntries(Cache cache)
            {
                var previous = cache.YouTubeLivestreamVideoIds;
                var checkedChannelIds = checks.Select(x => x.ChannelId).ToHashSet();
                var updated = new Dictionary<string, IReadOnlyList<string>>();

                // Don't remove IDs replaced by a concurrent check, e.g. while adding a channel.
                foreach (var (channelId, ids) in previous)
                {
                    var forget = forgetOtherChannels &&
                                 !checkedChannelIds.Contains(channelId) &&
                                 knownVideoIds.TryGetValue(channelId, out var idsAtStart) &&
                                 ReferenceEquals(idsAtStart, ids);
                    if (!forget) updated[channelId] = ids;
                }

                foreach (var check in checks)
                    if (check.PlaylistVideoIds != null)
                        updated[check.ChannelId] = check.PlaylistVideoIds;

                // Publish new list instances for individual channel checks, even when the IDs haven't changed.
                // This stops a concurrent full check from removing them as stale entries.
                var unchanged = forgetOtherChannels &&
                                updated.Count == previous.Count &&
                                updated.All(x => previous.TryGetValue(x.Key, out var ids) && ids.SequenceEqual(x.Value));

                return unchanged ? cache : cache with { YouTubeLivestreamVideoIds = updated };
            }
        }

        private static LivestreamQueryResult OfflineResult(ChannelIdentifier channelIdentifier)
        {
            var name = channelIdentifier.DisplayName ?? channelIdentifier.ChannelId;
            return new LivestreamQueryResult(channelIdentifier)
            {
                LivestreamModel = new LivestreamModel(name, channelIdentifier)
                {
                    DisplayName = name,
                    Description = "[Offline youtube stream]",
                    IsChatDisabled = true,
                },
            };
        }

        private async Task<List<LivestreamQueryResult>> CheckLivePages(
            IReadOnlyCollection<ChannelIdentifier> identifiers,
            CancellationToken cancellationToken)
        {
            // Copy first, because channels can be added or removed while checks wait their turn.
            var results = await Task.WhenAll(identifiers.ToList().Select(async channelIdentifier =>
            {
                try
                {
                    var check = await CheckLivePage(channelIdentifier.ChannelId, cancellationToken);
                    check.Failure?.Throw();
                    // A new model each time, because the caller keeps and changes the ones it is given.
                    return check.Livestream == null ? OfflineResult(channelIdentifier) : LiveResult(channelIdentifier, check.Livestream);
                }
                catch (Exception ex)
                {
                    return new LivestreamQueryResult(channelIdentifier)
                    {
                        FailedQueryException = new FailedQueryException(channelIdentifier, ex)
                    };
                }
            }));

            return results.ToList();
        }

        private async Task<PageCheck> CheckLivePage(string channelId, CancellationToken cancellationToken)
        {
            if (lastPageChecks.TryGetValue(channelId, out var last) &&
                timeProvider.GetElapsedTime(last.StartedAt) < PageCheckInterval)
                return last;

            await pageChecks.WaitAsync(cancellationToken);
            try
            {
                var startedAt = timeProvider.GetTimestamp();
                PageCheck check;
                try
                {
                    check = new PageCheck(startedAt, await webClient.GetLivestream(channelId, cancellationToken), null);
                }
                // YouTube's refusals wait for the next interval too. Timeouts and lost connections are retried at the next refresh.
                catch (HttpRequestException ex) when (ex.InnerException is not (WebException or IOException))
                {
                    check = new PageCheck(startedAt, null, ExceptionDispatchInfo.Capture(ex));
                }

                lastPageChecks[channelId] = check;
                return check;
            }
            finally
            {
                pageChecks.Release();
            }
        }

        private sealed record PageCheck(long StartedAt, YoutubeWebLivestream Livestream, ExceptionDispatchInfo Failure);

        private static LivestreamQueryResult LiveResult(ChannelIdentifier channelIdentifier, YoutubeWebLivestream livestream) =>
            new(channelIdentifier)
            {
                LivestreamModel = new LivestreamModel(livestream.VideoId, channelIdentifier)
                {
                    Live = true,
                    // A model rejects an empty name.
                    DisplayName = string.IsNullOrWhiteSpace(livestream.ChannelTitle)
                        ? channelIdentifier.DisplayName ?? channelIdentifier.ChannelId
                        : livestream.ChannelTitle,
                    Description = livestream.Title?.Trim(),
                    Viewers = livestream.Viewers,
                    StartTime = livestream.StartTime,
                    ThumbnailUrls = new ThumbnailUrls()
                    {
                        Small = livestream.SmallThumbnailUrl,
                        Medium = livestream.MediumThumbnailUrl,
                        Large = livestream.LargeThumbnailUrl,
                    },
                },
            };

        // The feed has no durations and no further pages.
        private async Task<IReadOnlyCollection<VodDetails>> GetFeedVods(VodQuery vodQuery, string channelId)
        {
            channelId ??= await webClient.GetChannelId(vodQuery.StreamDisplayName);
            var videos = await webClient.GetFeedVideos(channelId);

            return videos.Skip(vodQuery.Skip).Take(vodQuery.Take).Select(x =>
            {
                var vodDetails = new VodDetails()
                {
                    Url = "https://www.youtube.com/watch?v=" + x.VideoId,
                    Views = x.Views,
                    Description = VodDetails.NormalizeDescription(x.Description ?? ""),
                    Title = (x.Title ?? "").Replace("\r\n", " ").Replace('\n', ' ').TrimEnd(),
                    PreviewImage = x.ThumbnailUrl,
                    ApiClient = this,
                };

                if (x.PublishedAt != null)
                    vodDetails.RecordedAt = x.PublishedAt.Value;

                return vodDetails;
            }).ToList();
        }

        /// <param name="PlaylistVideoIds"> Null when the check failed. </param>
        private sealed record ChannelCheck(string ChannelId, List<LivestreamQueryResult> QueryResults, List<string> PlaylistVideoIds);

        /// <param name="LiveVideos"> Live videos from both the playlist and known IDs. </param>
        /// <param name="PlaylistVideoIds"> IDs from the playlist only, newest first. </param>
        private sealed record LivestreamVideos(List<Video> LiveVideos, List<string> PlaylistVideoIds);

        private sealed record KnownVideosLookup(IReadOnlyList<string> VideoIds, Lazy<Task<List<Video>>> LiveVideos)
        {
            public bool IsCompleted => LiveVideos.IsValueCreated && LiveVideos.Value.IsCompleted;
        }

        /// <summary>
        /// Finds live broadcasts among recent playlist entries and known video IDs.
        /// <paramref name="candidates"/> is the number of playlist entries to read; zero skips the playlist request.
        /// <paramref name="knownVideoIds"/> contains up to 50 video IDs to check alongside the playlist.
        /// </summary>
        private async Task<LivestreamVideos> GetLivestreamVideos(
            string channelId,
            int candidates,
            IReadOnlyList<string> knownVideoIds,
            CancellationToken cancellationToken)
        {
            const int MaxAttempts = 3;
            const int RetryDelayMilliseconds = 2000;
            LivestreamVideos videos = null;
            var retryCount = 0;

            while (retryCount < MaxAttempts && videos == null)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    videos = await ReadLivestreamVideos();
                }
                catch (HttpRequestWithStatusException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    await Task.Delay(RetryDelayMilliseconds, cancellationToken);
                }
                catch (HttpRequestWithStatusException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
                {
                    // Channels with no livestream playlist are offline.
                    return new LivestreamVideos([], []);
                }

                retryCount++;
            }

            if (videos == null)
                throw new HttpRequestWithStatusException(HttpStatusCode.ServiceUnavailable, "YouTube remained unavailable after retries.");

            return videos;

            async Task<LivestreamVideos> ReadLivestreamVideos()
            {
                // Start the known-video lookup without waiting for the playlist.
                var knownLookup = LookUpKnownVideos(channelId, knownVideoIds, cancellationToken);
                if (candidates == 0) return new LivestreamVideos([.. await knownLookup], []);

                var playlistRequest = youtubeClient.GetLivestreamPlaylistVideoIds(channelId, candidates, cancellationToken);
                await Task.WhenAll(knownLookup, playlistRequest);

                // Copy before adding videos; another check may be using the same result list.
                List<Video> liveVideos = [.. await knownLookup];
                var playlistVideoIds = await playlistRequest;
                var unknownVideoIds = playlistVideoIds.Except(knownVideoIds).ToList();
                if (unknownVideoIds.Count > 0) liveVideos.AddRange(await youtubeClient.GetLiveVideos(unknownVideoIds, cancellationToken));

                return new LivestreamVideos(liveVideos, playlistVideoIds);
            }
        }

        /// <summary>
        /// Shares one in-flight lookup between callers that pass the same list instance of known IDs.
        /// The first caller's token cancels the request; each caller's token cancels its own wait.
        /// </summary>
        private Task<List<Video>> LookUpKnownVideos(string channelId, IReadOnlyList<string> knownVideoIds, CancellationToken cancellationToken)
        {
            if (knownVideoIds.Count == 0) return Task.FromResult(new List<Video>());

            // Lazy starts the shared request once, outside the lock.
            // The async wrapper turns synchronous failures into faulted tasks so later checks can replace the failed lookup.
            KnownVideosLookup lookup;
            lock (knownVideosLookups)
            {
                var shared = knownVideosLookups.TryGetValue(channelId, out lookup) &&
                             ReferenceEquals(lookup.VideoIds, knownVideoIds) &&
                             !lookup.IsCompleted;
                if (!shared)
                {
                    var liveVideos = new Lazy<Task<List<Video>>>(async () => await youtubeClient.GetLiveVideos(knownVideoIds, cancellationToken));
                    lookup = new KnownVideosLookup(knownVideoIds, liveVideos);
                    knownVideosLookups[channelId] = lookup;
                }
            }

            return lookup.LiveVideos.Value.WaitAsync(cancellationToken);
        }

        private List<LivestreamModel> MapLivestreamModels(ChannelIdentifier channelIdentifier, List<Video> videos)
        {
            var livestreamModels = new List<LivestreamModel>();
            if (videos == null) return livestreamModels;

            foreach (var videoDetails in videos)
            {
                if (videoDetails.LiveStreamingDetails?.ActualStartTime == null) continue;

                var snippet = videoDetails.Snippet;
                if (snippet == null) continue;

                var livestreamModel = new LivestreamModel(videoDetails.Id, channelIdentifier)
                {
                    Live = snippet.LiveBroadcastContent == "live",
                    IsChatDisabled = videoDetails.LiveStreamingDetails.ActiveLiveChatId == null,
                };
                if (!livestreamModel.Live) continue;

                livestreamModel.DisplayName = snippet.ChannelTitle;
                livestreamModel.Description = snippet.Title?.Trim();
                livestreamModel.ThumbnailUrls = new ThumbnailUrls()
                {
                    Small = snippet.Thumbnails?.Default?.Url,
                    Medium = snippet.Thumbnails?.Standard?.Url,
                    Large = snippet.Thumbnails?.Maxres?.Url,
                };

                livestreamModel.Viewers = videoDetails.LiveStreamingDetails.ConcurrentViewers;
                livestreamModel.StartTime = videoDetails.LiveStreamingDetails.ActualStartTime;
                livestreamModels.Add(livestreamModel);
            }

            return livestreamModels;
        }
    }
}
