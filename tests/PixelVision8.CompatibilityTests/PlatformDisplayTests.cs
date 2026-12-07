using System.Reflection;
using Microsoft.Xna.Framework;
using PixelVision8.Runner;
using Xunit;

namespace PixelVision8.CompatibilityTests;

/// <summary>
///     CPU-side display math that feeds MonoGame's SpriteBatch/back buffer. The GPU path (back-buffer
///     resize, Texture2D uploads, palette texture sampling, CRT shader output, fullscreen and the real
///     monitor size from GraphicsAdapter) is not covered; these tests only drive the private
///     resolution/scale/offset/crop steps that ConfigureDisplay() runs before touching the device.
/// </summary>
public class PlatformDisplayTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    [Theory]
    // display w,h, monitor scale, game w,h, crop -> visible w,h, scale, offset x,y
    [InlineData(256, 240, 1, 256, 240, true, 256, 240, 1f, 0f, 0f)]
    [InlineData(256, 240, 3, 256, 240, true, 768, 720, 3f, 0f, 0f)]
    [InlineData(256, 240, 2, 128, 128, true, 480, 480, 3.75f, 0f, 0f)]
    [InlineData(256, 240, 2, 128, 128, false, 512, 480, 3.75f, 16f, 0f)]
    [InlineData(256, 240, 2, 160, 144, true, 512, 460, 3.2f, 0f, 0f)]
    [InlineData(256, 240, 2, 160, 144, false, 512, 480, 3.2f, 0f, 9.59999084f)]
    [InlineData(640, 480, 1, 320, 180, false, 640, 480, 2f, 0f, 60f)]
    [InlineData(640, 480, 1, 320, 180, true, 640, 360, 2f, 0f, 0f)]
    [InlineData(1000, 10, 1, 640, 64, true, 640, 64, 1f, 0f, 0f)] // display size clamps to 64..640 x 64..480
    [InlineData(32, 2000, 1, 256, 240, false, 64, 480, 0.25f, 0f, 210f)]
    public void WindowedDisplayScalesOffsetsAndCrops(int displayWidth, int displayHeight, int monitorScale,
        int gameWidth, int gameHeight, bool crop, int visibleWidth, int visibleHeight, float scale, float offsetX,
        float offsetY)
    {
        var target = new DisplayTarget(displayWidth, displayHeight) { CropScreen = crop };
        // MonitorScale's setter queries GraphicsAdapter for the monitor size, so seed the field directly.
        Field("_monitorScale").SetValue(target, monitorScale);
        target.ResetResolution(gameWidth, gameHeight);
        Assert.True(target.Invalid);

        foreach (var step in new[] { "CalculateResolution", "CalculateDisplayScale", "CalculateDisplayOffset", "CalculateCrop" })
            typeof(DisplayTarget).GetMethod(step, Private)!.Invoke(target, null);

        Assert.Equal((visibleWidth, visibleHeight), (Get<int>(target, "_visibleWidth"), Get<int>(target, "_visibleHeight")));
        Assert.Equal((scale, scale), (Get<float>(target, "_scaleX"), Get<float>(target, "_scaleY")));
        Assert.Equal((offsetX, offsetY), (Get<float>(target, "_offsetX"), Get<float>(target, "_offsetY")));
        Assert.Equal((gameWidth, gameHeight), (Get<int>(target, "_gameWidth"), Get<int>(target, "_gameHeight")));
    }

    [Fact]
    public void PaletteHexColorsConvertToMonoGameColors()
    {
        var hex = new[] { "#FF00FF", "#3d5a80", "000000", "#FFFFFF", null! };
        var colors = ColorUtils.ConvertColors(hex);

        Assert.Equal(new[] { "FF00FF", "3D5A80", "000000", "FFFFFF", "FF00FF" },
            colors.Select(c => $"{c.R:X2}{c.G:X2}{c.B:X2}"));
        Assert.All(colors, c => Assert.Equal(255, c.A));
        // Texture2D.SetData(Color[]) uploads PackedValue (ABGR) as-is; pin the layout the palette texture gets.
        Assert.Equal(new[] { 0xFFFF00FFu, 0xFF805A3Du, 0xFF000000u, 0xFFFFFFFFu, 0xFFFF00FFu },
            colors.Select(c => c.PackedValue));
        Assert.Equal("#3D5A80", ColorUtils.RgbToHex(colors[1]));
        Assert.Equal("#3D5A80", ColorUtils.RgbToHex(new ColorData("#3D5A80")));
    }

    [Fact]
    public void BackgroundColorReplacesTheMaskColorOutsideDebugMode()
    {
        var palette = new[] { "#FF00FF", "#112233", "#445566", "#778899" };

        var debug = ColorUtils.ConvertColors((string[])palette.Clone(), 2, true);
        Assert.Equal(new Color(0xFF, 0x00, 0xFF), debug[0]);

        var input = (string[])palette.Clone();
        var game = ColorUtils.ConvertColors(input, 2);
        Assert.Equal(new Color(0x44, 0x55, 0x66), game[0]);
        Assert.Equal(new Color(0x44, 0x55, 0x66), game[2]);
        Assert.Equal("#445566", input[0]); // the caller's array is updated in place
        Assert.Equal(4, game.Length); // padding to 256 entries happens in RebuildColorPalette (GPU path)
    }

    private static FieldInfo Field(string name) =>
        typeof(DisplayTarget).GetField(name, Private) ?? throw new MissingFieldException(nameof(DisplayTarget), name);

    private static T Get<T>(DisplayTarget target, string name) => (T)Field(name).GetValue(target)!;
}
