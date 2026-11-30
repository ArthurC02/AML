# 026 Review of the merged changes 020 to 025

## Goal

An independent read of what reached `main` between `3de43ba` and `e92f222` without a reviewer outside the two agents
that built and accepted it. Three parts need it most:

1. The testing rule added to `docs/plan/poc-delivery-plan.md` (section Testing, the paragraph on elapsed-time
   assertions) in `e92f222`: written by the requester of handoff 025 and reviewed by nobody.
2. Handoffs 022 and 024 (`ExplanationBuilder.Comparison.cs`, `TxtCaseReader.News.cs`): marked accepted on the
   builder's own branch before the requester's acceptance ran. The requester reran the acceptance before merging; this
   is the second, independent read.
3. Handoff 025 (`8460434`): thirteen timed tests moved into the collection `Wall-clock bounded tests`.

## Owner and status

Owner: Antigravity. Requester: Claude (the user asked for this review, 2026-11-30). Status: `built` on `antigravity/026-review-merged-refactors`.

## Scope

May change: this file only (status and the Findings section). Read-only otherwise: no repo file, no branch, no push.

## Rules

1. Read `git diff 3de43ba e92f222 -- src tests docs`.
2. Handoffs 020 to 024 claim to move code between files of one partial class and change no behaviour. Check that:
   every removed line reappears unchanged, no member changed its signature, accessibility or order of evaluation, and
   nothing was dropped or added on the way.
3. Handoff 025: every test moved keeps its body and its bound; no assertion was weakened or removed; no test that
   asserts an elapsed time is left in the parallel run except `LegalStageCostTests`; the test count is unchanged
   (2,433).
4. The doc paragraph: each statement in it is true of the code at `e92f222`, and it names nothing the code does not
   have.
5. A finding is a concrete defect: `file:line`, what is wrong, and an input or run that shows it. No style remarks.
   When there is none, say so plainly.

## Tests

None added; the review runs nothing but may run `harness/verify.ps1 -Head` in a worktree of its own.

## Acceptance

The requester reads the Findings, checks each against the code, and hands every confirmed one to the owner of the file
concerned through a handoff of its own.

## Findings

### 1. `tests/Aml.Tests/Unit/Extraction/CaseReaderWallClockTests.cs:23` — `HtmlExport.ParseBudget * 4` fails on low-core hosts

- **What is wrong:** Handoff 025 dropped the `(Environment.ProcessorCount >= 5 ? 4 : 8)` multiplier, fixing the bound at `HtmlExport.ParseBudget * 4` (20 s). The low-core branch was not compensating for other tests sharing the cores: `HtmlExport.Parse` (`src/Aml.Infra/Html/HtmlExport.cs:44-51`) gates concurrent parses with `new SemaphoreSlim(Environment.ProcessorCount, Environment.ProcessorCount)` before starting each parse's 5-second `ParseBudget` timer, and this test runs five `Nested(200_000, ...)` parses in `Parallel.ForEach` inside the test itself. Running alone in `Wall-clock bounded tests` still serializes those five parses into `ceil(5 / ProcessorCount)` sequential 5-second waves: 10 s minimum on 4 cores, 15 s on 2 cores, and 25 s on 1 core — exceeding the 20 s bound.
- **Reproduced run:** Building `e92f222` in Release and running alone with `DOTNET_PROCESSOR_COUNT=1`:
  `Aml.Tests.exe -method "*Html_too_deep_or_spreading_into_too_many_cells_is_refused_not_read*"`
  fails deterministically at `CaseReaderWallClockTests.cs:23` with `took 00:00:25.1632793` (exit 1; total 1, failed 1). The prior `ParseBudget * 8` (40 s) bound passed.

### 2. Three elapsed-time bounds were weakened without meeting the widening condition

