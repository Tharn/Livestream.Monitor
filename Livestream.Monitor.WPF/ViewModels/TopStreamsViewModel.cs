using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Caliburn.Micro;
using ExternalAPIs;
using Livestream.Monitor.Core.UI;
using Livestream.Monitor.Core;
using Livestream.Monitor.Core.Settings;
using Livestream.Monitor.Model;
using Livestream.Monitor.Model.ApiClients;
using Livestream.Monitor.Model.Monitoring;
using Livestream.Monitor.WPF.Core;
using Livestream.Monitor.WPF.Core.UI;
using Livestream.Monitor.WPF.Model;
using INavigationService = Livestream.Monitor.WPF.Core.INavigationService;

namespace Livestream.Monitor.WPF.ViewModels
{
    public class TopStreamsViewModel : PagingConductor<TopStreamResult>
    {
        // Pause in typing before game suggestions are looked up.
        private const int GameSuggestionDelayMilliseconds = 250;

        // How soon a held-back automatic refresh checks again whether it may run.
        private static readonly TimeSpan HeldRetryDelay = TimeSpan.FromSeconds(1);

        private readonly IMonitorStreamsModel monitorStreamsModel;
        private readonly ISettingsHandler settingsHandler;
        private readonly StreamLauncher streamLauncher;
        private readonly INavigationService navigationService;
        private readonly IApiClientFactory apiClientFactory;
        private readonly DispatcherTimer autoRefreshTimer;

        private Window window;
        private bool autoRefreshDue;
        private bool hasNextPage;
        private int gameFilterGeneration;
        private string appliedGameName;
        private int queryGeneration;

        #region Design time constructor

        public TopStreamsViewModel()
        {
            if (!Execute.InDesignMode)
                throw new InvalidOperationException("Constructor only accessible from design time");

            Items.Add(new TopStreamResult());
        }

        #endregion

        public TopStreamsViewModel(
            IMonitorStreamsModel monitorStreamsModel,
            ISettingsHandler settingsHandler,
            StreamLauncher streamLauncher,
            INavigationService navigationService,
            IApiClientFactory apiClientFactory)
            : base(settingsHandler)
        {
            this.monitorStreamsModel = monitorStreamsModel ?? throw new ArgumentNullException(nameof(monitorStreamsModel));
            this.settingsHandler = settingsHandler ?? throw new ArgumentNullException(nameof(settingsHandler));
            this.streamLauncher = streamLauncher ?? throw new ArgumentNullException(nameof(streamLauncher));
            this.navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
            this.apiClientFactory = apiClientFactory ?? throw new ArgumentNullException(nameof(apiClientFactory));

            // Restarted after every load, so the shown page is reloaded one polling interval after it was last loaded.
            autoRefreshTimer = new DispatcherTimer { Interval = Constants.RefreshPollingTime };
            autoRefreshTimer.Tick += OnAutoRefreshTick;

            LanguageName = StreamLanguages.NameOf(LanguageCode);

            PropertyChanged += (sender, args) =>
            {
                if (args.PropertyName == nameof(Page))
                {
                    NotifyOfPropertyChange(() => CanPrevious);
                }
            };
        }

        public override bool CanPrevious => Page > 1 && !LoadingItems;

        public override bool CanNext => !LoadingItems && Items.Count == ItemsPerPage && hasNextPage;

        public bool CanRefreshItems => !LoadingItems;

        public bool LoadingItems
        {
            get;
            set
            {
                if (value == field) return;
                field = value;
                NotifyOfPropertyChange(() => LoadingItems);
                NotifyOfPropertyChange(() => CanPrevious);
                NotifyOfPropertyChange(() => CanNext);
                NotifyOfPropertyChange(() => CanRefreshItems);
            }
        }

        /// <summary>
        /// The text of the game box. Typing only updates the suggestions; Enter or picking a suggestion applies it
        /// (<see cref="ApplyGameFilter"/>).
        /// </summary>
        public string GameName
        {
            get;
            set
            {
                if (value == field) return;
                field = value;
                var generation = ++gameFilterGeneration;
                NotifyOfPropertyChange(() => GameName);
                if (IsActive) _ = UpdateGameSuggestionsAfterTyping(generation);
            }
        }

