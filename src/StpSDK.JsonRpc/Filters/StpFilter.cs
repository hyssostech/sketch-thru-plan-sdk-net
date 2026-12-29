#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using T = StpSDK.StpFilterTexts;

namespace StpSDK;

/// <summary>
/// A filter over STP's scenario objects, held as plain JSON data. One object per node; "op" names the node:
/// <list type="bullet">
/// <item><description><c>{"op":"eq","attr":A,"value":V}</c>: the object's A is V</description></item>
/// <item><description><c>{"op":"in","attr":A,"values":[V,...]}</c>: A is one of the values</description></item>
/// <item><description><c>{"op":"range","attr":A,"min":V,"max":V}</c>: an ordered A within min..max, inclusive; one end may be
/// left out</description></item>
/// <item><description><c>{"op":"subtree","poid":P,"includeRoot":true}</c>: a unit and its subordinates at every level; in place
/// of "poid", <c>"unit":{"slot":"selected_unit"}</c> or <c>"unit":{"designator":"2-66 AR"}</c></description></item>
/// <item><description><c>{"op":"and"|"or","args":[...]}</c>, <c>{"op":"not","arg":...}</c></description></item>
/// </list>
/// A value may be a slot, <c>{"slot":S}</c> (see <see cref="StpFilterSlot.All"/>), filled when STP applies the filter. The
/// attributes are <see cref="StpFilterAttribute.All"/>.
/// </summary>
/// <remarks>
/// This SDK reads, checks and writes a filter; it does not apply one to objects. It writes only what this version knows: a key a
/// newer STP added to a node is not written back.
/// </remarks>
public sealed class StpFilter
{
    // One value in a filter: a literal ("value"), or a slot or a designator, which keep a saved filter free of one plan's ids.
    private sealed class Ref
    {
        public Ref(string kind, string? text) => (Kind, Text) = (kind, text);
        public string Kind { get; }
        public string? Text { get; }
        public bool IsValue => Kind == "value";
        public bool IsBlankValue => IsValue && string.IsNullOrWhiteSpace(Text);
    }

    // A node, as read. Which members are set depends on its op.
    private sealed class Node
    {
        public Node(string op) => Op = op;
        public string Op { get; }
        public string? Attr { get; set; }
        public IReadOnlyList<Ref> Refs { get; set; } = Array.Empty<Ref>(); // eq, in
        public Ref? Min { get; set; }
        public Ref? Max { get; set; }
        public Ref Unit { get; set; } = Literal(null); // subtree
        public bool IncludeRoot { get; set; }
        public bool Both { get; set; }
        public IReadOnlyList<Node> Args { get; set; } = Array.Empty<Node>(); // and, or; not has one
    }

    private readonly Node _root;

    private StpFilter(Node root) => _root = root;

