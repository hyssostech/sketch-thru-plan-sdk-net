using Microsoft.Extensions.Logging;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using StpSDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace StpSDK.Tests;

/// <summary>
/// STP-2048: the saved views of a plan and of the Shared library (STP-1821; contract shapes of
/// sdk-js 25d1dc0, not yet pinned). Every answer comes from the recorded fixture
/// TestData/Views/stp-view-answers.json (see its README), fed through the real connector's message
/// pump, so a success=false answer is raised exactly as it would be on a socket. Nothing here is a
/// reply typed by the test.
/// </summary>
[TestFixture]
public class SavedViewTests
{
    // Read with no date handling, so the recorded times stay the strings that were recorded.
    private static readonly JObject Fixture = ReadVerbatim(
        Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "Views", "stp-view-answers.json"));

    private static JObject ReadVerbatim(string path)
    {
        using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(File.ReadAllText(path)))
        { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
        return JObject.Load(reader);
    }

    private static JObject Step(string name) =>
        (JObject)((JArray)Fixture["steps"]).Single(s => (string)s["name"] == name);

    private RecordedAnswerConnector _connector;
    private StpRecognizer _recognizer;

    [SetUp]
    public void Setup()
    {
        _connector = new RecordedAnswerConnector();
        _recognizer = new StpRecognizer(_connector);
    }

    [TearDown]
    public void TearDown()
    {
        _recognizer.Dispose();
        _connector.Dispose();
    }

    /// <summary>The view param a step sent, as the SDK input type.</summary>
    private static SavedViewInput InputOf(JObject step)
    {
        var v = (JObject)step["request"]["params"]["view"];
        return new SavedViewInput { Id = (string)v["id"], Name = (string)v["name"], Filter = (JObject)v["filter"] };
    }

    /// <summary>The request the SDK sent equals the step's recorded request: method, param names and values.</summary>
    private void AssertSentAsRecorded(JObject step)
    {
        var sent = JObject.Parse(_connector.SentMessages[^1]);
        var want = (JObject)step["request"];
        Assert.That(sent["method"]?.ToString(), Is.EqualTo(want["method"].ToString()));
        Assert.That(JToken.DeepEquals(sent["params"], want["params"]), Is.True,
            $"sent {sent["params"]} but the recording sent {want["params"]}");
    }

    private static void AssertView(SavedView got, JToken want)
    {
        if (want.Type == JTokenType.Null) { Assert.That(got, Is.Null); return; }
        Assert.That(got, Is.Not.Null);
        Assert.That(got.Id, Is.EqualTo((string)want["id"]));
        Assert.That(got.Name, Is.EqualTo((string)want["name"]));
        Assert.That(got.Author, Is.EqualTo((string)want["author"]));
        Assert.That(got.Stamp, Is.EqualTo((string)want["stamp"]));
        Assert.That(got.Written, Is.EqualTo((string)want["written"]), "written is a string on the wire and must not be reformatted");
        Assert.That(JToken.DeepEquals(got.Filter, want["filter"]), Is.True, "the filter entry is kept raw, as sent");
    }

    #region Requests and answers

    [Test]
    public async Task AddPlanView_SendsTheView_AndReadsTheResult()
    {
        var step = Step("add");
        _connector.Answer(step);

        var r = await _recognizer.AddPlanViewAsync(InputOf(step));

        AssertSentAsRecorded(step);
        Assert.That(r.Status, Is.EqualTo(PlanViewStatus.Done));
        Assert.That(r.IsDone, Is.True);
        Assert.That(r.Message, Is.Null);
        AssertView(r.View, step["result"]["view"]);
    }

    [Test]
    public async Task GetPlanViews_ReadsTheList()
    {
        var step = Step("get");
        _connector.Answer(step);

        var views = await _recognizer.GetPlanViewsAsync();

        AssertSentAsRecorded(step);
        Assert.That(views, Has.Count.EqualTo(((JArray)step["result"]).Count));
        AssertView(views[0], step["result"][0]);
    }

    [TestCase("update")]
    [TestCase("update, stale")]
    public async Task UpdatePlanView_SendsViewAndBaseStamp(string name)
    {
        var step = Step(name);
        _connector.Answer(step);

        var r = await _recognizer.UpdatePlanViewAsync(InputOf(step), (string)step["request"]["params"]["baseStamp"]);

        AssertSentAsRecorded(step);
        Assert.That(r.Status, Is.EqualTo((string)step["result"]["status"]));
        Assert.That(r.Message, Is.EqualTo((string)step["result"]["message"]));
        Assert.That(r.IsDone, Is.EqualTo(name == "update"));
        AssertView(r.View, step["result"]["view"]);
    }

    [Test]
    public void UpdatePlanView_BlankStamp_IsRaisedWithTheEnginesReason()
    {
        // Q826: a missing baseStamp answers success=false; the connector raises it.
        var step = Step("update, blank stamp");
        _connector.Answer(step);

        var ex = Assert.ThrowsAsync<StpException>(async () =>
            await _recognizer.UpdatePlanViewAsync(InputOf(step), (string)step["request"]["params"]["baseStamp"]));

        AssertSentAsRecorded(step);
        Assert.That(ex.Message, Does.Contain((string)step["result"]));
    }

    [TestCase("delete")]
    [TestCase("delete, gone")]
    public async Task DeletePlanView_SendsIdAndBaseStamp(string name)
    {
        var step = Step(name);
        _connector.Answer(step);
        var p = step["request"]["params"];

        var r = await _recognizer.DeletePlanViewAsync((string)p["id"], (string)p["baseStamp"]);

        AssertSentAsRecorded(step);
        Assert.That(r.Status, Is.EqualTo((string)step["result"]["status"]));
        Assert.That(r.Message, Is.EqualTo((string)step["result"]["message"]));
        Assert.That(r.View, Is.Null);
    }

    [TestCase("publish")]
    [TestCase("publish, name taken")]
    [TestCase("publish, plan only")]
    public async Task PublishSharedView_SendsViewAndBaseStamp(string name)
    {
        var step = Step(name);
        _connector.Answer(step);

        var r = await _recognizer.PublishSharedViewAsync(InputOf(step), (string)step["request"]["params"]["baseStamp"]);

        AssertSentAsRecorded(step);
        Assert.That(r.Status, Is.EqualTo((string)step["result"]["status"]));
        Assert.That(r.Message, Is.EqualTo((string)step["result"]["message"]));
        Assert.That(r.IsDone, Is.EqualTo(name == "publish"));
        AssertView(r.View, step["result"]["view"]);
    }

    [Test]
    public async Task PublishSharedView_NewView_SendsABlankStamp()
    {
        // The recorded publish of a new view sends baseStamp "" - present, not omitted.
        var step = Step("publish");
        Assert.That((string)step["request"]["params"]["baseStamp"], Is.EqualTo(""));
        _connector.Answer(step);

        await _recognizer.PublishSharedViewAsync(InputOf(step));

        AssertSentAsRecorded(step);
    }

    [Test]
    public async Task ListSharedViews_ReadsTheLibrary()
    {
        var step = Step("list");
        _connector.Answer(step);

        var lib = await _recognizer.ListSharedViewsAsync();

        AssertSentAsRecorded(step);
        Assert.That(lib.Available, Is.True);
        Assert.That(lib.Reason, Is.Null);
        Assert.That(lib.Views, Has.Count.EqualTo(((JArray)step["result"]["views"]).Count));
        AssertView(lib.Views[0], step["result"]["views"][0]);
    }

    [Test]
    public async Task DeleteSharedView_SendsIdAndBaseStamp()
    {
        var step = Step("delete shared");
        _connector.Answer(step);
        var p = step["request"]["params"];

        var r = await _recognizer.DeleteSharedViewAsync((string)p["id"], (string)p["baseStamp"]);

        AssertSentAsRecorded(step);
        Assert.That(r.Status, Is.EqualTo(SharedViewStatus.Done));
        Assert.That(r.View, Is.Null);
    }

    [Test]
    public void EveryRecordedStep_IsCovered()
    {
        // A step added to the recording without a test here fails this.
        var covered = new[] { "add", "get", "update", "update, stale", "update, blank stamp", "delete", "delete, gone",
            "publish", "publish, name taken", "publish, plan only", "list", "delete shared" };
        Assert.That(((JArray)Fixture["steps"]).Select(s => (string)s["name"]), Is.EquivalentTo(covered));
    }

    [Test]
    public void StatusConstants_AreTheRecordedStatuses()
    {
        string[] Consts(Type t) => t.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()).ToArray();
        Assert.That(Consts(typeof(PlanViewStatus)), Is.EquivalentTo(Fixture["planStatuses"].Values<string>()));
        Assert.That(Consts(typeof(SharedViewStatus)), Is.EquivalentTo(Fixture["sharedStatuses"].Values<string>()));
    }

    [Test]
    public async Task SavedView_SentBackAsInput_KeepsIdNameAndFilter()
    {
        // The contract: a SavedView can be sent back as it was read.
        var get = Step("get");
        _connector.Answer(get);
        var read = (await _recognizer.GetPlanViewsAsync())[0];

        var input = SavedViewInput.From(read);

        Assert.That((input.Id, input.Name), Is.EqualTo((read.Id, read.Name)));
        Assert.That(JToken.DeepEquals(input.Filter, read.Filter), Is.True);
    }

    #endregion

    #region Events

    [Test]
    public void PlanViewAdded_IsDispatched()
    {
        var heard = (JObject)Step("add")["peerHears"][0];
        var p = heard["params"];
        (string poid, SavedView view, bool isUndo, string batchId)? got = null;
        _recognizer.OnPlanViewAdded += (poid, view, isUndo, batchId) => got = (poid, view, isUndo, batchId);

        _connector.SimulateMessage(heard.ToString());

        Assert.That(got, Is.Not.Null);
        Assert.That(got.Value.poid, Is.EqualTo((string)p["poid"]));
        AssertView(got.Value.view, p["view"]);
        Assert.That(got.Value.isUndo, Is.EqualTo((bool)p["isUndo"]));
        Assert.That(got.Value.batchId, Is.EqualTo((string)p["batchId"]));
    }

    [Test]
    public void PlanViewModified_IsDispatched()
    {
        var heard = (JObject)Step("update")["peerHears"][0];
        var p = heard["params"];
        (string poid, SavedView view, bool isUndo, string batchId)? got = null;
        _recognizer.OnPlanViewModified += (poid, view, isUndo, batchId) => got = (poid, view, isUndo, batchId);

        _connector.SimulateMessage(heard.ToString());

        Assert.That(got, Is.Not.Null);
        Assert.That(got.Value.poid, Is.EqualTo((string)p["poid"]));
        AssertView(got.Value.view, p["view"]);
        Assert.That(got.Value.isUndo, Is.False);
        Assert.That(got.Value.batchId, Is.Null);
    }

    [Test]
    public void PlanViewDeleted_IsDispatched()
    {
        var heard = (JObject)Step("delete")["peerHears"][0];
        var p = heard["params"];
        (string poid, bool isUndo, string batchId)? got = null;
        _recognizer.OnPlanViewDeleted += (poid, isUndo, batchId) => got = (poid, isUndo, batchId);

        _connector.SimulateMessage(heard.ToString());

        Assert.That(got, Is.EqualTo(((string)p["poid"], (bool)p["isUndo"], (string)p["batchId"])));
    }

    [TestCase("publish")]
    [TestCase("delete shared")]
    public void SharedViewChanged_IsDispatched(string name)
    {
        var heard = (JObject)Step(name)["peerHears"][0];
        var p = heard["params"];
        (string action, string id, SavedView view)? got = null;
        _recognizer.OnSharedViewChanged += (action, id, view) => got = (action, id, view);

        _connector.SimulateMessage(heard.ToString());

        Assert.That(got, Is.Not.Null);
        Assert.That(got.Value.action, Is.EqualTo((string)p["action"]));
        Assert.That(got.Value.id, Is.EqualTo((string)p["id"]));
        AssertView(got.Value.view, p["view"]);
    }

    [Test]
    public void ViewEvents_KeepDateLookingStringsVerbatim_InsideTheFilter()
    {
        // The recording's filters hold no time; this adds one to a recorded event to show the
        // filter is not re-parsed with date handling (it would come back as another format).
        var heard = (JObject)Step("add")["peerHears"][0].DeepClone();
        heard["params"]["view"]["filter"]["filter"]["value"] = "2026-12-25T10:30:01.0000000Z";
        SavedView got = null;
        _recognizer.OnPlanViewAdded += (_, view, _, _) => got = view;

        _connector.SimulateMessage(heard.ToString());

        Assert.That((string)got.Filter["filter"]["value"], Is.EqualTo("2026-12-25T10:30:01.0000000Z"));
        Assert.That(got.Written, Is.EqualTo("2026-12-25T10:30:01.0000000Z"));
    }

    [Test]
    public void WhenStreams_CarryTheViewEvents()
    {
        var seen = new List<string>();
        using var a = _recognizer.WhenPlanViewAdded.Subscribe(e => seen.Add("added " + e.Poid + " " + e.View.Stamp));
        using var m = _recognizer.WhenPlanViewModified.Subscribe(e => seen.Add("modified " + e.Poid + " " + e.View.Stamp));
        using var d = _recognizer.WhenPlanViewDeleted.Subscribe(e => seen.Add("deleted " + e.Poid));
        using var s = _recognizer.WhenSharedViewChanged.Subscribe(e => seen.Add("shared " + e.Action + " " + e.Id));

        foreach (var name in new[] { "add", "update", "delete", "publish", "delete shared" })
            _connector.SimulateMessage(Step(name)["peerHears"][0].ToString());

        Assert.That(seen, Is.EqualTo(new[] { "added v1 vSTAMP1", "modified v1 vSTAMP2", "deleted v1", "shared added s1", "shared deleted s1" }));
    }

    #endregion

    #region Subscription

    private static readonly string[] ViewEvents = { "PlanViewAdded", "PlanViewModified", "PlanViewDeleted", "SharedViewChanged" };

    [Test]
    public async Task NoHandler_SubscribesToNoViewEvent()
    {
        // Engines before 5.12.1 do not know these names: a client that attaches no view handler
        // must register exactly as it did before.
        var reg = new RegistrationCapturingConnector();
        using var recognizer = new StpRecognizer(reg);
        recognizer.OnSymbolAdded += (_, _, _) => { };
        recognizer.OnTaskEventAdded += (_, _, _) => { };
        await recognizer.RegisterAsync("test");

        Assert.That(reg.LastSolvables, Is.Not.Empty);
        Assert.That(reg.LastSolvables.Intersect(ViewEvents), Is.Empty);
    }

    [Test]
    public async Task EachHandler_SubscribesItsOwnEvent()
    {
        var reg = new RegistrationCapturingConnector();
        using var recognizer = new StpRecognizer(reg);
        recognizer.OnPlanViewAdded += (_, _, _, _) => { };
        recognizer.OnPlanViewModified += (_, _, _, _) => { };
        recognizer.OnPlanViewDeleted += (_, _, _) => { };
        recognizer.OnSharedViewChanged += (_, _, _) => { };
        await recognizer.RegisterAsync("test");

        Assert.That(reg.LastSolvables.Intersect(ViewEvents), Is.EquivalentTo(ViewEvents));
    }

    [Test]
    public async Task WhenStreams_SubscribeTheirViewEvents()
    {
        var reg = new RegistrationCapturingConnector();
        using var recognizer = new StpRecognizer(reg);
        using var a = recognizer.WhenPlanViewAdded.Subscribe(_ => { });
        using var m = recognizer.WhenPlanViewModified.Subscribe(_ => { });
        using var d = recognizer.WhenPlanViewDeleted.Subscribe(_ => { });
        using var s = recognizer.WhenSharedViewChanged.Subscribe(_ => { });
        await recognizer.RegisterAsync("test");

        Assert.That(reg.LastSolvables.Intersect(ViewEvents), Is.EquivalentTo(ViewEvents));
    }

    #endregion
}

