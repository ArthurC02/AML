# 001 Employment support needs a certain overlap of periods

## Goal

Same organization on both sides supports identity only when the two periods overlap under every reading of the dates as
written. A possible overlap becomes its own neutral finding, shown and not scored. Decided by the user on 2026-11-29
(option A); no real Case changes today, because the bank export carries no employer or period.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `ready`.

## Scope

May change: `src/Aml.Core/Identity/EvidenceBuilder.cs` (`EmploymentEvidence`, `PeriodsOverlapByYear`),
`src/Aml.Core/Shared/Evidence.cs` (`EvidenceDetails`), `src/Aml.Core/Codes/CodeCatalog.cs`, the tests under
`tests/Aml.Tests/Unit/Identity/` and `tests/Aml.Tests/Unit/Scoring/`, `tests/Aml.Tests/GoldenCases/AugmentedCaseTests.cs` (the one test named under Tests), contract snapshots if the code list is in one, and
the two documentation lines given under Rules.

May not change: `ScoringRule`, `IdentityDecisionPolicy`, the records `Employment` and `ProfileRole`, any other evidence group.

## Rules

A date `d` is a `PartialDate` and stands for a span of days: a year for 1 January to 31 December, a year and month for
that month, a full date for that day. `first(d)` and `last(d)` are the span's ends.

A period is `(From, To)`. `From` missing: the period cannot be compared. `To` missing: the end is unknown. It is not
taken as the present (nothing in the data marks a role as current; see Questions).

For a pair of employments at the same organization (the existing `NameKey` comparison, unchanged):

| Result | Condition | Evidence |
|---|---|---|
| certain overlap | both `From` and both `To` present, `last(a.From) <= first(b.To)` and `last(b.From) <= first(a.To)` | `Support`, `Exact`, `Medium`, `SAME_ORGANIZATION_SAME_PERIOD` (as today) |
| possible overlap | both `From` present, not a certain overlap, and `first(a.From) <= last(b.To)` and `first(b.From) <= last(a.To)`, a missing `To` counting as no upper limit | `Neutral`, `Uncertain`, `None`, new `SAME_ORGANIZATION_POSSIBLE_PERIOD` |
| no common period | anything else (a `From` missing, or the periods apart under every reading) | `Neutral`, `Uncertain`, `None`, `SAME_ORGANIZATION_NO_COMMON_PERIOD` (as today) |

Over all pairs at the same organization the best result wins: certain, else possible, else no common period. No pair at
the same organization: `DIFFERENT_ORGANIZATION`, as today. Everything before the pair comparison (subject or Profile
without employments) is unchanged.

A period whose `To` is before its `From` under every reading is no period: treat it as `From` missing.

Scoring is not edited. `SAME_ORGANIZATION_POSSIBLE_PERIOD` is an EMPLOYMENT value `UNCERTAIN`, so the existing rule
already gives it no points and keeps it out of the `T_probable_exact` band, the same as `SAME_ORGANIZATION_NO_COMMON_PERIOD`.

Catalog entry (`EVIDENCE_DETAIL`, source `EvidenceBuilder.EmploymentEvidence`, same link as its two neighbours):
`SAME_ORGANIZATION_POSSIBLE_PERIOD`, 同機構期間可能重疊, 雙方任職同一機構，所載期間可能重疊但無法確定（日期只到年或月，或缺結束日期）；不計分，供審查人員參考。
The neighbour `SAME_ORGANIZATION_NO_COMMON_PERIOD` changes its description to 同一機構，但缺起始日期或期間確定不重疊；不確定。 and the
summary comment of `EmploymentEvidence` is brought in line with the table.

Documentation, in the same commit:

- `docs/feature/identity-adjudication.md`, the EMPLOYMENT row of the comparison table: replace "same organization with
  overlapping periods on both sides (each needs a start; an open end runs to the present; compared by year, the coarsest
  common precision) is `MEDIUM` support; without periods `SAME_ORGANIZATION_NO_COMMON_PERIOD`" with "same organization
  with periods that overlap under every reading of the dates as written (each needs a start and an end) is `MEDIUM`
  support; an overlap that is only possible (dates to the year or month that touch, or an end missing) is UNCERTAIN
  `SAME_ORGANIZATION_POSSIBLE_PERIOD`; periods apart, or a start missing, `SAME_ORGANIZATION_NO_COMMON_PERIOD`".
- `docs/plan/open-questions.md`, under "Identity policy", add: "Does a Profile role without an end date mean the person
  still holds it? Today a missing end is unknown, so such a role gives at most a possible overlap
  (`SAME_ORGANIZATION_POSSIBLE_PERIOD`)."

## Tests

One `[Theory]`, a row per case, same organization on both sides, asserting direction, status, strength and detail code.
House example names only.

| Case | Subject period | Profile period | Expected |
|---|---|---|---|
| full dates inside each other | 2015-03-01 to 2019-06-30 | 2016-01-01 to 2018-12-31 | certain |
| years, clearly overlapping | 2015 to 2019 | 2017 to 2021 | certain |
| years, touching | 2015 to 2018 | 2018 to 2021 | possible |
| month against year, touching | 2018-09 to 2020-01 | 2015 to 2018 | possible |
| month against month, apart | 2018-09 to 2020-01 | 2015-01 to 2018-03 | no common period |
| same single day | 2018-05-01 to 2018-05-01 | 2018-05-01 to 2018-05-01 | certain |
| Profile end missing, starts earlier | 2018 to 2020 | 2016 to (none) | possible |
| subject end missing, starts after the Profile's end | 2021 to (none) | 2016 to 2019 | no common period |
| both ends missing | 2018 to (none) | 2016 to (none) | possible |
| a start missing | (none) to 2020 | 2016 to 2019 | no common period |
| end before start | 2020 to 2018 | 2016 to 2021 | no common period |
| two Profile roles, one possible and one certain | 2015 to 2019 | 2019 to 2021; 2016 to 2018 | certain |

Existing tests that expect support from an open end or from touching years change to the new result; say which in the
report. One is known: `AUG_11_08_same_employer_in_a_common_period_with_full_dob_is_row_3` has no end date on either
side. Its subject is a common period, so it gets end dates (Profile 2015/1 to 2020/12, subject 2016 to 2019) and keeps
its assertions; the open end is covered by the theory above. A catalog test already fails on a code without an entry; no new one is needed.

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED. The requester then reads the diff against this table, checks
that each new row fails on the old `PeriodsOverlapByYear`, and runs `GoldenMetricsTests` to confirm no golden Case changed band
(apart from the augmented test named under Tests; another golden Case without an end date is reported under Questions
instead of being changed).

## Questions

- Open, for the user and the list vendor: whether a role without an end date means a current role. Until answered a
  missing end is unknown.
