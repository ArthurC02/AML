# Page Store and Collection on GCP

How pages, their unfinished work and the collected court judgments are kept in Cloud Storage and worked off by Cloud Tasks, so that nothing is lost at any stop.
Code: `CloudDocumentStore` (`Infra/PublicTextReading/GoogleCloud/Documents/`), `DocumentWork` and `DocumentSweeper` (`Services/PublicTextReading/Documents/`), `JudgmentCollector`.
After a change here run what holds it: `DocumentStoreRulesTests` (the port's rules, shared with the SQLite store), `CloudDocumentOrderTests`, and the model `harness/models/DocumentMarkers.tla` by `harness/check-models.ps1`.

## State

| State | Where | Why there |
|---|---|---|
| A page: its status, the job it is under, kept or transient, its text and reading | one object a page, `documents/<documentId>.json`, changed only under its generation | the status changes and must be read back at once; a BigQuery row is neither cheap to change nor quick to read |
| A page's work not finished | its marker, an empty object `pending/<documentId>`; the marker's generation is the work, and names its task | one listing shows every piece of work left, and is enough to make its task again |
| When a transient page is due to go | an empty object `transient/<latest request>-<documentId>`, written before the page; and the page object's `customTime`, its latest request | the bound is one listing of the names up to it, whatever the number of pages |
| When a site may next be asked | one object a site, `sites/<SHA-256 of its host and port>`, changed only under its generation | the turns of every instance that fetches ([page reading](../public-text-reading/page-reading.md)) |
| How far the collection has come | one object, `judgments/progress.json`, changed only under its generation | the collection goes on from it, and a lookup tells it |
| Facts of kept pages | BigQuery ([fact store](fact-store.md)) | queried by person and name |
| A fetch to run | a Cloud Tasks task | retried, rate-limited and delivered with no process waiting |

- A transient page never reaches BigQuery.
- **A save is refused** when the page is under another job, or was requested anew since the page was read: a fetch begun before a page was removed is not stored for the same day's next request. The SQLite store checks the job alone, so it has that window.
- **A change refused because another landed first** is made again on the page as it then stands, `CloudDocumentStore.Tries` times at most. A refused write is first read back: a request whose answer was lost is sent again and refused by its own first landing, and the same bytes there are that write.
- **Every write made through `GoogleApi` must be one whose repeat is harmless or refused**: a request is sent again after a transport failure, 408, 429 or 5xx, so a write that did land can be sent twice.
- Every write is a whole object, so a page made kept, written without `customTime`, has none, and the bucket's rule for `customTime` never deletes it.

## The marker law

**A page with a step left always has a marker listed**, in whatever order a submit, the sweep, tasks and the transient bound meet.

New work (a page requested, requested anew, or made kept after it was read) writes a new marker, then the page naming it, then its task. Making a page kept while it is `PENDING` is no new work. The law rests on when a marker may go:

- only once its work was claimed, that is the page names it, and the page has no step left or is gone since (removed at its bound, so nothing can still write it for this marker);
- only at its own generation, so a newer marker stays. A marker written over by a newer one is no longer there, and its task does nothing;
- a task whose marker the page does not name first makes the page name it, under the page's generation. That refuses the write of whoever wrote the marker, should it still come, which then marks its work anew;
- with no page there is no generation to refuse that write by. The task answers `DOCUMENT_NOT_WRITTEN` and is tried again, and the marker stays a week: the sweep's one day (`DocumentReceiver.MaxAge`) and `CloudDocumentStore.AbandonedAfter` beyond it, longer than any process that could still write the page lives.

## The task

- **Its body** is the page id and the marker's generation, with who asked for the usage line. It says nothing of what to do, which the page shows. Its name is the first two, so the same work never has two tasks.
- **Its steps, in an order whose every prefix is harmless**, each skipped when done, so a repeated delivery changes nothing: fetch and read; save the page under its generation; if the page is kept, append its facts and mark it `factsAt`; delete the marker. A transient page made kept after it was read has only the facts left. A withdrawn judgment's are: remove the facts, delete the object, delete the marker.
- **Answers** (`DocumentWorkEndpoints`), by the status alone: `503` for an attempt to be made again, `200` for work done or given up, and `200` with a warning for a body that is no order, which would only come again.
- **The last attempt** stores the page `FAILED`, as a dead-lettered job does. An attempt ends at `Batch:Timeout` (`TIMEOUT`), at least 30 s before the queue stops waiting (10 minutes). Facts that fail never fail their page: it stays `READ` with its marker.
- **An attempt cut off because the instance stops** answers `503`. The queue counts it, unlike the job table, and the next one goes on from the step the last one ended.

## The sweep

`DocumentSweeper`, called every five minutes (`POST /internal/sweep`), removes the transient pages past the [bound](page-requests.md#the-transient-bound), then lists the markers.

- **A marker older than the grace** gets its task created again, reading no page; the name refuses it where the task exists.
- **Only a marker older than a day** has its page read: one still `PENDING` is stored `FAILED` with `LEASE_EXPIRED`; facts still due get their task again, and so does a judgment not yet read, for a week; a page with nothing left has its marker deleted.
- An object under `pending/`, or under `transient/` past the bound, whose name ends in no page id is left alone and counted (`skipped`).
- **Cloud Tasks keeps a task's name taken for up to 24 hours after the task ended**, so work whose task spent its attempts gets another only then: facts that kept failing are written up to a day late.
- **A transient page is deleted before its `transient/` object**, so that a stop between leaves only the empty object; an object of an earlier request of the page is left to its own turn. Should the object be gone before the page, the bucket's lifecycle rule deletes the page by its `customTime`.

**The grace** (`IDocumentTasks.StrandedAfter`, 5 minutes) must stay above the longest a submit takes from its marker's landing to its page's: 30 s for the marker's answer, three sendings of the page of 30 s each, each waiting up to 30 s for a token, and 1.2 s between them, 211.2 s in all. A process that stood still longer writes the page, sees that the grace has passed, and marks the work anew under a new name; if it stops before that, its first marker is still listed and the page is stored `FAILED` after a day. Only one that went on after more than a week, and then stopped between those two writes, would leave a page unlisted.

## Collection

How [court judgments](../public-text-reading/court-judgments.md) are collected; what is collected and when a day is covered are there.

- **Schedule**: `POST /internal/collection` on `search`, at a quarter past each hour from 00:15 to 06:15 in Taipei. The first call of a night submits the day's changes, the later ones go on where one stopped; the last, with the source closed, only sees what has been read, so a night's judgments count as covered the same morning.
- **Limit**: a run ends after `JudgmentCollector.Budget` (4 minutes), below the scheduler's 5.
- **Progress**: of two runs at once, one stops, since the progress object changes only under its generation.
- **Work of one judgment**: a page object with the marker `pending/judgment-<id>` and a task in a second queue, `aml-judgments`, under the same marker law. It asks no language model.
- **Why a second queue**: the source is closed 18 hours a day, so a task spends most attempts at a closed source. It gets 100 (`DocumentWork.JudgmentAttempts`, equal to the queue's `max_attempts`), 5 minutes to an hour apart: about four days. In the pages' queue they would fill the backlog alert and stand before a page someone waits for.
- **A closed source** is answered `429` and not `503`, because the alert on 5xx would take the closed hours for a failure of the service. It never fails a judgment.
- **A judgment is due** when it is new, `FAILED`, or was fetched before the end of the day its change is listed for; one fetched since already has the change.
