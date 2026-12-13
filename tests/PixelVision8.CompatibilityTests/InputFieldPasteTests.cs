using MoonSharp.Interpreter;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Executes the shipped input field, input area, text editor and OS input (Ctrl-V) Lua.
// Only rendering, engine input and the OS clipboard are mocked.
[Collection("PixelVisionOS scripts")]
public class InputFieldPasteTests
{
    private sealed class Fields : IDisposable
    {
        private readonly WorkspaceService workspace;
        public Script Lua { get; } = new(CoreModules.Preset_Complete);

        public Fields()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
            var game = WorkspacePath.Parse("/Game/");
            var os = WorkspacePath.Parse("/PixelVisionOS/");
            workspace = new WorkspaceService(new(game, new PhysicalFileSystem(Path.Combine(root, "Tools", "ChipTool"))));
            workspace.AddMount(new(os, new PhysicalFileSystem(root)));
            workspace.osLibPath = os.AppendDirectory("Libs");
            var loader = new ScriptLoaderUtil(workspace);
            var loaded = new HashSet<string>();
            void Load(string name)
            {
                var path = loader.ResolveFileName(name, null);
                if (!loaded.Add(path)) return;
                var source = loader.LoadFile(path, null) as string;
                Assert.False(string.IsNullOrEmpty(source), $"Missing Lua script {path}");
                Run(source!, path);
            }
            Lua.Globals["LoadScript"] = (Action<string>)Load;
            Run("EditorUI = {}; PixelVisionOS = {}; DrawMode = {Tile=1, TilemapCache=2}");
            Load("pixel-vision-ui-utils-v2");
            Load("pixel-vision-ui-text-editor-v3");
            Load("pixel-vision-ui-input-area-v3");
            Load("pixel-vision-ui-input-field-v3");
            Load("pixel-vision-os-input-v1");
            Run("""
                Keys = setmetatable({}, {__index = function(t,k) rawset(t,k,k); return k end})
                InputState = {Released = 'released'}
                function Key() return false end
                function NewPoint(x,y) return {x=x,y=y,X=x,Y=y} end
                function NewRect(x,y,w,h) return {x=x,y=y,w=w,h=h,width=w,height=h} end
                function Clamp(v,a,b) return math.max(a,math.min(b,v)) end
                clipboard = ''
                function GetClipboardText() return clipboard end
                function SetClipboardText(value) clipboard=value end
                function InputString() return '' end
                local noop = function() end
                editorUI = setmetatable({timeDelta=0.016, spriteSize={x=8,y=8}}, {__index=EditorUI})
                -- Same tile maths as EditorUI:CreateData in pixel-vision-ui-v2.lua.
                function editorUI:CreateData(rect)
                    rect.w = rect.w or 0; rect.h = rect.h or 0
                    return {rect=rect,name='UI',enabled=true,inFocus=true,
                        tiles={c=math.floor(rect.x/8),r=math.floor(rect.y/8),w=math.ceil(rect.w/8),h=math.ceil(rect.h/8)}}
                end
                editorUI.Invalidate=noop
                editorUI.TextEditorDrawLine=noop; editorUI.TextEditorDrawBuffer=noop; editorUI.TextEditorDrawBlink=noop
                pixelVisionOS = setmetatable({editorUI=editorUI}, {__index=PixelVisionOS})

                -- Mirrors how ChipTool/SettingsTool build their fields: pixelVisionOS:CreateInputField + min/max + onAction.
                function Field(w, text, pattern, min, max)
                    local f = pixelVisionOS:CreateInputField({x=48, y=208, w=w}, text, 'tip', pattern)
                    f.min = min; f.max = max
                    f.actions = {}
                    f.onAction = function(value) table.insert(f.actions, value) end
                    return f
                end
                -- Click into the field, press Ctrl-V, press Return.
                function PasteAndSubmit(f, text)
                    editorUI:EditTextEditor(f, true)
                    clipboard = text
                    f.keymap['ctrl-v'](f)
                    f.pasted = editorUI:TextEditorExport(f)
                    f.keymap['return'](f)
                    return f.text
                end
                """);
        }

        public void Run(string code, string? name = null)
        {
            try { Lua.DoString(code, null, name); }
            catch (InterpreterException ex) { throw new InvalidOperationException(ex.DecoratedMessage ?? ex.Message, ex); }
        }

        public string Str(string expr)
        {
            try { return Lua.DoString("return " + expr).CastToString(); }
            catch (InterpreterException ex) { throw new InvalidOperationException(ex.DecoratedMessage ?? ex.Message, ex); }
        }

