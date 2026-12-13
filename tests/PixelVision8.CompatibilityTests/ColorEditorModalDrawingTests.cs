using System.Reflection;
using MoonSharp.Interpreter;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Draws PaintTool's "Edit Color" modal (the real EditColorModal:Init/Open from color-editor-modal.lua)
// into a real engine Canvas with real text rendering, then checks the title bar pixels. PaintTool is
// mounted at /Game with its own sprites/meta sprites, the runner's default fonts at /App and the OS
// libraries at /PixelVisionOS/Libs. Only editorUI widget construction is a test double.
[Collection("PixelVisionOS scripts")]
public class ColorEditorModalDrawingTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
    private static readonly string AppRoot = Path.Combine(AppContext.BaseDirectory, "Fixtures", "App");

    // Raw canvas pixel values: palette color N is stored as N + 1 (0 is transparent). Same chrome
    // colours as every other OS modal (pixel-vision-os-modal-v2 CreateModalChrome).
    private const int FrameBorder = 6, Black = 1, TitleColor = 16;
    private const int Width = 240, Height = 192, TitleBarBottom = 8; // brown body starts at y = 9

    private sealed class Harness : IDisposable
    {
        private readonly PixelVision engine;
        private readonly LuaGameChip chip;
        private readonly WorkspaceService workspace;
        private readonly ScriptLoaderUtil loader;
        private readonly HashSet<string> loaded = new();
        private Script Lua => chip.LuaScript;

        public Harness()
        {
            engine = new PixelVision(new[] { typeof(ColorChip).FullName, typeof(SpriteChip).FullName,
                typeof(TilemapChip).FullName, typeof(DisplayChip).FullName, typeof(FontChip).FullName,
                typeof(SoundChip).FullName, typeof(MusicChip).FullName });
            chip = new LuaGameChip();
            engine.ActivateChip("GameChip", chip);
            foreach (var method in typeof(LuaGameChip).GetMethods().Where(m => m.IsDefined(typeof(LuaGameChipAPI))))
                method.Invoke(chip, null);

            workspace = new WorkspaceService(new(WorkspacePath.Parse("/Game/"),
                new PhysicalFileSystem(Path.Combine(Root, "Tools", "PaintTool"))));
            workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(Root)));
            workspace.AddMount(new(WorkspacePath.Parse("/App/"), new PhysicalFileSystem(AppRoot)));
            workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
            loader = new ScriptLoaderUtil(workspace);
            Lua.Globals["LoadScript"] = (Action<string>)Load;

            var files = workspace.GetGameEntities(WorkspacePath.Parse("/Game/")).ToList();
            var loadService = new LoadService(new WorkspaceFileLoadHelper(workspace));
            loadService.ParseFiles(files.ToArray(), engine,
                FileFlags.System | FileFlags.Colors | FileFlags.Sprites | FileFlags.Fonts | FileFlags.MetaSprites);
            loadService.LoadAll();

            Load("pixel-vision-os-v2");
            Load("color-editor-modal");
            Run("""
                local function widget(rect, text) return {rect = rect, text = text, toolTip = ""} end
                editorUI = {
                  CreateButton = function(self, rect) return widget(rect) end,
                  CreateInputField = function(self, rect, text) return widget(rect, text) end,
                  CreateSlider = function(self, rect) return widget(rect) end,
                  CreateToggleGroup = function() return {currentSelection = 0} end,
                  ToggleGroupButton = function(self, group, rect) return widget(rect) end,
                  ChangeInputField = function(self, data, text) data.text = text end,
                  ChangeSlider = function() end,
                  Invalidate = function() end,
                  ClearGroupSelections = function() end,
                  SelectToggleButton = function() end,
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

        // Creates the modal once (as drop-down-menu.lua does) and opens it once per title, in order,
        // with the arguments OnEditColor passes. Returns the modal canvas pixels as [x, y].
        public int[,] Open(params string[] titles)
        {
            Run("modal = EditColorModal:Init()");
            foreach (var title in titles)
            {
                Lua.Globals["title"] = title;
                Run("modal:Open('FF0000', {}, MaskColor(), title)");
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

    // Manual GUI test of PR #42: a purple line ran through "EDIT COLOR 016". The title bar must be
    // drawn like every other OS modal: palette-5 border, solid black strip, palette-15 text only.
    [Fact]
    public void TitleBarIsASolidBlackStripWithOnlyTitleText()
    {
        using var h = new Harness();
        var px = h.Open("EDIT COLOR 016");
        Assert.Equal(Width, px.GetLength(0));
        Assert.Equal(Height, px.GetLength(1));

        // Every row of the title strip, including the rows the text crosses, holds only black and title text.
        for (var y = 1; y <= TitleBarBottom; y++)
        {
            var row = Enumerable.Range(1, Width - 2).Select(x => px[x, y]).ToArray();
            var other = row.Where(p => p != Black && p != TitleColor).Distinct().ToArray();
            Assert.True(other.Length == 0,
                $"title bar row {y} has pixel values {string.Join(",", other)}: {string.Join("", row.Select(p => p == Black ? '.' : p == TitleColor ? '#' : '?'))}");
        }

        var titlePixels = 0;
        for (var y = 1; y <= TitleBarBottom; y++)
            for (var x = 1; x < Width - 1; x++)
                if (px[x, y] == TitleColor) titlePixels++;
        Assert.True(titlePixels is >= 40 and <= 300, $"title strip has {titlePixels} title-text pixels");

        // Border on the top row and on both side columns, top to bottom.
        for (var x = 0; x < Width; x++)
            Assert.True(px[x, 0] == FrameBorder, $"top border pixel ({x},0) is {px[x, 0]}");
        for (var y = 0; y < Height; y++)
        {
            Assert.True(px[0, y] == FrameBorder, $"left border pixel (0,{y}) is {px[0, y]}");
            Assert.True(px[Width - 1, y] == FrameBorder, $"right border pixel ({Width - 1},{y}) is {px[Width - 1, y]}");
        }
    }

    // The modal is created once and reopened for each colour, so the title must be redrawn on a clean
    // strip: opening colour 016 and then 017 must look exactly like opening 017 on a fresh modal.
    [Fact]
    public void ReopeningForAnotherColorRedrawsTheTitleCleanly()
    {
        using var h = new Harness();
        var fresh = h.Open("EDIT COLOR 017");
        var reopened = h.Open("EDIT COLOR 016", "EDIT COLOR 017");
        Assert.NotEqual(h.Open("EDIT COLOR 016"), fresh); // the comparison is pixel-sensitive
        for (var y = 0; y <= TitleBarBottom; y++)
            for (var x = 0; x < Width; x++)
                Assert.True(fresh[x, y] == reopened[x, y],
                    $"title bar pixel ({x},{y}) is {reopened[x, y]} after reopening, {fresh[x, y]} on a fresh modal");
    }
}
