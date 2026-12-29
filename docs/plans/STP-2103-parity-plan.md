# STP-2103: parity of the two public SDKs for STP 5.12.1 (plan)

Bases: sdk-js `bb4d027`, sdk-net `6ac98c4`, as audited; main has not moved. Base tests: sdk-js 535 passed;
sdk-net 756 passed, plus 14 live tests that fail without an engine.

## 1. Surface added

**sdk-js:** `getNaming()`, `publishNaming(target, layer, baseStamp = '', checkOnly = false)`, `onNamingChanged` and
the naming types, with the contract's snake_case names. Both SDKs also gain section 2's release table and refusal. As in sdk-net, a publish answered `stale_base` or `refused`
returns its result, and any other refusal is thrown.

**sdk-net:**
- Validation rules 1.0.10 to 1.0.12, contract 0.9.11 to 0.9.14, using the existing update script at `bb4d027`. Rules
  change for PublishNaming and five view methods; the schema is identical.
- `StpFilter`, `StpFilterPart`, `StpSavedFilter`, `StpFilterFile`, the two exceptions and the small types they hold,
  under sdk-js's names. No public class sdk-js lacks, and no `StpStoredView`: `SavedView` is already that object, and
  gains `ToSavedFilter()`; `SavedViewInput.FromSavedFilter(view)` goes back.
- The filter tables **and texts** are **not copied by hand**: a script fetches sdk-js's `stpfiltertable.ts`,
  `stpfiltertexts.ts` and conformance fixture at a pinned commit and writes embedded resources with a sha256 pin, so
  a re-pin brings new words with it. The logic is ported from the public TypeScript only, and held to that fixture
  (73 filters, 91 files, 8 entries, 6 writes). The .NET reader reaches all four "JS only" texts: `notText` (an object
  where text belongs), `notWhole` (a slot that is no whole number), `notTrueOrFalse` (a bad `blanks`, `subordinates`
  or `includeRoot`), `noFilterNoParts` (an empty view made in code).

## 2. Pinning: which STP release serves what

The contract has **no release field**, only ticket numbers in prose. These come from the public release notes:

| First release | Methods and events | Source |
|---|---|---|
| 5.12.1 | GetNaming, PublishNaming, NamingChanged; GetPlanViews, Add/Update/DeletePlanView, ListSharedViews, Publish/DeleteSharedView; PlanViewAdded/Modified/Deleted, SharedViewChanged | sdk-net CHANGELOG 0.7.0 |
| 5.12 | GetTaskHistory, Add/Edit/DeleteTaskComment; TaskEventAdded/Modified; BatchStarted/Ended | sdk-net CHANGELOG 0.6.1 |
| 5.11.2 | Symbol index at `/symbol-index.json` (an HTTP route) | sdk-js CHANGELOG |
| UNKNOWN | Every other contract name: no public text gives its first release, so none can be placed before or after the README floors (sdk-js 5.9.9, sdk-net 5.6.0) | none |

This becomes `json-api/sketch-thru-plan-releases.json` in sdk-js, beside the contract, and sdk-net vendors it with a
pin. The contract itself is not touched.

**(a) A newer method on an older engine.** The engine answers `success: false`, either with "No handler for method
..." or with no reason. Today neither SDK's error names the method. After this change:
- *"No handler":* a typed error: "This STP does not serve GetNaming. STP 5.12.1 is the first release that does."
  For UNKNOWN it says the first release is not documented.
- *No reason given:* the same type, worded as the likely cause, since the engine did not say.
- *Any other reason:* unchanged. *No answer:* the existing 30 s timeout, now naming the method and release.
- The type derives from what is thrown today, so existing catches still work.

*Limits:* an event an older engine never sends stays silent, and the 35 fire-and-forget methods get no answer (none
has a documented release of 5.11.2 or later). For events, both SDKs expose a name-to-release lookup, and the docs name
the read to call first: GetNaming, GetPlanViews or ListSharedViews. The SDKs send no hidden probes.

**(b) Which STP a version works with.** Both READMEs get one table (SDK version, contract version, newest STP surface,
STP floor), and both CHANGELOGs an entry. sdk-js goes 0.6.17 to **0.7.0**; sdk-net stays **0.7.0**, which is neither
tagged nor published. Every change is additive, so an app on an older SDK is unaffected. An app on the new SDK is told
at its first call, not at connect, because the `Register` answer carries no STP release.

**(c) An older reader and a newer writer's filter.** sdk-net copies sdk-js exactly:

| The newer writer used | The reader |
|---|---|
| A newer file version | Refuses the file: "written by a newer STP ... update STP to read it" |
| A newer entry version, or an unknown kind, operator, mode, attribute or slot | Skips that entry, reports why in `skipped`, reads the rest |
| An unknown kind or operator, parsed directly and not from a file | Throws |
| An extra key without a raised entry version | Drops it silently; rewriting the file loses it |

Both READMEs say that the typed classes write only what that SDK version knows, so a key that must survive an older
client comes with a raised entry version; and that apps must not compare the words of these messages.

## 3. Checks, each red first

| # | Check | Expected value from |
|---|---|---|
| 1 | js: naming calls send the right params, read every answer, return or throw as in section 1 | sdk-net's engine recording `stp-naming-answers.json`; the contract |
| 2 | js: NamingChanged arrives, and is subscribed only while handled | the contract |
| 3 | js: every contract name is exposed or on a reasoned list (today only SearchSymbol, as in sdk-net) | the contract |
| 4 | net: the rules pin says 1.0.12 / 0.9.14, matching the vendored contract | sdk-js files at the pin |
| 5 | net: every fixture row gives the recorded answer, skip reason and written JSON; tables and texts match their pin, and every text is used; the public types are sdk-js's | the shared fixture, table and texts |
| 6 | both: each SDK reads back what the other wrote, with the same result; one row pins the drop of an unknown key; the READMEs say so | the other SDK's recorded output |
| 7 | both: the release table lists every contract name once, with a source or UNKNOWN | the contract |
| 8 | both, fake socket: each of the four outcomes in (a) | the contract's example text; the release table |
| 9 | both: package version, README table and CHANGELOG agree | the package files |

Then both full suites, base against head by test name, and both packages built locally, not published.

## 4. What it could break

- **Clients comparing exact error text** ("Operation timed out", "gave no reason"). The old words stay in front.
- **sdk-net apps that validate calls** get findings for the six methods with new rules.
- **sdk-net public API:** additions only, checked by comparing base and head builds; must compile for netstandard2.0.
- **Contract coverage test, generated docs:** the contract copy is unchanged; docs gain pages for the new types.
- **Landing order:** the release table is new in sdk-js, so land sdk-js first, then re-pin sdk-net to its main. The
  rules, filter table and fixture pin to `bb4d027`, already on main.

## 5. Questions

1. Operator, contract fields: a first-serving release per method and event, and the engine's release in the `Register`
   answer? The second would let an SDK warn at connect, and cover events and fire-and-forget calls.
2. Operator: are the README floors right, and is the release of any UNKNOWN name known?

Answered by the Filters design owner (its calls, not operator rulings): copy the silent drop of unknown keys, with no
format change; ship the placeholder texts, from one source; use the same type names in `StpSDK`.
