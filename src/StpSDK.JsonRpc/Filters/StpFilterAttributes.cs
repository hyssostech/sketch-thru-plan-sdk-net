#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace StpSDK;

/// <summary>An attribute a filter can test, as STP declares it.</summary>
public sealed class StpFilterAttribute
{
    private const RegexOptions Plain = RegexOptions.CultureInvariant;
    private const string Time =
        @"(?:[T ]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.([0-9]{1,7}))?)?(Z|[+-][0-9]{2}:[0-9]{2})?)?\z";

    private static readonly Regex Number = new(@"^[+-]?([0-9]+\.?[0-9]*|\.[0-9]+)([eE][+-]?[0-9]+)?\z", Plain);
    private static readonly Regex Iso = new("^([0-9]{4})-([0-9]{2})-([0-9]{2})" + Time, Plain);
    private static readonly Regex Us = new("^([0-9]{2})/([0-9]{2})/([0-9]{4})" + Time, Plain); // how STP writes an instant back
    private const double Largest = 7.922816251426434e28; // the largest decimal

    private static readonly Lazy<IReadOnlyList<StpFilterAttribute>> Table = new(() =>
        StpFilterValues.Embedded("stp-filter-table.json")["attributes"]!.Select(a => new StpFilterAttribute(a)).ToList().AsReadOnly());

    private StpFilterAttribute(JToken row)
    {
        Name = (string)row["name"]!;
        Kind = (string)row["kind"]!;
        Ordered = (bool)row["ordered"]!;
        Values = row["values"]?.Select(v => (string)v!).ToList().AsReadOnly();
        Ranks = row["ranks"]?.Select(r => (int)r).ToList().AsReadOnly();
        PlanIdLabel = (string?)row["planIdLabel"];
    }

    /// <summary>Every attribute a filter can test (generated from the table sdk-js has).</summary>
    public static IReadOnlyList<StpFilterAttribute> All => Table.Value;

    /// <summary>The name a filter uses ("attr").</summary>
    public string Name { get; }

    /// <summary>What kind of value it holds: "enum" (one of <see cref="Values"/>), "text", "number", or "time" (an instant).</summary>
    public string Kind { get; }

    /// <summary>True when a range applies.</summary>
    public bool Ordered { get; }

    /// <summary>The accepted names of an enum attribute (any case); null for any other.</summary>
    public IReadOnlyList<string>? Values { get; }

    /// <summary>The order of <see cref="Values"/>, one rank each, when a range applies; names of one rank mean the same.</summary>
    public IReadOnlyList<int>? Ranks { get; }

    /// <summary>Set when its values are ids of one plan's objects: what a message calls one.</summary>
    public string? PlanIdLabel { get; }

    internal static StpFilterAttribute? Find(string? name) => All.FirstOrDefault(a => a.Name == name);

    /// <summary>The value's place in the attribute's order (an enum's rank, a number, an instant); null when it is not one of its values.</summary>
    internal double? KeyOf(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string text = value!.Trim();
        switch (Kind)
        {
            case "enum":
                for (int at = 0; at < Values!.Count; at++)
                {
                    if (Lower(Values[at]) == Lower(text)) return Ranks?[at] ?? at;
                }
                return null;
            case "number":
                return Number.IsMatch(text)
                    && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                    && Math.Abs(n) <= Largest ? n : null;
            case "time":
                return Instant(text);
            default:
                return null;
        }
    }

    /// <summary>True when the value may stand in the attribute's eq / in list, or, with <paramref name="rangeEnd"/>, at an end of its range.</summary>
    internal bool Accepts(string? value, bool rangeEnd)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return Kind == "text" || (Kind == "time" && !rangeEnd) || KeyOf(value) != null;
    }

    // A to Z only: the Kelvin sign is not a k.
    private static string Lower(string text) =>
        new(text.Select(c => c is >= 'A' and <= 'Z' ? (char)(c + 32) : c).ToArray());

    // Milliseconds since 1970; a time without a zone is UTC.
    private static double? Instant(string text)
    {
        var m = Iso.Match(text);
        bool iso = m.Success;
        if (!iso) m = Us.Match(text);
        if (!m.Success) return null;
        int Part(int group) => m.Groups[group].Success ? int.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
        var (year, month, day) = iso ? (Part(1), Part(2), Part(3)) : (Part(3), Part(1), Part(2));
        var (hour, minute, second) = (Part(4), Part(5), Part(6));
        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        if (hour > 23 || minute > 59 || second > 59) return null;
        int offset = 0;
        string zone = m.Groups[8].Value;
        if (zone.Length == 6)
        {
            int minutes = int.Parse(zone.Substring(4), CultureInfo.InvariantCulture);
            offset = int.Parse(zone.Substring(1, 2), CultureInfo.InvariantCulture) * 60 + minutes;
            if (minutes > 59 || offset > 14 * 60) return null;
            if (zone[0] == '-') offset = -offset;
        }
        double fraction = double.Parse("0." + (m.Groups[7].Success ? m.Groups[7].Value : "0"), CultureInfo.InvariantCulture);
        return (new DateTime(year, month, day) - new DateTime(1970, 1, 1)).TotalMilliseconds
            + ((hour * 60 + minute - offset) * 60 + second + fraction) * 1000;
    }
}

/// <summary>A slot: a value filled when the filter is applied.</summary>
public sealed class StpFilterSlot
{
    private static readonly Lazy<IReadOnlyList<StpFilterSlot>> Table = new(() =>
        StpFilterValues.Embedded("stp-filter-table.json")["slots"]!.Select(s => new StpFilterSlot(s)).ToList().AsReadOnly());

    private StpFilterSlot(JToken row)
    {
        Name = (string)row["name"]!;
        Attribute = (string?)row["attribute"];
    }

    /// <summary>Every slot a filter can use (generated from the table sdk-js has).</summary>
    public static IReadOnlyList<StpFilterSlot> All => Table.Value;

    /// <summary>The name a filter uses ("slot").</summary>
    public string Name { get; }

    /// <summary>The attribute it fills; null when it names a unit (the top of a subtree).</summary>
    public string? Attribute { get; }

    internal static StpFilterSlot? Find(string? name) => All.FirstOrDefault(s => s.Name == name);
}
