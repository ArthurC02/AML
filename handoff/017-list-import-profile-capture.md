# 017 Separate profile capture from import coordination

## Goal

Make `ListService.ImportAsync` coordinate the import while a focused helper handles capturing one accepted profile and its reanalysis jobs.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit
`7265a01b88c615a2f24c1c6b96188f5528d39108`; staged harness: 2,416 passed, 0 failed, 16 skipped of 2,432).
Independent review reported no findings.

## Scope

May change: `src/Aml.Services/ListService.cs` and this handoff. Based on `4742750`, without handoffs 014, 015, or 016.

No product behavior, HTTP or stored job contracts, transaction boundaries, or screening rules change. No feature or plan documentation change is needed for this behavior-preserving refactor.

## Rules

- Keep import validation and rejected-file ordering unchanged. If no profile is accepted, return without reading Case inputs or creating a batch.
- Read and hash each Case's latest input once before capturing profiles. Compare each accepted profile's normalized content hash to that snapshot; only Cases with different Profile content are affected.
- Keep each profile version and its associated reanalysis jobs in the existing atomic `IListStore.CaptureAsync` operation. Build the same job type, batch ID, idempotency key and payload; return only jobs whose IDs were actually queued.
- Preserve import order, returned versions and `Changed` values. A profile that is unchanged queues no reanalysis; a batch ID is returned only when at least one job is queued.

## Tests

| Existing suite | Expected |
|---|---|
| `ListImportTests` | Profile capture/versioning, reanalysis job creation and latest-input comparison stay unchanged |
| `AnalysisDataTests` | Capturing a changed profile still queues the Cases that use its differing latest input |
| `ListsApiTests` | Import response and profile behavior stay unchanged |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `4742750` (2,432 total, 16 optional model tests skipped on the development host).

## Questions

None.
