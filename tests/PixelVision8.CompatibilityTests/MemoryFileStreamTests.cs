using PixelVision8.Workspace;
using Xunit;

namespace PixelVision8.CompatibilityTests;

public class MemoryFileStreamTests
{
    [Fact]
    public void EndRelativeSeekReadsTheLastByte()
    {
        using var actual = OpenFile();
        using var expected = new MemoryStream(new byte[] { 10, 20, 30 });
        Assert.Equal(expected.Seek(-1, SeekOrigin.End), actual.Seek(-1, SeekOrigin.End));
        Assert.Equal(expected.ReadByte(), actual.ReadByte());
        Assert.Equal(expected.ReadByte(), actual.ReadByte());
    }

    [Fact]
    public void ReadingPastEndReturnsZeroWithoutMovingPosition()
    {
        using var stream = OpenFile();
        stream.Position = 10;
        Assert.Equal(0, stream.Read(new byte[2], 0, 2));
        Assert.Equal(10, stream.Position);
    }

    [Fact]
    public void InvalidSeeksDoNotChangePosition()
    {
        using var stream = OpenFile();
        stream.Position = 1;
        Assert.Throws<IOException>(() => stream.Seek(-2, SeekOrigin.Current));
        Assert.Throws<ArgumentException>(() => stream.Seek(0, (SeekOrigin)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => stream.Position = -1);
        Assert.Equal(1, stream.Position);
    }

    [Fact]
    public void SparseWriteAndTruncationMatchMemoryStream()
    {
        using var actual = OpenFile();
        using var expected = new MemoryStream();
        expected.Write(new byte[] { 10, 20, 30 });
        foreach (var stream in new[] { expected, actual })
        {
            stream.Seek(2, SeekOrigin.End);
            stream.WriteByte(42);
            Assert.Equal(6, stream.Length);
            stream.SetLength(5);
            Assert.Equal(5, stream.Position);
            stream.Position = 0;
        }
        using var bytes = new MemoryStream();
        actual.CopyTo(bytes);
        Assert.Equal(expected.ToArray(), bytes.ToArray());
    }

    private static Stream OpenFile()
    {
        var fs = new MemoryFileSystem();
        var path = WorkspacePath.Parse("/file.bin");
        using (var stream = fs.CreateFile(path))
            stream.Write(new byte[] { 10, 20, 30 });
        return fs.OpenFile(path, FileAccess.ReadWrite);
    }
}
