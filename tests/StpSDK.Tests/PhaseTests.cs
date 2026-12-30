using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using StpSDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace StpSDK.Tests;

/// <summary>
/// STP-2100: the phases of the plan. TestData/Phases/stp-phase-answers.json (see its README) is recorded from the
/// engine's own code: each step's request, the engine's answer and what another client of the session hears. These tests
/// replay it through the real connector's message pump: nothing the engine sends is written here.
/// </summary>
[TestFixture]
public class PhaseTests
{
    private static JObject Read(params string[] file)
    {
        string path = Path.Combine(new[] { TestContext.CurrentContext.TestDirectory, "TestData" }.Concat(file).ToArray());
        using var reader = new JsonTextReader(new StringReader(File.ReadAllText(path))) { DateParseHandling = DateParseHandling.None };
        return JObject.Load(reader);
    }

    private static readonly JObject Recorded = Read("Phases", "stp-phase-answers.json");
    private static readonly JObject Contract = Read("Contract", "sketch-thru-plan-api.json");

    private static IEnumerable<JObject> Steps => Recorded["steps"].Cast<JObject>();
    private static JObject Step(string name) => Steps.Single(s => (string)s["name"] == name);

    /// <summary>Everything the engine sent, in order.</summary>
    private static List<JObject> Heard => Steps.SelectMany(s => s["peerHears"].Cast<JObject>()).ToList();

    /// <summary>What STP's REST connector keeps on a phase: without the posted values a re-post would undo a planner's change of them.</summary>
    private static Dictionary<string, object> ConnectorKeys => new()
    {
        ["phase_id"] = "plan-7", ["phase_posted_name"] = "Phase 1", ["phase_posted_color"] = "magenta",
        ["phase_posted_description"] = "Shape",
    };

    /// <summary>The phase another client stored with a colour this SDK does not know.</summary>
    private static JObject Later =>
        (JObject)Step("a phase whose colour only a later STP knows, stored by another client")["peerHears"][0]["params"]["phase"];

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

    private static StpPhase Phase(string poid, string name, int start, int end, string color, string description = "Shape") =>
        new() { Poid = poid, Name = name, StartTime = start, EndTime = end, Color = color, Description = description };

    /// <summary>The SDK call each recorded request stands for.</summary>
    private static readonly Dictionary<string, Func<StpRecognizer, Task<object>>> Calls = new()
    {
        ["get, none"] = async r => await r.GetPhasesAsync(),
        ["add"] = async r =>
        {
            StpPhase phase = Phase("p1", "Phase 1", 1, 4, "magenta");
            phase.Extensions = ConnectorKeys;
            return await r.AddPhaseAsync(phase);
        },
        ["add, id and colour left to STP"] = async r => await r.AddPhaseAsync(new StpPhase { Name = "Phase 2", StartTime = 5, EndTime = 9 }),
        ["add, name taken"] = async r => await r.AddPhaseAsync(Phase("p3", "PHASE 1", 2, 5, "teal")),
        ["add, unknown colour"] = async r => await r.AddPhaseAsync(Phase("p3", "Phase 3", 2, 5, "blue")),
        ["get"] = async r => await r.GetPhasesAsync(),
        ["update, extensions left out"] = async r => await r.UpdatePhaseAsync(Phase("p1", "Seize", 2, 6, "indigo", "Seize the bridge"), "vVERSION1"),
        ["update, stale"] = async r => await r.UpdatePhaseAsync(Phase("p1", "Mine", 2, 5, "teal"), "vVERSION1"),
        ["update, blank version"] = async r => await r.UpdatePhaseAsync(Phase("p1", "Mine", 2, 5, "teal"), null),
        ["update, renamed as it was read"] = async r =>
        {
            StpPhase read = Step("undo of the update, by the engine")["peerHears"][0]["params"]["phase"].ToObject<StpPhase>();
            read.Name = "Breach";
            return await r.UpdatePhaseAsync(read, read.DbVersion);
        },
        ["delete, stale"] = async r => await r.DeletePhaseAsync("p1", "vVERSION3"),
        ["delete"] = async r => await r.DeletePhaseAsync("p1", "vVERSION4"),
        ["delete, gone"] = async r => await r.DeletePhaseAsync("p1", "vVERSION4"),
        ["update, gone"] = async r => await r.UpdatePhaseAsync(Phase("p1", "Seize", 2, 5, "teal"), "vVERSION4"),
        ["add under a deleted phase's id"] = async r => await r.AddPhaseAsync(Phase("p1", "Phase 1", 1, 4, "magenta")),
        // The phase as this SDK read it, moved: its colour goes back unchanged, and what the engine alone writes is not sent.
        ["update, the stored colour sent back"] = async r =>
        {
            StpPhase read = Later.ToObject<StpPhase>();
            read.StartTime = 7;
            return await r.UpdatePhaseAsync(read, read.DbVersion);
        },
        ["add, no plan"] = async r => await r.AddPhaseAsync(Phase("p1", "Phase 1", 2, 5, "teal")),
    };

