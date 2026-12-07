#if (!PCL) && ((!UNITY_5) || UNITY_STANDALONE)

/*---------------------------------------------------------------------------------------------
Copyright (c) Microsoft Corporation

All rights reserved. 

MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
 *--------------------------------------------------------------------------------------------*/
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Serialization.Json;
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace MoonSharp.VsCodeDebugger.SDK
{
    public class ProtocolMessage
    {
        public int seq;
        public string type { get; private set; }

        public ProtocolMessage(string typ)
        {
            type = typ;
        }

        public ProtocolMessage(string typ, int sq)
        {
            type = typ;
            seq = sq;
        }
    }

    public class Request : ProtocolMessage
    {
        public string command;
        public Table arguments;

        public Request(int id, string cmd, Table arg) : base("request", id)
        {
            command = cmd;
            arguments = arg;
        }
    }

    /*
	 * subclasses of ResponseBody are serialized as the body of a response.
	 * Don't change their instance variables since that will break the debug protocol.
	 */
    public class ResponseBody
    {
        // empty
    }

    public class Response : ProtocolMessage
    {
        public bool success { get; private set; }
        public string message { get; private set; }
        public int request_seq { get; private set; }
        public string command { get; private set; }
        public ResponseBody body { get; private set; }

        public Response(Table req) : base("response")
        {
            success = true;
            request_seq = req.Get("seq").ToObject<int>();
            command = req.Get("command").ToObject<string>();
        }

        public void SetBody(ResponseBody bdy)
        {
            success = true;
            body = bdy;
        }

        public void SetErrorBody(string msg, ResponseBody bdy = null)
        {
            success = false;
            message = msg;
            body = bdy;
        }
    }

    public class Event : ProtocolMessage
    {
        public string @event { get; private set; }
        public object body { get; private set; }

        public Event(string type, object bdy = null) : base("event")
        {
            @event = type;
            body = bdy;
        }
    }

    /*
     * The ProtocolServer can be used to implement a server that uses the VSCode debug protocol.
     */
    public abstract class ProtocolServer
    {
        public bool TRACE;
        public bool TRACE_RESPONSE;

        protected const int BUFFER_SIZE = 4096;
        protected const string TWO_CRLF = "\r\n\r\n";
        protected static readonly Encoding Encoding = System.Text.Encoding.UTF8;
        private const int MaxHeaderBytes = 8 * 1024;
        private const int MaxBodyBytes = 16 * 1024 * 1024;
        private readonly object _writeLock = new object();
        private readonly object _stopLock = new object();
        private int _sequenceNumber = 1;
        private Stream _outputStream;
        private CancellationTokenSource _readCancellation;
        private volatile bool _stopRequested;

        public void ProcessLoop(Stream inputStream, Stream outputStream)
        {
            CancellationToken cancellation;
            lock (_stopLock)
            {
                if (_stopRequested)
                    return;
                if (_readCancellation != null)
                    throw new InvalidOperationException("The protocol loop is already running.");
                _readCancellation = new CancellationTokenSource();
                cancellation = _readCancellation.Token;
            }

            lock (_writeLock)
                _outputStream = outputStream;
            try
            {
                var reader = new FrameReader(inputStream, cancellation);
                while (!_stopRequested)
                {
                    var body = reader.ReadFrame();
                    if (body == null || _stopRequested)
                        break;
                    Dispatch(Encoding.GetString(body));
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                // Stop cancels an outstanding read on streams that support cancellation.
            }
            finally
            {
                lock (_writeLock)
                    _outputStream = null;
                lock (_stopLock)
                {
                    _stopRequested = true;
                    _readCancellation.Dispose();
                    _readCancellation = null;
                }
            }
        }

        public void Stop()
        {
            lock (_stopLock)
            {
                if (_stopRequested)
                    return;
                _stopRequested = true;
                _readCancellation?.Cancel();
            }
        }

        public void SendEvent(Event e)
        {
            SendMessage(e);
        }

        protected abstract void DispatchRequest(string command, Table args, Response response);

        // ---- private ------------------------------------------------------------------------

        private void Dispatch(string req)
        {
            try
            {
                Table request = JsonTableConverter.JsonToTable(req);
                if (request != null && request["type"].ToString() == "request")
                {
                    if (TRACE)
                        Console.Error.WriteLine(string.Format("C {0}: {1}", request["command"], req));

                    var response = new Response(request);

                    DispatchRequest(request.Get("command").String, request.Get("arguments").Table, response);

                    // Handlers can send the response themselves to order it with events.
                    if (response.seq == 0)
                        SendMessage(response);
                }
            }
            catch
            {
            }
        }

        protected void SendMessage(ProtocolMessage message)
        {
            lock (_writeLock)
            {
                if (_outputStream == null || _stopRequested)
                    return;

                message.seq = _sequenceNumber++;
                if (TRACE_RESPONSE && message.type == "response")
                    Console.Error.WriteLine(" R: {0}", JsonTableConverter.ObjectToJson(message));
                if (TRACE && message is Event e)
                    Console.Error.WriteLine("E {0}: {1}", e.@event, JsonTableConverter.ObjectToJson(e.body));

                var data = ConvertToBytes(message);
                try
                {
                    _outputStream.Write(data, 0, data.Length);
                    _outputStream.Flush();
                }
                catch (IOException)
                {
                    Stop();
                }
                catch (ObjectDisposedException)
                {
                    Stop();
                }
            }
        }


        private static byte[] ConvertToBytes(ProtocolMessage request)
        {
            var asJson = JsonTableConverter.ObjectToJson(request);
            byte[] jsonBytes = Encoding.GetBytes(asJson);

            string header = "Content-Length: " + jsonBytes.Length.ToString(CultureInfo.InvariantCulture) + TWO_CRLF;
            byte[] headerBytes = System.Text.Encoding.ASCII.GetBytes(header);

            byte[] data = new byte[headerBytes.Length + jsonBytes.Length];
            System.Buffer.BlockCopy(headerBytes, 0, data, 0, headerBytes.Length);
            System.Buffer.BlockCopy(jsonBytes, 0, data, headerBytes.Length, jsonBytes.Length);

            return data;
        }
        private sealed class FrameReader
        {
            private readonly Stream _stream;
            private readonly CancellationToken _cancellation;
            private readonly byte[] _buffer = new byte[BUFFER_SIZE];
            private readonly byte[] _header = new byte[MaxHeaderBytes];
            private int _offset;
            private int _end;

            internal FrameReader(Stream stream, CancellationToken cancellation)
            {
                _stream = stream;
                _cancellation = cancellation;
            }

            private bool HasData()
            {
                _cancellation.ThrowIfCancellationRequested();
                if (_offset == _end)
                {
                    _offset = 0;
                    _end = _stream.ReadAsync(_buffer, 0, _buffer.Length, _cancellation).GetAwaiter().GetResult();
                }
                return _end != 0;
            }

            internal byte[] ReadFrame()
            {
                for (int i = 0; i < _header.Length; i++)
                {
                    if (!HasData())
                        return null;
                    _header[i] = _buffer[_offset++];
                    if (i >= 3 && _header[i - 3] == '\r' && _header[i - 2] == '\n' &&
                        _header[i - 1] == '\r' && _header[i] == '\n')
                    {
                        var body = new byte[GetBodyLength(i - 3)];
                        int received = 0;
                        while (received < body.Length)
                        {
                            if (!HasData())
                                return null;
                            int count = Math.Min(body.Length - received, _end - _offset);
                            Buffer.BlockCopy(_buffer, _offset, body, received, count);
                            _offset += count;
                            received += count;
                        }
                        return body;
                    }
                }
                throw new InvalidDataException("Debug protocol header is too large.");
            }

            private int GetBodyLength(int headerLength)
            {
                var headers = System.Text.Encoding.ASCII.GetString(_header, 0, headerLength);
                int length = 0;
                foreach (var line in headers.Split(new[] { "\r\n" }, StringSplitOptions.None))
                {
                    int separator = line.IndexOf(':');
                    if (separator < 0 || !line.Substring(0, separator).Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (length != 0 || !int.TryParse(line.Substring(separator + 1).Trim(), NumberStyles.None,
                            CultureInfo.InvariantCulture, out length) || length <= 0 || length > MaxBodyBytes)
                        throw new InvalidDataException("Invalid debug protocol Content-Length.");
                }
                if (length == 0)
                    throw new InvalidDataException("Missing debug protocol Content-Length.");
                return length;
            }
        }
    }
}
#endif