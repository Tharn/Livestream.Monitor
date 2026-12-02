using System;

namespace Livestream.Monitor.Model
{
    /// <summary>
    /// Live stream preview pictures keep the same address while the picture behind it changes. Adding the current
    /// time slot to the address makes a viewer load the picture again once per slot instead of reusing an old copy.
    /// </summary>
    public static class ThumbnailRefresh
    {
        public const int DefaultMinutes = 1;
        public const int MinimumMinutes = 1;
        public const int MaximumMinutes = 60;

        private static int minutes = DefaultMinutes;

        /// <summary> The length of a time slot. A value outside the allowed range is moved into it. </summary>
        public static int Minutes
        {
            get => minutes;
            set => minutes = Math.Min(MaximumMinutes, Math.Max(MinimumMinutes, value));
        }

        public static string AddTimeSlot(string url) => AddTimeSlot(url, DateTimeOffset.UtcNow);

        public static string AddTimeSlot(string url, DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(url)) return url;

            var slot = now.ToUnixTimeSeconds() / (minutes * 60L);
            var separator = url.Contains("?") ? "&" : "?";
            return $"{url}{separator}t={slot}";
        }
    }
}
