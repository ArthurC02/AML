# 023 Separate explanation summary formatting

## Goal

Move the narrative summary construction and its dedicated text-formatting helpers out of the main explanation builder into a focused partial-class file.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `returned` (2026-11-30, checked by Claude for the requester). On `9b57622` the acceptance holds: VERIFIED, 2,433 total, 2,417 passed, 16 skipped, 0 failed, and the moved lines equal the removed ones. It does not merge: it is based on `e82772e`, and handoff 022 (merged in `bead8c6`) took its comparison members out of the same file, so `src/Aml.Core/Explanation/ExplanationBuilder.cs` conflicts. To do: rebase onto `bead8c6`, so that the file holds neither the comparison nor the summary members, and set `built` again with the new commit and totals.

## Scope

May change: `src/Aml.Core/Explanation/ExplanationBuilder.cs`, `src/Aml.Core/Explanation/ExplanationBuilder.Summary.cs`, and this handoff. Based on integrated commit `e82772e`.

No public API, serialized shape, explanation text, identity decision, or screening behavior changes. No feature or plan documentation change is needed for this internal file split.

## Rules

- Move `InternalData`, `ExternalData`, `NewsStated`, `DocumentAgeHintLabel`, `DocumentAgeHint`, `AgreementsAndDifferences`, `Conclusion`, `Named`, `IdentityWords`, `ResultWords`, `GroupWords`, `PriorityWords`, `KeyEvidence`, `Disposition`, and `Condition` to the new partial-class file.
- Move `Cite` only if it is used exclusively by the moved summary members; otherwise keep it in the original file.
- Preserve method bodies, visibility, wording, code citations, reason ordering, conditional output, and null/missing-value behavior.
- Keep orchestration (`Build`, `Hit`), source construction, and shared helpers (`Gender`, `Join`, `Mask`, `NullIfEmpty`, `OrMissing`) in the original file.
- Declare both files as `public static partial class ExplanationBuilder`.

## Tests

| Existing suite | Expected |
|---|---|
| Case API E2E tests | Summary properties and their text remain unchanged |
| Golden Case and workbook tests | Explanation and workbook outputs remain unchanged |
| Explanation/schema tests | Public API and schema remain unchanged |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `e82772e`, with zero failures. Record the observed passed/skipped totals in the built status.

## Questions

None.
