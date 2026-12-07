using System;
using System.Net;

namespace ExternalAPIs.Youtube
{
    /// <summary> YouTube rejected the API key, for example because it expired or was deleted. </summary>
    public class YoutubeApiKeyException(HttpStatusCode statusCode)
        : HttpRequestWithStatusException(statusCode, KeyRejectedMessage)
    {
        public const string KeyRejectedMessage =
            "YouTube rejected your API key: it has expired or is no longer valid. Check the key in Settings > YouTube, " +
            "or clear it to use YouTube without a key.";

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
