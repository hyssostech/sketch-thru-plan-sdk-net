#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using T = StpSDK.StpFilterTexts;

namespace StpSDK;

/// <summary>What a part of a view holds.</summary>
public enum StpFilterPartKind
{
    /// <summary>A pane's column filter ("column").</summary>
    Column,
    /// <summary>The Sync Matrix slots ("slots").</summary>
    Slots,
    /// <summary>The quick-filter chips ("chips").</summary>
    Chips,
    /// <summary>Units picked by designator ("unit").</summary>
    Unit,
    /// <summary>A pre-defined Map filter ("preset").</summary>
    Preset,
    /// <summary>Tasks picked by hand ("tasks").</summary>
    Tasks,
    /// <summary>Symbols hidden by hand ("hidden").</summary>
    Hidden,
    /// <summary>A composed condition ("condition").</summary>
    Condition,
    /// <summary>The plan's phases that are on ("phases").</summary>
    Phases,
}

/// <summary>A unit picked by designator, with or without its subordinates.</summary>
public sealed class StpPickedUnit
{
    internal StpPickedUnit(string designator, bool subordinates) => (Designator, Subordinates) = (designator, subordinates);

    /// <summary>The unit's designator ("2-66 AR").</summary>
    public string Designator { get; }

    /// <summary>True when its subordinates at every level are picked with it.</summary>
    public bool Subordinates { get; }
}

/// <summary>A task picked by hand.</summary>
public sealed class StpPickedTask
{
    internal StpPickedTask(string id, string? shown) => (Id, Shown) = (id, shown);

    /// <summary>Its plan id.</summary>
    public string Id { get; }

    /// <summary>The words shown for it when it was picked, or null.</summary>
    public string? Shown { get; }
}

/// <summary>
/// A phase that is on, by its name and, as a hint, its id. To find it in a plan, look for the id first, so a rename keeps it,
/// and else for the name, ignoring case, so the view reads the same in another plan.
/// </summary>
public sealed class StpPickedPhase
{
    internal StpPickedPhase(string name, string? id) => (Name, Id) = (name, id);

    /// <summary>The phase's name.</summary>
    public string Name { get; }

    /// <summary>Its plan id, or null.</summary>
    public string? Id { get; }
}

/// <summary>
/// One part of a saved view: a pane's column filter, the Sync Matrix slots, the quick-filter chips, picked units, a pre-defined
/// Map filter, picked tasks, hidden symbols, a composed condition, or the plan's phases that are on. Which members are set
/// depends on <see cref="Kind"/>; the rest hold their defaults.
/// </summary>
public sealed class StpFilterPart
{
    private static readonly string[] Panes = { "taskOrg", "taskPane", "syncMatrix" };
    private static readonly Regex Whole = new(@"^[+-]?[0-9]+\z", RegexOptions.CultureInvariant);

    private StpFilterPart(StpFilterPartKind kind) => Kind = kind;

    /// <summary>Reads a part from its JSON text.</summary>
    /// <param name="json">The JSON text</param>
    /// <exception cref="StpFilterException">When it is not one</exception>
    public static StpFilterPart Parse(string json)
    {
        JToken token;
        try
        {
            token = StpFilterValues.Parse(json ?? "null");
        }
        catch (JsonException e)
        {
            throw new StpFilterException(T.PartNotJson(e.Message));
        }
        return From(token);
    }

    /// <summary>
    /// Reads a part from the object its JSON stands for, as a view's "parts" holds it. This is also how to make one:
    /// <c>StpFilterPart.From(JObject.FromObject(new { kind = "slots", from = 0, to = 10 }))</c>.
    /// </summary>
    /// <param name="node">The object</param>
    /// <exception cref="StpFilterException">When it is not one</exception>
    public static StpFilterPart From(JToken? node)
    {
        if (node is not JObject o) throw new StpFilterException(T.PartNotObject);
        var part = Read(o);
        part.RestDimmed = IsDim(StpFilterValues.Get(o, "mode"));
        if (part.RestDimmed && part.Kind is (StpFilterPartKind.Hidden or StpFilterPartKind.Chips))
            throw NotValid(T.NoMode(part.KindText));
        part.DimmedChips = Families(o, part);
        return part;
    }

    /// <summary>What the part holds.</summary>
    public StpFilterPartKind Kind { get; }

    /// <summary>The pane it came from ("taskOrg", "taskPane", "syncMatrix"), or null.</summary>
    public string? Pane { get; private set; }

    /// <summary>A column part's column key.</summary>
    public string? Column { get; private set; }

    /// <summary>A column part's header.</summary>
    public string? Header { get; private set; }

    /// <summary>A column part's ticked values, a tasks part's task ids or a hidden part's symbol ids, in ordinal order.</summary>
    public IReadOnlyList<string> Values { get; private set; } = Array.Empty<string>();

