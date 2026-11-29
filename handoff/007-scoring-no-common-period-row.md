# 007 Scoring theory: the row for a same organization with no common period

## Goal

Handoff 001 asked for four rows in the `ScoringRule` decision theory; the row for
`SAME_ORGANIZATION_NO_COMMON_PERIOD` was not written. Both reviews of 001 found it. The behaviour is right and is
covered one layer away (the `IdentityDecisionPolicy` theory has the row, and `ScoringRule` asks the same
`IsUnsettled`); this adds the missing row so that the scoring band is pinned by its own test.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `built` (implementation commit
`75c5ec524cddc0b81837d95ba5d709b2411c0e9b`; staged harness: 2,405 passed, 0 failed, 16 skipped of 2,421,
up one from 2,420). With the no-common-period exemption added in a disposable worktree, the new scoring row
was the only failure in its theory.

## Scope

May change: `tests/Aml.Tests/Unit/Scoring/ScoringRuleTests.cs`.

May not change: everything else. No product code changes.

## Rules

None change. A pair otherwise fit for the `T_probable_exact` band whose EMPLOYMENT evidence is UNCERTAIN
`SAME_ORGANIZATION_NO_COMMON_PERIOD` stays out of the band, as today
([scoring rule](../docs/feature/scoring-rule.md), band 3).

## Tests

In the theory that holds the rows `{ "DobYear" }` and `{ "DobYear", "EmployerPossible" }`:

| Evidence | Total | Band | Threshold code | Caps |
|---|---|---|---|---|
| `DobYear` and EMPLOYMENT `Neutral`, `Uncertain`, `None`, `SAME_ORGANIZATION_NO_COMMON_PERIOD` | 8 | Review | none | none |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED with one test more than before. The requester checks that
the new row fails when `IdentityDecisionPolicy.IsUnsettled` also exempts `SAME_ORGANIZATION_NO_COMMON_PERIOD`.

## Questions

None.
