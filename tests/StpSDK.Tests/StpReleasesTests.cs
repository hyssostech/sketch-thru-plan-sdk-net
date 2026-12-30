#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StpSDK.Tests;

/// <summary>
/// STP-2103. The table of the first STP release that serves each contract method and event, and the
/// documents that say which STP releases this version works with.
/// </summary>
[TestFixture]
public class StpReleasesTests
{
    private static string TestData(params string[] path) =>
        File.ReadAllText(Path.Combine(new[] { TestContext.CurrentContext.TestDirectory, "TestData" }.Concat(path).ToArray()));

    private static readonly Lazy<string> TableText = new(() =>
    {
        using var stream = typeof(StpReleases).Assembly.GetManifestResourceStream("StpSDK.Releases.sketch-thru-plan-releases.json")!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    });

    private static JObject Contract => JObject.Parse(TestData("Contract", "sketch-thru-plan-api.json"));
    private static JObject Pin => JObject.Parse(TestData("Releases", "sketch-thru-plan-releases.pin.json"));
    private static List<JObject> Rows => ((JArray)JObject.Parse(TableText.Value)["releases"]!).Cast<JObject>().ToList();

    private static IEnumerable<string> Listed(string kind) => Rows.SelectMany(r => r[kind]!.Values<string>())!;
    private static IEnumerable<string> InContract(string kind) => Contract[kind]!.Select(m => (string)m["name"]!);

    [Test]
    public void TheEmbeddedTable_IsAVerbatimCopyOfThePinnedFile()
    {
        using var sha = SHA256.Create();
        string hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(TableText.Value))).Replace("-", "").ToLowerInvariant();
        Assert.That(hash, Is.EqualTo((string?)Pin["sha256"]));
        Assert.That((string?)Pin["ref"], Does.Match("^[0-9a-f]{40}$"));
    }

    [Test]
    public void TheTable_IsForTheVendoredContract()
    {
        string version = (string)Contract["info"]!["version"]!;
        Assert.That((string?)JObject.Parse(TableText.Value)["contract"], Is.EqualTo(version));
        Assert.That((string?)Pin["contractVersion"], Is.EqualTo(version));
    }

    [Test]
    public void EveryContractName_IsListedExactlyOnce()
    {
        Assert.That(Listed("methods"), Is.EquivalentTo(InContract("methods")));
        Assert.That(Listed("events"), Is.EquivalentTo(InContract("x-stpEvents")));
    }

    [Test]
    public void EachNamedRelease_HasAPublicSource_AndUnknownHasNone()
    {
        foreach (var row in Rows)
        {
            string release = (string)row["release"]!;
            Assert.That((string?)row["source"], release == "UNKNOWN" ? Is.Null : Does.Contain("CHANGELOG"), release);
        }
    }

    [Test]
    public void FirstServing_AnswersTheTable()
    {
        foreach (var row in Rows)
        {
            string? expected = (string)row["release"]! == "UNKNOWN" ? null : (string)row["release"]!;
            foreach (string? name in row["methods"]!.Concat(row["events"]!).Select(n => (string?)n))
                Assert.That(StpReleases.FirstServing(name!), Is.EqualTo(expected), name);
        }
    }

    [Test]
    public void FirstServing_IsNull_ForANameNotInTheContract()
    {
        Assert.That(StpReleases.FirstServing("NoSuchMethod"), Is.Null);
        Assert.That(StpReleases.FirstServing(""), Is.Null);
        Assert.That(StpReleases.FirstServing(null!), Is.Null);
    }

    private static string PackageVersion =>
        typeof(StpReleases).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    [Test]
    public void TheReadme_NamesThisVersion_ItsContract_TheNewestStpSurface_TheStpFloor_AndTheBranch()
    {
        string readme = TestData("Releases", "README.md");
        string[] lines = readme.Replace("\r\n", "\n").Split('\n');
        int header = Array.FindIndex(lines, l => Regex.IsMatch(l, @"^\|\s*SDK version\s*\|"));
        string[] newest = header < 0 ? Array.Empty<string>() : lines[header + 2].Trim('|').Split('|').Select(c => c.Trim()).ToArray();
        string floor = Regex.Match(readme, @"\(STP\) Engine \(v([\d.]+)\+\)").Groups[1].Value;

        string release = (string)Rows[0]["release"]!;
        string branch = $"`release/{string.Join('.', release.Split('.').Take(2))}`";

        Assert.That(newest, Is.EqualTo(new[] { PackageVersion, (string)Contract["info"]!["version"]!, release, floor, branch }));
    }

    [Test]
    public void TheNewestChangelogVersion_IsThisOne_AndSaysHowAnOlderStpAnswers()
    {
        string changelog = TestData("Releases", "CHANGELOG.md").Replace("\r\n", "\n");
        string newest = changelog.Split(new[] { "\n## " }, StringSplitOptions.None)[1];
        Assert.That(newest.Split('\n')[0], Is.EqualTo(PackageVersion));
        Assert.That(newest, Does.Contain(nameof(StpMethodNotServedException)));
    }
}
