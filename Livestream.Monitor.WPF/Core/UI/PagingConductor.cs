using System;
using System.Collections.Generic;
using System.Linq;
using Caliburn.Micro;
using Livestream.Monitor.Core;

namespace Livestream.Monitor.WPF.Core.UI
{
    public abstract class PagingConductor<T> : Conductor<T>.Collection.OneActive where T : class
    {

        /// <summary> The current page (starts at 1) </summary>
        public int Page
        {
            get;
            set => Set(ref field, value);
        } = 1;

        /// <summary>
        /// One full screen of the thumbnail grid: six columns by five rows. Fixed, so a page never needs scrolling.
        /// 30 stays below YouTube's limit of 50 per request.
        /// </summary>
        public const int PageSize = 30;

        public int ItemsPerPage => PageSize;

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
