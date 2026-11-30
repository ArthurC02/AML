# 019 Separate news digest summary formatting

## Goal

Move the fixed-summary formatting methods out of the news parsing file into a dedicated partial-class file.

## Owner and status

Owner: GitHub Copilot. Requester: Arthur. Status: `built` (implementation commit
`552d965713836cdbb61fd8abb7ce604c91a29839`; staged harness: 2,416 passed, 0 failed, 16 skipped of 2,432).
Independent review reported no findings.

## Scope

May change: `src/Aml.Core/Explanation/NewsDigest.cs`, `src/Aml.Core/Explanation/NewsDigest.Summary.cs`, and this handoff. Based on `4742750`, without handoffs 014–018.

No public API, serialized shape, summary text, event/person parsing, order, limits, source references, or screening behavior changes. No feature or plan documentation change is needed for this internal file split.

## Rules

- Move only `Summary`, `PersonLabel`, `Phrase`, `SourceLabel`, and `Label` into the existing `NewsDigests` partial class in `NewsDigest.Summary.cs`.
- Preserve method bodies and their visibility; do not alter constants, event/person reading, summary wording, date ordering, de-duplication, phrase limits, or citations.

## Tests

| Existing suite | Expected |
|---|---|
| `NewsDigestTests` | Exact fixed summaries, event/person labels, ordering and citation remain unchanged |
| `SeveralNewsItemsTests` | Per-news-item summaries and source references remain unchanged |
| `PageReadingTests` | Page-derived news summaries remain unchanged |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED; the test count is unchanged from `4742750` (2,432 total, 16 optional model tests skipped on the development host).

## Questions

None.
