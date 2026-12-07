using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ExternalAPIs.Youtube;
using Livestream.Monitor.Core;
using Livestream.Monitor.Model.ApiClients;
using Livestream.Monitor.Model.Monitoring;
using NSubstitute;
using Xunit;

namespace Livestream.Monitor.Tests;

public sealed class YoutubeWithoutApiKeyShould
{
    private const string ChannelId = "UCabcdefghijklmnopqrstuv";

    // Reduced to the parts the parser reads.
    private const string LivePage =
        """
        <html><script>var ytInitialPlayerResponse = {"playabilityStatus":{"status":"OK"},
        "videoDetails":{"videoId":"abc123","title":"A }; stream","author":"Channel","isLive":true,
        "thumbnail":{"thumbnails":[{"url":"small"},{"url":"medium"},{"url":"large"}]}},
        "microformat":{"playerMicroformatRenderer":{"liveBroadcastDetails":{"isLiveNow":true,"startTimestamp":"2026-12-07T10:00:00+00:00"}}}};var meta = 1;</script>
        <script>var ytInitialData = {"videoViewCountRenderer":{"viewCount":{"runs":[{"text":"1,234"},{"text":" watching now"}]},"isLive":true}};</script></html>
        """;

    [Fact]
    public void ReadALiveBroadcast()
    {
        var livestream = YoutubePageParser.ParseLivePage(LivePage);

        Assert.Equal("abc123", livestream.VideoId);
        Assert.Equal("A }; stream", livestream.Title);
        Assert.Equal("Channel", livestream.ChannelTitle);
        Assert.Equal(1234, livestream.Viewers);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero), livestream.StartTime);
        Assert.Equal("small", livestream.SmallThumbnailUrl);
        Assert.Equal("large", livestream.LargeThumbnailUrl);
    }

    [Theory]
    [InlineData("""<script>var ytInitialData = {};</script>""")]
    [InlineData("""<script>var ytInitialPlayerResponse = {"videoDetails":{"videoId":"abc","isUpcoming":true}};</script>""")]
    [InlineData("""<script>var ytInitialPlayerResponse = {"videoDetails":{"videoId":"abc"}};</script>""")]
    public void ReportNoBroadcastForAnOfflineChannel(string html) => Assert.Null(YoutubePageParser.ParseLivePage(html));

    [Theory]
    [InlineData("<html>Something else</html>")]
    [InlineData("""<script>var ytInitialPlayerResponse = {"playabilityStatus":{"status":"LOGIN_REQUIRED","reason":"Sign in"}};</script>""")]
    public void NotMistakeAnUnreadablePageForAnOfflineChannel(string html) =>
        Assert.Throws<HttpRequestException>(() => YoutubePageParser.ParseLivePage(html));

    [Fact]
    public void FindTheChannelId() => Assert.Equal(ChannelId, YoutubePageParser.FindChannelId(
        $"""<link rel="canonical" href="https://www.youtube.com/channel/{ChannelId}">"""));

    [Fact]
    public void ReadTheVideoFeed()
    {
        const string Feed =
            """
            <feed xmlns:yt="http://www.youtube.com/xml/schemas/2015" xmlns:media="http://search.yahoo.com/mrss/" xmlns="http://www.w3.org/2005/Atom">
              <entry>
                <yt:videoId>abc123</yt:videoId>
                <title>A video</title>
                <published>2026-12-01T10:00:00+00:00</published>
                <media:group>
                  <media:thumbnail url="picture" width="480" height="360"/>
                  <media:description>About it</media:description>
                  <media:community><media:statistics views="42"/></media:community>
                </media:group>
              </entry>
            </feed>
            """;

        var video = Assert.Single(YoutubePageParser.ParseFeed(Feed));

        Assert.Equal("abc123", video.VideoId);
        Assert.Equal("A video", video.Title);
        Assert.Equal("About it", video.Description);
        Assert.Equal("picture", video.ThumbnailUrl);
        Assert.Equal(42, video.Views);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero), video.PublishedAt);
    }

    [Fact]
    public async Task CheckChannelsWithoutUsingTheApi()
    {
        var apiClient = Substitute.For<IYoutubeReadonlyClient>();
        var webClient = Substitute.For<IYoutubeWebClient>();
        webClient.GetLivestream(ChannelId, Arg.Any<CancellationToken>())
            .Returns(new YoutubeWebLivestream { VideoId = "abc123", Title = "stream", Viewers = 5 });
        var cachePath = Path.Combine(Path.GetTempPath(), $"Livestream.Monitor.Cache-{Guid.NewGuid():N}.bin");
        var sut = new YoutubeApiClient(apiClient, new CacheHandler(cachePath), webClient, () => true);
        sut.AddChannelWithoutQuerying(new ChannelIdentifier(sut, ChannelId) { DisplayName = "@channel" });

        var result = Assert.Single(await sut.QueryChannels(CancellationToken.None));

        Assert.False(sut.HasQuickQuerySupport);
        Assert.Null(result.FailedQueryException);
        // The page gave no channel name.
        Assert.Equal("@channel", result.LivestreamModel.DisplayName);
        Assert.True(result.LivestreamModel.Live);
        Assert.Equal("abc123", result.LivestreamModel.Id);
        Assert.Equal(5, result.LivestreamModel.Viewers);
        Assert.Empty(apiClient.ReceivedCalls());
    }

    [Fact]
    public async Task ReadAChannelsPageOnlyEveryTenMinutes()
    {
        var webClient = Substitute.For<IYoutubeWebClient>();
        webClient.GetLivestream(ChannelId, Arg.Any<CancellationToken>())
            .Returns(new YoutubeWebLivestream { VideoId = "abc123" });
        var clock = new ManualClock();
        var cachePath = Path.Combine(Path.GetTempPath(), $"Livestream.Monitor.Cache-{Guid.NewGuid():N}.bin");
        var sut = new YoutubeApiClient(
            Substitute.For<IYoutubeReadonlyClient>(), new CacheHandler(cachePath), webClient, () => true, clock);
        sut.AddChannelWithoutQuerying(new ChannelIdentifier(sut, ChannelId));

        await sut.QueryChannels(CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(9));
        var repeated = Assert.Single(await sut.QueryChannels(CancellationToken.None));

        Assert.True(repeated.LivestreamModel.Live);
        await webClient.Received(1).GetLivestream(ChannelId, Arg.Any<CancellationToken>());

        clock.Advance(TimeSpan.FromMinutes(1));
        await sut.QueryChannels(CancellationToken.None);

        await webClient.Received(2).GetLivestream(ChannelId, Arg.Any<CancellationToken>());
    }

    private sealed class ManualClock : TimeProvider
    {
        private long ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => ticks;

        public void Advance(TimeSpan time) => ticks += time.Ticks;
    }
}
