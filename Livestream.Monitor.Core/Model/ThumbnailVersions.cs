using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ExternalAPIs;
using Livestream.Monitor.Core;

namespace Livestream.Monitor.Model
{
    /// <summary>
    /// A live stream preview picture keeps the same address while the picture behind it changes, so a viewer reuses
    /// its old copy. This asks the server for the picture's ETag, which changes with the picture, and adds a version
    /// to the address only when the ETag changed. The picture is then downloaded again only when it changed, and the
    /// old version is dropped from the <see cref="ThumbnailCache"/>.
    /// </summary>
    public sealed class ThumbnailVersions
    {
        private readonly HttpClient httpClient;
        private readonly ThumbnailCache cache;
        private readonly ConcurrentDictionary<string, State> states = new();

        public ThumbnailVersions(HttpMessageHandler handler = null, ThumbnailCache cache = null)
        {
            httpClient = handler == null ? HttpClientExtensions.CreateCompressionHttpClient() : new HttpClient(handler);
            this.cache = cache ?? ThumbnailCache.Shared;
        }

        /// <summary>
        /// Gives the large picture of each live stream the address of its current version. The checks run together,
        /// and one which fails or takes too long leaves the stream with the version it had before.
        /// </summary>
        public async Task ApplyAsync(IEnumerable<LivestreamModel> livestreams, CancellationToken cancellationToken)
        {
            var thumbnails = livestreams
                .Where(x => x.Live && !string.IsNullOrWhiteSpace(x.ThumbnailUrls?.Large))
                .Select(x => x.ThumbnailUrls)
                .ToList();
            if (thumbnails.Count == 0) return;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Constants.HalfRefreshPollingTime);

            await Task.WhenAll(thumbnails.Select(x => ApplyAsync(x, cancellationToken, timeout.Token)));
        }

        private async Task ApplyAsync(ThumbnailUrls thumbnail, CancellationToken cancellationToken, CancellationToken timeout)
        {
            var url = thumbnail.Large;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, url);
                using var response = await httpClient.SendAsync(request, timeout);

                // Without a usable ETag a change cannot be told, so the picture is loaded again to be safe.
                var etag = response.IsSuccessStatusCode ? response.Headers.ETag?.Tag : null;
                states.TryGetValue(url, out var previous);
                var state = states.AddOrUpdate(
                    url,
                    _ => new State(etag, 1),
                    (_, old) => etag != null && etag == old.ETag ? old : new State(etag, old.Version + 1));
                thumbnail.Large = Versioned(url, state.Version);
                if (previous != null && previous.Version != state.Version) cache.Remove(Versioned(url, previous.Version));
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // A failed or timed-out check keeps the version the stream had before.
                if (states.TryGetValue(url, out var state)) thumbnail.Large = Versioned(url, state.Version);
            }
        }

        private static string Versioned(string url, int version) => $"{url}{(url.Contains("?") ? "&" : "?")}v={version}";

        private sealed record State(string ETag, int Version);
    }
}