    private static IEnumerable<string> CallNames => Calls.Keys;

    private static string Json(object value) => JsonConvert.SerializeObject(value);

    #region Requests and answers

    [Test]
    public void EveryRecordedRequest_HasACall() =>
        Assert.That(Steps.Where(s => s["request"].Type != JTokenType.Null).Select(s => (string)s["name"]), Is.EqualTo(Calls.Keys));

    [TestCaseSource(nameof(CallNames))]
    public async Task ACall_SendsTheRecordedRequest_AndGivesTheRecordedAnswer(string name)
    {
        JObject step = Step(name);
        _connector.Answer(step);

        if ((bool)step["success"])
        {
            object answer = await Calls[name](_recognizer);
            Assert.That(JToken.DeepEquals(JToken.Parse(Json(answer)), step["result"]), Is.True, $"read {Json(answer)} from {Json(step["result"])}");
        }
        else
        {
            var refused = Assert.ThrowsAsync<StpException>(() => Calls[name](_recognizer));
            Assert.That(refused.Message, Does.Contain((string)step["result"]));
        }

        var sent = JObject.Parse(_connector.SentMessages.Single());
        var request = (JObject)step["request"];
        Assert.That((string)sent["method"], Is.EqualTo((string)request["method"]));
        Assert.That(JToken.DeepEquals(sent["params"], request["params"]), Is.True, $"sent {sent["params"]}, recorded {request["params"]}");
    }

    [TestCase("update, extensions left out", false)]
    [TestCase("update, renamed as it was read", true)]
    public async Task APlannersChange_KeepsTheKeysOfTheRestConnector(string name, bool sendsThem)
    {
        _connector.Answer(Step(name));
        var answer = (StpPhaseOutcome)await Calls[name](_recognizer);
        Assert.That(answer.Phase.Name, Is.Not.EqualTo(ConnectorKeys["phase_posted_name"]));
        Assert.That(answer.Phase.Extensions, Is.EquivalentTo(ConnectorKeys));
        JToken sent = JObject.Parse(_connector.SentMessages.Single())["params"]["phase"]["extensions"];
        Assert.That(sent?.ToObject<Dictionary<string, object>>(), sendsThem ? Is.EquivalentTo(ConnectorKeys) : Is.Null);
    }

    [Test]
    public async Task AStaleAnswer_HoldsThePhaseAsTheEngineHasIt_WithTheVersionToSend()
    {
        _connector.Answer(Step("update, stale"));
        StpPhaseOutcome answer = await _recognizer.UpdatePhaseAsync(Phase("p1", "Mine", 2, 5, "teal"), "vVERSION1");
        Assert.That((answer.Status, answer.IsDone, answer.Phase.Name, answer.Phase.DbVersion),
            Is.EqualTo((StpPhaseStatus.Stale, false, "Seize", "vVERSION3")));
        _connector.Answer(Step("delete"));
        Assert.That((await _recognizer.DeletePhaseAsync("p1", "vVERSION4")).IsDone, Is.True);
    }

    #endregion

    #region Events

    [Test]
    public void TheEvents_ReachTheirHandlers_WithWhatTheEngineSent()
    {
        var got = new List<string>();
        _recognizer.OnPhaseAdded += (poid, phase, isUndo, batchId) => got.Add(Json(new { method = "PhaseAdded", @params = new { poid, phase, isUndo, batchId } }));
        _recognizer.OnPhaseModified += (poid, phase, isUndo, batchId) => got.Add(Json(new { method = "PhaseModified", @params = new { poid, phase, isUndo, batchId } }));
        _recognizer.OnPhaseDeleted += (poid, isUndo, batchId) => got.Add(Json(new { method = "PhaseDeleted", @params = new { poid, isUndo, batchId } }));

        foreach (JObject heard in Heard) _connector.SimulateMessage(Json(heard));

        // An undo and a colour this SDK does not know are among them.
        Assert.That(Heard.Any(h => (bool)h["params"]["isUndo"]) && !StpPhase.ColorNames.Contains((string)Later["color"]), Is.True);
        Assert.That(got.Select(JToken.Parse), Is.EqualTo(Heard).Using<JToken>(JToken.DeepEquals));
    }

    [Test]
    public void TheEvents_CarryTheirBatch_AndADateLikeNameAsItWasSent()
    {
        // Added to a recorded event: a batch id, and a name that reads as a date.
        var heard = (JObject)Step("add")["peerHears"][0].DeepClone();
        heard["params"]["batchId"] = "b1";
        heard["params"]["phase"]["name"] = "2026-12-25T10:30:01.0000000Z";
        (string Batch, string Name) got = default;
        _recognizer.OnPhaseAdded += (_, phase, _, batchId) => got = (batchId, phase.Name);

        _connector.SimulateMessage(Json(heard));

        Assert.That(got, Is.EqualTo(("b1", "2026-12-25T10:30:01.0000000Z")));
    }

