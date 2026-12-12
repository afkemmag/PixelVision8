#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using MoonSharp.Interpreter;
using PixelVision8.Editor;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Restricted mode (BIOS "RestrictedMode": "True") drives the real DesktopRunner.Load path: the real
// WorkspaceServicePlus mounts, info.json runnerType detection, ConfigureEngine, LuaGameChip, LuaService
// registration and ScriptLoaderUtil. Only the MonoGame/window boundary is skipped: the runner is created
// without running its constructor (no window, no graphics device, no debug server on port 1985) and
// error screens are recorded instead of loading the ErrorTool.
[Collection("Example disks")]
public sealed class RestrictedModeTests : IDisposable
{
    private const string GamePath = "/Disks/Untrusted/";
    private const string CSharpGamePath = "/Disks/CSharpGame/";
    private const string ToolPath = "/PixelVisionOS/Tools/FakeTool/";

    // LuaService globals a game must not see in restricted mode (task list plus every other tool API).
    private static readonly string[] BlockedServiceApis =
    {
        "SaveText", "SaveImage", "Save", "SaveTextToFile", "CreateDirectory", "MoveTo", "CopyTo", "Delete",
        "Zip", "CreateDisk", "ReadText", "ReadJson", "ReadImage", "ReadTextFile", "GetEntities",
        "GetEntitiesRecursive", "PathExists", "UniqueFilePath", "NewWorkspacePath", "ClearLog", "ReadLogItems",
        "ReadBiosData", "WriteBiosData", "DocumentPath", "TmpPath", "ShutdownSystem", "QuitCurrentTool",
        "MountDisk", "EjectDisk", "RebuildWorkspace", "DiskPaths", "SharedLibPaths", "LoadGame",
        "GetClipboardText", "SetClipboardText", "ClearClipboardText", "RunBackgroundScript",
        "BackgroundScriptData", "CancelExport", "gameEditor", "PlayWav", "StopWav", "Volume", "Mute", "Scale",
        "Fullscreen", "CropScreen", "EnableCRT", "Brightness", "Sharpness", "ResizeColorMemory",
        "EnableAutoRun", "RefreshActionKeys", "IsExporting", "ReadExportPercent", "ReadExportMessage",
        "NewImage", "SessionID"
    };

    private static readonly string[] AllowedServiceApis =
        { "ControllerConnected", "SystemName", "SystemVersion", "CurrentTime", "OperatingSystem" };

