# Sketch-Thru-Plan .NET SDK Release Notes

The Sketch-Thru-Plan (STP) .NET SDK is published to NuGet as
`HyssosTech.Sdk.STP`. This document is the unified release notes and changelog
for the SDK; notable changes to the accompanying samples, quickstart, and
plugins are folded in under the relevant versions.

## Version 0.7.0

### Summary

**STP 5.12.1 (STP-2048): saved views (the plan's named filters and the
server's Shared library), unit naming, and the plan's phases (STP-2100).**

- New: `GetPlanViewsAsync`, `AddPlanViewAsync`, `UpdatePlanViewAsync` and
  `DeletePlanViewAsync`, with the `OnPlanViewAdded`, `OnPlanViewModified` and
  `OnPlanViewDeleted` events (and `WhenPlanView*` streams).
- New: `ListSharedViewsAsync`, `PublishSharedViewAsync` and
  `DeleteSharedViewAsync`, with the `OnSharedViewChanged` event (and
  `WhenSharedViewChanged`).
- New types: `SavedView`, `SavedViewInput`, `PlanViewResult`,
  `SharedViewResult`, `SharedViewList`, `PlanViewStatus`, `SharedViewStatus`.
- New: `GetNamingAsync` and `PublishNamingAsync`, with the `OnNamingChanged`
  event (and `WhenNamingChanged`).
- New naming types: `NamingNotice`, `NamingLayerStamp`, `NamingIssue`,
  `NamingRegistration`, `WordListDelta`, `NamingRowDelta`,
  `NamingCustomization`, `WordListChange`, `NamingRowChange`,
  `NamingLayerEffect`, `NamingPublishResult`, `NamingTarget`,
  `NamingPublishStatus`.
- New: phases of the plan (STP-2100): `GetPhasesAsync`, `AddPhaseAsync`,
  `UpdatePhaseAsync` and `DeletePhaseAsync`, with the `OnPhaseAdded`,
  `OnPhaseModified` and `OnPhaseDeleted` events (and `WhenPhase*` streams).
- New phase types: `StpPhase` (with `ColorNames` and `Contains(task)`),
  `StpPhaseOutcome`, `StpPhaseStatus`; and `StpPickedPhase`, for a saved view
  that holds the phases that are on (`StpFilterPart.PickedPhases`).
- **Behavior change (STP-2117):** a client that names no session now joins STP's
  default session, as with the JavaScript SDK. `ConnectAndRegisterAsync` without
  a `sessionId` (or with `""`) sends none; it used to send the machine id, which
  never matched the default session. Existing .NET clients that name no session
  move into it. To stay apart, name a session.
- Fixed (STP-2117): after a lost connection the SDK registers again, with the
  same name, options and subscriptions, so events keep arriving. It names the
  session you named, or none: a client that named none follows the default
  session STP has at that moment, which may not be the one it was in, and the
  app is not told that its session changed. A refused or failed registration is
  reported through `OnConnectionError`. The SDK now reconnects on a lost socket
  only, as the JavaScript SDK does: a connection that is only quiet is no
  longer dropped and reopened after 30 seconds. An `OnConnectionError` handler
  that blocks, such as a modal message box, no longer stops the reconnect.
- Changed (STP-2117): `OnConnectionError` reports, "Failed to connect" included,
  are raised one at a time and in order. A handler that throws is logged and
  `ConnectAsync` returns false; before, the exception reached the caller. For a
  malformed URL the handler now runs on another thread.
- New: filters in the client (STP-2103): `StpFilter`, `StpFilterPart`,
  `StpSavedFilter` and `StpFilterFile` read, check and write STP's filters and
  need no engine. They match the JavaScript SDK's classes.
- New: `SavedView.ToSavedFilter()` and `SavedViewInput.FromSavedFilter(view)`
  (STP-2103).
- New: `StpMethodNotServedException` (STP-2103), thrown when the connected STP
  does not serve the method that was called. It carries `Method`,
  `FirstRelease` and `EngineReason`.
- New: `StpReleases.FirstServing(name)` (STP-2103), the first STP release that
  serves a contract method or event.
- Changed: a request STP never answers times out with a message that names the
  method (STP-2103).
- The call-validation rules (`StpCallValidations`, below) are 1.0.13, for
  contract 0.9.15 (STP-2103, STP-2100), and cover the view, phase and naming
  writes too.
- Samples: a Saved views panel, a Phases panel and a Naming toolbar button in
  ScenarioSample.

**This version also follows the engine's task-vocabulary changes (STP-1001,
STP-1019), fixes wire-shape defects that made events vanish, `ObjectSet` requests fail
(STP-1067) and the COA and task-org content getters throw (STP-1092), and adds
the shared call-validation rules (STP-1064).**

- Fix: `OnNewScenario`, `OnInkProcessed` and `OnSpeechDiscarded` now fire. The
  engine sends these with no `params` key at all, and the dispatcher dropped any
  event without one.
- Fix: the five `ObjectSet`-taking requests now send the `objects` array the
  engine reads, instead of a serialised string under `content` that it ignored.