    [Test]
    public void TheStreams_CarryTheEvents()
    {
        var seen = new List<string>();
        using var added = _recognizer.WhenPhaseAdded.Subscribe(e => seen.Add($"PhaseAdded {e.Poid} {e.Phase.DbVersion} {e.IsUndo}"));
        using var modified = _recognizer.WhenPhaseModified.Subscribe(e => seen.Add($"PhaseModified {e.Poid} {e.Phase.DbVersion} {e.IsUndo}"));
        using var deleted = _recognizer.WhenPhaseDeleted.Subscribe(e => seen.Add($"PhaseDeleted {e.Poid} {e.IsUndo}"));

        foreach (JObject heard in Heard) _connector.SimulateMessage(Json(heard));

        Assert.That(seen, Is.EqualTo(Heard.Select(h => string.Join(" ", new[]
            { (string)h["method"], (string)h["params"]["poid"], (string)h["params"]["phase"]?["dbVersion"], ((bool)h["params"]["isUndo"]).ToString() }
            .Where(w => w != null)))));
    }

    [Test]
    public async Task AnEvent_IsSubscribedOnlyWhileItHasAHandler()
    {
        var events = Heard.Select(h => (string)h["method"]).Distinct().ToList();
        var reg = new RegistrationCapturingConnector();
        using var recognizer = new StpRecognizer(reg);
        recognizer.OnSymbolAdded += (_, _, _) => { };
        await recognizer.RegisterAsync("test");
        Assert.That(reg.LastSolvables.Intersect(events), Is.Empty);

        recognizer.OnPhaseAdded += (_, _, _, _) => { };
        using var modified = recognizer.WhenPhaseModified.Subscribe(_ => { });
        recognizer.OnPhaseDeleted += (_, _, _) => { };
        await recognizer.RegisterAsync("test");
        Assert.That(reg.LastSolvables.Intersect(events), Is.EquivalentTo(events));
    }

    #endregion

    #region A phase

    private static IEnumerable<TestCaseData> ContainsRows => Recorded["contains"].Select(r => new TestCaseData(r).SetArgDisplayNames(r.ToString(Formatting.None)));

    [TestCaseSource(nameof(ContainsRows))]
    public void APhase_ContainsATask_AsTheEngineSays(JToken row)
    {
        var phase = new StpPhase { StartTime = (int)row["startTime"], EndTime = (int)row["endTime"] };
        Assert.That(phase.Contains(new StpTask { StartTime = (int)row["taskStart"], EndTime = (int)row["taskEnd"] }), Is.EqualTo((bool)row["contains"]));
        Assert.That(phase.Contains(null), Is.True, "no task has no time either");
    }

    private static IEnumerable<TestCaseData> PartRows => Recorded["partShows"].Select(r => new TestCaseData(r).SetArgDisplayNames((string)r["name"]));

    /// <summary>The plan's phases that a phases part names, found as <see cref="StpPickedPhase"/> says, and the tasks they contain.</summary>
    [TestCaseSource(nameof(PartRows))]
    public void APhasesPart_ShowsWhatTheEngineShows(JToken row)
    {
        var part = StpFilterPart.From(new JObject { ["kind"] = "phases", ["items"] = row["picked"].DeepClone() });
        List<StpPhase> plan = row["plan"].Select(p => p.ToObject<StpPhase>()).ToList();
        var picked = part.PickedPhases.SelectMany(k => plan.Any(p => p.Poid == k.Id)
            ? plan.Where(p => p.Poid == k.Id)
            : plan.Where(p => string.Equals(p.Name, k.Name, StringComparison.OrdinalIgnoreCase))).ToHashSet();
        Assert.That(plan.Where(picked.Contains).Select(p => p.Poid), Is.EqualTo(row["found"].Values<string>()));
        Assert.That(row["tasks"].Where(t => picked.Any(p => p.Contains(new StpTask { StartTime = (int)t["startTime"], EndTime = (int)t["endTime"] })))
            .Select(t => (string)t["id"]), Is.EqualTo(row["shows"].Values<string>()));
    }

    #endregion

    #region Parity with the contract and the JavaScript SDK

