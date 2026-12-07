using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Runner.Exporters;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

public class GameCompatibilityTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
    private static readonly WorkspacePath Disk = WorkspacePath.Parse("/Disk/");
    private static readonly WorkspacePath GameFiles = WorkspacePath.Parse("/Fixture/");

    [Theory]
    [InlineData(false, "D2A2303613CA3D30D7011E5EB94E7BDAF7FC0850CE3835040EADAC3F43E184C5")]
    [InlineData(true, "0A44EDBAB5CE72ECC1C73AD8A20A7832FE33C9F4F16923EC3FC768ADED7D0D12")]
    public void BundledGameDrawsInTheSoftwareFramebuffer(bool csharp, string expectedFrame)
    {
        using var disk = ZipFileSystem.Open(Path.Combine(Fixtures, "EmptyGame.pv8"));
        using var workspace = new WorkspaceService(new(Disk, disk));
        workspace.AddMount(new(GameFiles, new PhysicalFileSystem(Fixtures)));
        Assert.True(workspace.ValidateGameInDir(Disk));
        var engine = new PixelVision(new[]
        {
            typeof(ColorChip).FullName, typeof(SpriteChip).FullName, typeof(TilemapChip).FullName,
            typeof(FontChip).FullName, typeof(DisplayChip).FullName, typeof(SoundChip).FullName,
            typeof(MusicChip).FullName
        });
        GameChip chip = csharp ? CompileBundledCSharpGame() : new LuaGameChip();
        engine.ActivateChip("GameChip", chip);

        var files = new WorkspaceFileLoadHelper(workspace);
        var loader = new Loader(files, new PNGFileReader(files));
        loader.ParseFiles(workspace.GetEntities(Disk).Select(p => p.ToString())
            .Append(GameFiles.AppendFile("data.json").ToString()).ToArray(), engine);
        loader.LoadAll();

        if (chip is LuaGameChip lua)
        {
            var source = workspace.ReadTextFromFile(Disk.AppendFile("code.lua"));
            Assert.NotEmpty(source);
            lua.AddScript("code.lua", source);
        }

        engine.RunGame();
        engine.Update(16);
        // The windowed runner flushes the draw queue after running the game's Draw callback.
        chip.Draw();
        engine.DisplayChip.Draw();

        Assert.Equal(256, engine.DisplayChip.Width);
        Assert.Equal(240, engine.DisplayChip.Height);
        var pixels = engine.DisplayChip.Pixels;
        Assert.Contains(pixels, pixel => pixel != pixels[0]);
        // Hash palette indices in a platform-independent byte order, not GPU output.
        var frame = new byte[pixels.Length * sizeof(int)];
        for (var i = 0; i < pixels.Length; i++)
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(i * sizeof(int)), pixels[i]);
        var actual = Convert.ToHexString(SHA256.HashData(frame));
        Assert.True(expectedFrame == actual, $"Expected {expectedFrame}; captured {actual}");
    }

    [Fact]
    public void LegacySaveFileLoadsAndRoundTripsThroughTheGameParser()
    {
        const string legacySave = "{\"GameChip\":{\"savedData\":{\"player\":\"Ada\",\"score\":\"00420\"}}}";
        var savePath = WorkspacePath.Parse("/Fixture/saves.json");
        using var workspace = new WorkspaceService(new(GameFiles, new MemoryFileSystem()));
        Assert.True(workspace.SaveTextToFile(savePath, legacySave));
        var engine = LoadSave(workspace, savePath);
        Assert.Equal("Ada", engine.GameChip.ReadSaveData("player"));
        Assert.Equal("00420", engine.GameChip.ReadSaveData("score"));
        engine.GameChip.WriteSaveData("score", "00421");

        var exporter = new SavedDataExporter("saves.json", engine);
        while (!exporter.Completed) exporter.NextStep();
        Assert.True(workspace.SaveTextToFile(savePath, Encoding.UTF8.GetString(exporter.Bytes)));
        var reloaded = LoadSave(workspace, savePath);
        Assert.Equal("Ada", reloaded.GameChip.ReadSaveData("player"));
        Assert.Equal("00421", reloaded.GameChip.ReadSaveData("score"));
    }

    private static PixelVision LoadSave(WorkspaceService workspace, WorkspacePath savePath)
    {
        var engine = new PixelVision();
        engine.ActivateChip("GameChip", new GameChip { SaveSlots = 8 });
        var parser = new SystemParser(savePath.ToString(), new WorkspaceFileLoadHelper(workspace), engine);
        parser.CalculateSteps();
        while (!parser.Completed) parser.NextStep();
        return engine;
    }

    private static GameChip CompileBundledCSharpGame()
    {
        var file = Path.Combine(Fixtures, "code.cs");
        var source = CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: "code.cs", encoding: Encoding.UTF8);
        var references = new[]
        {
            typeof(GameChip).Assembly, typeof(object).Assembly, Assembly.Load("System.Runtime"), Assembly.Load("netstandard")
        }.Select(assembly => MetadataReference.CreateFromFile(assembly.Location));
        var compiler = CSharpCompilation.Create("CompatibilityGame", new[] { source }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compiler.Emit(output);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var gameType = Assembly.Load(output.ToArray()).GetType("PixelVision8.Player.CustomGameChip", throwOnError: true);
        return Assert.IsAssignableFrom<GameChip>(Activator.CreateInstance(gameType));
    }
}
