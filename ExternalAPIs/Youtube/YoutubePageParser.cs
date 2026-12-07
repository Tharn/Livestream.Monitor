using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ExternalAPIs.Youtube
{
    /// <summary> Reads the data YouTube embeds in its pages. YouTube can change it at any time. </summary>
    public static class YoutubePageParser
    {
        private static readonly Regex PlayerResponse = new(@"ytInitialPlayerResponse\s*=\s*(?=\{)");
        private static readonly Regex InitialData = new(@"ytInitialData(?:""\])?\s*=\s*(?=\{)");
        private static readonly Regex ViewCountRenderer = new(@"""videoViewCountRenderer""\s*:\s*(?=\{)");

        private static readonly Regex[] ChannelIdPatterns =
        [
            new(@"<link rel=""canonical"" href=""https://www\.youtube\.com/channel/(UC[\w-]{22})"""),
            new(@"""externalId""\s*:\s*""(UC[\w-]{22})"""),
        ];

        private static readonly Regex ChannelIcon = new(@"<meta property=""og:image"" content=""([^""]+)""");

        public static string FindChannelId(string html) =>
            ChannelIdPatterns.Select(x => x.Match(html)).FirstOrDefault(x => x.Success)?.Groups[1].Value;

        public static string FindChannelIconUrl(string html)
        {
            var match = ChannelIcon.Match(html);
            return match.Success ? System.Net.WebUtility.HtmlDecode(match.Groups[1].Value) : null;
        }

        /// <summary> Returns the live broadcast on a channel's /live page, or null when there is none. </summary>
        /// <exception cref="HttpRequestException"> The page cannot tell whether the channel is live. </exception>
        public static YoutubeWebLivestream ParseLivePage(string html)
        {
            if (html == null) throw new ArgumentNullException(nameof(html));

            var match = PlayerResponse.Match(html);
            if (!match.Success)
            {
                // Without a broadcast to show, YouTube serves the channel's own page, which has no player.
                if (InitialData.IsMatch(html)) return null;
                throw Unrecognized();
            }

            using var document = ParseObject(html, match.Index + match.Length);
            var root = document.RootElement;

            var details = Property(root, "videoDetails");
            if (details == null)
            {
                // For example a request to sign in to show that the visitor is not a bot.
                var reason = Text(Property(root, "playabilityStatus"), "reason");
                throw reason == null ? Unrecognized() : new HttpRequestException($"YouTube refused the request: {reason}");
            }

            var broadcast = Property(Property(Property(root, "microformat"), "playerMicroformatRenderer"), "liveBroadcastDetails");
            var isLive = Flag(broadcast, "isLiveNow") ?? Flag(details, "isLive") ?? false;
            if (!isLive || Flag(details, "isUpcoming") == true) return null;

            var videoId = Text(details, "videoId") ?? throw Unrecognized();
            var thumbnails = ThumbnailUrls(details);
            var livestream = new YoutubeWebLivestream
            {
                VideoId = videoId,
                ChannelTitle = Text(details, "author"),
                Title = Text(details, "title"),
                Viewers = FindViewers(html),
                SmallThumbnailUrl = thumbnails.FirstOrDefault(),
                MediumThumbnailUrl = thumbnails.Count == 0 ? null : thumbnails[thumbnails.Count / 2],
                LargeThumbnailUrl = thumbnails.LastOrDefault(),
            };

            if (DateTimeOffset.TryParse(Text(broadcast, "startTimestamp"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
                livestream.StartTime = start;

            return livestream;
        }

        public static List<YoutubeFeedVideo> ParseFeed(string xml)
        {
            XNamespace atom = "http://www.w3.org/2005/Atom";
            XNamespace youtube = "http://www.youtube.com/xml/schemas/2015";
            XNamespace media = "http://search.yahoo.com/mrss/";

            return XDocument.Parse(xml).Root!.Elements(atom + "entry").Select(entry =>
            {
                var group = entry.Element(media + "group");
                var statistics = group?.Element(media + "community")?.Element(media + "statistics");
                long.TryParse((string)statistics?.Attribute("views"), NumberStyles.None, CultureInfo.InvariantCulture, out var views);

                return new YoutubeFeedVideo
                {
                    VideoId = (string)entry.Element(youtube + "videoId"),
                    Title = (string)entry.Element(atom + "title"),
                    Description = (string)group?.Element(media + "description"),
                    ThumbnailUrl = (string)group?.Element(media + "thumbnail")?.Attribute("url"),
                    Views = views,
                    PublishedAt = (DateTimeOffset?)entry.Element(atom + "published"),
                };
            }).Where(x => x.VideoId != null).ToList();
        }

        // The viewer count is not part of the player data. A page without it reports zero viewers.
        private static long FindViewers(string html)
        {
            var match = ViewCountRenderer.Match(html);
            if (!match.Success) return 0;

            using var document = ParseObject(html, match.Index + match.Length);
            var renderer = document.RootElement;
            var count = Text(renderer, "originalViewCount");
            if (count == null)
            {
                // The text reads like "1,234 watching now".
                var text = Property(renderer, "viewCount");
                var runs = Property(text, "runs");
                var words = runs?.ValueKind == JsonValueKind.Array
                    ? string.Concat(runs.Value.EnumerateArray().Select(x => Text(x, "text")))
                    : Text(text, "simpleText");
                count = Regex.Match(words ?? "", @"^\d[\d,]*").Value.Replace(",", "");
            }

            return long.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var viewers) ? viewers : 0;
        }

        // Parses the JSON object starting at the index and ignores the script that follows it.
        private static JsonDocument ParseObject(string html, int index)
        {
            var bytes = Encoding.UTF8.GetBytes(html.Substring(index));
            try
            {
                var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 256 });
                return JsonDocument.ParseValue(ref reader);
            }
            catch (JsonException e)
            {
                throw new HttpRequestException("YouTube's page data could not be read.", e);
            }
        }

        private static List<string> ThumbnailUrls(JsonElement? details)
        {
            var thumbnails = Property(Property(details, "thumbnail"), "thumbnails");
            if (thumbnails?.ValueKind != JsonValueKind.Array) return [];

            return thumbnails.Value.EnumerateArray().Select(x => Text(x, "url")).Where(x => x != null).ToList();
        }

        private static JsonElement? Property(JsonElement? element, string name) =>
            element?.ValueKind == JsonValueKind.Object && element.Value.TryGetProperty(name, out var value) ? value : null;

        private static string Text(JsonElement? element, string name)
        {
            var value = Property(element, name);
            return value?.ValueKind == JsonValueKind.String ? value.Value.GetString() : null;
        }

        private static bool? Flag(JsonElement? element, string name) => Property(element, name)?.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };

        private static HttpRequestException Unrecognized() =>
            new("YouTube's page was not recognized. YouTube may have changed it.");
    }
}