- Fix: `GetCoaContentAsync` and `GetTaskOrgContentAsync` return the engine's
  object-set text as a `string`. They parsed it as JSON, so every real answer
  threw. The return type changes from `Task<object>` to `Task<string>`.
- New: `SetCoaTaskOrgAsync` and `ResetCoaTaskOrgAsync`, the contract's
  `SetCoaTaskOrg` / `ResetCoaTaskOrg` with the optional `coaPoid`.
- Fix: `HasActiveScenarioAsync` returns true when a scenario is active, and
  `ImportSTPDataAsync` returns false when the engine answers false. Both read
  the engine's JSON boolean case-sensitively, but it reaches them as `"True"` /
  `"False"`, so `HasActiveScenarioAsync` was always false.
- New: `TaskWhat.HARASSMENT_FIRES`. The engine corrected the spelling of
  `HARRASSMENT_FIRES`; this build did not declare the new name, so such a task
  arrived as `NOT_SPECIFIED`. The member is appended at the end of the enum, so
  existing ordinals are unchanged.
- New: `StpSDK.Validation.StpCallValidations`, an evaluator for the shared
  call-validation rules: refuse a state-changing call before it is sent, with
  the reason, or explain after it what the engine did (`Done`, `Partial`,
  `NotDone`, `Other`, `Unknown`, `Unverifiable`).
- `[Obsolete]`: `TaskWhat.HARRASSMENT_FIRES`, `DEMONSTRATING`, `LOOTING`,
  `RIOTING`, `SEEK_REFUGE`; `TaskHow.CIVILIAN`, `INSURGENT`, `NGO_OPERATION`.
  The engine no longer produces them - the civilian-behaviour "tasks" were
  removed (STP-1001), and the insurgent and NGO rows no longer use an actor
  class as their How (STP-1019). They still parse, so an older engine or saved
  data keeps working; they are removed in the next major release.
- New: `StpSDK.Search.SymbolSearch`, the contract's `SearchSymbol` (STP-1373),
  answered by the SDK from a symbol index it loads (`SymbolIndex.LoadDefault`
  finds the one installed with STP, or takes a path or `STP_SYMBOL_INDEX`) - the
  engine is never asked. It ranks as STP's own symbol search does, except that
  an entry whose phrase is exactly the text ranks first. A missing or unreadable
  index is a `SymbolIndexUnavailableException`, never an empty answer.
- New: STP 5.12 support (STP-1797, STP-1798, STP-1799) -
  task history and comments, the `BatchStarted` / `BatchEnded` events and each
  object event's `batchId` (through `On<Event>Ext`), and call params aligned
  with the contract (`SetCurrentCoa` sends `poid`, `ChooseAlternate` sends
  `nBestIndex`).
- Fix: `ImportSTPDataAsync` returns true when the contract answers null, which
  is its success answer (STP-1799).
- Behavior change: `SwitchRoleAndCoaAsync` / `SwitchRoleAndCoa` send `SetRole`
  then `SetCurrentCoa` (with `poid`), not the undispatched `SwitchRoleAndCoa`
  (STP-1799).
- `[Obsolete]`: `CreateCoaAsync`, `GetCurrentCoaPoidAsync`,
  `CreateDefaultCoaAsync`, `RequestActiveCoasAsync`, `GetScenarioCoasAsync`,
  `GetCoaObjectsAsync` (the STP bridge refuses their methods) and the
  tuple-returning `PullC2SIMInitializationAsync` (STP-1803).
- COAs are limited in STP 5.12: COA calls exist for creating COAs and their task
  orgs, but in 5.12 symbols and tasks are not assigned to a COA, so planning by
  COA is not supported. The COA calls and events stay, and their documentation
  says so (STP-1803).
- Naming: the STP-1265 groups are called "batches", not "change sets", in the
  docs and samples (STP-1803).

### Notes

**Writes answer a status.** Every write but a first publish names the stamp of
the version it was made from. A write that ran answers a status: `done` changed
something; `stale`, `gone`, `no_scenario`, and for the Shared library
`name_taken`, `plan_only`, `invalid` and `unavailable`, say why not, with a
message. A call the engine refuses (for example one with no `baseStamp`)
throws `StpException` with the engine's text.

**Phases (STP-2100).** `baseVersion` of a change or a delete is the phase's
`DbVersion`. A refused write answers its status, as for the views; `stale`
carries the phase as STP holds it. `Color` is open text: a name a later STP
sends is kept, and sent back unchanged. An update replaces the whole phase,
except `Extensions`: leave them null and STP keeps the stored ones. An add
under the id of a deleted phase brings it back. The phase tests run against
answers recorded from the engine's own code (`TestData/Phases`).

**The filter is raw.** `SavedView.Filter` is a `JObject`, sent and returned
as is. View payloads are read without date conversion, so `Written` and any
date-like string inside a filter arrive exactly as the engine sent them.
`SavedView.ToSavedFilter()` gives the same filter typed. The typed classes write
only what that SDK version knows, so a key a newer STP added is not written back;
`SavedViewInput.From(view)` keeps every key.

