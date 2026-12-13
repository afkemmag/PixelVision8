#nullable enable
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using PixelVision8.Editor;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;
using PvButtons = PixelVision8.Player.Buttons;

namespace PixelVision8.CompatibilityTests;

// Drives the real DesktopRunner Load/Update/SaveBiosChanges code. The runner is created without its
// constructor (no window, graphics device or port 1985 listener); error screens, Back and the window title
// are recorded instead of touching the ErrorTool or the OS window.
[Collection("Example disks")]
public sealed class DesktopInputAndLoadErrorTests : IDisposable
{
    private const string GamePath = "/Disks/Game/";
    private const string BrokenTilemapPath = "/Disks/BrokenTilemap/";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pv8-desktop-input-" + Guid.NewGuid().ToString("N"));

    public DesktopInputAndLoadErrorTests()
    {
        var game = Dir("Game");
        File.WriteAllText(Path.Combine(game, "info.json"), "{\"name\":\"Game\",\"runnerType\":\"lua\"}");
        File.WriteAllText(Path.Combine(game, "code.lua"), "function Update() end\n");

        // tilemap.json whose object layer has no "objects" list: TilemapJsonParser throws
        // "Unable to parse 'tilemap.json' file. It may be corrupt..." while the background loader runs.
        var broken = Dir("BrokenTilemap");
        File.WriteAllText(Path.Combine(broken, "info.json"), "{\"name\":\"BrokenTilemap\",\"runnerType\":\"lua\"}");
        File.WriteAllText(Path.Combine(broken, "code.lua"), "function Update() end\n");
        File.WriteAllText(Path.Combine(broken, "tilemap.json"), "{\"version\":2,\"layers\":[{\"type\":\"objectgroup\"}]}");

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

    private string UserBiosFile => Path.Combine(_root, "User", "user-bios.json");

    // --- Bug 1: key remaps for every button of both players ---------------------------------------

    [Fact]
    public void BiosKeyRemapsApplyToEveryButtonOfBothPlayers()
    {
        var runner = NewRunner();
        // What the Settings tool writes after remapping (values are MonoGame key codes stored as strings).
        var remap = new Dictionary<string, Keys>
        {
            ["Player1UpKey"] = Keys.W, ["Player1DownKey"] = Keys.S, ["Player1LeftKey"] = Keys.A,
            ["Player1RightKey"] = Keys.D, ["Player1SelectKey"] = Keys.Q, ["Player1StartKey"] = Keys.E,
            ["Player1AKey"] = Keys.Z, ["Player1BKey"] = Keys.V,
            ["Player2UpKey"] = Keys.NumPad8, ["Player2DownKey"] = Keys.NumPad2, ["Player2LeftKey"] = Keys.NumPad4,
            ["Player2RightKey"] = Keys.NumPad6, ["Player2SelectKey"] = Keys.NumPad7, ["Player2StartKey"] = Keys.NumPad9,
            ["Player2AKey"] = Keys.NumPad1, ["Player2BKey"] = Keys.NumPad3,
        };
        foreach (var pair in remap) runner.bios.UpdateBiosData(pair.Key, ((int)pair.Value).ToString());

        var chip = LoadGame(runner).ControllerChip;

        foreach (var player in new[] { 1, 2 })
        foreach (var button in Enum.GetValues<PvButtons>())
            Assert.Equal($"Player{player}{button}Key={remap[$"Player{player}{button}Key"]}",
                $"Player{player}{button}Key={chip.GetController(player - 1).KeyboardMap[button]}");

        // The remapped Player 1 A key really drives Button(A) in a game; the old X key no longer does.
        SetControllerKeyboard(chip, new[] { Keys.Z }, new[] { Keys.Z });
        Assert.True(chip.ButtonDown(PvButtons.A, 0));
        SetControllerKeyboard(chip, new[] { Keys.X }, new[] { Keys.X });
        Assert.False(chip.ButtonDown(PvButtons.A, 0));
    }

    [Fact]
    public void DefaultBiosKeysGivePlayerTwoJLeftAndLRight()
    {
        var runner = NewRunner();
        var map = LoadGame(runner).ControllerChip.GetController(1).KeyboardMap;

        // DesktopRunner.defaultKeys and the Settings tool's key map: J is left, L is right.
        Assert.Equal(Keys.J, map[PvButtons.Left]);
        Assert.Equal(Keys.L, map[PvButtons.Right]);
        Assert.Equal(new[] { "Up=I", "Down=K", "Left=J", "Right=L", "Select=OemSemicolon", "Start=OemComma", "A=Enter", "B=RightShift" },
            new[] { PvButtons.Up, PvButtons.Down, PvButtons.Left, PvButtons.Right, PvButtons.Select, PvButtons.Start, PvButtons.A, PvButtons.B }
                .Select(b => $"{b}={map[b]}"));
    }

    // --- Bug 2: Right Ctrl shortcuts and the configured Back key ---------------------------------

    [Theory]
    [InlineData(Keys.LeftControl)]
    [InlineData(Keys.RightControl)]
    public void EitherCtrlKeyTriggersTheRecordShortcut(Keys ctrl)
    {
        var runner = NewRunner();
        LoadGame(runner);
        runner.Activate();

        // Ctrl held for two frames and the record key (D3 by default) released this frame.
        runner.Frame(current: new[] { ctrl }, previous: new[] { ctrl, Keys.D3 });

        Assert.True(runner.Recording, $"{ctrl}+3 should start recording");
        Assert.Equal(0, runner.BackCalls);
    }

    [Fact]
    public void BackUsesTheBackKeyFromTheBios()
    {
        var runner = NewRunner();
        runner.bios.UpdateBiosData("BackKey", ((int)Keys.F1).ToString());
        runner.RefreshActionKeys();
        LoadGame(runner);
        runner.Activate();

        runner.Frame(current: Array.Empty<Keys>(), previous: new[] { Keys.Escape });
        Assert.Equal(0, runner.BackCalls);

        runner.Frame(current: Array.Empty<Keys>(), previous: new[] { Keys.F1 });
        Assert.Equal(1, runner.BackCalls);
    }

    [Fact]
    public void EscapeIsStillTheDefaultBackKey()
    {
        var runner = NewRunner();
        runner.RefreshActionKeys();
        LoadGame(runner);
        runner.Activate();

        runner.Frame(current: Array.Empty<Keys>(), previous: new[] { Keys.Escape });
        Assert.Equal(1, runner.BackCalls);
    }

    // --- Bug 3: background loader errors reach the error screen ------------------------------------

    [Fact]
    public void CorruptTilemapDuringBackgroundLoadShowsTheErrorScreen()
    {
        var runner = NewRunner();

        // Same hand-off the LoadTool makes: StartNextPreload loads the queued game and starts the background loader.
        runner.QueueNextGame(BrokenTilemapPath);
        runner.StartNextPreload();
        Assert.Empty(runner.Errors);
        // Give the runner an engine so Update runs (in the app the LoadTool is still the active engine).
        runner.Activate();

        // The worker fails on another thread; the runner reports it from its main-thread Update.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (runner.Errors.Count == 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
            runner.Frame(Array.Empty<Keys>(), Array.Empty<Keys>());
        }

        var error = Assert.Single(runner.Errors);
        Assert.StartsWith("Exception:", error, StringComparison.Ordinal);
        Assert.Contains("tilemap.json", error, StringComparison.Ordinal);
        // The loader never finished, so the LoadTool spinner alone would never have ended.
        Assert.True(runner.loadService.Percent < 1f);

        // The error is reported once, not on every frame.
        runner.Frame(Array.Empty<Keys>(), Array.Empty<Keys>());
        Assert.Single(runner.Errors);
    }

