using MoonSharp.Interpreter;
using PixelVision8.Player;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Vertical flip of non-square pixel blocks and out-of-range sprite ids, driven through the real
// engine chips (GameChip/LuaGameChip -> DisplayChip/TilemapChip -> Utilities.MergePixels).
// SpriteChip imports use shared static scratch buffers, so stay out of parallel runs.
[Collection("Example disks")]
public class SpriteFlipAndIdTests
{
    private static PixelVision NewEngine(GameChip game)
    {
        var engine = new PixelVision(new[]
        {
            typeof(ColorChip).FullName, typeof(SpriteChip).FullName, typeof(TilemapChip).FullName,
            typeof(FontChip).FullName, typeof(ControllerChip).FullName, typeof(MouseInputChip).FullName,
            typeof(KeyboardInputChip).FullName, typeof(DisplayChip).FullName, typeof(SoundChip).FullName,
            typeof(MusicChip).FullName
        });
        engine.ActivateChip("GameChip", game);
        engine.ResetGame();
        return engine;
    }

    private static int[] Column(PixelVision engine, int x, int y, int height)
    {
        var display = engine.DisplayChip;
        return Enumerable.Range(y, height).Select(row => display.Pixels[x + row * display.Width]).ToArray();
    }

    private static int[] Fill(int value, int length = 64) => Enumerable.Repeat(value, length).ToArray();

    [Fact]
    public void DrawPixelsFlipVMirrorsATallBlockInPlace()
    {
        var game = new GameChip();
        var engine = NewEngine(game);

        // 2 wide x 4 tall, one color per row.
        game.DrawPixels(new[] { 1, 1, 2, 2, 3, 3, 4, 4 }, 10, 10, 2, 4, flipV: true);
        engine.DisplayChip.Draw();

        // Master mirrored around the width (2): rows landed on y 11, 10, 9, 8.
        Assert.Equal(new[] { 0, 4, 3, 2, 1, 0 }, Column(engine, 10, 9, 6));
    }

    [Fact]
    public void DrawPixelsFlipVMirrorsAWideBlockInPlace()
    {
        var game = new GameChip();
        var engine = NewEngine(game);

        // 4 wide x 2 tall.
        game.DrawPixels(new[] { 1, 1, 1, 1, 2, 2, 2, 2 }, 10, 10, 4, 2, flipV: true);
        engine.DisplayChip.Draw();

        // Master mirrored around the width (4): rows landed on y 13 and 12.
        Assert.Equal(new[] { 0, 2, 1, 0, 0, 0 }, Column(engine, 10, 9, 6));
    }

    [Fact]
    public void DrawSpriteFlipVIn1x2SizeModeSwapsTheTwoHalves()
    {
        var game = new GameChip();
        var engine = NewEngine(game);
        var columns = engine.SpriteChip.Columns;
        game.Sprite(0, Fill(1));       // top half of the 8x16 sprite
        game.Sprite(columns, Fill(2)); // bottom half (next sprite row)
        game.ChangeSizeMode(SpriteSizes.Mode2);

        game.DrawSprite(0, 0, 8, flipV: true);
        engine.DisplayChip.Draw();

        // Master drew the bottom half at y 0..7 and the top half at y 8..15 (shifted up 8, half off-target).
        Assert.Equal(Fill(2, 8).Concat(Fill(1, 8)).ToArray(), Column(engine, 0, 8, 16));
        Assert.Equal(Fill(0, 8), Column(engine, 0, 0, 8));
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(-2)]
    public void SpriteWithAnOutOfRangeIdReturnsTheEmptySprite(int id)
    {
        var game = new GameChip();
        var engine = NewEngine(game);
        game.Sprite(0, Fill(3));

        Assert.Equal(Fill(-1), game.Sprite(id));
        Assert.Equal(Fill(-1), game.Sprite(-1));
        Assert.Equal(Fill(3), game.Sprite(0)); // valid ids are unchanged
        Assert.Equal(Fill(-1), game.Sprite(engine.SpriteChip.TotalSprites));
    }

    [Theory]
    [InlineData(5000)]
    [InlineData(-2)]
    public void TileWithAnOutOfRangeSpriteIdRedrawsAsAnEmptyTile(int id)
    {
        var game = new GameChip();
        var engine = NewEngine(game);
        game.Sprite(1, Fill(3));
        game.Tile(0, 0, 1);
        game.Tile(1, 0, 1);
        game.Tile(2, 0, -1);
        _ = engine.TilemapChip.PixelData; // rebuild the cache once with real sprites in it

        game.Tile(0, 0, id); // replaces a drawn tile
        game.Tile(1, 0, id);
        game.Tile(1, 0, 1); // and back to a valid sprite

        // On master the bad id only throws here, when the tilemap cache is rebuilt for drawing.
        var cache = engine.TilemapChip.PixelData;
        int[] Tile(int column) => Enumerable.Range(0, 64)
            .Select(i => cache.Pixels[column * 8 + i % 8 + i / 8 * cache.Width]).ToArray();

        Assert.Equal(Tile(2), Tile(0)); // same as an id -1 tile
        Assert.Equal(Fill(3), Tile(1));
    }

    [Fact]
    public void DrawSpriteWithAnOutOfRangeIdDrawsNothing()
    {
        var game = new GameChip();
        var engine = NewEngine(game);
        game.Sprite(0, Fill(3));

        game.DrawSprite(5000, 0, 0);
        game.DrawSprite(-2, 0, 0);
        game.DrawSprite(0, 8, 0);
        engine.DisplayChip.Draw(); // master threw here, after the script call had returned

        Assert.Equal(Fill(0, 8), Column(engine, 0, 0, 8));
        Assert.Equal(Fill(3, 8), Column(engine, 8, 0, 8));
    }

    [Fact]
    public void SpriteCollectionFromSpriteDataKeepsFlipV()
    {
        var collection = new SpriteCollection("test", new[]
        {
            new SpriteData(1, 0, 0, flipH: false, flipV: true),
            new SpriteData(2, 8, 0, flipH: true, flipV: false)
        });

        Assert.Equal(new[] { (false, true), (true, false) }, collection.Sprites.Select(s => (s.FlipH, s.FlipV)));
    }

    // The same Lua the PR's "how to see the bug" disks use, run through the real LuaGameChip.
    [Fact]
    public void LuaGameWithFlippedTallBlockAndBadTileIdDrawsCorrectly()
    {
        var game = new LuaGameChip();
        var engine = NewEngine(game);
        try
        {
            game.LuaScript.DoString(@"
function Init()
  Tile(0, 0, 5000)
end
function Draw()
  Clear()
  DrawTilemap()
  DrawPixels({1,1, 2,2, 3,3, 4,4}, 10, 10, 2, 4, false, true, DrawMode.Sprite, 0, 0)
end");
        }
        catch (InterpreterException e)
        {
            Assert.Fail(e.DecoratedMessage ?? e.Message);
        }

        engine.RunGame();
        engine.Update(16);
        engine.Draw();
        engine.DisplayChip.Draw(); // flush requests queued after the display chip's draw phase

        Assert.Equal(new[] { 4, 3, 2, 1 }, Column(engine, 10, 10, 4));
    }
}