    /// <summary>A column part: true when "(Blanks)" is ticked.</summary>
    public bool Blanks { get; private set; }

    /// <summary>A slots part's first slot ("from").</summary>
    public int FirstSlot { get; private set; }

    /// <summary>A slots part's last slot ("to").</summary>
    public int LastSlot { get; private set; }

    /// <summary>The chips' bar key, or the Map filter's id.</summary>
    public string? Key { get; private set; }

    /// <summary>The chips' or the Map filter's label.</summary>
    public string? Label { get; private set; }

    /// <summary>A condition part's filter, or the condition a column part maps to (null: none).</summary>
    public StpFilter? Condition { get; private set; }

    /// <summary>A unit part's units.</summary>
    public IReadOnlyList<StpPickedUnit> PickedUnits { get; private set; } = Array.Empty<StpPickedUnit>();

    /// <summary>A tasks part's tasks, in the order of <see cref="Values"/>.</summary>
    public IReadOnlyList<StpPickedTask> PickedTasks { get; private set; } = Array.Empty<StpPickedTask>();

    /// <summary>
    /// A phases part's phases, in ordinal order of name, then id. A task that is in any of them
    /// (<see cref="StpPhase.Contains"/>) passes.
    /// </summary>
    public IReadOnlyList<StpPickedPhase> PickedPhases { get; private set; } = Array.Empty<StpPickedPhase>();

    /// <summary>True when what fails the part is dimmed and stays; false when it is hidden.</summary>
    public bool RestDimmed { get; private set; }

    /// <summary>The chip families ("Affiliation") whose rest is dimmed; empty for any other part.</summary>
    public IReadOnlyList<string> DimmedChips { get; private set; } = Array.Empty<string>();

    /// <summary>True when the part, or a chip family of it, dims what it leaves out.</summary>
    public bool HasDim => RestDimmed || DimmedChips.Count > 0;

    /// <summary>True when the part names things by an id of one plan (picked tasks, hidden symbols): its view never leaves the plan.</summary>
    public bool HoldsPlanIds => Kind is StpFilterPartKind.Tasks or StpFilterPartKind.Hidden;

    /// <summary>What is wrong with its condition, one line per problem.</summary>
    public IReadOnlyList<string> Validate() => Condition?.Validate() ?? Array.Empty<string>();

    /// <summary>The plan ids its condition names, which it never may (picked tasks and hidden symbols are not counted).</summary>
    public IReadOnlyList<string> PlanIds() => Condition?.PlanIds() ?? Array.Empty<string>();

    private string KindText => Kind.ToString().ToLowerInvariant();

    private bool IsOneSubtree => PickedUnits.Count == 1 && PickedUnits[0].Subordinates;

    /// <summary>True for a unit part STP reads only since entry version 3: several units, or one without its subordinates.</summary>
    internal bool NeedsUnitsVersion => Kind == StpFilterPartKind.Unit && !IsOneSubtree;

    /// <summary>True for "dim", false when there is no mode. A mode this SDK does not know is an error, never read as hide.</summary>
    internal static bool IsDim(JToken? mode)
    {
        if (mode == null) return false;
        if (mode.Type == JTokenType.String && (string?)mode == "dim") return true;
        throw new StpFilterException(T.NotAMode(StpFilterValues.Shown(mode)));
    }

    /// <summary>The part as the file holds it, its mode aside.</summary>
    internal JObject Fields()
    {
        var o = new JObject(new JProperty("kind", KindText));
        switch (Kind)
        {
            case StpFilterPartKind.Column:
                o.Add("pane", Pane);
                o.Add("column", Column);
                o.Add("header", Header);
                o.Add("values", new JArray(Values));
                if (Blanks) o.Add("blanks", true);
                if (Condition != null) o.Add("condition", Condition.ToObject());
                break;
            case StpFilterPartKind.Slots:
                o.Add("from", FirstSlot);
                o.Add("to", LastSlot);
                break;
            case StpFilterPartKind.Chips:
                o.Add("key", Key);
                o.Add("label", Label);
                break;
            case StpFilterPartKind.Unit when IsOneSubtree:
                o.Add("designator", PickedUnits[0].Designator);
                break;
            case StpFilterPartKind.Unit:
                o.Add("units", new JArray(PickedUnits.Select(u => new JObject(
                    new JProperty("designator", u.Designator), new JProperty("subordinates", u.Subordinates)))));
                break;
            case StpFilterPartKind.Preset:
                o.Add("id", Key);
                o.Add("label", Label);
                break;
            case StpFilterPartKind.Tasks:
                o.Add("items", new JArray(PickedTasks.Select(t =>
                {
                    var item = new JObject(new JProperty("id", t.Id));
                    if (t.Shown != null) item.Add("shown", t.Shown);
                    return item;
                })));
                break;
            case StpFilterPartKind.Hidden:
                o.Add("ids", new JArray(Values));
                break;
            case StpFilterPartKind.Condition:
                o.Add("filter", Condition!.ToObject());
                break;
            case StpFilterPartKind.Phases:
                o.Add("items", new JArray(PickedPhases.Select(p =>
                {
                    var item = new JObject(new JProperty("name", p.Name));
                    if (p.Id != null) item.Add("id", p.Id);
                    return item;
                })));
                break;
        }
        return o;
    }

