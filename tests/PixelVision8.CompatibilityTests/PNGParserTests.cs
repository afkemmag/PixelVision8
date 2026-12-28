using Microsoft.Xna.Framework;
using PixelVision8.Runner;
using Xunit;

namespace PixelVision8.CompatibilityTests;

public class PNGParserTests
{
    // Decoding needs a graphics device, which CI does not have, so this covers the step after it.
    [Fact]
    public void TexturePixelsKeepTheirRedAndBlueChannels()
    {
        var pixels = PNGParser.ConvertPixels(new[] { new Color(0x21, 0x8A, 0x91), new Color(1, 2, 3, 4) });

        Assert.Equal("#218A91", ColorUtils.RgbToHex(pixels[0]));
        Assert.Equal((1, 2, 3, 4), (pixels[1].R, pixels[1].G, pixels[1].B, pixels[1].A));
    }
}
