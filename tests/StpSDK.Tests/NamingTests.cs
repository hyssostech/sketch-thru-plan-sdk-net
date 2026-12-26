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
/// NOT ENGINE OUTPUT: every answer and event here is one of the contract's own examples, read from
/// the vendored contract file at test time (the examples are marked illustrative, stamps invented).
/// They stand in until the engine recording of the final 5.12.1 head arrives. Nothing is typed by
/// the test: the only derived value is each answer's success flag, which the contract text fixes
/// ("success is true for applied and check_only, false for stale_base and refused").
/// </summary>
[TestFixture]
public class NamingTests
{
    private static readonly JObject Contract = ReadVerbatim(
        Path.Combine(TestContext.CurrentContext.TestDirectory, "TestData", "Contract", "sketch-thru-plan-api.json"));

    private static JObject ReadVerbatim(string path)
    {
        using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(File.ReadAllText(path)))
        { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
        return JObject.Load(reader);
    }

    /// <summary>A contract example of a method, by the start of its name.</summary>
    private static JObject Example(string method, string name) =>
        (JObject)((JArray)((JArray)Contract["methods"]).Single(m => (string)m["name"] == method)["examples"])
            .Single(e => ((string)e["name"]).StartsWith(name, StringComparison.Ordinal));

    private static JObject GetNamingPending => Example("GetNaming", "GetNaming, a plan publish the store has not taken yet");
    private static JObject GetNamingPlain => Example("GetNaming", "GetNaming (illustrative)");
    private static JObject PublishApplied => Example("PublishNaming", "PublishNaming (illustrative)");
    private static JObject PublishRefused => Example("PublishNaming", "PublishNaming refused with no active scenario");

    /// <summary>The example's answer as the connector receives it.</summary>
    private static JObject AnswerOf(JObject example)
    {
        var value = example["result"]["value"].DeepClone();
        string status = (string)value["status"];
        bool success = status == null || status == NamingPublishStatus.Applied || status == NamingPublishStatus.CheckOnly;
        return new JObject { ["success"] = success, ["result"] = value };
    }

    private static JToken ParamOf(JObject example, string name) =>
        ((JArray)example["params"]).Single(p => (string)p["name"] == name)["value"];

    /// <summary>The NamingChanged the applied publish example observed, as a wire message.</summary>
    private static JObject ObservedNamingChanged()
    {
        var observed = (JObject)((JArray)PublishApplied["x-stpEventsObserved"]).Single(e => (string)e["event"] == "NamingChanged");
        return new JObject { ["method"] = "NamingChanged", ["params"] = observed["params"].DeepClone() };
    }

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