**A filter from a newer STP.** `StpFilterFile.Read` skips a filter this version
cannot read and gives the reason in `Skipped`; `ToSavedFilter()` returns null for
it. `StpFilter.Parse` throws `StpFilterException`. The reasons are texts for
people and may be reworded: do not compare them in code.

**Subscriptions.** Each view event is subscribed only while a handler is
attached, as every other event is; a client that attaches none registers with
the same event names as before.

**Naming publishes answer a status.** `PublishNamingAsync` returns a
`NamingPublishResult` whose status is `applied`, `check_only`, `stale_base` or
`refused`; the last two, which the engine reports as a failed call, are
returned with their issues rather than thrown. A null layer is sent absent,
which the contract reads as the empty layer. Naming notices are read without
date conversion, and a `NamingChanged` without a stamp is dropped and reported
through `OnStpMessage`.

**Contract.** The vendored contract is 0.9.15, unchanged from the JavaScript
SDK's 5.12.1 work, so the coverage test checks the view, phase and naming calls
and events. The view tests run against
answers recorded from the engine's own code (`TestData/Views`); the naming
tests use the contract's examples until an engine recording is available.

**Calling an older STP (STP-2103).** This version works with STP 5.6.0 and
later; its newest surface needs STP 5.12.1. An older STP refuses a method it
does not know, and says "No handler for method" or gives no reason. Both now
throw `StpMethodNotServedException`, whose message names the method and the
first release that serves it, or says that the release is not documented. It
derives from `StpException`, so existing handlers still catch it, and any other
refusal keeps STP's own text. The object-set loads with a timeout still throw
`StpObjectSetLoadException`; there it is the inner exception. An event is not
refused: an older STP just never sends it. The README gives the call to make
first. A method that sends without waiting for an answer cannot report that an
older STP ignored it.

**Release table (STP-2103).** `StpReleases` reads
`Releases/sketch-thru-plan-releases.json`, a verbatim copy of
`json-api/sketch-thru-plan-releases.json` in the JavaScript SDK repository,
pinned like the validation rules (`scripts/update-release-table.mjs` re-pins
it). Its releases come from the two SDKs' public change logs; every other name
is listed as unknown.

**Why three events never fired (STP-1067).** The engine bridge relays a
payload-less event as `SendEvent(name, null)`, and its JSON writer emits
`params` only when it is non-null, so the wire carries `{"method":"NewScenario"}`
with no `params` key. The public contract says so explicitly. This SDK's
dispatcher returned before its `switch` whenever `params` was missing, which
meant `NewScenario`, `InkProcessed` (relayed from both sketch integration and
discard) and `SpeechDiscarded` were dropped on every occurrence. The dispatch
tests used `"params": {}`, which the engine never sends, so the suite stayed
green. Payload-less events are now dispatched before `params` is looked at, and
accept it absent, null or `{}`. An event that does need a payload and arrives
without one is still discarded, but is now reported through `OnStpMessage` at
Warning level, like every other discard since 0.6.0, instead of returning in
silence.

**Why every `ObjectSet` request failed (STP-1067).** `LoadNewScenarioFromObjectSet`,
`ImportPlanDataFromObjectSet`, `SyncScenarioSessionFromObjectSet`,
`ImportTaskOrgFromObjectSet` and `ImportCoaFromObjectSet` are each read by the
engine into a type whose only property is an `objects` list. This SDK sent the
set serialised to a string under `content`, so the engine received no objects
and refused the call. The public contract and the JS SDK both specify `objects`
as an array, and that is now what is sent. The old unit tests asserted
`params.content`, the SDK's own wrong shape, which is why they passed; they now
assert the shape the engine reads.

**Why the content getters threw (STP-1092).** `GetCoaContent` and
`GetTaskOrgContent` answer with STP object-set text - `object_set([...])`, the
contract's `string` result - and both getters returned `JToken.Parse` of it.
That text is not JSON, so the call threw `JsonReaderException` whenever the COA
or task org existed. The unit tests fed `{"name":"COA1"}`, a shape the engine
never sends, so the suite stayed green. The text now comes back unchanged,
which is the form the matching import takes; use `GetCoaObjectSetAsync` /
`GetTaskOrgObjectSetAsync` for parsed objects. `LiveRefusalSmokeTests` used
`GetCoaContent` as its example of an undispatched method; the engine dispatches
it since STP-1058, so the test now uses `SwitchTaskConfirmation`.

**Call validations (STP-1064).** The engine accepts many state-changing calls
it cannot apply and says nothing: `UpdateSymbol` without `symbol` is ignored, a
delete of an unknown poid is ignored, a write in a session with no active
scenario creates objects that belong to no scenario, and a fire-and-forget call
has no answer to say whether it worked. The rules that catch these are data,
not code: `json-api/sketch-thru-plan-validations.json` in the JS SDK repository,
next to the contract, the same file the stp-mcp live server evaluates. This
release embeds a verbatim copy, pinned to the commit it came from
(`Validation/sketch-thru-plan-validations.pin.json`, with its SHA-256; the tests
fail on a hand edit, and `scripts/update-call-validations.mjs` re-pins it), and
evaluates it in `StpCallValidations`:

