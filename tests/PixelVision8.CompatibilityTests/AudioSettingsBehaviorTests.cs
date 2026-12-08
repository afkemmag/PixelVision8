using MoonSharp.Interpreter;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// Real tool handlers, real PV8 dialect preprocessing, mocked boundary services.
// No window, SDL polling, audio device, or GUI simulation is involved.
[Collection("PixelVisionOS scripts")]
public class AudioSettingsBehaviorTests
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
        lua.DoString("function LoadScript(_) end; Keys={Enter=13,Escape=27}; Buttons={}; SaveFlags={System=1,Sounds=2,Music=3}");
        lua.DoString(setup);
        foreach (var name in new[] { "pixel-vision-ui-utils-v2" }.Concat(files))
        {
            var file = loader.ResolveFileName(name, null);
            lua.DoString(Assert.IsType<string>(loader.LoadFile(file, null)), null, file);
        }
        return lua;
    }

    [Fact]
    public void SfxNewMenuUsesTheInstanceAndBracketsTheSelectedSoundInUndo()
    {
        var lua = Load("SFXTool", "SFXTool={}", "code-drop-down-menu");
        lua.DoString("""
            local events={}
            pixelVisionOS={}
            function pixelVisionOS:CreateTitleBarMenu(m) menu=m end
            function pixelVisionOS:BeginUndo(owner) assert(owner==tool); table.insert(events,'begin') end
            function pixelVisionOS:EndUndo(owner) assert(owner==tool); table.insert(events,'end') end
            function NewWorkspacePath(p) assert(p=='/Workspace/Demo/'); return {AppendFile=function(n) return n end} end
            function PathExists(p) return false end
            gameEditor={NewSound=function(self,id) assert(id==7); table.insert(events,'new') end}
            tool=setmetatable({rootDirectory='/Workspace/Demo/'},{__index=SFXTool})
            function tool:CurrentSoundID() return 7 end
            function tool:LoadSound(id) assert(id==7); table.insert(events,'load') end
            function tool:InvalidateData() self.invalid=true; table.insert(events,'invalidate') end
            tool:CreateDropDownMenu()
            assert(menu[3].name=='New')
            menu[3].action()
            assert(table.concat(events,',')=='begin,new,end,load,invalidate' and tool.invalid)
            """);
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("save")]
    [InlineData("discard")]
    [InlineData("cancel")]
    public void MusicRunUsesRootDirectoryStringAndHonorsSaveDecision(string decision)
    {
        var lua = Load("MusicTool", "MusicTool={}", "code-drop-down-menu");
        lua.Globals["decision"] = decision;
        lua.DoString("""
            local events={}; closed=false
            pixelVisionOS={ShowSaveModal=function(self,t,m,w,yes,no,cancel) accept=yes; decline=no; abort=cancel end}
            function NewWorkspacePath(path) assert(type(path)=='string'); return {Path=path} end
            function LoadGame(path) assert(type(path)=='string' and path=='/Workspace/Demo/'); table.insert(events,'load') end
            tool=setmetatable({rootDirectory='/Workspace/Demo/',invalid=decision~='clean'}, {__index=MusicTool})
            function tool:OnSave() table.insert(events,'save') end
            tool:OnRunGame()
            if decision=='clean' then assert(accept==nil)
            else
                assert(#events==0)
                local target={onParentClose=function() closed=true end}
                if decision=='save' then accept(target)
                elseif decision=='discard' then decline(target)
                else abort(target) end
            end
            if decision=='save' then assert(table.concat(events,',')=='save,load')
            elseif decision=='cancel' then assert(#events==0 and closed)
            else assert(table.concat(events,',')=='load') end
            """);
    }

    [Fact]
    public void MusicShutdownPersistsInstanceBeatAndGeneratorTrackState()
    {
        var lua = Load("MusicTool", "", "code-music-tool");
        lua.DoString("""
            saved={}; currentBeat=999 -- poison the old accidental global
            function WriteSaveData(k,v) saved[k]=v end
            function SessionID() return 'session-1' end
            gameEditor={pcgDensity=2,pcgFunk=3,pcgLayering=4,scale=5,pcgMinTempo=60,pcgMaxTempo=140}
            function gameEditor:ConfigTrackSFX(i) assert(i==0); return 7 end
            function gameEditor:ConfigTrackInstrument(i) assert(i==0); return 2 end
            function gameEditor:ConfigTrackOctaveRange(i) assert(i==0); return {x=1,y=6} end
            tool=setmetatable({rootDirectory='/Workspace/Demo/',currentSongID=2,currentTrack=3,currentBeat=11,
                currentSelectedSong=5,songSliderData={value=6},totalTracks=1},{__index=MusicTool})
            tool:Shutdown()
            assert(saved.sessionID=='session-1' and saved['self.rootDirectory']==tool.rootDirectory)
            assert(saved.state=='2,3,11,4,6')
            assert(saved.configDensity=='2' and saved.configFunk=='3' and saved.configLayering=='4')
            assert(saved.configScale=='5' and saved.configSpeedMin=='60' and saved.configSpeedMax=='140')
            assert(saved.configTrack0=='7,2,1,6')
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GeneratorResetUsesInstanceModalAndClosesConfirmation(bool accept)
    {
        var lua = Load("MusicTool", "MusicTool={}", "code-export-song");
        lua.Globals["accept"] = accept;
        lua.DoString("""
            gameEditor={pcgDensity=99,pcgFunk=98,pcgLayering=97,pcgMinTempo=1,pcgMaxTempo=2,scale=9}
            pixelVisionOS={ShowMessageModal=function(self,t,m,w,b) buttons=b end}
            tool=setmetatable({configModal={OnResetConfig=function(self) refreshed=true end}}, {__index=MusicTool})
            tool:OnResetConfig()
            assert(gameEditor.pcgDensity==99 and refreshed==nil)
            buttons[accept and 1 or 2].action({onParentClose=function() closed=true end})
            assert(closed)
            if accept then
                assert(gameEditor.pcgDensity==5 and gameEditor.pcgFunk==5 and gameEditor.pcgLayering==5)
                assert(gameEditor.pcgMinTempo==50 and gameEditor.pcgMaxTempo==120 and gameEditor.scale==1)
                assert(refreshed and tool.disablePreview==true and disablePreview==nil)
            else assert(gameEditor.pcgDensity==99 and refreshed==nil and tool.disablePreview==nil) end
            """);
    }

    [Fact]
    public void ControllerResetWritesEveryDefaultKeyAndInvalidatesCachedFields()
    {
        var lua = Load("SettingsTool", "SettingsTool={}", "code-key-code-map", "code-controller-panel");
        lua.DoString("""
            bios={Unrelated='keep'}; writes=0
            function WriteBiosData(k,v) assert(type(v)=='string'); bios[k]=v; writes=writes+1 end
            tool=setmetatable({usedKeysInvalid=false,invalidInputFields=false},{__index=SettingsTool})
            tool:ResetControllers()
            -- Independent expected runner defaults, not a comparison to the table under test.
            local names={'Up','Down','Left','Right','Select','Start','A','B'}
            local p1={38,40,37,39,65,83,88,67}; local p2={73,75,74,76,186,188,13,161}
            for i,n in ipairs(names) do
                assert(bios['Player1'..n..'Key']==tostring(p1[i]))
                assert(bios['Player2'..n..'Key']==tostring(p2[i]))
            end
            assert(writes==16 and bios.Unrelated=='keep' and tool.usedKeysInvalid and tool.invalidInputFields)
            """);
    }

    [Fact]
    public void SettingsDisplayCallbacksUseRunnerBiosKeysAndStringValues()
    {
        var lua = Load("SettingsTool", "SettingsTool={}", "code-display-panel", "code-monitor-panel");
        lua.DoString("""
            bios={}; pixelVisionOS={}; editorUI={}; scale=2; volume=100; crop=true; full=false; crt=false
            function WriteBiosData(k,v) assert(type(v)=='string'); bios[k]=v end
            function Scale(v) if v~=nil then assert(type(v)=='number'); scale=v end; return scale end
            function Volume(v) if v~=nil then volume=v end; return volume end
            function CropScreen(v) if v~=nil then crop=v end; return crop end
            function Fullscreen(v) if v~=nil then full=v end; return full end
            function EnableCRT(v) if v~=nil then crt=v end; return crt end
            function pixelVisionOS:CreateInputField(r,v,...) return {text=tostring(v)} end
            function pixelVisionOS:RegisterUI(...) end
            function pixelVisionOS:DisplayMessage(m) message=m end
            function editorUI:CreateToggleButton(...) return {} end
            function editorUI:ToggleButton(f,v,notify) f.selected=v; if notify~=false and f.onAction then f.onAction(v) end end
            function editorUI:Enable(f,v) f.enabled=v end
            tool=setmetatable({}, {__index=SettingsTool})
            tool:CreateDisplayPanel()
            tool.scaleInputData.onAction(3)
            assert(scale==3 and bios.Scale=='3')
            tool.cropCheckBoxData.onAction(true)
            assert(crop and bios.CropScreen=='True')
            tool.fullScreenCheckBoxData.onAction(true)
            assert(full and bios.FullScreen=='True' and not tool.scaleInputData.enabled and not tool.cropCheckBoxData.enabled)
            tool.fullScreenCheckBoxData.onAction(false)
            assert(not full and bios.FullScreen=='False' and tool.scaleInputData.enabled and tool.cropCheckBoxData.enabled)
            tool.crtToggleButton.onAction(true)
            assert(crt and bios.CRT=='True')
            tool:OnVolumeChange(0.375)
            assert(volume==38 and bios.Volume=='38' and tool.playSound and string.find(message,'038',1,true))
            """);
    }

    [Fact]
    public void SettingsValidationUsesInstanceToolTitle()
    {
        var lua = Load("SettingsTool", "", "code-settings-tool");
        lua.DoString("""
            titles={}; pixelVisionOS={ChangeTitle=function(self,t,icon) assert(icon=='toolbaricontool'); table.insert(titles,t) end}
            tool=setmetatable({toolName='System Settings',invalid=false}, {__index=SettingsTool})
            tool:InvalidateData(); tool:InvalidateData()
            assert(tool.invalid and #titles==1 and titles[1]=='System Settings*')
            tool:ResetDataValidation(); tool:ResetDataValidation()
            assert(not tool.invalid and #titles==2 and titles[2]=='System Settings')
            """);
    }
}