    /// <summary>The part as the file holds it. The rest hidden is written as nothing, so a view without a dim is written as before.</summary>
    internal JObject Entry()
    {
        var o = Fields();
        if (RestDimmed) o.Add("mode", "dim");
        if (DimmedChips.Count > 0) o.Add("dim", new JArray(DimmedChips));
        return o;
    }

    private static StpFilterException NotValid(string why) => new(T.PartNotValid(why));

    // Reads a field of a part; what is wrong with the field is wrong with the part.
    private static TValue Field<TValue>(Func<TValue> read)
    {
        try
        {
            return read();
        }
        catch (StpFilterException e)
        {
            throw NotValid(e.Message);
        }
    }

    private static string? Text(JToken? value) => Field(() => StpFilterValues.ToText(value));

    private static string Required(JObject o, string name)
    {
        string? given = Text(StpFilterValues.Get(o, name));
        return string.IsNullOrWhiteSpace(given) ? throw NotValid(T.PartNeeds(name)) : given!;
    }

    private static int WholeNumber(JObject o, string name)
    {
        var value = StpFilterValues.Get(o, name);
        double n = double.NaN;
        if (value?.Type is JTokenType.Integer or JTokenType.Float)
            n = StpFilterValues.ToNumber(value);
        else if (value?.Type == JTokenType.String && Whole.IsMatch(((string)value!).Trim()))
            n = StpFilterValues.ToNumber(new JValue(System.Numerics.BigInteger.Parse(
                ((string)value!).Trim(), System.Globalization.CultureInfo.InvariantCulture)));
        return n == Math.Floor(n) && Math.Abs(n) <= int.MaxValue ? (int)n : throw NotValid(T.NotWhole(name));
    }

    private static JArray List(JObject o, string name, string none) =>
        StpFilterValues.Get(o, name) as JArray ?? throw new StpFilterException(none);

    private static List<JObject> Objects(JArray items, string notObject) =>
        items.Select(i => i as JObject ?? throw new StpFilterException(notObject)).ToList();

    private static StpFilterPart Read(JObject o)
    {
        string? kind = Text(StpFilterValues.Get(o, "kind"));
        switch (kind)
        {
            case "column":
                return ReadColumn(o);
            case "slots":
                return ReadSlots(o);
            case "chips":
                return new StpFilterPart(StpFilterPartKind.Chips) { Key = Required(o, "key"), Label = Required(o, "label") };
            case "unit":
                return new StpFilterPart(StpFilterPartKind.Unit) { PickedUnits = ReadUnits(o) };
            case "preset":
                return new StpFilterPart(StpFilterPartKind.Preset) { Key = Required(o, "id"), Label = Required(o, "label") };
            case "tasks":
                return ReadTasks(o);
            case "hidden":
                return new StpFilterPart(StpFilterPartKind.Hidden)
                {
                    Values = StpFilterValues.SortedSet(Ids(List(o, "ids", T.HiddenNoIds).Select(Text).ToList())),
                };
            case "condition":
                return new StpFilterPart(StpFilterPartKind.Condition)
                {
                    Condition = StpFilter.From(StpFilterValues.Get(o, "filter") as JObject
                        ?? throw new StpFilterException(T.ConditionNoFilter)),
                };
            case "phases":
                return ReadPhases(o);
            default:
                throw new StpFilterException(T.PartKind(kind));
        }
    }

    private static StpFilterPart ReadColumn(JObject o)
    {
        var values = List(o, "values", T.ColumnNoValues).Select(Text).ToList();
        bool blanks = Field(() => StpFilterValues.ToBool(StpFilterValues.Get(o, "blanks"))) == true;
        var condition = StpFilterValues.Get(o, "condition") is JObject c ? StpFilter.From(c) : null;
        string? pane = Text(StpFilterValues.Get(o, "pane"));
        if (!Panes.Contains(pane)) throw NotValid(T.NotAPane(pane));
        string? column = Text(StpFilterValues.Get(o, "column"));
        if (string.IsNullOrWhiteSpace(column)) throw NotValid(T.ColumnNoColumn);
        string? header = Text(StpFilterValues.Get(o, "header"));
        return new StpFilterPart(StpFilterPartKind.Column)
        {
            Pane = pane,
            Column = column,
            Header = string.IsNullOrWhiteSpace(header) ? column : header,
            Values = StpFilterValues.SortedSet(values.Where(v => v != null).Select(v => v!)),
            Blanks = blanks,
            Condition = condition,
        };
    }

