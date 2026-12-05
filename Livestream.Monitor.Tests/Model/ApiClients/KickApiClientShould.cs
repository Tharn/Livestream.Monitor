using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using ExternalAPIs;
using ExternalAPIs.Kick;
using ExternalAPIs.Kick.Dto;
using ExternalAPIs.Kick.Query;
using KickLivestream = ExternalAPIs.Kick.Dto.Livestream;
using Livestream.Monitor.Core;
using Livestream.Monitor.Model.ApiClients;
using Livestream.Monitor.Model.Monitoring;
using NSubstitute;
using Xunit;

namespace Livestream.Monitor.Tests.Model.ApiClients;

public sealed class KickApiClientShould : IDisposable
{
    private readonly IKickReadonlyClient client = Substitute.For<IKickReadonlyClient>();
    private readonly string cachePath = Path.Combine(Path.GetTempPath(), $"Livestream.Monitor.Cache-{Guid.NewGuid():N}.bin");
    private readonly CacheHandler cacheHandler;
    private int tokenRequests;
    private Exception tokenFailure;

    public KickApiClientShould() => cacheHandler = new CacheHandler(cachePath);

    public void Dispose() => File.Delete(cachePath);

    [Fact]
    public async Task ReuseASavedTokenThatIsNotAboutToExpire()
    {
        SaveToken("saved", DateTimeOffset.UtcNow.AddDays(30));
        var apiClient = CreateApiClient();

        await apiClient.Authorize(screen: null);

        Assert.True(apiClient.IsAuthorized);
        Assert.Equal(0, tokenRequests);
        client.Received(1).SetAccessToken("saved");
    }

    [Theory]
    [InlineData("saved", 1)]
    [InlineData("", 720)]
    public async Task RequestAndSaveANewTokenWhenTheSavedOneIsUnusable(string savedToken, int hoursUntilExpiry)
    {
        SaveToken(savedToken, DateTimeOffset.UtcNow.AddHours(hoursUntilExpiry));
        var apiClient = CreateApiClient();

        await apiClient.Authorize(screen: null);

        Assert.Equal(1, tokenRequests);
        client.Received(1).SetAccessToken("new");
        var saved = new CacheHandler(cachePath).Cache.KickAppAccessToken;
        Assert.Equal("new", saved.Token);
        Assert.True(saved.ExpiresAt > DateTimeOffset.UtcNow.AddDays(59));
    }

    [Fact]
    public async Task RenewARejectedTokenOnceAndRetryTheQuery()
    {
        SaveToken("revoked", DateTimeOffset.UtcNow.AddDays(30));
        var apiClient = CreateApiClient();
        await apiClient.Authorize(screen: null);
        apiClient.AddChannelWithoutQuerying(new ChannelIdentifier(apiClient, "1"));

        var unauthorized = new HttpRequestWithStatusException(HttpStatusCode.Unauthorized, "Unauthorized");
        var channels = new ChannelsRoot { Data = [CreateChannel()] };
        client.GetChannels(Arg.Any<GetChannelsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw unauthorized, _ => Task.FromResult(channels));

        var results = await apiClient.QueryChannels(CancellationToken.None);

        Assert.Single(results);
        Assert.Equal(1, tokenRequests);
        client.Received(1).SetAccessToken("new");
        Assert.Equal("new", cacheHandler.Cache.KickAppAccessToken.Token);
    }

    [Fact]
    public async Task ReportAnInvalidTokenResponseWhenLookingUpAChannelIcon()
    {
        SaveToken("revoked", DateTimeOffset.UtcNow.AddDays(30));
        var apiClient = new KickApiClient(client, cacheHandler, () => Task.FromResult<AuthResponse>(null));
        await apiClient.Authorize(screen: null);

        const int UserId = 42;
        var unauthorized = new HttpRequestWithStatusException(HttpStatusCode.Unauthorized, "Unauthorized");
        client.FindProfilePictureUrl(UserId, CancellationToken.None).Returns(Task.FromException<string>(unauthorized));
        var channel = new ChannelIdentifier(apiClient, UserId.ToString());

        await Assert.ThrowsAsync<InvalidDataException>(() => apiClient.FindChannelIconUrl(channel, CancellationToken.None));
        Assert.Equal("revoked", cacheHandler.Cache.KickAppAccessToken.Token);
    }

