using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Dataflow;
using Websocket.Client;

namespace StpSDK;

public class StpJsonRpcConnector : IStpExtendedConnector
{
    private WebsocketClient _ws;
    private readonly ILogger _logger;
    private int _nextCookie;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<string>> _pendingRequests = new();
    private ActionBlock<string> _messageProcessor;
    // Every OnConnectionError, raised one at a time and in order, away from the socket's thread
    private readonly ActionBlock<ConnectionReport> _reports;
    private int _reportsOutstanding;
    // Moved on by Disconnect(): a report of an earlier connection is not raised
    private int _connectionEpoch;
    private string _serviceName;
    private string _machineId;
    // The session the caller named, null for none; not the one STP answered
    private string _namedSession;
    // What a reconnect registers again with, besides the three above; _solvables is null until a
    // Register has been sent, and again after Disconnect().
    private List<string> _solvables;
    private string _user;
    private int _reconnections;
    private bool _disposed;

    public event StpMessageReceivedDelegate OnMessage;
    public event StpConnectionErrorDelegate OnConnectionError;

    public bool Connected => _ws?.IsRunning == true;
    public string Name => $"{_serviceName}_{_machineId}";
    public string BaseName => _serviceName;
    public ILogger Logger => _logger;

    public string Url { get; }

    public StpJsonRpcConnector(ILogger logger = null, string url = "ws://localhost:9599")
    {
        _logger = logger;
        Url = url;
        _messageProcessor = new ActionBlock<string>(
            ProcessMessageAsync,
            new ExecutionDataflowBlockOptions { MaxDegreeOfParallelism = 1 }
        );
        _reports = new ActionBlock<ConnectionReport>(RaiseConnectionError);
    }

    public async Task<bool> ConnectAsync(string url, int secondsToRetry = 0, CancellationToken ct = default)
    {
        int epoch = Volatile.Read(ref _connectionEpoch);
        try
        {
            var uri = new Uri(url);
            _ws = new WebsocketClient(uri)
            {
                // Reconnect on a lost socket only, as the JavaScript SDK does: STP has nothing
                // to say to an idle client, so silence does not mean the connection is gone.
                ReconnectTimeout = null,
                IsReconnectionEnabled = true
            };

            _ws.MessageReceived.Subscribe(msg =>
            {
                if (!string.IsNullOrEmpty(msg.Text))
                {
                    _messageProcessor.Post(msg.Text);
                }
            });

            _ws.DisconnectionHappened.Subscribe(info =>
            {
                if (info.Type == DisconnectionType.Error || info.Type == DisconnectionType.Lost)
                {
                    // Not on this thread: the library reconnects only once this returns, and a
                    // handler may not return for a long time (a modal message box).
                    _ = ReportConnectionError(epoch,
                        $"WebSocket disconnected: {info.Type}",
                        info.Type == DisconnectionType.Error,
                        info.Exception as StpCommunicationException
                            ?? new StpCommunicationException($"WebSocket disconnected: {info.Type}", info.Exception));
                }
            });

            var ws = _ws;
            _ws.ReconnectionHappened.Subscribe(info =>
            {
                if (info.Type == ReconnectionType.Initial) return;
                _logger?.LogInformation("Reconnected: {Type}", info.Type);
                // STP knows nothing about the new socket until it registers. Off this thread:
                // it is the socket's own, which has to stay free to receive the answer.
                int reconnection = Interlocked.Increment(ref _reconnections);
                _ = Task.Run(() => RegisterAgainAsync(ws, epoch, reconnection));
            });

            // STP-763. Both bounding parameters used to be accepted and
            // IGNORED: a linked CTS was created, given a deadline, disposed -
            // and never passed to anything, leaving the two branches identical.
            // With IsReconnectionEnabled set, Start() retries indefinitely, so
            // an unreachable engine hung the caller forever with no error and
            // no diagnostic. Measured: a 30s token was still blocked at 240s.
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                if (secondsToRetry > 0)
                {
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(secondsToRetry));
                }

                await StartBoundedAsync(_ws, timeoutCts.Token).ConfigureAwait(false);
            }

