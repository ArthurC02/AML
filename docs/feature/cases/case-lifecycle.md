# Case lifecycle

How a Case is created, revised, resumed and reported as finished. The code starts at `CaseIntake` (create, re-analyse, resume) and `CaseService`, the only writer of a Case once it is created.
The rules it builds are in [case and explanation](../../domain/case-and-explanation.md); the jobs that do the work are in [jobs](jobs.md).

## States

- `CaseRecord.Accept` gives the Case after an analysis and recomputes its [status](../../domain/case-and-explanation.md#case-states). A `CaseRecord` in a state those rules exclude is not built.
- `currentRevision` is the latest accepted analysis, `effectiveRevision` the published one. Publication has no endpoint, and there is none to submit a decision.
- Queued, running and failed work is the job's status, never the Case's; a caller sees it as [`progress`](#progress).

## Revisions

- Every revision comes from a job: `ANALYZE_CASE`, `PIN_CASE_DOCUMENTS`, `LOOK_UP_JUDGMENTS` or `SEARCH_WEB`. Its input is gathered (`CaseInputGathering`), the texts are read (`CaseReading`), the pure `CaseAnalyzer` decides, `ExplanationBuilder` explains, and `CaseService` writes.
- **The number is allocated optimistically**: the Case's current revision + 1. The primary key of `case_analysis` rejects a number another analysis took, and `Case.AcceptAnalysis` writes the Case only while `current_revision` is the revision the change was made from.
- The analysis that lost the race is not written, since its input may be older than the winner's. Its job is deferred (`INPUT_SUPERSEDED`), so a lost race neither spends the retry budget nor dead-letters, and the next run reads the Case again.
- A revision and its input files are written in one transaction.

### Changes from the previous revision

- `RevisionChanges` compares with the effective revision. It leaves the [leaning's](../../domain/pair-result.md#leaning-of-a-review) own code out of the reasons it compares, since that code changes only the wording: a pair that gains or loses only a leaning shows no change; one whose row, reasons or result changed under it shows that change.

## Idempotency and late results

- A Case is keyed by `triggerEventId` + `subjectRef`. A create sent again answers the Case there is, `202` as the first time, and queues nothing, also when the first analysis failed: that Case goes on by [resume](#resume), and new files go to a re-analysis.
- The Case and its first `ANALYZE_CASE` job, whose payload is the files, are stored in one write: two creates at the same time store one Case with one job, and a create interrupted before that write stored nothing.
- Until that job wrote revision 1 the Case reads as `OPEN`, `currentRevision` 0, `progress` `RUNNING`, without an effective record and with an empty revision list; its report is `404`. A first analysis that fails for good leaves it so, `FINISHED` with the reason.
- **The newest files win.** A re-analysis takes the place of every earlier `ANALYZE_CASE` of the Case that did not succeed, waiting, running or dead: that job ends as `INPUT_SUPERSEDED` without its files, and one that is running can no longer write (`Job.SupersedeAnalyses`).

## Case-level result

A Case aggregates every pair result in its revision by precedence (a proposed default, approval pending):

```text
NOT_EVALUATED > HIT > REVIEW > NO_HIT > NOT_APPLICABLE
```

- **Trap:** the enum `ScreeningAssessment` is declared in the precedence order, lowest first, and the Case result is the maximum of the pair results. Reordering its values, or adding one out of place, changes Case results.
- Any candidate not evaluated (`notEvaluatedProfiles`) and any candidate row not read (`unreadCandidateRows`, 1-based lines of 案件資訊) makes the revision incomplete and its Case result NOT_EVALUATED: stored, not published. No pair result is ever NOT_EVALUATED, so the Case result alone says whether a revision is complete.
- A missing Profile file is not an input problem: that candidate is not evaluated.
- HIT and REVIEW pairs are listed individually; aggregation never hides a pair.
- A Case without candidates after a completed retrieval is NO_HIT; the retrieval scope is not recorded.
- One function words a result, `ResultLabels.Of`, with the [leaning](../../domain/pair-result.md#leaning-of-a-review) where there is one; write no other word table. Its switch has no discard arm on purpose, so that a new value without a label fails the build; do not add one. The leaning is decided once, by `AssessmentPolicy.Assess`, and carried from there.

## Progress

`progress` (`CaseProgress`), in the Case and its summary, is derived at each read and stored nowhere.

- The Case, whether a job of it is open and the job that failed are read by one statement (`Case.Standing`), so that `progress` never says `FINISHED` too early. The latest lookup and search runs are read before it, so that a run shown as completed has its revision in the Case shown with it.
- `notChecked` names what the revision records as not asked or not read and, of a `FINISHED` Case with a pair in REVIEW, a source never asked, with the reason. A source not needed because every pair was decided is not listed.
- The summary's `judgmentLookup` and `webSearch` are the latest runs' own, not the effective revision's: a run queued or failed shows, and so does one that wrote no revision.

## Resume

`POST /api/v1/cases/{caseId}/resume` goes on with whatever a `FINISHED` Case has not checked, and answers `202` when it queued work, else `200` with the Case as it is. `JobStore.ResumeAsync` checks and queues in one transaction, so two at once queue once.

| The Case | Resume |
|---|---|
| `RUNNING` | `200`, nothing queued |
| its last analysis failed | that `ANALYZE_CASE`, with the files it holds, gets a fresh retry budget |
| a page, news, a lookup or a search given up or failed that asking again may change (`CaseWorkflow.MayGoOnFrom`) | an `ANALYZE_CASE` of the latest input with those answers left out, after which the workflow asks each source as a new run; the runs before stay as they were |
| nothing of these | `200`: `SOURCE_NOT_CONFIGURED`, `NAME_NOT_SENT`, a legal person's lookup, a page refused or failed (name it again in a re-analysis) |

## The change feed

`GET /api/v1/cases/changes` lists the finishes after a cursor, oldest first. The caller keeps `cursor`, which every answer holds, and sends it next time as `after`. It carries no name and no `subjectRef`.

- **What a finish is**: the end of a job of the Case (`SUCCEEDED` or `DEAD_LETTER`) while no other job of it is `PENDING` or `RUNNING`, which is when `progress` turns `FINISHED`. It is a row of `case_finish`, written by the one statement `Case.Finish` in the transaction that ends the job, whatever ends it: the revision that completes its own `ANALYZE_CASE`, a completion, a failure, a reclaimed lease, a host stop.
- A Case that goes on, by a resume or a re-analysis, and finishes again is listed again. When a failed job ended it, `problem` says so and `result` is an earlier one.
- **Why no finish is skipped.** `finish_number` is one above the last. SQLite has one writer at a time, over all connections and processes, so the numbers become readable in their order, and a number rolled back was read by nobody and goes to the next. The write commits with a log sync ([group commit](persistence.md#group-commit)), so a power loss takes back no number a reader has seen.
- **Do not replace it by an identity column or a sequence**: a higher number can be committed first, and a reader would skip the lower one. A database with concurrent writers keeps the rule by the primary key: two that compute the same number collide, and the second runs again after the first committed.
- The row is stored because it cannot be derived: a job's `completed_at` is the application's clock, not the order of the commits, and a resume clears it.
