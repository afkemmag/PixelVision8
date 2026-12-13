using PixelVision8.Player;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Characterization tests for Utilities.MergePixels and Utilities.IsEmpty, the two
// SDK helpers that used C# `dynamic` (unsupported by Unity IL2CPP/WebGL). Every
// caller in the repo uses int pixels (PixelData<int> / int[]), so these pin the
// int behavior exactly as it was, except the vertical flip, which now mirrors around the
// block height (it used to mirror around the width, shifting non-square blocks).
public class PixelDataUtilitiesTests
{
    private static PixelData<int> Data(int width, int height, params int[] pixels) =>
        new(width, height, pixels.Length == 0 ? null : pixels);

    private static PixelData<int> Filled(int width, int height, int value)
    {
        var data = new PixelData<int>(width, height);
        Utilities.Fill(data, value);
        return data;
    }

    [Fact]
    public void MergePixelsCopiesAndSkipsMaskPixelsWithDefaultArguments()
    {
        var src = Data(2, 2, 1, 0, 3, 4);
        var dest = Filled(2, 2, 9);

        Utilities.MergePixels(src, 0, 0, 2, 2, dest, 0, 0);

        // maskId defaults to 0, so the source 0 leaves the destination untouched.
        Assert.Equal(new[] { 1, 9, 3, 4 }, dest.Pixels);
    }

    [Fact]
    public void MergePixelsAddsColorOffsetExceptForTheIgnoredId()
    {
        var src = Data(4, 1, 1, 2, 3, -1);
        var dest = Filled(4, 1, 0);

        Utilities.MergePixels(src, 0, 0, 4, 1, dest, 0, 0, colorOffset: 10, maskId: -5, ignoreColorOffsetId: 2);

        Assert.Equal(new[] { 11, 2, 13, 9 }, dest.Pixels);
    }

    [Fact]
    public void MergePixelsUsesTheCustomMaskId()
    {
        var src = Data(3, 1, -1, 0, 5);
        var dest = Filled(3, 1, 7);

        Utilities.MergePixels(src, 0, 0, 3, 1, dest, 0, 0, maskId: -1);

        // 0 is no longer masked; -1 is.
        Assert.Equal(new[] { 7, 0, 5 }, dest.Pixels);
    }

    [Fact]
    public void MergePixelsSamplesASubRectangleAndClipsAtTheDestinationEdges()
    {
        var src = Data(3, 3,
            1, 2, 3,
            4, 5, 6,
            7, 8, 9);
        var dest = Filled(3, 3, -1);

        // Sample the bottom-right 2x2 block and place it at (2,-1): only (2,0) lands.
        Utilities.MergePixels(src, 1, 1, 2, 2, dest, 2, -1);
        Assert.Equal(new[] { -1, -1, 8, -1, -1, -1, -1, -1, -1 }, dest.Pixels);

        dest = Filled(3, 3, -1);
        Utilities.MergePixels(src, 1, 1, 2, 2, dest, -1, 1);
        Assert.Equal(new[] { -1, -1, -1, 6, -1, -1, 9, -1, -1 }, dest.Pixels);
    }

    [Fact]
    public void MergePixelsFlipsHorizontally()
    {
        var src = Data(3, 2, 1, 2, 3, 4, 5, 6);
        var dest = Filled(3, 2, -1);

        Utilities.MergePixels(src, 0, 0, 3, 2, dest, 0, 0, flipH: true);

        Assert.Equal(new[] { 3, 2, 1, 6, 5, 4 }, dest.Pixels);
    }

