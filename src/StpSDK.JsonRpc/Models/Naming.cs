using Newtonsoft.Json;
using System.Collections.Generic;

namespace StpSDK;

// The naming convention (STP-1706, STP-1823): contract schemas of the joined STP 5.12.1 contract
// (sdk-js bb4d027). The engine's own JSON, snake_case, unchanged by the bridge.

/// <summary>The layers a <see cref="StpRecognizer.PublishNamingAsync"/> can target.</summary>
public static class NamingTarget
{
    /// <summary>The server's layer, in force in every plan loaded on this engine.</summary>
    public const string Global = "global";
    /// <summary>The loaded plan's layer, saved and replicated with its plan data.</summary>
    public const string Plan = "plan";
}

/// <summary>The <see cref="NamingPublishResult.Status"/> values.</summary>
public static class NamingPublishStatus
{
    /// <summary>Stored, and the effective convention rebuilt (blocked items left out).</summary>
    public const string Applied = "applied";
    /// <summary>Nothing stored; the effects say what would change.</summary>
    public const string CheckOnly = "check_only";
    /// <summary>Someone published since the base stamp; nothing stored, and the notice is the current one.</summary>
    public const string StaleBase = "stale_base";
    /// <summary>Refused; see the message.</summary>
    public const string Refused = "refused";
}

/// <summary>
/// The effective naming convention (contract schema <c>NamingNotice</c>), as
/// <see cref="StpRecognizer.GetNamingAsync"/> answers it and <see cref="StpRecognizer.OnNamingChanged"/>
/// carries it: its full difference from the shipped baseline, never only what changed since the last
/// notice. Key anything derived from it by <see cref="Stamp"/>.
/// </summary>
public class NamingNotice
{
    /// <summary>The document's schema number, 1.</summary>
    [JsonProperty("schema")]
    public int Schema { get; set; }

    /// <summary><c>global</c>, or the session id routing to the loaded plan whose convention this is.</summary>
    [JsonProperty("scope")]
    public string Scope { get; set; }

    /// <summary>Identity of the effective convention (sixteen lower-case hex digits).</summary>
    [JsonProperty("stamp")]
    public string Stamp { get; set; }

    /// <summary>Identity of the shipped baseline alone.</summary>
    [JsonProperty("baseline_stamp")]
    public string BaselineStamp { get; set; }

    /// <summary>The layers folded over the baseline, lowest first. A publish's base stamp is its target layer's stamp here.</summary>
    [JsonProperty("layers")]
    public List<NamingLayerStamp> Layers { get; set; } = new();

    /// <summary>Every word list that differs from the baseline.</summary>
    [JsonProperty("word_lists")]
    public List<WordListDelta> WordLists { get; set; } = new();

    /// <summary>Every naming row that differs from the baseline.</summary>
    [JsonProperty("naming_rows")]
    public List<NamingRowDelta> NamingRows { get; set; } = new();

    /// <summary>Every registration the baseline does not have.</summary>
    [JsonProperty("registrations")]
    public List<NamingRegistration> Registrations { get; set; } = new();

    /// <summary>The conflict check's findings and the items the fold blocked.</summary>
    [JsonProperty("issues")]
    public List<NamingIssue> Issues { get; set; } = new();
}

/// <summary>The stamp of one layer folded into the effective convention (contract schema <c>NamingLayerStamp</c>).</summary>
public class NamingLayerStamp
{
    /// <summary><c>global</c> or <c>plan</c> (an engine may still report <c>session</c>).</summary>
    [JsonProperty("layer")]
    public string Layer { get; set; }

    /// <summary>The layer's content as stored; the base stamp a publish to this layer takes.</summary>
    [JsonProperty("stamp")]
    public string Stamp { get; set; }

    /// <summary>Plan layer only, optional: whether the plan's store holds this layer yet. Null when absent.</summary>
    [JsonProperty("stored", NullValueHandling = NullValueHandling.Ignore)]
    public bool? Stored { get; set; }

    /// <summary>Plan layer only, optional: the plan the layer belongs to (its scenario's poid); empty when no plan is loaded.</summary>
    [JsonProperty("plan_id", NullValueHandling = NullValueHandling.Ignore)]
    public string PlanId { get; set; }

    /// <summary>Plan layer only, optional: the id the engine gave the publish that set this layer.</summary>
    [JsonProperty("publish_id", NullValueHandling = NullValueHandling.Ignore)]
    public string PublishId { get; set; }