    // Every global a Lua disk sees on master today (Preset_Default + LuaGameChip + LuaService in
    // Playing mode). Captured by running this harness against unmodified origin/master 4b9b45f;
    // default mode and OS tools must keep exactly this set.
    private static readonly string[] FullTrustGlobals =
    {
        "AddScript", "BackgroundColor", "BackgroundScriptData", "BitArray", "Brightness", "Button", "Buttons", "CalculateDistance",
        "CalculateIndex", "CalculatePosition", "CancelExport", "ChangeSizeMode", "Clamp", "Clear", "ClearAllTimers", "ClearClipboardText",
        "ClearLog", "ClearTilemap", "ClearTimer", "Color", "ColorsPerSprite", "ControllerConnected", "CopyTo", "CreateDirectory",
        "CreateDisk", "CropScreen", "CurrentTime", "Delete", "DiskPaths", "Display", "DocumentPath", "DrawColoredText",
        "DrawMetaSprite", "DrawMode", "DrawPixels", "DrawRect", "DrawSprite", "DrawText", "DrawTilemap", "EjectDisk",
        "EnableAutoRun", "EnableBackKey", "EnableCRT", "FindMetaSpriteId", "FindSprite", "Flag", "Fullscreen", "GetClipboardText",
        "GetEntities", "GetEntitiesRecursive", "InputState", "InputString", "IsChannelPlaying", "IsExporting", "Key", "Keys",
        "LoadGame", "LoadScript", "LoadTilemap", "MaskColor", "MaxSpriteCount", "MetaSprite", "MountDisk", "MouseButton",
        "MousePosition", "MouseWheel", "MoveTo", "Mute", "NewCanvas", "NewImage", "NewMetaSprite", "NewPoint",
        "NewRect", "NewSpriteCollection", "NewSpriteData", "NewTimer", "NewWorkspacePath", "OperatingSystem", "PaletteOffset", "PathExists",
        "PauseAllTimers", "PauseSong", "PlayPattern", "PlayPatterns", "PlayRawSound", "PlaySong", "PlaySound", "PlayWav",
        "QuitCurrentTool", "ReadAllMetadata", "ReadBiosData", "ReadExportMessage", "ReadExportPercent", "ReadFPS", "ReadImage", "ReadJson",
        "ReadLogItems", "ReadMetadata", "ReadSaveData", "ReadText", "ReadTextFile", "ReadTilemap", "ReadTotalSprites", "RebuildWorkspace",
        "RedrawDisplay", "RefreshActionKeys", "Repeat", "ReplaceColor", "ResizeColorMemory", "RestoreTilemapCache", "RewindSong", "RunBackgroundScript",
        "Save", "SaveFlags", "SaveImage", "SaveText", "SaveTextToFile", "SaveTilemap", "SaveTilemapCache", "Scale",
        "ScrollPosition", "SessionID", "SetClipboardText", "SharedLibPaths", "Sharpness", "ShutdownSystem", "SongData", "Sound",
        "SplitLines", "Sprite", "SpriteCollection", "SpriteData", "SpriteSize", "SpriteSizes", "StopSong", "StopSound",
        "StopWav", "SystemName", "SystemVersion", "Tile", "TilemapName", "TilemapSize", "TimerDelay", "TimerPaused",
        "TimerTriggered", "TimerValue", "TmpPath", "TotalColors", "TotalSprites", "UniqueFilePath", "UpdateTiles", "Volume",
        "WaveType", "WordWrap", "WriteBiosData", "WriteMetadata", "WriteSaveData", "Zip", "_G", "_MOONSHARP",
        "_VERSION", "__require_clr_impl", "assert", "bit32", "collectgarbage", "coroutine", "dofile", "dynamic",
        "error", "gameEditor", "getmetatable", "io", "ipairs", "json", "load", "loadfile",
        "loadfilesafe", "loadsafe", "math", "next", "os", "pack", "package", "pairs",
        "pcall", "print", "rawequal", "rawget", "rawlen", "rawset", "require", "select",
        "setmetatable", "string", "table", "tonumber", "tostring", "type", "unpack", "xpcall"
    };

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pv8-restricted-" + Guid.NewGuid().ToString("N"));
    private readonly string _victim;

    public RestrictedModeTests()
    {
        _victim = Path.Combine(_root, "victim.txt");
        Directory.CreateDirectory(_root);
        File.WriteAllText(_victim, "keep me");

        var game = Dir("Untrusted");
        File.WriteAllText(Path.Combine(game, "info.json"), "{\"name\":\"Untrusted\",\"runnerType\":\"lua\"}");
        File.WriteAllText(Path.Combine(game, "code.lua"),
            "local helper = require(\"helper\")\nLoadScript(\"extra\")\nloadedHelper = helper.value\n");
        File.WriteAllText(Path.Combine(game, "helper.lua"), "return { value = 41 }\n");
        Directory.CreateDirectory(Path.Combine(game, "Src"));
        File.WriteAllText(Path.Combine(game, "Src", "extra.lua"), "loadedExtra = 1\n");

        var tool = Dir("FakeTool");
        File.WriteAllText(Path.Combine(tool, "info.json"), "{\"name\":\"FakeTool\",\"runnerType\":\"lua\"}");
        File.WriteAllText(Path.Combine(tool, "code.lua"), "toolLoaded = true\n");

        // A deliberately broken C# disk: if it reaches Roslyn the error names code.cs.
        var csharp = Dir("CSharpGame");
        File.WriteAllText(Path.Combine(csharp, "info.json"), "{\"name\":\"CSharpGame\",\"runnerType\":\"csharp\"}");
        File.WriteAllText(Path.Combine(csharp, "code.cs"), "this is not C#");

        File.WriteAllText(Path.Combine(Dir("Libs"), "shared-lib.lua"), "sharedLibValue = 7\n");
        Dir("User");
        Dir("App");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { /* best effort */ }
    }

