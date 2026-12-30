using Newtonsoft.Json.Linq;
using NUnit.Framework;
using StpSDK;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace StpSDK.Tests;

/// <summary>
/// STP-2117. The session a client registers with, and what happens to the registration when the
/// socket is lost and reconnected. The real <see cref="StpJsonRpcConnector"/> runs against a loopback
/// WebSocket server, so no STP is involved: the server only answers <c>Register</c>, with what the
/// vendored contract records (<c>TestData/Contract/sketch-thru-plan-api.json</c>, version 0.9.14).
/// The one exception is noted on <see cref="ReRegisterRefused_IsReported"/>.
/// </summary>
/// <remarks>
/// The reference for the client's side is the JavaScript SDK (<c>stpconnector.ts</c>): no
/// <c>sessionId</c> when none is named, and after a reconnect the registration again. It differs in
/// one point, by ruling: the reconnect names the session the caller named, or none, where the
/// JavaScript SDK sends the session STP answered. Which session STP picks, and what it routes after
/// a second <c>Register</c>, only a running STP shows.
/// </remarks>
[TestFixture]
public class SessionAndReconnectTests
{
    /// <summary>Contract, Register, "no sessionId, empty solvables": the session STP answers.</summary>
    private const string DefaultSession = "0ABFFF46F951";

    /// <summary>Contract, Register, captured example: a named session comes back as sent.</summary>
    private const string NamedSession = "CAP1010215043";

    /// <summary>Not an STP id: the default session of an STP that came back with a different one.</summary>
    private const string NewDefaultSession = "test-new-default";

    /// <summary>Not an STP text: stands where the contract puts the error message.</summary>
    private const string RefusalText = "test refusal";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private LoopbackStp _stp;
    private StpJsonRpcConnector _connector;
    private StpRecognizer _recognizer;
    private BlockingCollection<(string Message, bool Disabled, Exception Error)> _errors;

    [SetUp]
    public void Setup()
    {
        _stp = new LoopbackStp();
        _connector = new StpJsonRpcConnector(url: _stp.Url);
        _recognizer = new StpRecognizer(_connector);
        _errors = new();
        _recognizer.OnConnectionError += (message, disabled, error) => _errors.Add((message, disabled, error));
    }

    [TearDown]
    public void TearDown()
    {
        _recognizer.Dispose();
        _connector.Dispose();
        _stp.Dispose();
    }

    private Task<string> ConnectAndRegister(string? session = null, string? machineId = "MACHINE-1") =>
        _recognizer.ConnectAndRegisterAsync("Stp2117", machineId!, session!, secondsToRetry: 10);

    [Test]
    public async Task NoSessionNamed_RegisterCarriesNoSessionId()
    {
        string session = await ConnectAndRegister();

        JObject register = _stp.NextRegister();
        Assert.Multiple(() =>
        {
            Assert.That(register.Property("sessionId"), Is.Null, register.ToString());
            Assert.That(session, Is.EqualTo(DefaultSession), "STP's answer is the session in use");
        });
    }

    [Test]
    public async Task NamedSession_IsSentAsGiven()
    {
        string session = await ConnectAndRegister(NamedSession);

        Assert.Multiple(() =>
        {
            Assert.That((string?)_stp.NextRegister()["sessionId"], Is.EqualTo(NamedSession));
            Assert.That(session, Is.EqualTo(NamedSession));
        });
    }

    [Test]
    public async Task BlankSession_IsTreatedAsNotNamed()
    {
        await ConnectAndRegister("");

        JObject register = _stp.NextRegister();
        Assert.That(register.Property("sessionId"), Is.Null, register.ToString());
    }

    /// <summary>The second argument: true cuts the TCP connection, false closes the WebSocket from the server.</summary>
    [TestCase(null, true)]
    [TestCase(NamedSession, true)]
    [TestCase(null, false)]
    public async Task Reconnected_RegistersAgain_ThenDeliversEvents(string? session, bool abort)
    {
        using var inkProcessed = new SemaphoreSlim(0);
        _recognizer.OnInkProcessed += () => inkProcessed.Release();
        _recognizer.User = "A User";
        await ConnectAndRegister(session);
        JObject first = _stp.NextRegister();

        await _stp.DropAsync(abort);
        JObject second = _stp.NextRegister();

        // The same registration: the named session again, or still none.
        Assert.That(JToken.DeepEquals(second, first), Is.True, $"first: {first}\nsecond: {second}");

        // Contract x-stpEvents: InkProcessed travels with no params.
        await _stp.SendAsync("{\"method\":\"InkProcessed\"}");
        Assert.That(await inkProcessed.WaitAsync(Wait), Is.True, "no event after the reconnect");
    }

