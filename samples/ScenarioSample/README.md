# Scenario Sample Overview


This sample extends the [Tasking sample](../TaskingSample), adding capabilities to manipulate scenario data:

* Creating a new blank scenario
* Joining a scenario that is already loaded in STP
* Saving a scenario to persistent/external storage
* Loading a scenario from persistent/external storage
* Snapshots of the scenario as an object set, loaded back as a new scenario, imported into the current one or
  synchronized with the session - with a load timeout, and the engine's report when a load does not complete
* Batches: following the BatchStarted / BatchEnded events and the batchId each object event carries
* Saved views (STP 5.12.1): named filters kept with the plan, and the Shared library every plan on the server reads

Here just the particular aspects illustrated by the sample are described.
Details shared by all samples are described in the [main samples page](../README.md). 
Common rendering and other map operations are described in the 
[Mapping class documentation](../../plugins/Mapping/SimpleMapPlugin/README.md).

## STP Scenarios

STP scenarios are collections of related objects. These objects may
include Symbols of various affiliations, Tasks, and Task Org/ORBATs.
It is up to the users to decide what makes sense to keep within a scenario.

The simplest configuration associates a scenario to a single friendly and a single hostile 
COA. That is what is demonstrated in the present sample.
STP offers additional capabilities for managing Roles and COAs that may be
employed to support scenarios in which users can switch amongst multiple roles and
work on different COAs within a single scenario, for example grouping together
all COAs being considered for a particular mission.
This aspect is outside of the scope of the present sample and is described
elsewhere. 

STP supports collaboration, making it possible for multiple (disparate) user interface apps connected 
to the STP Engine to provide users means to collaborate, by observing and building upon each other's
actions, as they speak and sketch to create and edit symbols and tasks. 

These data, shared via the Engine, is what is referred to as a `scenario`, or `session` (which are used interchangeably in this document). 
Each instance of the Engine handles a single scenario/session at a time. 
Users access this shared context via one or more user interface apps (such as the samples).
These apps may connect and disconnect at any time, and can be used simultaneously or at 
distinct times.

In this sample, the SDK capabilities for managing this potentially shared context are presented, 
illustrating how new scenarios can be created, how an app can retrieve the current scenario 
("joining a session"), and how scenarios can be saved and loaded  to/from persistent/external storage.


## Startup check

Since an app may connect to STP when a scenario might have been already loaded or populated by other 
components, apps may consider checking STP's state and offering users the option to join an existing
session or create a new one.
In this sample, the `Connect()` method is extended to test and present users this option.

`HasActiveScenarioAsync()` is used to check if STP already has a loaded scenario or not.
Additional details can be retrieved via the `GetActiveScenarioDescriptionAsync()` method,
which returns a `PlanningScenario` object with additional scenario properties.

`DoJoinScenarioAsync()` and `DoNewScenarioAsync()` methods contain the specific SDK
commands for joining and creating new scenarios. These are discussed in further detail 
in the next sections.

```csharp
// Offer to join ongoing session if there is one, or start new scenario otherwise
if (await _stpRecognizer.HasActiveScenarioAsync())
{
    if (DialogResult.Yes == MessageBox.Show(
        $"Join current STP scenario? Yes to Join, No to reset to a new scenario", 
        "Scenario Option", 
        MessageBoxButtons.YesNo))
    {
        await DoJoinScenarioAsync();
        return true;
    }
}

// Start new empty scenario
await DoNewScenarioAsync();
```

## Creating new blank scenarios

`CreateNewScenarioAsync()` initializes a new scenario in STP. Any previous loaded scenario is discarded.
As a consequence, multiple delete operations may be issued by the Engine, to clear out the context
of potentially multiple apps that may be connected to the Engine session.

NOTE: in this sample, entities that are removed, created, changed as a result of the scenario operations
are displayed on the user interface as the operations unfold. 
This is a simple approach that works well enough for small number of symbols.
For realistic, larger scenarios, the delays introduced by the piece-meal display will be normally
too noticeable.
A different design can be considered, in which progress is shown in a more economical fashion, 
with the full details becoming available after the conclusion of the operation.