    private string Dir(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    // --- Restricted game ------------------------------------------------------------------------

    [Fact]
    public void RestrictedGameHasNoHostIoOsOrLoadFunctions()
    {
        var runner = NewRunner(restricted: true);
        var script = LoadLua(runner, GamePath).LuaScript;

        foreach (var name in new[] { "io", "load", "loadsafe", "loadfile", "loadfilesafe", "dofile" })
            Assert.True(script.Globals.Get(name).IsNil(), $"{name} should be nil in restricted mode");

        var os = script.Globals.Get("os").Table;
        foreach (var name in new[] { "remove", "rename", "getenv", "exit", "execute", "tmpname" })
            Assert.True(os.Get(name).IsNil(), $"os.{name} should be nil in restricted mode");

        // Each call fails as a Lua error and touches nothing on the host.
        var victim = _victim.Replace("\\", "/");
        foreach (var code in new[]
                 {
                     $"local f = io.open('{victim}', 'w') f:write('pwned') f:close()",
                     $"os.remove('{victim}')",
                     "return os.getenv('PATH')",
                     "return load('return 1')()",
                     $"return dofile('{victim}')",
                 })
            Assert.ThrowsAny<InterpreterException>(() => script.DoString(code));

        Assert.Equal("keep me", File.ReadAllText(_victim));

        // os.time/os.clock/os.date stay available (OS_Time is part of the soft sandbox).
        Assert.Equal(DataType.Number, script.DoString("return os.time()").Type);
        Assert.Equal(DataType.Number, script.DoString("return os.clock()").Type);
        Assert.Equal(DataType.String, script.DoString("return os.date('%Y')").Type);
    }

    [Fact]
    public void RestrictedGameCannotCallToolOrWorkspaceServiceApis()
    {
        var runner = NewRunner(restricted: true);
        var script = LoadLua(runner, GamePath).LuaScript;

        foreach (var name in BlockedServiceApis)
            Assert.True(script.Globals.Get(name).IsNil(), $"{name} should not be registered in restricted mode");

        Assert.ThrowsAny<InterpreterException>(() =>
            script.DoString("SaveText(NewWorkspacePath('/User/pwned.txt'), 'x')"));
        Assert.ThrowsAny<InterpreterException>(() => script.DoString("WriteBiosData('AutoRun', '/Disks/Untrusted/')"));
        Assert.ThrowsAny<InterpreterException>(() => script.DoString("LoadGame('/PixelVisionOS/Tools/FakeTool/', {})"));
        Assert.ThrowsAny<InterpreterException>(() => script.DoString("RunBackgroundScript('evil', {})"));
        Assert.False(File.Exists(Path.Combine(_root, "User", "pwned.txt")));
        Assert.Equal("", runner.bios.ReadBiosData("AutoRun", ""));

        // Nothing beyond the allow-list leaks in: every LuaService global an OS tool gets is either
        // allowed or absent.
        var full = GlobalNames(LoadLua(NewRunner(restricted: true), ToolPath).LuaScript);
        var restrictedNames = GlobalNames(script);
        foreach (var name in full.Except(restrictedNames))
            Assert.DoesNotContain(name, AllowedServiceApis);
        foreach (var name in restrictedNames.Except(full))
            Assert.Fail($"restricted game gained a global the OS tool does not have: {name}");
    }

    [Fact]
    public void RestrictedGameKeepsGameApisRequireAndLoadScript()
    {
        var runner = NewRunner(restricted: true);
        var chip = LoadLua(runner, GamePath);
        var script = chip.LuaScript;

        foreach (var name in AllowedServiceApis)
            Assert.Equal(DataType.ClrFunction, script.Globals.Get(name).Type);
        foreach (var name in new[] { "Clear", "DrawRect", "DrawText", "WriteSaveData", "ReadSaveData", "LoadScript",
                     "AddScript", "PlaySound", "Button", "NewTimer", "require" })
            Assert.False(script.Globals.Get(name).IsNil(), $"{name} should still be available");

        Assert.Equal("PixelVision8", script.DoString("return SystemName()").String);
        Assert.Equal("2.0.0", script.DoString("return SystemVersion()").String);

        // require resolves /Game/helper.lua and LoadScript resolves /Game/Src/extra.lua through ScriptLoaderUtil;
        // shared libraries under the OS Libs folder are still reachable.
        chip.LoadScript(chip.DefaultScriptPath);
        Assert.Equal(41, script.Globals.Get("loadedHelper").Number);
        Assert.Equal(1, script.Globals.Get("loadedExtra").Number);
        Assert.Equal(41, script.DoString("return require('helper').value").Number);
        script.DoString("require('shared-lib')");
        Assert.Equal(7, script.Globals.Get("sharedLibValue").Number);

        // Game-owned save data and AddScript keep working.
        script.DoString("WriteSaveData('score', '99')");
        Assert.Equal("99", script.DoString("return ReadSaveData('score', '0')").String);
        script.DoString("AddScript('generated.lua', 'generatedValue = 5')");
        Assert.Equal(5, script.Globals.Get("generatedValue").Number);
    }

    [Fact]
    public void RestrictedGameDoesNotFallBackToTheHostFileLoader()
    {
        var runner = NewRunner(restricted: true);
        var chip = LoadLua(runner, GamePath, useWorkspaceLoader: false);
        var victim = Path.ChangeExtension(_victim, ".lua");
        File.WriteAllText(victim, "hostFileRan = true");

        Assert.ThrowsAny<Exception>(() => chip.LoadScript(victim.Replace("\\", "/")));
        Assert.ThrowsAny<Exception>(() => chip.LuaScript.DoString($"require('{victim.Replace("\\", "/")}')"));
        Assert.True(chip.LuaScript.Globals.Get("hostFileRan").IsNil());
    }

    [Fact]
    public void RestrictedModeRefusesCSharpDisksBeforeCompiling()
    {
        var runner = NewRunner(restricted: true);

        Assert.False(runner.Load(CSharpGamePath, RunnerMode.Playing, new Dictionary<string, string>()));

        var error = Assert.Single(runner.Errors);
        Assert.Contains("Restricted mode", error, StringComparison.Ordinal);
        Assert.Contains("C#", error, StringComparison.Ordinal);
        Assert.DoesNotContain("code.cs", error, StringComparison.Ordinal);
        Assert.Contains(runner.Log, line => line.Contains("Restricted mode", StringComparison.Ordinal));
        Assert.Null(runner.Engine);
    }

    // --- OS tools and default mode ------------------------------------------------------------------

    [Theory]
    [InlineData(true, ToolPath)] // Pixel Vision OS keeps full access in restricted mode.
    [InlineData(false, ToolPath)]
    [InlineData(false, GamePath)] // Default mode: games are unchanged.
    public void FullTrustDisksKeepEveryApi(bool restricted, string path)
    {
        var runner = NewRunner(restricted);
        var script = LoadLua(runner, path).LuaScript;

        Assert.Equal(FullTrustGlobals.OrderBy(n => n, StringComparer.Ordinal),
            GlobalNames(script).OrderBy(n => n, StringComparer.Ordinal));

        var os = script.Globals.Get("os").Table;
        foreach (var name in new[] { "remove", "rename", "getenv", "exit", "execute", "tmpname", "time" })
            Assert.False(os.Get(name).IsNil(), $"os.{name}");
        Assert.Equal(DataType.Table, script.Globals.Get("io").Type);
        Assert.Equal(DataType.ClrFunction, script.Globals.Get("ReadBiosData").Type);

        // Full trust really works: write through Lua io, read the BIOS, save a workspace file.
        var hostFile = Path.Combine(_root, "full-trust.txt").Replace("\\", "/");
        script.DoString($"local f = io.open('{hostFile}', 'w') f:write('ok') f:close()");
        Assert.Equal("ok", File.ReadAllText(hostFile));
        script.DoString("SaveText(NewWorkspacePath('/User/tool-output.txt'), 'saved')");
        Assert.Equal("saved", File.ReadAllText(Path.Combine(_root, "User", "tool-output.txt")));
        script.DoString("WriteBiosData('ToolSetting', 'on')");
        Assert.Equal("on", runner.bios.ReadBiosData("ToolSetting", "off"));
        Assert.Equal(5, script.DoString("return load('return 5')()").Number);
    }

    [Fact]
    public void DefaultModeStillCompilesCSharpDisks()
    {
        var runner = NewRunner(restricted: false);

        runner.Load(CSharpGamePath, RunnerMode.Playing, new Dictionary<string, string>());

        // The broken code.cs reached Roslyn, exactly as before.
        Assert.True(runner.Errors.Any(e => e.Contains("code.cs", StringComparison.Ordinal)), string.Join("\n", runner.Errors));
        Assert.DoesNotContain(runner.Errors, e => e.Contains("Restricted mode", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("True", "/Disks/Untrusted/", true)]
    [InlineData("true", "/Disks/Untrusted/", true)]
    [InlineData("True", "/PixelVisionOS/Tools/FakeTool/", false)]
    [InlineData("False", "/Disks/Untrusted/", false)]
    [InlineData(null, "/Disks/Untrusted/", false)] // setting absent: default off
    [InlineData("yes", "/Disks/Untrusted/", false)]
    public void BiosSettingDecidesWhichGamesAreRestricted(string? setting, string path, bool expectRestricted)
    {
        var runner = NewRunner(restricted: false);
        if (setting != null) runner.bios.UpdateBiosData("RestrictedMode", setting);
        var script = LoadLua(runner, path).LuaScript;

        Assert.Equal(expectRestricted, script.Globals.Get("io").IsNil());
        Assert.Equal(expectRestricted, script.Globals.Get("SaveText").IsNil());
    }

    [Theory]
    [InlineData("/PixelVisionOS/../Disks/Untrusted/")]
    [InlineData("/PixelVisionOS/./../Disks/Untrusted/")]
    [InlineData("/pixelvisionos/Tools/FakeTool/")]
    [InlineData("/Workspace/PixelVisionOS/Tools/FakeTool/")]
    [InlineData("/Disks/PixelVisionOS/")]
    public void LookalikeOsPathsAreNotTrusted(string path)
    {
        Assert.False(IsTrustedSystemPath(path));
    }

    [Theory]
    [InlineData("/PixelVisionOS/Tools/BootTool/")]
    [InlineData("/PixelVisionOS/Tools/WorkspaceTool/")]
    [InlineData("/PixelVisionOS/Tools/LoadTool/")]
    public void OsToolPathsAreTrusted(string path)
    {
        Assert.True(IsTrustedSystemPath(path));
    }

    // --- Harness -------------------------------------------------------------------------------

    private static bool IsTrustedSystemPath(string path)
    {
        var policy = typeof(DesktopRunner).Assembly.GetType("PixelVision8.Runner.RestrictedModePolicy");
        Assert.NotNull(policy);
        var method = policy!.GetMethod("IsSystemPath", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);
        return (bool)method!.Invoke(null, new object[] { path })!;
    }

    private static List<string> GlobalNames(Script script) =>
        script.Globals.Keys.Where(k => k.Type == DataType.String).Select(k => k.String).ToList();

    private LuaGameChip LoadLua(TestRunner runner, string path, bool useWorkspaceLoader = true)
    {
        Assert.True(runner.Load(path, RunnerMode.Playing, new Dictionary<string, string>()),
            string.Join("\n", runner.Errors));
        Assert.Empty(runner.Errors);
        var chip = Assert.IsType<LuaGameChip>(runner.Engine!.GameChip);
        // DesktopRunner.CreateLoadService installs ScriptLoaderUtil as Script.DefaultOptions.ScriptLoader;
        // set it per script here so tests do not change the process-wide default.
        if (useWorkspaceLoader) chip.LuaScript.Options.ScriptLoader = new ScriptLoaderUtil(runner.workspaceService);
        return chip;
    }

    private TestRunner NewRunner(bool restricted)
    {
        var runner = (TestRunner)RuntimeHelpers.GetUninitializedObject(typeof(TestRunner));
        var workspace = new WorkspaceServicePlus(new(WorkspacePath.Parse("/App/"), new PhysicalFileSystem(Path.Combine(_root, "App"))));
        workspace.AddMount(new(WorkspacePath.Parse("/User/"), new PhysicalFileSystem(Path.Combine(_root, "User"))));
        workspace.AddMount(new(WorkspacePath.Parse(GamePath), new PhysicalFileSystem(Path.Combine(_root, "Untrusted"))));
        workspace.AddMount(new(WorkspacePath.Parse(CSharpGamePath), new PhysicalFileSystem(Path.Combine(_root, "CSharpGame"))));
        workspace.AddMount(new(WorkspacePath.Parse(ToolPath), new PhysicalFileSystem(Path.Combine(_root, "FakeTool"))));
        workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/Libs/"), new PhysicalFileSystem(Path.Combine(_root, "Libs"))));
        workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
        // DesktopRunner.ConfigureWorkspace default ("FileExtensions" in the BIOS) includes .cs files.
        workspace.fileExtensions = "png,lua,json,txt,wav,cs".Split(',').ToList();
        runner.Init(workspace, restricted);
        return runner;
    }

    private sealed class TestRunner : DesktopRunner
    {
        private TestRunner() : base("") { }

        public List<string> Errors = null!;
        public List<string> Log = null!;
        public PixelVision? Engine => TmpEngine;

        public void Init(WorkspaceServicePlus workspace, bool restricted)
        {
            Errors = new List<string>();
            Log = new List<string>();
            workspaceService = workspace;
            workspaceServicePlus = workspace;
            bios = new BiosService();
            userBiosPath = WorkspacePath.Parse("/User/user-bios.json");
            if (restricted)
            {
                bios.UpdateBiosData("RestrictedMode", "True");
                bios.ClearUserChanges();
            }
            systemName = "PixelVision8";
            SystemVersion = "2.0.0";
            mode = RunnerMode.Playing;
            loadHistory = new List<KeyValuePair<string, Dictionary<string, string>>>();
            loadService = new LoadService(new WorkspaceFileLoadHelper(workspace));
            ExportService = new GameDataExportService();
            Set(typeof(DesktopRunner), "<ServiceManager>k__BackingField", new ServiceManager());
            // Keyboard defaults normally come from the field initializer; every InputMap entry needs a key.
            Set(typeof(DesktopRunner), "defaultKeys", Enum.GetNames(typeof(InputMap))
                .ToDictionary(name => name, _ => (int)Microsoft.Xna.Framework.Input.Keys.A));
            Set(typeof(DesktopRunner), "defaultChips", new List<string>
            {
                typeof(ColorChip).FullName!, typeof(SpriteChip).FullName!, typeof(TilemapChip).FullName!,
                typeof(FontChip).FullName!, typeof(ControllerChip).FullName!, typeof(MouseInputChip).FullName!,
                typeof(KeyboardInputChip).FullName!, typeof(DisplayChip).FullName!, typeof(SoundChip).FullName!,
                typeof(MusicChip).FullName!
            });
        }

        private void Set(Type type, string field, object value) =>
            (type.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
             ?? throw new MissingFieldException(type.Name, field)).SetValue(this, value);

        public override void DisplayError(ErrorCode code, Dictionary<string, string>? tokens = null,
            Exception? exception = null)
        {
            Errors.Add(code + ": " + string.Join(" | ", tokens?.Values ?? Enumerable.Empty<string>()) +
                       (exception == null ? "" : "\n" + exception));
        }

        public override void DisplayWarning(string message) => Log.Add(message);
    }
}