- before the call, `Validate(method, params, context)` runs the checks in
  order - the method has rules, the params the engine silently needs are
  present, the session has an active scenario, every poid names an existing
  object of the right kind - and returns the first refusal with its reason and
  fix. The caller supplies the facts (`HasActiveScenario`, and a lookup per
  poid, from its own record of events or `GetPoidObject`), so nothing here does
  I/O. A destructive method returns its confirmation text, filled in from the
  params, for the caller to put to the user;
- after the call, `Watch(method, params)` takes every event that arrives and
  says when waiting longer cannot change the outcome; its `Report` compares what
  the call asked for with what arrived (V10, diff intended vs actual): `Done`,
  `Partial` (naming what is missing), `NotDone` (refused - by an answer or by
  the engine's `StpMessage` naming the method - or handled without the expected
  events), `Other` (the engine did something else, such as `TaskModified`
  instead of `TaskAdded`), `Unknown` (nothing came back within the wait) or
  `Unverifiable` (no event is promised, or a filed engine issue holds the events
  back - none does in rule file 1.0.13, the pinned version, for contract
  0.9.15).

The evaluator is independent of `StpRecognizer`. Its parity cases
(`tests/StpSDK.Tests/TestData/CallValidations/call-validation-cases.json`)
mirror the stp-mcp evaluator's tests one for one and pass through both.
Two things the stp-mcp server checks are not in the rule file and are not
here: the contract-schema check of the params, and that server's write mode.

## Version 0.6.0

### Summary

**Moves the modern target framework to `net10.0` and fixes two defects that made
events disappear without a trace.** Published first as `0.6.0-rc.1` so the
release path could be exercised without burning the stable version number; NuGet
treats the two as distinct versions, so the candidate does not consume `0.6.0`.

- **BREAKING (platform):** `net8.0` -> `net10.0`. `netstandard2.0` is untouched.
- Unknown enum values from a newer engine dropped the entire event instead of
  degrading.
- `ConnectAsync` honoured neither its cancellation token nor its retry bound.
- Handlers that discard a malformed engine message now report it.
- New: `StpSymbol.CompositeSvg(width, height)`, layer composition without an
  imaging library.

### Notes

**The framework move.** .NET 8 reaches end of support on 2026-11-10, so the
modern leg moves to `net10.0`. `netstandard2.0` is deliberately retained and is
the reason a .NET Framework consumer is unaffected - the `DotNetFrameworkSample`
in this repository exists to keep that leg honest and now builds in CI, with an
assertion that it really consumed the netstandard2.0 assembly rather than
silently resolving the modern one. A consumer still on .NET 8 does not break: it
resolves the netstandard2.0 asset instead of the `net8.0` one.

**Why events vanished on an unknown enum value.** The engine serialises enums
with `.ToString()`, so an engine newer than this SDK sends member names these
enums do not contain. `NullSafeStringEnumConverter` exists precisely so that
degrades gracefully - and it returned `null`, including for **non-nullable**
properties such as `StpTask.What`. Newtonsoft.Json 13.0.3 tolerated the null and
left the property at its default. 13.0.4 rejects it: the containing object fails
to deserialise, and because `HandleTaskAdded` returns early on an empty
alternates list, the entire event was dropped in silence. The converter now
returns a value the target type can hold - the enum's default for a non-nullable
property, `null` only where `Nullable<TEnum>` makes null legal. That is what
13.0.3 effectively produced, so behaviour is unchanged: the full suite passes
under both 13.0.3 and 13.0.4 with the fix in place.

**Why a connect to an unreachable engine never returned.** `ConnectAsync`
accepted a `CancellationToken` and a `secondsToRetry` and honoured neither. It
created a linked token source, called `CancelAfter` on it, disposed it, and
never passed it to anything - both branches of the `if` were the same statement.
With `IsReconnectionEnabled` set, `Start()` retries indefinitely, so the caller
blocked forever with no error and no diagnostic; measured before the fix, a
30-second token was still blocked when the process was killed at 240 seconds.
Both paths are now bounded, including the token-only path that never was. On
cancellation the client is stopped first, mirroring `Disconnect()`, so a
timed-out connect does not leave a reconnect loop running behind it.

**Discarded messages are now observable.** 35 dispatch handlers, 22 of which
return early when a payload is not what they expect, and not one of them said
so. An exception inside a handler at least reaches `OnStpMessage(Error)`; a drop
reached nothing. Each site now reports which field was missing, at **Warning**
level rather than Error - version skew between an engine and an SDK is an
expected condition in a distributed deployment, and reporting it as an error
would get the channel ignored:

    TaskAdded: discarded an engine message - alternates was missing or empty.
    SymbolModified: discarded an engine message - poid was missing or symbol was missing.

No behaviour changed; every guard still returns exactly as before.

