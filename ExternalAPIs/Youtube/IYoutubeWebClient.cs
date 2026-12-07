using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ExternalAPIs.Youtube
{
    /// <summary> Reads YouTube's public pages and feeds, which need no API key. </summary>
    public interface IYoutubeWebClient
    {
        /// <summary> Gets the channel ID for a handle such as @GoogleDevelopers. </summary>
        Task<string> GetChannelId(string handle, CancellationToken cancellationToken = default);

        /// <summary> Gets the channel's picture, or null when the page names none. </summary>
        Task<string> GetChannelIconUrl(string channelId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Gets the broadcast on the channel's /live page, or null when the channel is offline.
        /// Only one broadcast is found, even when the channel runs several.
        /// </summary>
        Task<YoutubeWebLivestream> GetLivestream(string channelId, CancellationToken cancellationToken = default);

        /// <summary> Gets the channel's latest videos from its RSS feed, newest first. The feed holds about 15. </summary>
        Task<List<YoutubeFeedVideo>> GetFeedVideos(string channelId, CancellationToken cancellationToken = default);
    }

    public class YoutubeWebLivestream
    {
        public string VideoId { get; set; }
        public string ChannelTitle { get; set; }
        public string Title { get; set; }
        public long Viewers { get; set; }
        public DateTimeOffset? StartTime { get; set; }
        public string SmallThumbnailUrl { get; set; }
        public string MediumThumbnailUrl { get; set; }
        public string LargeThumbnailUrl { get; set; }
    }

    public class YoutubeFeedVideo
    {
        public string VideoId { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string ThumbnailUrl { get; set; }
        public long Views { get; set; }
        public DateTimeOffset? PublishedAt { get; set; }
    }
}
