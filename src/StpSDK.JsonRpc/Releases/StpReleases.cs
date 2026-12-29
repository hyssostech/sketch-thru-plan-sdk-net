#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;

namespace StpSDK;

/// <summary>Which STP release first served each method and event of the public contract.</summary>
/// <remarks>
/// The table is <c>json-api/sketch-thru-plan-releases.json</c> of
/// <see href="https://github.com/hyssostech/sketch-thru-plan-sdk-js">sketch-thru-plan-sdk-js</see>, embedded
/// unchanged, so both SDKs give the same answers. Each release in it comes from public release notes.
/// </remarks>
public static class StpReleases
{
    private const string TableResource = "StpSDK.Releases.sketch-thru-plan-releases.json";
    private const string Unknown = "UNKNOWN";

    private static readonly Lazy<Dictionary<string, string>> FirstRelease = new(ReadTable);

    /// <summary>The first STP release that serves a method or event.</summary>
    /// <param name="name">Its name in the contract, such as <c>GetNaming</c> or <c>NamingChanged</c>.</param>
    /// <returns>
    /// The release, such as <c>5.12.1</c>, or null when no public release note documents it. Null does not
    /// mean that every release serves it.
    /// </returns>
    public static string? FirstServing(string name) =>
        name != null && FirstRelease.Value.TryGetValue(name, out string? release) ? release : null;

    private static Dictionary<string, string> ReadTable()
    {
        using var stream = typeof(StpReleases).Assembly.GetManifestResourceStream(TableResource)
            ?? throw new InvalidOperationException($"the SDK assembly carries no {TableResource} resource");
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var first = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JToken row in (JArray)JObject.Parse(reader.ReadToEnd())["releases"]!)
        {
            string release = (string)row["release"]!;
            if (release == Unknown) continue;
            foreach (string kind in new[] { "methods", "events" })
                foreach (JToken name in (JArray)row[kind]!)
                    first[(string)name!] = release;
        }
        return first;
    }
}