            return Connected;
        }
        catch (Exception ex)
        {
            await ReportConnectionError(epoch, $"Failed to connect: {ex.Message}", true,
                ex as StpCommunicationException ?? new StpCommunicationException($"Failed to connect: {ex.Message}", ex))
                .ConfigureAwait(false);
            return false;
        }
    }

    public Task<string> RegisterAsync(string serviceName, List<string> solvables, string machineId = null, string sessionId = null, CancellationToken ct = default)
        => RegisterAsync(serviceName, solvables, machineId, sessionId, null, ct);

    /// <summary>
    /// Register, naming the person using this client (<c>user</c>, contract 0.9.11 / STP-1260): the
    /// task history names them as the author of this client's changes and comments, and a client
    /// that registers without one cannot add comments. <paramref name="user"/> null or empty omits
    /// the param, as a service should.
    /// </summary>
    public async Task<string> RegisterAsync(string serviceName, List<string> solvables, string machineId, string sessionId, string user, CancellationToken ct = default)
    {
        _serviceName = serviceName;
        _machineId = machineId ?? GetDefaultMachineId();
        // No session named: send none, and STP picks its default, as with the JavaScript SDK
        _namedSession = string.IsNullOrEmpty(sessionId) ? null : sessionId;
        _solvables = solvables == null ? null : new List<string>(solvables);
        _user = user;

        int cookie = Interlocked.Increment(ref _nextCookie);
        string result = await SendRequestAsync(
            BuildRegisterMessage(serviceName, solvables, _machineId, _namedSession, user),
            cookie,
            30000,
            ct).ConfigureAwait(false);

        // STP returns the session id it actually used (it may assign/normalize a default),
        // mirroring the JS SDK which treats the Register response as authoritative.
        return string.IsNullOrEmpty(result) ? _namedSession : result;
    }

    /// <summary>
    /// After a reconnect, register as the last <c>Register</c> did: in the session the caller named, or
    /// naming none, so that the client follows STP's default session as it is now. A failure is
    /// reported through <see cref="OnConnectionError"/>; the next reconnect tries again.
    /// </summary>
    private async Task RegisterAgainAsync(WebsocketClient ws, int epoch, int reconnection)
    {
        var solvables = _solvables;
        if (solvables == null || ws != _ws) return;
        try
        {
            await RegisterAsync(_serviceName, solvables, _machineId, _namedSession, _user).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Disconnected, or reconnected again meanwhile: this attempt no longer matters
            if (ws != _ws || reconnection != Volatile.Read(ref _reconnections)) return;
            _logger?.LogError(ex, "Failed to register again after reconnecting");
            string message = $"Lost connection to STP: could not register again after reconnecting. {ex.Message}";
            _ = ReportConnectionError(epoch, message, true, new StpCommunicationException(message, ex));
        }
    }

    /// <summary>
    /// Queue an <see cref="OnConnectionError"/> report. The task returned completes once it has been
    /// raised when no other report is waiting or showing, and at once otherwise: waiting behind a
    /// handler that has not returned would hold up the caller, or deadlock a handler that connects.
    /// </summary>
    private Task ReportConnectionError(int epoch, string message, bool disabled, StpCommunicationException error)
    {
        var report = new ConnectionReport
        {
            Epoch = epoch,
            Message = message,
            Disabled = disabled,
            Error = error,
            Raised = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        bool alone = Interlocked.Increment(ref _reportsOutstanding) == 1;
        _reports.Post(report);
        return alone ? report.Raised.Task : Task.CompletedTask;
    }

    private void RaiseConnectionError(ConnectionReport report)
    {
        try
        {
            if (report.Epoch == Volatile.Read(ref _connectionEpoch))
                OnConnectionError?.Invoke(report.Message, report.Disabled, report.Error);
        }
        catch (Exception ex)
        {
            // A handler's own failure must not stop the reports that follow
            _logger?.LogError(ex, "OnConnectionError handler failed");
        }
        finally
        {
            Interlocked.Decrement(ref _reportsOutstanding);
            report.Raised.TrySetResult(true);
        }
    }

    private sealed class ConnectionReport
    {
        public int Epoch;
        public string Message;
        public bool Disabled;
        public StpCommunicationException Error;
        public TaskCompletionSource<bool> Raised;
    }

    /// <summary>
    /// The <c>Register</c> message: serviceName, language, solvables, machineId, sessionId and - only when
    /// given - user (contract 0.9.11).
    /// </summary>
    internal static string BuildRegisterMessage(string serviceName, List<string> solvables, string machineId, string sessionId, string user)
    {
        var registerMsg = new JsonRpcMessage
        {
            Method = "Register",
            Params = JToken.FromObject(new JsonRpcRegisterParams
            {
                ServiceName = serviceName,
                Language = "csharp",
                Solvables = solvables,
                MachineId = machineId,
                SessionId = sessionId,
                User = string.IsNullOrEmpty(user) ? null : user
            })
        };
        return JsonConvert.SerializeObject(registerMsg);
    }

    /// <summary>The <c>Request</c> envelope around a request: jsonRequest, cookie and timeout (seconds).</summary>
    internal static string BuildRequestMessage(string jsonMessage, int cookie, int engineTimeoutSeconds) =>
        JsonConvert.SerializeObject(new JsonRpcRequestWrapper
        {
            Params = new JsonRpcRequestParams
            {
                JsonRequest = jsonMessage,
                Cookie = cookie,
                Timeout = engineTimeoutSeconds
            }
        });

    /// <summary>
    /// Await the websocket client's start, abandoning it if <paramref name="token"/> fires.
    /// </summary>
    /// <remarks>
    /// Task.WaitAsync(CancellationToken) is .NET 6+ and this package also targets
    /// netstandard2.0, so the race is written out by hand rather than taken from
    /// the BCL. On cancellation the client is told to stop retrying - mirroring
    /// Disconnect() - so a timed-out connect does not leave a reconnect loop
    /// running in the background, which would be a worse failure than the hang.
    /// </remarks>
    private static async Task StartBoundedAsync(WebsocketClient ws, CancellationToken token)
    {
        Task start = ws.Start();

        if (!token.CanBeCanceled)
        {
            await start.ConfigureAwait(false);
            return;
        }

        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (token.Register(() => cancelled.TrySetResult(true)))
        {
            if (await Task.WhenAny(start, cancelled.Task).ConfigureAwait(false) != start)
            {
                ws.IsReconnectionEnabled = false;
                // Fire and forget, deliberately: we are abandoning a connect that has
                // ALREADY exceeded its bound, so blocking on the stop of a socket that
                // never opened would reintroduce the hang this method exists to prevent.
                _ = ws.Stop(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "Connect timed out");
                throw new OperationCanceledException(
                    "Timed out or cancelled while connecting to STP.", token);
            }
        }

        // Completed rather than cancelled - observe any fault it carries.
        await start.ConfigureAwait(false);
    }

    /// <summary>
    /// Close the connection. No <see cref="OnConnectionError"/> report still waiting is raised after
    /// this returns. One already being raised is not waited for: its handler may be the caller, or be
    /// waiting on the caller's thread.
    /// </summary>
    public void Disconnect()
    {
        Interlocked.Increment(ref _connectionEpoch);
        if (_ws != null)
        {
            _ws.IsReconnectionEnabled = false;
            _ws.Stop(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "Client disconnecting");
            _ws.Dispose();
            _ws = null;
        }
        _solvables = null;
        CancelPendingRequests();
    }

    public void Send(string jsonMessage)
    {
        if (!Connected)
            throw new InvalidOperationException("Not connected to STP Engine");
        _ws.Send(jsonMessage);
    }

    public Task<string> SendRequestAsync(string jsonMessage, int cookie, int timeoutMs = 30000, CancellationToken ct = default)
        => SendRequestAsync(jsonMessage, cookie, timeoutMs / 1000, timeoutMs, ct);

    /// <summary>
    /// Send a request whose engine-side timeout (<c>Request.timeout</c>, whole seconds; 0 = none)
    /// differs from how long this client waits for the answer. Waiting longer than the engine lets
    /// the engine's own answer to a cut-off request - for the object-set loads, the report of what
    /// was applied, what was in flight and what was not sent - arrive before the client gives up.
    /// </summary>
    public async Task<string> SendRequestAsync(string jsonMessage, int cookie, int engineTimeoutSeconds, int clientTimeoutMs, CancellationToken ct = default)
    {
        if (!Connected)
            throw new InvalidOperationException("Not connected to STP Engine");

        var ws = _ws;
        return await SendAndAwaitAsync(BuildRequestMessage(jsonMessage, cookie, engineTimeoutSeconds), cookie, clientTimeoutMs, m => ws.Send(m), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Transmit a Request envelope and wait up to <paramref name="clientTimeoutMs"/> for its
    /// RequestResponse (matched by <paramref name="cookie"/>). Separate from the socket so tests can
    /// drive the real wait and answer handling.
    /// </summary>
    internal async Task<string> SendAndAwaitAsync(string envelope, int cookie, int clientTimeoutMs, Action<string> transmit, CancellationToken ct)
    {
        // The envelope travels as the task's state, so a refusal can name the method that was called
        var tcs = new TaskCompletionSource<string>(envelope, TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[cookie] = tcs;

        transmit(envelope);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(clientTimeoutMs);

        try
        {
            using (timeoutCts.Token.Register(() => tcs.TrySetCanceled()))
            {
                return await tcs.Task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException(TimeoutMessage(clientTimeoutMs, MethodOf(envelope)));
        }
        finally
        {
            _pendingRequests.TryRemove(cookie, out _);
        }
    }

    /// <summary>
    /// Text for a request STP never answered: an older STP may ignore a method it does not know, so name
    /// the method, and the release that first serves it when that is documented (STP-2103).
    /// </summary>
    private static string TimeoutMessage(int clientTimeoutMs, string method)
    {
        string text = $"Request timed out after {clientTimeoutMs}ms";
        if (method == null) return text;
        string release = StpReleases.FirstServing(method);
        text += $": STP did not answer {method}.";
        return release == null ? text : $"{text} STP {release} is the first release that serves it.";
    }

    /// <summary>
    /// The method inside a <c>Request</c> envelope, or null. Read only when a request fails: an object-set
    /// load can be large, and there is no need to parse it on every call.
    /// </summary>
    private static string MethodOf(string envelope)
    {
        if (envelope == null) return null;
        try
        {
            string request = (string)ParseVerbatim(envelope)["params"]?["jsonRequest"];
            return request == null ? null : (string)ParseVerbatim(request)["method"];
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    public int GetNextCookie() => Interlocked.Increment(ref _nextCookie);

    /// <summary>
    /// Text for a refused request. The engine sends <c>result: null</c> when it cannot dispatch a
    /// method, and that arrives as a JToken of type Null - NOT as a C# null - so a
    /// <c>?? "Request failed"</c> fallback never fires and <c>ToString()</c> on it yields the
    /// EMPTY string. Every refusal used to surface as an exception with no message at all, which
    /// is how a whole family of methods the engine does not dispatch stayed invisible. Engines
    /// from 2026-09 onward put the reason in the result; older ones send nothing, so say what is
    /// known rather than nothing.
    /// </summary>
    internal static string RefusalMessage(JToken result)
    {
        string text = (result == null || result.Type == JTokenType.Null) ? null : result.ToString();
        return string.IsNullOrWhiteSpace(text)
            ? "STP refused the request and gave no reason. The usual cause is a method this engine does not dispatch; check the engine log for 'No handler for method'."
            : text;
    }

    /// <summary>
    /// The exception a success=false answer raises: <see cref="StpException"/>, its message as
    /// always, with the result it carried kept under <see cref="RefusalResultKey"/> in Data, so a call
    /// whose refusals are themselves results (PublishNaming's stale_base and refused, STP-1706) can
    /// return them instead of raising. When STP does not serve <paramref name="method"/> at all, it is a
    /// <see cref="StpMethodNotServedException"/> that names the method and the first release that does (STP-2103).
    /// </summary>
    internal static StpException Refusal(JToken result, string method = null)
    {
        var ex = NotServed(result, method) ?? new StpException(RefusalMessage(result), null);
        if (result != null && result.Type != JTokenType.Null)
            ex.Data[RefusalResultKey] = result.ToString(Formatting.None);
        return ex;
    }

    /// <summary>
    /// The not-served exception when the answer says, or suggests, that STP does not know the method: its "No
    /// handler for method" text for that method, or no reason at all. Null for any other refusal, which keeps
    /// STP's own text.
    /// </summary>
    private static StpMethodNotServedException NotServed(JToken result, string method)
    {
        if (method == null) return null;
        string text = (result == null || result.Type == JTokenType.Null) ? "" : result.ToString().Trim();
        string release = StpReleases.FirstServing(method);

        if (text.Length == 0)
        {
            // Every STP serves Register, so a bare refusal of it means something else
            if (method == "Register") return null;
            string serves = release == null
                ? "The first STP release that serves it is not documented."
                : $"STP {release} is the first release that serves it.";
            return new StpMethodNotServedException($"{RefusalMessage(result)} The method is {method}; {serves}", method, null);
        }

        if (!text.StartsWith($"No handler for method '{method}'", StringComparison.Ordinal)) return null;
        string does = release == null
            ? "The first STP release that does is not documented."
            : $"STP {release} is the first release that does.";
        return new StpMethodNotServedException($"This STP does not serve {method}. {does} STP said: {text}", method, text);
    }

    internal const string RefusalResultKey = "StpSDK.RefusalResult";

    internal Task ProcessMessageAsync(string json)
    {
        try
        {
            var msg = ParseVerbatim(json);
            string method = msg["method"]?.ToString();

            if (method == "RequestResponse")
            {
                var responseParams = msg["params"]?.ToObject<JsonRpcResponseParams>();
                if (responseParams != null && _pendingRequests.TryRemove(responseParams.Cookie, out var tcs))
                {
                    if (responseParams.Success)
                        tcs.TrySetResult(responseParams.Result?.ToString());
                    else
                        tcs.TrySetException(Refusal(responseParams.Result, MethodOf(tcs.Task.AsyncState as string)));
                }
            }
            else
            {
                OnMessage?.Invoke(json);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Error processing message");
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Parse an engine message keeping every string exactly as sent. <see cref="JObject.Parse(string)"/>
    /// turns ISO-8601 strings into dates, and a request result is handed on as
    /// <c>Result.ToString()</c>, so a result such as <c>"2026-10-19T01:00:00.123+02:00"</c> (or any
    /// JSON holding one) came back rewritten in this machine's culture and zone (STP-1798; STP-1797
    /// fixed the same for the TaskEvent* events).
    /// </summary>
    internal static JObject ParseVerbatim(string json)
    {
        using var reader = new JsonTextReader(new System.IO.StringReader(json)) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    private void CancelPendingRequests()
    {
        foreach (var kvp in _pendingRequests)
        {
            kvp.Value.TrySetCanceled();
        }
        _pendingRequests.Clear();
    }

    private static string _cachedMachineId;

    /// <summary>
    /// Stable machine identifier, sent as <c>machineId</c> on <c>Register</c>. It does not
    /// name the session. Mirrors the STP engine's <c>Auth.GetMachineID()</c>: the highest
    /// non-empty NIC MAC, formatted as upper-case <c>XX-XX-...</c>, falling back to the
    /// host name. (Unlike the JS SDK, which
    /// can't read a MAC in the browser sandbox and uses a random id, .NET can and should.)
    /// </summary>
    private static string GetDefaultMachineId()
    {
        if (_cachedMachineId is not null)
            return _cachedMachineId;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                byte[] bytes = nic.GetPhysicalAddress()?.GetAddressBytes();
                if (bytes is null || bytes.Length == 0)        // skip loopback/virtual adapters with no MAC
                    continue;
                var sb = new StringBuilder(bytes.Length * 3);
                for (int i = 0; i < bytes.Length; i++)
                    sb.AppendFormat("{0:X2}{1}", bytes[i], i < bytes.Length - 1 ? "-" : "");
                string mac = sb.ToString();
                if (mac.CompareTo(_cachedMachineId) > 0)       // largest MAC wins (stable across adapters)
                    _cachedMachineId = mac;
            }
            if (string.IsNullOrEmpty(_cachedMachineId))
                _cachedMachineId = Dns.GetHostName().ToUpperInvariant();
        }
        catch
        {
            _cachedMachineId = Dns.GetHostName().ToUpperInvariant();
        }
        return _cachedMachineId;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Disconnect();
            _messageProcessor?.Complete();
        }
    }
}

public class StpException : Exception
{
    public StpException(string message, Exception inner) : base(message, inner) { }
}

public class StpCommunicationException : Exception
{
    public StpCommunicationException(string message) : base(message) { }
    public StpCommunicationException(string message, Exception inner) : base(message, inner) { }
}

public class StpConnectionException : StpException
{
    public StpConnectionException(string message, Exception inner) : base(message, inner) { }
}
