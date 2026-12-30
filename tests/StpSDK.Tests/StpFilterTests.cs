#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static StpSDK.Tests.StpFilterCases;

namespace StpSDK.Tests;

/// <summary>
/// STP-2103. What the conformance fixture does not show: the classes made from plain objects, the tables and
/// sentences they share with sdk-js, and the way from and to the saved views STP sends.
/// </summary>
[TestFixture]
public class StpFilterTests
{
    private static readonly JObject Friend = JObject.Parse(@"{""op"":""eq"",""attr"":""affiliation"",""value"":""friend""}");

    private static StpFilterPart Part(string json) => StpFilterPart.From(JObject.Parse(json));

    private static string Embedded(string file)
    {
        using var stream = typeof(StpFilter).Assembly.GetManifestResourceStream("StpSDK.Filters." + file)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    private static Dictionary<string, string> Texts =>
        JsonConvert.DeserializeObject<Dictionary<string, string>>(Embedded("stp-filter-texts.json"))!;

    [Test]
    public void AView_IsMadeFromPlainObjects_Written_AndReadBack()
    {
        var view = new StpSavedFilter("a1", "My view", "What it is for", StpFilter.From(Friend),
            new[] { StpFilterPart.From(JObject.FromObject(new { kind = "slots", from = 0, to = 10 })) });
        var read = StpFilterFile.Read(StpFilterFile.Write(new[] { view, view.With("b2", "Copy") }));

        Assert.That(read.Skipped, Is.Empty);
        Assert.That(read.Filters.Select(f => (f.Id, f.Name, f.Description, f.Filter!.ToJson(), f.Parts[0].FirstSlot, f.Parts[0].LastSlot)),
            Is.EqualTo(new[]
            {
                ("a1", "My view", "What it is for", Friend.ToString(Formatting.None), 0, 10),
                ("b2", "Copy", "What it is for", Friend.ToString(Formatting.None), 0, 10),
            }));
    }

    [Test]
    public void TheFieldsOfAPart_AreThere()
    {
        var column = Part(@"{""kind"":""column"",""pane"":""taskOrg"",""column"":""Echelon"",""values"":[""b"",""a"",""b""],""blanks"":true,
            ""condition"":{""op"":""eq"",""attr"":""affiliation"",""value"":""friend""},""mode"":""dim""}");
        Assert.That((column.Kind, column.Pane, column.Column, column.Header, column.Blanks, column.RestDimmed, column.HasDim),
            Is.EqualTo((StpFilterPartKind.Column, "taskOrg", "Echelon", "Echelon", true, true, true)));
        Assert.That(column.Values, Is.EqualTo(new[] { "a", "b" }));
        Assert.That(column.Condition!.ToObject(), Is.EqualTo(Friend).Using<JToken>(JToken.DeepEquals));

        var chips = Part(@"{""kind"":""chips"",""key"":""k"",""label"":""L"",""dim"":[""Affiliation""]}");
        Assert.That((chips.Kind, chips.Key, chips.Label, chips.RestDimmed, chips.HasDim),
            Is.EqualTo((StpFilterPartKind.Chips, "k", "L", false, true)));

        var unit = Part(@"{""kind"":""unit"",""units"":[{""designator"":"" 2-66 AR ""},{""designator"":""1-10 IN"",""subordinates"":false}]}");
        Assert.That(unit.PickedUnits.Select(u => (u.Designator, u.Subordinates)),
            Is.EqualTo(new[] { ("1-10 IN", false), ("2-66 AR", true) }));

        var tasks = Part(@"{""kind"":""tasks"",""items"":[{""id"":""t2""},{""id"":""t1"",""shown"":""Seize""}]}");
        Assert.That(tasks.PickedTasks.Select(t => (t.Id, t.Shown)), Is.EqualTo(new[] { ("t1", "Seize"), ("t2", null) }));
        Assert.That(tasks.HoldsPlanIds, Is.True, "its view never leaves the plan");
        Assert.That(column.HoldsPlanIds, Is.False);
    }

    [Test]
    public void AViewOfNothing_IsRefused() =>
        Assert.That(() => new StpSavedFilter("a1", "Empty", null, null), Throws.TypeOf<StpFilterException>());

    [Test]
    public void OnlyTheEntryWhoseFieldIsAnObjectWhereTextBelongs_IsSkipped()
    {
        static object Entry(string id, object filter) => new { v = 2, id, name = id, filter };
        var read = StpFilterFile.Read(JsonConvert.SerializeObject(new
        {
            format = "stp-filters",
            v = 2,
            filters = new[]
            {
                Entry("bad", new { op = new { } }),
                Entry("odd", new { op = "subtree", poid = "x", includeRoot = "maybe" }),
                Entry("good", Friend),
            },
        }));

        Assert.That(read.Filters.Select(f => f.Id), Is.EqualTo(new[] { "good" }));
        Assert.That(read.Skipped.Select(s => s.Name), Is.EqualTo(new[] { "bad", "odd" }));
    }

    [Test]
    public void APartThatIsNotJson_IsRefused() =>
        Assert.That(() => StpFilterPart.Parse("{"), Throws.TypeOf<StpFilterException>().With.Message.StartsWith("a filter part is not JSON: "));

    [TestCase("{\"op\":\"eq\",\"attr\":\"affiliation\",\"value\":\"friend\"} {}", TestName = "TextAfterAFilter_IsRefused")]
    public void TrailingText(string json) =>
        Assert.That(() => StpFilter.Parse(json), Throws.TypeOf<StpFilterException>());

    /// <summary>JavaScript has one kind of number and one way to write it; a number read as text follows it.</summary>
    [TestCase("12", "12")]
    [TestCase("12.0", "12")]
    [TestCase("-0.0", "0")]
    [TestCase("0.1", "0.1")]
    [TestCase("1.5e3", "1500")]
    [TestCase("100000000000000000000", "100000000000000000000")]
    [TestCase("1e21", "1e+21")]
    [TestCase("0.000001", "0.000001")]
    [TestCase("1.25e-7", "1.25e-7")]
    [TestCase("9007199254740993", "9007199254740992")]
    [TestCase("12345678901234567890", "12345678901234567000")]
    public void ANumberWhereTextBelongs_IsReadAsJavaScriptWritesIt(string number, string text) =>
        Assert.That(StpFilterFile.Read($"{{\"v\":2,\"id\":{number},\"name\":\"n\",\"filter\":{Friend}}}").Filters[0].Id, Is.EqualTo(text));

    [Test]
    public void AnInstant_StaysAsItWasWritten_WhateverReadTheObject()
    {
        const string When = "2026-01-02T03:04:05Z";
        string json = $"{{\"op\":\"range\",\"attr\":\"{StpFilterAttribute.All.First(a => a.Kind == "time" && a.Ordered).Name}\",\"min\":\"{When}\"}}";
        var filter = StpFilter.From(JObject.Parse(json)); // which makes a date of it
        Assert.That(filter.Validate(), Is.Empty);
        Assert.That(filter.ToJson(), Is.EqualTo(json));
    }

    [Test]
    public void TheAttributesAndSlots_AreThePinnedTables()
    {
        var table = JObject.Parse(Embedded("stp-filter-table.json"));
        Assert.That(new JArray(StpFilterAttribute.All.Select(a => JObject.FromObject(
                new { name = a.Name, kind = a.Kind, ordered = a.Ordered, values = a.Values, ranks = a.Ranks, planIdLabel = a.PlanIdLabel },
                new JsonSerializer { NullValueHandling = NullValueHandling.Ignore }))),
            Is.EqualTo(table["attributes"]).Using<JToken>(JToken.DeepEquals));
        Assert.That(new JArray(StpFilterSlot.All.Select(s => JObject.FromObject(new { name = s.Name, attribute = s.Attribute }))),
            Is.EqualTo(table["slots"]).Using<JToken>(JToken.DeepEquals));
        Assert.That(StpFilterAttribute.All.Single(a => a.Name == "echelon").Ordered, Is.True);
        Assert.That(StpFilterSlot.All.Select(s => s.Name), Does.Contain("selected_unit"));
    }

    [Test]
    public void TheTablesTextsAndCases_AreTheOnesPinned()
    {
        var pin = JObject.Parse(TestData("stp-filter.pin.json"));
        static string Sha(string text)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
        }
        Assert.That((string?)pin["ref"], Does.Match("^[0-9a-f]{40}$"));
        Assert.That((string?)pin["files"]!["stp-filter-table.json"], Is.EqualTo(Sha(Embedded("stp-filter-table.json"))));
        Assert.That((string?)pin["files"]!["stp-filter-texts.json"], Is.EqualTo(Sha(Embedded("stp-filter-texts.json"))));
        Assert.That((string?)pin["files"]!["stp-filter-conformance.json"], Is.EqualTo(Sha(TestData("stp-filter-conformance.json"))));
        Assert.That((string?)pin["sources"]!["test/fixtures/stp-filter-conformance.json"], Is.EqualTo(Sha(TestData("stp-filter-conformance.json"))));
    }

