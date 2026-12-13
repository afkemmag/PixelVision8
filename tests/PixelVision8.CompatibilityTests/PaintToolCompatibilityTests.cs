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
    private static Script CreateScript(params string[] extraScripts)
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
        foreach (var name in new[] { "pixel-vision-ui-utils-v2", "pixel-vision-os-v2", "paint-tool", "import-colors", "index-colors", "picker-panel", "canvas-panel", "drop-down-menu", "color-editor-modal" }.Concat(extraScripts))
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
            tool.pickerPanel = {colorState = {}} -- Paste only accepts modes the open file has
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

    // ---- Canvas editing bugs: the real CreateCanvasPanel/triggerOnFirstPress/DrawCanvasPanel/OnResize/Paste/
    // ChangeMode/UpdateSpriteIndex run against real Canvas userdata. Only engine and UI widgets are mocked.

    // Builds the real canvas panel for a width x height image (pixels from `pixels`, default all 0) at 100%.
    private static Script CreatePaintCanvas(int width, int height, int[]? pixels = null, params string[] extraScripts)
    {
        var script = CreateScript(extraScripts);
        UserData.RegisterType<DrawMode>();
        script.Globals["DrawMode"] = UserData.CreateStatic<DrawMode>();
        script.Globals["imageWidth"] = width;
        script.Globals["imageHeight"] = height;
        script.Globals["imagePixels"] = pixels ?? new int[width * height];
        Run(script, """
            Keys = {LeftShift = 1, RightShift = 2, LeftControl = 3, RightControl = 4, Y = 5, N = 6, Enter = 7}
            -- Engine NewPoint/NewRect default their arguments to 0
            local newPoint, newRect = NewPoint, NewRect
            function NewPoint(x, y) return newPoint(x or 0, y or 0) end
            function NewRect(x, y, w, h) return newRect(x or 0, y or 0, w or 0, h or 0) end
            function Key() return false end
            function Clamp(v, low, high) return math.max(low, math.min(v, high)) end
            function Repeat(v, length) return v % length end
            function Sprite() local p = {} for i = 1, 64 do p[i] = 1 end return p end
            function MetaSprite() return {Sprites = {{Id = 0}}} end
            editorUI.Enable = function(_, data, value) if data ~= nil then data.enabled = value end end
            editorUI.CreateSlider = function() return {value = 0} end
            editorUI.CreateButton = function() return {} end
            -- Like the real slider: changing the value fires onAction, which scrolls the canvas
            editorUI.ChangeSlider = function(_, data, value) data.value = value if data.onAction then data.onAction(value) end end
            editorUI.RebuildMetaSpriteCache = function() end
            editorUI.timeDelta = 0
            pixelVisionOS.RegisterUI = function() end
            pixelVisionOS.RemoveUI = function() end
            pixelVisionOS.EnableMenuItemByName = function() end
            tool.image = {width = imageWidth, height = imageHeight, Width = imageWidth, Height = imageHeight,
                GetPixels = function() return imagePixels end}
            tool:CreateCanvasPanel()
            assert(tool.scale == 1, 'canvas panel should open at 100%')
            """);
        return script;
    }

    private static Canvas LuaCanvas(Script script, string field) =>
        (Canvas)script.Globals.Get("tool").Table.Get(field).UserData.Object;

    // Bug 1: StoreUndoSnapshot sampled 3x the viewport without clamping it to the image, so the first click
    // on a tall (or zoomed) image scrolled near the bottom threw "Source array was not long enough".
    [Theory]
    [InlineData(256, 600, 0)] // 100%: taller than ~304 px
    [InlineData(256, 256, 1)] // 200%: also past the right edge
    public void FirstClickNearTheBottomOfATallOrZoomedImageDoesNotCrashAndUndoRestoresIt(int width, int height, int extraZooms)
    {
        var original = Enumerable.Range(0, width * height).Select(i => i % 7 + 1).ToArray();
        var script = CreatePaintCanvas(width, height, original);
        script.Globals["zooms"] = extraZooms;
        Run(script, """
            for i = 1, zooms do tool:OnNextZoom() end
            tool:OnHorizontalScroll(1)
            tool:OnVerticalScroll(1)
            assert(tool.scaledViewport.Y + tool.scaledViewport.Height == tool.imageLayerCanvas.Height, 'not scrolled to the bottom')
            editorUI.inFocusUI = {name = 'canvasPanel'}
            tool.tool = 'pen'
            local x = tool.scaledViewport.X + 3
            local y = tool.imageLayerCanvas.Height - 2
            tool.startPos = NewPoint(x, y)
            tool.triggerOnFirstPress()
            tool.imageLayerCanvas:SetPixels(x, y, 1, 1, {0})
            assert(tool.imageLayerCanvas:GetPixels(x, y, 1, 1)[1] == 0)
            tool.undoState:Action()
            """);
        Assert.Equal(original, LuaCanvas(script, "imageLayerCanvas").GetPixels());
    }

    // Bug 2a: the flood fill changes the whole contiguous region, but the undo snapshot only covered the area
    // around the viewport, so undo left the rest of a large image filled.
    [Fact]
    public void UndoReversesAFloodFillOverTheWholeImage()
    {
        var script = CreatePaintCanvas(256, 600);
        Run(script, """
            editorUI.inFocusUI = {name = 'canvasPanel'}
            tool.tool = 'fill'
            tool.fillColor = 3
            tool.startPos = NewPoint(10, 10)
            tool.triggerOnFirstPress()
            assert(tool.imageLayerCanvas:GetPixels(0, 599, 1, 1)[1] ~= 0, 'fill did not reach the bottom row')
            tool.undoState:Action()
            """);
        Assert.All(LuaCanvas(script, "imageLayerCanvas").GetPixels(), p => Assert.Equal(0, p));
    }

    // Bug 2b: canvas pixel access wraps, so a fill click in the empty viewport area beside an image smaller
    // than the viewport filled a region on the other side of the image.
    [Theory]
    [InlineData(20, 4)]
    [InlineData(4, 30)]
    public void FillClickOutsideASmallImageChangesNothing(int x, int y)
    {
        var script = CreatePaintCanvas(16, 16);
        script.Globals["x"] = x;
        script.Globals["y"] = y;
        Run(script, """
            editorUI.inFocusUI = {name = 'canvasPanel'}
            tool.tool = 'fill'
            tool.fillColor = 3
            tool.undoValid = false
            tool.startPos = NewPoint(x, y)
            tool.triggerOnFirstPress()
            assert(tool.undoValid ~= true, 'an ignored click must not record an undo step')
            """);
        Assert.All(LuaCanvas(script, "imageLayerCanvas").GetPixels(), p => Assert.Equal(0, p));
    }

    // Bug 3: the floating (moved/pasted) selection was drawn at viewport + selection, ignoring zoom and scroll,
    // so it drifted away from its marquee and could spill over the UI. It must be drawn where the image
    // pixels are, without its 1px marquee ring, and clipped to the viewport.
    [Theory]
    [InlineData(0, 0.0, 10, 10, 8, 8, 19, 67, 1, 1, 6, 6)]          // 100%, not scrolled: unchanged
    [InlineData(1, 0.5, 80, 100, 16, 16, 26, 78, 1, 1, 14, 14)]     // 200%, scrolled to (72,90)
    [InlineData(1, 0.5, 60, 80, 32, 32, 8, 56, 12, 10, 19, 21)]     // 200%, partly above/left of the view
    [InlineData(1, 0.5, 170, 150, 40, 40, 206, 178, 1, 1, 13, 15)]  // 200%, partly below/right of the view
    public void FloatingSelectionIsDrawnUnderItsMarqueeWhenZoomedOrScrolled(int extraZooms, double scroll,
        int selX, int selY, int selW, int selH, int drawX, int drawY, int srcX, int srcY, int srcW, int srcH)
    {
        var script = CreatePaintCanvas(256, 256, null, "selection");
        script.Globals["zooms"] = extraZooms;
        script.Globals["scroll"] = scroll;
        script.Globals["sel"] = new[] { selX, selY, selW, selH };
        Run(script, """
            for i = 1, zooms do tool:OnNextZoom() end
            tool:OnHorizontalScroll(scroll)
            tool:OnVerticalScroll(scroll)
            drawn = nil
            -- Canvas.DrawPixels needs the game chip, so record the call on a stand-in for the selection pixels
            tool.selectedPixelData = {Width = sel[3], Height = sel[4],
                DrawPixels = function(_, x, y, mode, scale, colorOffset, maskId, rect)
                    drawn = {x = x, y = y, scale = scale, rect = rect}
                end}
            tool.selectRect = NewRect(sel[1], sel[2], sel[3], sel[4])
            tool.selectionState = 'none'
            tool.clearBG = false
            tool:DrawCanvasPanel()
            assert(drawn ~= nil, 'selection pixels were not drawn')
            local v, s, view = tool.viewportRect, tool.scale, tool.scaledViewport
            -- The first drawn source pixel sits on top of the same image pixel
            assert(drawn.x == v.X + (sel[1] + drawn.rect.X - view.X) * s, 'x drifted from the marquee')
            assert(drawn.y == v.Y + (sel[2] + drawn.rect.Y - view.Y) * s, 'y drifted from the marquee')
            -- Nothing is drawn outside the viewport
            assert(drawn.x >= v.X and drawn.y >= v.Y, 'drawn above/left of the viewport')
            assert(drawn.x + drawn.rect.Width * s <= v.X + v.Width, 'drawn past the right of the viewport')
            assert(drawn.y + drawn.rect.Height * s <= v.Y + v.Height, 'drawn past the bottom of the viewport')
            assert(drawn.scale == s)
            result = {drawn.x, drawn.y, drawn.rect.X, drawn.rect.Y, drawn.rect.Width, drawn.rect.Height}
            """);
        var result = script.Globals.Get("result").Table.Values.Select(v => (int)v.Number).ToArray();
        Assert.Equal(new[] { drawX, drawY, srcX, srcY, srcW, srcH }, result);
    }

    // Bug 4: the resize modal's close callback ran for Yes and No, so No still applied edited sizes, and the
    // undo history was wiped before the modal even opened.
    [Theory]
    [InlineData("no", 64, 64, 1)]
    [InlineData("yes", 32, 16, 0)]
    public void ResizeOnlyHappensOnYesAndCancelKeepsUndoHistory(string choice, int width, int height, int undoSteps)
    {
        var script = CreatePaintCanvas(64, 64);
        script.Globals["choice"] = choice;
        Run(script, """
            tool.undoStack = {'an earlier edit'}
            pixelVisionOS.ResetUndoHistory = function(_, data) data.undoStack = {} end
            pixelVisionOS.UpdateHistoryButtons = function() end
            pixelVisionOS.OpenModal = function(_, modal, callback) modal.onParentClose = callback end
            local buttons
            -- The user typed 4 columns x 2 rows into the size fields
            tool.resizeModal = {Configure = function(_, title, message, width, b) buttons = b end,
                colInputData = {text = '4'}, rowInputData = {text = '2'}}
            tool:OnResize()
            assert(#tool.undoStack == 1, 'undo history cleared before the user answered')
            local button = choice == 'yes' and buttons[1] or buttons[2]
            button.action(tool.resizeModal)
            result = {tool.imageLayerCanvas.Width, tool.imageLayerCanvas.Height, #tool.undoStack}
            """);
        var result = script.Globals.Get("result").Table.Values.Select(v => (int)v.Number).ToArray();
        Assert.Equal(new[] { width, height, undoSteps }, result);
    }

    // Bug 5a: Paste passed the clipboard's mode straight to ChangeMode. A mode the file doesn't have left
    // currentState nil and the tool crashed (flag data in a non-tilemap image, sprite data in colors.png).
    [Theory]
    [InlineData("flagPixelData-0,0,1,1:3", "color,sprite")] // copied from a tilemap, pasted into sprites.png
    [InlineData("spritePixelData-0,0,1,1:3", "color")]      // pasted into colors.png / flags.png
    public void PastingDataFromAModeTheFileDoesNotHaveIsIgnored(string clipboard, string modes)
    {
        var script = CreateScript("index-sprites", "index-flags");
        script.Globals["clipboard"] = clipboard;
        script.Globals["modes"] = modes;
        Run(script, """
            tool.ChangeMode = nil -- run the shipped mode switch
            tool.ClearCurrentCanvas = nil
            tool.pickerPanel = {}
            for mode in string.gmatch(modes, '[^,]+') do
                tool.pickerPanel[mode .. 'State'] = {selectedPos = {id = -1}, selectedId = 0, overPos = {id = -1}, pickerTotal = 0}
            end
            tool.currentState = tool.pickerPanel.colorState
            function pixelVisionOS:SystemPaste() return clipboard end
            tool.imageLayerCanvas = NewCanvas(8, 8)
            tool:Paste()
            assert(tool.pickerMode == ColorMode, 'mode changed to ' .. tostring(tool.pickerMode))
            assert(tool.currentState == tool.pickerPanel.colorState)
            assert(tool.selectedPixelData == nil, 'rejected data was pasted')
            tool:ChangeMode(FlagMode)
            assert(tool.pickerMode == ColorMode and tool.currentState == tool.pickerPanel.colorState)
            """);
    }

    // Bug 5b: sprite indexing runs 64 tiles per frame and wrote its totals through self.currentState. Switching
    // to color mode mid-index overwrote the color picker's total and finished early; a swatch picked while the
    // picker still counted every tile then indexed past uniqueSprites (nil) when building the brush.
    [Fact]
    public void SwitchingModesWhileSpritesAreIndexedKeepsEachPickerTotal()
    {
        var script = CreateScript("index-sprites");
        var image = new Canvas(128, 128); // 256 identical empty tiles -> 1 unique sprite, 4 frames to index
        script.Globals["image"] = image;
        Run(script, """
            function Clamp(v, low, high) return math.max(low, math.min(v, high)) end
            tool.ChangeMode = nil
            tool.ClearCurrentCanvas = nil
            function tool:GoToPickerPage(page) self.currentPage = page end -- picker drawing
            pixelVisionOS.RegisterUI = function() end
            pixelVisionOS.RemoveUI = function() end
            tool.toolButtons = {{}, {}}
            tool.colorOptions = {}
            tool.brushCanvas = NewCanvas(8, 8)
            tool.colorCanvas = NewCanvas(128, 128)
            tool.colorsInvalid = false -- palette indexing is covered elsewhere
            tool.imageLayerCanvas = image
            local function state(total) return {selectedPos = {id = -1}, selectedId = 0, overPos = {id = -1}, pickerTotal = total} end
            tool.pickerPanel = {colorState = state(5), spriteState = state(0)}
            tool.currentState = tool.pickerPanel.colorState

            tool:ChangeMode(SpriteMode)
            tool:UpdateSpriteIndex()
            assert(tool.indexingSprites == true, 'indexing should take several frames')
            tool:OnPickerSelection(5) -- valid while the picker still counts every tile
            tool:ChangeMode(ColorMode)
            for i = 1, 3 do tool:UpdateSpriteIndex() end

            assert(tool.indexingSprites == false, 'indexing did not finish')
            assert(tool.pickerPanel.colorState.pickerTotal == 5, 'color total overwritten: ' .. tool.pickerPanel.colorState.pickerTotal)
            assert(tool.pickerPanel.spriteState.pickerTotal == 1, 'sprite total: ' .. tool.pickerPanel.spriteState.pickerTotal)
            assert(#tool.uniqueSprites == 1)

            tool:ChangeMode(SpriteMode)
            tool:InvalidateBrushPreview()
            tool:RebuildBrushPreview()
            assert(tool.currentState.selectedId == 0, 'selection past the unique sprites: ' .. tool.currentState.selectedId)
            """);
    }

    // A3: pasting while a moved/pasted selection is still floating lost the floating pixels, because
    // CancelCanvasSelection only merges on the next draw, after Paste had replaced selectedPixelData.
    [Fact]
    public void PasteOverAFloatingSelectionKeepsTheFloatingPixels()
    {
        var script = CreateScript();
        var image = new Canvas(8, 8);
        script.Globals["image"] = image;
        Run(script, """
            tool.pickerPanel = {colorState = {}}
            tool.imageLayerCanvas = image
            tool.selectRect = NewRect(0, 0, 2, 2)
            tool.selectedPixelData = NewCanvas(2, 2, {5, 5, 5, 5})
            tool.selectionState = 'none'
            function pixelVisionOS:SystemPaste() return 'colorPixelData-4,0,2,2:1,2,3,4' end
            tool:Paste()
            local p = tool.selectedPixelData:GetPixels()
            assert(p[1] == 1 and p[4] == 4, 'pasted pixels missing')
            assert(tool.selectRect.X == 4 and tool.selectRect.Y == 0)
            """);
        var pixels = image.GetPixels();
        Assert.Equal(new[] { 5, 5 }, pixels[0..2]);
        Assert.Equal(new[] { 5, 5 }, pixels[8..10]);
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
