using System;
using System.Text.Json;
using ExternalAPIs;
using Livestream.Monitor.Core.Settings;
using Livestream.Monitor.Model;
using Xunit;

namespace Livestream.Monitor.Tests.Model;

// The slot length is shared by the whole app, and loading settings changes it.
[Collection("Settings files")]
public sealed class ThumbnailRefreshShould : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    public ThumbnailRefreshShould() => ThumbnailRefresh.Minutes = 1;

    public void Dispose() => ThumbnailRefresh.Minutes = ThumbnailRefresh.DefaultMinutes;

    [Fact]
    public void ChangeTheAddressOnceEachMinute()
    {
        const string Url = "https://example.test/live.jpg";

        var first = ThumbnailRefresh.AddTimeSlot(Url, Start.AddSeconds(5));
        var sameMinute = ThumbnailRefresh.AddTimeSlot(Url, Start.AddSeconds(55));
        var nextMinute = ThumbnailRefresh.AddTimeSlot(Url, Start.AddSeconds(65));

        Assert.StartsWith(Url + "?t=", first);
        Assert.Equal(first, sameMinute);
        Assert.NotEqual(first, nextMinute);
    }

    [Fact]
    public void KeepTheAddressForTheWholeIntervalAndChangeItAfterwards()
    {
        ThumbnailRefresh.Minutes = 5;
        const string Url = "https://example.test/live.jpg";

        var first = ThumbnailRefresh.AddTimeSlot(Url, Start);
        var beforeEnd = ThumbnailRefresh.AddTimeSlot(Url, Start.AddMinutes(4).AddSeconds(59));
        var afterEnd = ThumbnailRefresh.AddTimeSlot(Url, Start.AddMinutes(5));

        Assert.Equal(first, beforeEnd);
        Assert.NotEqual(first, afterEnd);
    }

    [Fact]
    public void KeepAQueryAlreadyInTheAddress()
    {
        var url = ThumbnailRefresh.AddTimeSlot("https://example.test/live.jpg?size=large", Start);

        Assert.StartsWith("https://example.test/live.jpg?size=large&t=", url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void LeaveAMissingAddressAlone(string url) => Assert.Equal(url, ThumbnailRefresh.AddTimeSlot(url, Start));

    [Theory]
    [InlineData(-3, 1)]
    [InlineData(0, 1)]
    [InlineData(7, 7)]
    [InlineData(500, 60)]
    public void MoveAnIntervalOutsideTheRangeIntoIt(int minutes, int expected)
    {
        ThumbnailRefresh.Minutes = minutes;

        Assert.Equal(expected, ThumbnailRefresh.Minutes);
    }

    [Fact]
    public void RefreshEveryMinuteByDefaultForSettingsWithoutTheField()
    {
        var settings = JsonSerializer.Deserialize<Settings>("""{"SettingsVersion":4}""", JsonDefaults.Options);

        Assert.Equal(1, settings.ThumbnailRefreshMinutes);
    }

    [Fact]
    public void KeepTheIntervalInTheSettingsFile()
    {
        var json = JsonSerializer.Serialize(new Settings { ThumbnailRefreshMinutes = 5 }, JsonDefaults.IndentedOptions);

        Assert.Equal(5, JsonSerializer.Deserialize<Settings>(json, JsonDefaults.Options).ThumbnailRefreshMinutes);
    }
}
