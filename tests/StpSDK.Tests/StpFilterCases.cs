#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace StpSDK.Tests;

/// <summary>STP-2103. What the filter tests share: the cases sdk-js is checked with, and how JSON is compared.</summary>
internal static class StpFilterCases
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "TestData", "Filters");

    public static string TestData(string file) => File.ReadAllText(Path.Combine(Folder, file)).Replace("\r\n", "\n");

    public static readonly JObject Fixture = (JObject)Parse(TestData("stp-filter-conformance.json"));

    /// <summary>The rows of one list of the fixture, each a test named after it.</summary>
    public static IEnumerable<TestCaseData> Rows(string list) =>
        Fixture[list]!.Cast<JObject>().Select(row => new TestCaseData(row).SetName($"{{m}}({row["name"]})"));

    /// <summary>JSON as it is written: a date stays the text it was.</summary>
    public static JToken Parse(string json)
    {
        using var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None };
        return JToken.ReadFrom(reader);
    }

    /// <summary>The same JSON, keys in the same order; 1.0 and 1 are one number.</summary>
    public static string Canon(string json) => Canon(Parse(json)).ToString(Formatting.None);

    public static JToken Canon(JToken token) => token switch
    {
        JObject o => new JObject(o.Properties().Select(p => new JProperty(p.Name, Canon(p.Value)))),
        JArray a => new JArray(a.Select(Canon)),
        { Type: JTokenType.Integer or JTokenType.Float } => new JValue((double)token),
        _ => token.DeepClone(),
    };

    /// <summary>A text ending in "..." is the JSON parser's after STP's own words: only those are compared.</summary>
    public static void Says(string actual, string expected)
    {
        if (expected.EndsWith("...", StringComparison.Ordinal))
            Assert.That(actual, Does.StartWith(expected[..^3]));
        else
            Assert.That(actual, Is.EqualTo(expected));
    }
}
