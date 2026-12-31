# Sketch-Thru-Plan .NET SDK

This repository holds the .NET SDK for [Hyssos Tech's Sketch-Thru-Plan](http://www.hyssos.com)
Natural Language Planning Engine, together with its samples and developer resources.

Sketch-Thru-Plan (STP) is a technological advance for today's warfighter that enhances cognition by implementing military doctrine driven, 
AI based task recognition that automatically perceives planners' implicit higher-order intentions, on the fly, generating Tasks, Task Matrix, 
Synch Matrix, and other OPORD products with minimal additional user input. 

This is accomplished via robust multimodal Natural Language Processing that fuses the user's doctrinal speech and sketch for COA creation, 
seamlessly integrating plan outputs that drive simulators for tight adjudication loops and C2 systems. 

A TypeScript/JavaScript version of the SDK can be found at the [Sketch-Thru-Plan JavaScript SDK repository](https://github.com/hyssostech/sketch-thru-plan-sdk-js)


## Prerequisites

* Sketch-Thru-Plan (STP) Engine (v5.6.0+) running on localhost or an accessible machine
* STP Speech component running on localhost
* Most samples require a working microphone, mouse or stylus

To build from source you also need the **.NET 10 SDK**. Consuming the published
nuget package needs no SDK beyond the one your own project already uses - see
below for which target frameworks are supported.

## Nuget package

The SDK is available as a nuget package targeting **.NET 10** and **.NET Standard 2.0**: 

* [HyssosTech.Sdk.STP](https://www.nuget.org/packages/HyssosTech.Sdk.STP/)

## Which package version do you need?

`HyssosTech.Sdk.STP` spans two different SDKs. Read this before upgrading.

| version | what it is | published from |
|---|---|---|
| `0.4.0-preview` and later | **This SDK** - a JSON-RPC client whose surface mirrors the JavaScript SDK | `sketch-thru-plan-sdk-net` |
| `0.3.9-preview` and earlier | The original OAA SDK - a substantially larger API | an internal repository |

`0.4.0-preview` was the changeover, and it is **not** a drop-in replacement for
`0.3.x`: this client deliberately carries a smaller surface. If your code uses
types such as `SymbolIdCode`, `MilTypes`, `StpTaskFactory` or `StpOaaConnector`,
they are not present here - stay on `0.3.9-preview`, which remains published and
listed on nuget.org.

### Which STP releases a version works with

| SDK version | Contract version | Newest STP surface | STP floor | Branch |
|---|---|---|---|---|
| 0.7.0 | 0.9.15 | 5.12.1 | 5.6.0 | `release/5.12` |
| 0.6.0 | not recorded | before 5.12 | 5.6.0 | none |

A version works with every STP release from its floor up, but an older STP does not serve the methods and events that
are newer than it. An app that stays on an older SDK version is not affected by a newer one. See
[Calling an older STP](#calling-an-older-stp).

Each STP release line has one branch in this repository, named after it: every `5.12.x` works from `release/5.12`, and
fixes to a published version of that line are made and tagged there.

Both SDKs, JavaScript and .NET, take the same major.minor version for each STP release line (0.7 for STP 5.12). Patch
numbers may differ: when only one SDK needs a fix, only that one gets a new patch version.

### Calling an older STP

A method that the connected STP does not serve throws `StpMethodNotServedException`:

```csharp
try
{
    var naming = await stp.GetNamingAsync();
}
catch (StpMethodNotServedException e)
{
    // "This STP does not serve GetNaming. STP 5.12.1 is the first release that does. ..."
    Console.WriteLine($"{e.Method} {e.FirstRelease} {e.EngineReason}");
}
```

* When STP refuses without a reason, the exception has the same type, and its message gives this as the likely cause.
* Any other refusal is an `StpException` with STP's own text. `StpMethodNotServedException` derives from it.
* The object-set loads with a timeout throw `StpObjectSetLoadException` for every refusal. There, the
  `StpMethodNotServedException` is the `InnerException`.
* A request STP never answers times out with a `TimeoutException`, and the message names the method.
* An event is not refused: an older STP just never sends it. Before relying on `OnNamingChanged`, call
  `GetNamingAsync`; before the plan view events, `GetPlanViewsAsync`; before `OnSharedViewChanged`,
  `ListSharedViewsAsync`; before the phase events, `GetPhasesAsync`.
* A method that sends without waiting for an answer cannot report that an older STP ignored it.

`StpReleases.FirstServing("NamingChanged")` returns the first STP release that serves a method or event, or null when
no public release note says. The full table is
[sketch-thru-plan-releases.json](src/StpSDK.JsonRpc/Releases/sketch-thru-plan-releases.json), the same one the
JavaScript SDK uses.

### Saved views and filters

STP 5.12.1 and later serve plan views and shared views. `StpFilter`, `StpSavedFilter` and `StpFilterFile` read, check
and write the filters in them and need no engine. The JavaScript SDK has the same classes, and a filter file written
by one SDK reads the same in the other.

```csharp
SavedView stored = (await stp.GetPlanViewsAsync())[0];
StpSavedFilter view = stored.ToSavedFilter();      // null when this version cannot read it
if (view != null)
    await stp.UpdatePlanViewAsync(SavedViewInput.FromSavedFilter(view.With(view.Id, "Friendly units")), stored.Stamp);
```

* When a newer STP wrote a filter this version cannot read, `StpFilterFile.Read` skips that filter and gives the reason
  in `Skipped`.
* The typed classes write only what that SDK version knows. A key that a newer STP added to a filter is read past and
  is not written back. A key that must survive an older client comes with a raised entry version: an older SDK then
  skips that filter instead of changing it.
* Skip reasons and validation errors are texts for people. They may be reworded, so do not compare these texts in code.
* `SavedViewInput.From(stored)` sends a view back exactly as STP sent it, with every key.

### Phases

STP 5.12.1 and later. A phase is a named, coloured range of time slots of the plan, shared by everyone in the session:
`GetPhasesAsync`, `AddPhaseAsync`, `UpdatePhaseAsync`, `DeletePhaseAsync`, and the events `OnPhaseAdded`,
`OnPhaseModified` and `OnPhaseDeleted`. The JavaScript SDK has the same methods, events and model.

```csharp
var phases = new ConcurrentDictionary<string, StpPhase>();
stp.OnPhaseAdded += (poid, phase, isUndo, batchId) => phases[poid] = phase;
stp.OnPhaseModified += (poid, phase, isUndo, batchId) => phases[poid] = phase;
stp.OnPhaseDeleted += (poid, isUndo, batchId) => phases.TryRemove(poid, out _);
// A new or loaded plan drops the old phases without an event for each: on OnNewScenario, call GetPhasesAsync again

var added = await stp.AddPhaseAsync(new StpPhase { Name = "Shape", StartTime = 1, EndTime = 4 });   // STP gives the id and a colour
if (added.IsDone)
{
    StpPhase phase = added.Phase;
    phase.EndTime = 6;
    StpPhaseOutcome answer = await stp.UpdatePhaseAsync(phase, phase.DbVersion);
    if (!answer.IsDone) Console.WriteLine(answer.Message);   // answer.Phase is the phase as STP holds it
}
```

* `baseVersion` is the phase's `DbVersion`, as it was when you read the phase you changed. When someone wrote the phase in
  between, STP stores nothing and answers `stale` with their version.
* A refusal (`stale`, `gone`, `name_taken`, `no_scenario`; see `StpPhaseStatus`) is an answer, not an exception: read
  `Status`. A phase STP cannot take, for example one with a blank name, throws `StpException`.
* `phase.Contains(task)` says whether a task is in the phase. STP does not store that.
* `Color` is a name; your app gives it its value. `StpPhase.ColorNames` has the names this version knows. A later STP may
  send another: show it in a neutral colour, and send it back unchanged.
* An update replaces the whole phase, except `Extensions`: leave them null and STP keeps the stored ones.
  To add your own, send back the ones you read with yours among them: what is sent replaces them all, and other clients
  keep their ids there.
* To bring a deleted phase back, add it again under its `Poid`.

## Getting started

The [quickstart](quickstart) folder contains a simple introductory example that illustrates the use of the SDK to in the context of STP's foundational capabilities

## Samples

The [samples](samples) folder contains examples extending the quickstart, and covering additional capabilities of the SDK 

## Reference

[Sketch-Thru-Plan .NET SDK Reference](docs/Sketch-Thru-Plan.NET-SDK-Reference.pdf)

[Contract method names and their .NET names](docs/articles/contract-name-mapping.md): where the SDK name differs from the public contract (sketch-thru-plan-api.json), and the batchId on object events

[MIL-STD-2525D Joint Military Symbology](https://www.jcs.mil/Portals/36/Documents/Doctrine/Other_Pubs/ms_2525d.pdf)