        public void Dispose() => workspace.Dispose();
    }

    [Theory]
    // ChipTool channel total: 1 tile wide, 1-5.
    [InlineData(8, "4", 1, 5, "abc", "4")]
    // ChipTool loop total: 2 tiles wide, 8-32. "-5" keeps only the digit, then clamps to min.
    [InlineData(16, "16", 8, 32, "-5", "08")]
    // ChipTool map width: 3 tiles wide. Letters around digits are dropped.
    [InlineData(24, "032", 1, 255, "x12y", "012")]
    // SettingsTool scale: 1 tile wide, 1-4. A long paste only fills the visible width.
    [InlineData(8, "2", 1, 4, "123456", "1")]
    // Multi-line clipboard: only the first line is used.
    [InlineData(24, "032", 1, 255, "64\n99", "064")]
    public void NumberFieldPasteIsFilteredAndSubmitDoesNotCrash(int width, string initial, int min, int max, string clipboard, string expected)
    {
        using var lua = new Fields();
        lua.Lua.Globals["clip"] = clipboard;
        lua.Run($"f = Field({width}, '{initial}', 'number', {min}, {max}); result = PasteAndSubmit(f, clip)");
        Assert.Equal(expected, lua.Str("result"));
        Assert.Equal(expected, lua.Str("f.actions[#f.actions]"));
        // A later re-validation of the stored text must not crash or change it.
        lua.Run("editorUI:ChangeInputField(f, f.text, false)");
        Assert.Equal(expected, lua.Str("f.text"));
    }

    [Fact]
    public void PasteWithNoValidCharactersKeepsSelectionAndAddsNoUndo()
    {
        using var lua = new Fields();
        lua.Run("""
            f = Field(24, '032', 'number', 1, 255)
            editorUI:EditTextEditor(f, true)
            clipboard = 'abc'
            f.keymap['ctrl-v'](f)
            assert(editorUI:TextEditorExport(f) == '032', editorUI:TextEditorExport(f))
            assert(f.sxs ~= nil and f.sxs ~= false, 'selection was cleared')
            assert(#f.undoStack == 0 and f.currentUndo == nil)
            """);
    }

    [Fact]
    public void ValidPasteIsOneUndoStepAndReplacesTheSelection()
    {
        using var lua = new Fields();
        lua.Run("""
            f = Field(24, '032', 'number', 1, 255)
            editorUI:EditTextEditor(f, true)
            clipboard = '7a7'
            f.keymap['ctrl-v'](f)
            assert(editorUI:TextEditorExport(f) == '77', editorUI:TextEditorExport(f))
            assert(#f.undoStack == 1 and f.currentUndo == nil)
            f.keymap['ctrl-z'](f)
            assert(editorUI:TextEditorExport(f) == '032', editorUI:TextEditorExport(f))
            """);
    }

    [Theory]
    [InlineData("abc", 3, 9, "003")]
    [InlineData("---", 3, 9, "003")]
    [InlineData("-5", 3, 9, "003")]
    [InlineData("12", 3, 9, "009")]
    [InlineData("abc", null, null, "000")]
    [InlineData("---", null, null, "000")]
    [InlineData("-5", null, null, "000")]
    [InlineData("1 2", null, null, "000")]
    public void InvalidNumberTextFallsBackToMinOrZeroAndIsClamped(string text, int? min, int? max, string expected)
    {
        using var lua = new Fields();
        lua.Lua.Globals["text"] = text;
        lua.Run($"f = Field(24, '005', 'number', {(min?.ToString() ?? "nil")}, {(max?.ToString() ?? "nil")}); editorUI:ChangeInputField(f, text)");
        Assert.Equal(expected, lua.Str("f.text"));
    }

    [Theory]
    // File-name fields (Info tool name, file modal) keep letters, digits, space, '_' and '-'.
    [InlineData("file", null, "my file/name-1.png\nsecond", "my filename-1png")]
    // Hex fields (ChipTool mask color) keep hex digits and honour forceCase.
    [InlineData("hex", "upper", "#ff00zz", "FF00")]
    // Fields without a pattern keep the text as is (first line only).
    [InlineData(null, null, "Hello, World!\nmore", "Hello, World!")]
    public void OtherFieldTypesFilterPastedTextLikeTypedText(string? pattern, string? forceCase, string clipboard, string expected)
    {
        using var lua = new Fields();
        lua.Lua.Globals["clip"] = clipboard;
        lua.Lua.Globals["pattern"] = pattern;
        lua.Lua.Globals["forceCase"] = forceCase;
        lua.Run("f = Field(192, '', pattern); f.forceCase = forceCase; editorUI:EditTextEditor(f, true); clipboard = clip; f.keymap['ctrl-v'](f)");
        Assert.Equal(expected, lua.Str("editorUI:TextEditorExport(f)"));
    }
}