    /// <summary>The sentences sdk-js gives are the ones here: none is missing, none is this SDK's own.</summary>
    [Test]
    public void EveryPinnedText_HasAMember_AndEveryMemberAText()
    {
        var type = typeof(StpFilter).Assembly.GetType("StpSDK.StpFilterTexts")!;
        const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var members = type.GetProperties(Any).Select(p => p.Name)
            .Concat(type.GetMethods(Any).Where(m => m.ReturnType == typeof(string) && !m.IsSpecialName && m.IsPublic).Select(m => m.Name));
        Assert.That(members, Is.EquivalentTo(Texts.Keys.Select(k => char.ToUpperInvariant(k[0]) + k.Substring(1))));
    }

    /// <summary>Every one of them is given: by a row of the fixture, or by one of the few cases it does not have.</summary>
    [Test]
    public void EveryPinnedText_IsGiven()
    {
        var said = new List<string>();
        void Try(Action act)
        {
            try { act(); }
            catch (Exception e) when (e is StpFilterException or StpFilterFileException) { said.Add(e.Message); }
        }
        foreach (var row in Fixture["filters"]!)
            Try(() => said.AddRange(StpFilter.Parse((string)row["json"]!).Validate()));
        foreach (var row in Fixture["files"]!)
            Try(() => said.AddRange(StpFilterFile.Read((string)row["text"]!).Skipped.Select(s => s.Reason)));
        foreach (var row in Fixture["writes"]!)
            Try(() => StpFilterFile.Write(new[]
            {
                new StpSavedFilter((string?)row["id"], (string?)row["viewName"], null,
                    (string?)row["filter"] is { } filter ? StpFilter.Parse(filter) : null,
                    row["parts"]!.Values<string>().Select(p => StpFilterPart.Parse(p!))),
            }));
        Try(() => new StpSavedFilter("a1", "Empty", null, null));
        Try(() => StpFilterPart.Parse("{"));
        Try(() => StpFilter.Parse(@"{""op"":{}}"));
        Try(() => StpFilter.Parse(@"{""op"":""subtree"",""poid"":""x"",""includeRoot"":""maybe""}"));
        Try(() => StpFilterPart.Parse(@"{""kind"":""slots"",""from"":0.5,""to"":1}"));

        Assert.That(Texts.Where(t =>
        {
            string pattern = "^" + Regex.Replace(Regex.Escape(t.Value), @"\\\{[01]}", ".*") + "$";
            return !said.Any(s => Regex.IsMatch(s, pattern, RegexOptions.Singleline)
                || (s.StartsWith("a filter part is not valid: ") && Regex.IsMatch(s.Substring(28), pattern, RegexOptions.Singleline)));
        }).Select(t => t.Key), Is.Empty);
    }