    /// <summary>Plan layer only, optional: ids of earlier publishes to this plan that the store has taken since.</summary>
    [JsonProperty("also_stored_publishes", NullValueHandling = NullValueHandling.Ignore)]
    public List<string> AlsoStoredPublishes { get; set; }
}

/// <summary>One finding of the conflict check, or one item the engine could not take (contract schema <c>NamingIssue</c>).</summary>
public class NamingIssue
{
    /// <summary>The class, stable to switch on (open: show an unknown one by its message).</summary>
    [JsonProperty("code")]
    public string Code { get; set; }

    /// <summary><c>note</c>, <c>warning</c> or <c>blocked</c> (not applied; the rest of the layer is).</summary>
    [JsonProperty("severity")]
    public string Severity { get; set; }

    /// <summary>Plain-language text for the author.</summary>
    [JsonProperty("message")]
    public string Message { get; set; }

    /// <summary>The layer the item came from; null for the convention as a whole.</summary>
    [JsonProperty("layer", NullValueHandling = NullValueHandling.Ignore)]
    public string Layer { get; set; }

    /// <summary>The list names, SICs or entries the issue is about.</summary>
    [JsonProperty("items")]
    public List<string> Items { get; set; } = new();
}

/// <summary>A word list registered to the designator feature its names are bound to (contract schema <c>NamingRegistration</c>).</summary>
public class NamingRegistration
{
    /// <summary>The list's nonterminal, upper case.</summary>
    [JsonProperty("list")]
    public string List { get; set; }

    /// <summary>The feature a name from the list is bound to; designator1 when null.</summary>
    [JsonProperty("feature", NullValueHandling = NullValueHandling.Ignore)]
    public string Feature { get; set; }
}

/// <summary>A word list that differs from the shipped baseline (contract schema <c>WordListDelta</c>).</summary>
public class WordListDelta
{
    [JsonProperty("name")]
    public string Name { get; set; }

    /// <summary>True when the baseline has no list of this name.</summary>
    [JsonProperty("is_new")]
    public bool IsNew { get; set; }

    /// <summary>The list's full effective content, in order: a name, or TERM&lt;TAB&gt;SPOKEN | ALT.</summary>
    [JsonProperty("entries")]
    public List<string> Entries { get; set; } = new();

    [JsonProperty("added")]
    public List<string> Added { get; set; } = new();

    [JsonProperty("removed")]
    public List<string> Removed { get; set; } = new();
}

/// <summary>A naming row that differs from the shipped baseline (contract schema <c>NamingRowDelta</c>).</summary>
public class NamingRowDelta
{
    /// <summary>The row key (a 2525D code prefix).</summary>
    [JsonProperty("sic")]
    public string Sic { get; set; }

    /// <summary>The full effective row.</summary>
    [JsonProperty("row")]
    public string Row { get; set; }

    /// <summary>The baseline row for this SIC; null when the row is new.</summary>
    [JsonProperty("baseline_row", NullValueHandling = NullValueHandling.Ignore)]
    public string BaselineRow { get; set; }
}

/// <summary>
/// One naming customization layer over the shipped baseline (contract schema <c>NamingCustomization</c>),
/// the same shape for the global and the plan layer. It holds only what differs; an empty one is no
/// customization. <see cref="StpRecognizer.PublishNamingAsync"/> sends it.
/// </summary>
public class NamingCustomization
{
    /// <summary>The document's schema number, 1; left out when null.</summary>
    [JsonProperty("schema", NullValueHandling = NullValueHandling.Ignore)]
    public int? Schema { get; set; }

    [JsonProperty("word_lists", NullValueHandling = NullValueHandling.Ignore)]
    public List<WordListChange> WordLists { get; set; }

    [JsonProperty("naming_rows", NullValueHandling = NullValueHandling.Ignore)]
    public List<NamingRowChange> NamingRows { get; set; }

    /// <summary>Registrations for lists the baseline does not register.</summary>
    [JsonProperty("registrations", NullValueHandling = NullValueHandling.Ignore)]
    public List<NamingRegistration> Registrations { get; set; }
}

/// <summary>A layer's change to one word list (contract schema <c>WordListChange</c>).</summary>
public class WordListChange
{
    [JsonProperty("name")]
    public string Name { get; set; }