    /// <summary>
    /// STP's default session is another one when it comes back (a re-created container has another
    /// machine id). A client that named no session follows it; a named one stays where it was.
    /// </summary>
    [TestCase(null, NewDefaultSession)]
    [TestCase(NamedSession, NamedSession)]
    public async Task DefaultChangedAcrossReconnect_EndsInTheRightSession(string? session, string expected)
    {
        await ConnectAndRegister(session);
        _stp.NextRegister();
        _stp.NextAnswer();

        _stp.DefaultSession = NewDefaultSession;
        await _stp.DropAsync(abort: true);
        JObject second = _stp.NextRegister();
        Assert.That(_stp.NextAnswer(), Is.EqualTo(expected), second.ToString());

        // A later change of subscriptions stays with the same choice.
        _recognizer.OnInkProcessed += () => { };
        await _recognizer.RefreshSubscriptionsAsync();
        JObject refreshed = _stp.NextRegister();
        Assert.That((string?)refreshed["sessionId"], Is.EqualTo(session), refreshed.ToString());
    }

    /// <summary>
    /// Refusal shape from the contract's documented error, not recorded from the engine; not shown on
    /// the real path. If this goes red, examine the test first. (Contract 0.9.14, x-stpEvents
    /// RequestResponse: <c>result</c> is the error message when <c>success</c> is false. The message
    /// text here is made up.)
    /// </summary>
    [Test]
    public async Task ReRegisterRefused_IsReported()
    {
        await ConnectAndRegister();
        _stp.NextRegister();

        _stp.RefuseRegister = true;
        await _stp.DropAsync(abort: true);
        _stp.NextRegister();

        var report = NextErrorStartingWith("Lost connection to STP");
        Assert.Multiple(() =>
        {
            Assert.That(report.Disabled, Is.True);
            Assert.That(report.Error, Is.InstanceOf<StpCommunicationException>());
            Assert.That(report.Error.InnerException, Is.InstanceOf<StpException>(), "the refusal is kept");
            Assert.That(report.Message, Does.Contain(RefusalText));
        });
    }

    [Test]
    public async Task Disconnected_DoesNotRegisterAgain()
    {
        await ConnectAndRegister();
        _stp.NextRegister();

        _connector.Disconnect();
        Assert.That(await _connector.ConnectAsync(_stp.Url, 10), Is.True);

        Assert.That(_stp.TryNextRegister(TimeSpan.FromSeconds(2)), Is.Null);
    }

    /// <summary>
    /// The server is away for a while: the connection is closed and new ones are refused. The first
    /// reconnect attempt fails, and the library tries again after its error interval (one minute). A
    /// handler of <c>OnConnectionError</c> that does not return (a sample shows a modal box) must not
    /// hold that up. Slow by nature.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ServerAwayAWhile_ReconnectsAndRegistersAgain(bool handlerBlocks)
    {
        using var dismissed = new ManualResetEventSlim();
        using var raised = new ManualResetEventSlim();
        _recognizer.OnConnectionError += (_, _, _) =>
        {
            raised.Set();
            if (handlerBlocks) dismissed.Wait();
        };
        try
        {
            await ConnectAndRegister();
            JObject first = _stp.NextRegister();

            _stp.StopListening();
            await _stp.DropAsync(abort: false);
            await Task.Delay(TimeSpan.FromSeconds(7));
            _stp.Listen();

            JObject? second = _stp.TryNextRegister(TimeSpan.FromSeconds(75));
            Assert.That(raised.IsSet, Is.True, "the refused attempt was not reported");
            Assert.That(second, Is.Not.Null, $"no Register after the server came back; connections: {_stp.Connections}");
            Assert.That(JToken.DeepEquals(second, first), Is.True, $"first: {first}\nsecond: {second}");
        }
        finally
        {
            dismissed.Set();
        }
    }

    /// <summary>A quiet connection is not a lost one. Slow by nature: it outlasts the old 30 s limit.</summary>
    [Test]
    public async Task QuietConnection_IsKept()
    {
        await ConnectAndRegister();
        _stp.NextRegister();

        Assert.That(_stp.TryNextRegister(TimeSpan.FromSeconds(35)), Is.Null);
        Assert.That(_stp.Connections, Is.EqualTo(1));
    }