**`CompositeSvg`.** Symbol rendering here is layer compositing, not drawing:
`Symbol.Bitmap()` stacks a frame, an entity icon, modifiers, echelon, status and
HQ/TF marks onto one surface. Stacking SVG onto SVG is pure XML, so the
operation that pins this SDK to Windows needs `System.Drawing` only for the
final rasterisation. `StpSymbol.CompositeSvg(width, height)` emits one SVG
document from the same ordered layer list `Bitmap()` walks. `Bitmap()` is
untouched and still ships.

Verified against the real graphic set (4554 graphics) at 32/64/128/256/512px:
400 real symbols at every size gave 2000/2000 identical under svg-net and
2000/2000 under Skia; across every graphic individually, 22730 of 22770
comparisons were identical, the remaining 40 differing by 96 pixels in total
with a maximum alpha delta of 17. That residual is sub-pixel antialiasing on
hairline strokes: it is characterised, not root-caused, and two hypotheses for
it - decimal precision and an extra viewBox matrix - were tested and falsified.

**Dependencies.** `System.Drawing.Common` was a floating `5.*` range, which
resolves differently over time with no commit and no review. Every dependency is
now pinned exactly, centrally, in `Directory.Packages.props`. Several majors
advanced in the process, and these flow to consumers transitively:

| package | 0.5.0 | 0.6.0 |
| --- | --- | --- |
| `Websocket.Client` | 4.7.0 | 5.5.0 |
| `DynamicData` | 8.4.1 | 9.4.33 |
| `Newtonsoft.Json` | 13.0.3 | 13.0.4 |
| `System.Drawing.Common` | `5.*` | 10.0.12 |
| `Microsoft.Extensions.Logging` | 7.0.0 | 10.0.12 |
| `System.Threading.Tasks.Dataflow` | 6.0.0 | 10.0.12 |
| `System.Resources.Extensions` | 6.0.0 | 10.0.12 |
| `Svg` | 3.4.7 | 3.4.8 |

### Also in this release

- Samples: the plugin path was spelled `Plugins/Mapping` in 9 sample projects
  while the tracked path is `plugins/Mapping`. Both CI legs that matter run on
  Linux, where that does not resolve - the samples could not build there at all.
- Samples: 23 `CancellationTokenSource` instances were created and never
  disposed.
- Samples, quickstart and plugins joined `StpSDK.sln`, putting 64 first-party
  files in front of the build and the static analyser for the first time.
- Release engineering. Coverage is now actually collected - the collector had
  been referenced for a long time but never invoked, so every run resolved it
  and measured nothing. Every GitHub Action is SHA-pinned and a check enforces
  the convention rather than trusting it. The NuGet audit gate is proven able to
  fail on four distinct inputs, so a green restore is evidence rather than
  assumption. The publish path no longer holds a credential and runs third-party
  install code in the same job. Sonar suppressions must carry a justification
  and a review date, so none can outlive its argument. An SBOM is produced and
  scanned, and the release manifest is tested - it is the central integrity
  control and previously had no tests of its own. Before anything reaches
  nuget.org the tag, the version being packed and the registry itself are all
  checked to agree.
- The published API documentation had been empty since the framework move:
  `docs/docfx.json` still pinned `net8.0`, a target that no longer existed, so
  docfx resolved no package assets and emitted no API pages. Reproduced with the
  same docfx the workflow installs - `net8.0` gave 21 errors and 0 generated
  files, `net10.0` gives 0 errors and 138. A CI check now asserts the TFM docfx
  pins is one the SDK actually targets, because `docs.yml` only runs on `main`
  and a pull request could not have caught it.

**`LatLon` equality, stated deliberately.** `LatLon.Equals` compares `Lat` and
`Lon` exactly, and that is a decision rather than an oversight. An epsilon
comparison inside `Equals` breaks two invariants the runtime depends on: it is
not transitive, and it cannot agree with `GetHashCode`, which derives from the
exact bits. Under a tolerant `Equals`, every `HashSet<LatLon>`,
`Dictionary<LatLon,_>`, `Distinct()` and `GroupBy()` silently disagrees with
`Equals`, because those consult the hash first and never compare the pair at
all. A caller who needs "close enough" should compare with a tolerance suited to
their own use; the SDK cannot choose that number for them.

## Version 0.5.0

### Summary

**First stable version of `HyssosTech.Sdk.STP` in the JSON-RPC lineage** - the
`-preview` suffix is dropped. Published first as `0.5.0-rc.1` so the release
path could be exercised without burning the stable version number; NuGet treats
the two as distinct versions, so the candidate does not consume `0.5.0`.
Collects five merged fixes, none of which had ever been published: three of them
made calls fail or events vanish with no error.

- Three `ObjectSet` getters always threw; they now accept what the engine sends.
- `OnSpeechParsed` never fired, because the SDK read the wrong wire field.
- Refusals arrived as exceptions with an EMPTY message.
- `ConfirmTask`, `SendSimulatedSpeechRecognition` and `ConvertC2SIMContentAsync`
  close the dispatched wire-surface gap with the JS SDK.
