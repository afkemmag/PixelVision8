#if (!PCL) && ((!UNITY_5) || UNITY_STANDALONE)

using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Debugging;
using MoonSharp.VsCodeDebugger.DebuggerLogic;
using MoonSharp.VsCodeDebugger.SDK;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace MoonSharp.VsCodeDebugger
{
    /// <summary>
    /// Class implementing a debugger allowing attaching from a Visual Studio Code debugging session.
    /// </summary>
    public class MoonSharpVsCodeDebugServer : IDisposable
    {
        readonly object m_Lock = new object();
        readonly List<AsyncDebugger> m_DebuggerList = new List<AsyncDebugger>();
        readonly Dictionary<Socket, AsyncDebugger> m_Clients = new Dictionary<Socket, AsyncDebugger>();
        public AsyncDebugger m_Current = null;
        TcpListener m_Listener;
        bool m_Disposed;
        readonly int m_Port;

        /// <summary>
        /// Initializes a new instance of the <see cref="MoonSharpVsCodeDebugServer" /> class.
        /// </summary>
        /// <param name="port">The port on which the debugger listens. It's recommended to use 41912.</param>
        public MoonSharpVsCodeDebugServer(int port = 41912)
        {
            m_Port = port;
        }

        /// <summary>
        /// Initializes a new instance with a default script, without attaching the debugger to it.
        /// </summary>
        [Obsolete("Use the constructor taking only a port, and the 'Attach' method instead.")]
        public MoonSharpVsCodeDebugServer(Script script, int port, Func<SourceCode, string> sourceFinder = null)
            : this(port)
        {
            m_Current = new AsyncDebugger(script, sourceFinder ?? (s => s.Name), "Default script");
            m_DebuggerList.Add(m_Current);
        }

        /// <summary>Attaches the specified script to the debugger.</summary>
        /// <param name="script">The script.</param>
        /// <param name="name">The name of the script.</param>
        /// <param name="sourceFinder">Maps source code to an existing file, if available.</param>
        /// <exception cref="ArgumentException">If the script has already been attached to this debugger.</exception>
        public void AttachToScript(Script script, string name, Func<SourceCode, string> sourceFinder = null)
        {
            lock (m_Lock)
            {
                ThrowIfDisposed();
                if (m_DebuggerList.Any(d => d.Script == script))
                    throw new ArgumentException("Script already attached to this debugger.");

                var debugger = new AsyncDebugger(script, sourceFinder ?? (s => s.Name), name);
                try
                {
                    script.AttachDebugger(debugger);
                }
                catch
                {
                    debugger.Detach();
                    throw;
                }
                m_DebuggerList.Add(debugger);
                if (m_Current == null)
                    m_Current = debugger;
            }
        }

        /// <summary>Gets a snapshot of the attached debuggers by id and name.</summary>
        public IEnumerable<KeyValuePair<int, string>> GetAttachedDebuggersByIdAndName()
        {
            lock (m_Lock)
                return m_DebuggerList
                    .OrderBy(d => d.Id)
                    .Select(d => new KeyValuePair<int, string>(d.Id, d.Name))
                    .ToArray();
        }

        /// <summary>Gets or sets the default script by ID, without moving existing connections.</summary>
        public int? CurrentId
        {
            get
            {
                lock (m_Lock) return m_Current?.Id;
            }
            set
            {
                lock (m_Lock)
                {
                    if (value == null)
                        m_Current = null;
                    else
                        m_Current = m_DebuggerList.FirstOrDefault(d => d.Id == value) ??
                            throw new ArgumentException("Cannot find debugger with given Id.");
                }
            }
        }

        /// <summary>Gets or sets the default script, without moving existing connections.</summary>
        public Script Current
        {
            get
            {
                lock (m_Lock) return m_Current?.Script;
            }
            set
            {
                lock (m_Lock)
                {
                    if (value == null)
                        m_Current = null;
                    else
                        m_Current = m_DebuggerList.FirstOrDefault(d => d.Script == value) ??
                            throw new ArgumentException("Cannot find debugger with given script associated.");
                }
            }
        }

        /// <summary>Detaches the specified script and closes its connections.</summary>
        /// <exception cref="ArgumentException">Thrown if the script cannot be found.</exception>
        public void Detach(Script script)
        {
            lock (m_Lock)
            {
                var removed = m_DebuggerList.FirstOrDefault(d => d.Script == script);
                if (removed == null)
                    throw new ArgumentException("Cannot detach script - not found.");

                foreach (var client in m_Clients.Where(pair => pair.Value == removed))
                    client.Key.Dispose();
                removed.Detach();
                m_DebuggerList.Remove(removed);
                if (m_Current == removed)
                    m_Current = m_DebuggerList.LastOrDefault();
            }
        }

        /// <summary>Gets or sets a delegate which receives log messages.</summary>
        public Action<string> Logger { get; set; }

        public IDebugger GetDebugger()
        {
            lock (m_Lock)
                return m_Current;
        }

        /// <summary>Stops listening, closes active connections and releases attached scripts.</summary>
        public void Dispose()
        {
            lock (m_Lock)
            {
                if (m_Disposed)
                    return;
                m_Disposed = true;
                m_Listener?.Stop();
                m_Listener = null;
                foreach (var socket in m_Clients.Keys)
                    socket.Dispose();
                m_Clients.Clear();
                foreach (var debugger in m_DebuggerList)
                    debugger.Detach();
                m_DebuggerList.Clear();
                m_Current = null;
            }
        }

        /// <summary>The bound TCP port after Start, or the requested port before Start.</summary>
        public int Port
        {
            get
            {
                lock (m_Lock)
                    return m_Listener == null ? m_Port : ((IPEndPoint)m_Listener.LocalEndpoint).Port;
            }
        }

        private void ThrowIfDisposed()
        {
            if (m_Disposed)
                throw new ObjectDisposedException(nameof(MoonSharpVsCodeDebugServer));
        }

        /// <summary>Starts listening on the localhost for incoming connections.</summary>
        public MoonSharpVsCodeDebugServer Start()
        {
            lock (m_Lock)
            {
                ThrowIfDisposed();
                if (m_Listener != null)
                    throw new InvalidOperationException("Cannot start; server has already been started.");

                var listener = new TcpListener(IPAddress.Loopback, m_Port);
                try
                {
                    listener.Start();
                    m_Listener = listener;
                    SpawnThread("VsCodeDebugServer_" + Port, () => ListenThread(listener));
                }
                catch
                {
                    m_Listener = null;
                    listener.Stop();
                    throw;
                }
                return this;
            }
        }

        private void ListenThread(TcpListener listener)
        {
            try
            {
                while (true)
                {
                    var socket = listener.AcceptSocket();
                    lock (m_Lock)
                    {
                        if (m_Disposed)
                        {
                            socket.Dispose();
                            return;
                        }

                        var debugger = m_Current;
                        var sessionId = Guid.NewGuid().ToString("N");
                        try
                        {
                            socket.SendTimeout = 5000;
                            m_Clients.Add(socket, debugger);
                            SpawnThread("VsCodeDebugSession_" + sessionId, () => RunSession(sessionId, socket, debugger));
                        }
                        catch
                        {
                            m_Clients.Remove(socket);
                            socket.Dispose();
                            throw;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                lock (m_Lock)
                    if (m_Disposed)
                        return;
                Log("Error in debugger listener: {0}", e.Message);
            }
            finally
            {
                lock (m_Lock)
                {
                    if (m_Listener == listener)
                    {
                        listener.Stop();
                        m_Listener = null;
                    }
                }
            }
        }

        public bool Connected
        {
            get
            {
                lock (m_Lock)
                    return m_Current?.Client != null;
            }
        }

        private void RunSession(string sessionId, Socket socket, AsyncDebugger debugger)
        {
            MoonSharpDebugSession session = null;
            try
            {
                using (var stream = new NetworkStream(socket, ownsSocket: false))
                {
                    DebugSession protocol = debugger == null ? (DebugSession)new EmptyDebugSession(this) :
                        (session = new MoonSharpDebugSession(this, debugger));
                    protocol.ProcessLoop(stream, stream);
                }
            }
            catch (ObjectDisposedException)
            {
                // Dispose or Detach can close the socket while a session is starting or reading.
            }
            catch (Exception ex)
            {
                Log("[{0}] : Debugger session ended: {1}", sessionId, ex.Message);
            }
            finally
            {
                if (session != null)
                    debugger.ClearClient(session);
                socket.Dispose();
                lock (m_Lock)
                    m_Clients.Remove(socket);
            }
        }

        private void Log(string format, params object[] args)
        {
            Action<string> logger = Logger;
            if (logger != null)
            {
                try
                {
                    logger(string.Format(format, args));
                }
                catch (Exception)
                {
                    // A log callback must not take down the listener or session worker.
                }
            }
        }

        private static void SpawnThread(string name, Action threadProc)
        {
            new System.Threading.Thread(() => threadProc()) { IsBackground = true, Name = name }.Start();
        }
    }
}

#else
using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;
using MoonSharp.Interpreter.Debugging;

namespace MoonSharp.VsCodeDebugger
{
    public class MoonSharpVsCodeDebugServer : IDisposable
    {
        public MoonSharpVsCodeDebugServer(int port = 41912)
        {
        }

        [Obsolete("Use the constructor taking only a port, and the 'Attach' method instead.")]
        public MoonSharpVsCodeDebugServer(Script script, int port, Func<SourceCode, string> sourceFinder = null)
        {
        }

        public void AttachToScript(Script script, string name, Func<SourceCode, string> sourceFinder = null)
        {
        }

        public IEnumerable<KeyValuePair<int, string>> GetAttachedDebuggersByIdAndName()
        {
            yield break;
        }

        public int? CurrentId
        {
            get { return null; }
            set { }
        }

        public Script Current
        {
            get { return null; }
            set { }
        }

        public void Detach(Script script)
        {
        }

        public Action<string> Logger { get; set; }

        [Obsolete("Use the Attach method instead.")]
        public IDebugger GetDebugger()
        {
            return null;
        }

        public void Dispose()
        {
        }

        public MoonSharpVsCodeDebugServer Start()
        {
            return this;
        }
    }
}
#endif
