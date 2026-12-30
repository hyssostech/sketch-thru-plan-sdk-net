# Phase answers (STP-2100)

`stp-phase-answers.json` is a byte-for-byte copy of the public sdk-js test fixture. `PhaseTests` replays it: each step's
request is what the SDK must send, its `success` and `result` are fed through the real `StpJsonRpcConnector` message
pump, and its `peerHears` are dispatched as events. No answer in these tests is typed by the test. `contains` and
`partShows` are rows of the engine's own rules: which tasks a phase contains, and what a view's phases part shows.

| | |
|---|---|
| Source repository | `hyssostech/sketch-thru-plan-sdk-js` (public, MIT) |
| Commit | `206feaf08f4063ca963d51a9916361e11d512e81` (branch `claude/phases-STP-2100`) |
| Path in the source | `test/fixtures/stp-phase-answers.json` |
| SHA-256 of this copy | `e2ff53136a7ad1b678868fa5b709bb6adc7e39da0ab2fd8b8b85a782226ddca5` |

Its own `about` says what produced it: recorded from the engine's bridge arms over the real phase store, with versions
and times replaced. It is engine output, not the whole engine over a socket: the live check against a 5.12.1 engine is a
separate box step.