    // --- Bug 4: unreadable user-bios.json -----------------------------------------------------------

    [Theory]
    [InlineData("xyz")]
    [InlineData("{")]
    [InlineData("[1, 2]")]
    [InlineData("\"text\"")]
    public void UnparsableUserBiosIsBackedUpAndReplacedInsteadOfCrashing(string contents)
    {
        File.WriteAllText(UserBiosFile, contents);
        var runner = NewRunner();
        runner.bios.UpdateBiosData("Volume", "40");

        runner.SaveBiosChanges();

        var saved = Json.Deserialize(File.ReadAllText(UserBiosFile)) as Dictionary<string, object>;
        Assert.NotNull(saved);
        Assert.Equal("40", saved!["Volume"]);

        // The user's broken file is kept next to it instead of being silently overwritten.
        var backup = Assert.Single(Directory.GetFiles(Path.Combine(_root, "User"), "user-bios-invalid*.json"));
        Assert.Equal(contents, File.ReadAllText(backup));
        Assert.Contains(runner.Log, l => l.Contains("user-bios.json", StringComparison.Ordinal) &&
                                         l.Contains(Path.GetFileName(backup), StringComparison.Ordinal));

        // Once repaired, later saves do not make more backups.
        runner.SaveBiosChanges();
        Assert.Single(Directory.GetFiles(Path.Combine(_root, "User"), "user-bios-invalid*.json"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t")]
    public void BlankUserBiosIsTreatedAsEmpty(string contents)
    {
        File.WriteAllText(UserBiosFile, contents);
        var runner = NewRunner();
        runner.bios.UpdateBiosData("Volume", "40");

        runner.SaveBiosChanges();

        var saved = Json.Deserialize(File.ReadAllText(UserBiosFile)) as Dictionary<string, object>;
        Assert.Equal("40", saved!["Volume"]);
        // Nothing worth keeping, so no backup.
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "User"), "user-bios-invalid*.json"));
    }

