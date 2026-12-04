using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using ExternalAPIs;
using Livestream.Monitor.Core;
using Livestream.Monitor.Core.Settings;
using Livestream.Monitor.Model;
using Livestream.Monitor.Model.ApiClients;
using Livestream.Monitor.Model.Monitoring;
using Livestream.Monitor.WPF.Model;
using Livestream.Monitor.WPF.ViewModels;
using NSubstitute;
using Xunit;
using INavigationService = Livestream.Monitor.WPF.Core.INavigationService;

namespace Livestream.Monitor.Tests.ViewModels;

public class TopStreamsViewModelShould
{
    private static readonly TimeSpan SuggestionTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task ListTheProvidersInTheCollectionTheViewBindsBeforeActivation()
    {
        // Caliburn.Micro 4 conductors bind the view of a new active item before activating, and so initializing, it.
        var provider = Substitute.For<IApiClient>();
        var viewModel = Create(provider, Substitute.For<IMonitorStreamsModel>());

        var bound = viewModel.ApiClients;
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

        Assert.NotNull(bound);
        Assert.Contains(provider, bound);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DropAFailedFollowChangeOnceThePageIsLeft(bool followed)
    {
        // The error message needs the page's view, which is gone once the user has left the page.
        var provider = Substitute.For<IApiClient>();
        var channel = new ChannelIdentifier(provider, "channel");
        var stream = new LivestreamModel("channel", channel);
        var streams = Substitute.For<IMonitorStreamsModel>();
        var followedStreams = new ObservableList<LivestreamModel>();
        if (followed) followedStreams.Add(stream);
        streams.Livestreams.Returns(followedStreams);
        var request = new TaskCompletionSource();
        streams.AddLivestream(channel, Arg.Any<IUserDialogs>()).Returns(request.Task);
        streams.RemoveLivestream(channel, Arg.Any<IUserDialogs>()).Returns(request.Task);
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

        var click = viewModel.ToggleFollow(new TopStreamResult(stream, channel) { IsMonitored = followed });
        await ((IDeactivate)viewModel).DeactivateAsync(close: true, CancellationToken.None);
        request.SetException(new InvalidOperationException("The provider is unavailable."));

        await click;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendTheGameFilterOnlyWhenTheProviderSupportsIt(bool supportsGameFilter)
    {
        const string Game = "Example game";
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        provider.HasTopStreamGameFilterSupport.Returns(supportsGameFilter);
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(new TopStreamsResponse());
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        viewModel.GameName = Game;
        viewModel.ApplyGameFilter();
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

        await viewModel.RefreshItems();

        var expectedGame = supportsGameFilter ? Game : null;
        await provider.Received(1).GetTopStreams(Arg.Is<TopStreamQuery>(query => query.GameName == expectedGame));
        Assert.Equal(Game, viewModel.GameName);
    }

    [Fact]
    public async Task RequestOneFullGridOfTopStreamsPerPage()
    {
        const int PageSize = 30;
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        var results = Enumerable.Range(0, PageSize).Select(i => new LivestreamModel($"stream-{i}", new ChannelIdentifier(provider, $"channel-{i}")));
        var response = new TopStreamsResponse { LivestreamModels = results.ToList(), HasNextPage = true };
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(response);
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);

        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

        // The first page loads when the view loads; tests have no view, so load it as the refresh button does.
        await viewModel.RefreshItems();

        Assert.Equal(PageSize, viewModel.ItemsPerPage);
        await provider.Received(1).GetTopStreams(Arg.Is<TopStreamQuery>(query => query.Skip == 0 && query.Take == PageSize));
        Assert.Equal(PageSize, viewModel.Items.Count);
        Assert.True(viewModel.CanNext);

        viewModel.Next();

        await provider.Received(1).GetTopStreams(Arg.Is<TopStreamQuery>(query => query.Skip == PageSize && query.Take == PageSize));
    }

    [Fact]
    public async Task GoBackToTheFirstPageWhenTheGameFilterChanges()
    {
        const string Game = "Example game";
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        provider.HasTopStreamGameFilterSupport.Returns(true);
        provider.GetKnownGameNames(Arg.Any<string>()).Returns(new List<KnownGame> { new() { GameName = Game } });
        var filteredRequest = new TaskCompletionSource<TopStreamQuery>(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(call =>
        {
            var query = call.Arg<TopStreamQuery>();
            if (query.GameName == Game) filteredRequest.TrySetResult(query);
            return new TopStreamsResponse();
        });
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
        viewModel.Page = 3;

        viewModel.GameName = Game;
        viewModel.ApplyGameFilter();

        var query = await filteredRequest.Task.WaitAsync(SuggestionTimeout);
        Assert.Equal(0, query.Skip);
        Assert.Equal(1, viewModel.Page);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendTheSavedLanguageOnlyWhenTheProviderSupportsIt(bool supportsLanguageFilter)
    {
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        provider.HasTopStreamLanguageFilterSupport.Returns(supportsLanguageFilter);
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(new TopStreamsResponse());
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var settings = Substitute.For<ISettingsHandler>();
        settings.Settings.Returns(new Settings { TopStreamsLanguage = "de" });
        var viewModel = Create(provider, streams, settings: settings);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

        await viewModel.RefreshItems();

        var expectedLanguage = supportsLanguageFilter ? "de" : null;
        await provider.Received(1).GetTopStreams(Arg.Is<TopStreamQuery>(query => query.Language == expectedLanguage));
        Assert.Equal("German", viewModel.LanguageName);
    }

    [Fact]
    public async Task SaveAChosenLanguageAndGoBackToTheFirstPage()
    {
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        provider.HasTopStreamLanguageFilterSupport.Returns(true);
        var filteredRequest = new TaskCompletionSource<TopStreamQuery>(TaskCreationOptions.RunContinuationsAsynchronously);
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(call =>
        {
            var query = call.Arg<TopStreamQuery>();
            if (query.Language == "el") filteredRequest.TrySetResult(query);
            return new TopStreamsResponse();
        });
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var settings = Substitute.For<ISettingsHandler>();
        settings.Settings.Returns(new Settings());
        var viewModel = Create(provider, streams, settings: settings);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
        viewModel.Page = 3;

        // A partly typed name stays in the box and changes nothing, even when applied.
        viewModel.LanguageName = "gre";
        viewModel.ApplyLanguageFilter();
        Assert.Equal("gre", viewModel.LanguageName);
        Assert.Null(settings.Settings.TopStreamsLanguage);
        Assert.Equal(3, viewModel.Page);

        viewModel.LanguageName = "greek";
        viewModel.ApplyLanguageFilter();

        var query = await filteredRequest.Task.WaitAsync(SuggestionTimeout);
        Assert.Equal(0, query.Skip);
        Assert.Equal(1, viewModel.Page);
        Assert.Equal("Greek", viewModel.LanguageName);
        Assert.Equal("el", settings.Settings.TopStreamsLanguage);
        settings.Received(1).SaveSettings();

        viewModel.LanguageName = "Gr";
        viewModel.CancelLanguageFilterEdit();

        Assert.Equal("Greek", viewModel.LanguageName);
    }

    [Fact]
    public async Task ApplyTheGameFilterOnlyWhenAsked()
    {
        const string Game = "Example game";
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        provider.HasTopStreamGameFilterSupport.Returns(true);
        provider.GetKnownGameNames(Arg.Any<string>()).Returns(new List<KnownGame>());
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(new TopStreamsResponse());
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

        // Typing, even past the suggestion pause, leaves the list alone.
        viewModel.GameName = "Exam";
        await Task.Delay(TimeSpan.FromMilliseconds(400));
        await provider.DidNotReceive().GetTopStreams(Arg.Any<TopStreamQuery>());

        viewModel.GameName = Game;
        viewModel.ApplyGameFilter();
        viewModel.ApplyGameFilter();
        await provider.Received(1).GetTopStreams(Arg.Is<TopStreamQuery>(query => query.GameName == Game));

        // Escape puts the filter in use back; a reload still uses it.
        viewModel.GameName = "Other";
        viewModel.CancelGameFilterEdit();
        Assert.Equal(Game, viewModel.GameName);
        await viewModel.RefreshItems();
        await provider.Received(2).GetTopStreams(Arg.Is<TopStreamQuery>(query => query.GameName == Game));
        await provider.DidNotReceive().GetTopStreams(Arg.Is<TopStreamQuery>(query => query.GameName == "Exam" || query.GameName == "Other"));
    }

    [Fact]
    public async Task KeepOnlyTheLatestTopStreamResponse()
    {
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        var oldRequest = new TaskCompletionSource<TopStreamsResponse>();
        var currentRequest = new TaskCompletionSource<TopStreamsResponse>();
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(oldRequest.Task, currentRequest.Task);
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

        var oldQuery = viewModel.RefreshItems();
        var currentQuery = viewModel.RefreshItems();
        var channel = new ChannelIdentifier(provider, "old");
        oldRequest.SetResult(new TopStreamsResponse { LivestreamModels = [new LivestreamModel("old", channel)] });
        await oldQuery;

        Assert.True(viewModel.LoadingItems);
        Assert.Empty(viewModel.Items);

        var currentChannel = new ChannelIdentifier(provider, "current");
        var currentStream = new LivestreamModel("current", currentChannel);
        currentRequest.SetResult(new TopStreamsResponse { LivestreamModels = [currentStream] });
        await currentQuery;

        Assert.Same(currentStream, Assert.Single(viewModel.Items).LivestreamModel);
        Assert.False(viewModel.LoadingItems);
    }

    [Fact]
    public void DiscardSuggestionsFromBeforeAProviderRoundTrip()
    {
        var provider = Substitute.For<IApiClient>();
        provider.HasTopStreamGameFilterSupport.Returns(true);
        var oldRequest = new TaskCompletionSource<List<KnownGame>>();
        var currentGames = new List<KnownGame> { new() { GameName = "Current game" } };
        provider.GetKnownGameNames(null).Returns(oldRequest.Task, Task.FromResult(currentGames));
        var otherProvider = Substitute.For<IApiClient>();
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);

        try
        {
            var viewModel = Create(provider, Substitute.For<IMonitorStreamsModel>());
            viewModel.SelectedApiClient = otherProvider;
            viewModel.SelectedApiClient = provider;
            oldRequest.SetResult([new KnownGame { GameName = "Stale game" }]);

            Assert.Equal(["Current game"], viewModel.PossibleGameNames);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    [Fact]
    public async Task LoadDefaultSuggestionsWhenClearingAnUnresolvedGameFilter()
    {
        const string DefaultGame = "Default game";
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        provider.HasTopStreamGameFilterSupport.Returns(true);
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(new TopStreamsResponse());
        var oldRequest = new TaskCompletionSource<List<KnownGame>>();
        var currentGames = new List<KnownGame> { new() { GameName = DefaultGame } };
        provider.GetKnownGameNames(null).Returns(oldRequest.Task, Task.FromResult(currentGames));
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        var suggestionsLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PossibleGameNames.CollectionChanged += (_, _) =>
        {
            if (viewModel.PossibleGameNames.Contains(DefaultGame)) suggestionsLoaded.TrySetResult();
        };

        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
        viewModel.GameName = "Transient filter";
        viewModel.GameName = "";
        oldRequest.SetResult([new KnownGame { GameName = "Stale game" }]);

        await suggestionsLoaded.Task.WaitAsync(SuggestionTimeout);
        Assert.Equal([DefaultGame], viewModel.PossibleGameNames);
    }

    [Fact]
    public async Task KeepTypedSuggestionsWhenTheViewFinishesLoading()
    {
        const string Search = "Example";
        const string Match = "Example game";
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        provider.HasTopStreamGameFilterSupport.Returns(true);
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(new TopStreamsResponse());
        var lateDefaults = new TaskCompletionSource<List<KnownGame>>();
        var emptyDefaults = Task.FromResult(new List<KnownGame>());
        provider.GetKnownGameNames(null).Returns(emptyDefaults, lateDefaults.Task);
        var searchStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var searchResults = new TaskCompletionSource<List<KnownGame>>();
        provider.GetKnownGameNames(Search).Returns(_ =>
        {
            searchStarted.SetResult();
            return searchResults.Task;
        });

        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        var suggestionsLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        viewModel.PossibleGameNames.CollectionChanged += (_, _) =>
        {
            if (viewModel.PossibleGameNames.Contains(Match)) suggestionsLoaded.TrySetResult();
        };

        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
        viewModel.GameName = Search;
        await searchStarted.Task.WaitAsync(SuggestionTimeout);
        await viewModel.LoadTopStreams();

        searchResults.SetResult([new KnownGame { GameName = Match }]);
        await suggestionsLoaded.Task.WaitAsync(SuggestionTimeout);
        lateDefaults.SetResult([new KnownGame { GameName = "Late default" }]);

        await provider.Received(1).GetKnownGameNames(null);
        Assert.Equal([Match], viewModel.PossibleGameNames);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BrowseVodsOnlyForASupportedProvider(bool supportsVods)
    {
        var provider = Substitute.For<IApiClient>();
        provider.HasVodViewerSupport.Returns(supportsVods);
        var navigation = Substitute.For<INavigationService>();
        var viewModel = Create(provider, Substitute.For<IMonitorStreamsModel>(), navigation);
        var channel = new ChannelIdentifier(provider, "channel");
        var stream = new LivestreamModel("channel", channel);

        viewModel.GotoVodViewer(new TopStreamResult(stream, channel));

        navigation.Received(supportsVods ? 1 : 0).NavigateTo(Arg.Any<Action<VodListViewModel>>());
    }

    [Fact]
    public void ApplyANotificationChoiceToTheFollowedStream()
    {
        var provider = Substitute.For<IApiClient>();
        provider.ApiName.Returns(TwitchApiClient.API_NAME);
        var channel = new ChannelIdentifier(provider, "channel");
        var followed = new LivestreamModel("channel", channel);
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel> { followed });
        var viewModel = Create(provider, streams);
        var topStream = new TopStreamResult(new LivestreamModel("channel", channel), channel);

        viewModel.ToggleNotify(topStream);

        Assert.True(followed.DontNotify);

        viewModel.ToggleNotify(topStream);

        Assert.False(followed.DontNotify);
    }

    [Fact]
    public void OfferToUnfollowAFollowedStream()
    {
        var channel = new ChannelIdentifier(Substitute.For<IApiClient>(), "channel");
        var topStream = new TopStreamResult(new LivestreamModel("channel", channel), channel);
        var changed = new List<string>();
        topStream.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.Equal("Follow", topStream.FollowActionText);

        topStream.IsMonitored = true;

        Assert.Equal("Unfollow", topStream.FollowActionText);
        Assert.Contains(nameof(TopStreamResult.FollowActionText), changed);
    }

    [Fact]
    public async Task ReplaceTheTilesOnAnAutomaticRefreshWithoutClearingThemFirst()
    {
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        var oldStream = new LivestreamModel("old", new ChannelIdentifier(provider, "old"));
        var newStream = new LivestreamModel("new", new ChannelIdentifier(provider, "new"));
        var refresh = new TaskCompletionSource<TopStreamsResponse>();
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(
            Task.FromResult(new TopStreamsResponse { LivestreamModels = [oldStream] }), refresh.Task);
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
        await viewModel.RefreshItems();

        var tile = Assert.Single(viewModel.Items);
        var changed = new List<string>();
        tile.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        var autoRefresh = viewModel.AutoRefresh();

        // The old tiles stay, without the loading ring, until the new ones arrive.
        Assert.False(viewModel.LoadingItems);
        Assert.Same(oldStream, Assert.Single(viewModel.Items).LivestreamModel);

        refresh.SetResult(new TopStreamsResponse { LivestreamModels = [newStream] });
        await autoRefresh;

        // The same result is kept and shows the new stream, so the view keeps the tile and its picture.
        Assert.Same(tile, Assert.Single(viewModel.Items));
        Assert.Same(newStream, tile.LivestreamModel);
        Assert.Same(newStream.ChannelIdentifier, tile.ChannelIdentifier);
        Assert.Contains(nameof(TopStreamResult.LivestreamModel), changed);
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(2, 3)]
    public async Task KeepTheTilesInPlaceWhenAnAutomaticRefreshChangesThePageLength(int before, int after)
    {
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        List<LivestreamModel> Page(string prefix, int count) =>
            Enumerable.Range(0, count).Select(i => new LivestreamModel($"{prefix}{i}", new ChannelIdentifier(provider, $"{prefix}{i}"))).ToList();
        // Built before the setup: creating a channel reads the provider substitute, which would disturb Returns.
        var oldStreams = Page("old", before);
        var newStreams = Page("new", after);
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(
            new TopStreamsResponse { LivestreamModels = oldStreams },
            new TopStreamsResponse { LivestreamModels = newStreams });
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
        await viewModel.RefreshItems();
        var oldTiles = viewModel.Items.ToList();

        await viewModel.AutoRefresh();

        Assert.Equal(newStreams, viewModel.Items.Select(x => x.LivestreamModel));
        var kept = Math.Min(before, after);
        Assert.Equal(oldTiles.Take(kept), viewModel.Items.Take(kept));
    }

    [Fact]
    public async Task HoldTheRefreshWhileAFollowChangeIsRunningAndRunItSoonAfter()
    {
        // The follow change sets the followed state on its result once it ends, so that result must keep its stream.
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        var oldStream = new LivestreamModel("old", new ChannelIdentifier(provider, "old"));
        var newStream = new LivestreamModel("new", new ChannelIdentifier(provider, "new"));
        var refresh = new TaskCompletionSource<TopStreamsResponse>();
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(
            Task.FromResult(new TopStreamsResponse { LivestreamModels = [oldStream] }), refresh.Task);
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
        await viewModel.RefreshItems();
        Assert.Equal(Constants.RefreshPollingTime, viewModel.NextAutoRefreshIn);

        // A follow change starting during the request keeps the response from being applied.
        var autoRefresh = viewModel.AutoRefresh();
        var tile = Assert.Single(viewModel.Items);
        tile.IsBusy = true;
        refresh.SetResult(new TopStreamsResponse { LivestreamModels = [newStream] });
        await autoRefresh;

        Assert.Same(oldStream, tile.LivestreamModel);
        var retryDelay = Assert.NotNull(viewModel.NextAutoRefreshIn);
        Assert.True(retryDelay < Constants.RefreshPollingTime);

        // While it runs, no request is made; the refresh stays due and checks again soon.
        await viewModel.AutoRefresh();
        await provider.Received(2).GetTopStreams(Arg.Any<TopStreamQuery>());
        Assert.Equal(retryDelay, viewModel.NextAutoRefreshIn);

        // Once it has ended, the next check refreshes and a full interval follows.
        tile.IsBusy = false;
        await viewModel.AutoRefresh();

        await provider.Received(3).GetTopStreams(Arg.Any<TopStreamQuery>());
        Assert.Same(newStream, tile.LivestreamModel);
        Assert.Equal(Constants.RefreshPollingTime, viewModel.NextAutoRefreshIn);
    }

    [Fact]
    public async Task KeepTheTilesWithoutAnErrorMessageWhenAnAutomaticRefreshFails()
    {
        // An error message would need the page's view, which tests do not have, so showing one would fail the test.
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(true);
        var stream = new LivestreamModel("old", new ChannelIdentifier(provider, "old"));
        provider.GetTopStreams(Arg.Any<TopStreamQuery>()).Returns(
            Task.FromResult(new TopStreamsResponse { LivestreamModels = [stream] }),
            Task.FromException<TopStreamsResponse>(new InvalidOperationException("The provider is unavailable.")));
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
        await viewModel.RefreshItems();

        await viewModel.AutoRefresh();

        Assert.Same(stream, Assert.Single(viewModel.Items).LivestreamModel);
        await provider.Received(2).GetTopStreams(Arg.Any<TopStreamQuery>());
    }

    [Fact]
    public async Task SkipAnAutomaticRefreshThatWouldNeedAnAuthorization()
    {
        var provider = Substitute.For<IApiClient>();
        provider.IsAuthorized.Returns(false);
        var streams = Substitute.For<IMonitorStreamsModel>();
        streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
        var viewModel = Create(provider, streams);
        await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

        await viewModel.AutoRefresh();

        await provider.DidNotReceive().Authorize(Arg.Any<IUserDialogs>());
        await provider.DidNotReceive().GetTopStreams(Arg.Any<TopStreamQuery>());
    }

    private static TopStreamsViewModel Create(
        IApiClient provider, IMonitorStreamsModel streams, INavigationService navigation = null, ISettingsHandler settings = null)
    {
        provider.HasTopStreamsSupport.Returns(true);
        var factory = Substitute.For<IApiClientFactory>();
        factory.GetAll().Returns([provider]);
        if (settings == null)
        {
            settings = Substitute.For<ISettingsHandler>();
            settings.Settings.Returns(new Settings());
        }
        var launcher = new StreamLauncher(settings, Substitute.For<IWindowManager>());

        return new TopStreamsViewModel(
            monitorStreamsModel: streams,
            settingsHandler: settings,
            streamLauncher: launcher,
            navigationService: navigation ?? Substitute.For<INavigationService>(),
            apiClientFactory: factory)
        {
            SelectedApiClient = provider,
        };
    }
}
