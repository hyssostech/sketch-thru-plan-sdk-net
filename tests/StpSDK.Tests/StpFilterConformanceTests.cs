#nullable enable
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using static StpSDK.Tests.StpFilterCases;

namespace StpSDK.Tests;

/// <summary>
/// STP-2103. The filter classes answer what sdk-js's answer: every row of the fixture sdk-js is checked with
/// (test/fixtures/stp-filter-conformance.json, pinned). No expected value here is typed by hand.
/// </summary>
[TestFixture]
public class StpFilterConformanceTests
{
    private static IEnumerable<TestCaseData> Filters => Rows("filters");
    private static IEnumerable<TestCaseData> Files => Rows("files");
    private static IEnumerable<TestCaseData> Entries => Rows("entries");
    private static IEnumerable<TestCaseData> Writes => Rows("writes");

    private static void CheckView(StpSavedFilter actual, JToken expected)
    {
        Assert.That(actual.Id, Is.EqualTo((string?)expected["id"]));
        Assert.That(actual.Name, Is.EqualTo((string?)expected["name"]));
        Assert.That(actual.Description, Is.EqualTo((string?)expected["description"]));
        Assert.That(actual.Filter == null ? null : Canon(actual.Filter.ToJson()),
            Is.EqualTo((string?)expected["filter"] is { } filter ? Canon(filter) : null));
        Assert.That(actual.FilterRestDimmed, Is.EqualTo((bool)expected["restDimmed"]!));
        var parts = (JArray)expected["parts"]!;
        Assert.That(actual.Parts, Has.Count.EqualTo(parts.Count));
        foreach (var (part, wanted) in actual.Parts.Zip(parts))
        {
            Assert.That(Canon(part.Fields().ToString()), Is.EqualTo(Canon((string)wanted["fields"]!)));
            Assert.That(part.RestDimmed, Is.EqualTo((bool)wanted["restDimmed"]!));
            Assert.That(part.DimmedChips, Is.EqualTo(wanted["dimmedChips"]!.Values<string>()));
        }
        Assert.That(Canon(StpFilterFile.WriteOne(actual)), Is.EqualTo(Canon((string)expected["written"]!)));
    }

    [TestCaseSource(nameof(Filters))]
    public void Filter(JObject row)
    {
        string json = (string)row["json"]!;
        if (row["refused"] != null)
        {
            Says(Assert.Throws<StpFilterException>(() => StpFilter.Parse(json))!.Message, (string)row["refused"]!);
            return;
        }
        var filter = StpFilter.Parse(json);
        Assert.That(filter.Validate(), Is.EqualTo(row["errors"]!.Values<string>()));
        Assert.That(filter.PlanIds(), Is.EqualTo(row["planIds"]!.Values<string>()));
        // The fixture's writer rewrites ISO text as a date in another form; this one, as sdk-js's, keeps the text.
        Assert.That(Canon(filter.ToJson()), Is.EqualTo(Canon(row["isoText"] != null ? json : (string)row["written"]!)));
    }

    [TestCaseSource(nameof(Files))]
    public void FileOf(JObject row)
    {
        string text = (string)row["text"]!;
        if (row["refused"] != null)
        {
            Says(Assert.Throws<StpFilterFileException>(() => StpFilterFile.Read(text))!.Message, (string)row["refused"]!);
            return;
        }
        var read = StpFilterFile.Read(text);
        var skipped = (JArray)row["skipped"]!;
        Assert.That(read.Skipped.Select(s => (s.Index, s.Name)),
            Is.EqualTo(skipped.Select(s => ((int)s["index"]!, (string?)s["name"]))));
        foreach (var (skip, wanted) in read.Skipped.Zip(skipped))
            Says(skip.Reason, (string)wanted["reason"]!);
        var filters = (JArray)row["filters"]!;
        Assert.That(read.Filters, Has.Count.EqualTo(filters.Count));
        if (row["isoText"] != null)
            Assert.That(read.Filters.Select(f => f.Name), Is.EqualTo(new[] { (string?)Parse(text)["name"] }));
        else
            foreach (var (view, wanted) in read.Filters.Zip(filters))
                CheckView(view, wanted);
        // These texts are a writer's own.
        if (((string)row["name"]!).StartsWith("dim example: a view"))
            Assert.That(Canon(StpFilterFile.Write(read.Filters)), Is.EqualTo(Canon(text)));
    }

    [TestCaseSource(nameof(Entries))]
    public void Entry(JObject row)
    {
        var view = StpFilterFile.ReadEntry((string?)row["entry"], (string?)row["id"], (string?)row["viewName"]);
        if (row["view"]!.Type == JTokenType.Null)
            Assert.That(view, Is.Null);
        else
            CheckView(view!, row["view"]!);
    }

    [TestCaseSource(nameof(Writes))]
    public void Written(JObject row)
    {
        var view = new StpSavedFilter((string?)row["id"], (string?)row["viewName"], null,
            (string?)row["filter"] is { } filter ? StpFilter.Parse(filter) : null,
            row["parts"]!.Values<string>().Select(p => StpFilterPart.Parse(p!)));
        if (row["refused"] != null)
            Says(Assert.Throws<StpFilterException>(() => StpFilterFile.Write(new[] { view }))!.Message, (string)row["refused"]!);
        else
            Assert.That(Canon(StpFilterFile.Write(new[] { view })), Is.EqualTo(Canon((string)row["written"]!)));
    }

    [Test]
    public void TheEntryVersionsThisReaderKnows_AreAtLeastTheFixtures() =>
        Assert.That(StpFilterFile.NewestEntryVersion, Is.GreaterThanOrEqualTo((int)Fixture["newestEntryVersion"]!));
}
