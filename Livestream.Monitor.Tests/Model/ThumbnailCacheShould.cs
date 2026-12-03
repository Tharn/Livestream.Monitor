using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Livestream.Monitor.Model;
using Livestream.Monitor.Tests.TestFramework;
using Xunit;

namespace Livestream.Monitor.Tests.Model;

public sealed class ThumbnailCacheShould
{
    private HttpStatusCode status = HttpStatusCode.OK;
    private readonly StubHttpMessageHandler handler;

    public ThumbnailCacheShould()
    {
        handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(status) { Content = new ByteArrayContent([1, 2, 3, 4]) });
    }

    [Fact]
    public async Task DownloadEachPictureOnce()
    {
        var sut = new ThumbnailCache(handler);

        var first = sut.GetAsync("https://example.test/a.jpg");
        var second = sut.GetAsync("https://example.test/a.jpg");
        await Task.WhenAll(first, second);
        var third = await sut.GetAsync("https://example.test/a.jpg");

        Assert.Single(handler.Methods);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, third);
        Assert.Equal(4, sut.TotalBytes);
    }

    [Fact]
    public async Task DropTheLeastRecentlyUsedPictureWhenFull()
    {
        var sut = new ThumbnailCache(handler, maxBytes: 10);

        await sut.GetAsync("https://example.test/a.jpg");
        await sut.GetAsync("https://example.test/b.jpg");
        await sut.GetAsync("https://example.test/a.jpg");
        await sut.GetAsync("https://example.test/c.jpg");

        Assert.True(sut.Contains("https://example.test/a.jpg"));
        Assert.False(sut.Contains("https://example.test/b.jpg"));
        Assert.True(sut.Contains("https://example.test/c.jpg"));
        Assert.Equal(8, sut.TotalBytes);
    }

    [Fact]
    public async Task NotKeepAPictureLargerThanTheLimit()
    {
        var sut = new ThumbnailCache(handler, maxBytes: 3);

        var bytes = await sut.GetAsync("https://example.test/a.jpg");

        Assert.Equal(4, bytes.Length);
        Assert.False(sut.Contains("https://example.test/a.jpg"));
        Assert.Equal(0, sut.TotalBytes);
    }

    [Fact]
    public async Task TryAFailedDownloadAgain()
    {
        var sut = new ThumbnailCache(handler);
        status = HttpStatusCode.NotFound;

        await Assert.ThrowsAsync<HttpRequestException>(() => sut.GetAsync("https://example.test/a.jpg"));
        status = HttpStatusCode.OK;
        await sut.GetAsync("https://example.test/a.jpg");

        Assert.Equal(2, handler.Methods.Count);
        Assert.True(sut.Contains("https://example.test/a.jpg"));
    }

    [Fact]
    public async Task DropARemovedPicture()
    {
        var sut = new ThumbnailCache(handler);
        await sut.GetAsync("https://example.test/a.jpg");

        sut.Remove("https://example.test/a.jpg");

        Assert.False(sut.Contains("https://example.test/a.jpg"));
        Assert.Equal(0, sut.TotalBytes);
    }
}