    private JObject Sent()
    {
        Assert.That(_connector.SentMessages, Is.Not.Empty, "nothing was sent");
        return JObject.Parse(_connector.SentMessages[^1]);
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

    #region GetNaming

    [Test]
    public async Task GetNaming_SendsGetNaming_WithNoParams()
    {
        _connector.Answer(AnswerOf(GetNamingPlain));
        await _recognizer.GetNamingAsync();

        var sent = Sent();
        Assert.That((string)sent["method"], Is.EqualTo("GetNaming"));
        Assert.That(sent["params"] == null || !sent["params"].HasValues, Is.True, $"sent params {sent["params"]}");
    }

    [Test]
    public async Task GetNaming_DecodesTheNotice()
    {
        _connector.Answer(AnswerOf(GetNamingPlain));
        var got = await _recognizer.GetNamingAsync();

        AssertNotice(got, GetNamingPlain["result"]["value"]);
    }

    [Test]
    public async Task GetNaming_DecodesAPlanLayerNotYetStored()
    {
        _connector.Answer(AnswerOf(GetNamingPending));
        var got = await _recognizer.GetNamingAsync();

        AssertNotice(got, GetNamingPending["result"]["value"]);
        var plan = got.Layers.Single(l => l.Layer == NamingTarget.Plan);
        Assert.That(plan.Stored, Is.False);
        Assert.That(plan.PlanId, Is.EqualTo("0f3c9a52-6d1e-4b7a-9c2e-5a8d41f07b63"));
    }

    [Test]
    public async Task GetNaming_KeepsDateLookingStringsVerbatim()
    {
        // The examples hold no time; this puts one in a layer stamp to show the answer is not
        // re-parsed with date handling (it would come back as another format).
        var answer = AnswerOf(GetNamingPlain);
        answer["result"]["layers"][0]["stamp"] = "2026-12-25T10:30:01.0000000Z";
        _connector.Answer(answer);
        var got = await _recognizer.GetNamingAsync();

        Assert.That(got.Layers[0].Stamp, Is.EqualTo("2026-12-25T10:30:01.0000000Z"));
    }

    #endregion

    #region PublishNaming

    private Task<NamingPublishResult> PublishAsIn(JObject example) =>
        _recognizer.PublishNamingAsync(
            (string)ParamOf(example, "target"),
            ParamOf(example, "layer").ToObject<NamingCustomization>(),
            (string)ParamOf(example, "baseStamp"),
            (bool)ParamOf(example, "checkOnly"));

    [Test]
    public async Task PublishNaming_SendsTheContractParams()
    {
        _connector.Answer(AnswerOf(PublishApplied));
        await PublishAsIn(PublishApplied);

        var sent = Sent();
        Assert.That((string)sent["method"], Is.EqualTo("PublishNaming"));
        var want = new JObject(((JArray)PublishApplied["params"]).Select(p => new JProperty((string)p["name"], p["value"])));
        Assert.That(JToken.DeepEquals(sent["params"], want), Is.True, $"sent {sent["params"]} but the example sends {want}");
    }

    [Test]
    public async Task PublishNaming_NullLayer_SendsTheEmptyLayer()
    {
        // The contract: "null or absent is the empty layer (removes the target's customizations)".
        // The SDK's request serializer leaves null members out, so it is sent absent.
        _connector.Answer(AnswerOf(PublishApplied));
        await _recognizer.PublishNamingAsync(NamingTarget.Global, null, null);

        var p = Sent()["params"];
        Assert.That(p?["layer"] == null || p["layer"].Type == JTokenType.Null, Is.True, $"sent {p}");
        Assert.That((string)p["target"], Is.EqualTo("global"));
        Assert.That((string)p["baseStamp"], Is.EqualTo(""));
        Assert.That((bool)p["checkOnly"], Is.False);
    }

    [Test]
    public async Task PublishNaming_Applied_DecodesStatusNoticeAndEffects()
    {
        _connector.Answer(AnswerOf(PublishApplied));
        var got = await PublishAsIn(PublishApplied);
        var want = PublishApplied["result"]["value"];

        Assert.That(got.Status, Is.EqualTo(NamingPublishStatus.Applied));
        Assert.That(got.IsApplied, Is.True);
        Assert.That(got.Target, Is.EqualTo((string)want["target"]));
        AssertNotice(got.Notice, want["notice"]);
        var e = got.Effects.Single();
        var we = want["effects"][0];
        Assert.That(e.Layer, Is.EqualTo((string)we["layer"]));
        Assert.That(e.CurrentStamp, Is.EqualTo((string)we["current_stamp"]));
        Assert.That(e.NewStamp, Is.EqualTo((string)we["new_stamp"]));
        Assert.That(e.EffectiveStamp, Is.EqualTo((string)we["effective_stamp"]));
        Assert.That(e.ListsChanged, Is.EqualTo(we["lists_changed"].Select(t => (string)t)));
        Assert.That(e.WordsAdded, Is.EqualTo(we["words_added"].Select(t => (string)t)));
    }

    [Test]
    public async Task PublishNaming_Refused_IsReturned_NotThrown()
    {
        // success=false, but the contract says the result still carries the status, message and notice.
        var answer = AnswerOf(PublishRefused);
        Assert.That((bool)answer["success"], Is.False);
        _connector.Answer(answer);

        NamingPublishResult got = null;
        Assert.DoesNotThrowAsync(async () => got = await PublishAsIn(PublishRefused));
        var want = PublishRefused["result"]["value"];

        Assert.That(got.Status, Is.EqualTo(NamingPublishStatus.Refused));
        Assert.That(got.IsApplied, Is.False);
        Assert.That(got.Message, Is.EqualTo((string)want["message"]));
        AssertNotice(got.Notice, want["notice"]);
        Assert.That(got.Effects, Is.Empty);
    }

    #endregion

    #region NamingChanged

    [Test]
    public void NamingChanged_IsDispatched()
    {
        var heard = ObservedNamingChanged();
        NamingNotice got = null;
        _recognizer.OnNamingChanged += n => got = n;

        _connector.SimulateMessage(heard.ToString());

        AssertNotice(got, heard["params"]);
    }

    [Test]
    public void NamingChanged_WithoutAStamp_IsDropped()
    {
        var heard = ObservedNamingChanged();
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
        var heard = ObservedNamingChanged();
        heard["params"]["word_lists"][0]["entries"][0] = "2026-12-25T10:30:01.0000000Z";
        NamingNotice got = null;
        _recognizer.OnNamingChanged += n => got = n;

        _connector.SimulateMessage(heard.ToString());

        Assert.That(got?.WordLists[0].Entries[0], Is.EqualTo("2026-12-25T10:30:01.0000000Z"));
    }

    [Test]
    public void WhenNamingChanged_CarriesTheEvent()
    {
        var heard = ObservedNamingChanged();
        var seen = new List<string>();
        using var s = _recognizer.WhenNamingChanged.Subscribe(e => seen.Add(e.Notice.Stamp));

        _connector.SimulateMessage(heard.ToString());

        Assert.That(seen, Is.EqualTo(new[] { (string)heard["params"]["stamp"] }));
    }

    [Test]
    public async Task NoHandler_DoesNotSubscribeNamingChanged()
    {
        // Engines before 5.12.1 do not know the name: a client that attaches no naming handler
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
