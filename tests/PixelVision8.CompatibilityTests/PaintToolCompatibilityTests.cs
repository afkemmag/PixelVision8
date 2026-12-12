using MoonSharp.Interpreter;
using PixelVision8.Editor;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Execute the shipped Lua against real Canvas userdata without starting a window or graphics device.
// UI callbacks are deliberately inert: these are editing/data contracts, not live UI verification.
// PhysicalFileSystem opens fixtures exclusively; do not overlap other OS script readers.
[Collection("PixelVisionOS scripts")]
public class PaintToolCompatibilityTests
{
    private static Script CreateScript()
    {
        UserData.RegisterType<Canvas>();
        UserData.RegisterType<Rectangle>();
        UserData.RegisterType<Point>();
        var script = new Script();
        script.Globals["LoadScript"] = (Action<string>)(_ => { });
        script.Globals["NewCanvas"] = (Func<int, int, int[], Canvas>)((w, h, p) =>
        {
            var canvas = new Canvas(w, h);
            if (p != null) canvas.SetPixels(p);
            return canvas;
        });
        script.Globals["NewRect"] = (Func<int, int, int, int, Rectangle>)((x, y, w, h) => new(x, y, w, h));
        script.Globals["NewPoint"] = (Func<int, int, Point>)((x, y) => new(x, y));
        var root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
        var game = WorkspacePath.Parse("/Game/");
        using var workspace = new WorkspaceService(new(game, new PhysicalFileSystem(Path.Combine(root, "Tools", "PaintTool"))));
        workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(root)));
        workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
        var loader = new ScriptLoaderUtil(workspace);
        foreach (var name in new[] { "pixel-vision-ui-utils-v2", "pixel-vision-os-v2", "paint-tool", "import-colors", "index-colors", "picker-panel", "canvas-panel", "drop-down-menu", "color-editor-modal" })
            script.DoString((string)loader.LoadFile(loader.ResolveFileName(name, null), null));
        script.DoString("""
            palette = {}
            function MaskColor() return '#FF00FF' end
            function Color(id, value)
                assert(id >= 0 and id < 256, 'palette index out of range')
                if value ~= nil then palette[id] = value end
                return palette[id] or MaskColor()
            end
            function CalculatePosition(id, cols) return NewPoint(id % cols, math.floor(id / cols)) end
            pixelVisionOS = { DisplayMessage = function() end }
            editorUI = { Enable = function() end }
            tool = setmetatable({colorOffset=17, maskColor=16, totalColors=256,
                pickerMode=ColorMode, currentState={selectedId=1}, defaultStrokeWidth=1,
                tool='pen', toolButtons={}, shapeTools=1, fillTools=2}, PaintTool)
            function tool:InvalidateCanvas() end
            function tool:InvalidateUndo() end
            function tool:CancelCanvasSelection() end
            function tool:ChangeMode(mode) self.pickerMode = mode end
            function tool:ClearCurrentCanvas() self.colorCanvas:Clear() end
            function tool:SetPickerLabel() end
            """);
        return script;
    }

    [Fact]
    public void PaletteReindexDoesNotShiftColorsOrCompressDuplicateSlots()
    {
        var script = CreateScript();
        script.Globals["canvas"] = new Canvas(128, 128);
        script.DoString("""
            tool.colorCanvas = canvas
            tool:ImportColors({MaskColor(), '#123456', '#123456', MaskColor(), '#ABCDEF'})
            tool:IndexColors()
            assert(tool.colorOffset == 17)
            assert(tool.currentState.pickerTotal == 5)
            assert(canvas:GetPixels(8,0,1,1)[1] == 18)
            assert(canvas:GetPixels(16,0,1,1)[1] == 19)
            assert(Color(17) == '#123456' and Color(20) == '#ABCDEF')
            tool:InvalidateColors()
            tool:IndexColors()
            assert(tool.colorOffset == 17)
            assert(canvas:GetPixels(8,0,1,1)[1] == 18)
            """);
    }

    [Fact]
    public void ImageAndFlagPalettesPreserveMaskAndSparsePixelIndexes()
    {
        var script = CreateScript();
        script.DoString("""
            tool:ImportColors({MaskColor(), '#123456', MaskColor(), '#ABCDEF'})
            local colors = tool:ImagePalette({0,1,2,3})
            assert(#colors == 4)
            assert(colors[1] == MaskColor() and colors[2] == '#123456')
            assert(colors[3] == MaskColor() and colors[4] == '#ABCDEF')
            local flags = tool:MaskedPalette({'#112233', MaskColor(), '#445566'})
            assert(#flags == 3 and flags[1] == MaskColor())
            assert(flags[2] == '#112233' and flags[3] == '#445566')
            assert(#tool:SystemColors() == 16)
            assert(#tool:GameColors() == 256)
            """);
    }

    [Fact]
    public void BrushPreviewAndPenUseTheSameRawPixel()
    {
        var script = CreateScript();
        var brush = new Canvas(8, 8);
        var image = new Canvas(16, 8);
        script.Globals["brush"] = brush;
        script.Globals["image"] = image;
        script.DoString("""
            tool.brushCanvas = brush
            tool.imageLayerCanvas = image
            tool:RebuildBrushPreview()
            tool:ResetCanvasStroke()
            tool.startPos = NewPoint(0,0)
            tool:DrawOnCanvas(NewPoint(0,0))
            assert(brush:GetPixels()[1] == 1)
            assert(image:GetPixels()[1] == 1)
            assert(tool.brushColorOffset == tool.colorOffset)
            """);
    }

    [Theory]
    [InlineData("sprite")]
    [InlineData("flag")]
    public void StampCopiesTransparentPixelsAndEraserOnlyClearsOneCell(string mode)
    {
        var script = CreateScript();
        var image = new Canvas(16, 8);
        image.Fill(4);
        var brush = new Canvas(8, 8);
        brush.SetPixels(Enumerable.Range(0, 64).Select(i => i == 0 ? 0 : 2).ToArray());
        script.Globals["image"] = image;
        script.Globals["brush"] = brush;
        script.Globals["mode"] = mode;
        script.DoString("""
            tool.pickerMode = mode
            tool.imageLayerCanvas = image
            tool.flagLayerCanvas = image
            tool.brushCanvas = brush
            tool.startPos = NewPoint(0,0)
            tool:DrawOnCanvas(NewPoint(0,0))
            assert(image:GetPixels()[1] == 0 and image:GetPixels()[2] == 2)
            assert(image:GetPixels()[9] == 4)
            tool.tool = 'eraser'
            tool.lastPenX = nil
            tool:DrawOnCanvas(NewPoint(0,0))
            assert(image:GetPixels()[2] == 0 and image:GetPixels()[9] == 4)
            """);
    }

    [Fact]
    public void DeleteOnlyClearsTheSelectedRectangle()
    {
        var script = CreateScript();
        var image = new Canvas(16, 8);
        image.Fill(3);
        script.Globals["image"] = image;
        script.DoString("""
            tool.imageLayerCanvas = image
            tool.selectRect = NewRect(1,1,2,2)
            tool:Delete()
            assert(image:GetPixels()[1] == 3)
            assert(image:GetPixels()[18] == 0)
            assert(image:GetPixels()[21] == 3)
            """);
    }

    [Fact]
    public void FlagPickerHolds256CellsAndClampsSelectionToTheLastCell()
    {
        var script = CreateScript();
        script.DoString("""
            function Clamp(v, low, high) return math.max(low, math.min(v, high)) end
            function tool:IndexFlags() self.currentState.pickerTotal = 256 end
            function tool:GoToPickerPage(page) self.currentPage = page end
            function tool:RebuildBrushPreview() end
            tool.pickerPanel = {flagState = {selectedId=0, selectedPos={id=-1}}}
            tool.ChangeMode = nil -- exercise the shipped mode switch instead of the clipboard UI stub
            tool.colorOptions = {}
            tool:ChangeMode(FlagMode)
            assert(tool.flagCanvas ~= nil, 'flag canvas missing')
            assert(tool.currentState ~= nil, 'flag state missing')
            assert(tool.flagCanvas.Width == 128 and tool.flagCanvas.Height == 128)
            assert(tool.totalPages == 7)
            tool:OnPickerSelection(256)
            assert(tool.currentState.selectedId == 255)
            assert(tool.currentState.selectedPos.id == 255)
            assert(tool.currentPage == 7)
            """);
    }

    [Fact]
    public void EditAndFillTargetTheSelectedSwatchRatherThanTheNextOne()
    {
        var script = CreateScript();
        script.DoString("""
            tool:ImportColors({MaskColor(), '#123456', '#ABCDEF'})
            tool:SetFillColor()
            assert(tool.fillColor == 0)
            function pixelVisionOS:RemoveUI() end
            function tool:SwapToolColors() return {} end
            function pixelVisionOS:OpenModal(modal, callback, currentColor)
                assert(currentColor == '#123456')
            end
            tool:OnEditColor()
            """);
    }

    [Theory]
    [InlineData("sprites.png")]
    [InlineData("large.font.png")]
    [InlineData("tilemap.png")]
    public void SaveProducesCorrectPngColorsAndCompanionPath(string filename)
    {
        var script = CreateScript();
        UserData.RegisterType<ImageData>();
        UserData.RegisterType<WorkspacePath>();
        script.Globals["NewWorkspacePath"] = (Func<string, WorkspacePath>)WorkspacePath.Parse;
        script.Globals["NewImage"] = (Func<int, int, int[], string[], ImageData>)((w, h, p, c) => new(w, h, p, c));
        var saved = new Dictionary<string, byte[]>();
        script.Globals["SaveImage"] = (Action<WorkspacePath, ImageData>)((path, image) =>
        {
            var exporter = new PixelDataExporter(path.Path, image.GetPixels(), image.Width, image.Height,
                image.Colors.Select(c => new ColorData(c)).ToArray(), new PNGWriter());
            exporter.CalculateSteps();
            while (!exporter.Completed) exporter.NextStep();
            saved[path.Path] = exporter.Bytes;
        });
        var image = new Canvas(2, 2);
        image.SetPixels(new[] { 0, 1, 2, 3 });
        script.Globals["image"] = image;
        script.Globals["filename"] = filename;
        script.DoString("""
            tool:ImportColors({MaskColor(), '#123456', MaskColor(), '#ABCDEF'})
            tool.targetFile = '/Game/' .. filename
            tool.imageLayerCanvas = image
            tool.flagLayerCanvas = image
            tool.flagCanvas = image
            function tool:ResetDataValidation() self.invalid = false end
            tool:OnSave()
            assert(tool.invalid == false)
            """);
        Assert.Equal(2, saved.Count);
        var reader = new PNGReader(saved["/Game/" + filename]);
        try
        {
            reader.ReadStream("");
            Assert.Equal(2, reader.Width);
            Assert.Equal(2, reader.Height);
            Assert.Equal(new[] { "#FF00FF", "#123456", "#FF00FF", "#ABCDEF" },
                reader.ColorPixels.Select(c => c.ToString()));
            Assert.Contains("/Game/" + Path.GetFileNameWithoutExtension(filename) + ".flags.png", saved.Keys);
        }
        finally { reader.Dispose(); }
    }

    [Fact]
    public void CopyPastePreservesRawSelectionPixels()
    {
        var script = CreateScript();
        var selected = new Canvas(2, 2);
        selected.SetPixels(new[] { 0, 1, 2, 3 });
        script.Globals["selected"] = selected;
        script.DoString("""
            function pixelVisionOS:SystemCopy(value) self.clipboard = value end
            function pixelVisionOS:SystemPaste() return self.clipboard end
            tool.selectedPixelData = selected
            tool.selectRect = NewRect(1,2,2,2)
            tool:Copy()
            tool.selectedPixelData = nil
            tool:Paste()
            local p = tool.selectedPixelData:GetPixels()
            assert(p[1] == 0 and p[2] == 1 and p[3] == 2 and p[4] == 3)
            assert(tool.pickerMode == ColorMode)
            """);
    }

    // The hover outline canvas is rebuilt on every zoom change but never flattened in between, so draw
    // requests queued at the previous size must not be replayed into the resized canvas.
    [Theory]
    [InlineData("1,2")]
    [InlineData("0.5,1,2,4")]
    public void ZoomChangeRebuildsCursorOutlineWithoutStaleRings(string scales)
    {
        var script = CreateScript();
        script.Globals["scales"] = scales;
        script.DoString("""
            function Clamp(v, low, high) return math.max(low, math.min(v, high)) end
            editorUI.ChangeSlider = function() end
            editorUI.RebuildMetaSpriteCache = function() end
            tool.imageLayerCanvas = NewCanvas(64, 64)
            tool.viewportRect = NewRect(8, 56, 224, 152)
            tool.scaledViewport = NewRect(0, 0, 0, 0)
            tool.boundaryRect = NewRect(0, 0, 0, 0)
            tool.hSliderData = {value = 0}
            tool.vSliderData = {value = 0}
            tool.scaleMode = 1
            tool.overCanvas = NewCanvas(8, 8)
            SetCanvasStroke(tool.overCanvas, 0, 1)
            for s in string.gmatch(scales, '[^,]+') do tool:ChangeScale(tonumber(s)) end
            """);
        var outline = (Canvas)script.Globals.Get("tool").Table.Get("overCanvas").UserData.Object;
        var last = double.Parse(scales.Split(',')[^1], System.Globalization.CultureInfo.InvariantCulture);
        var size = (int)(8 * last) + 6;
        Assert.Equal(size, outline.Width);
        Assert.Equal(size, outline.Height);
        var expected = new Canvas(size, size);
        expected.SetStroke(1, 1); // SetCanvasStroke(canvas, 0) == raw pixel 1
        expected.DrawRectangle(0, 0, size, size);
        expected.DrawRectangle(2, 2, size - 4, size - 4);
        Assert.Equal(expected.GetPixels(), outline.GetPixels());
    }

    [Fact]
    public void ColorEditorTitleBarSpansTheModalWidth()
    {
        var script = CreateScript();
        var canvas = new Canvas(240, 192);
        script.Globals["real"] = canvas;
        Run(script, """
            function DrawMetaSprite() end
            DrawMode = DrawMode or {TilemapCache = 1}
            function FindMetaSpriteId() return 0 end
            editorUI.ChangeInputField = function() end
            editorUI.Invalidate = function() end
            editorUI.ClearGroupSelections = function() end
            editorUI.SelectToggleButton = function() end
            local modal = setmetatable({buttons = {}, invalidateUI = {}, colorModeRadioGroupData = {currentSelection = 1}, rect = {x = 8, y = 20, w = 240, h = 192}}, EditColorModal)
            function modal:Invalidate() end
            -- Real Canvas for pixels; text rendering needs the font chip, which is outside this test.
            modal.canvas = {width = real.Width, height = real.Height,
                Fill = function(_, ...) real:Fill(...) end,
                DrawText = function() end, DrawPixels = function() end}
            modal:Open('FF0000', {}, MaskColor(), 'Edit Color')
            """);
        var pixels = canvas.GetPixels();
        var bar = Enumerable.Range(0, 240).Select(x => pixels[4 * 240 + x]).ToArray();
        Assert.All(bar, p => Assert.Equal(7, p)); // CanvasColor(6)
        Assert.All(Enumerable.Range(0, 192).Where(y => y != 4), y => Assert.NotEqual(7, pixels[y * 240]));
    }

    // Surface the Lua line in failures instead of a bare ScriptRuntimeException.
    private static void Run(Script script, string code)
    {
        try { script.DoString(code); }
        catch (InterpreterException e) { throw new Xunit.Sdk.XunitException(e.DecoratedMessage ?? e.Message); }
    }

    [Fact]
    public void ShippedScriptsHaveNoDebugPrints()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
        using var workspace = new WorkspaceService(new(WorkspacePath.Parse("/Game/"), new PhysicalFileSystem(Path.Combine(root, "Tools", "PaintTool"))));
        workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(root)));
        workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
        var loader = new ScriptLoaderUtil(workspace);
        var call = new System.Text.RegularExpressions.Regex(@"(?<![\w.:])(print|DebugLog|trace)\s*\(");
        var found = new List<string>();
        var files = Directory.GetFiles(Path.Combine(root, "Tools", "PaintTool", "Src"), "*.lua");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var source = (string)loader.LoadFile(loader.ResolveFileName(name, null), null);
            source = System.Text.RegularExpressions.Regex.Replace(source, @"--\[(=*)\[.*?\]\1\]", "", System.Text.RegularExpressions.RegexOptions.Singleline);
            var lines = source.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var code = lines[i];
                var comment = code.IndexOf("--", StringComparison.Ordinal);
                if (comment >= 0) code = code[..comment];
                if (call.IsMatch(code)) found.Add($"{name}.lua: {lines[i].Trim()}");
            }
        }
        Assert.Empty(found);
    }

    [Fact]
    public void InfoJsonIdentifiesPaintToolAndKeepsItsFileAssociations()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
        var info = (Dictionary<string, object>)Json.Deserialize(File.ReadAllText(Path.Combine(root, "Tools", "PaintTool", "info.json")));
        Assert.Equal("PaintTool", info["name"]);
        Assert.DoesNotContain("goes here", (string)info["description"], StringComparison.OrdinalIgnoreCase);

        // Workspace Explorer opens files through the editType map built by the real FindEditors.
        var script = CreateScript();
        UserData.RegisterType<WorkspacePath>();
        using var workspace = new WorkspaceService(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(root)));
        script.Globals["NewWorkspacePath"] = (Func<string, WorkspacePath>)WorkspacePath.Parse;
        script.Globals["DiskPaths"] = (Func<WorkspacePath[]>)(() => Array.Empty<WorkspacePath>());
        script.Globals["PathExists"] = (Func<WorkspacePath, bool>)workspace.Exists;
        script.Globals["GetEntities"] = (Func<WorkspacePath, List<WorkspacePath>>)(p => workspace.GetEntities(p).OrderBy(o => o.EntityName, StringComparer.OrdinalIgnoreCase).ToList());
        script.Globals["ReadJson"] = (Func<WorkspacePath, Dictionary<string, object>>)(p => Json.Deserialize(workspace.ReadTextFromFile(p)) as Dictionary<string, object>);
        script.DoString("""
            local editors = PixelVisionOS:FindEditors()
            for _, key in ipairs({'colors', 'sprites', 'tiles', 'png', 'font'}) do
                local path = editors[key]
                if key == 'tiles' then
                    assert(path ~= nil, 'no editor for tiles')
                else
                    assert(path == '/PixelVisionOS/Tools/PaintTool/', key .. ' -> ' .. tostring(path))
                end
            end
            assert(editors['lua'] == '/PixelVisionOS/Tools/CodeTool/', 'code files moved off the Code Tool')
            """);
    }
}