- **What is wrong:** Handoff 025 Rule 3 (and `docs/plan/poc-delivery-plan.md:899`) allows widening a bound only when the timed assertion's time alone exceeds one fifth of its bound, and keeps it unchanged otherwise. Three bounds were widened because the builder multiplied whole-process / whole-method / whole-theory runner durations (which include ~0.25–0.3 s of test-host startup, other assertions in the same method, or all theory rows combined) by 5 instead of measuring each timed assertion:
  - `tests/Aml.Tests/Unit/Extraction/CaseReaderWallClockTests.cs:36`: widened from `10 s` to `28.785 s` (nearly half of the 61 s regression cost it guards) by multiplying the whole method's runner duration (`5.757 s`, of which `~5.0 s` is the unrelated 5-second `ParseBudget` loop at lines 15–22) by 5. In the verified TRX run (`harness/verify.ps1 -Head`), the entire method took `5.508 s`, leaving `<= 0.51 s` for all remaining checks including the 40,000-label read at lines 34–36 (`< 1/20` of the original 10 s bound).
  - `tests/Aml.Tests/Unit/Screening/NewsDigestWallClockTests.cs:30`: widened from `15 s` to `22.935 s` by multiplying the combined runner duration across all four `[InlineData]` rows (`4.587 s`) by 5, even though the `Stopwatch` is per row. In the verified TRX run, the four individual rows took `0.030 s` (`digits`), `0.956 s` (`anonymised`), `1.104 s` (`triggers`), and `1.156 s` (`clauses`) — the slowest row is `< 1/12` of the original 15 s bound (far under 1/5 = 3 s).
  - `tests/Aml.Tests/Unit/Screening/ScreeningPolicyWallClockTests.cs:32`: widened from `3 s` to `3.25 s` from a runner total of `0.650 s` that included test-host startup (the same measurement method reported `0.277 s` and `0.299 s` for `NotesAgeWallClockTests` and `DocumentAgeWallClockTests`, whose actual TRX durations are `0.005 s` and `0.074 s`). In the verified TRX run, `unclosed_quotes_are_read_in_linear_time` took `0.332 s` (`~1/9` of the original 3 s bound, under 1/5 = 0.6 s).

### 3. `docs/plan/poc-delivery-plan.md:899` — the bound-sizing rule does not match the code at `e92f222`

- **What is wrong:** The added paragraph states: *"a bound is at least five times the test's time alone where that can be shown to hold, and is not widened otherwise."* At `e92f222`, both halves fail against the actual code:
  1. `CaseReaderWallClockTests.cs:23` (`HtmlExport.ParseBudget * 4` = 20 s) is under 5× its time alone (~5.5 s on 12 cores, ~3.6×; `< 1×` on 1 core) even though its comment (lines 11–12) establishes that the guarded runaway cost is minutes (well above 5×).
  2. The three bounds in Finding 2 (`28.785 s`, `22.935 s`, `3.25 s`) were widened even though each timed assertion alone runs at `< 1/9` to `< 1/20` of its prior bound.
- **Confirmed accurate in the same paragraph:** Collection name `Wall-clock bounded tests` matches `tests/Aml.Tests/Unit/WallClockBoundedTestCollection.cs:3`; non-parallel isolation holds in practice (0 overlapping cases in TRX between the 16 wall-clock test cases and the 2,417 other cases); and `LegalStageCostTests` uses the minimum over 15 interleaved passes and remains in the parallel run.

### Checked with no findings

- **Handoffs 020 to 024 (`src/` partial-class splits):** Exact line-multiset comparison of `3de43ba..e92f222` across `NewsModelReading.CourtOrder.cs`, `CaseWorkbook.News.cs`, `ExplanationBuilder.Comparison.cs`, `ExplanationBuilder.Summary.cs`, and `TxtCaseReader.News.cs` confirms every moved line reappears verbatim with unchanged signatures, accessibility, and evaluation order; only `partial`, `namespace`, `using` directives, and outer braces were added; no `static readonly` initializer references another static field across partial files.
- **Handoff 025 coverage, isolation, and test count:**
  - `powershell -File harness/verify.ps1 -Head` (SDK 10.0.303) returned `VERIFIED`: `total 2433, passed 2417, failed 0, skipped 16` (`build 24.2s`, `format 34.3s`, `test 20.1s`).
  - TRX timestamps confirm all 16 wall-clock test cases (12 methods, 13 assertions) ran strictly sequentially after all 2,417 other cases (`0` overlaps).
  - Full grep of `tests/` at `e92f222` confirms no other wall-clock elapsed-time assertion remains in the parallel run besides `LegalStageCostTests` (`StageReaderCaseTests.cs:113` uses `ManualTimeProvider`; remaining `WaitAsync`/`WaitOne`/`DateTime.UtcNow` checks are hang guards or timeout triggers).
  - Moved test bodies and copied helpers (`Article`, `On`, `Child`, `Customer`, `Profile`, `Item`, `Digest`) match `3de43ba` verbatim apart from the four bound changes and removed comments noted above.

## Questions

None open.
