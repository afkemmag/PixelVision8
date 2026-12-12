using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using MoonSharp.Interpreter;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// The example disks restored from v1.0.18 (Disks/APIExamples, ArtPacks, Demoscene, Games, TinyCard)
// are copied to Fixtures/Disks. Each Lua game is loaded the way the Desktop runner loads a disk:
// mounted at /Game with the runner's default fonts at /App, parsed by LoadService, its code.lua run
// through ScriptLoaderUtil (PV8's +=/!= dialect and LoadScript lookup), then Init + a few
// Update/Draw frames. Each game must not throw and must leave something other than one flat color
// in the software framebuffer.
// SpriteChip uses shared static scratch buffers while importing fonts/sprites.
// Keep these bulk imports out of parallel execution with the other engine tests.
[CollectionDefinition("Example disks", DisableParallelization = true)]
public sealed class ExampleDiskCollection { }

[Collection("Example disks")]
public class ExampleDiskTests
{
    private static readonly string DisksRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Disks");
    private static readonly string AppRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "App");
    private static readonly WorkspacePath Game = WorkspacePath.Parse("/Game/");
    private static readonly WorkspacePath App = WorkspacePath.Parse("/App/");
    private const int Frames = 64; // per phase: 64 x 16ms, then 64 x 250ms

    // Games that need services only the Desktop runner provides (LuaService: workspace, bios,
    // gameEditor, ...) cannot run headless. List them here with a reason; they are reported as
    // skipped rather than dropped. None of the v1.0.18 example disks currently needs one.
    private static readonly Dictionary<string, string> RunnerOnly = new(StringComparer.Ordinal);

    public static TheoryData<string> LuaGames() => Games(dir => File.Exists(Path.Combine(dir, "code.lua")) && !IsCSharp(dir));

    public static TheoryData<string> CSharpGames() => Games(IsCSharp, includeApiCSharp: true);

    private static TheoryData<string> Games(Func<string, bool> filter, bool includeApiCSharp = false)
    {
        var data = new TheoryData<string>();
        foreach (var info in Directory.GetFiles(DisksRoot, "info.json", SearchOption.AllDirectories)
                     .OrderBy(p => p, StringComparer.Ordinal))
        {
            var dir = Path.GetDirectoryName(info)!;
            var name = Path.GetRelativePath(DisksRoot, dir).Replace('\\', '/');
            if (filter(dir)) data.Add(name);
            // APIExamples ship both code.lua (the runnable example) and a code.cs twin.
            else if (includeApiCSharp && File.Exists(Path.Combine(dir, "code.cs"))) data.Add(name);
        }

        return data;
    }

    private static bool IsCSharp(string dir) =>
        File.ReadAllText(Path.Combine(dir, "info.json")).Contains("\"csharp\"", StringComparison.Ordinal);

    [Fact]
    public void ExampleDisksArePackagedForTheTests()
    {
        foreach (var disk in new[] { "APIExamples", "ArtPacks", "Demoscene", "Games", "TinyCard" })
            Assert.True(Directory.Exists(Path.Combine(DisksRoot, disk)), $"Missing {disk}");
        // 54 API examples + 10 demos + RPG8 + Terminal
        Assert.Equal(66, LuaGames().Count);
        // TinyCard + the 53 API examples that ship a code.cs twin
        Assert.Equal(54, CSharpGames().Count);
        Assert.All(RunnerOnly.Keys, game => Assert.Contains(game, LuaGames().Select(row => row.Data)));
    }

    [Theory]
    [MemberData(nameof(LuaGames))]
    public void LuaExampleRunsHeadless(string game) => RunLuaExample(game, restricted: false);

    // Restricted mode (soft sandbox + game-facing APIs only) must not break any shipped example.
    [Theory]
    [MemberData(nameof(LuaGames))]
    public void LuaExampleRunsHeadlessInRestrictedMode(string game) => RunLuaExample(game, restricted: true);

    private static void RunLuaExample(string game, bool restricted)
    {
        if (RunnerOnly.TryGetValue(game, out var reason)) Assert.Skip($"{game}: {reason}");

        using var workspace = new WorkspaceService(new(Game, new PhysicalFileSystem(Path.Combine(DisksRoot, game))));
        workspace.AddMount(new(App, new PhysicalFileSystem(AppRoot)));
        workspace.osLibPath = App.AppendDirectory("Libs");

        var engine = NewEngine();
        var chip = new LuaGameChip { Restricted = restricted };
        engine.ActivateChip("GameChip", chip);
        Assert.Equal(restricted, chip.LuaScript.Globals.Get("io").IsNil());
        chip.LuaScript.Options.ScriptLoader = new ScriptLoaderUtil(workspace);

        LoadFiles(workspace, engine);

        try
        {
            // Same order as DesktopRunner.BaseActivateEngine.
            chip.LoadScript(chip.DefaultScriptPath);
            engine.ResetGame();
            engine.RunGame();
            RunFrames(engine);
        }
        catch (InterpreterException e) when (e.InnerException is not Microsoft.Xna.Framework.Audio.NoAudioHardwareException)
        {
            Assert.Fail($"{game}: {e.DecoratedMessage ?? e.Message}");
        }
        catch (Exception e) when (IsMissingAudioDevice(e))
        {
            SkipWithoutAudio(game, e);
        }

        AssertFrameNotBlank(game, engine);
    }

    [Theory]
    [MemberData(nameof(CSharpGames))]
    public void CSharpExampleCompilesAgainstTheEngine(string game)
    {
        var dir = Path.Combine(DisksRoot, game);
        var files = Directory.GetFiles(dir, "*.cs", SearchOption.TopDirectoryOnly).ToList();
        if (Directory.Exists(Path.Combine(dir, "Src")))
            files.AddRange(Directory.GetFiles(Path.Combine(dir, "Src"), "*.cs"));
        Assert.NotEmpty(files);

        var gameType = Compile(game, files);
        if (game == "TinyCard")
        {
            var palette = gameType.Assembly.GetType("PixelVision8.Player.TinyCardCanvasPalette")!;
            var canvas = new Canvas(2, 1);
            palette.GetMethod("PaletteFill")!.Invoke(null, new object[] { canvas, 0, 0, 0, null, null });
            Assert.Equal(new[] { 1, 1 }, canvas.GetPixels()); // palette black is visible, not transparent
            palette.GetMethod("PaletteFill")!.Invoke(null, new object[] { canvas, -1, 0, 0, 1, 1 });
            Assert.Equal(new[] { 0, 1 }, canvas.GetPixels());
            var colors = new[] { -1, 0 };
            palette.GetMethod("PalettePixels")!.Invoke(null, new object[] { canvas, 0, 0, 2, 1, colors });
            Assert.Equal(new[] { 0, 1 }, canvas.GetPixels());
            Assert.Equal(new[] { -1, 0 }, colors); // conversion must not mutate shared source arrays
        }

        // Run it too: this is what the Desktop runner does after a successful Roslyn build.
        using var workspace = new WorkspaceService(new(Game, new PhysicalFileSystem(dir)));
        workspace.AddMount(new(App, new PhysicalFileSystem(AppRoot)));
        var engine = NewEngine();
        engine.ActivateChip("GameChip", (AbstractChip)Activator.CreateInstance(gameType)!);
        LoadFiles(workspace, engine);
        try
        {
            engine.ResetGame();
            engine.RunGame();
            RunFrames(engine);
        }
        catch (Exception e) when (IsMissingAudioDevice(e))
        {
            SkipWithoutAudio(game, e);
        }
        AssertFrameNotBlank(game, engine);
    }

    [Fact]
    public void QuickStartSnippetRunsWithMillisecondTiming()
    {
        var markdown = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "quick-start.md"));
        var snippet = System.Text.RegularExpressions.Regex.Match(markdown, @"```\s*lua\s*\r?\n([\s\S]*?)```").Groups[1].Value;
        Assert.NotEmpty(snippet);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(markdown, @"local delayTime = 2000\b").Count);

        using var workspace = new WorkspaceService(new(Game, new PhysicalFileSystem(Path.Combine(AppContext.BaseDirectory, "Fixtures"))));
        workspace.AddMount(new(App, new PhysicalFileSystem(AppRoot)));
        var engine = NewEngine();
        var chip = new LuaGameChip();
        engine.ActivateChip("GameChip", chip);
        LoadFiles(workspace, engine);
        Assert.Equal(DataType.ClrFunction, chip.LuaScript.Globals.Get("Clear").Type);
        Assert.Equal(DataType.Nil, chip.LuaScript.Globals.Get("Fill").Type);
        chip.LuaScript.DoString(snippet + "\nfunction QuickStartDelay() return delay end");
        engine.ResetGame();
        engine.RunGame();
        engine.Update(1999);
        Assert.Equal(1999, chip.LuaScript.Call(chip.LuaScript.Globals["QuickStartDelay"]).Number);
        engine.Draw();
        engine.DisplayChip.Draw(); // Flush sprite requests queued after the display chip's draw phase.
        AssertFrameNotBlank("quick-start", engine);
        engine.Update(2);
        Assert.Equal(0, chip.LuaScript.Call(chip.LuaScript.Globals["QuickStartDelay"]).Number);
        engine.Draw();
        AssertFrameNotBlank("quick-start after two seconds", engine);
    }

    private static PixelVision NewEngine() => new(new[]
    {
        typeof(ColorChip).FullName, typeof(SpriteChip).FullName, typeof(TilemapChip).FullName,
        typeof(FontChip).FullName, typeof(ControllerChip).FullName, typeof(MouseInputChip).FullName,
        typeof(KeyboardInputChip).FullName, typeof(DisplayChip).FullName, typeof(SoundChip).FullName,
        typeof(MusicChip).FullName
    });

    private static void LoadFiles(WorkspaceService workspace, PixelVision engine)
    {
        // Mirrors WorkspaceService.LoadGame: the disk's own files plus loose Fonts/Sprites/Tilemaps
        // images, with the runner's default fonts and flags under /App.
        var files = workspace.GetGameEntities(Game).ToList();
        foreach (var sub in new[] { "Fonts", "Sprites", "Tilemaps" })
        {
            var dir = Game.AppendDirectory(sub);
            if (workspace.Exists(dir))
                files.AddRange(workspace.GetEntities(dir).Where(p => p.EntityName.EndsWith(".png")).Select(p => p.Path));
        }

        files.AddRange(workspace.GetEntities(App.AppendDirectory("Fonts")).Select(p => p.Path));
        files.AddRange(workspace.GetEntities(App.AppendDirectory("Sprites")).Select(p => p.Path));

        var flags = FileFlags.System | FileFlags.Colors | FileFlags.Sprites | FileFlags.Tilemap | FileFlags.Fonts |
                    FileFlags.Sounds | FileFlags.Music | FileFlags.SaveData | FileFlags.MetaSprites;
        var loadService = new LoadService(new WorkspaceFileLoadHelper(workspace));
        loadService.ParseFiles(files.ToArray(), engine, flags);
        loadService.LoadAll();
    }

    // Song examples (PlaySong, PauseSong, ...) need a real audio device: MonoGame throws
    // NoAudioHardwareException on machines without one, such as the Linux and Windows CI
    // runners. Report those as skipped there instead of failing; they still run wherever an
    // audio device exists (developer machines, the macOS runner). Any other error still fails.
    private static bool IsMissingAudioDevice(Exception e)
    {
        for (var current = e; current != null; current = current.InnerException)
            if (current is Microsoft.Xna.Framework.Audio.NoAudioHardwareException) return true;
        return false;
    }

    private static void SkipWithoutAudio(string game, Exception e) =>
        Assert.Skip($"{game}: no audio device on this machine ({e.GetType().Name}: {e.Message})");

    private static void RunFrames(PixelVision engine)
    {
        // 60fps frames first, then long frames so timers fire and scrolling examples reach
        // the end of their tilemaps.
        for (var i = 0; i < Frames * 2; i++)
        {
            engine.Update(i < Frames ? 16 : 250);
            engine.Draw();
        }
    }

    private static void AssertFrameNotBlank(string game, PixelVision engine)
    {
        var pixels = engine.DisplayChip.Pixels;
        Assert.True(pixels.Any(p => p != pixels[0]),
            $"{game}: framebuffer is a single color ({pixels[0]}) after Init + {Frames * 2} frames");
    }

    private static Type Compile(string game, IEnumerable<string> files)
    {
        var trees = files.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), path: Path.GetFileName(f),
            encoding: Encoding.UTF8));
        // Same reference set as DesktopRunner.BuildRoslynGameChip.
        var references = new[]
        {
            Assembly.Load("System.Runtime"), Assembly.Load("System.Private.CoreLib"), Assembly.Load("System.Console"),
            Assembly.Load("Microsoft.CSharp"), typeof(Microsoft.Xna.Framework.Game).Assembly, typeof(GameChip).Assembly,
            Assembly.Load("netstandard"), Assembly.Load("System.Collections"), Assembly.Load("System.Linq"),
            Assembly.Load("System.Linq.Expressions"), Assembly.Load("System.Text.RegularExpressions")
        }.Select(a => MetadataReference.CreateFromFile(a.Location));
        var compiler = CSharpCompilation.Create("ExampleGame_" + game.Replace('/', '_'), trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compiler.Emit(output);
        var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(result.Success, $"{game} ({errors.Count} errors):\n" + string.Join("\n", errors));
        var asm = Assembly.Load(output.ToArray());
        return Assert.Single(asm.GetTypes(), t => typeof(GameChip).IsAssignableFrom(t));
    }
}
