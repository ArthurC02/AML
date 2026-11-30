# 025 Elapsed-time assertions must not fail because the suite is busy

## Goal

Keep the wall-clock guards for known runaway costs from failing only because the rest of the test suite is using the cores.

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `blocked`.

## Scope

May change: the seven test files in rule 1 and, if rule 2 is met by moving tests, new test classes beside them.

May not change: anything under `src/`; the inputs these tests build and every assertion in them other than the bounds rule 3 allows; `Unit/Screening/LegalStageCostTests.cs` (its time assertions are a design of their own: the minimum over 15 interleaved passes against a budget and a growth ratio, already made for a shared machine); the hang guards (`WaitAsync`, the 30 second waits) and everything on `ManualTimeProvider`. The testing rules in `docs/plan/poc-delivery-plan.md` are the requester's to update at acceptance.

## Rules

1. The thirteen assertions, by file and line at `161a11f`:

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

## Result

Only the timed methods move into seven adjacent wall-clock test classes; the remaining tests in the original classes
stay parallel. Three full-suite runs took 16.623 s, 16.937 s and 16.922 s (baseline about 16.5 s); an earlier full run
after the move took 17.242 s. The largest observed direct-run increase is 0.742 s, under the 5 s limit. Two staged
harness runs printed `VERIFIED`; their test phases took 21.2 s and 24.2 s. Every full run had 2,433 tests: 2,417
passed, 16 skipped, none failed.

Each method was run three times alone with `Aml.Tests.exe -method "*method_name*"`. Times below are the three
runner-reported durations on the isolated classes; theory methods include all their data rows.

| Assertion (161a11f line) | Test method | Alone (s, three runs) | Bound after |
|---|---|---:|---:|
| `Extraction/CaseReaderTests.cs:355` | `Html_too_deep_or_spreading_into_too_many_cells_is_refused_not_read` | 5.669, 5.757, 5.671 | `HtmlExport.ParseBudget × 4` (20 s) |
| `Extraction/CaseReaderTests.cs:374` | `Html_too_deep_or_spreading_into_too_many_cells_is_refused_not_read` | 5.669, 5.757, 5.671 | 28.785 s |
| `Extraction/PublishedDateTests.cs:186` | `A_deeply_nested_page_is_depth_checked_before_its_labels_are_read` | 0.675, 0.608, 0.686 | 5 s |
| `Extraction/PublishedDateTests.cs:232` | `A_long_line_opening_a_bracket_it_never_closes_is_read_quickly_and_states_no_date` | 0.339, 0.341, 0.351 | 5 s |
| `Identity/DocumentAgeTests.cs:101` | `A_huge_item_of_failing_mentions_is_read_in_linear_time_and_gives_no_hint` | 0.299, 0.267, 0.264 | 1 s |
| `Identity/NotesAgeTests.cs:210` | `Notes_with_many_dates_are_silent_and_read_in_linear_time` | 0.277, 0.266, 0.258 | 1 s |
| `Names/NameComparisonTests.cs:155` | `A_word_with_many_ambiguous_splits_or_too_many_letters_is_read_at_once` | 0.257, 0.257, 0.256 | 2 s |
| `Names/NameComparisonTests.cs:166` | `Text_far_longer_than_a_name_is_compared_on_its_first_256_characters` | 0.154, 0.158, 0.154 | 2 s |
| `Names/NameComparisonTests.cs:190` | `Many_aliases_or_a_long_article_cost_linear_time` | 0.266, 0.270, 0.274 | 5 s |
| `Screening/NewsDigestTests.cs:330` | `Hostile_text_is_read_in_bounded_time` | 3.715, 3.876, 4.587 | 22.935 s |
| `Screening/NewsDigestTests.cs:338` | `A_long_text_is_read_in_linear_time_with_capped_lists` | 0.842, 0.723, 0.706 | 5 s |
| `Screening/ScreeningPolicyTests.cs:656` | `a_clause_of_many_keywords_is_read_in_linear_time` | 0.494, 0.485, 0.490 | 3 s |
| `Screening/ScreeningPolicyTests.cs:666` | `unclosed_quotes_are_read_in_linear_time` | 0.650, 0.637, 0.634 | 3.25 s |

## Questions

- `CaseReaderTests.cs:355` takes 5.757 s, over one fifth of the required 20 s bound. Rule 4 fixes the bound at `ParseBudget × 4`; raising it to five times the measured time would violate that rule.
- `DocumentAgeTests.cs:101` takes 0.299 s, over one fifth of its 1 s bound. No comment or measurement establishes that the guarded regression cost exceeds 1.495 s, so the bound remains unchanged.
- `NotesAgeTests.cs:210` takes 0.277 s, over one fifth of its 1 s bound. No comment or measurement establishes that the guarded regression cost exceeds 1.385 s, so the bound remains unchanged.
