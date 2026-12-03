using System;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using Livestream.Monitor.Core;
using Livestream.Monitor.Core.Settings;
using Livestream.Monitor.Model;
using Livestream.Monitor.Model.ApiClients;
using Livestream.Monitor.Model.Monitoring;
using Livestream.Monitor.Tests.TestFramework;
using Livestream.Monitor.WPF.Model;
using Livestream.Monitor.WPF.ViewModels;
using NSubstitute;
using Xunit;
using INavigationService = Livestream.Monitor.WPF.Core.INavigationService;

namespace Livestream.Monitor.Tests.ViewModels;

public class LivestreamListViewModelShould
{
    [Fact]
    public async Task KeepAutoRefreshingAfterActivationRefreshesStaleStreams()
    {
        await StaThread.Run(async () =>
        {
            // The first activation refreshes at once and then keeps polling.
            var streams = Substitute.For<IMonitorStreamsModel>();
            streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
            streams.LastRefreshTime.Returns(DateTimeOffset.MinValue);
            streams.RefreshLivestreams().Returns(Task.CompletedTask);
            var settings = Substitute.For<ISettingsHandler>();
            settings.Settings.Returns(new Settings());
            var launcher = new StreamLauncher(settings, Substitute.For<IWindowManager>());
            var navigation = Substitute.For<INavigationService>();
            var viewModel = new LivestreamListViewModel(
                monitorStreamsModel: streams,
                filterModel: new FilterModel(),
                streamLauncher: launcher,
                navigationService: navigation,
                settingsHandler: settings);

            await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);

            await streams.Received(1).RefreshLivestreams();
            Assert.True(viewModel.IsActive);
            Assert.True(viewModel.IsAutoRefreshing);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenTheVodBrowserWhenAnOfflineStreamIsDoubleClicked(bool supportsVods)
    {
        await StaThread.Run(async () =>
        {
            var provider = Substitute.For<IApiClient>();
            provider.HasVodViewerSupport.Returns(supportsVods);
            var channel = new ChannelIdentifier(provider, "channel");
            var stream = new LivestreamModel("channel", channel);
            var streams = Substitute.For<IMonitorStreamsModel>();
            streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
            streams.SelectedLivestream.Returns(stream);
            var settings = Substitute.For<ISettingsHandler>();
            settings.Settings.Returns(new Settings());
            var navigation = Substitute.For<INavigationService>();
            var viewModel = new LivestreamListViewModel(
                monitorStreamsModel: streams,
                filterModel: new FilterModel(),
                streamLauncher: new StreamLauncher(settings, Substitute.For<IWindowManager>()),
                navigationService: navigation,
                settingsHandler: settings);

            await viewModel.OpenStream();

            navigation.Received(supportsVods ? 1 : 0).NavigateTo(Arg.Any<Action<VodListViewModel>>());
        });
    }

    [Fact]
    public async Task KeepPollingWhileAnotherPageIsShownUntilClosed()
    {
        await StaThread.Run(async () =>
        {
            // Notifications depend on the polling, so opening Top Streams or VODs must not stop it.
            var streams = Substitute.For<IMonitorStreamsModel>();
            streams.Livestreams.Returns(new ObservableList<LivestreamModel>());
            streams.LastRefreshTime.Returns(DateTimeOffset.MinValue);
            streams.RefreshLivestreams().Returns(Task.CompletedTask);
            var settings = Substitute.For<ISettingsHandler>();
            settings.Settings.Returns(new Settings());
            var viewModel = new LivestreamListViewModel(
                monitorStreamsModel: streams,
                filterModel: new FilterModel(),
                streamLauncher: new StreamLauncher(settings, Substitute.For<IWindowManager>()),
                navigationService: Substitute.For<INavigationService>(),
                settingsHandler: settings);

            await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
            await ((IDeactivate)viewModel).DeactivateAsync(close: false, CancellationToken.None);
            Assert.True(viewModel.IsAutoRefreshing);

            // Returning to the list does not refresh again; the polling already keeps it current.
            await ((IActivate)viewModel).ActivateAsync(CancellationToken.None);
            await streams.Received(1).RefreshLivestreams();
            Assert.True(viewModel.IsAutoRefreshing);

            await ((IDeactivate)viewModel).DeactivateAsync(close: true, CancellationToken.None);
            Assert.False(viewModel.IsAutoRefreshing);
        });
    }
}
