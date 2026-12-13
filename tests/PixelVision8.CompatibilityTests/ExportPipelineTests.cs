using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using MoonSharp.Interpreter;
using PixelVision8.Editor;
using PixelVision8.Player;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

// The export/save pipeline: song WAVs, the session-long export service, Export All Songs,
// game builds and .pv8 disks. Real exporters, services, workspace and shipped Lua; only the
// runner window and OS UI are replaced. Shares the non-parallel collection because some tests
// swap MoonSharp's process-wide script loader exactly like DesktopRunner does.
[Collection("PixelVisionOS scripts")]
public sealed class ExportPipelineTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PixelVisionOS");
    private static readonly DateTime Stamp = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // 120 BPM: 32 notes of 15/120 s = 4 s, written as 8-bit mono at 22050 Hz.
    private const int SongBytes = 88200;
    private const int NoteBytes = 5512 / 2;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pv8-export-" + Guid.NewGuid().ToString("N"));

    public ExportPipelineTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, true);
    }

    // ---- Song export -------------------------------------------------------------------

    [Fact]
    public void SongExportWritesTheMixedSongNotADefaultBlip()
    {
        var (music, sound) = Chips();
        // A short (~73 ms) sfxr blip as the track's instrument, shorter than one note.
        sound.UpdateSound(0, SoundData.DEFAULT_SOUND_PARAM);
        var pattern = music.trackerDataCollection[0];
        pattern.speedInBPM = 120;
        pattern.tracks[0].notes[0] = 60;
        pattern.tracks[0].notes[16] = 60;

        var wav = RenderSong(music, sound, 0);

        Assert.Equal(SongBytes, DataSize(wav));
        Assert.Equal(44 + SongBytes, wav.Length);
        // Sound where each note starts and silence (128) between them.
        Assert.Contains(wav.Skip(44).Take(NoteBytes), b => b != 128);
        Assert.Contains(wav.Skip(44 + 16 * NoteBytes).Take(NoteBytes), b => b != 128);
        Assert.All(wav.Skip(44 + 4 * NoteBytes).Take(8 * NoteBytes), b => Assert.Equal(128, b));
    }

    [Fact]
    public void SongMixdownClipsNegativePeaksInsteadOfWrapping()
    {
        var (music, sound) = Chips();
        var exporter = new SongExporter("/song.wav", music, sound, new[] { 0 });

        var low = exporter.MixdownAudioClips(Track(-0.9f), Track(-0.9f));
        var high = exporter.MixdownAudioClips(Track(0.9f), Track(0.9f));

        Assert.All(low.data, v => Assert.Equal(-1f, v));
        Assert.All(high.data, v => Assert.Equal(1f, v));
    }

    // ---- Stale export jobs -------------------------------------------------------------

    [Fact]
    public async Task SongExportDoesNotWriteThePreviousExportAgain()
    {
        using var workspace = new WorkspaceServicePlus(new(WorkspacePath.Parse("/Workspace/"), new PhysicalFileSystem(_root)));
        var service = Services(workspace);
        var game = Game(workspace, ("info.json", "{}"));

        // Export A: a build of the game, which the user then deletes.
        var build = game.AppendDirectory("Builds").AppendFile("Demo.pv8");
        service.Clear();
        service.AddExporter(new ZipExporter(build.Path, new WorkspaceFileLoadHelper(workspace),
            new() { [game.AppendFile("info.json")] = WorkspacePath.Parse("/info.json") }));
        service.StartExport(useSteps: false);
        Assert.True(workspace.Exists(build));
        workspace.Delete(build);

        // Export B: a song.
        var (music, sound) = Chips();
        workspace.ExportSong(game.Path, music, sound, 0);
        await Finish(service);

        Assert.Equal("completed", service.ReadExportMessage()["status"]);
        Assert.Single(Directory.GetFiles(Path.Combine(_root, "Demo", "Wavs", "Songs"), "*.wav"));
        Assert.False(workspace.Exists(build), "the song export wrote the deleted build from the previous export again");
    }

    [Fact]
    public async Task WorkspaceFileActionDoesNotRecreateADeletedBuild()
    {
        var (runner, workspace) = NewRunner();
        var lua = new LuaService(runner);
        var service = runner.ExportService;
        var game = Game(workspace, ("info.json", "{}"), ("code.lua", "function Init() end"));

        // Export A: build the game through the real Lua API.
        var started = lua.CreateDisk("Demo", Files(game, "code.lua", "info.json"), game.AppendDirectory("Builds"), 512);
        Assert.Equal(true, started["success"]);
        await Finish(service);
        Assert.Equal("completed", service.ReadExportMessage()["status"]);
        var build = WorkspacePath.Parse((string)started["path"]);
        Assert.True(workspace.Exists(build));

        // Export B: Workspace Explorer throws the build in the trash with its real background script.
        var trash = WorkspacePath.Parse("/Workspace/Trash/");
        workspace.CreateDirectoryRecursive(trash);
        var loader = Script.DefaultOptions.ScriptLoader;
        Script.DefaultOptions.ScriptLoader = new ScriptLoaderUtil(workspace); // as DesktopRunner.CreateLoadService
        try
        {
            Assert.True(lua.RunBackgroundScript("code-process-file-actions.lua",
                new[] { build.ParentPath.Path, trash.Path, "move", "True", build.Path }));
            await Finish(service);
        }
        finally
        {
            Script.DefaultOptions.ScriptLoader = loader;
        }

        Assert.Equal("completed", service.ReadExportMessage()["status"]);
        Assert.True(workspace.Exists(trash.AppendFile(build.EntityName)), "the build was not moved to the trash");
        Assert.False(workspace.Exists(build), "the file action wrote the previous build export again");
    }

    // ---- Export All Songs --------------------------------------------------------------

    // Driven through the real Pixel Vision OS frame loop (RegisterUI/RemoveUI/Update and the modal
    // lib), which stops calling registered updates while a modal is open unless they opt out.
    [Fact]
    public void ExportAllSongsExportsEverySongOneAtATimeAndCanRunAgain()
    {
        var lua = LoadTool("MusicTool", """
            MusicTool={}; Keys={Enter=13, Escape=27}
            prints=0; print=function() prints=prints+1 end
            exported={}; exporting=0; inits=0; opened=0; closed=0
            -- Engine and UI-construction boundaries only.
            function SaveTilemapCache() end
            function RestoreTilemapCache() end
            editorUI={timeDelta=0.25}
            function editorUI:Update() end
            function editorUI:ClearFocus() end
            function editorUI:Enable() end
            function editorUI:Invalidate() end
            local function fakeModal(m, b)
                m.buttons=b
                m.Open=function(s) opened=opened+1 end
                m.Close=function(s) closed=closed+1 end
                m.Update=function() end
                m.Configure=function(s,t,msg,w,bb) s.buttons=bb end
                return m
            end
            MessageModal={Init=function(self,t,m,w,b) return fakeModal({kind='message'}, b) end}
            ProgressModal={Init=function(self)
                inits=inits+1
                return fakeModal({kind='progress', UpdateMessage=function(s,m,p) percent=p; message=m end})
            end}
            function IsExporting() return exporting>0 end
            gameEditor={}
            function gameEditor:TotalSongs() return 3 end
            function gameEditor:ExportSong(path,id)
                -- The engine refused (and threw into Lua) while a song was still rendering.
                if exporting>0 then error('An export is already in progress.') end
                table.insert(exported,id); exporting=3
                return {success=true, status='started'}
            end
            function NewWorkspacePath(p)
                return {Path=p, AppendDirectory=function(n) return NewWorkspacePath(p..n..'/') end}
            end
            """, "/PixelVisionOS/Libs/pixel-vision-os-v2.lua", "/PixelVisionOS/Libs/pixel-vision-os-modal-v2.lua",
            "code-export-song");

        Run(lua, """
            pixelVisionOS=setmetatable({editorUI=editorUI, uiComponents={}, uiTotal=0, titleBar={}}, PixelVisionOS)
            function pixelVisionOS:UpdateTitleBar() end
            function pixelVisionOS:UpdateMessageBar() end
            local removeUI=PixelVisionOS.RemoveUI
            function pixelVisionOS:RemoveUI(name)
                if name=='UpdateExportLoop' and self.uiTotal>0 then
                    assert(exporting==0, 'the progress closed before the last song finished')
                end
                removeUI(self, name)
            end
            tool=setmetatable({rootDirectory='/Workspace/Demo/', rootPath='/Workspace/',
                songIDStepper={inputField={max=2}}}, {__index=MusicTool})
            function run()
                tool:OnExportAllSongs()
                local confirm=pixelVisionOS.activeModal
                assert(confirm and confirm.kind=='message', 'no confirmation dialog')
                -- Press Yes the way the message modal does.
                confirm.buttons[1].action(confirm)
                for frame=1,200 do
                    pixelVisionOS:Update(editorUI.timeDelta)
                    if exporting>0 then exporting=exporting-1 end
                    if pixelVisionOS.uiTotal==0 and not pixelVisionOS:IsModalActive() then break end
                end
                assert(pixelVisionOS.uiTotal==0, 'the export loop never finished; exported songs '..
                    table.concat(exported,',')..', progress says: '..tostring(message))
                assert(pixelVisionOS.activeModal==nil and not pixelVisionOS:IsModalActive(),
                    'the progress window was left open')
            end
            run()
            assert(#exported==3, 'exported songs '..table.concat(exported,','))
            assert(exported[1]==0 and exported[2]==1 and exported[3]==2)
            assert(inits==1 and percent==1)
            -- Confirmation + progress each opened and closed once.
            assert(opened==2 and closed==2, 'opened '..opened..', closed '..closed)
            assert(prints==0, 'printed '..prints..' lines')
            exported={}
            run()
            assert(#exported==3)
            assert(inits==2 and opened==4 and closed==4, 'the second Export All showed no progress window')
            """);
    }

    [Fact]
    public async Task ExportingASongWhileAnotherRendersReturnsInsteadOfThrowing()
    {
        var gate = new GatedFileSystem();
        using var workspace = new WorkspaceServicePlus(new(WorkspacePath.Parse("/Workspace/"), gate));
        var service = Services(workspace);
        workspace.CreateDirectoryRecursive(WorkspacePath.Parse("/Workspace/Demo/Wavs/Songs/"));
        var (music, sound) = Chips();

        workspace.ExportSong("/Workspace/Demo/", music, sound, 0);
        Exception? error;
        try
        {
            await gate.WriteStarted.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
            Assert.True(service.IsExporting());
            error = Record.Exception(() => workspace.ExportSong("/Workspace/Demo/", music, sound, 1));
        }
        finally
        {
            gate.AllowWrite.Set();
        }

        await Finish(service);
        Assert.Null(error);
        Assert.Equal("completed", service.ReadExportMessage()["status"]);
        Assert.Single(gate.GetEntities(WorkspacePath.Parse("/Demo/Wavs/Songs/")));
    }

    // ---- Game builds -------------------------------------------------------------------

    [Fact]
    public async Task BuildsAreCompressed()
    {
        var (runner, workspace) = NewRunner();
        var lua = new LuaService(runner);
        var game = Game(workspace, ("info.json", "{}"), ("code.lua", new string('a', 200_000)));

        var started = lua.CreateDisk("Demo", Files(game, "code.lua", "info.json"), game.AppendDirectory("Builds"), 512);
        await Finish(runner.ExportService);

        Assert.Equal("completed", runner.ExportService.ReadExportMessage()["status"]);
        var bytes = new WorkspaceFileLoadHelper(workspace).ReadAllBytes((string)started["path"]);
        Assert.True(bytes.Length < 20_000, $"200 KB of repeated text built to a {bytes.Length}-byte disk");
        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.Equal(200_000, zip.GetEntry("code.lua")!.Length);
    }

    [Fact]
    public async Task BuildsLargerThanTheGamesMaxSizeFail()
    {
        var (runner, workspace) = NewRunner();
        var lua = new LuaService(runner);
        var game = Game(workspace, ("info.json", "{}"));
        var noise = new byte[64 * 1024];
        new Random(8).NextBytes(noise);
        File.WriteAllBytes(Path.Combine(_root, "Workspace", "Demo", "sprites.png"), noise);

        var started = lua.CreateDisk("Demo", Files(game, "sprites.png", "info.json"), game.AppendDirectory("Builds"), 16);
        await Finish(runner.ExportService);

        var result = runner.ExportService.ReadExportMessage();
        Assert.Equal("failed", result["status"]);
        Assert.Contains("too big", Assert.IsType<string>(result["message"]));
        Assert.False(workspace.Exists(WorkspacePath.Parse((string)started["path"])));
    }

    [Fact]
    public void BuildCompleteMessageNamesTheBuildWhenTheDiskExporterReportsNoMessage()
    {
        var lua = LoadTool("InfoTool", """
            PixelVisionOS={}; pixelVisionOS=PixelVisionOS; Keys={Enter=13, Escape=27}
            function PixelVisionOS:CloseModal() end
            function PixelVisionOS:RemoveUI() end
            function PixelVisionOS:ShowMessageModal(t,m,w,b) title=t; message=m; buttons=b end
            function ReadExportPercent() return 100 end
            -- What BaseExportService reports for a finished DiskExporter build.
            function ReadExportMessage()
                return {status='completed', success=true, message='Export completed.',
                    DiskExporter_success=true, DiskExporter_message='',
                    DiskExporter_path='/Workspace/Demo/Builds/Build/Demo.pv8'}
            end
            """, "pixel-vision-os-export-game-v1");
        Run(lua, """
            PixelVisionOS.buildingDisk=true; PixelVisionOS.progressModal={}
            PixelVisionOS.exportDiskPath='/Workspace/Demo/Builds/Build/Demo.pv8'
            PixelVisionOS:UpdateDiskExport()
            assert(title=='Build Complete', title)
            assert(string.find(message,'/Workspace/Demo/Builds/Build/Demo.pv8',1,true),
                'Build Complete message was "'..tostring(message)..'"')
            """);
    }

    // ---- Disks -------------------------------------------------------------------------

    [Fact]
    public void BootingADiskDoesNotRewriteUnchangedDisks()
    {
        var first = MakeDisk("First");
        var second = MakeDisk("Second");
        var original = File.ReadAllBytes(first);
        using var workspace = DiskWorkspace();
        Assert.Equal("First", workspace.MountDisk(first));
        Assert.Equal("Second", workspace.MountDisk(second));

        Assert.Equal("/Disks/Second/", workspace.AutoRunGameFromDisk("Second"));

        Assert.Equal(2, workspace.TotalDisks);
        Assert.Equal(Stamp, File.GetLastWriteTimeUtc(first));
        Assert.Equal(Stamp, File.GetLastWriteTimeUtc(second));
        Assert.Equal(original, File.ReadAllBytes(first));
        Assert.Empty(Directory.GetFiles(_root, "*.bak"));
    }

    [Fact]
    public void ChangedDiskIsSavedOnEjectDespiteALeftoverBackup()
    {
        var disk = MakeDisk("Game");
        File.WriteAllText(disk + ".bak", "left behind by a crash");
        using var workspace = DiskWorkspace();
        workspace.MountDisk(disk);
        workspace.SaveTextToFile(WorkspacePath.Parse("/Disks/Game/notes.txt"), "edited", true);

        workspace.EjectAll();

        Assert.Equal(0, workspace.TotalDisks);
        using var zip = ZipFile.OpenRead(disk);
        Assert.NotNull(zip.GetEntry("info.json"));
        using var notes = new StreamReader(zip.GetEntry("notes.txt")!.Open());
        Assert.Equal("edited", notes.ReadToEnd());
    }

    [Fact]
    public void ALockedDiskDoesNotBlockEjectOrLoseItsFile()
    {
        var disk = MakeDisk("Locked");
        var original = File.ReadAllBytes(disk);
        using var workspace = DiskWorkspace();
        workspace.MountDisk(disk);
        workspace.SaveTextToFile(WorkspacePath.Parse("/Disks/Locked/notes.txt"), "edited", true);

        Exception? error;
        using (new FileStream(disk, FileMode.Open, FileAccess.Read, FileShare.Read))
            error = Record.Exception(workspace.EjectAll);

        Assert.Null(error);
        Assert.Equal(0, workspace.TotalDisks);
        // Windows refuses to replace a file another process has open; the original must survive.
        if (OperatingSystem.IsWindows()) Assert.Equal(original, File.ReadAllBytes(disk));
        using var zip = ZipFile.OpenRead(disk);
        Assert.NotNull(zip.GetEntry("info.json"));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    // ---- Helpers -----------------------------------------------------------------------

    private static (MusicChip Music, SoundChip Sound) Chips()
    {
        var engine = new PixelVision(new[] { typeof(SoundChip).FullName!, typeof(MusicChip).FullName! });
        return (engine.MusicChip, engine.SoundChip);
    }

    private static SoundChannel Track(float value)
    {
        var channel = new SoundChannel(4, 1, 44100);
        channel.SetData(new[] { value, value, value, value });
        return channel;
    }

    private static byte[] RenderSong(MusicChip music, SoundChip sound, params int[] patterns)
    {
        var exporter = new SongExporter("/song.wav", music, sound, patterns);
        exporter.CalculateSteps();
        while (!exporter.Completed) exporter.NextStep();
        return exporter.Bytes;
    }

    private static int DataSize(byte[] wav)
    {
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));
        return BitConverter.ToInt32(wav, 40);
    }

    private static GameDataExportService Services(WorkspaceService workspace)
    {
        var manager = new ServiceManager();
        var service = new GameDataExportService();
        manager.AddService(typeof(WorkspaceService).FullName!, workspace);
        manager.AddService(typeof(GameDataExportService).FullName!, service);
        return service;
    }

    private static async Task Finish(BaseExportService service)
    {
        var end = DateTime.UtcNow + Wait;
        while (service.IsExporting() && DateTime.UtcNow < end)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.False(service.IsExporting(), "the export did not finish");
    }

    private static WorkspacePath Game(WorkspaceService workspace, params (string Name, string Text)[] files)
    {
        var game = WorkspacePath.Parse("/Workspace/Demo/");
        workspace.CreateDirectoryRecursive(game);
        foreach (var (name, text) in files) workspace.SaveTextToFile(game.AppendFile(name), text, true);
        return game;
    }

    private static Dictionary<WorkspacePath, WorkspacePath> Files(WorkspacePath game, params string[] names) =>
        names.ToDictionary(game.AppendFile, name => WorkspacePath.Parse("/" + name));

    private string MakeDisk(string name)
    {
        var path = Path.Combine(_root, name + ".pv8");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (entry, text) in new[] { ("info.json", "{}"), ("data.json", "{}"), ("code.lua", "function Init() end") })
                using (var writer = new StreamWriter(zip.CreateEntry(entry).Open()))
                    writer.Write(text);
        }
        File.SetLastWriteTimeUtc(path, Stamp);
        return path;
    }

    private static WorkspaceServicePlus DiskWorkspace() =>
        new(new(WorkspacePath.Parse("/Tmp/"), new MemoryFileSystem())) { MaxDisks = 2 };

    private static Script LoadTool(string tool, string setup, params string[] files)
    {
        using var workspace = new WorkspaceService(new(WorkspacePath.Parse("/Game/"),
            new PhysicalFileSystem(Path.Combine(Fixtures, "Tools", tool))));
        workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(Fixtures)));
        workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
        var loader = new ScriptLoaderUtil(workspace);
        var lua = new Script(CoreModules.Preset_SoftSandbox);
        lua.DoString("function LoadScript(_) end");
        Run(lua, setup);
        foreach (var name in new[] { "pixel-vision-ui-utils-v2" }.Concat(files))
        {
            var file = loader.ResolveFileName(name, null);
            var source = Assert.IsType<string>(loader.LoadFile(file, null));
            Assert.False(string.IsNullOrEmpty(source), $"Could not load {file}");
            lua.DoString(source, null, file);
        }
        return lua;
    }

    private static void Run(Script lua, string source)
    {
        try { lua.DoString(source); }
        catch (InterpreterException error) { throw new Xunit.Sdk.XunitException(error.DecoratedMessage ?? error.Message); }
    }

    private (ExportRunner Runner, WorkspaceServicePlus Workspace) NewRunner()
    {
        var physical = Path.Combine(_root, "Workspace");
        Directory.CreateDirectory(physical);
        var workspace = new WorkspaceServicePlus(new(WorkspacePath.Parse("/Workspace/"), new PhysicalFileSystem(physical)));
        workspace.AddMount(new(WorkspacePath.Parse("/Game/"), new PhysicalFileSystem(Path.Combine(Fixtures, "Tools", "WorkspaceTool"))));
        workspace.AddMount(new(WorkspacePath.Parse("/PixelVisionOS/"), new PhysicalFileSystem(Fixtures)));
        workspace.osLibPath = WorkspacePath.Parse("/PixelVisionOS/Libs/");
        var runner = (ExportRunner)RuntimeHelpers.GetUninitializedObject(typeof(ExportRunner));
        runner.Init(workspace);
        return (runner, workspace);
    }

    // Only what LuaService and the export service read from the runner; no window, no debugger port.
    private sealed class ExportRunner : DesktopRunner
    {
        private ExportRunner() : base("") { }

        public void Init(WorkspaceServicePlus workspace)
        {
            workspaceService = workspace;
            workspaceServicePlus = workspace;
            bios = new BiosService();
            systemName = "PixelVision8";
            SystemVersion = "2.0.0";
            ExportService = new GameDataExportService();
            var manager = new ServiceManager();
            typeof(DesktopRunner).GetField("<ServiceManager>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(this, manager);
            manager.AddService(typeof(WorkspaceService).FullName!, workspace);
            manager.AddService(typeof(GameDataExportService).FullName!, ExportService);
        }
    }

    private sealed class GatedFileSystem : IFileSystem
    {
        private readonly MemoryFileSystem storage = new();
        public readonly TaskCompletionSource WriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim AllowWrite = new(false);

        public Stream CreateFile(WorkspacePath path)
        {
            if (path.Path.EndsWith(".wav"))
            {
                WriteStarted.TrySetResult();
                if (!AllowWrite.Wait(Wait)) throw new IOException("Test did not release the destination write.");
            }
            return storage.CreateFile(path);
        }

        public ICollection<WorkspacePath> GetEntities(WorkspacePath path) => storage.GetEntities(path);
        public bool Exists(WorkspacePath path) => storage.Exists(path);
        public Stream OpenFile(WorkspacePath path, FileAccess access) => storage.OpenFile(path, access);
        public void CreateDirectory(WorkspacePath path) => storage.CreateDirectory(path);
        public void Delete(WorkspacePath path) => storage.Delete(path);
        public void Dispose() => AllowWrite.Dispose();
    }
}