        /// <summary>The names offered in the language box: "All languages", then every language by name.</summary>
        public IReadOnlyList<string> LanguageNames => StreamLanguages.Names;

        /// <summary>
        /// The text of the language box. Enter or picking a language applies it (<see cref="ApplyLanguageFilter"/>);
        /// until then, and when it matches no language, it may differ from the filter in use.
        /// </summary>
        public string LanguageName
        {
            get;
            set => Set(ref field, value);
        }

        public BindableCollection<string> PossibleGameNames
        {
            get;
            set => Set(ref field, value);
        } = new();

        public bool ExpandPossibleGames
        {
            get;
            set => Set(ref field, value);
        }

        // Filled, not replaced: Caliburn.Micro 4 binds the view before initializing this screen.
        public BindableCollection<IApiClient> ApiClients { get; } = new();

        public IApiClient SelectedApiClient
        {
            get;
            set
            {
                if (Equals(value, field)) return;
                field = value;
                gameFilterGeneration++;
                NotifyOfPropertyChange(() => SelectedApiClient);
                MovePage();
                InitializeKnownGames();
            }
        }

        public async Task RefreshItems()
        {
            await EnsureItems();
        }

        public async Task OpenStream(TopStreamResult stream)
        {
            if (stream == null) return;

            await streamLauncher.OpenStream(stream.LivestreamModel, this);
        }

        public async Task OpenStreamInBrowser(TopStreamResult stream)
        {
            if (stream == null) return;

            var streamUrl = await stream.LivestreamModel.GetStreamUrl();
            Process.Start(new ProcessStartInfo(streamUrl) { UseShellExecute = true });
        }

        public async Task OpenChat(TopStreamResult stream)
        {
            if (stream?.LivestreamModel is not { ApiClient.HasChatSupport: true } livestream) return;

            await streamLauncher.OpenChat(livestream, this);
        }

        public void GotoVodViewer(TopStreamResult stream)
        {
            if (stream?.LivestreamModel is not { ApiClient.HasVodViewerSupport: true } livestream) return;

            navigationService.NavigateTo<VodListViewModel>(vm =>
            {
                vm.SelectedApiClient = livestream.ApiClient;
                vm.StreamDisplayName = livestream.ChannelIdentifier.DisplayName;
            });
        }

        public async Task CopyStreamUrl(TopStreamResult stream)
        {
            // clipboard.SetDataObject can sometimes fail due to a WPF bug, at least don't crash the app if this happens
            try
            {
                var streamUrl = await stream.LivestreamModel.GetStreamUrl();
                Clipboard.SetDataObject(streamUrl);
            }
            catch (Exception e)
            {
                await this.ShowMessageAsync("Error copying URL", $"An error occurred attempting to copy the URL: {e.ExtractErrorMessage()}");
            }
        }

        public void ToggleNotify(TopStreamResult stream)
        {
            if (stream == null) return;

            var livestream = stream.LivestreamModel;
            settingsHandler.Settings.ToggleNotify(livestream);

            // The followed list has its own rows for the channel.
            var followedRows = monitorStreamsModel.Livestreams.Where(x => Equals(x.ChannelIdentifier, livestream.ChannelIdentifier));
            foreach (var row in followedRows.ToList()) row.DontNotify = livestream.DontNotify;
        }

        public async Task ToggleFollow(TopStreamResult topStreamResult)
        {
            if (topStreamResult.IsBusy) return;
            topStreamResult.IsBusy = true;

            if (topStreamResult.IsMonitored)
            {
                await UnmonitorStream(topStreamResult);
            }
            else
            {
                await MonitorStream(topStreamResult);
            }

            topStreamResult.IsBusy = false;
        }

        /// <summary>Uses the game box text as the filter (empty for every game) and shows its first page.</summary>
        public void ApplyGameFilter()
        {
            var game = string.IsNullOrWhiteSpace(GameName) ? null : GameName.Trim();
            if (game == appliedGameName) return;

            appliedGameName = game;
            ShowFirstPage();
        }

        /// <summary>Puts the game filter in use back into the game box.</summary>
        public void CancelGameFilterEdit()
        {
            GameName = appliedGameName ?? string.Empty;
        }