    /// <summary>The names an app writes are sdk-js's; the stored view alone keeps the name it already had here, SavedView.</summary>
    [Test]
    public void ThePublicFilterTypes_AreTheOnesOfSdkJs() =>
        Assert.That(typeof(StpFilter).Assembly.GetExportedTypes().Where(t => Regex.IsMatch(t.Name, "^Stp(Filter|Saved|Picked|Stored)")).Select(t => t.Name),
            Is.EquivalentTo(new[]
            {
                "StpFilter", "StpFilterException", "StpFilterAttribute", "StpFilterSlot",
                "StpFilterPart", "StpFilterPartKind", "StpPickedUnit", "StpPickedTask", "StpPickedPhase",
                "StpSavedFilter", "StpFilterFile", "StpFilterFileContent", "StpFilterFileSkip", "StpFilterFileException",
            }));

    private static SavedView Stored(string filter) => new()
    {
        Id = "p1",
        Name = "Renamed",
        Stamp = "s1",
        Filter = (JObject)Parse(filter),
    };

    [Test]
    public void AStoredView_IsRead_Changed_AndSentBack()
    {
        var view = Stored($"{{\"v\":2,\"id\":\"a1\",\"name\":\"View\",\"filter\":{Friend}}}").ToSavedFilter();
        Assert.That((view.Id, view.Name, view.Filter!.ToJson()), Is.EqualTo(("p1", "Renamed", Friend.ToString(Formatting.None))));

        var input = SavedViewInput.FromSavedFilter(new StpSavedFilter(view.Id, view.Name, "Why", view.Filter));
        Assert.That((input.Id, input.Name), Is.EqualTo(("p1", "Renamed")));
        Assert.That(input.Filter.ToString(Formatting.None),
            Is.EqualTo($"{{\"v\":2,\"id\":\"p1\",\"name\":\"Renamed\",\"description\":\"Why\",\"filter\":{Friend.ToString(Formatting.None)}}}"));
        Assert.That(SavedViewInput.FromSavedFilter(null), Is.Null, "as From does");
    }

    [Test]
    public void AStoredViewThisSdkCannotRead_IsNull()
    {
        Assert.That(new SavedView { Id = "p1", Name = "Damaged" }.ToSavedFilter(), Is.Null);
        Assert.That(Stored($"{{\"v\":99,\"id\":\"a1\",\"name\":\"Newer\",\"filter\":{Friend}}}").ToSavedFilter(), Is.Null);
    }

    [Test]
    public void AViewThatCannotBeSaved_IsNotSent() =>
        Assert.That(() => SavedViewInput.FromSavedFilter(new StpSavedFilter("a1", " ", null, StpFilter.From(Friend))),
            Throws.TypeOf<StpFilterException>().With.Message.EqualTo("' ' cannot be saved: it has no name"));
}
