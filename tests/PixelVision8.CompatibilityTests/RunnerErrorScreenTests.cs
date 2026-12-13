#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using PixelVision8.Player;
using PixelVision8.Runner;
using Xunit;

namespace PixelVision8.CompatibilityTests;

/// <summary>
///     The Lua, C# and Roslyn runners play one game folder and have no Pixel Vision OS ErrorTool. These tests drive
///     the real runner classes (compiled into this project) without a window: the runner is created uninitialized,
///     the private load/reload methods are called by reflection, and the GPU-only parts are kept out of the way
///     (game folders hold no PNGs and the display target resize is skipped).
/// </summary>
public class RunnerErrorScreenTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pv8-runner-errors-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private const string ValidLua = "frames = 0\nfunction Init() started = true end\nfunction Update(delta) frames = frames + 1 end\n";
    private const string BrokenLua = "function Init()\n  local x = = 1\nend\n";

    // Lua runner

    [Fact]
    public void LuaSyntaxErrorAtStartupShowsTheErrorScreenInsteadOfCrashing()
    {
        Write("code.lua", BrokenLua);
        var runner = NewRunner<TestLuaRunner>();

        runner.Load();

        var screen = AssertErrorScreen(runner);
        Assert.Contains("code.lua", screen.Message);
        Assert.Contains("(2,", screen.Message); // line 2 of code.lua
        Assert.Contains("Ctrl+R", screen.Hint);
    }

    [Fact]
    public void LuaRuntimeErrorInInitShowsTheErrorScreen()
    {
        Write("code.lua", "function Init()\n  error('boom in init')\nend\n");
        var runner = NewRunner<TestLuaRunner>();

        runner.Load();

        Assert.Contains("boom in init", AssertErrorScreen(runner).Message);
    }

    [Fact]
    public void LuaReloadAfterFixingTheFileRunsTheGame()
    {
        Write("code.lua", BrokenLua);
        var runner = NewRunner<TestLuaRunner>();
        runner.Load();
        AssertErrorScreen(runner);

        Write("code.lua", ValidLua);
        PressReload(runner, Keys.LeftControl);

        var game = Assert.IsType<LuaGameChip>(runner.ActiveEngine.GameChip);
        Assert.True(game.LuaScript.Globals.Get("started").Boolean);
    }

    [Fact]
    public void LuaReloadMidSessionWithABrokenFileShowsTheErrorScreen()
    {
        Write("code.lua", ValidLua);
        var runner = NewRunner<TestLuaRunner>();
        runner.Load();
        Assert.IsType<LuaGameChip>(runner.ActiveEngine.GameChip);

        Write("code.lua", BrokenLua);
        PressReload(runner, Keys.LeftControl);

        Assert.Contains("code.lua", AssertErrorScreen(runner).Message);
    }

    [Fact]
    public void LuaRightControlAlsoReloads()
    {
        Write("code.lua", ValidLua);
        var runner = NewRunner<TestLuaRunner>();
        runner.Load();
        var before = runner.ActiveEngine;

        PressReload(runner, Keys.RightControl);

        Assert.NotSame(before, runner.ActiveEngine);
        Assert.IsType<LuaGameChip>(runner.ActiveEngine.GameChip);
    }

    [Fact]
    public void LuaRuntimeErrorInUpdateShowsTheErrorScreen()
    {
        Write("code.lua", "function Update(delta)\n  error('boom in update')\nend\n");
        var runner = NewRunner<TestLuaRunner>();
        runner.Load();
        Assert.IsType<LuaGameChip>(runner.ActiveEngine.GameChip);

        runner.Active = true;
        runner.Step();

        Assert.Contains("boom in update", AssertErrorScreen(runner).Message);
    }

    [Fact]
    public void LuaScriptLoaderKeepsLeadingSlashPathsInsideTheGameFolder()
    {
        Write("lib.lua", "return 42");
        var loader = new ScriptLoader(_root);

        var file = loader.ResolveFileName("/lib", null);
        Assert.Equal("return 42", loader.LoadFile(file, null));

        var module = loader.ResolveModuleName("/lib", null);
        Assert.Equal("return 42", loader.LoadFile(module, null));

        // MoonSharp passes the full path from ResolveModuleName back through ResolveFileName; on macOS/Linux it
        // starts with '/' and must not be cut down to a relative path.
        var unixLoader = new ScriptLoader("/games/demo");
        Assert.Equal("/games/demo/lib.lua", unixLoader.ResolveFileName("/games/demo/lib.lua", null));
        Assert.Equal("lib.lua", unixLoader.ResolveFileName("/lib", null));
    }

    [Fact]
    public void LuaRequireWithLeadingSlashLoadsTheGameModule()
    {
        Write("lib.lua", "return { answer = 42 }");
        Write("code.lua", "local lib = require('/lib')\nanswer = lib.answer\n");
        var runner = NewRunner<TestLuaRunner>();

        runner.Load();

        var game = Assert.IsType<LuaGameChip>(runner.ActiveEngine.GameChip);
        Assert.Equal(42, game.LuaScript.Globals.Get("answer").Number);
    }

    // C# runner

    [Fact]
    public void CSharpMissingContentFolderShowsTheErrorScreen()
    {
        var runner = NewRunner<TestCSharpRunner>(Path.Combine(_root, "Missing"));
        SetField(typeof(CSharpRunner), runner, "gameClass", typeof(QuietGameChip).AssemblyQualifiedName);

        runner.Load();

        Assert.Contains("DirectoryNotFoundException", AssertErrorScreen(runner).Message);
    }

    [Fact]
    public void CSharpUnknownGameClassShowsTheErrorScreen()
    {
        var runner = NewRunner<TestCSharpRunner>();
        SetField(typeof(CSharpRunner), runner, "gameClass", "PixelVision8.Player.NoSuchGame");

        runner.Load();

        Assert.Contains("PixelVision8.Player.NoSuchGame", AssertErrorScreen(runner).Message);
    }

    [Fact]
    public void CSharpExceptionInInitShowsTheErrorScreen()
    {
        var runner = NewRunner<TestCSharpRunner>();
        SetField(typeof(CSharpRunner), runner, "gameClass", typeof(ThrowingGameChip).AssemblyQualifiedName);

        runner.Load();

        Assert.Contains("boom in C# init", AssertErrorScreen(runner).Message);
    }

    [Fact]
    public void CSharpValidGameStillRuns()
    {
        var runner = NewRunner<TestCSharpRunner>();
        SetField(typeof(CSharpRunner), runner, "gameClass", typeof(QuietGameChip).AssemblyQualifiedName);

        runner.Load();

        Assert.True(Assert.IsType<QuietGameChip>(runner.ActiveEngine.GameChip).Started);
    }

    // Roslyn runner

    private const string ValidCSharp =
        "namespace PixelVision8.Player { public class CustomGameChip : GameChip { public bool Started; public override void Init() { Started = true; } } }";

    [Fact]
    public void RoslynCompileErrorShowsTheCompilerMessage()
    {
        Write("code.cs", "namespace PixelVision8.Player\n{\n    public class CustomGameChip : GameChip\n    {\n        int x = \n    }\n}\n");
        var runner = NewRunner<TestRoslynRunner>();

        runner.Load();

        var screen = AssertErrorScreen(runner);
        Assert.StartsWith("code.cs: Line 5 Pos 16: Invalid expression term '}'", screen.Message);
        Assert.Contains("Ctrl+R", screen.Hint);
    }

    [Fact]
    public void RoslynGameWithoutAGameChipClassShowsTheErrorScreen()
    {
        Write("code.cs", "namespace PixelVision8.Player { public class NotAGame { } }");
        var runner = NewRunner<TestRoslynRunner>();

        runner.Load();

        Assert.Contains("extends GameChip", AssertErrorScreen(runner).Message);
    }

    [Fact]
    public void RoslynReloadAfterFixingTheFileRunsTheGame()
    {
        Write("code.cs", "namespace PixelVision8.Player { public class CustomGameChip : GameChip { oops } }");
        var runner = NewRunner<TestRoslynRunner>();
        runner.Load();
        AssertErrorScreen(runner);

        Write("code.cs", ValidCSharp);
        PressReload(runner, Keys.RightControl);

        var game = runner.ActiveEngine.GameChip;
        Assert.Equal("CustomGameChip", game.GetType().Name);
        Assert.True((bool)game.GetType().GetField("Started")!.GetValue(game)!);
    }

    // Error screen

    [Fact]
    public void ErrorScreenWritesTheWrappedMessageWithTheDefaultFont()
    {
        var fonts = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "App", "Fonts"), "*.font.png");
        var message = "code.lua:(2,12-13): unexpected symbol near '=' and a long tail so the line has to wrap";
        var engine = ErrorScreenChip.CreateEngine(message, "Fix the file and press Ctrl+R to reload.", fonts);
        engine.ResetGame();
        engine.RunGame();

        var screen = Assert.IsType<ErrorScreenChip>(engine.GameChip);
        Assert.Equal(ErrorScreenChip.Title, screen.Lines[0]);
        Assert.All(screen.Lines, line => Assert.True(line.Length <= 30, line));
        Assert.Contains("unexpected symbol near '='", string.Join(" ", screen.Lines));

        engine.Update(16);
        engine.Draw();

        // Text pixels differ from the cleared background in the first text row (y 8-15).
        var pixels = engine.DisplayChip.Pixels;
        var width = engine.DisplayChip.Width;
        var background = pixels[0];
        Assert.Contains(Enumerable.Range(8 * width, 8 * width), i => pixels[i] != background);
        Assert.All(Enumerable.Range(0, 8 * width), i => Assert.Equal(background, pixels[i]));
    }

    [Fact]
    public void ErrorScreenWithoutFontsStillClearsTheDisplay()
    {
        var engine = ErrorScreenChip.CreateEngine("no fonts", "", Array.Empty<string>());
        engine.ResetGame();
        engine.RunGame();

        engine.Update(16);
        engine.Draw();

        var pixels = engine.DisplayChip.Pixels;
        Assert.All(pixels, p => Assert.Equal(pixels[0], p));
    }

    // Helpers

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_root, name), text);

    private static ErrorScreenChip AssertErrorScreen(GameRunner runner)
    {
        Assert.NotNull(runner.ActiveEngine);
        return Assert.IsType<ErrorScreenChip>(runner.ActiveEngine.GameChip);
    }

    /// <summary>
    ///     Holds Ctrl for two frames and releases R. The runner is inactive so the engine does not poll the real
    ///     keyboard over the injected state.
    /// </summary>
    private static void PressReload(ITestRunner runner, Keys control)
    {
        var keyboard = ((GameRunner)runner).ActiveEngine.KeyboardInputChip;
        Assert.NotNull(keyboard);
        keyboard.previousKeyboardState = new KeyboardState(control, Keys.R);
        keyboard.currentKeyboardState = new KeyboardState(control);
        runner.Active = false;
        runner.Step();
    }

    private T NewRunner<T>(string? root = null) where T : GameRunner
    {
        var runner = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(runner);
        SetField(typeof(GameRunner), runner, "RootPath", root ?? _root);
        // Only PNG decoding reads the graphics device; these game folders have no PNGs.
        SetField(typeof(GameRunner), runner, "Graphics", RuntimeHelpers.GetUninitializedObject(typeof(GraphicsDeviceManager)));
        return runner;
    }

    private static void SetField(Type type, object target, string name, object? value) =>
        type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static void Invoke(Type type, object target, string name) =>
        type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, null);

    private interface ITestRunner
    {
        bool Active { get; set; }
        void Step();
    }

    private static readonly GameTime Frame = new(TimeSpan.FromMilliseconds(16), TimeSpan.FromMilliseconds(16));

    private sealed class TestLuaRunner : LuaRunner, ITestRunner
    {
        private TestLuaRunner() : base(null) { }
        public bool Active { get; set; }
        protected override bool RunnerActive => Active;
        public void Load() => Invoke(typeof(LuaRunner), this, "LoadDefaultGame");
        public void Step() => Update(Frame);
    }

    private sealed class TestCSharpRunner : CSharpRunner, ITestRunner
    {
        private TestCSharpRunner() : base(null, null) { }
        public bool Active { get; set; }
        protected override bool RunnerActive => Active;
        public override void ResetResolution() { } // needs the window's display target
        public void Load() => Invoke(typeof(CSharpRunner), this, "LoadDefaultGame");
        public void Step() => Update(Frame);
    }

    private sealed class TestRoslynRunner : RoslynRunner, ITestRunner
    {
        private TestRoslynRunner() : base(null) { }
        public bool Active { get; set; }
        protected override bool RunnerActive => Active;
        public override void ResetResolution() { } // needs the window's display target
        public void Load() => Invoke(typeof(RoslynRunner), this, "LoadDefaultGame");
        public void Step() => Update(Frame);
    }

    public sealed class QuietGameChip : GameChip
    {
        public bool Started;
        public override void Init() => Started = true;
    }

    public sealed class ThrowingGameChip : GameChip
    {
        public override void Init() => throw new InvalidOperationException("boom in C# init");
    }
}
