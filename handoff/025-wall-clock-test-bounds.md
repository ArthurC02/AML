# 025 Elapsed-time assertions must not fail because the suite is busy

## Goal

`harness/verify.ps1` sometimes reports FLAKY, and on 2026-11-30 failed outright, on a unit test that asserts an elapsed
time: `PublishedDateTests.A_deeply_nested_page_is_depth_checked_before_its_labels_are_read(depth: 5000)` took 5.07
seconds against its 5 second bound in both the run and the rerun, while the suite's other tests and other work shared
the cores. Alone it takes 0.56 seconds. Thirteen assertions in the unit tests compare a `Stopwatch` time with a bound;
each guards one known runaway cost, and several bounds sit close under that cost (comments beside them give it: 13
seconds, 61 seconds, "seconds"), so the bounds cannot simply be widened. After this handoff these tests no longer share
the cores with the rest of the suite, and their bounds still catch what they were written for.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `ready`.

## Scope

May change: the six test files of rule 1 and, if rule 2 is met by moving tests, new test classes beside them.

May not change: anything under `src/`; the inputs these tests build and every assertion in them other than the bounds
rule 3 allows; `Unit/Screening/LegalStageCostTests.cs` (its time assertions are a design of their own: the minimum over
15 interleaved passes against a budget and a growth ratio, already made for a shared machine); the hang guards
(`WaitAsync`, the 30 second waits) and everything on `ManualTimeProvider`. The testing rules in
`docs/plan/poc-delivery-plan.md` are the requester's to update at acceptance.

## Rules

1. The thirteen assertions, by file and line at `161a11f` (under `tests/Aml.Tests/Unit/`):

   | File | Lines | Bound today |
   |---|---|---|
   | `Extraction/CaseReaderTests.cs` | 355, 374 | `HtmlExport.ParseBudget` × 4 (× 8 under five cores), 10 s |
   | `Extraction/PublishedDateTests.cs` | 186, 232 | 5 s, 5 s |
   | `Identity/DocumentAgeTests.cs` | 101 | 1 s |
   | `Identity/NotesAgeTests.cs` | 210 | 1 s |
   | `Names/NameComparisonTests.cs` | 155, 166, 190 | 2 s, 2 s, 5 s |
   | `Screening/NewsDigestTests.cs` | 330, 338 | 15 s, 5 s |
   | `Screening/ScreeningPolicyTests.cs` | 656, 666 | 3 s, 3 s |

2. The tests holding them run in one test collection with parallelization disabled (one
   `[CollectionDefinition(..., DisableParallelization = true)]`, named for what it is), so that none of them is timed
   while other tests of the suite use the cores. Either a class joins the collection whole, or its timed tests move,
   unchanged, to a class of their own beside it: choose by class so that the suite's test time grows by no more than 5
   seconds on the development host, and state the choice and both times in the Result.
3. A bound stays as it is unless the test, run alone (the test executable with `-method`, three runs, the largest),
   takes more than a fifth of it. Such a bound may be raised to five times that time, and only if the cost it guards
   stays above the new bound: the comment beside the test, or a run with the guard taken out, shows it. Where that
   cannot be shown the bound stays and the test is named under Questions.
4. The multiplier for few cores at `CaseReaderTests.cs:355` and its comment about other tests sharing the cores go
   once the test no longer shares them: the bound becomes `HtmlExport.ParseBudget` × 4.
5. No test is removed or skipped; no input is made smaller.
6. A `## Result` part is added to this file: for each of the thirteen, the time alone and the bound after the change;
   the suite's test time before and after.

## Tests

No new test.

| Check | Expected |
|---|---|
| each class or test of rule 1 | carries the collection of rule 2 |
| each of the thirteen, alone | passes; time in the Result, at most a fifth of its bound unless named under Questions |

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED with the test count unchanged (2,433 total). The requester
then runs the whole suite five times while another process keeps every processor core busy, and no run has a failed
test; and adds the rule to the testing rules (an elapsed-time assertion lives in the non-parallel collection and its
bound stays under the cost it guards).

## Questions

None.