- **BREAKING (behavior):** `SendSimulatedSpeechRecognition` now sends the
  engine's own method instead of a client-side stand-in.

### Notes

**Why three getters always threw.** `GetScenarioObjectSetContentAsync`,
`GetTaskOrgObjectSetAsync` and `GetCoaObjectSetAsync` deserialised an
`ObjectSet`, but the engine answers with a bare array of objects, not
`{"objects":[...]}`. The unit-test oracle had encoded the wrong shape, so the
suite stayed green while every live call failed. Both shapes are now accepted.

**Why speech events vanished.** `HandleSpeechParsed` read a `parsedAlternates`
field. The bridge sends `SendEvent("SpeechParsed", new { alternates = ... })`,
so the field never matched and `OnSpeechParsed` never fired for anyone.

**Why refusals looked empty.** STP answers a method it cannot dispatch with
`success:false` and a null result. That arrives as a `JToken` of type Null, not
a C# null, so the `?? "Request failed"` fallback never fired and `ToString()`
returned the empty string. Every refusal surfaced as an `StpException` with no
message, which is how a family of undispatched methods stayed invisible.

**The simulated-speech change.** `SendSimulatedSpeechRecognition(string,
DateTime?)` previously called this SDK's `ConvertToTranscription` - which,
despite the name, passes text through verbatim - and sent the result as a single
`SendSpeechRecognition` item. Typed input therefore reached STP unconverted
while the JS SDK got the phonetic form: `"A 3 1"` stayed `"A 3 1"` instead of
becoming `"alpha three one"`. It now sends the engine's dedicated
`SendSimulatedSpeechRecognition` method, which does the conversion server-side.
`ConvertToTranscription` remains public but is no longer used by any path here.

**Deprecation.** `SwitchTaskConfirmationAsync` is marked `[Obsolete]`: its wire
method has no case arm in the engine's dispatcher on any release line and
silently does nothing. Use `ConfirmTask`.

### Also in this release

- Samples and plugins build in Release again; the StpSDK reference had been left
  in a Debug-only `ItemGroup`, so no sample project could be packed or shipped.

## Version 0.4.2-preview

### Summary

**Fixes silent data loss.** Symbology values the engine sends were being
discarded by this SDK without any error, because its enum member names had
drifted from the engine's. Anyone on 0.4.1-preview or earlier is affected.

- **BREAKING (source):** several enum members are renamed to match the wire.
- Six enums realigned with the engine; one previously missing member added.

### Notes

**Why values were disappearing**

The engine serialises symbology enums with `.ToString()`, so the C# member NAME
is the wire contract. The engine renamed members on 2026-07-30/31 to match its
authored symbol tables; this SDK did not follow. Because
`StpSymbol.Affiliation` and friends use `NullSafeStringEnumConverter`, whose
`ReadJson` is `try { ... } catch { return null; }`, an unrecognised name was
swallowed and became `null` - no exception, no log entry. Affected symbols
simply arrived with no affiliation, echelon or modifier.

**What changed**

| enum | was | now |
|---|---|---|
| `Affiliation` | `assumedfriend`, `suspected` | `assumed_friend`, `suspect` |
| `Echelon` | `armygroup` | `army_group` |
| `Modifier` | `dummy`, `dummy_hq`, `dummy_task_force`, `dummytask_force_hq` | `feint_dummy`, `feint_dummy_hq`, `feint_dummy_task_force`, `feint_dummy_task_force_hq` |
| `Modifier` | - | `installation` added (was missing entirely) |

A sweep of all 16 symbology enums against the engine found three more that had
drifted the same way:

| enum | members | added |
|---|---|---|
| `TaskWhat` | 79 -> 90 | `CANALIZE`, `CONTAIN`, `CONTROL`, `COUNTERRECONNAISSANCE`, `DEMONSTRATING`, `DISENGAGE`, `EXFILTRATE`, `INTERDICT`, `ISOLATE`, `REDUCE`, `SUPPRESS` |
| `Branch` | 11 -> 15 | `non_military_sea`, `non_submarine_subsurface`, `sof_naval`, `sof_support` |
| `CodingScheme` | 9 -> 10 | `mapping` |

`TaskWhat` is the most consequential: a task carrying any of those eleven types
arrived with no task type at all.

**Upgrading**

If you reference the old member names you will get compile errors - rename them
as per the table. The exercise and simulation variants
(`exerciseassumedfriend`, `exercisesuspected`, ...) are deliberately UNCHANGED;
the engine kept the old spellings for those.

**Verification**

Regression tests pin every renamed member's wire spelling in both directions,
and a live test against a running engine sends no affiliation at all and lets
the engine derive it - so the value asserted is the engine's own spelling
rather than an echo. 342 unit tests and 8 live tests pass.

### Also in this release

- Docs workflow no longer triggers on tags; the `github-pages` environment only
  permits deployments from the `main` branch, so tag runs could never deploy.
- README corrections: the package targets .NET 8 and .NET Standard 2.0 (it said
  .NET 6), and an upgrade note explains that `0.3.x` was the OAA SDK while
  `0.4.x` is this JSON-RPC client.

