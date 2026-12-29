using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;

namespace StpSDK;

/// <summary>
/// A saved view of This plan or of the Shared library, as STP holds it (STP-1821; contract schema
/// <c>SavedView</c>). <see cref="StpRecognizer.GetPlanViewsAsync"/> and
/// <see cref="StpRecognizer.ListSharedViewsAsync"/> list them; the write results and the view events
/// carry them. <see cref="ToSavedFilter"/> gives the view to read and change. To send one back, use
/// <see cref="SavedViewInput.From"/>, or <see cref="SavedViewInput.FromSavedFilter"/> after a change.
/// </summary>
public class SavedView
{
    /// <summary>The stable id; a rename keeps it.</summary>
    [JsonProperty("id")]
    public string Id { get; set; }

    /// <summary>The view's name; it wins over the entry's own.</summary>
    [JsonProperty("name")]
    public string Name { get; set; }

    /// <summary>
    /// The view as one entry of an STP filter file (contract schema <c>FilterFileEntry</c>:
    /// <c>v</c>, <c>id</c>, <c>name</c>, <c>description</c>, <c>filter</c>, <c>parts</c>), kept raw,
    /// exactly as sent. Null when the stored one is damaged.
    /// </summary>
    [JsonProperty("filter")]
    public JObject Filter { get; set; }

    /// <summary>Who wrote this version: the user the client registered with, else the client. May be null.</summary>
    [JsonProperty("author")]
    public string Author { get; set; }

    /// <summary>This version's stamp, changed by every write: the <c>baseStamp</c> of a later change.</summary>
    [JsonProperty("stamp")]
    public string Stamp { get; set; }

    /// <summary>When this version was written, as STP sent it (not reformatted).</summary>
    [JsonProperty("written")]
    public string Written { get; set; }

    /// <summary>
    /// The view to read, change and send back, under the id and name of this record. Null when this SDK
    /// cannot read it: damaged, or written by a newer STP.
    /// </summary>
    public StpSavedFilter ToSavedFilter() =>
        StpFilterFile.ReadEntry(Filter?.ToString(Formatting.None), Id, Name);
}

/// <summary>
/// A saved view as a client sends it (contract schema <c>SavedViewInput</c>): its id, name and
/// filter-file entry. A <see cref="SavedView"/> read from STP can be sent back with <see cref="From"/>.
/// </summary>
public class SavedViewInput
{
    /// <summary>The view's stable id, chosen by its creator. Wins over the entry's own.</summary>
    [JsonProperty("id")]
    public string Id { get; set; }

    /// <summary>The view's name. Wins over the entry's own, so a rename changes only this.</summary>
    [JsonProperty("name")]
    public string Name { get; set; }

    /// <summary>The filter-file entry (contract schema <c>FilterFileEntry</c>), sent as it is. Required.</summary>
    [JsonProperty("filter")]
    public JObject Filter { get; set; }

    /// <summary>The input that sends <paramref name="view"/> back as it was read.</summary>
    public static SavedViewInput From(SavedView view) =>
        view == null ? null : new SavedViewInput { Id = view.Id, Name = view.Name, Filter = view.Filter };

    /// <summary>
    /// The input that sends <paramref name="view"/>. It holds only what this SDK version knows: to send a
    /// view back untouched, use <see cref="From"/>.
    /// </summary>
    /// <exception cref="StpFilterException">The view cannot be saved: see <see cref="StpSavedFilter.Problem"/>.</exception>
    public static SavedViewInput FromSavedFilter(StpSavedFilter view) =>
        view == null ? null : new SavedViewInput { Id = view.Id, Name = view.Name, Filter = StpFilterFile.EntryOf(view) };
}

/// <summary>The <see cref="PlanViewResult.Status"/> values of the contract. A later engine may send others.</summary>
public static class PlanViewStatus
{
    /// <summary>The write was stored.</summary>
    public const string Done = "done";
    /// <summary>Someone wrote the view since it was read, or an add of an id the plan holds. Nothing stored.</summary>
    public const string Stale = "stale";
    /// <summary>The view is no longer in the plan. Nothing stored.</summary>
    public const string Gone = "gone";
    /// <summary>The session has no active scenario. Nothing stored.</summary>
    public const string NoScenario = "no_scenario";
}

/// <summary>The <see cref="SharedViewResult.Status"/> values of the contract. A later engine may send others.</summary>
public static class SharedViewStatus
{
    /// <summary>The write was stored.</summary>
    public const string Done = "done";
    /// <summary>Someone wrote the view since it was read, or a blank baseStamp for an id the library holds. Nothing stored.</summary>
    public const string Stale = "stale";
    /// <summary>The view is no longer in the library. Nothing stored.</summary>
    public const string Gone = "gone";
    /// <summary>Another view has the name, ignoring case. Nothing stored.</summary>
    public const string NameTaken = "name_taken";
    /// <summary>The view picks tasks or hides symbols of one plan. Nothing stored.</summary>
    public const string PlanOnly = "plan_only";
    /// <summary>The view is not valid. Nothing stored.</summary>
    public const string Invalid = "invalid";
    /// <summary>This server has no Shared library it can use. Nothing stored.</summary>
    public const string Unavailable = "unavailable";
}

/// <summary>What became of a write to This plan's saved views (contract schema <c>PlanViewResult</c>).</summary>
public class PlanViewResult
{
    /// <summary>One of <see cref="PlanViewStatus"/>; a string, so an unknown status is kept.</summary>
    [JsonProperty("status")]
    public string Status { get; set; }

    /// <summary>Why it was refused, to show the user; null when done.</summary>
    [JsonProperty("message")]
    public string Message { get; set; }

    /// <summary>The view as STP holds it now; null when it holds none.</summary>
    [JsonProperty("view")]
    public SavedView View { get; set; }

    /// <summary>True when the write was stored.</summary>
    [JsonIgnore]
    public bool IsDone => Status == PlanViewStatus.Done;
}

/// <summary>What became of a write to the Shared library (contract schema <c>SharedViewResult</c>).</summary>
public class SharedViewResult
{
    /// <summary>One of <see cref="SharedViewStatus"/>; a string, so an unknown status is kept.</summary>
    [JsonProperty("status")]
    public string Status { get; set; }

    /// <summary>Why it was refused, to show the user; null when done.</summary>
    [JsonProperty("message")]
    public string Message { get; set; }

    /// <summary>The view as STP holds it now; null when it holds none.</summary>
    [JsonProperty("view")]
    public SavedView View { get; set; }

    /// <summary>True when the write was stored.</summary>
    [JsonIgnore]
    public bool IsDone => Status == SharedViewStatus.Done;
}

/// <summary>The Shared library (contract schema <c>SharedViewList</c>).</summary>
public class SharedViewList
{
    /// <summary>False when this server has no Shared library it can use.</summary>
    [JsonProperty("available")]
    public bool Available { get; set; }

    /// <summary>Why it is not available; null when it is.</summary>
    [JsonProperty("reason")]
    public string Reason { get; set; }

    /// <summary>The views, by name; empty when not available.</summary>
    [JsonProperty("views")]
    public List<SavedView> Views { get; set; } = new();
}