    /// <summary>
    /// The contract's phase surface, one line for each method, event, field, status and colour. sdk-js makes the same two
    /// lists (test/stprecognizer.phases.vitest.ts), so what one SDK lacks, or has alone, fails there or here.
    /// </summary>
    private static IEnumerable<string> ContractSurface()
    {
        IEnumerable<string> Lines(string kind, JToken list) => list.Where(m => ((string)m["name"]).Contains("Phase"))
            .Select(m => $"{kind} {m["name"]}({string.Join(", ", m["params"].Select(p => p["name"]))})");
        JToken schemas = Contract["components"]["schemas"];
        IEnumerable<string> Fields(string prefix, string schema) => ((JObject)schemas[schema]["properties"]).Properties().Select(p => $"{prefix}.{p.Name}");
        return Lines("method", Contract["methods"])
            .Concat(Lines("event", Contract["x-stpEvents"]))
            .Concat(Fields("field StpPhase", "Phase"))
            .Concat(Fields("sends StpPhase", "PhaseInput"))
            .Concat(Fields("field StpPhaseOutcome", "PhaseResult"))
            .Concat(schemas["PhaseResult"]["properties"]["status"]["enum"].Select(s => $"status {s}"))
            .Concat(schemas["Phase"]["properties"]["color"]["x-stpKnownValues"].Select(c => $"color {c}"))
            .Append("client StpPhase.contains(task)") // worked out in the client: the contract's Phase says how
            .OrderBy(l => l, StringComparer.Ordinal);
    }

    /// <summary>What .NET alone has: a shorthand every write result of this SDK has.</summary>
    private static readonly string[] NetOnly = { "field StpPhaseOutcome.IsDone (not sent)" };

    private async Task<List<string>> SdkSurface()
    {
        const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        string Params(MethodInfo m) => string.Join(", ", m.GetParameters().Where(p => p.ParameterType != typeof(CancellationToken)).Select(p => p.Name));
        string Camel(string s) => char.ToLowerInvariant(s[0]) + s.Substring(1);
        IEnumerable<string> Fields(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => $"field {t.Name}." + (p.GetCustomAttribute<JsonPropertyAttribute>()?.PropertyName ?? p.Name + " (not sent)"));

        var lines = typeof(StpRecognizer).GetMethods(Declared).Where(m => !m.IsSpecialName && m.Name.Contains("Phase"))
            .Select(m => $"method {Regex.Replace(m.Name, "Async$", "")}({Params(m)})").ToList();
        foreach (EventInfo e in typeof(StpRecognizer).GetEvents(Declared).Where(e => e.Name.Contains("Phase")))
        {
            string name = e.Name.Substring("On".Length);
            lines.Add($"event {name}({Params(e.EventHandlerType.GetMethod("Invoke"))})");
            Assert.That(typeof(StpRecognizer).GetProperty("When" + name), Is.Not.Null, $"{name} has no When stream, as every other event does");
        }
        lines.AddRange(Fields(typeof(StpPhase)));
        lines.AddRange(typeof(StpPhase).GetMethods(Declared).Where(m => !m.IsSpecialName).Select(m => $"client StpPhase.{Camel(m.Name)}({Params(m)})"));
        lines.AddRange(Fields(typeof(StpPhaseOutcome)));
        lines.AddRange(typeof(StpPhaseStatus).GetFields().Where(f => f.IsLiteral).Select(f => $"status {f.GetRawConstantValue()}"));
        lines.AddRange(StpPhase.ColorNames.Select(c => $"color {c}"));
        _connector.Answer(Step("add"));
        await _recognizer.AddPhaseAsync(Step("add")["result"]["phase"].ToObject<StpPhase>()); // it holds every field
        lines.AddRange(((JObject)JObject.Parse(_connector.SentMessages[^1])["params"]["phase"]).Properties().Select(p => $"sends StpPhase.{p.Name}"));
        return lines.OrderBy(l => l, StringComparer.Ordinal).ToList();
    }

    [Test]
    public async Task ThisSdk_HasThePhaseSurfaceOfTheContract_NoLessAndNoMore()
    {
        List<string> surface = await SdkSurface();
        Assert.That(surface.Where(NetOnly.Contains), Is.EquivalentTo(NetOnly));
        surface = surface.Except(NetOnly).ToList();
        // For a person who wants to compare the two SDKs' lists by eye.
        if (Environment.GetEnvironmentVariable("STP_PHASE_SURFACE") is { Length: > 0 } path)
            File.WriteAllText(path, string.Join("\n", surface) + "\n");
        Assert.That(surface, Is.EqualTo(ContractSurface()));
    }

    /// <summary>The recording's own lists, so the contract cannot name a status or a colour the engine does not have.</summary>
    [Test]
    public void TheStatusesAndColours_AreTheEngines()
    {
        Assert.That(typeof(StpPhaseStatus).GetFields().Where(f => f.IsLiteral).Select(f => f.GetRawConstantValue()), Is.EquivalentTo(Recorded["statuses"].Values<string>()));
        Assert.That(StpPhase.ColorNames, Is.EqualTo(Recorded["colorNames"].Values<string>()));
    }

    #endregion
}
