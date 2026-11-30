# 021 Separate news workbook table builders

## Goal

Move the four news-related worksheet builders out of the general workbook file into a dedicated partial-class file.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit
`642eb0ebd7167b33b1a451f3d139422d1c92efda`; staged harness: 2,416 passed, 0 failed, 16 skipped of 2,432).
Independent review reported no findings.

## Scope

May change: `src/Aml.Infra/Excel/CaseWorkbook.cs`, `src/Aml.Infra/Excel/CaseWorkbook.News.cs`, and this handoff. Based on `4742750`, without handoffs 014–020.

No workbook content, privacy filtering, public API, serialized shape, or screening behavior changes. No feature or plan documentation change is needed for this internal file split.

## Rules

- Move only `NewsPeople`, `NewsEvents`, `ModelEntities`, and `ModelEvents` into the existing `CaseWorkbook` class, declared `partial` in both files.
- Preserve method bodies, accessibility, column order, descriptions, identifying-field flags, row order, and values.
- Keep the worksheet assembly order, `Shown` filtering, code collection, and all non-news tables unchanged.

## Tests

| Existing suite | Expected |
|---|---|
| `WorkbookTests` | All Golden Cases retain the same 11 sheets, news row counts, hit-number joins, data dictionary and identifier filtering |
| `CasesApiTests` workbook coverage | Workbook endpoint preserves sheet order, summary/full view behavior and response contract |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `4742750` (2,432 total, 16 optional model tests skipped on the development host).

## Questions

None.
