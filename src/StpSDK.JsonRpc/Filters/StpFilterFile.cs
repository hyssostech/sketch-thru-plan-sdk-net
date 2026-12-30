#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using T = StpSDK.StpFilterTexts;

namespace StpSDK;

/// <summary>A file that is not a filter file, or was written by a newer STP.</summary>
public class StpFilterFileException : Exception
{
    /// <summary>Makes one with what is wrong. An app shows the words; it must not compare them.</summary>
    /// <param name="message">What is wrong with the file</param>
    public StpFilterFileException(string message) : base(message) { }
}

/// <summary>One saved view: an id that survives a rename, a name, and a filter, parts, or both.</summary>
public sealed class StpSavedFilter
{
    /// <summary>Makes a view.</summary>
    /// <param name="id">The stable id: it never changes, whatever the name</param>
    /// <param name="name">The name a planner sees</param>
    /// <param name="description">What it is for, or null</param>
    /// <param name="filter">The expression, or null for a view of parts only</param>
    /// <param name="parts">The parts</param>
    /// <param name="filterRestDimmed">True when what fails the expression is dimmed, not hidden</param>
    /// <exception cref="StpFilterException">When there is neither a filter nor a part</exception>
    public StpSavedFilter(string? id, string? name, string? description, StpFilter? filter,
        IEnumerable<StpFilterPart>? parts = null, bool filterRestDimmed = false)
    {
        Parts = (parts ?? Array.Empty<StpFilterPart>()).ToList().AsReadOnly();
        if (filter == null && Parts.Count == 0) throw new StpFilterException(T.NoFilterNoParts);
        Id = id;
        Name = name;
        Description = string.IsNullOrWhiteSpace(description) ? null : description;
        Filter = filter;
        FilterRestDimmed = filter != null && filterRestDimmed;
    }

    /// <summary>The stable id: it never changes, whatever the name.</summary>
    public string? Id { get; }

    /// <summary>The name a planner sees.</summary>
    public string? Name { get; }

    /// <summary>What it is for, or null.</summary>
    public string? Description { get; }

    /// <summary>The expression, or null for a view of parts only.</summary>
    public StpFilter? Filter { get; }

    /// <summary>The parts.</summary>
    public IReadOnlyList<StpFilterPart> Parts { get; }

    /// <summary>True when what fails <see cref="Filter"/> is dimmed and stays; false when it is hidden.</summary>
    public bool FilterRestDimmed { get; }

    /// <summary>This view under another id and name.</summary>
    /// <param name="id">The id</param>
    /// <param name="name">The name</param>
    public StpSavedFilter With(string id, string name) => new(id, name, Description, Filter, Parts, FilterRestDimmed);

    /// <summary>Why this view cannot be saved, or null: no id or name, invalid, or holding an id of one plan.</summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Id)) return T.NoId;
        if (string.IsNullOrWhiteSpace(Name)) return T.NoName;
        var errors = (Filter?.Validate() ?? Array.Empty<string>()).Concat(Parts.SelectMany(p => p.Validate())).ToList();
        if (errors.Count > 0) return string.Join("; ", errors);
        var ids = (Filter?.PlanIds() ?? Array.Empty<string>()).Concat(Parts.SelectMany(p => p.PlanIds())).ToList();
        return ids.Count > 0 ? T.NamesPlanIds(ids) : null;
    }
}

/// <summary>A view of a file that was not read, and why.</summary>
public sealed class StpFilterFileSkip
{
    internal StpFilterFileSkip(int index, string? name, string reason) => (Index, Name, Reason) = (index, name, reason);

    /// <summary>Its place in the file, from 0.</summary>
    public int Index { get; }

    /// <summary>Its name, or null when it has none.</summary>
    public string? Name { get; }

    /// <summary>Why it was not read. An app shows the words; it must not compare them.</summary>
    public string Reason { get; }
}

/// <summary>What a filter file holds, in file order.</summary>
public sealed class StpFilterFileContent
{
    internal StpFilterFileContent(IReadOnlyList<StpSavedFilter> filters, IReadOnlyList<StpFilterFileSkip> skipped) =>
        (Filters, Skipped) = (filters, skipped);

    /// <summary>The views that were read.</summary>
    public IReadOnlyList<StpSavedFilter> Filters { get; }

