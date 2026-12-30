using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;

namespace StpSDK;

/// <summary>
/// A phase of the plan: a named, coloured range of time slots, shared by everyone in the session (STP-2100; contract
/// schema <c>Phase</c>). A plan has one set of phases; they may overlap and leave gaps. Which tasks are in a phase is
/// worked out (<see cref="Contains"/>), never stored.
/// </summary>
/// <remarks>
/// A phase read from STP can be changed and sent back: what STP alone writes (its timestamps and version) is not sent.
/// </remarks>
public class StpPhase : StpObject
{
    /// <summary>
    /// The names of the phase colours this SDK knows, in the order STP gives them to new phases (generated from STP). A new
    /// phase, or a phase whose colour changes, takes one of these. A later STP may send another name.
    /// </summary>
    public static IReadOnlyList<string> ColorNames { get; } =
        StpFilterValues.Embedded("stp-filter-table.json")["phaseColors"].Select(c => (string)c).ToList().AsReadOnly();

    /// <summary>Type of item: "plan_phase".</summary>
    public override string Type { get; set; } = "plan_phase";

    /// <summary>The phase's name. Two clients naming at the same moment can leave two phases with one name: show both.</summary>
    [JsonProperty("name")]
    public string Name { get; set; }

    /// <summary>The first time slot of the phase.</summary>
    [JsonProperty("startTime")]
    public int StartTime { get; set; }

    /// <summary>The last time slot of the phase, included in it.</summary>
    [JsonProperty("endTime")]
    public int EndTime { get; set; }

    /// <summary>
    /// The name of the phase's colour; the app gives it its value. Usually one of <see cref="ColorNames"/>, but a later STP
    /// may send another name: show such a phase in a neutral colour, and send the name back unchanged.
    /// </summary>
    [JsonProperty("color")]
    public string Color { get; set; }

    /// <summary>What the phase is for, in free text; may be empty.</summary>
    [JsonProperty("description")]
    public override string Description { get; set; } = string.Empty;

    /// <summary>
    /// True when the task is in this phase: their slots overlap, first and last slot included, or the task has no time
    /// (0-0 or none), which puts it in every phase.
    /// </summary>
    /// <remarks>
    /// The rule is STP's; it is written again here so a client can draw a plan without asking for each task. The tests
    /// check it against rows recorded from STP.
    /// </remarks>
    /// <param name="task">The task; null is a task with no time.</param>
    public bool Contains(StpTask task)
    {
        int from = task?.StartTime ?? 0, to = task?.EndTime ?? 0;
        return (from == 0 && to == 0) || (from <= EndTime && to >= StartTime);
    }

    /// <summary>The phase as the write calls send it (contract schema <c>PhaseInput</c>); what is not set is left out.</summary>
    internal Dictionary<string, object> ToInput()
    {
        var input = new Dictionary<string, object> { ["name"] = Name, ["startTime"] = StartTime, ["endTime"] = EndTime };
        if (!string.IsNullOrEmpty(Poid)) input["poid"] = Poid;
        if (Color != null) input["color"] = Color;
        if (!string.IsNullOrEmpty(Description)) input["description"] = Description;
        if (Extensions != null) input["extensions"] = Extensions;
        return input;
    }
}

/// <summary>The <see cref="StpPhaseOutcome.Status"/> values of the contract. A later engine may send others.</summary>
public static class StpPhaseStatus
{
    /// <summary>The write was stored.</summary>
    public const string Done = "done";
    /// <summary>Someone wrote the phase since it was read, or an add of an id the plan holds. Nothing stored.</summary>
    public const string Stale = "stale";
    /// <summary>The phase is no longer in the plan. Nothing stored.</summary>
    public const string Gone = "gone";
    /// <summary>The session has no active scenario. Nothing stored.</summary>
    public const string NoScenario = "no_scenario";
    /// <summary>Another phase has the name, ignoring case. Nothing stored.</summary>
    public const string NameTaken = "name_taken";
}

/// <summary>What became of a write to the plan's phases (contract schema <c>PhaseResult</c>).</summary>
public class StpPhaseOutcome
{
    /// <summary>One of <see cref="StpPhaseStatus"/>; a string, so an unknown status is kept.</summary>
    [JsonProperty("status")]
    public string Status { get; set; }

    /// <summary>Why it was refused, to show the user; null when done.</summary>
    [JsonProperty("message")]
    public string Message { get; set; }

    /// <summary>
    /// The phase as STP holds it now (for <c>name_taken</c>, the one that has the name); null when it holds none, and after
    /// a delete.
    /// </summary>
    [JsonProperty("phase")]
    public StpPhase Phase { get; set; }

    /// <summary>True when the write was stored.</summary>
    [JsonIgnore]
    public bool IsDone => Status == StpPhaseStatus.Done;
}
