using MoonSharp.Interpreter;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

public class PhysicalWorkspaceTests
{
    [Fact]
    public void UnicodeAndDottedNamesWorkThroughMountedAliases()
    {
        var directory = Directory.CreateTempSubdirectory("pv8-mount-");
        try
        {
            var fs = new PhysicalFileSystem(Path.Combine(directory.FullName, "."));
            var user = new KeyValuePair<WorkspacePath, IFileSystem>(WorkspacePath.Parse("/User/"), fs);
            using var workspace = new WorkspaceService(user);
            var game = WorkspacePath.Parse("/Game/");
            workspace.AddMount(new(game, new SubFileSystem(new FileSystemMounter(user), user.Key)));
            workspace.CreateDirectory(game.AppendDirectory("Scenes.v1"));
            var script = game.AppendFile("雪.lua");
            Assert.True(workspace.SaveTextToFile(script, "return 42"));
            Assert.Equal("return 42", workspace.ReadTextFromFile(script));
            Assert.Contains(game.AppendDirectory("Scenes.v1"), workspace.GetEntities(game));
            var physical = fs.GetPhysicalPath(WorkspacePath.Parse("/雪.lua"));
            Assert.Equal(Path.Combine(directory.FullName, "雪.lua"), physical);
            Assert.Equal(WorkspacePath.Parse("/雪.lua"), fs.GetVirtualFilePath(physical));
            var lua = new Script();
            lua.Options.ScriptLoader = new ScriptLoaderUtil(workspace);
            Assert.Equal(42, lua.DoString("return require('雪')").Number);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData("/./file.txt")]
    [InlineData("/parent/../file.txt")]
    [InlineData("/parent\\child.txt")]
    public void ResolverRejectsNonCanonicalVirtualNames(string virtualPath)
    {
        var directory = Directory.CreateTempSubdirectory("pv8-mount-");
        try
        {
            using var fs = new PhysicalFileSystem(directory.FullName);
            Assert.Throws<ArgumentException>(() => fs.GetPhysicalPath(WorkspacePath.Parse(virtualPath)));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void WindowsResolverRejectsDeviceNamesAndNativeSyntax()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows treats these as native special names.");
        var directory = Directory.CreateTempSubdirectory("pv8-mount-");
        try
        {
            using var fs = new PhysicalFileSystem(directory.FullName);
            foreach (var path in new[] { "/NUL.txt", "/COM¹.log", "/name.", "/name ", "/name:stream", "/D:folder" })
                Assert.Throws<ArgumentException>(() => fs.GetPhysicalPath(WorkspacePath.Parse(path)));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void MountRootAndSamePrefixSiblingAreDistinct()
    {
        var directory = Directory.CreateTempSubdirectory("pv8-mount-");
        try
        {
            var child = directory.CreateSubdirectory("game");
            using var fs = new PhysicalFileSystem(child.FullName);
            Assert.Equal(WorkspacePath.Root, fs.GetVirtualDirectoryPath(child.FullName));
            Assert.Throws<ArgumentException>(() => fs.Delete(WorkspacePath.Root));
            Assert.Throws<ArgumentException>(() => fs.GetVirtualFilePath(Path.Combine(directory.FullName, "game-backup", "file.txt")));
            Assert.True(child.Exists);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void ChildLinksAreNotWorkspaceEntries()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symlinks on Windows requires an optional privilege.");
        var directory = Directory.CreateTempSubdirectory("pv8-mount-");
        try
        {
            var root = directory.CreateSubdirectory("root");
            var target = directory.CreateSubdirectory("target");
            Directory.CreateSymbolicLink(Path.Combine(root.FullName, "link"), target.FullName);
            using var fs = new PhysicalFileSystem(root.FullName);
            Assert.Empty(fs.GetEntities(WorkspacePath.Root));
            Assert.Throws<UnauthorizedAccessException>(() => fs.GetPhysicalPath(WorkspacePath.Parse("/link/asset.png")));
        }
        finally { directory.Delete(recursive: true); }
    }
}
