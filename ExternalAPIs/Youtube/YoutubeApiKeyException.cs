using System;
using System.Net;

namespace ExternalAPIs.Youtube
{
    /// <summary> YouTube rejected the API key, for example because it expired or was deleted. </summary>
    public class YoutubeApiKeyException(HttpStatusCode statusCode, bool ownKey)
        : HttpRequestWithStatusException(statusCode, ownKey ? OwnKeyMessage : BuiltInKeyMessage)
    {
        public const string OwnKeyMessage =
            "YouTube rejected your API key: it has expired or is no longer valid. Check the key in Settings > YouTube.";

        public const string BuiltInKeyMessage =
            "The built-in YouTube API key has expired or is no longer valid. Enter your own key in Settings > YouTube; " +
            "the README explains how to get one.";

        /// <summary> True when the key in use was the one from the settings, not the built-in one. </summary>
        public bool OwnKey { get; } = ownKey;

        // Reasons and messages Google uses for a rejected key.
        // https://cloud.google.com/apis/docs/troubleshooting
        private static readonly string[] KeyErrorMarkers =
        [
            "API_KEY_INVALID",
            "API_KEY_EXPIRED",
            "keyInvalid",
            "keyExpired",
            "API key expired",
            "API key not valid",
        ];

        public static bool IsApiKeyError(string errorMessage)
        {
            if (string.IsNullOrEmpty(errorMessage)) return false;

            foreach (var marker in KeyErrorMarkers)
                if (errorMessage.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0) return true;

            return false;
        }
    }
}
