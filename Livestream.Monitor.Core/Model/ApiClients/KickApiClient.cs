using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using ExternalAPIs;
using ExternalAPIs.Kick;
using ExternalAPIs.Kick.Dto;
using ExternalAPIs.Kick.Query;
using KickLivestream = ExternalAPIs.Kick.Dto.Livestream;
using Livestream.Monitor.Core;
using Livestream.Monitor.Model.Monitoring;

namespace Livestream.Monitor.Model.ApiClients;

public class KickApiClient : IApiClient
{
    public const string API_NAME = "kick";

    private const string BaseUrl = @"https://www.kick.com/";

    private readonly IKickReadonlyClient client;
    private readonly ICacheHandler cacheHandler;
    private readonly Func<Task<AuthResponse>> requestAccessToken;
    private readonly HashSet<ChannelIdentifier> monitoredChannels = [];

    /// <summary>
    /// Top Streams lists at most this many streams. The viewer count sort exists only in the version 1 livestreams
    /// endpoint, which returns at most 100 per request and has no working page parameter, so each page asks for
    /// all streams up to its end and shows its own slice.
    /// </summary>
    internal const int MaxTopStreams = RequestConstants.MaxRequestLimit;

    /// <summary> How many version 2 pages (1000 streams each) the fallback reads before sorting by viewers. </summary>
    internal const int MaxFallbackPages = 5;

    private const int CategorySearchLimit = 25;

    // Category names to IDs, learned from livestream responses and category searches.
    private readonly Dictionary<string, Category> knownCategories = new(StringComparer.OrdinalIgnoreCase);
    private readonly object knownCategoriesLock = new();

    public KickApiClient(IKickReadonlyClient client, ICacheHandler cacheHandler)
        : this(client, cacheHandler, RequestAccessToken)
    {
    }

