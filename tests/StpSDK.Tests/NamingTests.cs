using Newtonsoft.Json.Linq;
using NUnit.Framework;
using StpSDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace StpSDK.Tests;

/// <summary>
/// STP-2048: the naming convention calls and event (STP-1706, STP-1823) of the joined STP 5.12.1
/// contract (sdk-js bb4d027, vendored in TestData/Contract).
/// Every answer and event comes from the engine recording TestData/Naming/stp-naming-answers.json
/// (see its README), fed through the real connector's message pump, so a success=false answer is
/// raised exactly as it would be on a socket. Nothing here is a reply typed by the test; the only
/// changes made in a test are the date-string and stamp-less mutations of a recorded answer.
/// </summary>
[TestFixture]
public class NamingTests
{
    // Read with no date handling, so the recorded strings stay the strings that were recorded.
    private static readonly JObject Fixture = ReadVerbatim(
        Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "Naming", "stp-naming-answers.json"));

    private static readonly JObject Contract = ReadVerbatim(
        Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "Contract", "sketch-thru-plan-api.json"));

    private static JObject ReadVerbatim(string path)
    {
        using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(File.ReadAllText(path)))
        { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
        return JObject.Load(reader);
    }

    private static JObject Step(string name) =>
        (JObject)((JArray)Fixture["steps"]).Single(s => (string)s["name"] == name).DeepClone();

    /// <summary>A NamingChanged a step's peer heard, as a wire message.</summary>
    private static JObject Heard(JObject step, int index) =>
        (JObject)((JArray)step["peerHears"])[index].DeepClone();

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

    /// <summary>The request the SDK sent equals the step's recorded request: method, param names and values.</summary>
    private void AssertSentAsRecorded(JObject step)
    {
        Assert.That(_connector.SentMessages, Is.Not.Empty, "nothing was sent");
        var sent = JObject.Parse(_connector.SentMessages[^1]);
        var want = (JObject)step["request"];
        Assert.That((string)sent["method"], Is.EqualTo((string)want["method"]));
        Assert.That(JToken.DeepEquals(sent["params"], want["params"]), Is.True,
            $"sent {sent["params"]} but the recording sent {want["params"]}");
    }

    /// <summary>Publish with the params a step recorded.</summary>
    private Task<NamingPublishResult> PublishAsIn(JObject step)
    {
        var p = step["request"]["params"];
        return _recognizer.PublishNamingAsync(
            (string)p["target"],
            p["layer"]?.ToObject<NamingCustomization>(),
            (string)p["baseStamp"],
            (bool)p["checkOnly"]);
    }

    private static void AssertNotice(NamingNotice got, JToken want)
    {
        Assert.That(got, Is.Not.Null);
        Assert.That(got.Schema, Is.EqualTo((int)want["schema"]));
        Assert.That(got.Scope, Is.EqualTo((string)want["scope"]));
        Assert.That(got.Stamp, Is.EqualTo((string)want["stamp"]));
        Assert.That(got.BaselineStamp, Is.EqualTo((string)want["baseline_stamp"]));
        var layers = (JArray)want["layers"];
        Assert.That(got.Layers.Select(l => (l.Layer, l.Stamp)),
            Is.EqualTo(layers.Select(l => ((string)l["layer"], (string)l["stamp"]))));
        for (int i = 0; i < layers.Count; i++)
        {
            Assert.That(got.Layers[i].Stored, Is.EqualTo((bool?)layers[i]["stored"]), $"layer {i} stored");
            Assert.That(got.Layers[i].PlanId, Is.EqualTo((string)layers[i]["plan_id"]), $"layer {i} plan_id");
            Assert.That(got.Layers[i].PublishId, Is.EqualTo((string)layers[i]["publish_id"]), $"layer {i} publish_id");
        }
        var lists = (JArray)want["word_lists"];
        Assert.That(got.WordLists.Select(w => w.Name), Is.EqualTo(lists.Select(w => (string)w["name"])));
        for (int i = 0; i < lists.Count; i++)
        {
            Assert.That(got.WordLists[i].IsNew, Is.EqualTo((bool)lists[i]["is_new"]));
            Assert.That(got.WordLists[i].Entries, Is.EqualTo(lists[i]["entries"].Select(t => (string)t)));
            Assert.That(got.WordLists[i].Added, Is.EqualTo(lists[i]["added"].Select(t => (string)t)));
            Assert.That(got.WordLists[i].Removed, Is.EqualTo(lists[i]["removed"].Select(t => (string)t)));
        }
        Assert.That(got.NamingRows.Count, Is.EqualTo(((JArray)want["naming_rows"]).Count));
        Assert.That(got.Registrations.Count, Is.EqualTo(((JArray)want["registrations"]).Count));
        Assert.That(got.Issues.Count, Is.EqualTo(((JArray)want["issues"]).Count));
    }

    private static void AssertEffects(List<NamingLayerEffect> got, JToken want)
    {
        var effects = (JArray)want;
        Assert.That(got.Count, Is.EqualTo(effects.Count));
        static IEnumerable<string> S(JToken t) => t.Select(x => (string)x);
        for (int i = 0; i < effects.Count; i++)
        {
            var e = got[i];
            var we = effects[i];
            Assert.That(e.Layer, Is.EqualTo((string)we["layer"]));
            Assert.That(e.CurrentStamp, Is.EqualTo((string)we["current_stamp"]));
            Assert.That(e.NewStamp, Is.EqualTo((string)we["new_stamp"]));
            Assert.That(e.EffectiveStamp, Is.EqualTo((string)we["effective_stamp"]));
            Assert.That(e.ListsAdded, Is.EqualTo(S(we["lists_added"])));
            Assert.That(e.ListsChanged, Is.EqualTo(S(we["lists_changed"])));
            Assert.That(e.ListsRemoved, Is.EqualTo(S(we["lists_removed"])));
            Assert.That(e.RowsChanged, Is.EqualTo(S(we["rows_changed"])));
            Assert.That(e.WordsAdded, Is.EqualTo(S(we["words_added"])));
            Assert.That(e.WordsRemoved, Is.EqualTo(S(we["words_removed"])));
            Assert.That(e.SessionsReached, Is.EqualTo((int?)we["sessions_reached"]));
        }
    }

    #region GetNaming

    [Test]
    public async Task GetNaming_SendsGetNaming_WithNoParams()
    {
        var step = Step("get");
        _connector.Answer(step);
        await _recognizer.GetNamingAsync();

        AssertSentAsRecorded(step);
    }

    [Test]
    public async Task GetNaming_DecodesTheNotice()
    {
        // The engine's scope is the session id; its layers are global, plan and session.
        var step = Step("get");
        _connector.Answer(step);
        var got = await _recognizer.GetNamingAsync();

        AssertNotice(got, step["result"]);
        Assert.That(got.Scope, Is.EqualTo("sample-session-1"));
    }

    [Test]
    public async Task GetNaming_DecodesAPlanLayerNotYetStored()
    {
        var step = Step("get, plan publish pending");
        _connector.Answer(step);
        var got = await _recognizer.GetNamingAsync();

        AssertNotice(got, step["result"]);
        var plan = got.Layers.Single(l => l.Layer == "plan");
        Assert.That(plan.Stored, Is.False);
        Assert.That(plan.PlanId, Is.EqualTo("sample-plan-2"));
        Assert.That(plan.PublishId, Is.EqualTo("vPUBLISH1"));
    }

    [Test]
    public async Task GetNaming_KeepsDateLookingStringsVerbatim()
    {
        // The recording holds no time; this puts one in a layer stamp to show the answer is not
        // re-parsed with date handling (it would come back as another format).
        var step = Step("get");
        step["result"]["layers"][0]["stamp"] = "2026-12-25T10:30:01.0000000Z";
        _connector.Answer(step);
        var got = await _recognizer.GetNamingAsync();

        Assert.That(got.Layers[0].Stamp, Is.EqualTo("2026-12-25T10:30:01.0000000Z"));
    }

    #endregion

    #region PublishNaming

    [Test]
    public async Task PublishNaming_SendsTheRecordedParams()
    {
        foreach (var name in new[] { "publish plan", "publish plan, stale base", "publish plan, check only" })
        {
            var step = Step(name);
            _connector.Answer(step);
            await PublishAsIn(step);

            AssertSentAsRecorded(step);
        }
    }

    [Test]
    public async Task PublishNaming_NullLayer_SendsTheEmptyLayer()
    {
        // The contract: "null or absent is the empty layer (removes the target's customizations)".
        // The SDK's request serializer leaves null members out, so it is sent absent, as recorded.
        var step = Step("publish global, no layer");
        _connector.Answer(step);
        var got = await _recognizer.PublishNamingAsync(NamingTarget.Global, null, null);

        AssertSentAsRecorded(step);
        Assert.That(got.Status, Is.EqualTo(NamingPublishStatus.Applied));
        Assert.That(got.Target, Is.EqualTo(NamingTarget.Global));
        AssertNotice(got.Notice, step["result"]["notice"]);
        AssertEffects(got.Effects, step["result"]["effects"]);
        Assert.That(got.Effects.Single().SessionsReached, Is.EqualTo(0));
        Assert.That((JArray)step["peerHears"], Is.Empty, "the engine raised no NamingChanged for it");
    }

    [Test]
    public async Task PublishNaming_Applied_DecodesStatusNoticeAndEffects()
    {
        var step = Step("publish plan");
        _connector.Answer(step);
        var got = await PublishAsIn(step);
        var want = step["result"];

        Assert.That(got.Status, Is.EqualTo(NamingPublishStatus.Applied));
        Assert.That(got.IsApplied, Is.True);
        Assert.That(got.Target, Is.EqualTo((string)want["target"]));
        Assert.That(got.Message, Is.Null);
        AssertNotice(got.Notice, want["notice"]);
        AssertEffects(got.Effects, want["effects"]);
    }

    [Test]
    public async Task PublishNaming_Refused_IsReturned_NotThrown()
    {
        // success=false, but the result still carries the status, message and notice.
        var step = Step("publish plan, no scenario");
        Assert.That((bool)step["success"], Is.False);
        _connector.Answer(step);

        NamingPublishResult got = null;
        Assert.DoesNotThrowAsync(async () => got = await PublishAsIn(step));
        var want = step["result"];

        Assert.That(got.Status, Is.EqualTo(NamingPublishStatus.Refused));
        Assert.That(got.IsApplied, Is.False);
        Assert.That(got.Message, Is.EqualTo((string)want["message"]));
        AssertNotice(got.Notice, want["notice"]);
        Assert.That(got.Effects, Is.Empty);
    }

    [Test]
    public async Task PublishNaming_StaleBase_IsReturned_NotThrown()
    {
        var step = Step("publish plan, stale base");
        Assert.That((bool)step["success"], Is.False);
        _connector.Answer(step);

        NamingPublishResult got = null;
        Assert.DoesNotThrowAsync(async () => got = await PublishAsIn(step));
        var want = step["result"];

        Assert.That(got.Status, Is.EqualTo(NamingPublishStatus.StaleBase));
        Assert.That(got.IsApplied, Is.False);
        Assert.That(got.Message, Is.EqualTo((string)want["message"]));
        AssertNotice(got.Notice, want["notice"]);
        Assert.That(got.Effects, Is.Empty);
    }

    [Test]
    public async Task PublishNaming_CheckOnly_DecodesWhatWouldChange()
    {
        var step = Step("publish plan, check only");
        _connector.Answer(step);
        var got = await PublishAsIn(step);
        var want = step["result"];

        Assert.That(got.Status, Is.EqualTo(NamingPublishStatus.CheckOnly));
        Assert.That(got.IsApplied, Is.False);
        AssertNotice(got.Notice, want["notice"]);
        AssertEffects(got.Effects, want["effects"]);
        Assert.That(got.Effects.Single().WordsRemoved, Is.EqualTo(new[] { "MISCELLANEOUSDESIGNATORS: CAT" }));
    }

    [Test]
    public async Task PublishNaming_ToleratesTheUndeclaredSchemaProperty()
    {
        // The engine's publish answers carry "schema", which the contract's NamingPublishResult does
        // not declare (the vendored contract is left as it is). The client must read past it.
        var declared = ((JObject)Contract.SelectToken("$..schemas.NamingPublishResult.properties"))
            .Properties().Select(p => p.Name);
        Assert.That(declared, Does.Not.Contain("schema"));
        var step = Step("publish plan");
        Assert.That((int)step["result"]["schema"], Is.EqualTo(1));
        _connector.Answer(step);

        NamingPublishResult got = null;
        Assert.DoesNotThrowAsync(async () => got = await PublishAsIn(step));
        Assert.That(got.Status, Is.EqualTo(NamingPublishStatus.Applied));
    }

    #endregion

    #region NamingChanged

    [Test]
    public void NamingChanged_IsDispatched()
    {
        // The applied plan publish raised two notices: before the store took the write, then after.
        var step = Step("publish plan");
        var got = new List<NamingNotice>();
        _recognizer.OnNamingChanged += n => got.Add(n);

        _connector.SimulateMessage(Heard(step, 0).ToString());
        _connector.SimulateMessage(Heard(step, 1).ToString());

        Assert.That(got.Count, Is.EqualTo(2));
        AssertNotice(got[0], step["peerHears"][0]["params"]);
        AssertNotice(got[1], step["peerHears"][1]["params"]);
        Assert.That(got.Select(n => n.Layers.Single(l => l.Layer == "plan").Stored), Is.EqualTo(new bool?[] { false, true }));
    }

    [Test]
    public void NamingChanged_WithoutAStamp_IsDropped()
    {
        var heard = Heard(Step("publish plan"), 0);
        ((JObject)heard["params"]).Remove("stamp");
        int calls = 0;
        _recognizer.OnNamingChanged += _ => calls++;

        _connector.SimulateMessage(heard.ToString());
        _connector.SimulateMessage(new JObject { ["method"] = "NamingChanged", ["params"] = new JArray(heard["params"]) }.ToString());

        Assert.That(calls, Is.EqualTo(0));
    }

    [Test]
    public void NamingChanged_KeepsDateLookingStringsVerbatim()
    {
        var heard = Heard(Step("publish plan"), 0);
        heard["params"]["word_lists"][0]["entries"][0] = "2026-12-25T10:30:01.0000000Z";
        NamingNotice got = null;
        _recognizer.OnNamingChanged += n => got = n;

        _connector.SimulateMessage(heard.ToString());

        Assert.That(got?.WordLists[0].Entries[0], Is.EqualTo("2026-12-25T10:30:01.0000000Z"));
    }

    [Test]
    public void WhenNamingChanged_CarriesTheEvent()
    {
        var step = Step("publish plan");
        var seen = new List<bool?>();
        using var s = _recognizer.WhenNamingChanged.Subscribe(e => seen.Add(e.Notice.Layers.Single(l => l.Layer == "plan").Stored));

        _connector.SimulateMessage(Heard(step, 0).ToString());
        _connector.SimulateMessage(Heard(step, 1).ToString());

        Assert.That(seen, Is.EqualTo(new bool?[] { false, true }));
    }

    [Test]
    public async Task NoHandler_DoesNotSubscribeNamingChanged()
    {
        // For an engine that does not know the event name: a client that attaches no naming handler
        // registers exactly as it did before.
        var reg = new RegistrationCapturingConnector();
        using var recognizer = new StpRecognizer(reg);
        recognizer.OnSymbolAdded += (_, _, _) => { };
        await recognizer.RegisterAsync("test");

        Assert.That(reg.LastSolvables, Is.Not.Empty);
        Assert.That(reg.LastSolvables, Does.Not.Contain("NamingChanged"));
    }

    [Test]
    public async Task Handler_And_Stream_SubscribeNamingChanged()
    {
        var reg = new RegistrationCapturingConnector();
        using var recognizer = new StpRecognizer(reg);
        recognizer.OnNamingChanged += _ => { };
        await recognizer.RegisterAsync("test");
        Assert.That(reg.LastSolvables, Does.Contain("NamingChanged"));

        var reg2 = new RegistrationCapturingConnector();
        using var recognizer2 = new StpRecognizer(reg2);
        using var s = recognizer2.WhenNamingChanged.Subscribe(_ => { });
        await recognizer2.RegisterAsync("test");
        Assert.That(reg2.LastSolvables, Does.Contain("NamingChanged"));
    }

    #endregion
}
