using System.Net;
using System.Net.Sockets;
using System.Text;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Debugging;
using MoonSharp.VsCodeDebugger;
using MoonSharp.VsCodeDebugger.DebuggerLogic;
using MoonSharp.VsCodeDebugger.SDK;
using Xunit;

namespace PixelVision8.CompatibilityTests;

public class DebuggerLifecycleTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public void FramesSplitAcrossReadsAndPackedTogetherAreEachAnsweredOnce()
    {
        var input = Frame("{\"seq\":1,\"type\":\"request\",\"command\":\"ping\"}") +
                    Frame("{\"seq\":2,\"type\":\"request\",\"command\":\"pong\",\"arguments\":{\"text\":\"é🎮\"}}");
        var output = new MemoryStream();
        var server = new RecordingServer();

        // One byte per read exercises headers and bodies split across reads.
        server.ProcessLoop(new TrickleStream(Encoding.UTF8.GetBytes(input)), output);

        Assert.Equal(new[] { "ping", "pong" }, server.Commands);
        Assert.Equal("é🎮", server.LastText);
        var responses = ReadFrames(output.ToArray());
        Assert.Equal(2, responses.Count);
        Assert.Contains("\"request_seq\":1", responses[0]);
        Assert.Contains("\"request_seq\":2", responses[1]);
    }

    [Theory]
    [InlineData("Content-Length: 0\r\n\r\n")]
    [InlineData("Content-Length: -1\r\n\r\n")]
    [InlineData("Content-Length: 999999999\r\n\r\n")]
    [InlineData("Content-Type: application/json\r\n\r\n{}")]
    public void InvalidContentLengthIsRejected(string frame)
    {
        var server = new RecordingServer();
        Assert.Throws<InvalidDataException>(() =>
            server.ProcessLoop(new MemoryStream(Encoding.ASCII.GetBytes(frame)), new MemoryStream()));
        Assert.Empty(server.Commands);
    }

    [Fact]
    public void OversizedHeaderIsRejectedWithoutBufferingIt()
    {
        var header = "X-Padding: " + new string('a', 64 * 1024);
        var server = new RecordingServer();
        Assert.Throws<InvalidDataException>(() =>
            server.ProcessLoop(new MemoryStream(Encoding.ASCII.GetBytes(header)), new MemoryStream()));
    }

    [Fact]
    public async Task StopCancelsABlockedRead()
    {
        var server = new RecordingServer();
        var loop = Task.Run(() => server.ProcessLoop(new BlockingStream(), new MemoryStream()));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(loop.IsCompleted);

        server.Stop();
        await loop.WaitAsync(Wait, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void DroppedConnectionResumesAPausedScript()
    {
        var script = new Script();
        var debugger = new AsyncDebugger(script, s => s.Name, "test");
        var client = new FakeClient();
        debugger.Client = client;

        var action = Task.Run(() => ((IDebugger) debugger).GetAction(0, null));
        Assert.True(client.Stopped.Wait(Wait));
        Assert.False(action.Wait(50));

        // A stale session must not clear a newer one.
        debugger.ClearClient(new FakeClient());
        Assert.False(action.Wait(50));

        debugger.ClearClient(client);
        Assert.True(action.Wait(Wait));
        Assert.Equal(DebuggerAction.ActionType.Run, action.Result.Action);
        Assert.Null(debugger.Client);
        Assert.False(client.Unbound);
    }

    [Fact]
    public async Task DisposeClosesSessionsAndReleasesThePort()
    {
        var server = new MoonSharpVsCodeDebugServer(0).Start();
        var port = server.Port;
        Assert.NotEqual(0, port);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, TestContext.Current.CancellationToken);
        var stream = client.GetStream();
        var request = Encoding.UTF8.GetBytes(Frame("{\"seq\":1,\"type\":\"request\",\"command\":\"initialize\",\"arguments\":{}}"));
        await stream.WriteAsync(request, TestContext.Current.CancellationToken);
        var buffer = new byte[4096];
        Assert.True(await stream.ReadAsync(buffer, TestContext.Current.CancellationToken) > 0);

        server.Dispose();
        server.Dispose();

        // Drain anything already sent; the session socket must then close. Windows may
        // report the close as a connection reset instead of end-of-stream.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(Wait);
        try
        {
            while (await stream.ReadAsync(buffer, timeout.Token) > 0) { }
        }
        catch (IOException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset })
        {
        }

        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        listener.Stop();
        Assert.Throws<ObjectDisposedException>(() => server.Start());
    }

    private static string Frame(string json) =>
        "Content-Length: " + Encoding.UTF8.GetByteCount(json) + "\r\n\r\n" + json;

    private static List<string> ReadFrames(byte[] data)
    {
        var frames = new List<string>();
        var offset = 0;
        while (offset < data.Length)
        {
            var end = IndexOf(data, "\r\n\r\n"u8.ToArray(), offset);
            var header = Encoding.ASCII.GetString(data, offset, end - offset);
            var length = int.Parse(header.Substring("Content-Length: ".Length));
            frames.Add(Encoding.UTF8.GetString(data, end + 4, length));
            offset = end + 4 + length;
        }
        return frames;
    }

    private static int IndexOf(byte[] data, byte[] pattern, int start)
    {
        for (var i = start; i <= data.Length - pattern.Length; i++)
            if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern)) return i;
        throw new InvalidDataException("Missing frame separator.");
    }

    private sealed class RecordingServer : ProtocolServer
    {
        public readonly List<string> Commands = new();
        public string? LastText;

        protected override void DispatchRequest(string command, Table args, Response response)
        {
            Commands.Add(command);
            if (args?.Get("text").String is { } text) LastText = text;
            // Matches DebugSession handlers, which send their own response.
            if (command == "pong") SendMessage(response);
        }
    }

    private sealed class TrickleStream(byte[] data) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 1));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) =>
            base.ReadAsync(buffer, offset, Math.Min(count, 1), token);
    }

    private sealed class BlockingStream : MemoryStream
    {
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }
    }

    private sealed class FakeClient : IAsyncDebuggerClient
    {
        public readonly ManualResetEventSlim Stopped = new();
        public bool Unbound;
        public void SendStopEvent() => Stopped.Set();
        public void OnWatchesUpdated(WatchType watchType) { }
        public void OnSourceCodeChanged(int sourceID) { }
        public void OnExecutionEnded() { }
        public void OnException(ScriptRuntimeException ex) { }
        public void Unbind() => Unbound = true;
    }
}
