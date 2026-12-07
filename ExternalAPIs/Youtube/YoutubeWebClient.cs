using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace ExternalAPIs.Youtube
{
    public class YoutubeWebClient : IYoutubeWebClient
    {
        private const string Root = "https://www.youtube.com/";

        // YouTube serves its desktop page, which the parser expects, to desktop browsers.
        private const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";

        // Records that optional cookies were declined, so that the consent page is not shown instead of the requested one.
        private const string ConsentCookie = "SOCS=CAI";

        public async Task<string> GetChannelId(string handle, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(handle)) throw new ArgumentException("Argument is null or whitespace", nameof(handle));

            var name = handle.Trim().TrimStart('@');
            var notFound = $"No channel found for handle '{handle}'";
            string html;
            try
            {
                html = await GetText($"{Root}@{Uri.EscapeDataString(name)}", cancellationToken);
            }
            catch (HttpRequestWithStatusException e) when (e.StatusCode == HttpStatusCode.NotFound)
            {
                throw new HttpRequestWithStatusException(HttpStatusCode.BadRequest, notFound);
            }

            return YoutubePageParser.FindChannelId(html) ?? throw new HttpRequestWithStatusException(HttpStatusCode.BadRequest, notFound);
        }

        public async Task<string> GetChannelIconUrl(string channelId, CancellationToken cancellationToken = default)
        {
            var html = await GetText($"{Root}channel/{Uri.EscapeDataString(channelId)}", cancellationToken);
            return YoutubePageParser.FindChannelIconUrl(html);
        }

        public async Task<YoutubeWebLivestream> GetLivestream(string channelId, CancellationToken cancellationToken = default)
        {
            var html = await GetText($"{Root}channel/{Uri.EscapeDataString(channelId)}/live", cancellationToken);
            return YoutubePageParser.ParseLivePage(html);
        }

        public async Task<List<YoutubeFeedVideo>> GetFeedVideos(string channelId, CancellationToken cancellationToken = default)
        {
            try
            {
                var xml = await GetText($"{Root}feeds/videos.xml?channel_id={Uri.EscapeDataString(channelId)}", cancellationToken);
                return YoutubePageParser.ParseFeed(xml);
            }
            catch (HttpRequestWithStatusException e)
            {
                throw new HttpRequestWithStatusException(e.StatusCode,
                    $"YouTube's video feed failed ({(int)e.StatusCode}). The feed is sometimes unavailable; try again later, " +
                    "or enter an API key in Settings > YouTube.");
            }
        }

        private static async Task<string> GetText(string url, CancellationToken cancellationToken)
        {
            using var httpClient = HttpClientExtensions.CreateCompressionHttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
            request.Headers.TryAddWithoutValidation("Cookie", ConsentCookie);

            try
            {
                // The response is buffered before this returns, so the client's timeout also covers the body.
                using var response = await httpClient.SendAsync(request, cancellationToken);

                if (response.RequestMessage?.RequestUri?.Host == "consent.youtube.com")
                    throw new HttpRequestException("YouTube showed its cookie consent page instead of the requested page.");

                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestWithStatusException(response.StatusCode,
                        $"{(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd());

                return await response.Content.ReadAsStringAsync();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("YouTube did not answer in time.");
            }
        }
    }
}
