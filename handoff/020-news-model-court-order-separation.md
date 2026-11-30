# 020 Separate court-order reading helpers

## Goal

Move the fixed rules that identify defendants and read events from a court judgment's order into a dedicated partial-class file.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit
`019db070ee5569e1e8a9506fddf1c9f1b8d5bcd2`; staged harness: 2,416 passed, 0 failed, 16 skipped of 2,432).
Independent review reported no findings.

## Scope

May change: `src/Aml.Core/Explanation/NewsModelReading.cs`, `src/Aml.Core/Explanation/NewsModelReading.CourtOrder.cs`, and this handoff. Based on `4742750`, without handoffs 014–019.

No public API, serialized shape, classification order, event decisions, or screening behavior changes. No feature or plan documentation change is needed for this internal file split.

## Rules

- Move only `Defendants`, `OrderSteps`, `OrderEnd`, and `Order` into the existing `NewsModelReading` class, declared `partial` in both files.
- Preserve method bodies, accessibility, comments, and the order in which the existing `Read` pipeline invokes these helpers.
- Keep all helpers and types private/internal as they are; do not change any classification, cap, threshold, or event rule.

## Tests

| Existing suite | Expected |
|---|---|
| `NewsModelReadingTests` | Listed-defendant detection, court order event reading, co-defendant exclusion, closing-formula handling, and fine/confiscation limits remain unchanged |
| `StageReadAheadPageTests` | Optional news-model read-ahead behavior remains unchanged |
| `NewsModelCaseTests` | News-model output remains unchanged when used in a Case |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `4742750` (2,432 total, 16 optional model tests skipped on the development host).

## Questions

None.
