using System.Net;
using System.Threading.Tasks;
using ExternalAPIs.Youtube;
using Livestream.Monitor.Core.Settings;
using Livestream.Monitor.Tests.TestFramework;
using Livestream.Monitor.WPF.ViewModels;
using Xunit;

namespace Livestream.Monitor.Tests;

public class YoutubeApiKeyShould
{
    // Shortened from the response YouTube gave for the expired built-in key.
    private const string ExpiredKeyResponse =
        """
        400 Bad Request: { "error": { "code": 400, "message": "API key expired. Please renew the API key.",
        "status": "INVALID_ARGUMENT", "details": [ { "reason": "API_KEY_INVALID", "domain": "googleapis.com" } ] } }
        """;

    [Theory]
    [InlineData(ExpiredKeyResponse)]
    [InlineData("400 Bad Request: API key not valid. Please pass a valid API key.")]
    public void RecognizeARejectedKey(string message) => Assert.True(YoutubeApiKeyException.IsApiKeyError(message));

    [Theory]
    [InlineData("403 Forbidden: The request cannot be completed because you have exceeded your quota.")]
    [InlineData("Channels not found")]
    [InlineData(null)]
    public void NotMistakeOtherErrorsForAKeyError(string message) => Assert.False(YoutubeApiKeyException.IsApiKeyError(message));

    [Theory]
    [InlineData(true, YoutubeApiKeyException.OwnKeyMessage)]
    [InlineData(false, YoutubeApiKeyException.BuiltInKeyMessage)]
    public void PointToTheSettingsForANewKey(bool ownKey, string expectedMessage)
    {
        var exception = new YoutubeApiKeyException(HttpStatusCode.BadRequest, ownKey);

        Assert.Equal(expectedMessage, exception.Message);
        Assert.Contains("Settings > YouTube", exception.Message);
    }

    [Fact]
    public Task SaveATrimmedKeyAndNoneForAnEmptyBox() => StaThread.Run(() =>
    {
        var editor = new YouTubeSettingsEditor();
        editor.LoadFrom(new YouTubeSettings { ApiKey = "saved" });
        Assert.False(editor.HasChanges);

        editor.ApiKey = " saved ";
        Assert.False(editor.HasChanges);

        editor.ApiKey = " new-key ";
        Assert.True(editor.HasChanges);
        var updated = new YouTubeSettings();
        editor.CopyTo(updated);
        Assert.Equal("new-key", updated.ApiKey);

        editor.ApiKey = "  ";
        editor.CopyTo(updated);
        Assert.Null(updated.ApiKey);
        return Task.CompletedTask;
    });
}
