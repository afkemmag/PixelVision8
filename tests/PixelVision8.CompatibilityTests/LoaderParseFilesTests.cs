#nullable enable
using PixelVision8.Editor;
using PixelVision8.Player;
using PixelVision8.Runner;
using Xunit;

namespace PixelVision8.CompatibilityTests;

/// <summary>
///     Loader.ParseFiles is how the Lua, C# and Roslyn runners load a game folder. Several kinds of file share a
///     FileFlags value (sounds.json and .wav, sprites.png and flags.png, the tilemap files), and all must load.
/// </summary>
public class LoaderParseFilesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pv8-loader-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    [Fact]
    public void SpritesLoad()
    {
        Image("sprites.png", 2);

        Assert.True(Load().SpriteChip.FindSprite(Tile(2)) >= 0);
    }

    [Fact]
    public void SoundsJsonLoadsNextToWavFiles()
    {
        Write("sounds.json", SoundsJson);
        Write("beep.wav", "not decoded until played");

        var sounds = Load("beep.wav", "sounds.json").SoundChip;

        Assert.Equal("Jump", sounds.ReadLabel(0));
        Assert.Contains("beep", Enumerable.Range(0, sounds.TotalSounds).Select(sounds.ReadLabel));
    }

    [Theory]
    [InlineData("tilemap.png", "tilemap.flags.png")]
    [InlineData("tilemap.flags.png", "tilemap.png")]
    public void TilemapImageLoadsWithItsFlags(string first, string second)
    {
        // Flag images use the default colors; tile 1 of flags.png is flag 1.
        Image("flags.png", 3, 4);
        Image("tilemap.png", 5, 6);
        Image("tilemap.flags.png", 4, 3);

        var engine = Load("flags.png", first, second);

        Assert.True(engine.GameChip.LoadTilemap("tilemap"));
        Assert.Equal(engine.SpriteChip.FindSprite(Tile(5)), engine.TilemapChip.GetTile(0, 0).SpriteId);
        Assert.Equal(engine.SpriteChip.FindSprite(Tile(6)), engine.TilemapChip.GetTile(1, 0).SpriteId);
        Assert.True(engine.TilemapChip.GetTile(0, 0).SpriteId >= 0);
        Assert.Equal(1, engine.TilemapChip.GetTile(0, 0).Flag);
        Assert.Equal(0, engine.TilemapChip.GetTile(1, 0).Flag);
    }

    [Fact]
    public void TilemapJsonWinsOverTilemapPng()
    {
        Image("tilemap.png", 5, 6);
        Write("tilemap.json", TilemapJson);

        var engine = Load("tilemap.png", "tilemap.json");

        Assert.Equal(7, engine.TilemapChip.GetTile(0, 0).SpriteId);
        Assert.False(engine.GameChip.TilemapExists("tilemap"));
    }

    private const string SoundsJson =
        "{\"SoundChip\":{\"version\":\"v2\",\"sounds\":[{\"name\":\"Jump\",\"settings\":\"0,,.2,,.2,.3,,,,,,,,,,,,,1,,,,,.5\"}]}}";

    private const string TilemapJson =
        "{\"version\":2,\"layers\":[{\"type\":\"objectgroup\",\"objects\":[{\"gid\":8,\"x\":0,\"y\":8,\"properties\":[" +
        "{\"name\":\"flagID\",\"value\":2},{\"name\":\"colorOffset\",\"value\":0}]}]}]}";

    private static int[] Tile(int color) => Enumerable.Repeat(color, 64).ToArray();

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_root, name), text);

    /// <summary>Writes a row of 8x8 tiles, each filled with one of the default colors.</summary>
    private void Image(string name, params int[] tiles)
    {
        var palette = Constants.DefaultColors.Split(',').Select(c => new ColorData(c)).ToArray();
        var pixels = Enumerable.Range(0, 8 * 8 * tiles.Length).Select(i => tiles[i / 8 % tiles.Length]).ToArray();
        var exporter = new PixelDataExporter(name, pixels, 8 * tiles.Length, 8, palette, new PNGWriter());
        exporter.CalculateSteps();
        while (!exporter.Completed) exporter.NextStep();
        File.WriteAllBytes(Path.Combine(_root, name), exporter.Bytes);
    }

    private PixelVision Load(params string[] order)
    {
        var engine = new PixelVision(new[]
        {
            typeof(ColorChip).FullName, typeof(SpriteChip).FullName, typeof(TilemapChip).FullName,
            typeof(FontChip).FullName, typeof(DisplayChip).FullName, typeof(SoundChip).FullName,
            typeof(GameChip).FullName
        });
        engine.SpriteChip.ColorsPerSprite = 16;

        var files = order.Length > 0
            ? order.Select(name => Path.Combine(_root, name)).ToArray()
            : Directory.GetFiles(_root);
        var helper = new FileLoadHelper();
        var loader = new Loader(helper, new PNGFileReader(helper));
        loader.ParseFiles(files, engine);
        loader.LoadAll();
        return engine;
    }
}
