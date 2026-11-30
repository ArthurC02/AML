# 018 Separate page reading from outcome persistence

## Goal

Make `PageService.FetchAsync` coordinate the fetch pipeline while focused helpers read a fetched page and persist its outcome.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit
`d63188b790c4b39beff6fbaf6cef7bef2d94d29c`; staged harness: 2,416 passed, 0 failed, 16 skipped of 2,432).
Independent review found no behavior defects.

## Scope

May change: `src/Aml.Services/PageService.cs` and this handoff. Based on `4742750`, without handoffs 014, 015, 016, or 017.

No product behavior, HTTP or stored page/job contracts, retry policy, or screening rules change. No feature or plan documentation change is needed for this behavior-preserving refactor.

## Rules

- Keep fetch first. A transient fetch with attempts left throws `PageFetchRetryException` before page reading; on the last attempt it continues and stores the existing FAILED outcome.
- Keep page reading, stage-reader read-ahead, and the missing-stage-answer retry check in the same order. Only pages with fetched text are read.
- Preserve the stored outcome fields, publication date calculation, and job ID. Check cancellation after preparing the outcome and before `beforeWrite`; renew the lease before `SaveAsync`.
- Keep the page store's job ownership check: an outcome for a page no longer queued under this job must not overwrite the current page.

## Tests

| Existing suite | Expected |
|---|---|
| `PageTests` | Fetch, reading, publication date, permanent/transient failure, retry timing, missing stage answer, job ownership and final persisted page stay unchanged |
| `StageReadAheadPageTests` | Read-ahead and stage-answer behavior stay unchanged |
| `PageCaseTests` | Cases continue to use the exact stored page snapshot |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `4742750` (2,432 total, 16 optional model tests skipped on the development host).

## Questions

None.