    /// <summary><c>replace</c> (the default when null) or <c>extend</c>.</summary>
    [JsonProperty("mode", NullValueHandling = NullValueHandling.Ignore)]
    public string Mode { get; set; }

    /// <summary>replace: the whole list; extend: the entries to add.</summary>
    [JsonProperty("entries", NullValueHandling = NullValueHandling.Ignore)]
    public List<string> Entries { get; set; }

    /// <summary>extend only: entries to remove.</summary>
    [JsonProperty("remove", NullValueHandling = NullValueHandling.Ignore)]
    public List<string> Remove { get; set; }
}

/// <summary>A layer's change to one naming row (contract schema <c>NamingRowChange</c>).</summary>
public class NamingRowChange
{
    [JsonProperty("sic")]
    public string Sic { get; set; }

    /// <summary><c>replace</c> (the default when null) or <c>extend</c>.</summary>
    [JsonProperty("mode", NullValueHandling = NullValueHandling.Ignore)]
    public string Mode { get; set; }

    /// <summary>replace only: the full row; its first column must be the SIC.</summary>
    [JsonProperty("row", NullValueHandling = NullValueHandling.Ignore)]
    public string Row { get; set; }

    [JsonProperty("add_lists", NullValueHandling = NullValueHandling.Ignore)]
    public List<string> AddLists { get; set; }

    [JsonProperty("remove_lists", NullValueHandling = NullValueHandling.Ignore)]
    public List<string> RemoveLists { get; set; }
}

/// <summary>What a publish does (or, check-only, would do) to one target layer (contract schema <c>NamingLayerEffect</c>).</summary>
public class NamingLayerEffect
{
    [JsonProperty("layer")]
    public string Layer { get; set; }

    /// <summary>The layer's stamp before the publish (what the base stamp must equal).</summary>
    [JsonProperty("current_stamp")]
    public string CurrentStamp { get; set; }

    [JsonProperty("new_stamp")]
    public string NewStamp { get; set; }

    [JsonProperty("effective_stamp")]
    public string EffectiveStamp { get; set; }

    [JsonProperty("lists_added")]
    public List<string> ListsAdded { get; set; } = new();

    [JsonProperty("lists_changed")]
    public List<string> ListsChanged { get; set; } = new();

    [JsonProperty("lists_removed")]
    public List<string> ListsRemoved { get; set; } = new();

    [JsonProperty("rows_changed")]
    public List<string> RowsChanged { get; set; } = new();

    /// <summary>Entries gained, as LIST: entry.</summary>
    [JsonProperty("words_added")]
    public List<string> WordsAdded { get; set; } = new();

    /// <summary>Entries lost, as LIST: entry.</summary>
    [JsonProperty("words_removed")]
    public List<string> WordsRemoved { get; set; } = new();

    /// <summary>Global target only: how many distinct loaded plans the change reaches. Null when absent.</summary>
    [JsonProperty("sessions_reached", NullValueHandling = NullValueHandling.Ignore)]
    public int? SessionsReached { get; set; }

    /// <summary>Global target only: true when the engine cannot tell the plans open on it, so it gives no count.</summary>
    [JsonProperty("plans_unknown", NullValueHandling = NullValueHandling.Ignore)]
    public bool? PlansUnknown { get; set; }
}

/// <summary>
/// The answer to <see cref="StpRecognizer.PublishNamingAsync"/> (contract schema <c>NamingPublishResult</c>):
/// what was stored, or why nothing was. Returned for every status, <c>stale_base</c> and <c>refused</c>
/// included (which STP answers with success false).
/// </summary>
public class NamingPublishResult
{
    /// <summary>One of <see cref="NamingPublishStatus"/>.</summary>
    [JsonProperty("status")]
    public string Status { get; set; }

    /// <summary>The target as given.</summary>
    [JsonProperty("target")]
    public string Target { get; set; }

    /// <summary>Why a publish was refused; null otherwise.</summary>
    [JsonProperty("message")]
    public string Message { get; set; }

    /// <summary>The effective convention after the publish, as it would be, or as it is now. Null when the engine has none.</summary>
    [JsonProperty("notice")]
    public NamingNotice Notice { get; set; }

    /// <summary>One entry per target layer; empty for a refusal.</summary>
    [JsonProperty("effects")]
    public List<NamingLayerEffect> Effects { get; set; } = new();

    /// <summary>True for <c>applied</c>.</summary>
    [JsonIgnore]
    public bool IsApplied => Status == NamingPublishStatus.Applied;
}
