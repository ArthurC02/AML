# Jobs

The durable job table and the workflow that moves a Case from source to source. The code starts at `JobDispatcher` (`Services/Jobs/`) and `CaseWorkflowJob.After` (`Services/Cases/`).
The order of the sources is a rule of [source admission](../../domain/source-admission.md#order-of-the-sources); the transactions are in [persistence](persistence.md).

## Job types

| Type | Queued by | What it does |
|---|---|---|
| `ANALYZE_CASE` | a create, in the Case's transaction; a re-analysis; a [resume](case-lifecycle.md#resume) | analyses the files sent, or for a resume the latest input; its revision and its own completion are one write |
| `PIN_CASE_DOCUMENTS` | every revision that leaves a page of the Case's URLs being read or its news not read, in the revision's transaction | waits for those pages and that news ([received URL](../public-text-reading/received-url.md#a-cases-urls)) |
| `ADVANCE_CASE` | every revision whose next step is a lookup or a search, in the revision's transaction | queues that run; writes no revision |
| `LOOK_UP_JUDGMENTS`, `SEARCH_WEB` | `ADVANCE_CASE`, in the transaction that stores the run | [the judgment lookup](../public-text-reading/court-judgments.md#the-judgment-lookup-of-a-case), [the grounding search](../search/grounding-search.md#the-search_web-job) |
| `FETCH_PAGE` | receiving URLs or keeping a search's pages, for each page that needs a fetch | [fetches and reads one page](../public-text-reading/received-url.md); the only type with no Case |

- An `ANALYZE_CASE`'s payload is the customer's whole input, stored unmasked, so the write that makes the job `SUCCEEDED` clears it. A dead one keeps it for the resume, until newer files replace it. The other types' payloads hold no customer data and stay.
- Each host runs the types it has the services for, from its own job table: the platform `FETCH_PAGE` only; the bank host the Case's, `FETCH_PAGE` only without `Platform:Url`, `SEARCH_WEB` with a provider or `Platform:Url`, and `LOOK_UP_JUDGMENTS` only with `Platform:Url`. A job of a type the host does not run is dead-lettered at once (`JOB_NOT_ON_THIS_HOST`), so two hosts must not share one database file.
- No answer of the API shows a job: what a Case waits for or failed at is its [`progress`](case-lifecycle.md#progress).

## The Case's workflow

`CaseWorkflowJob.After` gives each revision the one job of its next step, written with it: `PIN_CASE_DOCUMENTS`, `ADVANCE_CASE` or none.

- `ADVANCE_CASE` does nothing when the Case has a newer revision, whose own job goes on. Otherwise it queues the lookup or the search with its own job id as the run's id, so a repeated attempt starts none twice.
- **Waiting for a source** (`SourceWait`). A lookup or a search whose source is unavailable is deferred, no attempt spent, until `CaseWorkflow:MaxWaitHours` after the run was asked for.
  - Each pause is half of the time already waited, at least `Batch:RetryDelay`, at most 10 minutes and never past the bound.
  - A provider that said when to ask it again is not asked before that time, the bound excepted; a shorter time it names changes nothing, since a spent daily quota may come with a second or none.
  - At the bound the source is asked once more, and if it is unavailable then it is written as not asked, with the reason, and the Case goes on.
- A lookup or search that ends dead-lettered (refused, timed out) ends the Case at that step, with its result standing and the reason in `progress`. Nothing starts it again by itself; a resume goes on from there.
- A source the host has no configuration for is passed over. The Case's pages are read either way.

## Handlers and outcomes

- Each owner of a job type registers its `IJobHandler` where its host composes it and translates its own exceptions; the dispatcher names none. A handler answers one `JobOutcome`: `Retry` spends the attempt, `Defer` gives it back and never dead-letters.
- A handler reads its payload with `JobPayload.Read`, inside the attempt, and calls `JobAttempt.BeforeWrite`, the lease renewal, just before a write.
- **A stop cannot be told from another cancellation**: while the host is stopping, any cancellation releases the job and gives the attempt back, a handler's own deadline at that moment included. Any other fault during a stop is recorded and spends its attempt.
- An outcome that cannot be written, a completion included, is a warning, and the job returns when its lease expires; after its last attempt it dead-letters (`LEASE_EXPIRED`) with its output stored.
- Before each claim every handler's upkeep runs: `PageFetcher` queues the jobs of pages left `PENDING` without one.

## Controls

The settings, their defaults and the order they must keep are `BatchOptions` and its `Validate`, checked at the start.

- **A job past `Batch:Timeout` writes no revision.** The language-model calls take the job's token.
- **Durability.** The submit and every end of a job are durable; a job's other writes commit without a log sync ([group commit](persistence.md#group-commit)). After a power loss the newest of them may be gone and the job runs again; one on its last attempt is dead-lettered (`LEASE_EXPIRED`) and needs a resume.
- **Repair by an operator** is the Case's resume. A dead search, lookup or page job is not run again; the Case asks again as a new run.
- **Missing stage answer.** When a configured stage model's answer is missing on any raised condition and the job has attempts left, `CaseService` writes no revision and the job is retried with `STAGE_NO_ANSWER` (`CaseAnalysis.StageAnswerMissing`); a spent language-model budget is a missing answer too. The last attempt writes the revision with the indicator, and the job succeeds: a model that is down leaves a revision a reviewer can see, not a `DEAD_LETTER`.
- **Platform unavailable.** An `ANALYZE_CASE` waits for no platform: its first attempt writes the revision from what the bank holds, the pages `PENDING` and the news not read marked `STAGE_NEWS_NOT_READ` (`CaseReading`), and that revision's `PIN_CASE_DOCUMENTS` reads both later. A lookup's or a search's own re-analysis is retried. A platform that refuses the request itself ends the analysis as a dead letter.
- **Workers and models.** With the ONNX models configured, a Case's news is read on the processor. More workers help only while the running jobs mostly wait on the language model; once the processor is saturated they add no throughput, and an attempt that passes `Batch:Timeout` is retried.

### Waiting for pages

`CaseDocuments:*` is for a Case's URLs, pages a caller supplied and that are kept; `Search:*` is for a search's own pages, held for a bounded time (`DocumentWaits`).

- `MaxWaitMinutes`: how long after the page was asked for the job waits for it, each page by its own time. When none is within it, the pages `PENDING` are `DOCUMENT_NOT_SETTLED` and the job pins the rest. News not read, with no page pending, is waited for as long from its revision's time, then tried once more.
- `DocumentWaitSeconds`: how long one attempt waits before it defers itself. Whole seconds, at most half of `Batch:Timeout` and at most 300, the most `getDocuments` takes.
- With a search wait, `Search:MaxQueries` is at most 50: 50 queries × 10 results is the 500 distinct ids one read with a wait takes. 0 seconds turns the wait off and lifts that bound.
- `SearchOptions.Validate` also checks that a run ends within the platform's [transient bound](../platform/page-requests.md#the-transient-bound).
- In the one-application mode the wait holds a worker while the pages' own jobs need one: with `Batch:MaxWorkers` 1, use 0.

## Checkpoint

A retry after a crash or a failed completion write finds the work stored:

- `ANALYZE_CASE`: its revision and its completion are one write, under its lease, so it is run again only when it wrote nothing.
- `SEARCH_WEB`: a run already `COMPLETED` is answered with its stored Case and revision. Otherwise its write intent decides (`search_run.write_intent`, `Search.SaveWriteIntent`):
  - Before the job writes a revision it saves the Case revision it read and the files it is about to write, by name and SHA-256, with those earlier attempts announced. Each found file names its run (`searchId`) and no client can send one, so no other work's revision holds a file of that name and hash.
  - Every later attempt first looks at the revisions after the intent's basis, earliest first: the first whose lineage holds any of its files is the run's, and the attempt writes none and records that one, whatever replaced the input or changed the pages since.
  - Finding none, it works as a first attempt does, except that, while the Case is at the revision an earlier attempt announced its write on, it always writes one, `網頁搜尋.json` at least: that attempt may only stand still, and its write, made after all, is then refused.
- `LOOK_UP_JUDGMENTS`: the lookup's result in the input names the run, so the revision it wrote is found by it.
- `PIN_CASE_DOCUMENTS` and `ADVANCE_CASE`: each names the revision that queued it and stops when the Case has a newer one, whose own job goes on.
- `FETCH_PAGE`: a page the job already stored `READ` or `REFUSED` is its result.

## Idempotency keys

Unique across the job table, `<type>:<key>`:

- `ANALYZE_CASE`: the job id, so never a repeat; that a create sent again queues nothing is [the Case's own key](case-lifecycle.md#idempotency-and-late-results).
- `ADVANCE_CASE` and `PIN_CASE_DOCUMENTS`: `{caseId}:{revision}`, one a revision.
- `SEARCH_WEB` and `LOOK_UP_JUDGMENTS`: the run's id, which is its `ADVANCE_CASE` job's id.
- `FETCH_PAGE`: `{documentId}:{UTC date}`.

## Error codes

What each code means is its entry in the code catalog (kind `JOB_ERROR`). What the job then does:

- **Dead-lettered at once:** `INVALID_PAYLOAD`, `JOB_NOT_ON_THIS_HOST`, `INVALID_INPUT`, a platform that rejected the request, an `ANALYZE_CASE` whose files newer ones replaced (`INPUT_SUPERSEDED`).
- **Deferred, no attempt spent:** an analysis overtaken by a newer revision (`INPUT_SUPERSEDED`), pages being fetched within their wait (`SEARCH_DOCUMENTS_PENDING`, `CASE_DOCUMENTS_PENDING`), and `LIST_CHANGING` of an `ANALYZE_CASE`, without a bound of its own: the Case goes on once the import ends.
- **Deferred while waiting for a source, else retried:** `PLATFORM_UNAVAILABLE` (a `PIN_CASE_DOCUMENTS`, a lookup, a search), `SEARCH_PROVIDER_FAULT` (the provider refused this host, not the query, so an operator must fix the settings; retried once a query was answered).
- **Retried, then dead-lettered:** `TIMEOUT`, `EXCEPTION:<type>`.
- **Retried, never dead-lettered**, since the last attempt stores what it has: `STAGE_NO_ANSWER` (with the indicator); of a `FETCH_PAGE`, `HTTP_STATUS:<n>`, `ROBOTS_UNAVAILABLE` and `UNREACHABLE` (the page `FAILED`).
- **Dead-lettered on the last attempt:** `LEASE_EXPIRED`; `RELEASE_LIMIT`, interrupted by host stops more than `Batch:MaxReleases` times with its attempts spent.
- `INVALID_INPUT` comes only from what the job adds to the files, since the create checks them first. `CaseInputException` also covers the failures a layout mismatch causes (`CaseExport.ReadOrMalformed` over `ProfileExportReader.IsUnreadable`); an exception outside that set is a fault of the reader.

## Job claim

The claim is one optimistic `UPDATE` (`Job.Claim`): one affected row means the worker owns the job. Every later write requires `status = 'RUNNING'` and the lease owner; zero rows means the lease passed on, and the job stops or its outcome is only warned about.

- **A new `lease_owner` for every claim round** (machine name and a GUID), so that an attempt whose lease expired and that the same process claims again is shut out like any other worker.
- **No cancellation token** on the claim and the writes of a job's outcome: a claim cancelled after its commit would leave jobs `RUNNING` with no task to run or release them, and a stopping host must record work already stored. A claimed job's task is started without the token too, or it would never give its worker slot back.
- A reclaimed job waits `Batch:RetryDelay` before it is due, because it may be the job that crashed its worker and would else take the next one down at once.
- A stop takes back the interrupted attempt only `Batch:MaxReleases` times; a resume resets that count with the attempts.
- Known limit: many concurrent workers cause wasted claims.
