using System;
using System.Collections.Generic;
using System.Linq;
using Caliburn.Micro;
using Livestream.Monitor.Core;

namespace Livestream.Monitor.WPF.Core.UI
{
    public abstract class PagingConductor<T> : Conductor<T>.Collection.OneActive where T : class
    {
        private const int DefaultPageSize = 15;

        protected PagingConductor() : this([DefaultPageSize, 30, 50])
        {
        }

        /// <summary>Uses the given page sizes. The first one is the initial page size.</summary>
        protected PagingConductor(IReadOnlyList<int> pageSizeOptions)
        {
            if (pageSizeOptions == null || pageSizeOptions.Count == 0 || pageSizeOptions.Any(size => size <= 0))
                throw new ArgumentException("At least one page size is required and every page size must be positive.", nameof(pageSizeOptions));

            PageSizeOptions = Array.AsReadOnly(pageSizeOptions.ToArray());
            ItemsPerPage = PageSizeOptions[0];
        }

        /// <summary> The current page (starts at 1) </summary>
        public int Page
        {
            get;
            set => Set(ref field, value);
        } = 1;

        public IReadOnlyList<int> PageSizeOptions { get; }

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
        }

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