/// <summary>
/// Answers each request with a recorded step, run through the real <see cref="StpJsonRpcConnector"/>
/// message pump (never connected), so the recognizer gets exactly what a socket would give it:
/// the verbatim result string, or the <see cref="StpException"/> a success=false answer raises.
/// </summary>
internal sealed class RecordedAnswerConnector : IStpConnector
{
    public event StpMessageReceivedDelegate OnMessage;
    public event StpConnectionErrorDelegate OnConnectionError { add { } remove { } }

    public ILogger Logger => null;
    public string Name => "recorded";
    public string BaseName => "recorded";
    public bool Connected => true;

    public List<string> SentMessages { get; } = new();
    private JObject _next;

    public void Answer(JObject step) => _next = step;
    public void SimulateMessage(string json) => OnMessage?.Invoke(json);

    public Task<bool> ConnectAsync(string url, int secondsToRetry = 0, CancellationToken ct = default) => Task.FromResult(true);
    public Task<string> RegisterAsync(string serviceName, List<string> solvables, string machineId = null, string sessionId = null, CancellationToken ct = default)
        => Task.FromResult("session");
    public void Disconnect() { }
    public void Send(string jsonMessage) => SentMessages.Add(jsonMessage);

    public Task<string> SendRequestAsync(string jsonMessage, int cookie, int timeoutMs = 30000, CancellationToken ct = default)
    {
        SentMessages.Add(jsonMessage);
        var step = _next ?? throw new InvalidOperationException("no recorded answer queued");
        _next = null;

        // Never connects: the url is inert and must not be a port the user's own STP binds.
        var real = new StpJsonRpcConnector(null, "ws://127.0.0.1:1/");
        var pending = typeof(StpJsonRpcConnector)
            .GetField("_pendingRequests", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(real);
        var tcs = new TaskCompletionSource<string>();
        pending.GetType().GetMethod("TryAdd").Invoke(pending, new object[] { cookie, tcs });

        var answer = new JObject
        {
            ["method"] = "RequestResponse",
            ["params"] = new JObject { ["cookie"] = cookie, ["success"] = step["success"], ["result"] = step["result"] },
        };
        typeof(StpJsonRpcConnector)
            .GetMethod("ProcessMessageAsync", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(real, new object[] { answer.ToString(Newtonsoft.Json.Formatting.None) });
        return tcs.Task;
    }

    public void Dispose() { }
}
