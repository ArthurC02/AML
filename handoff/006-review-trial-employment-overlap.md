# 006 Review trial: an independent review of the employment-overlap change

## Goal

Antigravity reviews the change built for handoff 001 without seeing anyone else's findings. The requester accepts 001
on its own at the same time; the two lists of findings are then compared, which measures whether Antigravity's review
adds to the review a commit already needs. The user agreed to this trial on 2026-11-29.

## Owner and status

Owner: Antigravity. Requester: Claude. Status: `blocked` (built in `3450c4f`; the requester's comparison is under
Result; the question under Questions is the user's).

## Scope

Under review: the diff `git diff 71f6d45 2628667` (14 files: `src/Aml.Core/Identity/`, `src/Aml.Core/Codes/`,
`src/Aml.Core/Shared/`, tests under `tests/Aml.Tests/`, three docs, and the status line of handoff 001, which is not
under review). The specification it was built from is
`handoff/001-employment-certain-overlap.md` as of `2628667` (`git show 2628667:handoff/001-employment-certain-overlap.md`).

May change: this file only (status and the Result section), on the owner's own branch.

May not change: every other file. Nothing under `samples/` is opened; the change and its tests use invented people only.

## Rules

1. Read `AGENTS.md` at the commit this file arrives with, the sections "Mental model in five facts", "Rules for
   changes" and "How work is done" (the `reviewer` role is the one played here).
2. Review the diff against the Rules and Tests tables of handoff 001. Look for: a rule in 001 the code does not
   implement or implements differently; a test row of 001 that is missing or would pass on the old code; an emitted
   code without a `CodeCatalog` entry; a doc of the three that states something the code does not do; a behaviour
   change 001 did not ask for.
3. Building and running tests is allowed (`dotnet build Aml.slnx --no-incremental`, `dotnet test --solution Aml.slnx`)
   in a checkout of `2628667`; nothing is committed from it but this file.
4. Do not read the requester's pane, the owner of 001's pane or any other review of this change.
5. Report only problems. Each finding has: `file:line` at `2628667`; the rule or test row of 001 it concerns; a
   concrete failing scenario (inputs and the wrong result) with invented values; severity (`wrong result`,
   `missing test`, `doc`, `unrequested change`). No finding is also a result: say so plainly.

## Tests

None: this handoff changes no code.

## Acceptance

The owner sets `taken` on starting, writes the findings under Result, sets `built` with the commit of this file, and
rings the requester. The requester, who has by then written down its own findings for 001, checks each of the owner's
findings against the code and records three counts under Result: findings confirmed, findings not confirmed, and
requester's findings the owner did not report. A finding is confirmed when its scenario reproduces at `2628667` with
the stated inputs (for `doc`: the doc line and the code line disagree as stated). The trial says nothing by one number alone; the counts go to the user with the two lists.

## Result

### Findings (owner)

1. **`tests/Aml.Tests/Unit/Scoring/ScoringRuleTests.cs:106-112` (and `:30`) — `missing test`**
   - **001 reference:** Tests, Decision table (`ScoringRule` `[Theory]`), row 3: `SAME_ORGANIZATION_NO_COMMON_PERIOD` → `out of the band (as today)`.
   - **Problem and failing scenario:** `ScoringRuleTests` never constructs or passes `EvidenceDetails.SameOrganizationNoCommonPeriod` (`SAME_ORGANIZATION_NO_COMMON_PERIOD`). Line 30 defines `EmployerUnsettled` with `EvidenceDetails.DifferentOrganization`, and line 111 only tests `["DobYear", "EmployerUnsettled"]`. For an invented pair otherwise fit for row 4 (Name, Gender, Nationality `Exact`; `DateOfBirth` year-only support `DobYear` = +8; no Document; `Employment` = `new(EvidenceGroup.Employment, Direction.Neutral, ComparisonStatus.Uncertain, Strength.None, EvidenceDetails.SameOrganizationNoCommonPeriod)`), a regression that exempts `SAME_ORGANIZATION_NO_COMMON_PERIOD` alongside `SAME_ORGANIZATION_POSSIBLE_PERIOD` (e.g. exempting all `SAME_ORGANIZATION_*` details) makes `ScoringRule.Identity` return `Total = 8, Band = IdentityBand.ProbableMatch, Threshold = "SCORE_BAND_PROBABLE_MATCH"` instead of `Band = IdentityBand.Review, Threshold = null`, while every test in `ScoringRuleTests` still passes.

### Verification

Checked `git diff 71f6d45 2628667` against `2628667:handoff/001-employment-certain-overlap.md` and built/tested in a temporary detached worktree at `2628667` (removed afterwards; local `global.json` adjusted in that temporary worktree only from `10.0.303` to installed SDK `10.0.301`): `dotnet build Aml.slnx --no-incremental` 0 warnings/0 errors; `dotnet format Aml.slnx --verify-no-changes` clean; `dotnet test --solution Aml.slnx --no-build` total 2420, passed 2404, failed 0, skipped 16 (optional external model tests). No `wrong result`, `CodeCatalog`, `doc`, or `unrequested change` findings.

### Comparison (requester, 2026-11-29)

The requester's own findings were written down before this Result was read. It found no wrong result either, and the
same missing scoring row.

| Count | Value |
|---|---|
| owner's findings confirmed | 1 of 1 (`ScoringRuleTests` has no row with `SAME_ORGANIZATION_NO_COMMON_PERIOD`; the behaviour is covered one layer away by the policy theory, which the finding does not say) |
| owner's findings not confirmed | 0 |
| requester's findings the owner did not report | 1 at the edge of rule 2 (two doc lines changed that 001 did not list, both agreeing with the code); 3 outside what rule 2 asks for (a doc row reworded with the same meaning, a duplicate of `PartialDate.EarliestDay`, the built report naming no changed tests) |

The owner followed the handoff: own branch, `taken` then `built`, a temporary worktree removed afterwards, nothing
changed but this file. It did not ring the requester when built. One change with one finding is too little to judge a
reviewer by.

## Questions

- Open, for the user: Antigravity's role after this trial (`AGENTS.md`, "Who does what" says "on trial").