    internal KickApiClient(IKickReadonlyClient client, ICacheHandler cacheHandler, Func<Task<AuthResponse>> requestAccessToken)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.cacheHandler = cacheHandler ?? throw new ArgumentNullException(nameof(cacheHandler));
        this.requestAccessToken = requestAccessToken ?? throw new ArgumentNullException(nameof(requestAccessToken));
    }

    public string ApiName => "kick";
    public bool HasChatSupport => true;
    public bool HasVodViewerSupport => false;
    public bool HasTopStreamsSupport => true;
    public bool HasTopStreamGameFilterSupport => true;

    public bool HasTopStreamLanguageFilterSupport => true;
    public bool HasFollowedChannelsQuerySupport => false;
    public bool IsAuthorized { get; private set; }
    public bool CanAuthorizeWithoutUserInput => true;
    public bool HasQuickQuerySupport => false;
    public List<string> VodTypes { get; } = [];

    public async Task Authorize(IUserDialogs screen)
    {
        /*
https://docs.kick.com/getting-started/generating-tokens-oauth2-flow#authorization-endpoint

GET
https://id.kick.com/oauth/authorize?
    response_type=code&
    client_id=<your_client_id>&
    redirect_uri=<https://yourapp.com/callback>&
    scope=<scopes>&
    code_challenge=<code_challenge>&
    code_challenge_method=S256&
    state=<random_value>

NOTE: code_challenge is a base64 encoded SHA256 hash of a 43-128 character string (allows A-Z, a-z, 0-9, "-._~")

    returns
    https://yourapp.com/callback?code=<code>&state=random-state
---

https://docs.kick.com/getting-started/generating-tokens-oauth2-flow#token-endpoint

POST
https://id.kick.com/oauth/token

Headers:
Content-Type: application/x-www-form-urlencoded

Body:
{
    grant_type=authorization_code
    client_id=<client_id>
    client_secret=<client_secret>
    redirect_uri=<redirect_uri>
    code_verifier=<code_verifier>
    code=<CODE>
}

ISSUE: this currently requires client secret so it's basically pointless for us to do
the only advantage would be if we could get the user's followed channels but there's no such api for that that atm
so we might as well just do machine-to-machine auth
         */

        if (IsAuthorized) return;

        // Reuse the saved token until shortly before it expires.
        var renewalMargin = TimeSpan.FromDays(1);
        var saved = cacheHandler.Cache.KickAppAccessToken;
        if (!string.IsNullOrWhiteSpace(saved?.Token) && saved.ExpiresAt > DateTimeOffset.UtcNow + renewalMargin)
        {
            client.SetAccessToken(saved.Token);
            IsAuthorized = true;
            return;
        }

        await RenewAccessToken();
    }

    private async Task RenewAccessToken()
    {
        var authResponse = await requestAccessToken();
        if (string.IsNullOrWhiteSpace(authResponse?.AccessToken)) throw new InvalidDataException("Kick returned no app access token.");

        client.SetAccessToken(authResponse.AccessToken);
        IsAuthorized = true;

        var token = new KickAppAccessToken(authResponse.AccessToken, DateTimeOffset.UtcNow.AddSeconds(authResponse.ExpiresIn));
        cacheHandler.Update(cache => cache with { KickAppAccessToken = token });
    }

    private static async Task<AuthResponse> RequestAccessToken()
    {
        var requestUri = "https://id.kick.com/oauth/token";
        byte[] data = Convert.FromBase64String("N2MzNDQyMWYzNTc2N2M5OWM3YzEyMjdlY2NjODRiYzgyNmYwYWNhNjBkMzkyNDFhZTYxZmJhZjIwYjMwNjdiNg==");
        string decodedString = Encoding.UTF8.GetString(data);
        var formData = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            { "grant_type", "client_credentials" },
            { "client_id", RequestConstants.ClientIdHeaderValue },
            { "client_secret", decodedString },
        });

        using var httpClient = HttpClientExtensions.CreateCompressionHttpClient();
        var response = await httpClient.PostAsync(requestUri, formData);
        response.EnsureSuccessStatusCode();
        string content = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<AuthResponse>(content, JsonDefaults.Options);
    }

    // A token can be revoked before expiry, so renew it and retry once on 401.
    private async Task<T> WithTokenRenewal<T>(Func<Task<T>> request)
    {
        try
        {
            return await request();
        }
        catch (HttpRequestWithStatusException e) when (e.StatusCode == HttpStatusCode.Unauthorized)
        {
            await RenewAccessToken();
            return await request();
        }
    }

    public Task<string> FindChannelIconUrl(ChannelIdentifier channel, CancellationToken cancellationToken)
    {
        if (!long.TryParse(channel.ChannelId, out var userId)) return Task.FromResult<string>(null);

        return WithTokenRenewal(() => client.FindProfilePictureUrl(userId, cancellationToken));
    }

    public Task<string> GetStreamUrl(LivestreamModel livestreamModel) =>
        Task.FromResult($"{BaseUrl}{livestreamModel.ChannelIdentifier.DisplayName}");

    public Task<string> GetChatUrl(LivestreamModel livestreamModel)
        => Task.FromResult($"{BaseUrl}popout/{livestreamModel.ChannelIdentifier.DisplayName}/chat");

    public async Task<List<LivestreamQueryResult>> AddChannel(ChannelIdentifier newChannel)
    {
        var query = new GetChannelsQuery();
        if (newChannel.DisplayName == null)
            query.Slugs = [newChannel.ChannelId];
        else
            query.BroadcasterUserIds = [newChannel.ChannelId.ToInt()];

        var channelRoot = await WithTokenRenewal(() => client.GetChannels(query));

        var channel = channelRoot.Data[0];
        newChannel.OverrideChannelId(channel.BroadcasterUserId.ToString());
        newChannel.DisplayName = channel.Slug;
        monitoredChannels.Add(newChannel);

        var queryResult = MapToLivestreamQueryResult(channel, this);
        return [queryResult];
    }

    public void AddChannelWithoutQuerying(ChannelIdentifier newChannel)
    {
        monitoredChannels.Add(newChannel);
    }

    public Task RemoveChannel(ChannelIdentifier channelIdentifier)
    {
        monitoredChannels.Remove(channelIdentifier);
        return Task.CompletedTask;
    }

    public Task<List<LivestreamQueryResult>> QueryChannels(CancellationToken cancellationToken) =>
        QueryChannels(monitoredChannels, cancellationToken);

    public Task<List<LivestreamQueryResult>> QueryChannelsQuickly(CancellationToken cancellationToken) => QueryChannels(cancellationToken);

    public Task<IReadOnlyCollection<VodDetails>> GetVods(VodQuery vodQuery) =>
        throw new NotImplementedException();

    public async Task<TopStreamsResponse> GetTopStreams(TopStreamQuery topStreamQuery)
    {
        if (!IsAuthorized) return new TopStreamsResponse();

        var skip = Math.Max(0, topStreamQuery.Skip);
        var take = Math.Max(1, topStreamQuery.Take);
        if (skip >= MaxTopStreams) return new TopStreamsResponse();

        int? categoryId = null;
        if (!string.IsNullOrWhiteSpace(topStreamQuery.GameName))
        {
            categoryId = await FindCategoryId(topStreamQuery.GameName);
            // An unknown game has no streams, rather than showing streams of every game under its name.
            if (categoryId == null) return new TopStreamsResponse();
        }

        var language = string.IsNullOrWhiteSpace(topStreamQuery.Language) ? null : topStreamQuery.Language;
        var wanted = Math.Min(skip + take, MaxTopStreams);

        var streams = await GetStreamsByViewers(categoryId, language, wanted);

        return new TopStreamsResponse()
        {
            LivestreamModels = streams.Skip(skip).Take(take).ToList(),
            HasNextPage = streams.Count >= wanted && skip + take < MaxTopStreams,
        };
    }

    /// <summary>
    /// The first <paramref name="wanted"/> live streams, most viewers first. Uses the version 1 endpoint, which Kick
    /// has deprecated; when it fails or returns nothing, reads version 2 and sorts by viewers here instead.
    /// </summary>
    private async Task<List<LivestreamModel>> GetStreamsByViewers(int? categoryId, string language, int wanted)
    {
        try
        {
            var query = new GetLivestreamsQuery()
            {
                Sort = LivestreamsSort.ViewerCount,
                Limit = wanted,
                CategoryId = categoryId,
                Language = language,
            };
            var livestreamsRoot = await WithTokenRenewal(() => client.GetLivestreams(query));
            var livestreams = livestreamsRoot?.Data ?? [];
            if (livestreams.Count > 0)
            {
                RememberCategories(livestreams.Select(x => x.Category));
                return livestreams.OrderByDescending(x => x.ViewerCount).Select(x => MapToLivestreamModel(x)).ToList();
            }
        }
        catch (HttpRequestWithStatusException)
        {
            // Version 1 is deprecated and fails for some categories; version 2 below takes over.
        }

        var fallback = await GetLivestreamsV2(categoryId, language);
        return fallback.OrderByDescending(x => x.ViewerCount).Take(wanted).Select(x => MapToLivestreamModel(x)).ToList();
    }

    // Version 2 lists streams oldest first without a viewer sort, so read several pages and let the caller sort.
    // Without a game filter this samples the oldest streams on Kick, so the result only approximates the top streams.
    private async Task<List<LivestreamV2>> GetLivestreamsV2(int? categoryId, string language)
    {
        var livestreams = new List<LivestreamV2>();
        string cursor = null;
        for (var page = 0; page < MaxFallbackPages; page++)
        {
            var query = new GetLivestreamsV2Query()
            {
                CategoryId = categoryId,
                Language = language,
                Cursor = cursor,
            };
            var root = await WithTokenRenewal(() => client.GetLivestreamsV2(query));
            var data = root?.Data ?? [];
            livestreams.AddRange(data);

            cursor = root?.Pagination?.NextCursor;
            if (data.Count == 0 || string.IsNullOrEmpty(cursor)) break;
        }

        RememberCategories(livestreams.Select(x => x.Category));
        return livestreams;
    }

    public async Task<List<KnownGame>> GetKnownGameNames(string filterGameName)
    {
        if (!IsAuthorized) await Authorize(screen: null);

        if (string.IsNullOrWhiteSpace(filterGameName)) return await GetTopCategories();

        var filter = filterGameName.Trim();
        var games = new List<KnownGame>();
        try
        {
            var categories = await SearchCategories(filter);
            games.AddRange(categories.Select(MapToKnownGame));
        }
        catch (HttpRequestWithStatusException)
        {
            // The categories already seen in stream lists still give suggestions.
        }

        List<Category> seen;
        lock (knownCategoriesLock)
        {
            seen = knownCategories.Values
                .Where(x => x.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var names = new HashSet<string>(games.Select(x => x.GameName), StringComparer.OrdinalIgnoreCase);
        games.AddRange(seen.Where(x => names.Add(x.Name)).Select(MapToKnownGame));
        return games;
    }

    // The categories of the current top streams, ordered by their combined viewers.
    private async Task<List<KnownGame>> GetTopCategories()
    {
        var streams = await GetStreamsByViewers(categoryId: null, language: null, MaxTopStreams);
        var topGames = streams
            .Where(x => !string.IsNullOrWhiteSpace(x.Game))
            .GroupBy(x => x.Game, StringComparer.OrdinalIgnoreCase)
            .Select(group => new KnownGame()
            {
                GameName = group.First().Game,
                TotalViewers = (int)Math.Min(group.Sum(x => x.Viewers), int.MaxValue),
            })
            .OrderByDescending(x => x.TotalViewers)
            .ToList();

        if (topGames.Count > 0) return topGames;

        return (await SearchCategories(null)).Select(MapToKnownGame).ToList();
    }

    private async Task<int?> FindCategoryId(string gameName)
    {
        var name = gameName.Trim();
        lock (knownCategoriesLock)
        {
            if (knownCategories.TryGetValue(name, out var known)) return known.Id;
        }

        var categories = await SearchCategories(name);
        return categories.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private async Task<List<Category>> SearchCategories(string name)
    {
        var root = await WithTokenRenewal(() => client.SearchCategories(name, CategorySearchLimit));
        var categories = (root?.Data ?? []).Where(x => x != null && x.Id > 0 && !string.IsNullOrWhiteSpace(x.Name)).ToList();
        RememberCategories(categories);
        return categories;
    }

    private void RememberCategories(IEnumerable<Category> categories)
    {
        lock (knownCategoriesLock)
        {
            foreach (var category in categories)
            {
                if (category == null || category.Id <= 0 || string.IsNullOrWhiteSpace(category.Name)) continue;

                knownCategories[category.Name.Trim()] = category;
            }
        }
    }

    private static KnownGame MapToKnownGame(Category category) => new()
    {
        GameName = category.Name,
        ThumbnailUrls = new ThumbnailUrls()
        {
            Large = category.Thumbnail,
            Medium = category.Thumbnail,
            Small = category.Thumbnail,
        },
    };

    private LivestreamModel MapToLivestreamModel(KickLivestream livestream)
    {
        var broadcasterUserId = livestream.BroadcasterUserId.ToString(CultureInfo.InvariantCulture);
        return CreateTopStreamModel(
            broadcasterUserId,
            livestream.Slug,
            livestream.StreamTitle,
            livestream.Category,
            livestream.ViewerCount,
            livestream.StartedAt,
            livestream.Language,
            livestream.Thumbnail);
    }

    private LivestreamModel MapToLivestreamModel(LivestreamV2 livestream)
    {
        var broadcasterUserId = (livestream.BroadcasterUser?.Id ?? 0).ToString(CultureInfo.InvariantCulture);
        return CreateTopStreamModel(
            broadcasterUserId,
            livestream.Channel?.Slug ?? livestream.BroadcasterUser?.Username?.ToLowerInvariant(),
            livestream.Title,
            livestream.Category,
            livestream.ViewerCount,
            livestream.StartedAt,
            livestream.LanguageCode,
            livestream.Thumbnail);
    }

    private LivestreamModel CreateTopStreamModel(
        string broadcasterUserId,
        string slug,
        string title,
        Category category,
        int viewers,
        DateTimeOffset? startedAt,
        string language,
        string thumbnail)
    {
        var channelIdentifier = new ChannelIdentifier(this, broadcasterUserId)
        {
            DisplayName = slug,
        };
        return new LivestreamModel(broadcasterUserId, channelIdentifier)
        {
            DisplayName = slug,
            Description = title,
            Game = category?.Name,
            GameId = category is { Id: > 0 } ? category.Id.ToString(CultureInfo.InvariantCulture) : null,
            Viewers = viewers,
            StartTime = startedAt,
            Language = language,
            BroadcasterLanguage = language,
            Live = true,
            ThumbnailUrls = new ThumbnailUrls()
            {
                Large = thumbnail,
                Medium = thumbnail,
                Small = thumbnail,
            },
        };
    }

    public Task<List<LivestreamQueryResult>> GetFollowedChannels(string userName) =>
        throw new NotImplementedException();

    public Task<InitializeApiClientResult> Initialize(CancellationToken cancellationToken = default) =>
        Task.FromResult(new InitializeApiClientResult());

    private async Task<List<LivestreamQueryResult>> QueryChannels(
        IReadOnlyCollection<ChannelIdentifier> channelIdentifiers,
        CancellationToken cancellationToken)
    {
        if (channelIdentifiers.Count == 0) return [];

        // Retry failed authorization so Kick can recover without a restart.
        if (!IsAuthorized) await Authorize(screen: null);

        var query = new GetChannelsQuery()
        {
            BroadcasterUserIds = channelIdentifiers.Select(x => x.ChannelId.ToInt()).ToList(),
        };
        var channelsRoot = await WithTokenRenewal(() => client.GetChannels(query, cancellationToken));

        var queryResults = new List<LivestreamQueryResult>();
        foreach (var channel in channelsRoot.Data)
        {
            var livestreamQueryResult = MapToLivestreamQueryResult(channel, this);
            queryResults.Add(livestreamQueryResult);
        }

        return queryResults;
    }

    private static LivestreamQueryResult MapToLivestreamQueryResult(Channel channel, KickApiClient apiClient)
    {
        var broadcasterUserId = channel.BroadcasterUserId.ToString();
        var channelIdentifier = new ChannelIdentifier(apiClient, broadcasterUserId)
        {
            DisplayName = channel.Slug,
        };
        var livestreamQueryResult = new LivestreamQueryResult(channelIdentifier)
        {
            LivestreamModel = new LivestreamModel(broadcasterUserId, channelIdentifier)
            {
                DisplayName = channel.Slug,
                Description = channel.StreamTitle,
                Game = channel.Category?.Name,
                GameId = channel.Category is { Id: > 0 } category ? category.Id.ToString(CultureInfo.InvariantCulture) : null,
                Viewers = channel.Stream.ViewerCount,
                StartTime = channel.Stream.StartTime,
                Language = channel.Stream.Language,
                BroadcasterLanguage = channel.Stream.Language,
                Live = channel.Stream.IsLive,
                ThumbnailUrls = new ThumbnailUrls()
                {
                    Large = channel.Stream.Thumbnail,
                    Medium = channel.Stream.Thumbnail,
                    Small = channel.Stream.Thumbnail,
                },
            },
        };
        return livestreamQueryResult;
    }
}

public class AuthResponse
{
    [JsonPropertyName("access_token")]
    public string AccessToken { get; init; }

    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; init; }

    [JsonPropertyName("token_type")]
    public string TokenType { get; init; }
}
