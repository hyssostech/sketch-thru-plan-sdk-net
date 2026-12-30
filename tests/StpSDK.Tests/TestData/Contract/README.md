# Vendored public contract (pinned)

`sketch-thru-plan-api.json` is a byte-for-byte copy of the public OpenRPC contract, pinned so the
SDK's coverage test (`ContractCoverageTests`) checks against a known version.

| | |
|---|---|
| Source repository | `hyssostech/sketch-thru-plan-sdk-js` |
| Commit | `c5b20013a1a3ad97fc34f4696f5016aeef8b4e06` (branch `claude/STP-2118`, on the joined STP 5.12.1 contract; not final), unchanged |
| Path in the source | `json-api/sketch-thru-plan-api.json` |
| Contract version (`info.version`) | `0.9.15` (the final number is set when the contract lands) |
| SHA-256 of this copy (LF line endings) | `6d59158c5ba4f53e4264438840d4169b6450b2ba5a0b883c48cfffd9819d7aa4` |

`ContractCoverageTests` checks the version and the SHA-256 above, so the copy cannot change by
accident. To move to a newer contract, copy the file from the new commit, update this table (commit,
version and hash) and the constants at the top of `ContractCoverageTests.cs`, then add any SDK member
the coverage test reports missing, or record the mapping in `docs/articles/contract-name-mapping.md`.

The STP-1803 and STP-1808 description texts are in the source commit, so this copy carries no local edits.