```csharp
private async Task DoNewScenarioAsync()
{
    await PerformLongOp( async () =>
    {
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "---------------------------------");
        string name = $"StpSDKSample{DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")}";
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"Creating new scenario: {name}");

        // Launch operation
        CancellationTokenSource cts = new();
        cts.CancelAfter(TimeSpan.FromSeconds(TimeOutSec));
        await _stpRecognizer.CreateNewScenarioAsync(name, cts.Token);
    });
}
```

The optional `CancellationToken` parameter provides means to establish a time out, or otherwise allow
for ongoing operations to be terminated. 
If not successfully completed before the set cancellation time, a `OperationCanceledException` is thrown.
If no token is provided, then a 10 seconds default timeout is used. This is enough for regular STP operations, 
but may not be sufficient for scenario operations, where a larger volume of entities has to be processed.

In this sample, a common timeout message is displayed for any of the scenario operations, within the 
`PerformLongOp()` sample code utility method.
This method invokes a scenario operation provided as a parameter in a context where buttons are disabled
and progress indication is provided - in this case just via a Wait cursor.

The actual operation if performed within a separate thread, but in this simple app, that is not strictly necessary,
as the intention is to keep users from starting new operations in the first place.

```csharp
private async Task PerformLongOp(Func<Task> action)
{
    try
    {
        // Set wait cursor and disable all buttons
        Application.UseWaitCursor = true;
        Application.DoEvents();
        groupBoxScenario.Enabled = false;

        // Perform the action in its own thread - side effects will be handled on the UI thread, 
        // as panels and map are updated
        await Task.Run(async () => 
            await action()
        );
    }
    catch (OperationCanceledException)
    {
        _logger.LogWarning($"Operation timed out after {TimeOutSec}");
        MessageBox.Show("Operation is taking too long. Please retry if needed", 
            "Timeout", 
            MessageBoxButtons.OK);
    }
    catch (Exception ex)
    {
        _logger.LogError($"Operation failed: {ex}");
        MessageBox.Show($"Operation failed: {ex.Message}", 
            "Error Performing Scenario Operation", 
            MessageBoxButtons.OK);
    }
    finally
    {
        // Restore cursor and buttons
        Application.UseWaitCursor = false;
        Application.DoEvents();
        groupBoxScenario.Enabled = true;
    }
}
```

NOTES: due to the asynchronous nature of STP's processing, it is expected that additional actions may still
be performed after cancellation has been triggered.
These are generally side effects of processing started in the app, but that are still percolating
throughout multiple STP services for completion.


## Joining a loaded scenario / session

`JoinScenarioSessionAsync()` retrieves the current STP scenario content and gets it loaded into 
a local app.
The app's usual Symbol and Task event handlers (e.g. `_stpRecognizer.OnSymbolAdded`, 
`_stpRecognizer.OnTaskAdded`) are invoked, as if the symbols had just been 
received from STP as a result of some user action on the UI.

```csharp
private async Task DoJoinScenarioAsync()
{
    await PerformLongOp( async () =>
    {
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "---------------------------------");
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"Joining scenario");

        // Launch operation
        CancellationTokenSource cts = new();
        cts.CancelAfter(TimeSpan.FromSeconds(TimeOutSec));
        await _stpRecognizer.JoinScenarioSessionAsync(cts.Token);
    });
}
```

### Synchronizing loaded content

The `SyncScenarioSessionAsync()` method updates a session so it is synchronized with loaded content.
In contrast to `JoinScenarioSessionAsync()`, which retrieves the current STP symbols and loads them
locally into an app, `SyncScenarioSessionAsync()` is bidirectional, merging local content with STP's. 

Only the differences between the loaded content and the session's result in STP update notifications
broadcast to clients of a session.
That is useful in cases where parts of a plan may have been developed offline, and are being
brought together for joint work in a collaborative session.
The end result is a single consolidated state combining local ena Engine data being loaded in the STP 
Engine and all apps that are connected to the same session (see the [Session]()../session) sample for
additional discussion on session-based collaboration. 

The updates are based on the following rules:

1. Objects (identified by their poids) that exist just on the loaded content and not the session are added
1. Objects that exist in both the loaded content and the session
    1. If their versions (`fsdb_version`) are the same, nothing is done
    1. Otherwise the more recent object (based on `fsdb_timestamp`) replaces the other
