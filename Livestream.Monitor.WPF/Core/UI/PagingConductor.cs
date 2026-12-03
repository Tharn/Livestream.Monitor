using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Caliburn.Micro;
using Livestream.Monitor.Core;
using Livestream.Monitor.Core.Settings;

namespace Livestream.Monitor.WPF.Core.UI
{
    public abstract class PagingConductor<T> : Conductor<T>.Collection.OneActive where T : class
    {
        private readonly ISettingsHandler settingsHandler;

        /// <summary>Design time only: the grid stays at its default size.</summary>
        protected PagingConductor()
        {
        }

        protected PagingConductor(ISettingsHandler settingsHandler)
        {
            this.settingsHandler = settingsHandler ?? throw new ArgumentNullException(nameof(settingsHandler));
        }

        /// <summary> The current page (starts at 1) </summary>
        public int Page
        {
            get;
            set => Set(ref field, value);
        } = 1;

        public IReadOnlyList<GridSizeOption> GridSizeOptions { get; } = Array.AsReadOnly(
            Enum.GetValues(typeof(ThumbnailGridSize)).Cast<ThumbnailGridSize>().Select(x => new GridSizeOption(x)).ToArray());

        /// <summary>
        /// Columns by rows of the thumbnail grid. Saved in the settings and shared by the VOD browser and Top Streams.
        /// One page fills the grid, so changing it reloads the page that holds the first tile shown so far.
        /// </summary>
        public ThumbnailGridSize GridSize
        {
            get => (settingsHandler?.Settings?.ThumbnailGridSize ?? ThumbnailGridSize.Grid6x5).OrDefault();
            set
            {
                value = value.OrDefault();
                if (value == GridSize || settingsHandler?.Settings == null) return;

                var firstShownIndex = (Page - 1) * ItemsPerPage;
                settingsHandler.Settings.ThumbnailGridSize = value;
                settingsHandler.SaveSettings();

                Page = firstShownIndex / ItemsPerPage + 1;
                NotifyGridSizeChanged();
                if (IsActive) MovePage();
            }
        }

        public int Columns => GridSize.Columns();

        public int Rows => GridSize.Rows();

        /// <summary>One full screen of the thumbnail grid, so a page never needs scrolling.</summary>
        public int ItemsPerPage => GridSize.PageSize();

        public abstract bool CanNext { get; }

        public abstract bool CanPrevious { get; }

        public virtual void Next()
        {
            Page++;

            MovePage();
        }

        public virtual void Previous()
        {
            Page--;

            MovePage();
        }

        protected override async Task OnActivateAsync(CancellationToken cancellationToken)
        {
            // The other screen may have changed the shared grid size since this one was last shown.
            NotifyGridSizeChanged();
            await base.OnActivateAsync(cancellationToken);
        }

        protected virtual void MovePage()
        {
            _ = ActivateItemAsync(Items.SkipAndTake(Page - 1, ItemsPerPage).FirstOrDefault());
            NotifyOfPropertyChange(() => CanNext);
            NotifyOfPropertyChange(() => CanPrevious);
        }

        private void NotifyGridSizeChanged()
        {
            NotifyOfPropertyChange(nameof(GridSize));
            NotifyOfPropertyChange(nameof(Columns));
            NotifyOfPropertyChange(nameof(Rows));
            NotifyOfPropertyChange(nameof(ItemsPerPage));
        }
    }

    /// <summary>One entry of the grid size box: the size and its text, for example "6x5".</summary>
    public sealed class GridSizeOption(ThumbnailGridSize size)
    {
        public ThumbnailGridSize Size { get; } = size;

        public string Label { get; } = size.Label();

        public override string ToString() => Label;
    }
}
