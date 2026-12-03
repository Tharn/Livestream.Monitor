using Livestream.Monitor.WPF.Core.UI;
using Xunit;

namespace Livestream.Monitor.Tests.Ui;

public class ThumbnailImageShould
{
    [Theory]
    [InlineData(640, 360, 320, 180, 320, 180)] // Same aspect ratio: exact.
    [InlineData(640, 360, 307, 173, 308, 173)] // Twitch on a 1080p tile: one column cropped.
    [InlineData(480, 360, 307, 173, 307, 231)] // YouTube 4:3: full width, top and bottom cropped.
    [InlineData(320, 180, 640, 360, 640, 360)] // Smaller source: enlarged to cover.
    public void CoverTheTileWithTheSmallestWholePixelSize(int sourceWidth, int sourceHeight, int tileWidth, int tileHeight,
        int expectedWidth, int expectedHeight)
    {
        var size = ThumbnailImage.CoverSize(sourceWidth, sourceHeight, tileWidth, tileHeight);

        Assert.Equal((expectedWidth, expectedHeight), size);
    }
}
