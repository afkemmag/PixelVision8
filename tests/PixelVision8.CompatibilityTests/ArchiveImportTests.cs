using System.IO.Compression;
using PixelVision8.Runner;
using PixelVision8.Workspace;
using SharpFileSystem.FileSystems;
using Xunit;

namespace PixelVision8.CompatibilityTests;

public class ArchiveImportTests
{
    [Fact]
    public void CommonZipNamesAndDirectoryEntriesRemainReadable()
    {
        using var source = Archive(("./", ""), ("./levels/", ""), ("levels\\雪.txt", "older"),
            ("levels/雪.txt", "newer"), ("__MACOSX/metadata", "ignored"));
        using var disk = ZipFileSystem.Open(source, "game.pv8");
        using var reader = new StreamReader(disk.OpenFile(WorkspacePath.Parse("/levels/雪.txt"), FileAccess.Read));
        Assert.Equal("newer", reader.ReadToEnd());
        Assert.DoesNotContain(WorkspacePath.Parse("/__MACOSX/"), disk.GetEntities(WorkspacePath.Root));
    }

    [Fact]
    public void ExactEntryAndByteLimitsAreAccepted()
    {
        var source = Archive(("one.txt", "12345"), ("two.txt", "67890"));
        var limits = new ZipImportLimits(maxEntries: 2, maxArchiveBytes: (int)source.Length,
            maxEntryBytes: 5, maxExpandedBytes: 10);
        using var disk = ZipFileSystem.Open(source, "game.pv8", limits);
        Assert.Equal(2, disk.GetEntities(WorkspacePath.Root).Count);
        Assert.False(source.CanRead);
    }

    [Theory]
    [InlineData(1, 5, 10)]
    [InlineData(2, 4, 10)]
    [InlineData(2, 5, 9)]
    public void ImportsOverConfiguredLimitsFailWithoutReturningADisk(int entries, int entryBytes, long expandedBytes)
    {
        var source = Archive(("one.txt", "12345"), ("two.txt", "67890"));
        Assert.Throws<InvalidDataException>(() => ZipFileSystem.Open(source, "game.pv8",
            new ZipImportLimits(maxEntries: entries, maxEntryBytes: entryBytes, maxExpandedBytes: expandedBytes)));
        Assert.False(source.CanRead);
    }

    [Fact]
    public void ArchiveSizeLimitAppliesToSeekableAndStreamingInputs()
    {
        using var source = Archive(("data.txt", "content"));
        var bytes = source.ToArray();
        var limits = new ZipImportLimits(maxArchiveBytes: bytes.Length - 1);
        Assert.Throws<InvalidDataException>(() => ZipFileSystem.Open(source, "game.pv8", limits));
        using var streaming = new ForwardOnlyStream(bytes);
        Assert.Throws<InvalidDataException>(() => ZipFileSystem.Open(streaming, "game.pv8", limits));
        using var allowed = ZipFileSystem.Open(new ForwardOnlyStream(bytes), "game.pv8");
        Assert.True(allowed.Exists(WorkspacePath.Parse("/data.txt")));
    }

    [Theory]
    [InlineData("/absolute.txt")]
    [InlineData("data/../other.txt")]
    [InlineData("data/CON.txt")]
    [InlineData("data//file.txt")]
    public void NonPortableNamesFailTheWholeImport(string invalidName)
    {
        using var source = Archive(("info.json", "{}"), (invalidName, "text"));
        Assert.Throws<InvalidDataException>(() => ZipFileSystem.Open(source, "game.pv8"));
    }

    [Fact]
    public void FileDirectoryConflictsAndInvalidArchivesAreReported()
    {
        using var source = Archive(("data", "file"), ("data/child.txt", "nested file"));
        Assert.Throws<InvalidDataException>(() => ZipFileSystem.Open(source, "game.pv8"));
        Assert.Throws<InvalidDataException>(() => ZipFileSystem.Open(new MemoryStream(new byte[] { 1, 2, 3 }), "game.pv8"));
    }

    [Fact]
    public void WorkspaceLoadsTheExistingPv8FromAReadOnlyMount()
    {
        var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        var directory = Directory.CreateTempSubdirectory("pv8-archive-");
        try
        {
            // Physical mounts can open files exclusively. Do not lock the shared fixture while
            // the parallel framebuffer tests are reading it.
            File.Copy(Path.Combine(fixtures, "EmptyGame.pv8"), Path.Combine(directory.FullName, "EmptyGame.pv8"));
            var readOnly = new ReadOnlyFileSystem(new PhysicalFileSystem(directory.FullName));
            using var workspace = new WorkspaceService(new(WorkspacePath.Parse("/Disks/"), readOnly));
            workspace.archiveExtensions = new List<string> { "pv8" };
            Assert.Contains("/Game/info.json", workspace.LoadGame("/Disks/EmptyGame.pv8"));
            Assert.NotEmpty(workspace.ReadTextFromFile(WorkspacePath.Parse("/Game/code.lua")));
            workspace.ArchiveImportLimits = new ZipImportLimits(maxEntries: 1);
            Assert.Throws<InvalidDataException>(() => workspace.LoadGame("/Disks/EmptyGame.pv8"));
            Assert.NotEmpty(workspace.ReadTextFromFile(WorkspacePath.Parse("/Game/code.lua")));
        }
        finally { directory.Delete(recursive: true); }
    }

    private static MemoryStream Archive(params (string Name, string Text)[] entries)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(text);
            }
        }
        stream.Position = 0;
        return stream;
    }

    private sealed class ForwardOnlyStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
    }
}