        /// <summary>
        /// Uses the language box text as the filter when it names a language (or "All languages", or nothing), saves
        /// it and shows its first page. Other text stays in the box and changes nothing.
        /// </summary>
        public void ApplyLanguageFilter()
        {
            if (!StreamLanguages.TryParse(LanguageName, out var code)) return;

            LanguageName = StreamLanguages.NameOf(code);
            if (code == LanguageCode) return;

            settingsHandler.Settings.TopStreamsLanguage = code;
            settingsHandler.SaveSettings();
            ShowFirstPage();
        }

        /// <summary>Puts the language filter in use back into the language box.</summary>
        public void CancelLanguageFilterEdit()
        {
            LanguageName = StreamLanguages.NameOf(LanguageCode);
        }

        public void GameBoxKeyDown(KeyEventArgs e) => FilterBoxInput.OnKeyDown(e, ApplyGameFilter, CancelGameFilterEdit);

        public void GameBoxMouseUp(MouseButtonEventArgs e) => FilterBoxInput.OnMouseUp(e, ApplyGameFilter);

        public void LanguageBoxKeyDown(KeyEventArgs e) => FilterBoxInput.OnKeyDown(e, ApplyLanguageFilter, CancelLanguageFilterEdit);

        public void LanguageBoxMouseUp(MouseButtonEventArgs e) => FilterBoxInput.OnMouseUp(e, ApplyLanguageFilter);

        // HACK to avoid combobox auto selecting all text on opening, resulting in the user deleting what they just typed
        public void DropDownOpened(object sender)
        {
            var comboBox = sender as ComboBox;
            if (comboBox?.Text == null) return;
            TextBox textBox = comboBox.Template.FindName("PART_EditableTextBox", comboBox) as TextBox;
            if (textBox == null) return;
            textBox.SelectionStart = comboBox.Text.Length;
            textBox.SelectionLength = 0;
        }

        protected override async Task OnInitializeAsync(CancellationToken cancellationToken)
        {
            ApiClients.AddRange(apiClientFactory.GetAll().Where(x => x.HasTopStreamsSupport));

            if (SelectedApiClient == null)
                SelectedApiClient = apiClientFactory.Get<TwitchApiClient>();
            await base.OnInitializeAsync(cancellationToken);
        }

        protected override async void OnViewLoaded(object view)
        {
            if (Execute.InDesignMode) return;

            AttachWindow(view as DependencyObject);
            await LoadTopStreams();
            base.OnViewLoaded(view);
        }

        protected override async Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
        {
            autoRefreshTimer?.Stop();
            autoRefreshDue = false;
            if (window != null) window.StateChanged -= OnWindowStateChanged;
            window = null;
            await base.OnDeactivateAsync(close, cancellationToken);
        }

        /// <summary>The time until the timer next tries an automatic refresh, or null when it is stopped.</summary>
        internal TimeSpan? NextAutoRefreshIn => autoRefreshTimer?.IsEnabled == true ? autoRefreshTimer.Interval : null;

        /// <summary>
        /// Reloads the shown page without clearing it first, keeping the old tiles if the load fails. A refresh that
        /// something holds back stays due and runs soon after it is released.
        /// </summary>
        internal async Task AutoRefresh()
        {
            // A load in progress schedules the next refresh when it ends.
            if (!IsActive || LoadingItems) return;

            // Only a load the user starts may ask to sign in, and that load refreshes the page anyway.
            if (SelectedApiClient?.IsAuthorized != true)
            {
                RestartAutoRefresh();
                return;
            }

            autoRefreshDue = true;

            // Restoring the window runs the refresh.
            if (IsWindowHidden) return;

            if (IsAutoRefreshHeld)
            {
                ScheduleAutoRefresh(HeldRetryDelay);
                return;
            }

            autoRefreshDue = false;
            await EnsureItems(background: true);
        }

        private void AttachWindow(DependencyObject view)
        {
            if (view == null || !IsActive) return;

            window = Window.GetWindow(view);
            if (window != null) window.StateChanged += OnWindowStateChanged;
        }

        // Minimizing hides the window to the tray.
        private bool IsWindowHidden => window != null && (window.WindowState == WindowState.Minimized || !window.IsVisible);