    [Fact]
    public void ValidUserBiosKeepsExistingSettings()
    {
        File.WriteAllText(UserBiosFile, "{\"Scale\":\"3\",\"Volume\":\"10\"}");
        var runner = NewRunner();
        runner.bios.UpdateBiosData("Volume", "40");

        runner.SaveBiosChanges();

        var saved = Json.Deserialize(File.ReadAllText(UserBiosFile)) as Dictionary<string, object>;
        Assert.Equal("3", saved!["Scale"]);
        Assert.Equal("40", saved["Volume"]);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "User"), "user-bios-invalid*.json"));
        Assert.Empty(runner.Log);
    }

    [Fact]
    public void GamesStillLoadWhenUserBiosIsUnparsable()
    {
        // Every Load runs ConfigureEngine -> SaveBiosChanges. On master this threw for "xyz", so every load,
        // including the ErrorTool's, failed (black screen).
        File.WriteAllText(UserBiosFile, "xyz");
        var runner = NewRunner();
        runner.bios.UpdateBiosData("Volume", "40");

        Assert.True(runner.Load(GamePath, RunnerMode.Playing, new Dictionary<string, string>()),
            string.Join("\n", runner.Errors));
        Assert.Empty(runner.Errors);
    }

    // --- Harness -------------------------------------------------------------------------------

    private static readonly FieldInfo ControllerCurrentKeys =
        typeof(ControllerChip).GetField("_currentKeyboardState", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly FieldInfo ControllerPreviousKeys =
        typeof(ControllerChip).GetField("_previousKeyboardState", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static void SetControllerKeyboard(ControllerChip chip, Keys[] current, Keys[] previous)
    {
        ControllerCurrentKeys.SetValue(chip, new KeyboardState(current));
        ControllerPreviousKeys.SetValue(chip, new KeyboardState(previous));
    }

    private static PixelVision LoadGame(TestRunner runner)
    {
        Assert.True(runner.Load(GamePath, RunnerMode.Playing, new Dictionary<string, string>()),
            string.Join("\n", runner.Errors));
        Assert.Empty(runner.Errors);
        return runner.Engine!;
    }

    private TestRunner NewRunner()
    {
        var runner = (TestRunner)RuntimeHelpers.GetUninitializedObject(typeof(TestRunner));
        var workspace = new WorkspaceServicePlus(new(WorkspacePath.Parse("/App/"), new PhysicalFileSystem(Path.Combine(_root, "App"))));
        workspace.AddMount(new(WorkspacePath.Parse("/User/"), new PhysicalFileSystem(Path.Combine(_root, "User"))));
        workspace.AddMount(new(WorkspacePath.Parse(GamePath), new PhysicalFileSystem(Path.Combine(_root, "Game"))));
        workspace.AddMount(new(WorkspacePath.Parse(BrokenTilemapPath), new PhysicalFileSystem(Path.Combine(_root, "BrokenTilemap"))));
        workspace.fileExtensions = "png,lua,json,txt,wav".Split(',').ToList();
        runner.Init(workspace);
        return runner;
    }

    private sealed class TestRunner : DesktopRunner
    {
        private TestRunner() : base("") { }

        public List<string> Errors = null!;
        public List<string> Log = null!;
        public int BackCalls;
        public PixelVision? Engine => TmpEngine;

        public void Init(WorkspaceServicePlus workspace)
        {
            Errors = new List<string>();
            Log = new List<string>();
            workspaceService = workspace;
            workspaceServicePlus = workspace;
            bios = new BiosService();
            userBiosPath = WorkspacePath.Parse("/User/user-bios.json");
            systemName = "PixelVision8";
            SystemVersion = "2.0.0";
            mode = RunnerMode.Playing;
            loadHistory = new List<KeyValuePair<string, Dictionary<string, string>>>();
            loadService = new LoadService(new WorkspaceFileLoadHelper(workspace));
            ExportService = new GameDataExportService();
            Set("<ServiceManager>k__BackingField", new ServiceManager());
            // Field initializers do not run for an uninitialized object; copy DesktopRunner's real defaults.
            Set("defaultKeys", new Dictionary<string, int>
            {
                {"Player1UpKey", (int)Keys.Up}, {"Player1DownKey", (int)Keys.Down},
                {"Player1RightKey", (int)Keys.Right}, {"Player1LeftKey", (int)Keys.Left},
                {"Player1SelectKey", (int)Keys.A}, {"Player1StartKey", (int)Keys.S},
                {"Player1AKey", (int)Keys.X}, {"Player1BKey", (int)Keys.C},
                {"Player2UpKey", (int)Keys.I}, {"Player2DownKey", (int)Keys.K},
                {"Player2RightKey", (int)Keys.L}, {"Player2LeftKey", (int)Keys.J},
                {"Player2SelectKey", (int)Keys.OemSemicolon}, {"Player2StartKey", (int)Keys.OemComma},
                {"Player2AKey", (int)Keys.Enter}, {"Player2BKey", (int)Keys.RightShift},
            });
            Set("actionKeys", new Dictionary<ActionKeys, Keys>
            {
                {ActionKeys.BackKey, Keys.Escape}, {ActionKeys.ScreenShotKey, Keys.D2},
                {ActionKeys.RecordKey, Keys.D3}, {ActionKeys.RestartKey, Keys.D4}
            });
            Set("defaultChips", new List<string>
            {
                typeof(ColorChip).FullName!, typeof(SpriteChip).FullName!, typeof(TilemapChip).FullName!,
                typeof(FontChip).FullName!, typeof(ControllerChip).FullName!, typeof(MouseInputChip).FullName!,
                typeof(KeyboardInputChip).FullName!, typeof(DisplayChip).FullName!, typeof(SoundChip).FullName!,
                typeof(MusicChip).FullName!
            });
        }

        // Make the last loaded engine the running one, as ActivateEngine does after RunGame.
        public void Activate()
        {
            ActiveEngine = TmpEngine;
            keyboardInputChip = TmpEngine.KeyboardInputChip;
        }

        public void QueueNextGame(string path)
        {
            nextPathToLoad = path;
            nextMode = RunnerMode.Playing;
            nextMetaData = new Dictionary<string, string>();
            mode = RunnerMode.Loading;
        }

        // One runner frame with the given keyboard state. The engine itself is not stepped (RunnerActive is
        // false), so only the runner's own shortcut and error handling runs.
        public void Frame(Keys[] current, Keys[] previous)
        {
            keyboardInputChip.previousKeyboardState = new KeyboardState(previous);
            keyboardInputChip.currentKeyboardState = new KeyboardState(current);
            Update(new GameTime());
        }

        protected override bool RunnerActive => false;

        public override void UpdateTitle() { }

        public override void Back(Dictionary<string, string>? metaData = null) => BackCalls++;

        private void Set(string field, object value) =>
            (typeof(DesktopRunner).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
             ?? throw new MissingFieldException(nameof(DesktopRunner), field)).SetValue(this, value);

        public override void DisplayError(ErrorCode code, Dictionary<string, string>? tokens = null,
            Exception? exception = null)
        {
            Errors.Add(code + ": " + string.Join(" | ", tokens?.Values ?? Enumerable.Empty<string>()) +
                       (exception == null ? "" : "\n" + exception));
        }

        public override void DisplayWarning(string message) => Log.Add(message);
    }
}
