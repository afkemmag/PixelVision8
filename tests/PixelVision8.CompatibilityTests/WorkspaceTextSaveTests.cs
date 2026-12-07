using System.Text;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

public class WorkspaceTextSaveTests
{
    private static readonly WorkspacePath User = WorkspacePath.Parse("/User/");
    private static readonly WorkspacePath Disk = WorkspacePath.Parse("/Disk/");
    private static readonly WorkspacePath SavePath = User.AppendFile("saves.json");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnicodeRoundTripsAndAsciiRemainsByteIdentical(bool physical)
    {
        var directory = Directory.CreateTempSubdirectory("pv8-text-");
        try
        {
            IFileSystem mount = physical ? new PhysicalFileSystem(directory.FullName) : new MemoryFileSystem();
            using var workspace = new WorkspaceService(new(User, mount));
            const string ascii = "{\"score\":\"00420\"}\r\n";
            Assert.True(workspace.SaveTextToFile(SavePath, ascii));
            var loader = new WorkspaceFileLoadHelper(workspace);
            Assert.Equal(Encoding.ASCII.GetBytes(ascii), loader.ReadAllBytes(SavePath.ToString()));

            const string unicode = "{\"player\":\"José 雪 🎮\"}";
            Assert.True(workspace.SaveTextToFile(SavePath, unicode));
            Assert.Equal(unicode, workspace.ReadTextFromFile(SavePath));
            Assert.Equal(Encoding.UTF8.GetBytes(unicode), loader.ReadAllBytes(SavePath.ToString()));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void BadTextDoesNotRemoveTheExistingFile()
    {
        using var workspace = new WorkspaceService(new(User, new MemoryFileSystem()));
        Assert.True(workspace.SaveTextToFile(SavePath, "previous save"));
        Assert.Throws<ArgumentNullException>(() => workspace.SaveTextToFile(SavePath, null));
        Assert.Equal("previous save", workspace.ReadTextFromFile(SavePath));
    }

    [Fact]
    public void FailedReplacementPreservesLockedSaveThroughPhysicalAlias()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows enforces the file's delete sharing mode.");
        var directory = Directory.CreateTempSubdirectory("pv8-text-");
        try
        {
            var mount = new PhysicalFileSystem(directory.FullName);
            var entry = new KeyValuePair<WorkspacePath, IFileSystem>(User, mount);
            using var workspace = new WorkspaceService(entry);
            workspace.AddMount(new(Disk, new SubFileSystem(new FileSystemMounter(entry), User)));
            var aliasPath = Disk.AppendFile(SavePath.EntityName);
            Assert.True(workspace.SaveTextToFile(aliasPath, "previous save"));
            var physicalPath = Path.Combine(directory.FullName, SavePath.EntityName);
            using (File.Open(physicalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.ThrowsAny<IOException>(() => workspace.SaveTextToFile(aliasPath, "replacement"));
            Assert.Equal("previous save", workspace.ReadTextFromFile(aliasPath));
            Assert.Equal(new[] { physicalPath }, Directory.GetFiles(directory.FullName));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
