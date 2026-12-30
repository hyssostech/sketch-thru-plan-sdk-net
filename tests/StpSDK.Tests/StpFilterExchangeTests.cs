#nullable enable
using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StpSDK.Tests;

/// <summary>
/// STP-2103: a filter file written by one SDK reads the same in the other. Each SDK wrote every view the
/// shared fixture holds; both files are in both repos (sdk-js: <c>test/fixtures</c>, checked by
/// <c>test/filters.exchange.vitest.ts</c>). To record this SDK's file again, run this test with
/// <c>STP_RECORD_FILTERS</c> set to the path to write, and copy it to both repos.
/// </summary>
[TestFixture]
public class StpFilterExchangeTests
{
    private const string Js = "stp-filters-written-by-js.json";
    private const string Net = "stp-filters-written-by-net.json";

    /// <summary>Every view of the fixture's files that reads, under an id and name of its own.</summary>
    private static string WrittenNow() => StpFilterFile.Write(StpFilterCases.Fixture["files"]!
        .Where(row => row["refused"] == null)
        .SelectMany(row => StpFilterFile.Read((string?)row["text"]).Filters)
        .Select((view, i) => view.With($"v{i}", $"View {i}")));

    [Test]
    public void TheFileThisSdkWritesIsTheRecordedOne()
    {
        string written = WrittenNow();
        if (Environment.GetEnvironmentVariable("STP_RECORD_FILTERS") is { Length: > 0 } path)
            File.WriteAllText(path, written.Replace("\r\n", "\n") + "\n");
        Assert.That(StpFilterCases.Canon(written), Is.EqualTo(StpFilterCases.Canon(StpFilterCases.TestData(Net))));
    }

    [TestCase(Js)]
    [TestCase(Net)]
    public void AFileEitherSdkWroteReadsWholeAndIsWrittenBackTheSame(string file)
    {
        string text = StpFilterCases.TestData(file);
        StpFilterFileContent read = StpFilterFile.Read(text);
        Assert.Multiple(() =>
        {
            Assert.That(read.Skipped, Is.Empty);
            Assert.That(read.Filters, Has.Count.EqualTo(55));
            Assert.That(StpFilterCases.Canon(StpFilterFile.Write(read.Filters)), Is.EqualTo(StpFilterCases.Canon(text)));
        });
    }

    [Test]
    public void TheTwoSdksWroteTheSameViews() =>
        Assert.That(StpFilterCases.Canon(StpFilterCases.TestData(Net)), Is.EqualTo(StpFilterCases.Canon(StpFilterCases.TestData(Js))));

    /// <summary>The same row is in sdk-js. A later writer that needs such a key kept raises the entry's version.</summary>
    [Test]
    public void AKeyThisVersionDoesNotKnowIsReadPastAndNotWrittenBack()
    {
        const string known = """{"v":2,"id":"a1","name":"View","filter":{"op":"eq","attr":"affiliation","value":"friend"}}""";
        const string newer = """{"v":2,"id":"a1","name":"View","later":1,"filter":{"op":"eq","attr":"affiliation","value":"friend","later":1}}""";
        StpFilterFileContent read = StpFilterFile.Read($$"""{"format":"stp-filters","v":2,"later":1,"filters":[{{newer}}]}""");
        Assert.Multiple(() =>
        {
            Assert.That(read.Skipped, Is.Empty);
            Assert.That(StpFilterCases.Canon(StpFilterFile.WriteOne(read.Filters[0])), Is.EqualTo(StpFilterCases.Canon(known)));
        });
        // The same key under a version this SDK does not know: skipped and said, so nothing is lost by a rewrite.
        read = StpFilterFile.Read($$"""{"format":"stp-filters","v":2,"filters":[{{newer.Replace("\"v\":2", "\"v\":99")}}]}""");
        Assert.Multiple(() =>
        {
            Assert.That(read.Filters, Is.Empty);
            Assert.That(read.Skipped, Has.Count.EqualTo(1));
        });
    }

    /// <summary>The README says what an app must know about a filter from another version, and about the texts.</summary>
    [TestCase("only what that SDK version knows")]
    [TestCase("raised entry version")]
    [TestCase("do not compare these texts")]
    public void TheReadmeSays(string words)
    {
        string readme = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "Releases", "README.md"));
        Assert.That(string.Join(" ", readme.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), Does.Contain(words));
    }
}