## Version 0.4.1-preview

### Summary

This build supports:

- **Connection fix**: corrected machine-id and session handling in the connector - two regressions from the OAA-to-JSON-RPC port that broke registration.

### Notes

**Machine id computed correctly**

The connector derived the machine id from the *first* network adapter's MAC, but that
adapter is frequently a loopback/virtual one with no MAC - yielding an empty id and an
empty session, so registration failed. It now computes a stable machine id the same way
the STP engine does (`Auth.GetMachineID`: the highest non-empty NIC MAC, formatted
`XX-XX-...`, with a host-name fallback), so .NET clients on the same host - OAA or
JSON-RPC - share the default per-machine session. (A browser can't read a MAC, so the
JS SDK uses a random id; .NET can and does compute a real one.)

**STP-assigned session is authoritative**

Registration previously discarded the session id returned by STP and returned its own
local value. It now returns the session id from the Register response (STP may
assign/normalize a default), matching the JS SDK. Pass an explicit `sessionId` to
`ConnectAndRegisterAsync` to join a specific session.

### Changelog

+ Fixes
	- Connector: compute a stable machine id like the engine (highest non-empty NIC MAC; host-name fallback) instead of the first adapter's MAC - fixes empty-session registration failures
	- Connector: use the STP-assigned session id from the Register response (it was being discarded)
+ Improvements
	- Added live parity smoke tests (structured SIDC, JMSML rendering, add/update/delete lifecycle) exercised against a running engine

## Version 0.4.0-preview

### Summary

This build supports:

- **JSON-RPC transport**: the SDK now communicates with the STP engine over a
  WebSocket JSON-RPC interface, replacing the legacy OAA / Prolog agent protocol
- **New home**: the SDK source now lives in, and is published from, the public
  `sketch-thru-plan-sdk-net` repository as the canonical `HyssosTech.Sdk.STP`
  package
- **Drop-in for existing consumers**: the public namespace and assembly remain
  `StpSDK`; the temporary `StpSDK.JsonRpc` identity used while the JSON-RPC SDK
  matured alongside the OAA SDK has been removed
- **Vendored JMSML**: the Joint Military Symbology Library is vendored in-repo
  with full Apache-2.0 attribution
- **Symbol rendering**: `StpSymbol.Bitmap()` is wired to JMSML

### Notes

**JSON-RPC transport**

The connection to STP is now a WebSocket JSON-RPC channel
(`StpJsonRpcConnector`, default `ws://localhost:9599`) instead of the native
OAA/Prolog agent socket. The SDK no longer depends on the Prolog
feature-structure or OAA communication libraries; symbol data is exchanged as
plain JSON. The public `StpRecognizer` surface - connection, the symbol / task /
task-org / COA / speech / sketch events, commands, and metadata - is preserved.

**Drop-in for existing consumers**

The package id (`HyssosTech.Sdk.STP`), the assembly (`StpSDK.dll`), and the root
namespace (`StpSDK`) are unchanged, so applications that referenced the package
and used `using StpSDK;` compile without source changes. During development the
JSON-RPC SDK temporarily used the `StpSDK.JsonRpc` namespace so it could coexist
with the OAA SDK in the internal repository; that suffix has now been removed.

**Vendored JMSML**

The Joint Military Symbology Library (derived from Esri's open-source
`joint-military-symbology-xml`, Copyright 2014-2015 Esri, Apache License 2.0) is
vendored under `third-party/JMSML/`, with the upstream license and a NOTICE
documenting the STP modifications. Runtime symbol data (`JMS/jmsmlSTP.config`
and the `JMS/Instance` symbol set) ships inside the package.

**Symbol rendering**

`StpSymbol.Bitmap(width, height)` now resolves the symbol's SIDC through JMSML
and renders SVG-based 2525 symbology. Set `StpRecognizer.JMSSVGPath` to the SVG
graphic set before rendering. Rendering uses `System.Drawing` and is effectively
Windows-only; on other platforms (or when the SVG set is unavailable) `Bitmap`
returns `null` and hosts fall back to a default rendering.

### Changelog

+ Improvements
	- JSON-RPC over WebSocket transport (`StpJsonRpcConnector`); OAA/Prolog connector retired
	- SDK source relocated into the public `sketch-thru-plan-sdk-net` repository and published from there
	- Namespace and assembly normalized back to `StpSDK`; existing `HyssosTech.Sdk.STP` consumers need no source changes
	- JMSML vendored under `third-party/JMSML` (Esri, Apache-2.0) with `LICENSE` and `NOTICE`
	- Symbol rendering wired: `StpSymbol.Bitmap` resolves the SIDC via JMSML and renders SVG symbology
	- Samples, quickstart, and plugins now reference the in-repo SDK project directly (no cross-repo paths or stale package references)
	- Full sample set carried over and aligned with the JavaScript SDK: Editing, Tasking, Scenario, Reactive, Speech, Roles, Session, TaskOrg, C2SIM, and a .NET Framework compatibility sample, plus the SimpleMap and Azure Speech plugins
	- API documentation builds with DocFX from the new repository and publishes to GitHub Pages
