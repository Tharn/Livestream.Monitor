using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;

namespace ExternalAPIs
{
    public static class HttpClientExtensions
    {
        public static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(30);

        private const int MaxConnectionsPerServer = 8;

        // Shared so the connection pool stays alive across short-lived request clients.
        private static readonly HttpClientHandler SharedHandler = new()
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            MaxConnectionsPerServer = MaxConnectionsPerServer,
            UseCookies = false,
        };

        private static readonly string[] ProviderOrigins = ["https://api.twitch.tv/", "https://www.googleapis.com/"];

        /// <summary> Creates a request client sharing the application's connection pool. </summary>
        public static HttpClient CreateCompressionHttpClient()
        {
            // .NET Framework's handler speaks HTTP/1.1, so parallel requests each use a pooled connection.
            return new HttpClient(SharedHandler, disposeHandler: false) { Timeout = QueryTimeout };
        }

        /// <summary> Opens provider connections in the background to reduce the first query's connection delay. </summary>
        public static void PreconnectProviderApis()
        {
            foreach (var origin in ProviderOrigins)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        // Use the API root to warm up the connection without making a data request.
                        using var httpClient = CreateCompressionHttpClient();
                        using var request = new HttpRequestMessage(HttpMethod.Head, origin);

                        using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                    }
                    catch (Exception)
                    {
                        // The first query can connect normally if preconnect fails.
                    }
                });
            }
        }

        public static async Task<T> ExecuteRequest<T>(string request, CancellationToken cancellationToken = default)
        {
            using var httpClient = CreateCompressionHttpClient();
            return await httpClient.ExecuteRequest<T>(request, cancellationToken);
        }

        /// <summary> Gets and deserializes a JSON response; the caller owns and disposes the client. </summary>
        public static async Task<T> ExecuteRequest<T>(this HttpClient httpClient, string request, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request)) throw new ArgumentNullException(nameof(request));

            // With ResponseHeadersRead the client's own timeout ends once the headers arrive, so this deadline also covers reading the body.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(httpClient.Timeout);

            try
            {
                var responseTask = httpClient.GetAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);

                using var httpResponseMessage = await responseTask.ConfigureAwait(false);
                // .NET Framework can ignore the token while a body read is pending. Disposing the response ends the read.
                using var abort = deadline.Token.Register(httpResponseMessage.Dispose);
                await httpResponseMessage.EnsureSuccessStatusCodeAsync(deadline.Token).ConfigureAwait(false);

                using var body = await httpResponseMessage.Content.ReadAsStreamAsync().ConfigureAwait(false);
                return await JsonSerializer.DeserializeAsync<T>(body, JsonDefaults.Options, deadline.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested &&
                                      (e is OperationCanceledException || deadline.IsCancellationRequested && IsBodyReadFailure(e)))
            {
                throw new TimeoutException("Timed out executing web request", e);
            }
            catch (Exception e) when (cancellationToken.IsCancellationRequested && IsBodyReadFailure(e))
            {
                throw new OperationCanceledException("The web request was cancelled.", e, cancellationToken);
            }
            catch (Exception e) when (e is IOException or WebException)
            {
                // A connection lost while the body is read fails the stream read; callers handle it as a failed request.
                throw new HttpRequestException(e.Message, e);
            }
        }

        // The exceptions a body read raises when its connection is lost or its response is disposed.
        // Reading an error response's body as a string wraps those in a HttpRequestException.
        private static bool IsBodyReadFailure(Exception e) =>
            e is IOException or WebException or ObjectDisposedException ||
            e is HttpRequestException && e is not HttpRequestWithStatusException;

        private static async Task EnsureSuccessStatusCodeAsync(this HttpResponseMessage response, CancellationToken cancellationToken)
        {
            if (response.IsSuccessStatusCode) return;

            cancellationToken.ThrowIfCancellationRequested();
            var content = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            // A read ended by the deadline can return part of the body.
            cancellationToken.ThrowIfCancellationRequested();

            response.Content?.Dispose();

            var status = $"{(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd();
            var message = string.IsNullOrWhiteSpace(content) ? status : $"{status}: {content}";
            throw new HttpRequestWithStatusException(response.StatusCode, message);
        }
    }
}
