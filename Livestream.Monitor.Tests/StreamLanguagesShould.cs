using ExternalAPIs;
using Livestream.Monitor.Core;
using Xunit;

namespace Livestream.Monitor.Tests;

public class StreamLanguagesShould
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("All languages", null)]
    [InlineData("all LANGUAGES", null)]
    [InlineData("German", "de")]
    [InlineData(" german ", "de")]
    [InlineData("Chinese (Hong Kong)", "zh-hk")]
    public void ReadEmptyTextAllLanguagesAndFullNames(string text, string expectedCode)
    {
        Assert.True(StreamLanguages.TryParse(text, out var code));
        Assert.Equal(expectedCode, code);
    }

    [Theory]
    [InlineData("Ger")]
    [InlineData("de")]
    [InlineData("Klingon")]
    public void IgnorePartNamesCodesAndUnknownText(string text)
    {
        Assert.False(StreamLanguages.TryParse(text, out _));
    }

    [Fact]
    public void OfferAllLanguagesFirstAndShowItForUnknownCodes()
    {
        Assert.Equal(StreamLanguages.AllLanguagesName, StreamLanguages.Names[0]);
        Assert.Equal(StreamLanguages.All.Count + 1, StreamLanguages.Names.Count);
        Assert.Equal("Greek", StreamLanguages.NameOf("el"));
        Assert.Equal(StreamLanguages.AllLanguagesName, StreamLanguages.NameOf("xx"));
        Assert.Equal(StreamLanguages.AllLanguagesName, StreamLanguages.NameOf(null));
    }

    [Fact]
    public void KeepTopStreamPagesOfDifferentLanguagesApart()
    {
        // Twitch remembers the cursor of each next page by query, so a language must make a different query.
        var german = new TopStreamQuery { Skip = 30, Take = 30, Language = "de" };

        Assert.Equal(new TopStreamQuery { Skip = 30, Take = 30, Language = "de" }, german);
        Assert.NotEqual(new TopStreamQuery { Skip = 30, Take = 30, Language = "el" }, german);
    }
}