        // An open right-click menu holds the mouse capture, and replacing its tile's content would act on another
        // stream. A follow change in progress sets the followed state on its tile when it ends, so the tile must keep
        // its stream. Mouse capture is only checked with a window, which tests do not have.
        private bool IsAutoRefreshHeld => IsFollowChangeRunning || (window != null && Mouse.Captured != null);

        private bool IsFollowChangeRunning => Items.Any(x => x.IsBusy);

        private async void OnAutoRefreshTick(object sender, EventArgs e)
        {
            autoRefreshTimer.Stop();
            await AutoRefresh();
        }

        private async void OnWindowStateChanged(object sender, EventArgs e)
        {
            if (autoRefreshDue && !IsWindowHidden) await AutoRefresh();
        }

        /// <summary>Waits a full interval from now, as after every load.</summary>
        private void RestartAutoRefresh()
        {
            autoRefreshDue = false;
            ScheduleAutoRefresh(Constants.RefreshPollingTime);
        }

        private void ScheduleAutoRefresh(TimeSpan delay)
        {
            if (autoRefreshTimer == null || !IsActive) return;

            autoRefreshTimer.Stop();
            autoRefreshTimer.Interval = delay;
            autoRefreshTimer.Start();
        }

        internal async Task LoadTopStreams()
        {
            hasNextPage = false;
            await EnsureItems();
            if (string.IsNullOrWhiteSpace(GameName) && PossibleGameNames.Count == 0) InitializeKnownGames();
        }

        private async void InitializeKnownGames()
        {
            var provider = SelectedApiClient;
            var generation = gameFilterGeneration;
            ReplaceGameSuggestions([]);

            if (provider?.HasTopStreamGameFilterSupport != true)
            {
                ExpandPossibleGames = false;
                return;
            }

            try
            {
                var games = await provider.GetKnownGameNames(null);
                if (generation != gameFilterGeneration) return;

                ReplaceGameSuggestions(games);
            }
            catch
            {
            }
        }

        private async Task UnmonitorStream(TopStreamResult topStreamResult)
        {
            try
            {
                var livestreamModel = monitorStreamsModel.Livestreams.FirstOrDefault(x => Equals(x, topStreamResult.LivestreamModel));

                if (livestreamModel != null)
                {
                    await monitorStreamsModel.RemoveLivestream(livestreamModel.ChannelIdentifier, new WpfDialogs(this));
                }
                topStreamResult.IsMonitored = false;
            }
            catch (Exception ex)
            {
                // A page left during the request no longer has a view to show the error in.
                if (IsActive) await this.ShowMessageAsync("Error Removing Livestream", ex.ExtractErrorMessage());
            }
        }

        private async Task MonitorStream(TopStreamResult topStreamResult)
        {
            try
            {
                await monitorStreamsModel.AddLivestream(topStreamResult.ChannelIdentifier, new WpfDialogs(this));
                topStreamResult.IsMonitored = true;
            }
            catch (Exception ex)
            {
                // A page left during the request no longer has a view to show the error in.
                if (IsActive) await this.ShowMessageAsync("Error Adding Livestream", ex.ExtractErrorMessage());
            }
        }

        protected override async void MovePage()
        {
            if (!IsActive) return;

            await EnsureItems();
            base.MovePage();
        }

