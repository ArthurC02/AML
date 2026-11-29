# 016 Give each batch job its own dispatch path

## Goal

Separate the worker's dispatch from individual job handlers. Each handler reads its own payload type instead of using a pair of mutually exclusive nullable values.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit
`ca2a6d23eefc51c53475a13433c274a65b2059ce`; staged harness: 2,416 passed, 0 failed, 16 skipped of 2,432).
Independent review reported no findings.

## Scope

May change: `src/Aml.Services/BatchService.cs` and this handoff. Based on `4742750`, without handoffs 014 or 015.

No product behavior, HTTP or stored job contracts, screening rules, or test expectations change.

## Rules

- Route `ANALYZE_CASE`, `REANALYZE_CASE` and `FETCH_PAGE` to separate handlers. Retain each payload's current validation and the immediate dead-letter paths for invalid payloads or Case input.
- Keep Case input reading outside the guarded deadline, and Case creation, reanalysis and page reading inside it. Retain last-attempt behavior, the before-write lease renewal, and the same cancellation, retry, and outcome logic.

## Tests

| Existing suite | Expected |
|---|---|
| `JobTests`, `BatchTests` | Invalid jobs and input, job IDs, deadlines, lost leases, host cancellation and retries behave as before |
| `ListImportTests`, `StageReaderCaseTests` | Profile reanalysis and missing stage answers retain their current behavior |
| `PageTests` | Page jobs keep their existing outcome, no Case or revision, and last-attempt handling |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `4742750` (2,432 total, 16 optional model tests skipped on the development host).

## Questions

None.