    private static StpFilterPart ReadSlots(JObject o)
    {
        int from = WholeNumber(o, "from"), to = WholeNumber(o, "to");
        if (from < 0 || to < from) throw NotValid(T.SlotsNotARange(from, to));
        return new StpFilterPart(StpFilterPartKind.Slots) { Pane = "syncMatrix", FirstSlot = from, LastSlot = to };
    }

    private static IReadOnlyList<StpPickedUnit> ReadUnits(JObject o)
    {
        if (StpFilterValues.Get(o, "units") is not JArray units)
            return new[] { new StpPickedUnit(Required(o, "designator").Trim(), true) };
        var read = Objects(units, T.UnitNotObject)
            .Select(u => (Designator: Text(StpFilterValues.Get(u, "designator")),
                Subordinates: Field(() => StpFilterValues.ToBool(StpFilterValues.Get(u, "subordinates"))) != false))
            .ToList();
        if (read.Count == 0) throw NotValid(T.UnitsNone);
        if (read.Any(u => string.IsNullOrWhiteSpace(u.Designator))) throw NotValid(T.UnitsBlank);
        return read.Select(u => (Designator: u.Designator!.Trim(), u.Subordinates))
            .Distinct()
            .OrderBy(u => u.Designator, StringComparer.Ordinal).ThenByDescending(u => u.Subordinates)
            .Select(u => new StpPickedUnit(u.Designator, u.Subordinates))
            .ToList().AsReadOnly();
    }

    private static StpFilterPart ReadTasks(JObject o)
    {
        var items = Objects(List(o, "items", T.TasksNoItems), T.TaskNotObject);
        var words = items.Select(t => Text(StpFilterValues.Get(t, "shown"))).ToList();
        var ids = Ids(items.Select(t => Text(StpFilterValues.Get(t, "id"))).ToList());
        // A task picked twice keeps the first words it had.
        var shown = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int i = 0; i < ids.Count; i++)
        {
            if (!shown.TryGetValue(ids[i], out string? had) || had == null)
                shown[ids[i]] = string.IsNullOrWhiteSpace(words[i]) ? null : words[i]!.Trim();
        }
        var values = StpFilterValues.SortedSet(ids);
        return new StpFilterPart(StpFilterPartKind.Tasks)
        {
            Values = values,
            PickedTasks = values.Select(id => new StpPickedTask(id, shown[id])).ToList().AsReadOnly(),
        };
    }

    private static StpFilterPart ReadPhases(JObject o)
    {
        var picked = Objects(List(o, "items", T.PhasesNoItems), T.PhaseNotObject)
            .Select(p => (Name: Text(StpFilterValues.Get(p, "name")), Id: Text(StpFilterValues.Get(p, "id"))))
            .ToList();
        if (picked.Count == 0) throw NotValid(T.PhasesNone);
        if (picked.Any(p => string.IsNullOrWhiteSpace(p.Name))) throw NotValid(T.PhasesNoName);
        return new StpFilterPart(StpFilterPartKind.Phases)
        {
            // One id is one phase, by the first name it had; without an id, one name is one phase.
            PickedPhases = picked.Select(p => new StpPickedPhase(p.Name!.Trim(), string.IsNullOrWhiteSpace(p.Id) ? null : p.Id!.Trim()))
                .GroupBy(p => (p.Id != null, p.Id ?? p.Name)).Select(g => g.First())
                .OrderBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Id ?? "", StringComparer.Ordinal)
                .ToList().AsReadOnly(),
        };
    }

    // The ids of a part, trimmed; at least one, and none of them blank.
    private static List<string> Ids(List<string?> ids)
    {
        if (ids.Count == 0) throw NotValid(T.IdsNone);
        if (ids.Any(string.IsNullOrWhiteSpace)) throw NotValid(T.IdsBlank);
        return ids.Select(id => id!.Trim()).ToList();
    }

    // The chip families whose rest is dimmed; a part of another kind has none.
    private static IReadOnlyList<string> Families(JObject o, StpFilterPart part)
    {
        var dim = StpFilterValues.Get(o, "dim");
        if (dim == null) return Array.Empty<string>();
        if (dim is not JArray given) throw new StpFilterException(T.FamiliesNotAList(StpFilterValues.Shown(dim)));
        var families = StpFilterValues.SortedSet(given.Select(Text).ToList().Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f!));
        if (part.Kind != StpFilterPartKind.Chips && families.Count > 0) throw NotValid(T.NoFamilies(part.KindText));
        return families;
    }
}