    [Fact]
    public async Task RetryAFailedAuthorizationOnTheNextQuery()
    {
        var apiClient = CreateApiClient();
        tokenFailure = new HttpRequestException("token endpoint down");
        await Assert.ThrowsAsync<HttpRequestException>(() => apiClient.Authorize(screen: null));

        apiClient.AddChannelWithoutQuerying(new ChannelIdentifier(apiClient, "1"));
        var channels = new ChannelsRoot { Data = [CreateChannel()] };
        client.GetChannels(Arg.Any<GetChannelsQuery>(), Arg.Any<CancellationToken>()).Returns(channels);

        var results = await apiClient.QueryChannels(CancellationToken.None);

        Assert.Single(results);
        Assert.Equal(2, tokenRequests);
        Assert.True(apiClient.IsAuthorized);
    }

    [Theory]
    [InlineData(1, 30, 30, true)]
    [InlineData(2, 60, 30, true)]
    [InlineData(4, 100, 10, false)]
    public async Task ShowEachTopStreamsPageAsASliceOfTheTopStreams(int page, int expectedLimit, int expectedCount, bool expectedNextPage)
    {
        const int PageSize = 30;
        var apiClient = await CreateAuthorizedApiClient();
        GetLivestreamsQuery sent = null;
        client.GetLivestreams(Arg.Do<GetLivestreamsQuery>(x => sent = x), Arg.Any<CancellationToken>())
            .Returns(call => new LivestreamsRoot { Data = CreateLivestreams(call.Arg<GetLivestreamsQuery>().Limit!.Value) });

        var response = await apiClient.GetTopStreams(new TopStreamQuery { Skip = (page - 1) * PageSize, Take = PageSize });

        Assert.Equal(expectedLimit, sent.Limit);
        Assert.Equal(LivestreamsSort.ViewerCount, sent.Sort);
        Assert.Equal(expectedCount, response.LivestreamModels.Count);
        Assert.Equal(((page - 1) * PageSize + 1).ToString(), response.LivestreamModels[0].Id);
        Assert.Equal(expectedNextPage, response.HasNextPage);
    }

