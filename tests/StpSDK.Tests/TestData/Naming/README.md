# Naming answers (STP-1706, STP-1823; STP-2048 port)

`stp-naming-answers.json` was recorded by the engine's own code at the STP 5.12.1 landing: the
bridge's request handler over a real SDK client and the engine's naming handlers. Its own `about`
says how. Sessions and plan ids are synthetic; stamps and publish ids are replaced.
`NamingTests` replays it: each step's request is what the SDK must send, its `success` and
`result` are fed through the real `StpJsonRpcConnector` message pump, and its `peerHears` are
dispatched as events. No answer in these tests is typed by the test.

| | |
|---|---|
| Engine head | STP `02cb55dcc` (5.12.1 landing) |
| Written as | `json.dumps(d, indent=2, ensure_ascii=False)` plus a newline |
| SHA-256 of this copy | `1779e73dd361c6b015db762b6ab2516ba474f690cdc0cca313149c7a49c31143` |

The engine's answers carry a `schema` property on `NamingPublishResult` that the vendored contract
(0.9.14) does not declare; the client reads past it. The contract is left as it is.
It is engine output, not the whole engine over a socket: the live check is a separate box step.
