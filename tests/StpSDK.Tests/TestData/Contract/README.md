# Vendored public contract (pinned)

`sketch-thru-plan-api.json` is a byte-for-byte copy of the public OpenRPC contract, pinned so the
SDK's coverage test (`ContractCoverageTests`) checks against a known version.

| | |
|---|---|
| Source repository | `hyssostech/sketch-thru-plan-sdk-js` |
| Commit | `bb4d02756b95ce85b0b69e2ac42215b51ca0480e` (branch `claude/sdk-js-5.12.1`, the joined STP 5.12.1 contract; not final), unchanged |
| Path in the source | `json-api/sketch-thru-plan-api.json` |
| Contract version (`info.version`) | `0.9.14` (the final number is set when the contract lands) |
| SHA-256 of this copy (LF line endings) | `6ea59728b2990662ca6f1d1b35dcafb6300dc238e713822397116a32dd36140b` |

`ContractCoverageTests` checks the version and the SHA-256 above, so the copy cannot change by
accident. To move to a newer contract, copy the file from the new commit, update this table (commit,
version and hash) and the constants at the top of `ContractCoverageTests.cs`, then add any SDK member
the coverage test reports missing, or record the mapping in `docs/articles/contract-name-mapping.md`.

The STP-1803 and STP-1808 description texts are in the source commit, so this copy carries no local edits.