    /// <summary>The views that were not, and why.</summary>
    public IReadOnlyList<StpFilterFileSkip> Skipped { get; }
}

/// <summary>
/// The filter file: <c>{"format":"stp-filters","v":2,"filters":[{"v":2,"id":I,"name":N,"description":D,"filter":{...},
/// "parts":[...]}, ...]}</c>. One entry on its own is a file of one; an older entry is read as it was meant.
/// </summary>
/// <remarks>
/// Only what this version knows is written: a key a newer STP added to an entry it left at a known version is not written back.
/// </remarks>
public static class StpFilterFile
{
    private const string Format = "stp-filters";
    private const int FileVersion = 2; // the file, and an entry with nothing newer in it
    private const int UnitsVersion = 3; // an entry with several units, or a unit without its subordinates
    private const int DimVersion = 4; // an entry that dims what it leaves out
    private const int PhasesVersion = 5; // an entry with phases

    /// <summary>The newest entry version this SDK reads. A newer entry is skipped, and the rest of its file is read.</summary>
    public static int NewestEntryVersion => PhasesVersion;

    /// <summary>
    /// Reads a filter file. An entry that is newer, invalid, unnamed, without an id, there twice or bound to one plan is listed in
    /// <see cref="StpFilterFileContent.Skipped"/> with the reason, and the rest are read.
    /// </summary>
    /// <param name="text">The file's text</param>
    /// <exception cref="StpFilterFileException">When it is not a filter file, or the file is of a newer STP</exception>
    public static StpFilterFileContent Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new StpFilterFileException(T.NotAFile);
        JToken root;
        try
        {
            root = StpFilterValues.Parse(text!);
        }
        catch (JsonException e)
        {
            throw new StpFilterFileException(T.NotAFileBecause(e.Message));
        }
        var filters = new List<StpSavedFilter>();
        var skipped = new List<StpFilterFileSkip>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int index = 0;
        foreach (var entry in EntriesOf(root))
        {
            try
            {
                var view = ViewFrom(entry);
                if (!ids.Add(view.Id!)) throw new StpFilterException(T.IdTwice);
                filters.Add(view);
            }
            catch (StpFilterException e)
            {
                string? name = entry is JObject o ? Scalar(StpFilterValues.Get(o, "name")) : null;
                skipped.Add(new StpFilterFileSkip(index, string.IsNullOrWhiteSpace(name) ? null : name, e.Message));
            }
            index++;
        }
        return new StpFilterFileContent(filters.AsReadOnly(), skipped.AsReadOnly());
    }

    /// <summary>
    /// The one view a stored entry holds (a plan's or the Shared library's), under the id and name its record gives; null when it
    /// holds none this SDK reads: damaged, several, or by a newer STP.
    /// </summary>
    /// <param name="entry">The entry's JSON text</param>
    /// <param name="id">The record's id</param>
    /// <param name="name">The record's name; blank: the entry's own</param>
    public static StpSavedFilter? ReadEntry(string? entry, string? id, string? name)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(entry)) return null;
        try
        {
            var filters = Read(entry).Filters;
            return filters.Count == 1 ? filters[0].With(id!, string.IsNullOrWhiteSpace(name) ? filters[0].Name! : name!) : null;
        }
        catch (StpFilterFileException)
        {
            return null;
        }
    }

    /// <summary>A file holding the views.</summary>
    /// <param name="views">The views</param>
    /// <exception cref="StpFilterException">When one cannot be saved</exception>
    public static string Write(IEnumerable<StpSavedFilter> views) => Indented(new JObject(
        new JProperty("format", Format),
        new JProperty("v", FileVersion),
        new JProperty("filters", new JArray(views.Select(EntryOf)))));

    /// <summary>One view on its own.</summary>
    /// <param name="view">The view</param>
    /// <exception cref="StpFilterException">When it cannot be saved</exception>
    public static string WriteOne(StpSavedFilter view) => Indented(EntryOf(view));

    /// <summary>The view as the file holds it.</summary>
    /// <exception cref="StpFilterException">When it cannot be saved</exception>
    internal static JObject EntryOf(StpSavedFilter view)
    {
        if (view.Problem() is { } problem) throw new StpFilterException(T.CannotBeSaved(view.Name, problem));
        var o = new JObject(new JProperty("v", VersionFor(view)), new JProperty("id", view.Id), new JProperty("name", view.Name));
        if (view.Description != null) o.Add("description", view.Description);
        if (view.Filter != null) o.Add("filter", view.Filter.ToObject());
        if (view.FilterRestDimmed) o.Add("filterMode", "dim");
        if (view.Parts.Count > 0) o.Add("parts", new JArray(view.Parts.Select(p => p.Entry())));
        return o;
    }

    // The oldest entry version that holds the view, so an older STP reads what it can.
    private static int VersionFor(StpSavedFilter view)
    {
        if (view.Parts.Any(p => p.Kind == StpFilterPartKind.Phases)) return PhasesVersion;
        if (view.FilterRestDimmed || view.Parts.Any(p => p.HasDim)) return DimVersion;
        return view.Parts.Any(p => p.NeedsUnitsVersion) ? UnitsVersion : FileVersion;
    }

    // The file's entries: an export's list, or one entry on its own.
    private static IEnumerable<JToken> EntriesOf(JToken root)
    {
        if (root is not JObject o) throw new StpFilterFileException(T.NotAFile);
        bool Has(string name) => StpFilterValues.Get(o, name) != null;
        if (!Has("filters") && !Has("format"))
            return Has("filter") || Has("parts") ? new JToken[] { o } : throw new StpFilterFileException(T.NotAFile);
        if (StpFilterValues.Get(o, "format") is not { Type: JTokenType.String } format || (string?)format != Format
            || StpFilterValues.Get(o, "filters") is not JArray filters)
            throw new StpFilterFileException(T.NotAFile);
        if (VersionOf(o) is not <= FileVersion)
            throw new StpFilterFileException(T.NewerFile(StpFilterValues.Shown(StpFilterValues.Get(o, "v"))));
        return filters;
    }

    // The view an entry holds; a StpFilterException says why it holds none.
    private static StpSavedFilter ViewFrom(JToken token)
    {
        if (token is not JObject entry) throw new StpFilterException(T.NotAFilter);
        if (VersionOf(entry) is not { } version) throw new StpFilterException(T.VersionNotANumber);
        if (version > PhasesVersion) throw new StpFilterException(T.NewerEntry(StpFilterValues.NumberText(version)));
        string? name = Scalar(StpFilterValues.Get(entry, "name"));
        var filter = StpFilterValues.Get(entry, "filter") as JObject;
        var parts = version >= 2 && StpFilterValues.Get(entry, "parts") is JArray given ? given : new JArray();
        if (filter == null && parts.Count == 0) throw new StpFilterException(T.NoFilter);
        var view = new StpSavedFilter(
            version == 0 ? LegacyId(name) : Scalar(StpFilterValues.Get(entry, "id")),
            name,
            Scalar(StpFilterValues.Get(entry, "description")),
            filter == null ? null : StpFilter.From(filter),
            parts.Select(StpFilterPart.From).ToList(),
            StpFilterPart.IsDim(StpFilterValues.Get(entry, "filterMode")));
        return view.Problem() is { } problem ? throw new StpFilterException(problem) : view;
    }

    // Text, a number, true, false or null; an object or a list counts as nothing.
    private static string? Scalar(JToken? value) => value is JContainer ? null : StpFilterValues.ToText(value);

    // 0 when there is no "v"; null when it is there but is not a whole number.
    private static double? VersionOf(JObject o)
    {
        var v = StpFilterValues.Get(o, "v");
        if (v == null) return 0;
        if (v.Type is not (JTokenType.Integer or JTokenType.Float)) return null;
        double n = StpFilterValues.ToNumber(v);
        return n == Math.Floor(n) && !double.IsInfinity(n) ? n : null;
    }

    // An entry with no version has no id: one from its name is the same at every read, and a save keeps it.
    private static string? LegacyId(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        using var sha = SHA256.Create();
        return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes("stp-filter:" + name)).Take(16).Select(b => b.ToString("x2")));
    }

    private static string Indented(JObject o)
    {
        using var text = new StringWriter { NewLine = "\n" };
        using (var writer = new JsonTextWriter(text) { Formatting = Formatting.Indented })
            o.WriteTo(writer);
        return text.ToString();
    }
}
