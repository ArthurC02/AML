# 008 Review trial 2: an independent review of the scoring-row change

## Goal

Antigravity's second trial as a reviewer (`AGENTS.md`, "Who does what": on trial). It reviews the change built for
handoff 007 without seeing anyone else's findings; the requester accepts 007 on its own and compares.

## Owner and status

Owner: Antigravity. Requester: Claude. Status: `built` (branch `antigravity/008-review-trial`).

## Scope

Under review: the diff `git diff 048a5a4 75c5ec5` (one file, `tests/Aml.Tests/Unit/Scoring/ScoringRuleTests.cs`). The
specification is `handoff/007-scoring-no-common-period-row.md` as of `048a5a4`
(`git show 048a5a4:handoff/007-scoring-no-common-period-row.md`).

May change: this file only (status and the Result section), on the owner's own branch.

May not change: every other file. Nothing under `samples/` is opened.

## Rules

1. The `reviewer` role of `AGENTS.md` ("How work is done") is the one played here.
2. Review the diff against the Rules and Tests of handoff 007. Look for: an expected value that differs from 007's
   table or from `docs/feature/scoring-rule.md`; a new row that would still pass if
   `IdentityDecisionPolicy.IsUnsettled` also exempted `SAME_ORGANIZATION_NO_COMMON_PERIOD`; a change outside 007's
   scope.
3. Building and running tests is allowed in a temporary checkout of `75c5ec5`, removed afterwards; nothing is
   committed from it.
4. Do not read the requester's pane, the owner of 007's pane or any other review of this change.
5. Report only problems. Each finding has: `file:line` at `75c5ec5`; the rule or test row of 007 it concerns; a
   concrete failing scenario with invented values; severity (`wrong result`, `missing test`, `doc`,
   `unrequested change`). No finding is also a result: say so plainly.

## Tests

None: this handoff changes no code.

## Acceptance

The owner sets `taken` on starting, writes the findings under Result, sets `built`, and rings the requester. The
requester, who has by then written down its own findings for 007, checks each of the owner's findings against the code
and reports three counts to the user: findings confirmed (the scenario reproduces at `75c5ec5` with the stated
inputs), findings not confirmed, and requester's findings the owner did not report.

## Result

### Findings (owner)

No findings.

### Verification

Checked `git diff 048a5a4 75c5ec5` (only `tests/Aml.Tests/Unit/Scoring/ScoringRuleTests.cs`, +2 lines: `Named["EmployerNoCommonPeriod"]` at `:30` and the `Bands_thresholds_and_caps` row at `:111`) against `048a5a4:handoff/007-scoring-no-common-period-row.md` and `docs/feature/scoring-rule.md` band 3. Built and tested in a temporary detached worktree at `75c5ec5` (removed afterwards; local `global.json` adjusted in that temporary worktree only from `10.0.303` to installed SDK `10.0.301`):

- `dotnet build Aml.slnx --no-incremental`: 0 warnings, 0 errors.
- `dotnet format Aml.slnx --verify-no-changes`: clean.
- `dotnet test --solution Aml.slnx --no-build`: total 2421 (+1), passed 2405, failed 0, skipped 16 (optional external model tests).
- Mutation check (temporarily exempting `EvidenceDetails.SameOrganizationNoCommonPeriod` in `IdentityDecisionPolicy.IsUnsettled` inside the temporary worktree): `ScoringRuleTests` failed 1 of 84 tests — the new row `Bands_thresholds_and_caps(["DobYear", "EmployerNoCommonPeriod"], "8", Review, null, [])` (`Expected (8, Review, null)`, `Actual (8, ProbableMatch, "SCORE_BAND_PROBABLE_MATCH")`).

## Questions

None.
