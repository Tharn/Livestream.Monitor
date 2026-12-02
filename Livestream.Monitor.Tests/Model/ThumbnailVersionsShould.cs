using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Livestream.Monitor.Model;
using Livestream.Monitor.Model.ApiClients;
using Livestream.Monitor.Model.Monitoring;
using Livestream.Monitor.Tests.TestFramework;
using NSubstitute;
using Xunit;

namespace Livestream.Monitor.Tests.Model;

public sealed class ThumbnailVersionsShould
{
    private const string Url = "https://example.test/live_user_channel-640x360.jpg";

    private string etag = "\"first\"";
    private HttpStatusCode status = HttpStatusCode.OK;
    private bool fail;
    private readonly List<string> logged = [];
    private readonly StubHttpMessageHandler handler;
    private readonly ThumbnailVersions sut;

    public ThumbnailVersionsShould()
    {
        handler = new StubHttpMessageHandler(_ =>
        {
            if (fail) throw new HttpRequestException("offline");

            var response = new HttpResponseMessage(status);
            if (etag != null) response.Headers.ETag = new EntityTagHeaderValue(etag);
            return response;
        });
        sut = new ThumbnailVersions(handler, logged.Add);
    }

    [Fact]
    public async Task AskForTheETagWithoutDownloadingThePicture()
    {
        await Apply(Live());

        Assert.Equal([HttpMethod.Head], handler.Methods);
    }

    [Fact]
    public async Task KeepTheVersionWhileTheETagStaysTheSame()
    {
        var first = Live();
        var second = Live();

        await Apply(first);
        await Apply(second);

        Assert.Equal(Url + "?v=1", first.ThumbnailUrls.Large);
        Assert.Equal(first.ThumbnailUrls.Large, second.ThumbnailUrls.Large);
    }

    [Fact]
    public async Task UseANewVersionWhenTheETagChanges()
    {
        await Apply(Live());
        etag = "\"second\"";
        var changed = Live();

        await Apply(changed);

        Assert.Equal(Url + "?v=2", changed.ThumbnailUrls.Large);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, null)]
    [InlineData(HttpStatusCode.MethodNotAllowed, "\"first\"")]
    public async Task LoadThePictureAgainWhenTheServerGivesNoUsableETag(HttpStatusCode responseStatus, string responseETag)
    {
        status = responseStatus;
        etag = responseETag;
        await Apply(Live());
        var again = Live();

        await Apply(again);

        Assert.Equal(Url + "?v=2", again.ThumbnailUrls.Large);
    }

    [Fact]
    public async Task KeepTheLastVersionWhenACheckFails()
    {
        await Apply(Live());
        fail = true;
        var failed = Live();

        await Apply(failed);

        Assert.Equal(Url + "?v=1", failed.ThumbnailUrls.Large);
    }

    [Fact]
    public async Task LeaveTheAddressAloneWhenTheFirstCheckFails()
    {
        fail = true;
        var failed = Live();

        await Apply(failed);

        Assert.Equal(Url, failed.ThumbnailUrls.Large);
    }

    [Fact]
    public async Task OnlyCheckLiveStreamsWithAPicture()
    {
        var offline = Live();
        offline.Live = false;
        var withoutPicture = Live();
        withoutPicture.ThumbnailUrls = null;

        await Apply(offline, withoutPicture);

        Assert.Empty(handler.Methods);
        Assert.Equal(Url, offline.ThumbnailUrls.Large);
    }

    [Fact]
    public async Task KeepAQueryAlreadyInTheAddress()
    {
        var stream = Live(Url + "?size=large");

        await Apply(stream);

        Assert.Equal(Url + "?size=large&v=1", stream.ThumbnailUrls.Large);
    }

    [Fact]
    public async Task CheckEachStreamOnce()
    {
        var streams = Enumerable.Range(0, 5).Select(i => Live($"https://example.test/{i}.jpg")).ToArray();

        await Apply(streams);

        Assert.Equal(5, handler.Methods.Count);
        Assert.All(streams, x => Assert.EndsWith("?v=1", x.ThumbnailUrls.Large));
    }

    [Fact]
    public async Task StopWhenTheCallerCancels()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.ApplyAsync([Live()], cancelled.Token));
    }

    [Fact]
    public async Task LogTheStatusAndETagOfEachCheck()
    {
        await Apply(Live());
        await Apply(Live());
        etag = "\"second\"";
        await Apply(Live());

        Assert.Equal(
        [
            $"{Url} status=200 etag=\"first\" version=1 (first check)",
            $"{Url} status=200 etag=\"first\" version=1 (same, kept)",
            $"{Url} status=200 etag=\"second\" version=2 (changed, new version)",
        ], logged);
    }

    [Fact]
    public async Task LogWhenTheServerSendsNoETag()
    {
        etag = null;

        await Apply(Live());

        Assert.Equal([$"{Url} status=200 etag=none version=1 (first check)"], logged);
    }

    [Fact]
    public async Task LogAFailedCheck()
    {
        fail = true;

        await Apply(Live());

        var line = Assert.Single(logged);
        Assert.StartsWith($"{Url} check failed (HttpRequestException: offline)", line);
    }

    [Fact]
    public async Task LogNothingForStreamsThatAreNotChecked()
    {
        var offline = Live();
        offline.Live = false;

        await Apply(offline);

        Assert.Empty(logged);
    }

    private Task Apply(params LivestreamModel[] streams) => sut.ApplyAsync(streams, CancellationToken.None);

    private static LivestreamModel Live(string url = Url) => new("1", new ChannelIdentifier(Substitute.For<IApiClient>(), "1"))
    {
        Live = true,
        ThumbnailUrls = new ThumbnailUrls { Large = url },
    };
}