    [Fact]
    public async Task ListNoTopStreamsPastTheLimit()
    {
        var apiClient = await CreateAuthorizedApiClient();

        var response = await apiClient.GetTopStreams(new TopStreamQuery { Skip = KickApiClient.MaxTopStreams, Take = 30 });

        Assert.Empty(response.LivestreamModels);
        Assert.False(response.HasNextPage);
        _ = client.DidNotReceive().GetLivestreams(Arg.Any<GetLivestreamsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FilterTopStreamsByTheCategoryAndLanguage()
    {
        var apiClient = await CreateAuthorizedApiClient();
        var categories = new CategoriesV2Root { Data = [new Category { Id = 7, Name = "Dota 2" }, new Category { Id = 8, Name = "Dota 2 Mods" }] };
        client.SearchCategories("dota 2", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(categories);
        GetLivestreamsQuery sent = null;
        client.GetLivestreams(Arg.Do<GetLivestreamsQuery>(x => sent = x), Arg.Any<CancellationToken>())
            .Returns(new LivestreamsRoot { Data = CreateLivestreams(5) });

        var response = await apiClient.GetTopStreams(new TopStreamQuery { GameName = "dota 2", Language = "en", Take = 30 });

        Assert.Equal(7, sent.CategoryId);
        Assert.Equal("en", sent.Language);
        Assert.Equal(5, response.LivestreamModels.Count);
        Assert.False(response.HasNextPage);
    }

    [Fact]
    public async Task ListNoTopStreamsForAnUnknownGame()
    {
        var apiClient = await CreateAuthorizedApiClient();
        client.SearchCategories(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new CategoriesV2Root { Data = [new Category { Id = 8, Name = "Dota 2 Mods" }] });

        var response = await apiClient.GetTopStreams(new TopStreamQuery { GameName = "Dota 2", Take = 30 });

        Assert.Empty(response.LivestreamModels);
        _ = client.DidNotReceive().GetLivestreams(Arg.Any<GetLivestreamsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SortVersion2StreamsByViewersWhenVersion1Fails()
    {
        var apiClient = await CreateAuthorizedApiClient();
        client.GetLivestreams(Arg.Any<GetLivestreamsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<LivestreamsRoot>(new HttpRequestWithStatusException(HttpStatusCode.NotFound, "Not Found")));
        var firstPage = new LivestreamsV2Root { Data = [CreateLivestreamV2(1, 5), CreateLivestreamV2(2, 50)], Pagination = new Pagination { NextCursor = "next" } };
        var lastPage = new LivestreamsV2Root { Data = [CreateLivestreamV2(3, 20)], Pagination = new Pagination() };
        client.GetLivestreamsV2(Arg.Is<GetLivestreamsV2Query>(x => x.Cursor == null), Arg.Any<CancellationToken>()).Returns(firstPage);
        client.GetLivestreamsV2(Arg.Is<GetLivestreamsV2Query>(x => x.Cursor == "next"), Arg.Any<CancellationToken>()).Returns(lastPage);

        var response = await apiClient.GetTopStreams(new TopStreamQuery { Take = 2 });

        Assert.Equal(new[] { "2", "3" }, response.LivestreamModels.Select(x => x.Id));
        Assert.Equal("channel2", response.LivestreamModels[0].DisplayName);
        Assert.True(response.HasNextPage);
    }

    [Fact]
    public async Task SuggestSearchedAndAlreadySeenCategories()
    {
        var apiClient = await CreateAuthorizedApiClient();
        var streams = CreateLivestreams(2);
        streams[1].Category = new Category { Id = 9, Name = "Counter-Strike 2" };
        client.GetLivestreams(Arg.Any<GetLivestreamsQuery>(), Arg.Any<CancellationToken>()).Returns(new LivestreamsRoot { Data = streams });
        await apiClient.GetTopStreams(new TopStreamQuery { Take = 30 });
        client.SearchCategories("counter", Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new CategoriesV2Root { Data = [new Category { Id = 10, Name = "Counter-Strike" }] });

        var games = await apiClient.GetKnownGameNames("counter");

        Assert.Equal(new[] { "Counter-Strike", "Counter-Strike 2" }, games.Select(x => x.GameName));
    }

    [Fact]
    public async Task SuggestTheCategoriesOfTheTopStreamsByViewers()
    {
        var apiClient = await CreateAuthorizedApiClient();
        var streams = CreateLivestreams(3);
        streams[2].Category = new Category { Id = 9, Name = "Counter-Strike 2" };
        client.GetLivestreams(Arg.Any<GetLivestreamsQuery>(), Arg.Any<CancellationToken>()).Returns(new LivestreamsRoot { Data = streams });

        var games = await apiClient.GetKnownGameNames(null);

        Assert.Equal(new[] { "Just Chatting", "Counter-Strike 2" }, games.Select(x => x.GameName));
        Assert.Equal(1000 + 999, games[0].TotalViewers);
    }

    private async Task<KickApiClient> CreateAuthorizedApiClient()
    {
        SaveToken("saved", DateTimeOffset.UtcNow.AddDays(30));
        var apiClient = CreateApiClient();
        await apiClient.Authorize(screen: null);
        return apiClient;
    }

    // Streams with IDs 1, 2, 3 and so on, most viewers first.
    private static List<KickLivestream> CreateLivestreams(int count) => Enumerable.Range(1, count)
        .Select(i => new KickLivestream
        {
            BroadcasterUserId = i,
            Slug = $"channel{i}",
            ViewerCount = 1001 - i,
            Category = new Category { Id = 1, Name = "Just Chatting" },
        })
        .ToList();

    private static LivestreamV2 CreateLivestreamV2(int id, int viewers) => new()
    {
        BroadcasterUser = new BroadcasterUser { Id = id, Username = $"Channel{id}" },
        Channel = new ChannelSlug { Slug = $"channel{id}" },
        ViewerCount = viewers,
        Category = new Category { Id = 1, Name = "Just Chatting" },
    };

    private void SaveToken(string token, DateTimeOffset expiresAt) =>
        cacheHandler.Update(cache => cache with { KickAppAccessToken = new KickAppAccessToken(token, expiresAt) });

    private KickApiClient CreateApiClient()
    {
        const int TokenLifetimeSeconds = 5184000;
        return new KickApiClient(client, cacheHandler, RequestAccessToken);

        Task<AuthResponse> RequestAccessToken()
        {
            tokenRequests++;
            if (tokenFailure is { } failure)
            {
                tokenFailure = null;
                return Task.FromException<AuthResponse>(failure);
            }

            return Task.FromResult(new AuthResponse { AccessToken = "new", ExpiresIn = TokenLifetimeSeconds });
        }
    }

    private static Channel CreateChannel() => new()
    {
        BroadcasterUserId = 1,
        Slug = "channel",
        Category = new Category(),
        Stream = new StreamDetails(),
    };
}