1. If an object is marked as deleted (STP uses an `fsdb_version==v0` to represent that) 
in the loaded content, then object is deleted. 
Notice that this is unidirectional - if an object is deleted in the session, but not on 
the loaded content, it will be restored. 
The objective is to provide a state after the synchronization that matches the loaded content
more closely. 
If existing loaded content were not to show in the synchronized results, users would
not be able to easily restore them, if it was their intention to go back to a previous
state they had saved.

Notice that these rules are lenient, and leave some space for potential conflicts.
Picking the most recent object for example is not guaranteed to result in a semantically
sound outcome. 
Deletions might remove objects meaningful to one of the versions (loaded content or the session's).  

The main expectation is that conflicts are avoided or fixed by proper division of labor,
so that users understand who "owns" objects or groups of objects and don't step on each others'
edits.

While this content should be populated into the session if missing, or ignored, if already loaded/synched,


## Saving scenarios to external/persistent storage

`GetScenarioContentAsync()` returns a string representation of the current STP
scenario.
The string is formatted according to a serialized representation of STP's native
internal formats, which is similar to JSON, but with some extensions. 
The details of this particular format are outside the scope of the samples and in general
abstracted away by the SDK.

Other representations can also be produced, for example in the
 [C2SIM interoperability standard](https://github.com/OpenC2SIM/OpenC2SIM.github.io) 
xml format. That is covered elsewhere in the SDK documentation.

For the purposes of this sample, the returned data is just saved to disk, but could of course be added
to any other structure controlled by a platform to which STP is being added. 

```csharp
private async Task DoSaveScenarioAsync(string filePath)
{
    await PerformLongOp(async () =>
    {
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "---------------------------------");
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"Saving scenario to {filePath}");

        // Get the current contents
        string content = await _stpRecognizer.GetScenarioContentAsync();

        // Save to file
        await File.WriteAllTextAsync(filePath, content);
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "---------------------------------");
    });
}
```

NOTE: alternate interpretations are not included in the scenario data returned by STP.
Alternates are useful to provide users opportunities to pick an interpretation they prefer,
or to drill down into more specific options, while doing initial symbol lay down.
The assumption is that at the point the data is being persisted/exported,  these
corrections and preferences will have been performed already, and can therefore
be omitted, resulting in a substantially smaller amount of data.

## Loading Scenarios from external/persistent storage

`LoadNewScenarioAsync()` takes the serialized content described above and loads it into STP.
As the scenario is being loaded, STP issues the usual entity creation events
 (e.g. `_stpRecognizer.OnSymbolAdded`, `_stpRecognizer.OnTaskAdded`),
essentially replaying messages in the order in which users originally placed these symbols. 

As is the case with saving, the SDK is also able to import scenarios represented 
according to the [C2SIM interoperability standard](https://github.com/OpenC2SIM/OpenC2SIM.github.io) 
xml format. That is covered elsewhere in the SDK documentation.

For the purposes of this sample, data is just read from a file, but could of course be retrieved
from any other structure controlled by a platform to which STP is being added. 

```csharp
private async Task DoLoadScenarioAsync(string filePath)
{
    await PerformLongOp( async () =>
    {
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "---------------------------------");
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, $"Loading new scenario from {filePath}");

        // Load the file contents
        string content = File.ReadAllText(filePath).Replace("\n", string.Empty).Replace("\r", string.Empty);

        // Launch operation
        CancellationTokenSource cts = new();
        cts.CancelAfter(TimeSpan.FromSeconds(TimeOutSec));
        await _stpRecognizer.LoadNewScenarioAsync(content, cts.Token);
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "---------------------------------");
    });
}
```



NOTE: as mentioned, data that is loaded does not include alternate interpretations. 
Users should still be able to examine and edit entities as usual, but selection of alternates
is not available for loaded symbols.

## Retrieving scenario content as object

`GetScenarioContentAsync()` retrieves the current scenario as a set of objects, 
in case there is a need to iterate for some other purpose, such as converting
to a different format.

The `ObjectSet` object that is returned is a collection of `StpObjects`, the type
at the root of the scenario object type hierarchy, wrapping the internal STP
representation.

Use `AsTypedObject()` to get objects that are cast to their actual content:
. Unit, TG, MOOTW: `StpSymbol`
. TG: `StpTask`
. Task Org: `StpTaskOrg`
. Task Org Unit: `StpTaskOrgUnit`
. Task Org Relationship: `StpTaskOrgRelationship`
. COA: `StpCoa`
. Any other/unknown: `StpObject` (base type)

In this sample, the content type and description is listed.

```csharp
// Simple end-to-end example: retrieve objects, project to a typed object,
// and list type + description in a single message.
private async Task DoShowScenarioSummaryAsync()
{
    await PerformLongOp(async () =>
    {
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "---------------------------------");
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "Retrieving scenario content");

        // Retrieve object content from STP
        ObjectSet os = await _stpRecognizer.GetScenarioObjectSetContentAsync();

        // Prepare a concise summary of types and descriptions
        foreach (var po in os)
        {
            var tpo = po.AsTypedObject();
            // Try to read a Description property if present; otherwise fall back to ToString()
            var typeName = tpo?.GetType().Name ?? "UnknownType";
            StpRecognizer_OnStpMessage(
                StpRecognizer.StpMessageLevel.Info,
                $"Type: {typeName}, Description: {tpo.Description}"
            );
        }
        StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Info, "---------------------------------");
    });
}
```

### Typed conversion mapping (AsTypedObject)

## Object sets and batches

The `Object sets and batches` panel ([Form1.ObjectSets.cs](./Form1.ObjectSets.cs)) opens next to the main
window once connected; the `Object sets` toolbar button shows it again if it is closed.

### Object set snapshots

`Snapshot` keeps the scenario as an `ObjectSet` (`GetScenarioObjectSetContentAsync()`). The other buttons send it
back to STP, each with the load timeout set in the panel:

| Button | SDK call | Contract method |
|---|---|---|
| `Load as new scenario` | `LoadNewScenarioAsync(objectSet, timeout)` | `LoadNewScenarioFromObjectSet` |
| `Import into scenario` | `ImportSTPDataAsync(objectSet, timeout)` | `ImportPlanDataFromObjectSet` |
| `Sync session` | `SyncScenarioSessionAsync(objectSet, timeout)` | `SyncScenarioSessionFromObjectSet` |

The timeout is sent to the engine as the load's timeout (whole seconds, rounded up; 0 means no engine
timeout), and the SDK waits a few seconds longer for the answer. A load that the engine stops, or cuts off at the
timeout, throws `StpObjectSetLoadException`. Its `Report` is the engine's own account of the load - which objects
were applied, which one was in flight and which were not sent - and the sample writes it to the log:

```csharp
try
{
    await load(_snapshot, timeout);
}
catch (StpObjectSetLoadException ex)
{
    StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, $"{what}: {ex.Method} did not complete. Engine report:");
    StpRecognizer_OnStpMessage(StpRecognizer.StpMessageLevel.Warning, ex.Report);
}
```

To see a report, take a snapshot of a scenario with many symbols and load it with a timeout of 1 second.

### Batches

Operations that touch many objects - a load, an import, a sync - are bracketed by two events: `OnBatchStarted`
when the batch begins and `OnBatchEnded` after its last object event. Every object event in between carries
the batch's `batchId`. The `Ext` variant of each object event (`OnSymbolAddedExt`, `OnTaskAddedExt`,
`OnTaskOrgUnitAddedExt`, `OnCoaAddedExt`, ...) has the `batchId` as its last argument; the plain events are
unchanged. The SDK subscribes to each engine event once, whether the plain event, its `Ext` twin or both are
attached; when both are, the plain event fires first.

```csharp
_stpRecognizer.OnBatchStarted += StpRecognizer_OnBatchStarted;   // (batchId, kind, expected, isOwn, origin)
_stpRecognizer.OnBatchEnded += StpRecognizer_OnBatchEnded;       // (batchId, kind, status, informs, isOwn, origin)
_stpRecognizer.OnSymbolAddedExt += (poid, item, isUndo, batchId) => CountInBatch(batchId);
```

The panel lists each batch with its kind, the number of objects expected (`-1` when the requester did not
say), the object events received and the final status (`completed`, `cancelled`, `failed`, `abandoned` or
`expired`). `isOwn` tells whether this client's request started it.

A client can use batches to defer work - for example redraw the map once, at `BatchEnded`, instead of after
every object. It should still handle each object as it arrives: an engine that predates batches sends no
`BatchStarted` / `BatchEnded`, and a null `batchId`. The same streams are available as observables
(`WhenBatchStarted`, `WhenBatchEnded`) for apps built on Reactive Extensions.

## Saved views

The `Saved views` panel ([Form1.Views.cs](./Form1.Views.cs)) opens next to the main window once connected; the
`Saved views` toolbar button shows it again if it is closed. It needs STP 5.12.1 or later.

A saved view is a named filter. The plan keeps its own views (`GetPlanViewsAsync`, `AddPlanViewAsync`,
`UpdatePlanViewAsync`, `DeletePlanViewAsync`), and the server keeps a Shared library that every plan can read
(`ListSharedViewsAsync`, `PublishSharedViewAsync`, `DeleteSharedViewAsync`). The SDK keeps the filter as raw JSON
(`SavedView.Filter`, a `JObject`): it sends what it is given and returns what the engine stored.

```csharp
PlanViewResult added = await _stpRecognizer.AddPlanViewAsync(new SavedViewInput { Id = id, Name = name, Filter = filter });
// Every later write names the stamp of the version it was made from
PlanViewResult changed = await _stpRecognizer.UpdatePlanViewAsync(input, view.Stamp);
SharedViewResult published = await _stpRecognizer.PublishSharedViewAsync(SavedViewInput.From(view));   // a new Shared view
```

A write that ran answers a status: `done` is the only one that changed anything. `stale` means someone changed
the view since the version named, `gone` that it no longer exists; the Shared library also answers `name_taken`,
`plan_only` (a view that picks objects of one plan), `invalid` and `unavailable`. The constants are in
`PlanViewStatus` and `SharedViewStatus`. A call the engine refuses - for example a missing stamp - throws.

`OnPlanViewAdded`, `OnPlanViewModified` and `OnPlanViewDeleted` report changes to the plan's views by any client
of the session; `OnSharedViewChanged` reports changes to the Shared library by any client of the server, with
`view` null for a delete. A new or loaded plan drops its views without a `PlanViewDeleted`, so the sample reads
them again on `OnNewScenario`. The same streams are available as observables (`WhenPlanViewAdded`, ...).

## Phases

The `Phases` panel ([Form1.Phases.cs](./Form1.Phases.cs)) and its toolbar button work as the saved views do. It needs
STP 5.12.1 or later.

A phase is a named, coloured range of time slots of the plan, shared by everyone in the session. The panel lists the
plan's phases (`GetPhasesAsync`) and adds, changes and deletes one (`AddPhaseAsync`, `UpdatePhaseAsync`,
`DeletePhaseAsync`); `Undo last` undoes the last change made in this panel (`UndoLastOp`).

