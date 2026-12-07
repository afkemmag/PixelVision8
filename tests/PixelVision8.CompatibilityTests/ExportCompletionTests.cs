using PixelVision8.Editor;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using SharpFileSystem.FileSystems;
using Xunit;

namespace PixelVision8.CompatibilityTests;

public class ExportCompletionTests
{
    private static readonly WorkspacePath Source = WorkspacePath.Parse("/Source/info.json");
    private static readonly WorkspacePath Output = WorkspacePath.Parse("/Output/sample.pv8");
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task ABackgroundZipIsNotCompleteUntilTheDestinationIsWritten()
    {
        var output = new GatedDestination();
        using var workspace = CreateWorkspace(output);
        var service = ConfigureService(workspace);
        using var zip = CreateZip(workspace, Source);
        service.AddExporter(zip);
        service.StartExport();
        try
        {
            await output.WriteStarted.Task.WaitAsync(Wait, TestContext.Current.CancellationToken);
            Assert.True(service.IsExporting());
            Assert.Equal("started", service.ReadExportMessage()["status"]);
            Assert.InRange(service.ReadExportPercent(), 0, 99);
            Assert.False(workspace.Exists(Output));
            Assert.Throws<InvalidOperationException>(service.Clear);
        }
        finally
        {
            output.AllowWrite.Set();
            var end = DateTime.UtcNow + Wait;
            while (service.IsExporting() && DateTime.UtcNow < end)
                await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.False(service.IsExporting());
        var result = service.ReadExportMessage();
        Assert.Equal("completed", result["status"]);
        Assert.Equal(true, result["success"]);
        Assert.Equal(true, result["ZipExporter_success"]);
        Assert.Equal(100, service.ReadExportPercent());
        using var imported = ZipFileSystem.Open(workspace.OpenFile(Output, FileAccess.Read), "sample.pv8");
        using var entry = new StreamReader(imported.OpenFile(WorkspacePath.Parse("/info.json"), FileAccess.Read));
        Assert.Equal("{}", entry.ReadToEnd());
    }

    [Fact]
    public void ReadOnlyDestinationReportsFinalFailureAndPreservesExistingFile()
    {
        var storage = new MemoryFileSystem();
        var previous = new byte[] { 4, 2 };
        using (var file = storage.CreateFile(WorkspacePath.Parse("/sample.pv8"))) file.Write(previous);
        using var workspace = CreateWorkspace(new ReadOnlyFileSystem(storage));
        var service = ConfigureService(workspace);
        using var zip = CreateZip(workspace, Source);
        service.AddExporter(zip);
        service.StartExport(useSteps: false);

        var result = service.ReadExportMessage();
        Assert.Equal("failed", result["status"]);
        Assert.Equal(false, result["success"]);
        Assert.Equal(false, result["ZipExporter_success"]);
        Assert.Contains("read-only", Assert.IsType<string>(result["message"]));
        Assert.Equal(previous, new WorkspaceFileLoadHelper(workspace).ReadAllBytes(Output.Path));
    }

    [Fact]
    public void MissingSourceDoesNotCreateAnArchiveOrReportSuccess()
    {
        using var workspace = CreateWorkspace(new MemoryFileSystem());
        var service = ConfigureService(workspace);
        using var zip = CreateZip(workspace, WorkspacePath.Parse("/Source/missing.json"));
        service.AddExporter(zip);
        service.StartExport(useSteps: false);

        var result = service.ReadExportMessage();
        Assert.Equal("failed", result["status"]);
        Assert.Equal(false, result["success"]);
        Assert.Equal(false, result["ZipExporter_success"]);
        Assert.False(workspace.Exists(Output));
    }

    private static WorkspaceService CreateWorkspace(IFileSystem output)
    {
        var workspace = new WorkspaceService(new(Source.ParentPath, new MemoryFileSystem()));
        workspace.AddMount(new(Output.ParentPath, output));
        workspace.SaveTextToFile(Source, "{}");
        return workspace;
    }

    private static ZipExporter CreateZip(WorkspaceService workspace, WorkspacePath source)
    {
        return new ZipExporter(Output.Path, new WorkspaceFileLoadHelper(workspace), new()
        {
            [source] = WorkspacePath.Parse("/info.json")
        });
    }

    private static GameDataExportService ConfigureService(WorkspaceService workspace)
    {
        var manager = new ServiceManager();
        var service = new GameDataExportService();
        manager.AddService(typeof(WorkspaceService).FullName, workspace);
        manager.AddService(typeof(GameDataExportService).FullName, service);
        return service;
    }

    private sealed class GatedDestination : IFileSystem
    {
        private readonly MemoryFileSystem storage = new();
        public readonly TaskCompletionSource WriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim AllowWrite = new(false);

        public Stream CreateFile(WorkspacePath path)
        {
            WriteStarted.TrySetResult();
            if (!AllowWrite.Wait(Wait)) throw new IOException("Test did not release the destination write.");
            return storage.CreateFile(path);
        }

        public ICollection<WorkspacePath> GetEntities(WorkspacePath path) => storage.GetEntities(path);
        public bool Exists(WorkspacePath path) => storage.Exists(path);
        public Stream OpenFile(WorkspacePath path, FileAccess access) => storage.OpenFile(path, access);
        public void CreateDirectory(WorkspacePath path) => storage.CreateDirectory(path);
        public void Delete(WorkspacePath path) => storage.Delete(path);
        public void Dispose()
        {
            AllowWrite.Dispose();
            storage.Dispose();
        }
    }
}
