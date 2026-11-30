# 028 Four elapsed-time bounds back to what they were

## Goal

The review of handoff 025 (handoff 026, Antigravity, `6afaedb`) found four bounds changed against that handoff's own
rule, one of them through the requester's mistake. Put the four back as they were at `3de43ba`.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `built`.

Implementation: `7808379`. All 13 assertion lines match `3de43ba`. With `DOTNET_PROCESSOR_COUNT=1` the targeted
test failed on `83043df` (25.134 s against the 20 s bound) and passed with the restored bound. The staged harness
printed `VERIFIED`: 2,433 total, 2,417 passed, 16 skipped, 0 failed. Independent review found no defects.

## Scope

May change: `tests/Aml.Tests/Unit/Extraction/CaseReaderWallClockTests.cs`,
`tests/Aml.Tests/Unit/Screening/NewsDigestWallClockTests.cs`,
`tests/Aml.Tests/Unit/Screening/ScreeningPolicyWallClockTests.cs`, this file. Based on the commit that carries this
file.

May not change: `src/`, any other test, the collection, any doc.

## Rules

1. `CaseReaderWallClockTests.cs`, the five parallel parses: the bound is again
   `HtmlExport.ParseBudget * (Environment.ProcessorCount >= 5 ? 4 : 8)`. Handoff 025 rule 4 took the second factor
   away believing it made room for other tests; it does not. `HtmlExport.Parse` lets one parse a core run, each cut at
   `ParseBudget`, so five parses take `ceil(5 / cores)` budgets one after another: 25 s on one core, over the 20 s
   bound. The comment beside the assertion says this instead of naming other tests.
2. `CaseReaderWallClockTests.cs`, the 40,000 labels: 10 s again (was made 28.785 s).
3. `NewsDigestWallClockTests.cs`, `Hostile_text_is_read_in_bounded_time`: 15 s again (was made 22.935 s).
4. `ScreeningPolicyWallClockTests.cs`, the bound made 3.25 s: 3 s again.
5. The three of rules 2 to 4 were widened from the time of a whole test, a whole theory or a whole process; handoff
   025 rule 3 meant the timed statement alone, and each takes less than a ninth of its old bound (026's findings).
   Nothing else changes: no body, no input, no other bound.

## Tests

No test added. The four assertions above are the change.

## Acceptance

1. `git diff 3de43ba <built> -- tests` shows no bound expression that differs from `3de43ba`'s, in any of the
   thirteen assertions.
2. `DOTNET_PROCESSOR_COUNT=1` and the test executable with
   `-method "*Html_too_deep_or_spreading_into_too_many_cells_is_refused_not_read*"`: passes (it fails at the commit
   this file is based on).
3. `harness/verify.ps1 -Head` prints VERIFIED, 2,433 tests in total, none failed.

## Questions

None open.
