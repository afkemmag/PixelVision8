using System.Reflection;
using MoonSharp.Interpreter;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Draws the shipped OS progress modals (Info/Workspace build + file actions, Music export, SFX
// export) into real engine Canvas objects and checks the pixels. The tool is mounted at /Game with
// its own sprites/meta sprites, the runner's default fonts at /App and the OS libraries at
// /PixelVisionOS/Libs, all loaded through ScriptLoaderUtil. Only editorUI (button construction,
// mouse cursor) is a test double; no window, GPU or input is used.
[Collection("PixelVisionOS scripts")]
public class ProgressModalDrawingTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
    private static readonly string AppRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "App");

    // Raw canvas pixel values: palette color N is stored as N + 1 (0 is transparent).
    private const int FrameBorder = 6, Black = 1, Brown = 12, TitleColor = 16, Progress = 7;
    private const int BarX = 8, BarWidth = 112, BarHeight = 8;

    // Real caller messages (pixel-vision-os-export-game-v1, code-export-song, code-drop-down-menu).
    private const string BuildMessage = "Building new disk.\n\n\nDo not restart or shut down Pixel Vision 8.";
    private const string SongMessage = "Exporting song {0} of 03.\n\n\n\nDo not restart or shut down Pixel Vision 8.";
    private const string SoundMessage = "Exporting sound effect {0} of 08.\n\n\nDo not restart or shut down Pixel Vision 8.";

    private sealed record Modal(string Tool, string Lib, bool TakesEditorUI, int Height, int BarY, string Message);

    private static readonly Modal[] All =
    {
        new("InfoTool", "pixel-vision-os-progress-modal-v2", false, 88, 28, BuildMessage),
        new("MusicTool", "pixel-vision-music-progress-modal-v1", true, 80, 36, SongMessage),
        new("SFXTool", "pixel-vision-os-sound-progress-modal-v1", true, 80, 36, SoundMessage),
    };

    public static TheoryData<string, double> Percents()
    {
        var data = new TheoryData<string, double>();
        foreach (var modal in All)
            foreach (var pct in new[] { 0.0, 0.5, 1.0 })
                data.Add(modal.Lib, pct);
        return data;
    }

    public static TheoryData<string> Modals()
    {
        var data = new TheoryData<string>();
        foreach (var modal in All) data.Add(modal.Lib);
        return data;
    }

    private static Modal Find(string lib) => All.Single(m => m.Lib == lib);

    private sealed class Harness : IDisposable
    {
        private readonly PixelVision engine;
        private readonly LuaGameChip chip;
        private readonly WorkspaceService workspace;
        private readonly ScriptLoaderUtil loader;
        private readonly HashSet<string> loaded = new();
        private readonly Modal modal;
        private Script Lua => chip.LuaScript;

        public Harness(Modal modal)
        {
            this.modal = modal;
            engine = new PixelVision(new[] { typeof(ColorChip).FullName, typeof(SpriteChip).FullName,
                typeof(TilemapChip).FullName, typeof(DisplayChip).FullName, typeof(FontChip).FullName,
                typeof(SoundChip).FullName, typeof(MusicChip).FullName });
            chip = new LuaGameChip();
            engine.ActivateChip("GameChip", chip);
            foreach (var method in typeof(LuaGameChip).GetMethods().Where(m => m.IsDefined(typeof(LuaGameChipAPI))))
                method.Invoke(chip, null);

            workspace = new WorkspaceService(new(WorkspacePath.Parse("/Game/"),
                new PhysicalFileSystem(Path.Combine(Root, "Tools", modal.Tool))));
            workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(Root)));
            workspace.AddMount(new(WorkspacePath.Parse("/App/"), new PhysicalFileSystem(AppRoot)));
            workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
            loader = new ScriptLoaderUtil(workspace);
            Lua.Globals["LoadScript"] = (Action<string>)Load;

            // The tool's specs, sprites and meta sprites; LoadService adds the runner's default fonts
            // from /App/Fonts for any the tool does not ship, exactly as the runner does.
            var files = workspace.GetGameEntities(WorkspacePath.Parse("/Game/")).ToList();
            var loadService = new LoadService(new WorkspaceFileLoadHelper(workspace));
            loadService.ParseFiles(files.ToArray(), engine,
                FileFlags.System | FileFlags.Colors | FileFlags.Sprites | FileFlags.Fonts | FileFlags.MetaSprites);
            loadService.LoadAll();

            Load("pixel-vision-os-v2");
            // Load the shared Libs copy explicitly so a tool-local Src copy can never shadow it.
            Load("/PixelVisionOS/Libs/" + modal.Lib);
            Run("""
                editorUI = {
                  mouseCursor = {SetCursor = function() end},
                  CreateButton = function(self, rect, name, tip)
                    return {rect = {x = rect.x, y = rect.y, w = 32, h = 16}, name = name, inFocus = false}
                  end,
                  UpdateButton = function() end,
                  Invalidate = function() end,
                }
                """);
        }

        private void Load(string name)
        {
            var file = loader.ResolveFileName(name, Lua.Globals);
            if (!loaded.Add(file)) return;
            var source = Assert.IsType<string>(loader.LoadFile(file, Lua.Globals));
            Assert.False(string.IsNullOrEmpty(source), $"Could not load {file}");
            Lua.DoString(source, null, file);
        }

        private void Run(string source)
        {
            try { Lua.DoString(source); }
            catch (ScriptRuntimeException error) { throw new Xunit.Sdk.XunitException(error.DecoratedMessage); }
        }

        // Opens a fresh modal and applies each (message, percent) update in order.
        public int[,] Draw(params (string Message, double Percent)[] updates)
        {
            Run(modal.TakesEditorUI
                ? "modal = ProgressModal:Init('Exporting', editorUI); modal:Open()"
                : "modal = ProgressModal:Init('Exporting'); modal:Open()");
            foreach (var (message, percent) in updates)
            {
                Lua.Globals["message"] = message;
                Lua.Globals["percent"] = percent;
                Run("modal:UpdateMessage(message, percent)");
            }

            var canvas = Lua.Globals.Get("modal").Table.Get("canvas").ToObject<Canvas>();
            var pixels = canvas.GetPixels();
            var grid = new int[canvas.Width, canvas.Height];
            for (var y = 0; y < canvas.Height; y++)
                for (var x = 0; x < canvas.Width; x++)
                    grid[x, y] = pixels[x + y * canvas.Width];
            return grid;
        }

        public void Dispose() => workspace.Dispose();
    }

    private static string Counter(Modal modal, int n) => string.Format(modal.Message, n.ToString("00"));

    [Theory]
    [MemberData(nameof(Percents))]
    public void FrameTitleAndProgressBarMatchThePercent(string lib, double percent)
    {
        var modal = Find(lib);
        using var h = new Harness(modal);
        var px = h.Draw((Counter(modal, 1), percent));
        var width = px.GetLength(0);
        Assert.Equal(128, width);
        Assert.Equal(modal.Height, px.GetLength(1));

        // Frame: palette-5 border on all four edges, black title strip, brown body.
        for (var x = 0; x < width; x++)
        {
            Assert.Equal(FrameBorder, px[x, 0]);
            Assert.Equal(FrameBorder, px[x, modal.Height - 1]);
        }
        for (var y = 0; y < modal.Height; y++)
        {
            Assert.Equal(FrameBorder, px[0, y]);
            Assert.Equal(FrameBorder, px[width - 1, y]);
        }
        Assert.Equal(Black, px[1, 1]);
        Assert.Equal(Black, px[width - 2, 7]);
        Assert.Equal(Brown, px[width - 8, modal.BarY + BarHeight + 2]);
        Assert.Equal(Brown, px[width - 8, 60]);

        // Title: "EXPORTING" in palette 15 inside the black strip (rows 1-7), and nothing else there.
        var title = new List<int>();
        for (var y = 1; y < 8; y++)
            for (var x = 1; x < width - 1; x++)
                title.Add(px[x, y]);
        var titlePixels = title.Count(p => p == TitleColor);
        Assert.True(titlePixels is >= 30 and <= 200,
            $"title strip has {titlePixels} title pixels; values: {string.Join(",", title.Distinct().OrderBy(p => p))}");
        Assert.All(title, p => Assert.True(p == Black || p == TitleColor, $"unexpected title-strip pixel {p}"));

        // Message text is drawn (palette 0 glyph pixels on the brown body in the first line).
        var text = 0;
        for (var y = 16; y < 24; y++)
            for (var x = BarX; x < BarX + BarWidth; x++)
                if (px[x, y] == Black) text++;
        Assert.True(text > 20, $"expected message glyphs in the first line, found {text} pixels");

        // Bar: black 8-pixel track, filled from BarX + 1 by (BarWidth * percent - 2) pixels of palette 6.
        for (var x = BarX; x < BarX + BarWidth; x++)
        {
            Assert.Equal(Black, px[x, modal.BarY]);
            Assert.Equal(Black, px[x, modal.BarY + BarHeight - 1]);
        }
        var expectedFill = Math.Max(0, (int)(BarWidth * percent) - 2);
        for (var y = modal.BarY + 1; y < modal.BarY + BarHeight - 1; y++)
        {
            var row = Enumerable.Range(BarX, BarWidth).Select(x => px[x, y]).ToArray();
            Assert.Equal(Black, row[0]);
            Assert.Equal(Black, row[^1]);
            var filled = row.Count(p => p == Progress);
            Assert.True(expectedFill == filled, $"{percent:P0}: row {y} has {filled} progress pixels, expected {expectedFill}");
            Assert.All(row.Skip(1).Take(expectedFill), p => Assert.Equal(Progress, p));
            Assert.All(row.Skip(1 + expectedFill), p => Assert.Equal(Black, p));
        }
    }

    [Theory]
    [MemberData(nameof(Modals))]
    public void LaterUpdatesLookTheSameAsAFreshlyDrawnModal(string lib)
    {
        var modal = Find(lib);
        using var h = new Harness(modal);

        // Real multi-line caller messages: counter changes on the first line, bar goes forward then back to 0.
        Assert.Equal(h.Draw((Counter(modal, 2), 0.0)),
            h.Draw((Counter(modal, 1), 0.5), (Counter(modal, 1), 1.0), (Counter(modal, 2), 0.0)));

        // A single-line message whose text changes must not leave the previous text behind.
        Assert.NotEqual(h.Draw(("Copying 2 of 2.", 0.5)), h.Draw(("Working 1 of 2.", 0.5))); // comparison is pixel-sensitive
        Assert.Equal(h.Draw(("Copying 2 of 2.", 0.5)),
            h.Draw(("Working 1 of 2.", 0.25), ("Copying 2 of 2.", 0.5)));
    }
}