```csharp
// STP gives a new phase its id, and a colour when none is chosen
StpPhaseOutcome added = await _stpRecognizer.AddPhaseAsync(new StpPhase { Name = name, StartTime = 1, EndTime = 4 });
// A change or a delete names the version it was made from, the phase's DbVersion
StpPhaseOutcome changed = await _stpRecognizer.UpdatePhaseAsync(phase, phase.DbVersion);
```

A write that ran answers a status, as for the views: `done` is the only one that changed anything, and `stale`, `gone`,
`name_taken` and `no_scenario` say why not (`StpPhaseStatus`). A phase STP cannot take, for example one with a blank
name, throws.

`OnPhaseAdded`, `OnPhaseModified` and `OnPhaseDeleted` report the changes of every client of the session, this one
included, and an undo with `isUndo` true. A new or loaded plan drops its phases without a `PhaseDeleted`, so the sample
reads them again on `OnNewScenario`. To see phases shared, run the sample next to another STP client.

## Unit naming

The `Naming` toolbar button ([Form1.Naming.cs](./Form1.Naming.cs)) reads the naming customization in effect with
`GetNamingAsync` and logs it: its stamp, layers and any issues. It was checked against STP 5.12.1. The sample also logs
`OnNamingChanged`, which reports a change to the naming by any client.

```csharp
NamingNotice naming = await _stpRecognizer.GetNamingAsync();
// A write names the stamp it was made from; checkOnly validates without applying
NamingPublishResult r = await _stpRecognizer.PublishNamingAsync(NamingTarget.Plan, layer, naming.Stamp, checkOnly: true);
```

The sample only reads. A publish answers a status (`NamingPublishStatus`): `applied`, `check_only`, `stale_base`
(the naming changed since the stamp named) or `refused` (with its issues); the last two are returned, not thrown.
