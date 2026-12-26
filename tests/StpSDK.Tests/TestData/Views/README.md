# Saved-view answers (STP-1821 views, STP-2048 port)

`stp-view-answers.json` is a byte-for-byte copy of the public sdk-js test fixture. `SavedViewTests`
replays it: each step's request is what the SDK must send, its `success` and `result` are fed
through the real `StpJsonRpcConnector` message pump, and its `peerHears` are dispatched as events.
No answer in these tests is typed by the test.

| | |
|---|---|
| Source repository | `hyssostech/sketch-thru-plan-sdk-js` (public, MIT) |
| Commit | `25d1dc07f8cb2303fd424d9d8849cfa51152862f` (branch `filters-1821-d`) |
| Path in the source | `test/fixtures/stp-view-answers.json` |
| SHA-256 of this copy | `7d4d8b0fad8bc95feff5ff90cf54ecc09ec1b51c7cf9e1cdd4d208ccbc27ca18` |

Its own `about` says what produced it: recorded from the engine's bridge arms over the real
view stores, with stamps and times replaced. It is engine output, not the whole engine over a
socket: the live check against a 5.12.1 engine is a separate box step.

The contract shapes these tests are written against are those of the same sdk-js commit
(`json-api/sketch-thru-plan-api.json` at `25d1dc0`). That contract is not pinned here yet: the
vendored copy in `../Contract` stays at 0.9.11 until the joined 5.12.1 contract is chosen.