        // Makes sure the items collection is populated with items for the current page.
        // A background load keeps the current tiles until the new ones arrive and reports no errors.
        private async Task EnsureItems(bool background = false)
        {
            if (!IsActive) return;

            var generation = ++queryGeneration;
            var provider = SelectedApiClient;

            var heldBack = false;
            if (!background) LoadingItems = true;

            try
            {
                if (!background) Items.Clear();

                if (!provider.IsAuthorized) await provider.Authorize(new WpfDialogs(this));
                if (!IsCurrent()) return;

                var topStreamsQuery = new TopStreamQuery
                {
                    GameName = provider.HasTopStreamGameFilterSupport ? appliedGameName : null,
                    Language = provider.HasTopStreamLanguageFilterSupport ? LanguageCode : null,
                    Skip = (Page - 1) * ItemsPerPage,
                    Take = ItemsPerPage,
                };
                var response = await provider.GetTopStreams(topStreamsQuery);
                if (!IsCurrent()) return;

                var monitoredStreams = monitorStreamsModel.Livestreams;

                var topStreamResults = new List<TopStreamResult>();
                foreach (var livestreamModel in response.LivestreamModels)
                {
                    var topStreamResult = new TopStreamResult(livestreamModel, livestreamModel.ChannelIdentifier);
                    topStreamResult.IsMonitored = monitoredStreams.Any(x => Equals(x, livestreamModel));
                    topStreamResult.LivestreamModel.SetLivestreamNotifyState(settingsHandler.Settings);

                    topStreamResults.Add(topStreamResult);
                }

                // Something started holding the refresh back during the request: try again once it is released.
                if (background && IsAutoRefreshHeld)
                {
                    heldBack = true;
                    return;
                }

                hasNextPage = response.HasNextPage;
                if (background) ReplaceItems(topStreamResults);
                else
                {
                    Items.Clear();
                    Items.AddRange(topStreamResults);
                }
                NotifyOfPropertyChange(() => CanNext);
            }
            catch (Exception ex)
            {
                if (!IsCurrent() || background) return;

                var message =
                    $"Error getting top streams from '{PlatformNames.GetDisplayName(provider.ApiName)}'.{Environment.NewLine}{Environment.NewLine}{ex}";

                await this.ShowMessageAsync("Error", message);
            }
            finally
            {
                if (generation == queryGeneration)
                {
                    if (!background) LoadingItems = false;
                    if (heldBack) ScheduleAutoRefresh(HeldRetryDelay);
                    else RestartAutoRefresh();
                }
            }

            // A filter change starts a new load, so only the latest load counts.
            bool IsCurrent() => IsActive && generation == queryGeneration;
        }

        /// <summary>
        /// Puts new results into the existing ones position by position, so the tiles are kept and each keeps its
        /// picture until the new one is ready. Only a page that got shorter or longer removes or adds tiles at the end.
        /// </summary>
        private void ReplaceItems(IReadOnlyList<TopStreamResult> results)
        {
            var kept = Math.Min(Items.Count, results.Count);
            for (var i = 0; i < kept; i++) Items[i].ReplaceWith(results[i]);

            for (var i = Items.Count - 1; i >= results.Count; i--) Items.RemoveAt(i);
            if (results.Count > kept) Items.AddRange(results.Skip(kept));
        }

        private async Task UpdateGameSuggestionsAfterTyping(int generation)
        {
            await Task.Delay(GameSuggestionDelayMilliseconds);
            if (!IsActive || generation != gameFilterGeneration) return;

            if (string.IsNullOrWhiteSpace(GameName) && PossibleGameNames.Count == 0) InitializeKnownGames();
            else if (!PossibleGameNames.Any(game => game.IsEqualTo(GameName))) UpdatePossibleGameNames();
        }

        // A new filter gives a new list, so it starts from its top.
        private void ShowFirstPage()
        {
            Page = 1;
            MovePage();
        }

        // The saved filter, or null for every language; a saved code that is no longer known means every language.
        private string LanguageCode => StreamLanguages.FindByCode(settingsHandler.Settings?.TopStreamsLanguage)?.Code;

        private async void UpdatePossibleGameNames()
        {
            var provider = SelectedApiClient;
            var game = GameName;
            var generation = gameFilterGeneration;
            if (provider?.HasTopStreamGameFilterSupport != true || string.IsNullOrWhiteSpace(game)) return;

            try
            {
                var games = await provider.GetKnownGameNames(game);
                if (generation != gameFilterGeneration) return;

                ReplaceGameSuggestions(games);
                ExpandPossibleGames = true;
            }
            catch
            {
                // make sure we dont crash just updating auto-completion options
            }
        }

        private void ReplaceGameSuggestions(IReadOnlyCollection<KnownGame> games)
        {
            // Removing the selected suggestion also clears the editable combo box's text.
            var enteredGame = GameName;
            for (var i = PossibleGameNames.Count - 1; i >= 0; i--)
                if (!PossibleGameNames[i].IsEqualTo(enteredGame)) PossibleGameNames.RemoveAt(i);

            if (games.Count == 0) return;

            var names = games.Select(game => game.GameName).Where(name => !PossibleGameNames.Contains(name));
            PossibleGameNames.AddRange(names);
        }
    }
}
