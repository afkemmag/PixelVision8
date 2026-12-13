using MoonSharp.Interpreter;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Executes shipped Lua, including real selection, insertion, deletion, undo bookkeeping,
// editor key dispatch and title-bar shortcut dispatch. Only engine/rendering UI is mocked.
[Collection("PixelVisionOS scripts")]
public class CodeToolClipboardTests
{
    private sealed class Editor : IDisposable
    {
        private readonly WorkspaceService workspace;
        public Script Lua { get; } = new(CoreModules.Preset_Complete);

        public Editor(string text = "alpha\nbeta", bool codeMode = false)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
            var game = WorkspacePath.Parse("/Game/");
            var os = WorkspacePath.Parse("/PixelVisionOS/");
            workspace = new WorkspaceService(new(game, new PhysicalFileSystem(Path.Combine(root, "Tools", "CodeTool"))));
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
                Lua.DoString(source!, null, path);
            }
            Lua.Globals["LoadScript"] = (Action<string>)Load;
            Lua.DoString("EditorUI = {}; PixelVisionOS = {}; DrawMode = {Tile=1, TilemapCache=2}");
            Load("pixel-vision-ui-text-editor-v3");
            Load("pixel-vision-ui-input-area-v3");
            Load("pixel-vision-os-input-v1");
            Load("pixel-vision-os-title-bar-v2");
            Load("code-text-tool");
            Lua.DoString("""
                Keys = setmetatable({}, {__index = function(t,k) rawset(t,k,k); return k end})
                InputState = {Released = 'released'}
                held, released = {}, {}
                function Key(key, state) return (state == InputState.Released and released[key] == true) or (state == nil and held[key] == true) end
                function NewPoint(x,y) return {x=x,y=y,X=x,Y=y} end
                function NewRect(x,y,w,h) return {x=x,y=y,w=w,h=h,width=w,height=h} end
                function Clamp(v,a,b) return math.max(a,math.min(b,v)) end
                clipboard = ''; clipboardWrites = 0
                function GetClipboardText() return clipboard end
                function SetClipboardText(value) clipboard=value; clipboardWrites=clipboardWrites+1 end
                function InputString() return '' end
                function ReadBiosData() return 'False' end
                function ReadSaveData(_,fallback) return fallback end
                function SessionID() return 'headless' end
                function DrawRect() end
                function DrawText() end
                function MouseWheel() return {x=0,y=0,X=0,Y=0} end
                local noop = function() end
                editorUI = setmetatable({timeDelta=0.016, mouseCursor={cursorID=0},
                    collisionManager={mouseDown=false,mouseReleased=false,mousePos={x=8,r=3},MouseInRect=function() return true end}}, {__index=EditorUI})
                function editorUI:CreateData(rect) return {rect=rect,name='test',enabled=true,inFocus=true,tiles={c=2,r=3,w=56,h=23}} end
                function editorUI:CreateSlider() return {enabled=false,inFocus=false,value=0} end
                editorUI.UpdateSlider=noop; editorUI.Enable=function(_,data,value) data.enabled=value end
                editorUI.UpdateButton=noop; editorUI.Invalidate=noop
                editorUI.TextEditorDrawLine=noop; editorUI.TextEditorDrawBuffer=noop; editorUI.TextEditorDrawBlink=noop
                pixelVisionOS = setmetatable({editorUI=editorUI}, {__index=PixelVisionOS})
                pixelVisionOS.IsModalActive=function() return false end
                pixelVisionOS.DrawTitleBar=noop; pixelVisionOS.ChangeTitle=noop
                pixelVisionOS.DisplayMessage=function(_,text) message=text end
                pixelVisionOS.RegisterUI=noop
                function pixelVisionOS:CreateTitleBarMenu(options)
                    self.titleBar={time=0,timeDelay=100,iconButton={inFocus=true},muteBtnData={},menu={showMenu=false,options=options}}
                end
                function Menu(name)
                    for _, option in ipairs(pixelVisionOS.titleBar.menu.options) do
                        if option.name == name then return option end
                    end
                    error('Missing menu ' .. name)
                end
                function Shortcut(key, titleFirst)
                    held={LeftControl=true}; released={[key]=true}
                    if titleFirst then pixelVisionOS:UpdateTitleBar(pixelVisionOS.titleBar,0.016) end
                    tool:UpdateEditorPanel(0.016)
                    if not titleFirst then pixelVisionOS:UpdateTitleBar(pixelVisionOS.titleBar,0.016) end
                    held={}; released={}
                end
                """);
            Lua.Globals["initialText"] = text;
            Lua.Globals["codeMode"] = codeMode;
            Lua.DoString("""
                function ReadTextFile() return initialText end
                tool=setmetatable({targetFile='/Workspace/code.lua',toolTitle='test',invalid=true,codeMode=codeMode,extension='.lua'},TextTool)
                tool:CreateDropDownMenu()
                tool:CreateEditorPanel()
                data=tool.inputAreaData
                -- Define exact editor contents for clipboard tests. The shared importer appends
                -- a final empty line even without an input newline; that is not clipboard behavior.
                data.buffer={}
                data.maxLineWidth=0
                for line in (initialText .. '\n'):gmatch('(.-)\n') do
                    table.insert(data.buffer,line)
                    data.maxLineWidth=math.max(data.maxLineWidth,#line)
                end
                data.tiles={c=2,r=3,w=56,h=23}
                editorUI:EditTextEditor(data,true)
                """);
        }
        public void Run(string code) => Lua.DoString(code);
        public string Text => Lua.DoString("return editorUI:TextEditorExport(data)").String;
        public void Dispose() => workspace.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoSelectionCopyAndCutAreSafe(bool falseSentinel)
    {
        using var editor = new Editor();
        editor.Lua.Globals["falseSentinel"] = falseSentinel;
        editor.Run("if falseSentinel then data.sxs=false end; clipboard='keep'; tool:OnCopyText(); tool:OnCutText(); assert(clipboard=='keep'); assert(#data.undoStack==0); assert(not data.invalidText)");
        Assert.Equal("alpha\nbeta", editor.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectCopyCutPasteRunsOnceInEitherUpdateOrder(bool titleFirst)
    {
        using var editor = new Editor("alpha\nbeta\n");
        editor.Lua.Globals["titleFirst"] = titleFirst;
        editor.Run("Shortcut(Keys.A,titleFirst); Shortcut(Keys.C,titleFirst); assert(clipboard=='alpha\\nbeta\\n'); assert(clipboardWrites==1)");
        Assert.Equal("alpha\nbeta\n", editor.Text);
        editor.Run("Shortcut(Keys.X,titleFirst); assert(clipboardWrites==2); assert(not data.sxs); assert(#data.undoStack==1)");
        Assert.Equal("", editor.Text);
        editor.Run("Shortcut(Keys.V,titleFirst); assert(#data.undoStack==2); assert(data.currentUndo==nil); assert(data.invalidText)");
        Assert.Equal("alpha\nbeta\n", editor.Text);
    }

    [Theory]
    [InlineData(4, 2, 2, 1)]
    [InlineData(2, 1, 4, 2)]
    public void MultilineSelectionCopiesCutsAndReplaces(int sx, int sy, int ex, int ey)
    {
        using var editor = new Editor("alpha\nbeta\ngamma");
        editor.Run($"data.sxs={sx}; data.sys={sy}; data.sxe={ex}; data.sye={ey}; tool:OnCutText(); assert(clipboard=='lpha\\nbeta'); assert(data.cx==2 and data.cy==1); assert(#data.undoStack==1)");
        Assert.Equal("a\ngamma", editor.Text);
        editor.Run("tool:OnPasteText(); assert(data.currentUndo==nil); assert(#data.undoStack==2)");
        Assert.Equal("alpha\nbeta\ngamma", editor.Text);
    }

    [Theory]
    [InlineData("x\ny\n", "  ax\ny\nTAIL")]
    [InlineData("x\r\ny\r\n", "  ax\ny\nTAIL")]
    [InlineData("x\ry\r", "  ax\ny\nTAIL")]
    [InlineData("\tX\n\n", "  a X\n\nTAIL")]
    public void PastePreservesBlankLinesSuffixAndDoesNotAutoIndent(string clipboard, string expected)
    {
        using var editor = new Editor("  aTAIL");
        editor.Lua.Globals["clipboard"] = clipboard;
        editor.Run("data.cx=4; tool:OnPasteText(); assert(data.currentUndo==nil); assert(#data.undoStack==1)");
        Assert.Equal(expected, editor.Text);
    }

    // MoonSharp 2.0.0's pattern matcher never gives back match depth (limit 200), so a lazy
    // '(.-)\n' split threw "pattern too complex" for any pasted line of 99+ characters and
    // nothing was pasted.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PastesA200CharacterLine(bool codeMode)
    {
        var line = "local message = \"" + new string('x', 200 - 18) + "\"";
        Assert.Equal(200, line.Length);
        using var editor = new Editor("  aTAIL", codeMode);
        editor.Lua.Globals["clipboard"] = line;
        editor.Run("data.cx=4; tool:OnPasteText(); assert(data.currentUndo==nil); assert(#data.undoStack==1)");
        Assert.Equal("  a" + line + "TAIL", editor.Text);
        Assert.Equal(1, editor.Lua.DoString("return #data.buffer").Number);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void PastesMultiLineSnippetWithLongLines(string newline)
    {
        string[] lines =
        [
            "function Draw()",
            "  DrawText(\"" + new string('a', 140) + "\", 8, 8, DrawMode.Sprite, \"large\", 15)",
            "",
            "\t-- " + new string('b', 250),
            "    local t = {" + string.Join(", ", Enumerable.Range(1, 40)) + "}",
            "end",
            "",
        ];
        using var editor = new Editor("", codeMode: true);
        editor.Lua.Globals["clipboard"] = string.Join(newline, lines);
        editor.Run("tool:OnPasteText(); assert(data.currentUndo==nil); assert(#data.undoStack==1)");
        var expected = lines.Select(l => l.Replace('\t', ' ')).ToArray();
        Assert.Equal(string.Join("\n", expected), editor.Text);
        Assert.Equal(expected.Length, (int)editor.Lua.DoString("return #data.buffer").Number);
        Assert.Equal(expected.Max(l => l.Length), (int)editor.Lua.DoString("return data.maxLineWidth").Number);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void EmptyClipboardDoesNotDeleteSelectionOrOpenUndo(string clipboard)
    {
        using var editor = new Editor();
        editor.Lua.Globals["clipboard"] = clipboard;
        editor.Run("editorUI:TextEditorSelectAll(data); tool:OnPasteText(); assert(data.sxs==1); assert(#data.undoStack==0); assert(data.currentUndo==nil)");
        Assert.Equal("alpha\nbeta", editor.Text);
    }

    [Fact]
    public void PasteReplacesReverseSingleLineSelection()
    {
        using var editor = new Editor("abcdef");
        editor.Run("data.sxs=4; data.sys=1; data.sxe=2; data.sye=1; clipboard='XY'; Menu('Paste').action(); assert(data.cx==4 and data.cy==1); assert(not data.sxs); assert(#data.undoStack==1)");
        Assert.Equal("aXYef", editor.Text);
    }

    [Fact]
    public void ClipboardChangedExternallyAfterOpeningCanBePastedByShortcut()
    {
        using var editor = new Editor("");
        editor.Run("clipboard='external'; Shortcut(Keys.V,true); assert(data.currentUndo==nil)");
        Assert.Equal("external", editor.Text);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 10)]
    public void SaveMenuIndexIsStableAcrossRecreation(bool codeMode, int expected)
    {
        using var editor = new Editor(codeMode: codeMode);
        editor.Run("tool:CreateDropDownMenu()");
        Assert.Equal(expected, editor.Lua.Globals.Get("SaveShortcut").Number);
        editor.Run("assert(pixelVisionOS.titleBar.menu.options[SaveShortcut].name=='Save')");
    }
}
