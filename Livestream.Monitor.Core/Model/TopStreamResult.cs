using System;
using Livestream.Monitor.Core;
using Livestream.Monitor.Model.Monitoring;

namespace Livestream.Monitor.Model
{
    /// <summary> Composite class for searched top stream data </summary>
    public class TopStreamResult : ObservableModel
    {
        public TopStreamResult()
        {
            if (!ModelEnvironment.IsDesignMode) throw new InvalidOperationException("Design time only constructor");

            LivestreamModel = new LivestreamModel();
            ChannelIdentifier = new ChannelIdentifier();
        }

        public TopStreamResult(LivestreamModel livestreamModel, ChannelIdentifier channelIdentifier)
        {
            LivestreamModel = livestreamModel ?? throw new ArgumentNullException(nameof(livestreamModel));
            ChannelIdentifier = channelIdentifier ?? throw new ArgumentNullException(nameof(channelIdentifier));
        }

        public bool IsMonitored
        {
            get;
            set
            {
                if (Set(ref field, value)) NotifyOfPropertyChange(nameof(FollowActionText));
            }
        }

        public string FollowActionText => IsMonitored ? "Unfollow" : "Follow";

        public bool IsBusy
        {
            get;
            set => Set(ref field, value);
        }

        public LivestreamModel LivestreamModel { get; private set; }

        public ChannelIdentifier ChannelIdentifier { get; private set; }

        /// <summary>
        /// Shows another result in this one, so its tile is kept and only the tile's content changes. The tile's
        /// picture stays until the new one is ready, instead of a new tile starting without a picture.
        /// </summary>
        public void ReplaceWith(TopStreamResult other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));

            LivestreamModel = other.LivestreamModel;
            ChannelIdentifier = other.ChannelIdentifier;
            NotifyOfPropertyChange(nameof(LivestreamModel));
            NotifyOfPropertyChange(nameof(ChannelIdentifier));
            IsMonitored = other.IsMonitored;
        }
    }
}
