# 029 Review of handoff 027, handoff 028 and the corrected testing rule

## Goal

An independent read of what was merged after `e92f222` up to `30ddc68` and has had no reviewer outside the agents that
built and accepted it. The user asked for this review on 2026-11-30.

## Owner and status

Owner: Antigravity. Requester: Claude. Status: `built` on `antigravity/029-review-027-and-testing-rule`.

## Scope

May change: this file only (status and the Findings section). Read-only otherwise: no repo file, no branch, no push.

## Rules

1. Read `git diff e92f222 30ddc68 -- src tests docs`.
2. Handoff 027 (`src/Aml.Infra/Txt/TxtCaseReader.cs`, `TxtCaseReader.Profile.cs`) claims to move the Profile reading
   between two files of one partial class with no change of behaviour. Check that every removed line reappears
   unchanged, that no member changed its signature, accessibility or order of evaluation (static initializers that
   refer to one another across the two files included), that nothing was dropped or added, and that no member left in
   the first file is used by the second alone.
3. Handoff 028: every elapsed-time bound under `tests/` equals the one at `3de43ba`; the new comment beside the
   five-parse assertion is true of `HtmlExport.Parse`.
4. The testing rule in `docs/plan/poc-delivery-plan.md` (section Testing, the paragraph on elapsed-time assertions) as
   it is at `30ddc68`: each statement is true of the code at that commit and names nothing the code does not have.
5. A finding is a concrete defect: `file:line`, what is wrong, and an input or run that shows it. No style remarks.
   When there is none, say so plainly, and list what was checked.

## Tests

None added; the review may run `harness/verify.ps1 -Head` in a worktree of its own.

## Acceptance

The requester reads the Findings, checks each against the code, and hands every confirmed one to the owner of the file
concerned through a handoff of its own.

## Findings

### 1. `docs/plan/poc-delivery-plan.md:899` — the five-run busy-core result was measured on looser bounds (`e92f222`), not on `30ddc68`

- **What is wrong:** The paragraph states: *"On a development host with every core kept busy by another process, the suite ran five times with no failure (2026-11-30)."* That check was run at handoff 025 acceptance (`8460434`, merged at `e92f222`), when three of the thirteen bounds were wider (`CaseReaderWallClockTests.cs:36` at `28.785 s`, `NewsDigestWallClockTests.cs:30` at `22.935 s`, `ScreeningPolicyWallClockTests.cs:32` at `3.25 s`). Handoff 028 (`7808379`, merged at `30ddc68`) tightened those three bounds back to `10 s`, `15 s`, and `3 s` without rerunning the five busy-core runs. At `30ddc68`, the doc therefore attributes a loaded-host pass result to bounds that have not yet been run under that condition.
- **Evidence:** Compare `git show --stat e92f222` (records the five busy-core runs on `8460434`) against `git show --stat 30ddc68` (records only unloaded `verify.ps1` and the single-core five-parse check after tightening the three bounds). Rerunning the five busy-core suite runs on `30ddc68` (or removing/qualifying the claim until rerun) resolves the mismatch.

### Checked with no findings

- **Handoff 027 (`src/Aml.Infra/Txt/TxtCaseReader.cs`, `TxtCaseReader.Profile.cs`) — no findings:**
  - Exact line-multiset comparison of `e92f222:src/Aml.Infra/Txt/TxtCaseReader.cs` against `30ddc68:TxtCaseReader.cs` + `30ddc68:TxtCaseReader.Profile.cs` confirms 0 removed/altered lines; only 4 `using` directives, 2 blank lines, `namespace`, `public static partial class TxtCaseReader`, and outer braces were added.
  - No member changed signature, accessibility, or evaluation order. `KnownProfileKeys` (the only `static readonly` field in `TxtCaseReader.Profile.cs`) initializes purely from string literals and references no static field from `TxtCaseReader.cs` or `TxtCaseReader.News.cs`.
  - Checked all 77 member declarations left in `TxtCaseReader.cs` at `30ddc68`: none is used by `TxtCaseReader.Profile.cs` alone (`ByteOrderMark` moved with `ProfileExportText`; the only members shared with `Profile.cs` — `Unparseable`, `Ambiguous`, `Cells`, `IsNumberedRow`, and `Country` — are all also used in `TxtCaseReader.cs`).
- **Handoff 028 (`CaseReaderWallClockTests.cs`, `NewsDigestWallClockTests.cs`, `ScreeningPolicyWallClockTests.cs`) — no findings:**
  - All 13 `Elapsed` assertions across `tests/` at `30ddc68` match `3de43ba` character-for-character (`git grep -n Elapsed` exact sorted match, 13 of 13); `LegalStageCostTests.cs` is unchanged from `3de43ba`.
  - The comment at `tests/Aml.Tests/Unit/Extraction/CaseReaderWallClockTests.cs:23` (*"One parse per core: on one core the five parses can use five budgets in sequence."*) matches `HtmlExport.Parse` (`src/Aml.Infra/Html/HtmlExport.cs:44-57`, `SemaphoreSlim(Environment.ProcessorCount, Environment.ProcessorCount)` acquired before starting `CancellationTokenSource(ParseBudget)`).
- **Remaining statements in `docs/plan/poc-delivery-plan.md:899` — confirmed accurate at `30ddc68`:**
  - Collection name `Wall-clock bounded tests` matches `tests/Aml.Tests/Unit/WallClockBoundedTestCollection.cs:3`; `HtmlExport.Parse` matches `src/Aml.Infra/Html/HtmlExport.cs:46`; `LegalStageCostTests` uses the minimum over 15 interleaved passes and stays in the parallel run; the widening rule (*"widened only when the timed statement alone, not the whole test, takes more than a fifth of it"*) is consistent with all 13 bounds at `30ddc68`.
- **Verification run:** `powershell -File harness/verify.ps1 -Head` (SDK 10.0.303) returned `VERIFIED` (`build 24.2s`, `format 34.3s`, `test 21.1s`; `total 2433, passed 2417, failed 0, skipped 16`); `git diff --check e92f222 30ddc68 -- src tests docs` is clean.

## Questions

None open.