+ Fixes
	- Reduced JMSML conversion-status log noise: only fatal unresolved fields (status bits 0-11) are reported, suppressing benign "Not Found" diagnostics for entity sub-types and modifiers

## Version 0.3.9-preview

### Summary

This build supports:

- Expanded activity-signatures task table with doctrinal descriptions and new tasks

### Changelog

+ Improvements
	- AS_Table_compact: added a Description column (FM 3-90 doctrinal text) and 8 new tasks (SuppressEnemy, SuppressEnemyOnObjective, AttackByFireToSuppress, AttackInZoneToIsolate, ContainEnemy, AttackByFireToContain, CanalizeEnemy, InterdictEnemy)
	- StpTaskFactory: added a Description property to ASCompactTaskDefinition, populated from the table
+ Fixes
	- Stripped an orphan "1" suffix from ConductAMovingFlankScreen, ConductAMovingFlankScreenToSecure, and UnmannedAerialSystemIsrOrderableActivity entries

## Version 0.3.8-preview

### Summary

This build supports:

- COA lifecycle API, richer symbol designation properties, and safer enum deserialization

### Changelog

+ Improvements
	- StpSymbol: added `SymbolDesignation`, `Abbr`, and `ShortForm` properties
	- Added `UnitDesignationGenerator` for doctrinal short-form designations
	- COA: lifecycle events and command API
	- MilTypes: `NullSafeStringEnumConverter` for safer JSON deserialization of enums
	- nuget.config: forward-slash paths for cross-platform (Linux/macOS) restore
+ Fixes
	- StpOaaConnector: removed an erroneous `auth:` prefix on new_scenario messages (the single parameter is a full Auth feature structure)

## Version 0.3.4

### Changelog

+ Improvements
	- Added `ExternalId` to StpSymbol to retain 3rd-party system ids through import/export
	- Added a TaskFactory constructor that takes the root path of the task metadata tables
+ Fixes
	- Fixed delivery of MOOTW symbol update notifications

## Version 0.3.3

### Changelog

+ Improvements
	- Added `battery` and `troop` as `company` echelon alternative names
	- Added task description as a task creation parameter
	- Now building .NET 6, .NET 8, and .NET Standard 2.0
+ Fixes
	- Unwrapped nullables to recover the underlying type during deserialization
	- Fixed delivery of MOOTW symbol update notifications

## Version 0.3.2

### Changelog

+ Improvements
	- Expanded SIDC parsing for additional coding schemes
	- Extended the API to operate on STP object sets directly, not just serialized versions
	- Added tests

## Version 0.3.1

### Changelog

+ Improvements
	- Enhanced SIDC parsing with initial 2525D handling
	- Task factory class driven by the STP recognizer's metadata
	- Task creation validation

## Version 0.3.0

### Summary

This build supports:

- Extensive updates to align with STP v5.9: sessions, scenario synchronization, TO/ORBAT, role switching, and C2SIM

### Changelog

+ Improvements
	- Ability to connect to a Session
	- Scenario synchronization - reconciles application content with a Session context
	- TO/ORBAT import / export / selection API; TO Service fixes; `SpeechPhrases` TO-unit property
	- Tasks: ability to toggle task confirmation and to enable/disable Auto Tasking
	- Role switching API
	- C2SIM: configuration of parameters (server endpoints, generation options), API to generate Orders and Initialization and to retrieve Initialization from a server, additional symbol properties (DIS code, federate, resource), and a rules-of-engagement task property

## Version 0.2.6

### Changelog

+ Improvements
	- Added support for connections over WebSockets
	- Added a standalone app sample that embeds a cloud speech transcription service
	- Cleaned up speech-related interfaces
	- Reactive Extensions (Rx) sample documentation

## Version 0.2.5

### Changelog

+ Improvements
	- Removed the hard NLog dependency from the JMSML library (updated the open-source code to use ILogger instead)
	- Added Reactive Extensions (Rx) capabilities (preview)

## Version 0.2.4

### Changelog

+ Improvements
	- Improvements to globalization

## Version 0.2.3

### Changelog

+ Improvements
	- Added higher-level scenario management methods
	- Improved long-duration operation handling

## Version 0.2.2

### Changelog

+ Fixes
	- Fixed assemblies that were packed incorrectly in the previous version

## Version 0.2.1

### Changelog

+ Improvements
	- Exposed additional audio and sketch events for finer-grained user feedback
	- Renamed some methods and changed parameter types for consistency and clarity
	- Added JMSML SVG artifacts to support simple symbol rendering

## Version 0.2.0

### Changelog

+ Improvements
	- Added Task Org / ORBAT handling
	- Improved documentation, fixed XML doc tags
+ Fixes
	- Fixed occasional failure to detect a failed connection (STP not running)

## Version 0.1.1

### Changelog

+ Fixes
	- Fixed documentation links

## Version 0.1.0

### Summary

- Initial public release