    /// <summary>Reads a filter from its JSON text. One that is a filter may still be invalid: see <see cref="Validate"/>.</summary>
    /// <param name="json">The JSON text</param>
    /// <exception cref="StpFilterException">When it is not a filter</exception>
    public static StpFilter Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new StpFilterException(T.Empty);
        JToken token;
        try
        {
            token = StpFilterValues.Parse(json);
        }
        catch (JsonException e)
        {
            throw new StpFilterException(T.NotJson(e.Message));
        }
        return From(token);
    }

    /// <summary>Reads a filter from the object its JSON stands for.</summary>
    /// <param name="node">The object</param>
    /// <exception cref="StpFilterException">When it is not a filter</exception>
    public static StpFilter From(JToken? node) => new(NodeFrom(node));

    /// <summary>The filter as an object, keys in schema order.</summary>
    public JObject ToObject() => ToToken(_root);

    /// <summary>The filter as compact JSON, keys in schema order.</summary>
    public string ToJson() => ToObject().ToString(Formatting.None);

    /// <summary>What is wrong with the filter, one line per problem; empty when it is valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        Check(_root, errors);
        return errors;
    }

    /// <summary>The ids of one plan's objects the filter holds ("unit id123", "COA idC"): such a filter cannot be saved.</summary>
    public IReadOnlyList<string> PlanIds() => PlanIdsIn(_root).ToList();

    private static Ref Literal(string? text) => new("value", text);

    private static Ref? RefFrom(JToken? token)
    {
        if (!StpFilterValues.IsSet(token)) return null;
        if (token is not JContainer) return Literal(StpFilterValues.ToText(token));
        if (token is JObject o)
        {
            foreach (string kind in new[] { "slot", "designator" })
            {
                if (StpFilterValues.Get(o, kind) is JValue text) return new Ref(kind, StpFilterValues.ToText(text));
            }
        }
        throw new StpFilterException(T.BadValue);
    }

    private static Node NodeFrom(JToken? token)
    {
        if (token is not JObject o) throw new StpFilterException(T.NotObject);
        JToken? Field(string name) => StpFilterValues.Get(o, name);
        string? op = StpFilterValues.ToText(Field("op"));
        switch (op)
        {
            case "eq":
                return new Node(op)
                {
                    Attr = StpFilterValues.ToText(Field("attr")),
                    Refs = new[] { RefFrom(Field("value")) ?? Literal(null) },
                };
            case "in":
                return new Node(op)
                {
                    Attr = StpFilterValues.ToText(Field("attr")),
                    Refs = Field("values") is JArray values
                        ? values.Select(v => RefFrom(v) ?? Literal(null)).ToArray()
                        : Array.Empty<Ref>(),
                };
            case "range":
                return new Node(op)
                {
                    Attr = StpFilterValues.ToText(Field("attr")),
                    Min = RefFrom(Field("min")),
                    Max = RefFrom(Field("max")),
                };
            case "subtree":
                return new Node(op)
                {
                    Unit = RefFrom(Field("unit")) ?? Literal(StpFilterValues.ToText(Field("poid"))),
                    IncludeRoot = StpFilterValues.ToBool(Field("includeRoot")) ?? true,
                    Both = StpFilterValues.IsSet(Field("unit")) && StpFilterValues.IsSet(Field("poid")),
                };
            case "and":
            case "or":
                return new Node(op) { Args = Field("args") is JArray args ? args.Select(NodeFrom).ToArray() : Array.Empty<Node>() };
            case "not":
                if (!StpFilterValues.IsSet(Field("arg"))) throw new StpFilterException(T.NotNoArgument);
                return new Node(op) { Args = new[] { NodeFrom(Field("arg")) } };
            default:
                throw new StpFilterException(op == null ? T.NoOp : T.UnknownOp(op));
        }
    }

    private static void Check(Node node, List<string> errors)
    {
        switch (node.Op)
        {
            case "and":
            case "or":
            case "not":
                if (node.Args.Count == 0) errors.Add(T.NoArguments(node.Op));
                foreach (var arg in node.Args) Check(arg, errors);
                return;
            case "subtree":
                if (node.Both) errors.Add(T.SubtreeBoth);
                else CheckUnit(node.Unit, errors);
                return;
        }
        var attribute = StpFilterAttribute.Find(node.Attr);
        if (attribute == null)
        {
            errors.Add(T.UnknownAttribute(node.Attr));
        }
        else if (node.Op == "range")
        {
            CheckRange(node, attribute, errors);
        }
        else
        {
            if (node.Refs.All(r => r.IsBlankValue)) errors.Add(T.NoValues(node.Op, node.Attr));
            foreach (var r in node.Refs) CheckValue(r, attribute, errors, rangeEnd: false);
        }
    }

    private static void CheckValue(Ref r, StpFilterAttribute attribute, List<string> errors, bool rangeEnd)
    {
        if (r.Kind == "designator")
        {
            errors.Add(T.DesignatorNotHere);
        }
        else if (r.Kind == "slot")
        {
            var slot = StpFilterSlot.Find(r.Text);
            if (slot == null) errors.Add(T.UnknownSlot(r.Text));
            else if (slot.Attribute != attribute.Name) errors.Add(T.SlotNotFor(r.Text, attribute.Name));
        }
        else if (r.Text != null && !attribute.Accepts(r.Text, rangeEnd) && (rangeEnd || !r.IsBlankValue))
        {
            errors.Add(T.NotAValue(r.Text, attribute.Name));
        }
    }

    private static void CheckUnit(Ref r, List<string> errors)
    {
        if (r.Kind == "slot")
        {
            var slot = StpFilterSlot.Find(r.Text);
            if (slot == null) errors.Add(T.UnknownSlot(r.Text));
            else if (slot.Attribute != null) errors.Add(T.SlotNoUnit(r.Text));
        }
        else if (string.IsNullOrWhiteSpace(r.Text))
        {
            errors.Add(r.IsValue ? T.SubtreeNoPoid : T.SubtreeBlank);
        }
    }

    private static void CheckRange(Node node, StpFilterAttribute attribute, List<string> errors)
    {
        if (!attribute.Ordered)
        {
            errors.Add(T.RangeNotOrdered(attribute.Name));
            return;
        }
        if (node.Min == null && node.Max == null)
        {
            errors.Add(T.RangeNoEnds(attribute.Name));
            return;
        }
        double? KeyOfEnd(Ref? end)
        {
            if (end == null) return null;
            CheckValue(end, attribute, errors, rangeEnd: true);
            return end.IsValue ? attribute.KeyOf(end.Text) : null;
        }
        var min = KeyOfEnd(node.Min);
        var max = KeyOfEnd(node.Max);
        if (min > max) errors.Add(T.RangeBackwards(attribute.Name));
    }

    private static IEnumerable<string> PlanIdsIn(Node node)
    {
        switch (node.Op)
        {
            case "and":
            case "or":
            case "not":
                return node.Args.SelectMany(PlanIdsIn);
            case "range":
                return Array.Empty<string>();
            case "subtree":
                return node.Unit.IsValue && !node.Unit.IsBlankValue
                    ? new[] { "unit " + node.Unit.Text!.Trim() }
                    : Array.Empty<string>();
            default:
                return StpFilterAttribute.Find(node.Attr)?.PlanIdLabel is { } label
                    ? node.Refs.Where(r => r.IsValue && !r.IsBlankValue).Select(r => label + " " + r.Text!.Trim())
                    : Array.Empty<string>();
        }
    }

    private static JToken RefToken(Ref r, StpFilterAttribute? attribute = null)
    {
        if (!r.IsValue) return new JObject(new JProperty(r.Kind, r.Text));
        if (attribute?.Kind == "number" && attribute.KeyOf(r.Text) is { } n)
            return Math.Abs(n) < long.MaxValue && n == Math.Floor(n) ? new JValue((long)n) : new JValue(n);
        return new JValue(r.Text);
    }

    private static JObject ToToken(Node node)
    {
        var o = new JObject(new JProperty("op", node.Op));
        var attribute = StpFilterAttribute.Find(node.Attr);
        switch (node.Op)
        {
            case "and":
            case "or":
                o.Add("args", new JArray(node.Args.Select(ToToken)));
                break;
            case "not":
                o.Add("arg", ToToken(node.Args[0]));
                break;
            case "subtree":
                o.Add(node.Unit.IsValue ? "poid" : "unit", RefToken(node.Unit));
                o.Add("includeRoot", node.IncludeRoot);
                break;
            case "range":
                o.Add("attr", node.Attr);
                if (node.Min != null) o.Add("min", RefToken(node.Min, attribute));
                if (node.Max != null) o.Add("max", RefToken(node.Max, attribute));
                break;
            case "eq":
                o.Add("attr", node.Attr);
                o.Add("value", RefToken(node.Refs[0], attribute));
                break;
            default:
                o.Add("attr", node.Attr);
                o.Add("values", new JArray(node.Refs.Select(r => RefToken(r, attribute))));
                break;
        }
        return o;
    }
}
