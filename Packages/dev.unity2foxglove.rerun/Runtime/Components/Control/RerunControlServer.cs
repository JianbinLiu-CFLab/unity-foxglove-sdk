// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Control
// Purpose: Implements local loopback sidecar control for interactive Unity samples.

#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Unity.RerunSDK.Unity.Control
{
    /// <summary>
    /// Provides authenticated, resource-bounded loopback sidecar control for Unity2Rerun.
    /// </summary>
    public sealed class RerunControlServer : IDisposable
    {
        public const int DefaultRequestTimeoutMs = 2000;
        public const int DefaultMaxConcurrentClients = 4;

        private readonly Func<RerunControlState> _stateProvider;
        private readonly Func<RerunControlCommand, RerunControlCommandResult> _commandHandler;
        private readonly int _requestTimeoutMs;
        private readonly int _maxBodyBytes;
        private readonly SemaphoreSlim _clientSlots;
        private readonly object _clientsGate = new();
        private readonly HashSet<TcpClient> _activeClients = new();
        private TcpListener _listener;
        private Thread _thread;
        private volatile bool _running;
        private long _rejectedRequestCount;
        private long _timedOutRequestCount;
        private long _oversizedRequestCount;

        public RerunControlServer(
            Func<RerunControlState> stateProvider,
            Func<RerunControlCommand, RerunControlCommandResult> commandHandler,
            int requestTimeoutMs = DefaultRequestTimeoutMs,
            int maxBodyBytes = RerunControlHttpParser.MaxBodyBytes,
            int maxConcurrentClients = DefaultMaxConcurrentClients)
        {
            _stateProvider = stateProvider ?? throw new ArgumentNullException(nameof(stateProvider));
            _commandHandler = commandHandler ?? throw new ArgumentNullException(nameof(commandHandler));
            _requestTimeoutMs = Math.Max(100, requestTimeoutMs);
            _maxBodyBytes = Math.Max(256, Math.Min(maxBodyBytes, RerunControlHttpParser.MaxBodyBytes));
            var slots = Math.Max(1, Math.Min(maxConcurrentClients, 16));
            _clientSlots = new SemaphoreSlim(slots, slots);
        }

        public int Port { get; private set; }
        public string ControlUrl { get; private set; } = "";
        public string SessionToken { get; private set; } = "";
        public string AuthorizedControlUrl { get; private set; } = "";
        public bool IsRunning => _running;
        public long RejectedRequestCount => Interlocked.Read(ref _rejectedRequestCount);
        public long TimedOutRequestCount => Interlocked.Read(ref _timedOutRequestCount);
        public long OversizedRequestCount => Interlocked.Read(ref _oversizedRequestCount);

        public event Action<string> Warning;
        /// <summary>
        /// Starts the component or service and prepares its runtime resources.
        /// </summary>
        public void Start(int preferredPort = 18765)
        {
            if (_running)
                return;

            try
            {
                _listener = StartListener(preferredPort);
            }
            catch (SocketException) when (preferredPort != 0)
            {
                _listener = StartListener(0);
                Warning?.Invoke($"Port {preferredPort} is unavailable; using {GetBoundPort(_listener)}.");
            }

            Port = GetBoundPort(_listener);
            SessionToken = RerunControlHttpParser.GenerateSessionToken();
            ControlUrl = $"http://127.0.0.1:{Port}/";
            AuthorizedControlUrl = $"{ControlUrl}?token={SessionToken}";
            _running = true;
            _thread = new Thread(ListenLoop)
            {
                IsBackground = true,
                Name = "RerunControlServer"
            };
            _thread.Start();
        }
        /// <summary>
        /// Stops the component or service and releases owned runtime resources.
        /// </summary>
        public void Stop()
        {
            if (!_running)
                return;

            _running = false;
            try
            {
                _listener?.Stop();
            }
            catch
            {
                // Stop is best-effort during Unity shutdown.
            }

            CloseActiveClients();

            if (_thread != null && _thread.IsAlive)
                _thread.Join(500);

            _thread = null;
            _listener = null;
            Port = 0;
            ControlUrl = "";
            SessionToken = "";
            AuthorizedControlUrl = "";
        }
        /// <summary>
        /// Stops the component or service and releases owned runtime resources.
        /// </summary>
        public void Dispose()
        {
            Stop();
            _clientSlots.Dispose();
        }

        private static TcpListener StartListener(int port)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            return listener;
        }

        private static int GetBoundPort(TcpListener listener)
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        private void ListenLoop()
        {
            while (_running)
            {
                TcpClient client = null;
                try
                {
                    client = _listener.AcceptTcpClient();
                    if (!_running)
                    {
                        client.Dispose();
                        break;
                    }

                    if (!_clientSlots.Wait(0))
                    {
                        Interlocked.Increment(ref _rejectedRequestCount);
                        TryWriteBusyAndClose(client);
                        continue;
                    }

                    if (!TryTrackClient(client))
                    {
                        client.Dispose();
                        client = null;
                        try { _clientSlots.Release(); }
                        catch (ObjectDisposedException) { }
                        break;
                    }

                    var accepted = client;
                    client = null;
                    try
                    {
                        var worker = new Thread(() => ProcessAcceptedClient(accepted))
                        {
                            IsBackground = true,
                            Name = "RerunControlClient"
                        };
                        worker.Start();
                    }
                    catch
                    {
                        UntrackAndDisposeClient(accepted);
                        try { _clientSlots.Release(); }
                        catch (ObjectDisposedException) { }
                        throw;
                    }
                }
                catch (SocketException)
                {
                    if (_running)
                        Warning?.Invoke("Control server socket error.");
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (_running)
                        Warning?.Invoke($"Control request failed: {ex.Message}");
                }
                finally
                {
                    client?.Dispose();
                }
            }
        }

        private void ProcessAcceptedClient(TcpClient client)
        {
            try
            {
                HandleClient(client);
            }
            catch (Exception ex) when (IsBenignClientDisconnect(ex))
            {
                // Browser refreshes/canceled fetches can close the socket while we write.
            }
            catch (ObjectDisposedException)
            {
                // Server stopped while client was active.
            }
            catch (Exception ex)
            {
                if (_running)
                    Warning?.Invoke($"Control request failed: {ex.Message}");
            }
            finally
            {
                UntrackAndDisposeClient(client);
                try { _clientSlots.Release(); }
                catch (ObjectDisposedException) { }
            }
        }

        private bool TryTrackClient(TcpClient client)
        {
            lock (_clientsGate)
            {
                if (!_running)
                    return false;
                _activeClients.Add(client);
                return true;
            }
        }

        private void UntrackAndDisposeClient(TcpClient client)
        {
            lock (_clientsGate)
                _activeClients.Remove(client);
            try { client.Dispose(); }
            catch { /* best-effort */ }
        }

        private void CloseActiveClients()
        {
            TcpClient[] snapshot;
            lock (_clientsGate)
            {
                snapshot = new TcpClient[_activeClients.Count];
                _activeClients.CopyTo(snapshot);
                _activeClients.Clear();
            }

            foreach (var client in snapshot)
            {
                try { client.Close(); }
                catch { /* best-effort */ }
                try { client.Dispose(); }
                catch { /* best-effort */ }
            }
        }

        private static void TryWriteBusyAndClose(TcpClient client)
        {
            try
            {
                client.SendTimeout = 200;
                using var stream = client.GetStream();
                WriteResponse(stream, 503, "Service Unavailable", "text/plain", "Too many concurrent control requests.");
            }
            catch
            {
                // Best-effort rejection.
            }
            finally
            {
                try { client.Dispose(); }
                catch { }
            }
        }

        private void HandleClient(TcpClient client)
        {
            client.ReceiveTimeout = _requestTimeoutMs;
            client.SendTimeout = _requestTimeoutMs;
            using var stream = client.GetStream();

            var parse = RerunControlHttpParser.ReadRequest(stream, _requestTimeoutMs, _maxBodyBytes);
            if (!parse.IsSuccess)
            {
                Interlocked.Increment(ref _rejectedRequestCount);
                if (parse.IsTimeout)
                    Interlocked.Increment(ref _timedOutRequestCount);
                if (parse.IsOversized)
                    Interlocked.Increment(ref _oversizedRequestCount);
                WriteResponse(stream, parse.ErrorStatus, parse.ErrorReason, "text/plain", parse.ErrorMessage);
                return;
            }

            var req = parse.Request;
            req.Headers.TryGetValue("Host", out var hostHeader);
            if (!RerunControlHttpParser.IsAllowedLoopbackHost(hostHeader, Port))
            {
                Interlocked.Increment(ref _rejectedRequestCount);
                WriteResponse(stream, 403, "Forbidden", "text/plain", "Host header is not an allowed loopback authority.");
                return;
            }

            req.Headers.TryGetValue("Origin", out var originHeader);
            if (!RerunControlHttpParser.IsAllowedLoopbackOrigin(originHeader, Port))
            {
                Interlocked.Increment(ref _rejectedRequestCount);
                WriteResponse(stream, 403, "Forbidden", "text/plain", "Origin is not allowed.");
                return;
            }

            var isRootPage = req.Method == "GET" && (req.Path == "/" || req.Path == "");
            if (!IsAuthorized(req, allowQueryToken: isRootPage))
            {
                Interlocked.Increment(ref _rejectedRequestCount);
                WriteResponse(stream, 401, "Unauthorized", "text/plain", "Valid session control token is required.");
                return;
            }

            if (isRootPage)
            {
                WriteResponse(stream, 200, "OK", "text/html; charset=utf-8", RenderHtmlPage(SessionToken));
                return;
            }

            if (req.Method == "GET" && req.Path == "/state")
            {
                WriteResponse(stream, 200, "OK", "application/json", _stateProvider().ToJson());
                return;
            }

            if (req.Method == "POST" && req.Path == "/command")
            {
                req.Headers.TryGetValue("Content-Type", out var contentType);
                if (!RerunControlHttpParser.IsJsonContentType(contentType))
                {
                    Interlocked.Increment(ref _rejectedRequestCount);
                    WriteResponse(stream, 415, "Unsupported Media Type", "application/json",
                        "{\"ok\":false,\"error\":\"Content-Type must be application/json.\"}");
                    return;
                }

                HandleCommand(stream, req.Body);
                return;
            }

            WriteResponse(stream, 404, "Not Found", "text/plain", "Not found.");
        }

        private bool IsAuthorized(RerunControlHttpRequest req, bool allowQueryToken)
        {
            var expected = SessionToken;
            if (string.IsNullOrEmpty(expected))
                return false;

            if (req.Headers.TryGetValue("X-Rerun-Control-Token", out var headerToken)
                && RerunControlHttpParser.FixedTimeTokenEquals(expected, headerToken))
                return true;

            if (req.Headers.TryGetValue("Authorization", out var authHeader)
                && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                var bearer = authHeader.Substring("Bearer ".Length).Trim();
                if (RerunControlHttpParser.FixedTimeTokenEquals(expected, bearer))
                    return true;
            }

            if (allowQueryToken)
            {
                var queryToken = RerunControlHttpParser.TryGetQueryParam(req.Query, "token");
                if (RerunControlHttpParser.FixedTimeTokenEquals(expected, queryToken))
                    return true;
            }

            return false;
        }

        private void HandleCommand(Stream stream, string body)
        {
            if (!RerunControlCommand.TryParseJson(body, out var command, out var parseError))
            {
                WriteResponse(stream, 400, "Bad Request", "application/json",
                    "{\"ok\":false,\"error\":\"" + Escape(parseError) + "\"}");
                return;
            }

            RerunControlCommandResult result;
            try
            {
                result = _commandHandler(command);
            }
            catch (Exception ex)
            {
                WriteResponse(stream, 500, "Internal Server Error", "application/json",
                    "{\"ok\":false,\"error\":\"" + Escape(ex.Message) + "\"}");
                return;
            }

            if (!result.IsSuccess)
            {
                WriteResponse(stream, 400, "Bad Request", "application/json",
                    "{\"ok\":false,\"error\":\"" + Escape(result.Message) + "\"}");
                return;
            }

            WriteResponse(stream, 200, "OK", "application/json", _stateProvider().ToJson());
        }

        private static void WriteResponse(Stream stream, int status, string reason, string contentType, string body)
        {
            var bodyBytes = System.Text.Encoding.UTF8.GetBytes(body ?? "");
            var header =
                $"HTTP/1.1 {status} {reason}\r\n" +
                $"Content-Type: {contentType}\r\n" +
                $"Content-Length: {bodyBytes.Length}\r\n" +
                "Cache-Control: no-store\r\n" +
                "Referrer-Policy: no-referrer\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                "Connection: close\r\n\r\n";
            var headerBytes = System.Text.Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            stream.Write(bodyBytes, 0, bodyBytes.Length);
        }

        private static string RenderHtmlPage(string token)
        {
            return HtmlPage.Replace("__RERUN_CONTROL_TOKEN__", Escape(token));
        }
        /// <summary>
        /// Handles the IsBenignClientDisconnect workflow for this component.
        /// </summary>
        internal static bool IsBenignClientDisconnect(Exception ex)
        {
            if (ex == null)
                return false;

            if (ex is IOException)
                return true;

            if (ex is SocketException socketException)
            {
                return socketException.SocketErrorCode == SocketError.ConnectionAborted ||
                       socketException.SocketErrorCode == SocketError.ConnectionReset ||
                       socketException.SocketErrorCode == SocketError.Disconnecting ||
                       socketException.SocketErrorCode == SocketError.OperationAborted ||
                       socketException.SocketErrorCode == SocketError.Shutdown;
            }

            return IsBenignClientDisconnect(ex.InnerException);
        }

        private static string Escape(string value)
        {
            return (value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        /// <summary>Embedded local control page served by the loopback sidecar endpoint.</summary>
        private const string HtmlPage = @"<!doctype html>
<html>
<head>
  <meta charset=""utf-8"">
  <title>Unity2Rerun Control</title>
  <style>
    body{font-family:system-ui,sans-serif;margin:24px;max-width:760px;line-height:1.4}
    button,input{font:inherit;margin:4px 6px 4px 0}
    section{margin:18px 0}
    .row{display:flex;gap:8px;align-items:center;flex-wrap:wrap}
    .param{padding:8px 0;border-top:1px solid #ddd}
    pre{background:#111;color:#eee;padding:12px;overflow:auto}
  </style>
</head>
<body>
  <h1>Unity2Rerun Control</h1>
  <section>
    <h2>Actions</h2>
    <div id=""actions"" class=""row""></div>
  </section>
  <section>
    <h2>Parameters</h2>
    <div id=""parameters""></div>
  </section>
  <button onclick=""refresh()"">Refresh</button>
  <pre id=""state""></pre>
  <script>
    const controlToken = '__RERUN_CONTROL_TOKEN__';
    const knownActionIds = ['reset_pose','set_color_green','set_color_red','set_color_blue','scale_down','scale_up','scale_reset'];
    let latestState = null;

    async function refresh(){
      latestState = await (await fetch('/state',{headers:{'X-Rerun-Control-Token':controlToken}})).json();
      state.textContent = JSON.stringify(latestState, null, 2);
      renderActions(latestState);
      renderParameters(latestState);
    }

    function renderActions(state){
      actions.textContent = '';
      for (const action of state.actions || []) {
        const button = document.createElement('button');
        button.textContent = action.label || action.id;
        button.disabled = !action.command;
        button.onclick = () => cmd(action.command);
        actions.appendChild(button);
      }
    }

    function renderParameters(state){
      parameters.textContent = '';
      for (const parameter of state.parameters || []) {
        const wrapper = document.createElement('div');
        wrapper.className = 'param';
        const label = document.createElement('label');
        label.textContent = parameter.label || parameter.name;
        wrapper.appendChild(label);

        if (parameter.type === 'float') {
          const input = document.createElement('input');
          input.type = 'number';
          input.step = '0.05';
          input.min = '0.001';
          input.value = parameter.value;
          input.disabled = !parameter.writable;
          input.onchange = () => cmd({type:'set_scale', scale:Number(input.value)});
          wrapper.appendChild(input);
        } else if (parameter.type === 'color') {
          const input = document.createElement('input');
          input.type = 'color';
          input.value = rgbaToHex(parameter.value || [0,1,0,1]);
          input.disabled = !parameter.writable;
          input.onchange = () => cmd({type:'set_color', color:hexToRgba(input.value)});
          wrapper.appendChild(input);
        }
        parameters.appendChild(wrapper);
      }
    }

    async function cmd(body){
      await fetch('/command',{method:'POST',headers:{'Content-Type':'application/json','X-Rerun-Control-Token':controlToken},body:JSON.stringify(body)});
      refresh();
    }

    function rgbaToHex(rgba){
      return '#' + rgba.slice(0, 3).map(v => Math.round(Math.max(0, Math.min(1, v)) * 255).toString(16).padStart(2, '0')).join('');
    }

    function hexToRgba(hex){
      return [
        parseInt(hex.slice(1, 3), 16) / 255,
        parseInt(hex.slice(3, 5), 16) / 255,
        parseInt(hex.slice(5, 7), 16) / 255,
        1
      ];
    }

    refresh();
  </script>
</body>
</html>";
    }
}
