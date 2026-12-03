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
        sut = new ThumbnailVersions(handler);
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

    [Fact]
    public async Task DropTheOldVersionFromThePictureCacheWhenTheETagChanges()
    {
        var cache = new ThumbnailCache(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }));
        var versions = new ThumbnailVersions(handler, cache);
        var first = Live();
        await versions.ApplyAsync([first], CancellationToken.None);
        await cache.GetAsync(first.ThumbnailUrls.Large);
        etag = "\"second\"";

        await versions.ApplyAsync([Live()], CancellationToken.None);

        Assert.False(cache.Contains(Url + "?v=1"));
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

    private Task Apply(params LivestreamModel[] streams) => sut.ApplyAsync(streams, CancellationToken.None);

    private static LivestreamModel Live(string url = Url) => new("1", new ChannelIdentifier(Substitute.For<IApiClient>(), "1"))
    {
        Live = true,
        ThumbnailUrls = new ThumbnailUrls { Large = url },
    };
}
