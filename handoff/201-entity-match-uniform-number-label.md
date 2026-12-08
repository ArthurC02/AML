# 201 The legal-person cohort labels its numbers as uniform numbers

## Goal

`tools/Aml.MatchEval entity-match` measures the legal-person MATCH on an invented cohort. Since the merge of change 196
(handoff 200's findings) a Taiwan registration number concludes MATCH only where both sides label it a uniform number
(`docs/feature/identity-adjudication.md`, "Direct entity identifier match"; the label lists are
`DocumentNumbers` in `src/Aml.Core/Normalization/DocumentNumbers.cs`). The cohort's Profile rows are written with the
generic label `Registration Number`, so the report now shows no MATCH: 600 pairs moved from MATCH to PROBABLE_MATCH
(same-valid 500, formatted 50, renamed 50), wrong conclusions still 0. The cohort should say what it models.

## Owner and status

- Requester: `aml-claude`. Owner: `aml-codex`.
- Status: `ready`

## Scope

May change: `tools/Aml.MatchEval/**` and its README. May not change: `src/`, `tests/`, `docs/` (the requester moves
the conclusion to the plan doc on acceptance).

## Rules

1. Where the cohort models a Taiwan uniform number, the Profile's document row is labelled `統一編號`
   (`tools/Aml.MatchEval/WorldExport.cs`, the row type written near line 103; `BankAgreementCheck.cs` near line 155
   writes the same generic label: change it where it models a uniform number, and say in the report what that check
   showed before and after).
2. Add one scenario of 50 pairs, the same company with an equal valid number whose Profile row carries a generic label
   (`Registration Number`): expected PROBABLE_MATCH, never MATCH. It shows the label rule in the report.
3. Add one scenario of 50 pairs, the subject's party type not affirmatively a legal person (a sole proprietor typed as
   a natural person with a qualifier) holding the business's equal valid number: expected no MATCH.
4. Counts only in the output, as today; invented names and numbers only; the generator stays deterministic (same seed,
   same output twice).

## Tests

| Case | Expected |
|---|---|
| same-valid, formatted, renamed (600 pairs) | MATCH, as before change 196 |
| generic label (50) | PROBABLE_MATCH 50, MATCH 0 |
| proprietor screened personally (50) | MATCH 0 |
| all other scenarios | unchanged |
| wrong conclusions | 0 |

## Acceptance

The requester runs `dotnet run -c Release --project tools/Aml.MatchEval -- entity-match` twice: identical output, the
table above, and `harness/verify.ps1 -Head` VERIFIED.

## Questions

None.
