using System;
using System.Collections.Generic;
using System.Linq;
using Caliburn.Micro;
using Livestream.Monitor.Core;

namespace Livestream.Monitor.WPF.Core.UI
{
    public abstract class PagingConductor<T> : Conductor<T>.Collection.OneActive where T : class
    {
        // Four or eight full rows of the six-column thumbnail grid. 48 stays below YouTube's limit of 50 per request.
        private const int DefaultPageSize = 24;

        /// <summary> The current page (starts at 1) </summary>
        public int Page
        {
            get;
            set => Set(ref field, value);
        } = 1;

        public IReadOnlyList<int> PageSizeOptions { get; } = Array.AsReadOnly([DefaultPageSize, 48]);

        public int ItemsPerPage
        {
            get;
            set
            {
                if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "Items Per Page can not be less than 1");
                if (value == field) return;

                field = value;
                Page = 1;
                NotifyOfPropertyChange(() => ItemsPerPage);
                if (IsActive) MovePage();
            }
        } = DefaultPageSize;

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

        protected virtual void MovePage()
        {
            _ = ActivateItemAsync(Items.SkipAndTake(Page - 1, ItemsPerPage).FirstOrDefault());
            NotifyOfPropertyChange(() => CanNext);
            NotifyOfPropertyChange(() => CanPrevious);
        }
    }
}
