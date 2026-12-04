using System;
using System.Globalization;
using System.Windows.Media.Imaging;
using Livestream.Monitor.Core;
using Livestream.Monitor.WPF.Core.UI;
using Xunit;

namespace Livestream.Monitor.Tests;

public class EmbeddedImagesShould
{
    [Theory]
    [InlineData(EmbeddedImages.Live)]
    [InlineData(EmbeddedImages.Offline)]
    [InlineData(EmbeddedImages.TrayIcon)]
    [InlineData(EmbeddedImages.FlagAtlas)]
    public void ProvideTheSharedImages(string name)
    {
        using var stream = EmbeddedImages.Open(name);

        Assert.NotNull(stream);
        Assert.True(stream.Length > 0);
    }

    [Theory]
    [InlineData("ar", "SA")]
    [InlineData("zh", "CN")]
    [InlineData("zh-HK", "HK")]
    [InlineData("zh-hk", "HK")]
    [InlineData("el", "GR")]
    [InlineData("fil", "PH")]
    [InlineData("tl", "PH")]
    [InlineData("km", "KH")]
    [InlineData("zu", "ZA")]
    [InlineData("gv", "IM")]
    [InlineData("us", "US")]
    [InlineData("Scotland", "SCOTLAND")]
    [InlineData("AU", "HM")]
    [InlineData("UM", "US")]
    [InlineData("GF", "RE")]
    public void ResolveLanguageAliasesAndCountryFlags(string language, string country)
    {
        var flag = EmbeddedImages.FindFlag(language);

        Assert.NotNull(flag);
        Assert.Equal(EmbeddedImages.FindFlag(country), flag);
    }

    [Fact]
    public void PreferExactLanguageAliasesOverCountryCodes()
    {
        var argentina = EmbeddedImages.FindFlag("AR");

        Assert.NotNull(argentina);
        Assert.NotEqual(argentina, EmbeddedImages.FindFlag("ar"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("zz")]
    [InlineData("an")]
    [InlineData("CS")]
    public void ReturnNoFlagForUnknownInputs(string language)
    {
        Assert.Null(EmbeddedImages.FindFlag(language));
    }

    [Theory]
    [InlineData("CH")]
    [InlineData("ME")]
    [InlineData("NP")]
    [InlineData("US")]
    [InlineData("GG")]
    public void ShowEveryFlagAt22By16Pixels(string country)
    {
        var converter = new CountryIdToFlagImageSourceConverter();
        var result = converter.Convert(country, typeof(BitmapSource), null, CultureInfo.InvariantCulture);
        var flag = Assert.IsAssignableFrom<BitmapSource>(result);

        Assert.Equal(22, flag.PixelWidth);
        Assert.Equal(16, flag.PixelHeight);
        Assert.True(flag.IsFrozen);
    }

    [Fact]
    public void PackEveryFlagIntoTheAtlas()
    {
        var resources = typeof(EmbeddedImages).Assembly.GetManifestResourceNames();

        Assert.DoesNotContain(resources, name => name.StartsWith("Images.CountryFlags.", StringComparison.Ordinal));
        Assert.NotNull(EmbeddedImages.FindFlag("gg"));
    }
}
