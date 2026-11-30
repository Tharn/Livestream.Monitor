using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExternalAPIs.GitHub;
using Xunit;

namespace ExternalAPIs.Tests;

public class InterruptedResponsesShould
{
    private static readonly TimeSpan Shortly = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Never = TimeSpan.FromMinutes(5);

    [Theory]
    [InlineData("200 OK")]
    [InlineData("503 Service Unavailable")]
    public async Task TimeOutWhenTheBodyStalls(string status)
    {
        using var server = new PartialResponseServer(status);
        using var client = CreateClient(timeout: Shortly);

        var request = client.ExecuteRequest<Release>(server.Url);

        await Assert.ThrowsAsync<TimeoutException>(() => FinishPromptly(request));
    }

    [Theory]
    [InlineData("200 OK")]
    [InlineData("503 Service Unavailable")]
    public async Task StopWhenCancelledWhileTheBodyStalls(string status)
    {
        using var server = new PartialResponseServer(status);
        using var client = CreateClient(timeout: Never);
        using var cancellation = new CancellationTokenSource(Shortly);

        var request = client.ExecuteRequest<Release>(server.Url, cancellation.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FinishPromptly(request));
    }

    [Theory]
    [InlineData("200 OK")]
    [InlineData("503 Service Unavailable")]
    public async Task ReportAFailedRequestWhenTheConnectionIsLost(string status)
    {
        using var server = new PartialResponseServer(status, closeConnection: true);
        using var client = CreateClient(timeout: Never);

        var request = client.ExecuteRequest<Release>(server.Url);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => FinishPromptly(request));
    }

    private static HttpClient CreateClient(TimeSpan timeout)
    {
        var client = HttpClientExtensions.CreateCompressionHttpClient();
        client.Timeout = timeout;
        return client;
    }

    // Fails the test, instead of hanging it, when a request never finishes.
    private static async Task FinishPromptly(Task request)
    {
        var finished = await Task.WhenAny(request, Task.Delay(TimeSpan.FromSeconds(20)));
        Assert.True(finished == request, "The request did not finish.");
        await request;
    }

    // Sends the headers and the start of a body, then either closes the connection or leaves it open.
    private sealed class PartialResponseServer : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly TaskCompletionSource<bool> released = new();

        public PartialResponseServer(string status, bool closeConnection = false)
        {
            listener.Start();
            _ = Serve(status, closeConnection);
        }

        public string Url => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";

        public void Dispose()
        {
            released.TrySetResult(true);
            listener.Stop();
        }

        private async Task Serve(string status, bool closeConnection)
        {
            using var connection = await listener.AcceptTcpClientAsync();
            var stream = connection.GetStream();
            var request = new byte[4096];
            _ = await stream.ReadAsync(request, 0, request.Length);

            var response = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: 1000\r\n\r\n{{\"tag_name\":");
            await stream.WriteAsync(response, 0, response.Length);

            if (!closeConnection) await released.Task;
        }
    }
}