    /// <summary>
    /// STP takes the new socket and never answers the re-register, while the handler of the first report
    /// is still up (a sample shows a modal box). The second report waits its turn. Slow by nature: the
    /// Register times out after 30 s.
    /// </summary>
    [Test]
    public async Task ReRegisterUnanswered_IsReportedAfterTheReportStillShowing()
    {
        using var handler = new BlockingHandler(_recognizer);
        await ConnectAndRegister();
        _stp.NextRegister();

        _stp.HoldRegisters = true;
        await _stp.DropAsync(abort: true);
        _stp.NextRegister();
        await Task.Delay(TimeSpan.FromSeconds(33));
        Assert.That(handler.Messages, Has.Length.EqualTo(1), "a second report while the first is showing");

        handler.Dismiss();
        Assert.That(() => handler.Messages, Has.Length.EqualTo(2).After(10000, 50));
        Assert.That(handler.Messages.Last(), Does.StartWith("Lost connection to STP"));
    }

    /// <summary>The same for a connect that fails while an earlier report is still showing.</summary>
    [Test]
    public async Task FailedConnect_IsReportedAfterTheReportStillShowing()
    {
        using var handler = new BlockingHandler(_recognizer);
        await ConnectAndRegister();
        _stp.NextRegister();
        await _stp.DropAsync(abort: true);
        _stp.NextRegister();
        Assert.That(() => handler.Messages, Has.Length.EqualTo(1).After(10000, 50));

        // Not waited for here: a direct call of the handler would not return while it blocks.
        Task<bool> connect = Task.Run(() => _connector.ConnectAsync("not a url"));
        Assert.That(await Task.WhenAny(connect, Task.Delay(Wait)), Is.SameAs(connect), "ConnectAsync waits on the handler");
        Assert.That(handler.Messages, Has.Length.EqualTo(1), "a second report while the first is showing");

        handler.Dismiss();
        Assert.That(() => handler.Messages, Has.Length.EqualTo(2).After(10000, 50));
        Assert.That(handler.Messages.Last(), Does.StartWith("Failed to connect"));
    }

    /// <summary>With no report showing, the failure is reported before ConnectAsync returns.</summary>
    [Test]
    public async Task FailedConnect_IsReportedBeforeItReturns()
    {
        Assert.That(await _connector.ConnectAsync("not a url"), Is.False);

        Assert.That(_errors.TryTake(out var report), Is.True);
        Assert.That(report.Message, Does.StartWith("Failed to connect"));
    }

    /// <summary>The argument: true disposes, false disconnects.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task QueuedReport_IsDroppedByDisconnectOrDispose(bool dispose)
    {
        using var handler = new BlockingHandler(_recognizer);
        await ConnectAndRegister();
        _stp.NextRegister();
        await _stp.DropAsync(abort: true);
        _stp.NextRegister();
        await Task.Delay(300);
        // The second report queues behind the first, which is still showing.
        await _stp.DropAsync(abort: true);
        _stp.NextRegister();

        if (dispose) _recognizer.Dispose(); else _connector.Disconnect();
        handler.Dismiss();
        await Task.Delay(2000);

        Assert.That(handler.Messages, Has.Length.EqualTo(1));
    }

    /// <summary>A handler of <c>OnConnectionError</c> whose first call does not return until dismissed.</summary>
    private sealed class BlockingHandler : IDisposable
    {
        private readonly ManualResetEventSlim _dismissed = new();
        private readonly ConcurrentQueue<string> _messages = new();
        private int _calls;

        public BlockingHandler(StpRecognizer recognizer) =>
            recognizer.OnConnectionError += (message, _, _) =>
            {
                _messages.Enqueue(message);
                if (Interlocked.Increment(ref _calls) == 1) _dismissed.Wait(TimeSpan.FromSeconds(60));
            };

        public string[] Messages => _messages.ToArray();
        public void Dismiss() => _dismissed.Set();
        public void Dispose() => _dismissed.Set();
    }

    private (string Message, bool Disabled, Exception Error) NextErrorStartingWith(string start)
    {
        while (_errors.TryTake(out var error, Wait))
        {
            if (error.Message.StartsWith(start, StringComparison.Ordinal))
                return error;
        }
        Assert.Fail($"no connection error starting '{start}'");
        return default;
    }

    /// <summary>A WebSocket server on the loopback interface that records and answers <c>Register</c>.</summary>
    private sealed class LoopbackStp : IDisposable
    {
        private TcpListener _listener = new(IPAddress.Loopback, 0);
        private int _port;
        private readonly BlockingCollection<JObject> _registers = new();
        private readonly BlockingCollection<string> _answers = new();
        private volatile WebSocket? _socket;
        private volatile TcpClient? _tcp;
        private int _connections;

