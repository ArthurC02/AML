# 022 Separate comparison-row construction

## Goal

Move the comparison fields and their row-building helpers out of the general explanation builder into a focused partial-class file.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit `70e062c`; 2,432 total, 2,416 passed, 16 skipped, 0 failed).

## Scope

May change: `src/Aml.Core/Explanation/ExplanationBuilder.cs`, `src/Aml.Core/Explanation/ExplanationBuilder.Comparison.cs`, and this handoff. Based on `4742750`, without handoffs 014–021.

No public API, serialized shape, comparison output, identity decision, or screening behavior changes. No feature or plan documentation change is needed for this internal file split.

## Rules

- Move `ComparisonFields`, `RelatedShownInRow`, `Comparison`, `OtherGroups`, `MostTellingFirst`, `WithLocation`, `WithAge`, `SubjectAddresses`, `ProfileAddresses`, `SubjectOccupations`, `ProfileRoles`, `Position`, `DobDifference`, `NameRow`, and `IsCjk` to the new partial-class file.
- Preserve method bodies, visibility, field ordering, masking, missing-value handling, and helper behavior. Keep unrelated summary/source helpers in the original file.

## Tests

| Existing suite | Expected |
|---|---|
| Cases and scoring E2E tests | Comparison field names and order, values, statuses, and identifier masking remain unchanged |
| Golden Case and workbook tests | Explanation and workbook comparison rows remain unchanged |
| `SchemaDescriptionTests` | Public `ComparisonFields` documentation and API schema stay unchanged |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `4742750` (2,432 total, 16 optional model tests skipped on the development host).

## Questions

None.