    [Fact]
    public void MergePixelsFlipsVerticallyUsingTheSourceHeight()
    {
        // Rows mirror around srcHeight, so a non-square block stays in place: for a 3x2 block
        // rows land on y = 1 and y = 0. (This used to pin a bug that mirrored around srcWidth
        // and put them on y = 2 and y = 1.)
        var src = Data(3, 2, 1, 2, 3, 4, 5, 6);
        var dest = Filled(3, 3, -1);

        Utilities.MergePixels(src, 0, 0, 3, 2, dest, 0, 0, flipV: true);

        Assert.Equal(new[] { 4, 5, 6, 1, 2, 3, -1, -1, -1 }, dest.Pixels);

        // A tall block too: 1x3 flips to 3, 2, 1 in place.
        var tall = Data(1, 3, 1, 2, 3);
        var tallDest = Filled(1, 3, -1);
        Utilities.MergePixels(tall, 0, 0, 1, 3, tallDest, 0, 0, flipV: true);
        Assert.Equal(new[] { 3, 2, 1 }, tallDest.Pixels);

        // A square block flips normally.
        var square = Data(2, 2, 1, 2, 3, 4);
        var squareDest = Filled(2, 2, -1);
        Utilities.MergePixels(square, 0, 0, 2, 2, squareDest, 0, 0, flipH: true, flipV: true);
        Assert.Equal(new[] { 4, 3, 2, 1 }, squareDest.Pixels);
    }

    [Fact]
    public void MergePixelsWithAnEmptyAreaDoesNothing()
    {
        var src = Data(2, 2, 1, 2, 3, 4);
        var dest = Filled(2, 2, 9);

        Utilities.MergePixels(src, 0, 0, 0, 2, dest, 0, 0);
        Utilities.MergePixels(src, 5, 5, 2, 0, dest, 0, 0);

        Assert.Equal(new[] { 9, 9, 9, 9 }, dest.Pixels);
    }

    [Fact]
    public void MergePixelsColorOffsetWrapsOnOverflow()
    {
        var src = Data(1, 1, int.MaxValue);
        var dest = Filled(1, 1, 0);

        Utilities.MergePixels(src, 0, 0, 1, 1, dest, 0, 0, colorOffset: 1);

        Assert.Equal(int.MinValue, dest.Pixels[0]);
    }

    [Fact]
    public void MergePixelsReadingOutsideTheSourceThrows()
    {
        var src = Data(2, 2, 1, 2, 3, 4);
        var dest = Filled(2, 2, 0);

        Assert.Throws<IndexOutOfRangeException>(() => Utilities.MergePixels(src, 1, 1, 2, 2, dest, 0, 0));
    }

    [Fact]
    public void CanvasMergeCanvasGoesThroughMergePixels()
    {
        var target = new Canvas(4, 2);
        var source = new Canvas(2, 2);
        source.SetPixels(new[] { 1, 0, 3, 4 });
        target.Fill(5);

        target.MergeCanvas(source, 1, 0, colorOffset: 10);

        Assert.Equal(new[] { 5, 11, 5, 5, 5, 13, 14, 5 }, target.GetPixels());
    }

    [Theory]
    [InlineData(new int[0], 0, true)]
    [InlineData(new[] { 0, 0, 0 }, 0, true)]
    [InlineData(new[] { -1, -5, 0 }, 0, true)]
    [InlineData(new[] { 0, 0, 1 }, 0, false)]
    [InlineData(new[] { -1, -1 }, -1, true)]
    [InlineData(new[] { -1, 0 }, -1, false)]
    [InlineData(new[] { int.MinValue, int.MaxValue }, int.MaxValue, true)]
    public void IsEmptyIsTrueWhenNoPixelIsGreaterThanTheEmptyPixel(int[] pixels, int emptyPixel, bool expected)
    {
        Assert.Equal(expected, Utilities.IsEmpty(pixels, emptyPixel));
    }

    [Fact]
    public void FindSpriteEmptyCheckUsesIsEmpty()
    {
        var chip = new SpriteChip();
        var empty = new int[Constants.SpriteSize * Constants.SpriteSize];
        var negative = Enumerable.Repeat(-1, empty.Length).ToArray();

        Assert.Equal(-1, chip.FindSprite(empty, emptyCheck: true));
        Assert.Equal(-1, chip.FindSprite(negative, emptyCheck: true));
    }
}