        public string Url { get; }
        public int Connections => _connections;
        public bool RefuseRegister { get; set; }
        /// <summary>Record registrations and leave them unanswered.</summary>
        public bool HoldRegisters { get; set; }
        public string DefaultSession { get; set; } = SessionAndReconnectTests.DefaultSession;

        /// <summary>The session the server put the next registration in.</summary>
        public string NextAnswer() =>
            _answers.TryTake(out var answer, Wait) ? answer : throw new AssertionException("no answer was sent");

        // A plain TCP listener, so that a test can cut the connection under the WebSocket
        public LoopbackStp()
        {
            _listener.Start();
            _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Url = $"ws://127.0.0.1:{_port}/";
            _ = AcceptAsync(_listener);
        }

        /// <summary>New connections are refused until <see cref="Listen"/>.</summary>
        public void StopListening() => _listener.Stop();

        public void Listen()
        {
            _listener = new TcpListener(IPAddress.Loopback, _port);
            _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _listener.Start();
            _ = AcceptAsync(_listener);
        }

        public JObject NextRegister() =>
            TryNextRegister(Wait) ?? throw new AssertionException("no Register arrived");

        public JObject? TryNextRegister(TimeSpan wait) =>
            _registers.TryTake(out var register, wait) ? register : null;

        public Task SendAsync(string message) =>
            _socket!.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, CancellationToken.None);

        public async Task DropAsync(bool abort)
        {
            if (abort)
                _tcp!.Client.Close(0);
            else
                await _socket!.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "going away", CancellationToken.None);
        }

        private async Task AcceptAsync(TcpListener listener)
        {
            try
            {
                while (true)
                {
                    TcpClient tcp = await listener.AcceptTcpClientAsync();
                    NetworkStream stream = tcp.GetStream();
                    await HandshakeAsync(stream);
                    _tcp = tcp;
                    _socket = WebSocket.CreateFromStream(stream, isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.Zero);
                    Interlocked.Increment(ref _connections);
                    _ = ReceiveAsync(_socket);
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException)
            {
                // The listener was stopped.
            }
        }

        /// <summary>The server's side of the WebSocket opening handshake (RFC 6455, 4.2.2).</summary>
        private static async Task HandshakeAsync(NetworkStream stream)
        {
            var request = new StringBuilder();
            var one = new byte[1];
            while (!request.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                if (await stream.ReadAsync(one) == 0) throw new IOException("closed during the handshake");
                request.Append((char)one[0]);
            }
            string key = request.ToString().Split("\r\n")
                .Single(line => line.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase))
                .Split(':', 2)[1].Trim();
            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                $"Sec-WebSocket-Accept: {accept}\r\n\r\n"));
        }

        private async Task ReceiveAsync(WebSocket socket)
        {
            var buffer = new byte[4096];
            var message = new MemoryStream();
            try
            {
                while (socket.State == WebSocketState.Open)
                {
                    WebSocketReceiveResult received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                    if (received.MessageType == WebSocketMessageType.Close) return;
                    message.Write(buffer, 0, received.Count);
                    if (!received.EndOfMessage) continue;
                    await AnswerAsync(Encoding.UTF8.GetString(message.ToArray()));
                    message.SetLength(0);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or SocketException or IOException)
            {
                // The socket was dropped.
            }
        }

        private async Task AnswerAsync(string text)
        {
            var envelope = JObject.Parse(text);
            if ((string?)envelope["method"] != "Request") return;
            var request = JObject.Parse((string)envelope["params"]!["jsonRequest"]!);
            if ((string?)request["method"] != "Register") return;

            var register = (JObject)request["params"]!;
            string session = (string?)register["sessionId"] ?? DefaultSession;
            var response = new JObject
            {
                ["method"] = "RequestResponse",
                ["params"] = new JObject
                {
                    ["cookie"] = envelope["params"]!["cookie"],
                    ["success"] = !RefuseRegister,
                    ["result"] = RefuseRegister ? RefusalText : session
                }
            };
            _registers.Add(register);
            if (HoldRegisters) return;
            if (!RefuseRegister) _answers.Add(session);
            await SendAsync(response.ToString(Newtonsoft.Json.Formatting.None));
        }

        public void Dispose()
        {
            _listener.Stop();
            _tcp?.Dispose();
        }
    }
}
