using MoonSharp.Interpreter;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Execute shipped Lua through the real dialect loader. Only the services at the
// UI/engine boundary are mocked: these are handler contracts, not GUI tests.
[Collection("PixelVisionOS scripts")]
public class ChipInfoBehaviorTests
{
    private static Script Load(string tool, string setup, params string[] files)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
        using var workspace = new WorkspaceService(new(WorkspacePath.Parse("/Game/"),
            new PhysicalFileSystem(Path.Combine(root, "Tools", tool))));
        workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(root)));
        workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
        var loader = new ScriptLoaderUtil(workspace);
        var lua = new Script(CoreModules.Preset_SoftSandbox);
        lua.DoString("function LoadScript(_) end; Keys = {Enter=13, Escape=27}; SaveFlags={Meta=1}; " +
            "function Clamp(v,a,b) return math.min(b,math.max(a,v)) end");
        lua.DoString(setup);
        foreach (var name in new[] { "pixel-vision-ui-utils-v2" }.Concat(files))
        {
            var file = loader.ResolveFileName(name, null);
            var source = Assert.IsType<string>(loader.LoadFile(file, null));
            lua.DoString(source, null, file);
        }
        return lua;
    }

    [Fact]
    public void ChipDeselectCommitsEditingFieldsThroughTheRealTextEditorHelper()
    {
        var lua = Load("ChipTool", "ChipEditorTool={}; EditorUI={}",
            "code-chip-selector-panel", "pixel-vision-ui-text-editor-v3");
        lua.DoString("""
            calls={}
            editorUI=setmetatable({editingField={}}, {__index=EditorUI})
            function editorUI:CloseChipPicker(p) assert(p==tool.chipPicker); calls.close=true end
            function editorUI:ClearGroupSelections(g) assert(g==tool.chipEditorGroup); calls.clear=true end
            function editorUI:ClearFocus() calls.focus=true end
            function editorUI:TextEditorExport(f) return f.text end
            function editorUI:TextEditorInvalidateBuffer(f) f.invalid=true end
            local field={editing=true, text='320', onAction=function(v) assert(v=='320'); calls.commit=true end}
            local idle={editing=false}
            tool=setmetatable({editorMode=1, chipPicker={},chipEditorGroup={},inputFields={field,idle}}, {__index=ChipEditorTool})
            tool:OnSelectChip(0)
            assert(tool.editorMode==0 and tool.settingPanelInvalid==true)
            assert(calls.close and calls.clear and calls.focus and calls.commit)
            assert(field.editing==false and field.mflag==false and field.invalid==true)
            assert(editorUI.editingField==nil and idle.invalid==nil)
            """);
    }

    [Theory]
    [InlineData("lua", "lua")]
    [InlineData("csharp", "csharp")]
    [InlineData("unknown", "lua")]
    [InlineData("", "lua")]
    public void RunnerInitializationAndSavePreserveSelectionWithoutClicking(string saved, string expected)
    {
        var lua = Info();
        lua.Globals["savedRunner"] = saved;
        lua.Globals["expectedRunner"] = expected;
        lua.DoString("""
            metadata.runnerType = savedRunner~='' and savedRunner or nil
            tool:CreateRunnerInfoPanel()
            assert(tool.runnerType==expectedRunner)
            tool:OnSave()
            assert(writes.runnerType==expectedRunner and writes.includeLibs=='first')
            assert(writes.buildWin=='true' and savePath==tool.rootDirectory and saveFlags[1]==SaveFlags.Meta)
            assert(tool.invalid==false and string.find(message,'info.json',1,true))
            tool.runnerToggleGroup.onAction(2)
            assert(tool.runnerType=='csharp' and tool.invalid==true)
            tool:OnSave()
            assert(writes.runnerType=='csharp')
            """);
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("cancel")]
    [InlineData("load-failed")]
    [InlineData("clean")]
    public void ResetConfirmationReloadsOnlyMetadataAndRefreshesPanels(string action)
    {
        var lua = Info();
        lua.Globals["action"] = action;
        lua.DoString("""
            tool:CreateRunnerInfoPanel()
            tool.invalid=action~='clean'
            local original=tool.nameInputData.text
            tool:OnReset()
            if action=='clean' then assert(buttons==nil and loads==nil); return end
            assert(loads==nil)
            if action=='cancel' then
                buttons[2].action(target)
                assert(closed==1 and loads==nil and tool.invalid==true)
                return
            end
            loadOK=action~='load-failed'
            metadata={name='Saved',description='On disk', includeLibs='second',buildWin='false',buildMac='true',runnerType='csharp'}
            buttons[1].action(target)
            assert(closed==1 and loads==1 and loadPath==tool.rootDirectory and loadFlags[1]==SaveFlags.Meta and #loadFlags==1)
            if not loadOK then
                assert(tool.invalid==true and tool.nameInputData.text==original and redraw==nil)
                return
            end
            assert(tool.nameInputData.text=='Saved' and tool.inputAreaData.text=='On disk')
            assert(not tool.filePaths[1].selected and tool.filePaths[2].selected and redraw==3)
            assert(not tool.buildFlagCheckboxes[1].selected)
            assert(not tool.buildFlagCheckboxes[2].selected) -- disabled runner must stay disabled
            assert(tool.runnerType=='csharp' and tool.runnerToggleGroup.selected==2 and tool.invalid==false)
            """);
    }

    [Fact]
    public void BuildPanelPassesExistingWorkspacePathsWithoutReparsingThem()
    {
        var lua = Load("InfoTool", "InfoTool={}", "code-build-panel");
        lua.DoString("""
            pixelVisionOS={RegisterUI=function() end}; editorUI={}; gameEditor={}
            function editorUI:CreateToggleButton(...) return {} end
            function editorUI:CreateButton(...) return {} end
            function editorUI:ToggleButton(b,v) b.selected=v end
            function editorUI:Enable(b,v) b.enabled=v end
            function gameEditor:ReadMetadata(k) return 'true' end
            function NewWorkspacePath(p) error('Build template paths are already WorkspacePaths') end
            local paths={{exists=true},{exists=false},{exists=true}}
            local seen={}
            function PathExists(p)
                assert(p==paths[1] or p==paths[2] or p==paths[3]); seen[p]=true; return p.exists
            end
            tool=setmetatable({buildTemplatePaths={{path=paths[1]},{path=paths[2]},{path=paths[3]}},
                buildFlagCheckboxes={},buildFlagLabels={'buildWin','buildMac','buildLinux','buildExtras'}}, {__index=InfoTool})
            tool:CreateBuildInfoPanel()
            assert(seen[paths[1]] and seen[paths[2]] and seen[paths[3]])
            assert(#tool.buildFlagCheckboxes==3 and tool.buildFlagCheckboxes[1].enabled)
            assert(not tool.buildFlagCheckboxes[2].enabled and tool.buildFlagCheckboxes[3].selected)
            """);
    }

    private static Script Info() => Load("InfoTool", """
        InfoTool={}; metadata={}; writes={}; loadOK=true; closed=0
        target={onParentClose=function() closed=closed+1 end}
        pixelVisionOS={}
        function pixelVisionOS:ChangeTitle(...) end
        function pixelVisionOS:EnableMenuItem(id,enabled) assert(id==5) end
        function pixelVisionOS:DisplayMessage(m) message=m end
        function pixelVisionOS:RegisterUI(...) end
        function pixelVisionOS:ShowMessageModal(t,m,w,b) buttons=b end
        gameEditor={}
        function gameEditor:ReadMetadata(k,d) local v=metadata[k]; if v==nil then return d end; return v end
        function gameEditor:WriteMetadata(k,v) assert(type(v)=='string'); writes[k]=v end
        function gameEditor:Save(p,f) savePath=p; saveFlags=f end
        function gameEditor:Load(p,f) loads=(loads or 0)+1; loadPath=p; loadFlags=f; return loadOK end
        editorUI={}
        function editorUI:CreateToggleGroup(_) return {} end
        function editorUI:ToggleGroupButton(...) end
        function editorUI:SelectToggleButton(g,v,notify) g.selected=v; if notify~=false and g.onAction then g.onAction(v) end end
        function editorUI:ChangeInputField(f,v,notify) assert(notify==false); f.text=v end
        editorUI.ChangeInputArea=editorUI.ChangeInputField
        function editorUI:ToggleButton(f,v,notify) assert(notify==false); f.selected=v end
        """, "code-info-tool", "code-drop-down-menu", "code-runner-panel").WithInfoFixture();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExportTracksCurrentEngineResultAndRetainsQueuedPath(bool success)
    {
        var lua = Export();
        lua.Globals["completedSuccessfully"] = success;
        lua.DoString("""
            PixelVisionOS:OnExportGame(src)
            assert(PixelVisionOS.buildingDisk==true and registered=='UpdateDiskExport')
            assert(queuedName=='Demo' and queuedMax==512 and PixelVisionOS.exportDiskPath=='/Workspace/Demo/Builds/Demo.pv8')
            percent=25; PixelVisionOS:UpdateDiskExport()
            assert(progress==0.25 and PixelVisionOS.buildingDisk)
            percent=100; PixelVisionOS:UpdateDiskExport()
            assert(not PixelVisionOS.buildingDisk and PixelVisionOS.progressModal==nil and removed=='UpdateDiskExport')
            assert(title==(completedSuccessfully and 'Build Complete' or 'Build Failed') and type(message)=='string')
            if completedSuccessfully then
                assert(string.find(message,'/Workspace/Demo/Builds/Demo.pv8',1,true))
                buttons[1].action(target)
                assert(opened=='/Workspace/Demo/Builds/Demo.pv8' and openedQuit==nil)
            else
                -- A failed build has no folder to open: one OK button, no question.
                assert(string.find(message,'zip failed',1,true))
                assert(not string.find(message,'build folder',1,true))
                assert(#buttons==1 and buttons[1].name=='modalokbutton')
                buttons[1].action(target)
                assert(opened==nil)
            end
            assert(closed==2)
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExportCompletionReadsUnprefixedResultWithoutDiskExporterKeys(bool success)
    {
        var lua = Export();
        lua.Globals["completedSuccessfully"] = success;
        lua.DoString("""
            -- Isolate completion from metadata/queue handling so the regression
            -- cannot be masked by an earlier failure in OnExportGame.
            PixelVisionOS.buildingDisk=true
            PixelVisionOS.progressModal={}
            PixelVisionOS.exportDiskPath='/Workspace/Demo/Builds/Demo.pv8'
            percent=100
            PixelVisionOS:UpdateDiskExport()
            assert(title==(completedSuccessfully and 'Build Complete' or 'Build Failed'))
            assert(type(message)=='string' and not PixelVisionOS.buildingDisk and removed=='UpdateDiskExport')
            if completedSuccessfully then assert(string.find(message,PixelVisionOS.exportDiskPath,1,true))
            else assert(string.find(message,'zip failed',1,true)) end
            """);
    }

    [Fact]
    public void RefusedExportDoesNotStartProgressLoop()
    {
        var lua = Export();
        lua.DoString("""
            function ReadJson(p) return {name='Demo',includeLibs=''} end -- isolate rejection from missing metadata
            function CreateDisk(...) return {success=false,message='already exporting'} end
            PixelVisionOS:OnExportGame(src)
            assert(title=='Build Failed' and message=='already exporting')
            assert(PixelVisionOS.buildingDisk==nil and registered==nil and PixelVisionOS.progressModal==nil)
            buttons[1].action(target); assert(closed==1)
            """);
    }

    [Fact]
    public void ExportIncludesNestedAssetsButExcludesPreviousBuilds()
    {
        var lua = Export();
        lua.DoString("""
            local code={Path='/Workspace/Demo/code.lua',IsFile=true}
            local sprites={Path='/Workspace/Demo/Sprites/',IsFile=false}
            local art={Path='/Workspace/Demo/Sprites/hero.png',IsFile=true}
            local builds={Path='/Workspace/Demo/Builds/',IsFile=false}
            local stale={Path='/Workspace/Demo/Builds/old.pv8',IsFile=true}
            function GetEntities(p)
                if p.Path==src.Path then return {code,sprites,builds} end
                if p.Path==sprites.Path then return {art} end
                if p.Path==builds.Path then error('Previous Builds must not be traversed') end
                error('Unexpected directory '..p.Path)
            end
            function NewWorkspacePath(p) return {Path=p} end
            function CreateDisk(n,files,dest,max)
                assert(files[code].Path=='/code.lua')
                assert(files[art]~=nil, 'nested sprite missing from export')
                assert(files[art].Path=='/Sprites/hero.png')
                assert(files[sprites]==nil and files[builds]==nil and files[stale]==nil)
                queued=true
                return {success=true,path='/Workspace/Demo/Builds/Demo.pv8'}
            end
            PixelVisionOS:OnExportGame(src)
            assert(queued)
            """);
    }

    [Fact]
    public void BuildCompleteYesLeavesThroughTheCallingToolsQuitFlow()
    {
        var lua = Export();
        lua.Globals["completedSuccessfully"] = true;
        lua.DoString("""
            local quit = function(meta) end
            PixelVisionOS:OnExportGame(src, quit)
            percent=100; PixelVisionOS:UpdateDiskExport()
            assert(title=='Build Complete' and PixelVisionOS.OnCloseBuildModalCallback==nil)
            buttons[1].action(target)
            assert(opened=='/Workspace/Demo/Builds/Demo.pv8' and openedQuit==quit)
            """);
    }

    [Fact]
    public void OpenPathUsesTheToolQuitFlowWhenGiven()
    {
        var lua = Load("InfoTool", "", "pixel-vision-os-v2");
        lua.DoString("""
            function NewWorkspacePath(p)
                return {Path=p, IsFile=true, ParentPath={Path='/Workspace/Demo/Builds/Build1/', IsFile=false}}
            end
            function QuitCurrentTool(meta) error('the tool quit flow must be used instead') end
            assert(PixelVisionOS:OpenPath('/Workspace/Demo/Builds/Build1/Demo.pv8', function(meta) toolMeta=meta end))
            assert(toolMeta.overrideLastPath=='/Workspace/Demo/Builds/Build1/')
            """);
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("save")]
    [InlineData("discard")]
    [InlineData("cancel")]
    public void InfoQuitPromptsForUnsavedChangesAndForwardsMetadata(string action)
    {
        var lua = Info();
        lua.Globals["action"] = action;
        lua.DoString("""
            function QuitCurrentTool(meta) quits=(quits or 0)+1; quitMeta=meta end
            function pixelVisionOS:ShowSaveModal(t,m,w,accept,decline,cancel) prompt={accept,decline,cancel} end
            local meta={overrideLastPath='/Workspace/Demo/Builds/Build1/'}
            tool.invalid = action~='clean'
            tool:OnQuit(meta)
            if action=='clean' then
                assert(prompt==nil and quits==1 and quitMeta==meta)
                return
            end
            assert(prompt~=nil and quits==nil, 'unsaved Info edits must prompt before leaving')
            if action=='save' then
                local saved=false; tool.OnSave=function() saved=true end
                prompt[1](target); assert(saved and quits==1 and quitMeta==meta)
            elseif action=='discard' then
                prompt[2](target); assert(quits==1 and quitMeta==meta)
            else
                prompt[3](target); assert(quits==nil and closed==1)
            end
            """);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenPathShowsTheBuildFolderInWorkspaceExplorer(bool insideExplorer)
    {
        var lua = Load("InfoTool", "", "pixel-vision-os-v2");
        lua.Globals["insideExplorer"] = insideExplorer;
        lua.DoString("""
            function NewWorkspacePath(p)
                local isFile = p:sub(-1) ~= '/'
                return {Path=p, IsFile=isFile,
                    ParentPath={Path=p:match('^(.*/)[^/]+/?$'), IsFile=false}}
            end
            function QuitCurrentTool(meta, tool) quitMeta=meta; quitTool=tool end
            if insideExplorer then
                workspaceTool={OpenWindow=function(self,p) opened=p.Path end}
            end
            assert(PixelVisionOS:OpenPath(nil)==false and quitMeta==nil and opened==nil)
            assert(PixelVisionOS:OpenPath('/Workspace/Demo/Builds/Build1/Demo.pv8')==true)
            if insideExplorer then
                assert(opened=='/Workspace/Demo/Builds/Build1/' and quitMeta==nil)
            else
                assert(opened==nil and quitTool==nil)
                assert(quitMeta.overrideLastPath=='/Workspace/Demo/Builds/Build1/')
            end
            """);
    }

    private static Script Export() => Load("InfoTool", """
        PixelVisionOS={}; pixelVisionOS=PixelVisionOS; closed=0
        target={onParentClose=function() closed=closed+1 end}
        src={Path='/Workspace/Demo/', EntityName='Demo',
            AppendDirectory=function(n) return {Path='/Workspace/Demo/'..n..'/'} end,
            AppendFile=function(n) return {Path='/Workspace/Demo/'..n} end}
        function PathExists(p) return p.Path~='/Workspace/Demo/data.json' end
        function ReadJson(p) return nil end -- absent metadata is tolerated
        function GetEntities(p) return {} end
        function SharedLibPaths() return {} end
        function CreateDisk(n,files,dest,max)
            queuedName=n; queuedMax=max; assert(dest.Path=='/Workspace/Demo/Builds/')
            return {success=true,status='started',path='/Workspace/Demo/Builds/Demo.pv8'}
        end
        ProgressModal={Init=function() return {UpdateMessage=function(self,m,p) progress=p end} end}
        function PixelVisionOS:OpenModal(m) end
        function PixelVisionOS:CloseModal() closed=closed+1 end
        function PixelVisionOS:RegisterUI(data,name,owner) assert(owner==self); registered=name end
        function PixelVisionOS:RemoveUI(name) removed=name end
        function PixelVisionOS:ShowMessageModal(t,m,w,b) title=t; message=m; buttons=b end
        function PixelVisionOS:OpenPath(p,q) opened=p; openedQuit=q end
        function ReadExportPercent() return percent end
        function ReadExportMessage() return {success=completedSuccessfully,status=completedSuccessfully and 'completed' or 'failed', message='zip failed',ZipExporter_success=completedSuccessfully} end
        """, "pixel-vision-os-export-game-v1");
}

internal static class ChipInfoFixtureExtensions
{
    internal static Script WithInfoFixture(this Script lua)
    {
        lua.DoString("""
            tool=setmetatable({rootDirectory='/Workspace/Demo/',toolTitle='Demo/info.json',invalid=true,
                filePaths={{name='first',selected=true},{name='second',selected=false}},fileListOffset=3,
                buildFlagLabels={'buildWin','buildMac'},buildFlagCheckboxes={{selected=true},{enabled=false,selected=false}},
                nameInputData={text='Unsaved'},inputAreaData={text='Unsaved'}}, {__index=InfoTool})
            function tool:DrawFileList(offset) redraw=offset end
            """);
        return lua;
    }
}
