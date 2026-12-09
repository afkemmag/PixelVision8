using System.Reflection;
using System.Runtime.CompilerServices;
using MoonSharp.Interpreter;
using PixelVision8.Editor;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Executes the private v1.0.0 Lua adapters against real CPU chips and GameEditor userdata.
// No DesktopRunner constructor, SDL polling, graphics device or user workspace is used.
[Collection("PixelVisionOS scripts")]
public class TilemapToolTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");

    private sealed class Harness : IDisposable
    {
        public readonly PixelVision Engine;
        public readonly LuaGameChip Chip;
        public readonly PixelVision GameEngine;
        public Script Lua => Chip.LuaScript;
        private readonly WorkspaceService workspace;
        private readonly ScriptLoaderUtil loader;

        public Harness()
        {
            Engine = new PixelVision(new[] { typeof(ColorChip).FullName, typeof(SpriteChip).FullName,
                typeof(TilemapChip).FullName, typeof(DisplayChip).FullName, typeof(FontChip).FullName,
                typeof(SoundChip).FullName, typeof(MusicChip).FullName });
            Chip = new LuaGameChip();
            Engine.ActivateChip("GameChip", Chip);
            foreach (var method in typeof(LuaGameChip).GetMethods().Where(m => m.IsDefined(typeof(LuaGameChipAPI))))
                method.Invoke(Chip, null);
            workspace = new WorkspaceService(new(WorkspacePath.Parse("/Game/"),
                new PhysicalFileSystem(Path.Combine(Root, "Tools", "TilemapTool"))));
            workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(Root)));
            workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
            loader = new ScriptLoaderUtil(workspace);
            Lua.Globals["LoadScript"] = (Action<string>)Load;
            // Populate only the private chip fields that the exercised GameEditor APIs read.
            // Its normal constructor requires a live MonoGame Game (not safe on a headless runner).
            GameEngine = new PixelVision(new[] { typeof(ColorChip).FullName, typeof(SpriteChip).FullName,
                typeof(TilemapChip).FullName, typeof(FontChip).FullName, typeof(DisplayChip).FullName });
            GameEngine.ActivateChip("GameChip", new GameChip());
            var editor = (GameEditor)RuntimeHelpers.GetUninitializedObject(typeof(GameEditor));
            foreach (var (field, value) in new (string, object)[] { ("targetGame", GameEngine), ("_gameChip", GameEngine.GameChip),
                ("colorChip", GameEngine.ColorChip), ("spriteChip", GameEngine.SpriteChip), ("tilemapChip", GameEngine.TilemapChip) })
                typeof(GameEditor).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(editor, value);
            UserData.RegisterType<GameEditor>();
            Lua.Globals["gameEditor"] = editor;
            Load("tilemap-tool-compat");
        }

        public void LoadAssets()
        {
            var files = new WorkspaceFileLoadHelper(workspace);
            var assets = new Loader(files, new PNGFileReader(files));
            assets.ParseFiles(workspace.GetEntities(WorkspacePath.Parse("/Game/"))
                .Select(p => p.ToString()).ToArray(), Engine);
            assets.LoadAll();
        }

        public void Load(string name)
        {
            var file = loader.ResolveFileName(name, Lua.Globals);
            var source = Assert.IsType<string>(loader.LoadFile(file, Lua.Globals));
            Lua.DoString(source, null, file);
        }
        public void Run(string source)
        {
            try { Lua.DoString(source); }
            catch (ScriptRuntimeException error) { throw new Xunit.Sdk.XunitException(error.DecoratedMessage); }
        }
        public void Dispose() => workspace.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToolInitializesAndDrawsWithHeadlessFixtureServices(bool resize)
    {
        using var h = new Harness();
        h.LoadAssets();
        h.Run(resize ? "gameEditor:TilemapSize(3, 5)" : "gameEditor:TilemapSize(4, 4)");
        h.Lua.Globals["expectResize"] = resize;
        UserData.RegisterType<WorkspacePath>();
        h.Lua.Globals["NewWorkspacePath"] = (Func<string, WorkspacePath>)WorkspacePath.Parse;
        h.Lua.Globals["ResizeColorMemory"] = (Action<int, int>)((size, _) => h.Engine.ColorChip.Total = size);
        h.Run("""
            -- Explicit test doubles only for runner services and physical input. No OS desktop is driven.
            SystemName = function() return 'Headless test' end
            ReadBiosData = function() return '' end
            Mute = function() return false end
            CurrentTime = function() return '08:00AM' end
            SessionID = function() return 'headless-fixture' end
            PathExists = function() return false end
            IsExporting = function() return false end
            MousePosition = function() return NewPoint(-1,-1) end
            MouseWheel = function() return NewPoint(0,0) end
            MouseButton = function() return false end
            Key = function() return false end
            """);
        h.Engine.SetMetadata("directory", "/Fixture/");
        h.Engine.SetMetadata("fileName", "tilemap.json");
        h.Load("sb-sprites");
        h.Load("pixel-vision-os-v2");
        h.Load("code-tilemap-tool");
        h.Run("""
            pixelVisionOS = PixelVisionOS:Init()
            -- Supply pre-populated CPU chips instead of invoking DesktopRunner.ParseFiles.
            local realEditor = gameEditor
            gameEditor = {Load = function() gameEditor = realEditor; return true end}
            tool = TilemapTool:Init()
            assert(tool.success)
            if expectResize then
                assert(pixelVisionOS:IsModalActive())
                pixelVisionOS.messageModal.selectionValue = true
                pixelVisionOS:CloseModal()
            else
                assert(tool.tilePickerData ~= nil)
            end
            for i = 1, 40 do
                editorUI.timeDelta = .016
                tool:Update()
                pixelVisionOS:Draw()
            end
            assert(tool.tilePickerData.renderingMap == false)
            assert(pixelVisionOS.titleBar.menu.options[BGColorShortcut].name == 'BG Color')
            assert(pixelVisionOS.titleBar.menu.options[QuitShortcut].name == 'Quit')
            assert(pixelVisionOS.titleBar.menu.options[5].enabled == false)
            tool:ChangeMode(true)
            for i = 1, 40 do tool:Update(); pixelVisionOS:Draw() end
            assert(tool.tilePickerData.mapRenderMode == 1 and tool.tilePickerData.renderingMap == false)
            pixelVisionOS.titleBar.menu.showMenu = true
            pixelVisionOS:DrawTitleBar(pixelVisionOS.titleBar)
            pixelVisionOS:Draw()
            local progress = ProgressModal:Init('Test', 168)
            pixelVisionOS:OpenModal(progress)
            progress:UpdateMessage('Testing progress', .5)
            """);
    }

    [Fact]
    public void CanvasPaletteColorsAndInclusiveCornersUseRawPixels()
    {
        using var h = new Harness();
        h.Run("""
            canvas = NewCanvas(4, 3)
            SetCanvasStroke(canvas, 0)
            SetCanvasPattern(canvas, {0}, 1, 1)
            CanvasDrawSquare(canvas, 3, 2, 0, 0, true)
            assert(CanvasColor(-1) == 0 and CanvasColor(0) == 1)
            """);
        var canvas = h.Lua.Globals.Get("canvas").ToObject<Canvas>();
        Assert.Equal(Enumerable.Repeat(1, 12), canvas.GetPixels());
    }

    [Fact]
    public void DrawSpritesFlipsTheGridAndSkipsEmptyIds()
    {
        using var h = new Harness();
        var calls = new List<(int Id, int X, int Y, bool H, bool V, DrawMode Mode, int Offset)>();
        h.Lua.Globals["DrawSprite"] = (Action<int, int, int, bool, bool, DrawMode, int>)
            ((id, x, y, fh, fv, mode, offset) => calls.Add((id, x, y, fh, fv, mode, offset)));
        h.Run("DrawSprites({4, -1, 6, 7}, 10, 20, 2, true, true, DrawMode.Tile, 8)");
        Assert.Equal(new[] { (4, 11, 21, true, true, DrawMode.Tile, 8),
            (6, 11, 20, true, true, DrawMode.Tile, 8), (7, 10, 20, true, true, DrawMode.Tile, 8) }, calls);
    }

    [Fact]
    public void SpriteBlockReadsPreserveRawTransparencyAndSheetStride()
    {
        using var h = new Harness();
        h.Run("""
            local a, b = {}, {}
            for i = 1, 64 do a[i] = i % 2; b[i] = 9 end
            gameEditor:Sprite(0, a)
            gameEditor:Sprite(16, b)
            local pixels = ReadGameSpriteData(0, 1, 2)
            assert(#pixels == 128 and pixels[1] == 1 and pixels[2] == 0)
            assert(pixels[65] == 9 and pixels[128] == 9)
            """);
    }

    [Fact]
    public void FloodFillChangesOnlyConnectedTilesAndPreservesOtherProperties()
    {
        using var h = new Harness();
        h.Run("""
            gameEditor:TilemapSize(4, 3)
            for y = 0, 2 do for x = 0, 3 do gameEditor:Tile(x, y, 2, 7, 4) end end
            for y = 0, 2 do gameEditor:Tile(2, y, 8, 7, 5) end
            FloodFillTilemap(10, 0, 0, 0, 2, 2, 32)
            assert(gameEditor:Tile(0, 0).spriteId == 10)
            assert(gameEditor:Tile(1, 1).spriteId == 27)
            assert(gameEditor:Tile(0, 2).spriteId == 10)
            assert(gameEditor:Tile(1, 1).colorOffset == 32 and gameEditor:Tile(1, 1).flag == 4)
            assert(gameEditor:Tile(2, 1).spriteId == 8 and gameEditor:Tile(3, 1).spriteId == 2)
            FloodFillTilemap(9, 0, 0, 1)
            assert(gameEditor:Tile(1, 2).flag == 9 and gameEditor:Tile(2, 2).flag == 5)
            assert(gameEditor:Tile(1, 1).spriteId == 27)
            FloodFillTilemap(-1, 3, 0, 0)
            assert(gameEditor:Tile(3, 0).spriteId == -1 and gameEditor:Tile(3, 0).colorOffset == 7)
            FloodFillTilemap(3, -1, 0, 0)
            """);
    }

    [Fact]
    public void TilePainterAndLayerCacheUseActualGameEditorMembers()
    {
        using var h = new Harness();
        h.Run("PixelVisionOS = {}; pixelVisionOS = PixelVisionOS");
        h.Load("pixel-vision-os-item-picker-v3");
        h.Load("pixel-vision-os-tilemap-picker-v2");
        h.Run("""
            gameEditor:TilemapSize(4, 4)
            local pixels = {}
            for i = 1, 64 do pixels[i] = i == 1 and 0 or 2 end
            gameEditor:Sprite(3, pixels)
            local data = {scale = {x=1,y=1}, spriteSize = {x=8,y=8}, mapRenderMode=0,
                layerCache = {[0]=NewCanvas(32,32)}}
            PixelVisionOS:ChangeTile(data, 0, 0, 3, 16, 7)
            assert(gameEditor:Tile(0,0).spriteId == 3 and data.mapInvalid)
            local rendered = data.layerCache[0]:GetPixels(0,0,8,8)
            assert(rendered[1] == 0 and rendered[2] == 18)
            PixelVisionOS:ChangeTile(data, 0, 0, -1, 0, -1)
            assert(gameEditor:Tile(0,0).spriteId == -1)
            assert(data.layerCache[0]:GetPixels()[2] == 0)
            """);
    }

    [Fact]
    public void PaintedTilesRoundTripThroughTheCurrentJsonExporterAndParser()
    {
        using var h = new Harness();
        h.Run("""
            gameEditor:TilemapSize(4, 4)
            gameEditor:Tile(0, 0, 3, 32, 7)
            FloodFillTilemap(9, 1, 1, 0, 1, 1, 16)
            """);
        var exporter = new TilemapJsonExporter("tilemap.json", h.GameEngine);
        exporter.CalculateSteps();
        while (!exporter.Completed) exporter.NextStep();
        var path = WorkspacePath.Parse("/Fixture/tilemap.json");
        using var workspace = new WorkspaceService(new(WorkspacePath.Parse("/Fixture/"), new MemoryFileSystem()));
        Assert.True(workspace.SaveTextToFile(path, System.Text.Encoding.UTF8.GetString(exporter.Bytes)));
        var parser = new TilemapJsonParser(path.ToString(), new WorkspaceFileLoadHelper(workspace), h.GameEngine);
        h.GameEngine.GameChip.Tile(0, 0, 1, 0, 0);
        parser.CalculateSteps();
        while (!parser.Completed) parser.NextStep();
        var tile = h.GameEngine.GameChip.Tile(0, 0);
        Assert.Equal(3, tile.SpriteId);
        Assert.Equal(32, tile.ColorOffset);
        Assert.Equal(7, tile.Flag);
        Assert.Equal(9, h.GameEngine.GameChip.Tile(1, 1).SpriteId);
    }

    [Fact]
    public void ColorImportPreservesSourceIndicesIncludingDuplicatesAndMask()
    {
        using var h = new Harness();
        h.GameEngine.ColorChip.Total = 256;
        h.Lua.Globals["ResizeColorMemory"] = (Action<int, int>)((size, _) => h.Engine.ColorChip.Total = size);
        h.Run("""
            PixelVisionOS = {}; pixelVisionOS = PixelVisionOS
            table.indexOf = function(t, v) for i = 1, #t do if t[i] == v then return i end end return -1 end
            gameEditor:Color(1, '#112233')
            gameEditor:Color(2, '#112233')
            gameEditor:Color(3, '#445566')
            """);
        h.Load("pixel-vision-os-color-utils-v2");
        h.Run("""
            PixelVisionOS:ImportColorsFromGame()
            assert(Color(256) == '#112233' and Color(257) == '#112233' and Color(258) == '#445566')
            """);
    }
}
