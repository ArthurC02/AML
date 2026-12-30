# Pipeline, API and Batch

How a Case is created, analysed, served and stored. What a Case is, and the rules of its revisions, states and explanation, have their home in [case and explanation](../domain/case-and-explanation.md); this document says how they are built.

## Case management

### Case lifecycle

[Case states](../domain/case-and-explanation.md#case-states) and complete and incomplete [revisions](../domain/case-and-explanation.md#revisions): `CaseRecord.Accept` gives the Case after an analysis, its status recomputed with the rules of the [hard conflict gate](identity-adjudication.md#hard-conflict-gate), the [match weight](identity-adjudication.md#calibration-weight) and the pages the Case named (`CaseAnalysis.DocumentsNotRead`) for `CLOSED`; `CaseAnalysis.IsComplete` tells a complete analysis by its Case result (`CaseAnalysis.CaseResult`). A `CaseRecord` in a state those rules exclude is not built. Queued, running and failed work is the job's status ([durable batch execution](#durable-batch-execution)).

### Version model

- `CaseService` is the only writer of Case state. `currentRevision` is the latest accepted analysis, `effectiveRevision` the effective one; publication has no endpoint.
- Every revision comes from a job: `ANALYZE_CASE` (the first analysis, a re-analysis by `POST /api/v1/cases/{caseId}/analyses`, a [resume](#resume)), `PIN_CASE_DOCUMENTS`, `LOOK_UP_JUDGMENTS` or `SEARCH_WEB` ([job types](#durable-batch-execution)); which source follows a revision: [the Case's workflow](#the-cases-workflow).
- A revision is the Case's current revision + 1, allocated optimistically: the primary key of `case_analysis` rejects a number another analysis already took. The analysis that lost is not written, since its input may be older than the winner's: its job is deferred (`INPUT_SUPERSEDED`), so a lost race neither spends the retry budget nor dead-letters, and the next run reads the Case again.
- A revision and its input files are written in one transaction ([atomic writes](#atomic-writes)). `Case.AcceptAnalysis` writes the Case only while `current_revision` is the revision the change was made from, and the primary key refuses a taken revision number, so a late result never moves it.

### Idempotency and late results

A Case is keyed by triggerEventId + subjectRef. A create sent again answers the Case there is, `202` as the first time, and queues nothing, also when the first analysis failed: that Case goes on by [resume](#resume), and new files go to a re-analysis.

The Case and its first `ANALYZE_CASE` job, whose payload is the files, are stored in one write, so two creates at the same time store one Case with one job, and a create interrupted before that write stored nothing. Until the job wrote revision 1 the Case reads as `OPEN`, `currentRevision` 0, `progress` `RUNNING`, without an effective record (`view=summary`: the conclusion 尚未分析) and with an empty revision list; its report is `404`. A first analysis that fails for good leaves it so, `FINISHED` with the reason.

### Case-level result

Proposed default, approval pending ([open questions](../plan/open-questions.md#identity-policy)). A Case aggregates every pair result in its revision by precedence:

```text
NOT_EVALUATED > HIT > REVIEW > NO_HIT > NOT_APPLICABLE
```

- Any candidate not evaluated (`notEvaluatedProfiles`) and any candidate row not read (`unreadCandidateRows`, 1-based lines of 案件資訊) makes the revision incomplete and its Case result NOT_EVALUATED: stored, not published. No pair result is ever NOT_EVALUATED, so the Case result alone says whether a revision is complete.
- HIT and REVIEW pairs are listed individually; aggregation never hides a pair.
- A Case without candidates after a completed retrieval is NO_HIT; the retrieval scope is not recorded ([explainability](identity-adjudication.md#explainability)).
- The enum `ScreeningAssessment` is declared in the precedence order, lowest first, and the Case result is the maximum of the pair results, so reordering its values or adding one out of place changes Case results.
- `ResultLabels.Of` has no discard arm on purpose, so a new `ScreeningAssessment` value without a label fails the build (CS8509).

### Decision records

The rules: [case and explanation: decision records](../domain/case-and-explanation.md#decision-records). An imported decision (`ImportedDecision`) is read from the input files; there is no endpoint to submit decisions ([decisions: identity and identification](../decisions.md#identity-and-identification)).

## AnalyzeCase flow

1. The input is gathered (`CaseInputGathering`, from the files sent or, for a resume, the Case's latest input; the other jobs from the latest input) and read into a `CaseInput`: the screened subject, the candidate rows, the Profiles with their news, the pinned pages and judgments, and the findings.
2. The readings of the attached news and pinned pages, stages and digests together, are awaited (`INewsStageReadings`).
3. `CaseAnalyzer` (pure) forms the alerts (candidate rows merged per Profile, the list search's candidates, page persons and firms), and for each its source conditions, evidence and identity decision, pair result, leaning and priority, and advisory recommendation.
4. The explanation and the evidence score are built from that result (`ExplanationBuilder`, `ScoringRule`).
5. `CaseService` writes the revision and publishes it when it is complete.

### Platform settings

Where a Case's stage readings and the received pages come from ([platform contract](platform-contract.md)):

- **`Platform:Url` unset** (the default): the one-application mode. The bank host runs the configured stage readers (`InProcessNewsStageReadings`) and the news model of `NewsModels:Directory`, and receives, fetches, reads and keeps pages itself.
- **`Platform:Url` set**: the root of the platform's host, an absolute `http` or `https` URL, else the start fails. Stage readings, digests, pages, searches and judgment lookups are calls to it. The bank host then composes no fetcher, no page service, no model and no search provider, and reads no `StageModels:*`, `NewsModels:*`, `Search:Provider` or `Search:Gemini:*` setting. A `Search:AllowedHosts` stops the start: the list is the platform's, and one kept here would seem to be in force.
  - A Case's URLs (`pageUrls` and the adverse-news Profiles' own) cost its analysis one `readUrls` and one `getDocuments` request each 500, with no wait; when the platform is unavailable the pages stay `PENDING` for [the Case's job](external-sources.md#received-url-source-2).
  - A `readText` body [holds about 10 MB at most, or one item](platform-contract.md#readtext). Above the platform's `Api:MaxRequestBytes` (100 MB) the platform answers `413`, which the bank takes as a request refused: the job is dead-lettered at once. Set the platform's limit at least as high as the bank host's, so that the largest single item passes.
- **`Search:DocumentWaitSeconds`** (default 30) and `CaseDocuments:DocumentWaitSeconds`: whole seconds, at most half of `Batch:Timeout` and at most 300, the most `getDocuments` takes (`DocumentWaits.ValidateWaits`). With a search wait, `Search:MaxQueries` is at most 50: 50 queries × 10 results is the 500 distinct ids one read with a wait takes. 0 turns the wait off and lifts that bound. `SearchOptions.Validate` also checks that a run ends within the [transient bound](platform-contract.md#transient-bound). In the one-application mode the wait holds a worker while the pages' own jobs need one: with `Batch:MaxWorkers` 1, use 0.
- **`Platform:TimeoutSeconds`**: one overall timeout for each call, by default five sixths of `Batch:Timeout` (100 s); above zero and at most `Batch:Timeout`, else the start fails.
  - It must be above the platform's `Search:TimeoutSeconds` (10 s) with 10 s for submitting the pages kept, so a provider timing out is answered `503`, and a paid answer given, before the client gives up.
  - The rest of `Batch:Timeout` is what lets a job's last attempt write its revision after a platform that hangs. A call that starts too late in the job for that is cut off by the job's own deadline (`TIMEOUT`).
  - It should not be below the platform's `StageModels:LlmBudgetSeconds`, or a slow language model becomes an unavailable platform instead of a missing answer. The settings live on different hosts, so neither can check this.

The platform's host reads the same `StageModels:*`, `NewsModels:Directory`, `Batch:*` and `Api:MaxRequestBytes` settings, and `Database:ConnectionString` for its own SQLite file. The two hosts must not share one database file: each host's worker dead-letters the job types it does not run.

With `Platform:Role` (`evidence-api`, `search`, `acquisition`) that host is one of [three services](platform-contract.md#three-services) instead: it reads no `Database:ConnectionString`, of `Batch:*` uses only `Batch:Timeout` (every host that reads `Batch:*` refuses to start on settings that contradict each other), and needs the [settings of its role](../plan/cloud-platform.md#settings). `evidence-api` reads `Platform:SearchUrl` where the bank host reads `Platform:Url`, with the same `Platform:Audience` and `Platform:TimeoutSeconds` (`Hosting/Host/PlatformClientConfiguration.cs`), there without a default: above `search`'s `Search:TimeoutSeconds` and below both the bank host's `Platform:TimeoutSeconds` and the service's own Cloud Run timeout, so each side hears of a failure before it gives up (10 s, 90 s, 100 s and 450 s in `deploy/cloud/bank-api.tf` and `deploy/onprem/bank.yaml`; no process checks that order).

What stops the start of a role: an unknown role; a role without `GoogleCloud:Bucket`, or a bucket without a role; a missing setting the role needs. That includes two the one process may leave out: `Search:Provider` on `search`, which would otherwise answer `501` for ever, and `StageModels:LlmUrl` on `evidence-api` and `acquisition`, without which a page would be kept `READ` with no [assessment](external-sources.md#page-assessment) and nothing would read it again. The [judgment source](external-sources.md#court-judgments-source-1)'s account may be unset, and so may the classifier's and news models' directories; one half of the account without the other stops the start.

## REST resources

```text
POST /api/v1/cases
POST /api/v1/cases/{caseId}/analyses
POST /api/v1/cases/{caseId}/resume
GET  /api/v1/cases/changes?after=&pageSize=
POST /api/v1/cases/search                {subjectRef?, triggerEventId?, pageSize?, pageToken?}
GET  /api/v1/cases/{caseId}?view=full|summary
GET  /api/v1/cases/{caseId}/alerts/{alert}?view=detail|summary&revision=
GET  /api/v1/cases/{caseId}/revisions
GET  /api/v1/cases/{caseId}/revisions/{revision}
GET  /api/v1/cases/{caseId}/report?revision=&format=xlsx
GET  /api/v1/cases/{caseId}/candidates?source=table|search&top=
POST /api/v1/profiles/import
POST /api/v1/profiles/search             {name, top?}
GET  /api/v1/profiles/{profileId}?view=full|summary&version=
GET  /api/v1/profiles/{profileId}/versions
GET  /api/v1/profiles/merges
GET  /api/v1/cases/{caseId}/searches/{searchId}
GET  /api/v1/cases/{caseId}/lookups/{lookupId}
GET  /api/v1/codes?kind=
GET  /api/v1/codes/{code}?kind=
GET  /api/v1/schemas
GET  /api/v1/schemas/{name}
```

Every route is in the group `/api/v1` (`BusinessApi.Root`, the prefix's one home); when the version rises: [decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report). `/health` and `/openapi/v1.json` have no version. Authentication is OIDC/OAuth 2.0 against the bank's Entra ID, wired when the user says ([decisions](../decisions.md#application-persistence-and-batch)).

**Nothing personal in a URL.** Proxies and servers log URLs, so the two searches that take a customer's name or reference are `POST` with a JSON body; an export file's name and a page's URL travel in a body as well. Every `/api` response, errors included, is sent with `Cache-Control: no-store` and `X-Content-Type-Options: nosniff` (set as the response starts, because the exception handler clears headers set before it); no framework log line carries the URL, its query or a body, and no request span the query ([request-line logging](platform-contract.md#operating-it)); an uploaded file up to 5 MB is buffered in memory, not in a temp file.

**The code catalog** (`/api/v1/codes`, `Core/Cases/Codes/CodeCatalog`) holds every code the system emits, with its kind, Chinese name, meaning, the rule that emits it and the document section that defines it. Each Context holds the table of its own codes; the catalog joins them and fixes the order they are served in.

- A value with detail attached is listed under its key (`SOFT_DIFFERENCE（Jaccard …）` → `SOFT_DIFFERENCE`, `ENCODING_FALLBACK:<file>` → `ENCODING_FALLBACK`); a value joined with `；` holds several codes.
- Every enum a response, the report or a stored record writes, and every closed set of string codes, is a kind with an entry for each value (`CodeCatalogFileTests` reads every `enum` of the contract snapshots, `CodeCatalogTests` holds each string set).
- An entry is keyed by its kind and code together, since one spelling can be a code of several kinds (`CONFLICT` a comparison status, an evidence direction and an assumption). `GET /api/v1/codes/{code}` then needs `kind=`, and without it answers `400` naming the kinds.

**The OpenAPI document.** Every operation has a unique `operationId`, one tag for its business area (`Cases`, `Profiles`, `Sources` or `Reference data`) and a description of what it does and the rules that apply. The examples are the GC-03 Case as queued and as analysed and its alert summary (`src/Aml.Api/Examples`) with made-up ids and names, checked against the Golden Case, and an invented search run and judgment lookup; the full views have none, since they hold identifier values. The document and the published schemas are kept as contract snapshots.

**Creating and re-analysing.** `POST /api/v1/cases` takes multipart form fields (`subjectRef`, `triggerEventId`, `files`, optional repeated `pageUrls`, optional `searchList`) or a JSON body (`{subjectRef, triggerEventId, files: {name: text}, pageUrls?, searchList?}`); `POST …/analyses` takes `files`, `pageUrls` and `searchList` as multipart. Both read the files and check them, ask nothing outside the host, store the work and answer `202` with `Location` and the Case's summary, `progress` `RUNNING`; a request refused stored nothing. The analysis, the receiving of the URLs and the list search are done by the [`ANALYZE_CASE`](#durable-batch-execution) job.

- `pageUrls`: URLs whose pages the Case does not wait for ([a Case's URLs](external-sources.md#received-url-source-2)).
- `searchList` (`true`/`false`, default `false`) also has the subject's candidates found in the list database ([the list search of a Case](identity-adjudication.md#the-list-search-of-a-case)): the input gains `名單搜尋.json` and `名單資料_<id>.txt` for each evaluated candidate the caller sent no file for, all of one list version. The search's own result and the text of a pinned page are always the ones in the input, in a create and a re-analysis alike: a sent file ending in `.json`, as both of those do, is refused for its type. A Profile or news file sent for a Profile that is no row of the candidate table is refused (`NOT_IN_CASE_TABLE`).
- The newest files win. A re-analysis takes the place of every earlier `ANALYZE_CASE` of the Case that did not succeed, waiting, running or dead: that job ends as `INPUT_SUPERSEDED` without its files, and one still running can no longer write (`Job.SupersedeAnalyses`).

A body over `Api:MaxRequestBytes` (100 MB) is `413`.

### The change feed

`GET /api/v1/cases/changes?after=<cursor>&pageSize=` (20, at most 100) lists the finishes after a cursor, oldest first: `caseId`, `triggerEventId`, the `result` and `revision` then effective (left out without one), the `problem` (`JOB_ERROR`) when a failed job ended the Case, whose `result` is then an earlier one, and `finishedAt`; no name and no `subjectRef`. The caller keeps `cursor`, which every answer holds, and sends it next time; without `after` the feed starts at the first finish. A Case that goes on, by a resume or a re-analysis, and finishes again is listed again.

- **What a finish is**: the end of a job of the Case (`SUCCEEDED` or `DEAD_LETTER`) while no other job of it is `PENDING` or `RUNNING`, which is when [`progress`](#views) turns `FINISHED`. It is a row of `case_finish`, written by the one statement `Case.Finish` in the transaction that ends the job, whatever ends it: the revision that completes its own `ANALYZE_CASE`, a completion, a failure, a reclaimed lease, a host stop.
- **Why no finish is skipped.** `finish_number` is one above the last. SQLite has one writer at a time, over all connections and processes, so the numbers become readable in their order, and a number rolled back was read by nobody and goes to the next. The write commits with a log sync ([group commit](#group-commit)), so a power loss takes back no number a reader has seen. A database with concurrent writers keeps the rule by the primary key: two that compute the same number collide, and the second runs again after the first committed. An identity column or a sequence would not keep it, since a higher number can be committed first.
- The row is stored because it cannot be derived: a job's `completed_at` is the application's clock, not the order of the commits, and a resume clears it.

### Resume

`POST /api/v1/cases/{caseId}/resume` goes on with whatever a `FINISHED` Case has not checked, and answers `202` when it queued work, else `200` with the Case as it is. `JobStore.ResumeAsync` checks and queues in one transaction, so two at once queue once.

| The Case | Resume |
|---|---|
| `RUNNING` | `200`, nothing queued |
| its last analysis failed | that `ANALYZE_CASE`, with the files it holds, gets a fresh retry budget |
| a page, news, a lookup or a search given up or failed that asking again may change (`CaseWorkflow.MayGoOnFrom`) | an `ANALYZE_CASE` of the latest input with those answers left out, after which the workflow asks each source as a new run; the runs before stay as they were |
| nothing of these | `200`: `SOURCE_NOT_CONFIGURED`, `NAME_NOT_SENT`, a legal person's lookup, a page refused or failed (name it again in a re-analysis) |

### Profile import

`POST /api/v1/profiles/import` takes `名單資料_<id>.txt`, `.html` or `.htm` files, decoded as Case files are, and returns:

```text
profiles[]          profileId, profileKey, version, changed
rejected[]          file names not imported
encodingFallback[]  file names that are not UTF-8 and were read as CP950, imported or not
```

- The content hash is the SHA-256 of the normalized export text: an HTML page is first converted to its export text; the BOM is dropped, line endings become LF, trailing blanks and trailing empty lines are removed. CRLF and LF copies, and the `.txt` and `.html` of one Profile, therefore hash the same.
- An unchanged hash keeps the current version; a different one captures a new version, and the old one is kept.
- Rejected: a name that is not a Profile file; one Profile twice in one import; content whose `Profile_ID` is not the ID in the file name, or that the Profile reader cannot read.
- What an import does to a Case: nothing ([what starts an analysis](../domain/case-and-explanation.md#what-starts-an-analysis)).

### Retrieval and merges

- `POST /api/v1/profiles/search` (`INDEX_SEARCH`) and `GET /api/v1/cases/{caseId}/candidates` (`source=table`, the default: the Case's own candidate table, `CONTROLLED_SET`; `source=search`: the list search kept with its latest input) return candidates with `profileId`, `profileKey`, `matchedName`, `route`, `score`, `mode` and `truncated`, at most `top` (1 to 100, default 10). `truncated` is true on every candidate when the result holds fewer Profiles than matched, or more than `top` because exact alias and reading matches are never cut. The index is built from one list version (read before and after its Profiles; a list still changing after three reads is `503 LIST_CHANGING`) and rebuilt on the first search after a capture; searches that arrive during a build wait for that one build.
- `GET /api/v1/profiles/{profileId}` returns one captured Profile, at its latest version unless `?version=` names another, with or without the `DJ:` prefix. `view=summary` leaves out dates of birth and death, identifications, other identifiers, addresses, relationships and sources.
- `GET /api/v1/profiles/merges` returns `{ groups, rejected }`. Each group has `profileKeys` and `edges` (each accepted merge with `a`, `b`, `basis` and `identificationKey`); `rejected` lists every link of a would-be group that merges nothing, with `conflict`: `MERGE_GENDER_CONFLICT(a,b)`, `MERGE_DOB_CONFLICT(a,b)` or `OVERSIZED_GROUP` ([Profile-level deduplication](identity-adjudication.md#profile-level-deduplication)).
- The texts of the whole list are kept in memory with the index, so that a search returns texts of the version it searched; when the list grows too large for that, the texts are to be read from the store by id and version.

## Views

A Case, an alert and a Profile are returned whole by default; `view=summary` leaves detail out and never adds any (`Core/Cases/State/CaseViews`, pure functions over the stored revision). The full views hold identifier values; the summaries hold no field marked `IDENTIFIER` and, of the `PERSONAL` fields, only names ([data classification](system-overview.md#data-classification)).

- **Case**: the Case record, the full record of its effective revision (`effective`, left out when there is none) and the link to its revision list.
- **Case summary** (also returned by `POST /api/v1/cases`, `POST …/analyses` and `POST …/resume`): the Case's ids and status, the effective revision and its time, the case result, a conclusion sentence (`案件結果 <label>（<case result>，revision <n>）：<alerts> 個警示，<label> <k> 個…`, counted by [result label](#result-labels), followed by `；revision <m> 未完成，未取代此結果` when a newer revision is not complete, `newerRevisionIncomplete`) and one line per alert. HIT pairs come first, then the rest by review priority, then alert number; at most 10 are listed and the rest counted in `omitted`, so a HIT is never omitted while a non-HIT line is listed. Without an effective revision the conclusion says why and `revision` links the latest one.
  `judgmentLookup` (status, `complete`, `incomplete`, `coverage`) and `webSearch` (status, `documentsNotRead`, `notAsked`) say what the Case's latest [judgment lookup](external-sources.md#the-judgment-lookup-of-a-case) and [grounding search](external-sources.md#grounding-search-source-3) did not check. They are the runs' own, not the effective revision's: a run queued or failed shows, and so does one that wrote no revision.
- **Progress** (`progress`, in the Case and its summary; `CaseProgress`), derived at each read and stored nowhere:

  | Field | Holds |
  |---|---|
  | `state` | `RUNNING` while a job of the Case waits or runs, else `FINISHED` |
  | `step` | the step of the [order of the sources](../domain/screening-and-sources.md#order-of-the-sources) that follows the latest revision; left out when there is none, or when the last analysis failed |
  | `since` | the time of the latest revision, or of the failure |
  | `notChecked[]` | `source` and `reason`, once each: what the revision records as not asked or not read; and of a `FINISHED` Case with a pair in REVIEW, a source never asked: the failed work's error code, `EARLIER_SOURCE_FAILED`, or `SOURCE_NOT_CONFIGURED`. A source not needed because every pair was decided is not listed |
  | `problem` | the error code of the job that ended a `FINISHED` Case by failing: an analysis whose files no later ones replaced (then `result` lacks those files), else a job queued since the latest revision; left out when none failed |
- **Alert** (`view=detail`): the full alert explanation ([explanation contents](#explanation-contents)).
- **Alert summary**: the Profile, the source condition types that are HIT, the identity decision with its hard conflict or stage 3 row and its reason codes, the pair result and priority, up to 3 decisive pieces of evidence (group, status, strength and code, without the compared values) and `wouldChangeIf`. Decisive is: IDENTITY_DOCUMENT for a direct identification MATCH; DATE_OF_BIRTH for a [direct name and birth MATCH](identity-adjudication.md#direct-name-and-birth-match); the strongest support for stage 3 rows 2 to 5; otherwise the conflicts whose code appears in the alert's reason codes, in that order. A rule with no evidence of its own lists none; on row 6 without conflicts the note 「僅前提條件相符」 stands in.
- **Revision**: the full record of one revision, the explanation and audit view: result, explanation, lineage and data quality. `GET …/revisions` lists the revisions, [paged](#pagination), each with its time, case result, whether it is effective and how many changes it made.

The alert views read the effective revision unless `?revision=` names another; any other `view` is `INVALID_REQUEST`. Every JSON answer leaves out null fields (`HostSetup`); the summaries also leave out empty lists.

- The Case, whether a job of it is open and the job that failed are read by one statement (`Case.Standing`), so `progress` never says `FINISHED` too early; the latest lookup and search runs are read before it, so that a run shown as completed has its revision in the Case shown with it.

## Pagination

`POST /api/v1/cases/search` returns Cases ordered by creation time, then id, in pages of `pageSize` (default 20, at most 100), with `nextPageToken` only when more follow: the sort key of the page's last Case, base64url-encoded. Paging by key, not offset, never repeats a Case and skips none that existed when paging started. The lists numbered from 1, a Case's revisions, a Profile's versions and the finished Cases (`GET /api/v1/cases/changes`), are paged by their number, oldest first: `after` is the last one read and `pageSize` as above; fewer than `pageSize` means there are no more.

## Errors

Every 4xx and 5xx response is an RFC 9457 problem (`application/problem+json`): `type`, `title`, `status`, `detail`, `errors[]` (what is wrong where) and `fix` (what to send instead). `type` is the problem's entry in the code catalog (kind `PROBLEM`), `/api/v1/codes/{code}`, and `title` that entry's name, set as the problem is written (`Hosting/Host/ProblemResponses`) from the code texts each host composes: the bank host the whole catalog; the platform only the codes it answers with, never the Case's catalog. A problem the framework raises has the catalog description as `detail` and the request's `method` and `path` in `errors[]`:

| Code | Status | When |
|---|---|---|
| `INVALID_REQUEST` | 400 | a parameter or body the endpoint cannot use: a page URL that breaks a rule or too many ([received URL](external-sources.md#received-url-source-2)); no files; a `subjectRef` or `triggerEventId` missing, repeated, over 128 characters, with spaces at either end or holding control or format characters; an unknown source, view or format; a search without its name or reference; a `top` or page size out of range; a page token or a cursor this API did not issue; an [unknown field](#unknown-fields) |
| `UNSUPPORTED_FILE` | 400 | a file that is not `.txt`, `.html` or `.htm`, or over 5 MB, or two files that read as one name (letter case is ignored), or a name that is not plain (a folder, a control character or one of `\ / : * ? " < > \|`, the same rule on every OS); a multipart client's folder is dropped first and never echoed back. `errors[]` gives each file, cut to 100 characters, with its size and `problem` (`TYPE`, `SIZE`, `NAME`, `DUPLICATE`, `MISSING`) |
| `INPUT_INCOMPLETE` | 400 | a required input file is missing or not unique: exactly one `案件資訊*.txt`, and the subject's own file (`客戶-背景資料.txt` for a customer, `客戶-關聯人背景資料.txt` for a related party) |
| `INPUT_UNREADABLE` | 400 | a file that is not in the export layout; `errors[]` gives `file`, `table` and `problem` (`MISSING_SECTION`, `MISSING_COLUMN`, `MALFORMED`); also a `名單資料_<id>` file whose body declares another Profile_ID (`PROFILE_ID_MISMATCH`), and `NOT_IN_CASE_TABLE` ([REST resources](#rest-resources)) |
| `NOT_FOUND` | 404 | an unknown case, revision, alert, Profile, search or lookup run (or one of another Case), code or schema, or no such route; the report of a Case without a revision |
| `HTTP_ERROR` | other 4xx | e.g. a method the route does not allow |
| `LIST_CHANGING` | 503 | a Profile search found the list database changing on each of three reads, as while a Profile import runs; `Retry-After: 1`. A Case's list search waits instead ([error codes](#job-handlers)) |
| `INTERNAL_ERROR` | 5xx | an unexpected failure |

Eight more are the platform's, answered to its callers only: `CALLER_NOT_ALLOWED` (403), `PLATFORM_UNAVAILABLE` (503, a service of its own did not answer), `SEARCH_NOT_CONFIGURED` (501), `SEARCH_UNAVAILABLE` (503), `SEARCH_QUOTA_SPENT` (429), `SEARCH_REJECTED` (422), `LOOKUP_NOT_READY` (503) and `LOOKUP_KIND_NOT_SUPPORTED` (422) ([platform contract](platform-contract.md#operations)).

### Declared problems

The OpenAPI document declares these problem statuses for each operation, each as `application/problem+json` of the one schema `ProblemDetails` (`Hosting/Host/ProblemSchema`; `traceId` is the framework's). `ContractTests` holds this table equal to the document. Two more can come from any URL and are declared nowhere: `404` where no route matches, and `405`.

| Operation | Problem statuses |
|---|---|
| `createCase` | 400, 408, 413, 500 |
| `reanalyzeCase` | 400, 404, 408, 413, 415, 500 |
| `resumeCase` | 404, 500 |
| `listCaseChanges` | 400, 500 |
| `findCases` | 400, 408, 413, 415, 500 |
| `getCase` | 400, 404, 500 |
| `getAlert` | 400, 404, 500 |
| `listCaseCandidates` | 400, 404, 500 |
| `listRevisions` | 400, 404, 500 |
| `getRevision` | 404, 500 |
| `getCaseReport` | 400, 404, 429, 500 |
| `getSearch` | 404, 500 |
| `getLookup` | 404, 500 |
| `importProfiles` | 400, 408, 413, 415, 500 |
| `searchProfiles` | 400, 408, 413, 415, 500, 503 |
| `getProfile` | 400, 404, 500 |
| `listProfileVersions` | 400, 404, 500 |
| `listProfileMerges` | 500 |
| `listCodes` | 500 |
| `getCode` | 400, 404, 500 |
| `listSchemas` | 500 |
| `getSchema` | 404, 500 |

`createCase` takes two content types and reads them itself, so another one is its `400`, not a `415`.

### Unknown fields

A JSON body with a property its type does not have, or a multipart form with a field or file part the operation does not have, is refused whole with `400 INVALID_REQUEST`: `errors[]` is `{parameter: "body", problem: "UNKNOWN_FIELD"}`, and `fix` lists the fields the operation takes. Otherwise a misspelt `pageUrls` would analyse a Case without the page and say nothing. The name sent is the caller's text and is never echoed. Names are matched in any letter case; a file name (a key of `files`) is not a field. A JSON body holding a field or a file name twice is refused too: the last would win, and an earlier `pageUrls` be dropped as silently. An unknown query parameter is ignored.

The rule belongs to the request types and to the options requests are read with (`Api/Host/RequestFields`, `UnmappedMemberHandling`), not to `AmlJson.Options`, which reads stored records. The schemas of those types say `additionalProperties: false`; an answer's schema does not.

### Input files

A missing Profile file is not an input problem: that candidate is not evaluated, and the revision incomplete. The required-file check runs in the case reader (`TxtCaseReader.RequiredFileProblem`), which reports every unusable input as `CaseInputException`; the endpoints turn it into a problem, a batch job into `INVALID_INPUT`.

A file is at most 5 MB: a multipart file by its own bytes, a file sent as JSON text by its UTF-8 encoding, so the same CP950 export counts larger as JSON. Every uploaded file is decoded by one rule ([encoding](extraction-and-normalization.md#encoding)). The reader records each file's SHA-256 (`SourceHashes`): of the uploaded bytes for an upload, of the UTF-8 encoding of the text for JSON input and a job's re-analysis. Each revision stores its input files as decoded text.

## Data contracts

### Published schemas

The stored analysis result and explanation, each revision's lineage and quality, and the [views](#views) are Core records serialized with `AmlJson.Options` (camelCase, enums as UPPER_SNAKE strings, nulls left out). Their JSON Schemas are generated from the records with the .NET `JsonSchemaExporter` and served by `GET /api/v1/schemas/{name}`: `case-analysis`, `case-explanation`, `analysis-lineage`, `analysis-quality` and `revision`, and the views `case-detail`, `case-summary`, `alert-summary`, `revision-line` and `case-page`. The schemas are the reference for field names and meanings; the sections below say only what a schema does not.

- Every field carries a description, taken from `[Description]` on the record. Every id is a string, none of a list null.
- `schemaVersion` is in every stored result and explanation and in the schema `$id` (`aml:CaseAnalysis:v<schemaVersion>`). A changed record raises it (an added optional field does not), and the PoC database is rebuilt ([structure](#structure)).
- Personal data is marked `x-sensitivity`: `PERSONAL` or `IDENTIFIER` ([data classification](system-overview.md#data-classification)); an unmarked field is public.
- A Profile's key names its source: `DJ:`, `WEB:` or `JY:` ([source Profiles](external-sources.md#source-document-and-source-profiles)).

### ScreenedSubject

The customer or one related party. It is not part of the stored result: the revision stores its input files instead, with their hashes in the lineage.

### CandidateRow

One row of the candidate table in 案件資訊, read by header label ([candidate table](extraction-and-normalization.md#candidate-table)): the matched name, the Profile id, 理由 (an imported decision, never evidence), whether `Is RCA?` reads YES, and the four source flags exactly as read (`YES`, `NO`, `MISSING`, `UNPARSEABLE`; `NO` is a value, [flag reading](extraction-and-normalization.md#source-flags)). How they decide the list types, and how several rows of one Profile are merged: [flags and category](../domain/screening-and-sources.md#flags-and-category); a flag no row gives stays MISSING.

### Evidence

One per evidence group, on `IdentityResult`:

| status | When |
|---|---|
| `EXACT` | values identical after normalization |
| `PARTIAL` | only part agrees (spelling variant, name order, birth year only); the explanation says which part |
| `CONFLICT` | same field, same period, values genuinely differ |
| `UNCERTAIN` | both present but ambiguous, from different periods or period unknown; direction is NEUTRAL |
| `SUBJECT_MISSING` / `PROFILE_MISSING` | one side has no value; no other status is allowed then |

The direction `PREREQUISITE` marks NAME, NATIONALITY and GENDER evidence: compared and shown, never counted as support ([identity adjudication](identity-adjudication.md#alert-prerequisites-and-direct-identifiers)). `sources`, on text-read evidence only (`STATED_*`, the `AGE_IMPLAUSIBLE_AT_DOCUMENT` hint), names the documents it rests on by the explanation's source ids (`DOC1`, `<key>#news-2`, a page id, `<key>#notes`).

### IdentityResult

The identity decision of one alert. The first of `reasonCodes` is the deciding one. `stage3Row` (1 to 6) is null for a direct MATCH, a hard conflict and some non-Person records; `hardConflict` is the gate's code. `matchWeight`, for a person against a Person record only, holds the parameter set's version, the total in bits and one term a compared group; never a probability.

A result is made only through the named ways of `IdentityResult`, one per kind of conclusion (`IdentityBasis`); a combination no rule gives is refused. A stored result is read by what it says, not by today's rules, so a revision stays readable when a gate rule is validated or withdrawn; only one that contradicts itself is refused: a missing member, no reason code, a hard conflict beside a MATCH, a conclusion its deciding code does not name, a weight conclusion without its weight. A withdrawn concluding rule therefore keeps its code. The basis is not stored: it follows from `decision`, `hardConflict` and `reasonCodes`, and the Case's rules ask the result by question, not by code.

### SourceConditionResult

The record is `SourceCondition`, one condition of an alert, at `conditions`. `type` is the bank's list type, `UNKNOWN` an unmapped source category ([list types](../domain/screening-and-sources.md#list-types), [risk categories](../domain/screening-and-sources.md#risk-categories), [legal stage](../domain/screening-and-sources.md#legal-stage)). `basis` is `FLAG`, `CATEGORY_MAPPING`, `UNMAPPED`, `DOCUMENT_READING` (a received page's person) or `PAGE_ASSESSMENT` (a firm its assessment names). `program` and `jurisdiction` are those of a SANCTION with a confirmed measure. `legalStageBasis` names the rule that read the stage, null exactly when the stage is UNKNOWN; the explanation shows it as `法律階段 CONVICTED（依據：<name>（<code>））` ([stage from attached news](watchlist-and-adverse-information.md#stage-from-attached-news)). `amlRelevance` feeds [Article 22 ②](../domain/screening-and-sources.md#article-22-2-adverse-news-unrelated-to-mltfpf).

### ScreeningAssessment

`HIT`, `NO_HIT`, `REVIEW`, `NOT_APPLICABLE`, `NOT_EVALUATED`: a pair's result, and with [case-level aggregation](#case-level-result) the Case's.

#### Combination matrix

The matrix: [screening and sources](../domain/screening-and-sources.md#combination-matrix). `AssessmentPolicy` applies it.

#### Result labels

The labels: [screening and sources: result labels](../domain/screening-and-sources.md#result-labels). One function words a result, `Cases/Assessment/ResultLabels.Of`, and a pair's result with its [leaning](../domain/screening-and-sources.md#leaning-of-a-review), `ResultLabels.Of(result, leaning)`; no other word table exists. The leaning is decided once, by `AssessmentPolicy.Assess`, and carried as the alert's `leaning` and as each side's `fromLeaning` / `toLeaning` of a change. Every result code is in the code catalog named by its label: `HIT`, also a condition status, in its single `CONDITION_STATUS` entry, the others as `SCREENING_RESULT`.

### DispositionRecommendation

The advisory [recommendation](../domain/screening-and-sources.md#disposition-recommendation): `ON_LIST` or `NOT_ON_LIST`, null when no rule resolves the pair; its reason codes; `advisory`, always true. `pendingVerifications` lists each triggered [verification check](../domain/screening-and-sources.md#verifications) as a code, and `CONFIRM_NATIONALITY`, with or without a recommendation; no type holds a check's result, since the checks are performed and recorded outside the system.

### Field value state

A tax ID shorter than eight characters is none. An address keeps its raw and normalized text, its country, its finding code (`POSTAL_CODE_ONLY`: shown, never compared) and a `Conflict` flag set when the block's country field contradicts the address text. A value the reader cannot parse is a finding (`UNPARSEABLE:<field>`), not a state; a date carries its precision. "Missing" is never an empty string ([writing rules](#writing-rules)).

### Explanation contents

What an alert's explanation holds: [case and explanation](../domain/case-and-explanation.md#what-an-alerts-explanation-holds). What the record adds to the rule:

- `wouldChangeIf`: an agreeing identification that would be a direct identification match, a full birth date more than two years off, or a different valid national identity number where the gate would close it, has no `stage3Row`, since stage 1 concludes ([contrastive explanation](identity-adjudication.md#contrastive-explanation)).
- `evidenceScore` ([scoring rule](scoring-rule.md#explanation)): one row per evidence group and per source condition, the notes by code and the sums; the policy version is the lineage's `scorePolicyVersion`.
- The Profile's related people past the first five are in `relationships` (`SUBJECT` from the bank data, `PROFILE`).
- `reviewPriority`, on a REVIEW pair only: HIGH for a MATCH whose source condition is UNKNOWN, a raised Sanction condition or a PROBABLE_MATCH; NORMAL for stage 3 row 5, and for a PROBABLE_MATCH whose attached news [disagrees with the Profile](identity-adjudication.md#birth-date-and-gender-stated-in-a-source), unless a raised Sanction condition takes precedence; LOW otherwise.
- `pairReasonCodes` on every pair, among them `SOURCE_CONDITION_UNKNOWN`, `ATTACHED_NEWS_DISAGREES_WITH_PROFILE`, the [leaning's](../domain/screening-and-sources.md#leaning-of-a-review) and `SUBJECT_KEY_DATA_MISSING` ([insufficient data](../domain/screening-and-sources.md#insufficient-data-of-a-review); the fields in the identity result's `missingKeyFields`).
- Per Case, `changesFromPreviousRevision` (`ADDED`, `REMOVED`, `RESULT_CHANGED`, `IDENTITY_CHANGED`, `REASONS_CHANGED`). The comparison (`RevisionChanges`) leaves the leaning's own code out of the reasons it compares, since that code changes only the wording: a pair that gains or loses only a leaning shows no change, one whose row, reasons or result changed under it shows that change.

A decision is worded with its code in brackets: `身分判斷：很可能是同一人（PROBABLE_MATCH，第三階段第 4 列）；對外結果：待審核（REVIEW），複核優先序高（HIGH）；理由：在可得精度內一致（CONSISTENT_AT_AVAILABLE_PRECISION）…`.

### Lineage and quality

Each revision is stored with:

- **lineage** (what it records: [case and explanation: lineage](../domain/case-and-explanation.md#lineage)): each input file's SHA-256; each Profile's source, `LIST_DATABASE` with the list version or `CASE_FILES`; `StoredFormat.Version`; the analysis date `asOf`, the bank's local date in `Analysis:TimeZone` ([real dates](identity-adjudication.md#real-dates)); `newsModelVersion` and `documents` (each received page used with its text hash; the text is in `case_input`), left out when there is none; the name statistics with the factor and limit of the [common-name guard](identity-adjudication.md#direct-name-and-birth-match) (`nameFrequency`); `matchWeightParameters`; `scorePolicyVersion`;
- **quality**: comparison cells in total and by missing, uncertain and conflict; Profiles not evaluated; data quality findings counted by code, once per alert. The Golden metrics use the same function (`AnalysisQuality.Of`).

## Case report

`GET /api/v1/cases/{caseId}/report` returns the report of the effective revision, or `?revision=`, in the format `?format=` names (`xlsx`, the default and the one built; [decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)). The report is built once and knows no format: `CaseReport.Of` (`Core/Cases/Report/`) restates the stored revision as the answers of the bank's KYC PoC scoring workbook and adds nothing. A sink writes it in one format (`ICaseReportSink` in `Services/Ports`, since a port taking a `Stream` is I/O that Core may not name); the xlsx sink is `Infra/Cases/Report/Xlsx/XlsxReportSink`, with the standard library alone. The composition root registers the sinks.

A `CandidatePage` for each alert holds blocks A to E, and the overview block F; a block carries the workbook's score group.

| Block | Questions | Answered from |
|---|---|---|
| A, once a page | P01–P09, the nine fields of the list person | the alert's `comparison`, whose rows are these nine in this order |
| B, once a news item | P10–P16, source, date, summary, persons and firms, offence, place, date of the event | the news item and its [digest](watchlist-and-adverse-information.md#news-digest) |
| C, once a source | P17–P22, name, traceability, citation, relevance, reliability, nothing invented | the alert's `sources`; a list source and the page read from the same address are one block that cites both |
| D, once a page | P23–P31, the same nine fields, customer against list | each row's status, with the value both sides share, the two values or the reason nothing compares; an age, birth date or gender the list lacks and the news states differently from the customer's is 不一致, named as the news' value |
| E, once a page | P32–P36, the pair's judgement, internal and external data used, agreement and difference, recommendation | the [result label](#result-labels) with its leaning, the evidence, the reason codes |
| F, once a Case | P37–P42, the same for the whole Case | every alert, the unread candidate rows and named pages, the judgment lookup, the search |

- **Answers.** None is empty: what a source does not hold is said (名單未記載), and nothing is inferred to fill it. Codes are written in words. What a run did not check is said in P34, P39 and P42. P34 also says when only the news models read the page's person ([which news model read a page](external-sources.md#which-news-model-read-a-page)).
- **A value that could not be read** is not the same as one not recorded: P04, P05 and the comparison say 無法判讀 and treat it as [not filled in](../domain/identity-rules.md#missing-ambiguous-and-real-values).
- **Death and record status.** P33 says when the list records the person's death, with its date, and when the record's 狀態 is not Active. Both are shown for the reviewer; the status decides nothing.
- **Evidence against (P35, P40)** is the conflicting evidence, else the reason of a NO_MATCH, else what the news states otherwise (age, birth date, gender).
- **The gist (P12)** is short: the list person's events in fixed phrases, those whose person is not settled marked as such, and the one quoted sentence that holds most of them, without its dateline. The other sentences are in P14 and P19.
- **Sums (P13).** A sum the article ties to a gain (詐得, 騙取, 侵占, 犯罪所得 … with an amount in the same clause) is quoted beside the parties and assigned to nobody; one that was confiscated or seized is the event's own amount. An amount is read with its currency before or after it (新台幣800萬, 800萬人民幣) and whole (1億2千萬元).
- **Reliability (P21)** follows the note a tester wrote in the bank's workbook (2026-12-28): what is no advertisement, scam forum or similar junk counts as reliable. Forums, social networks and blogs are known by a list of hosts, or by the medium's name where no address is given (`SourceAnswers`), and are called not reliable; the list is ours. Whether a page is an advertisement is left to the reviewer, and a source with neither medium nor address is undetermined. The answer weighs nothing: no rule or score reads it.
- **One event of several reports (P39)** ([rule](../domain/case-and-explanation.md#the-news-digest)): named once, with why it is taken to be one (party, date and charge agree, or the sentence is the same and so a reprint), and every page and source `[S#]` that tells it, so that the reviewer does not weigh the same event twice (`explanation.sharedEvents`).
- **Two states of one procedure.** With the news models configured, P13 ends with a line for each procedure (arrest, indictment, detention, bail, conviction) of the list person for which the model read more than one state, requested, stated or denied: each state with its sentence, for the reviewer to check their order (user, 2026-12-28); as every sentence the report quotes, these are listed in P19 and counted in P22. A request and its later approval can both be true, so nothing is called wrong, removed or decided by it; persons the model keeps apart are never joined, and a person who is not the list's gets no line.
- **Not in it**, but in the full JSON of the revision: the codes, the evidence score, every news event and model reading, the changes from the previous revision, lineage and quality.
- **Identifying data.** The report has one form, and it holds names, dates of birth, masked document numbers, compared values and source titles.
- **Another revision** than the effective one says so beside the case number in 案件總覽: `<caseId>（revision 1，不是生效 revision；生效 revision 為 2）`.
- **A Case still `RUNNING`** ([progress](#views)) says there `（案件仍在處理中，結果尚非最終）`.
- **A source never checked** that the revision itself does not record (`notChecked` of the progress: not configured, an earlier source failed, its own work failed) is said with its reason in P39, and in P42 as left to be checked by hand; in the report of the latest revision only.
- **Issuing.** The file is named `case-<caseId>-revision-<n>.<extension>`. Each report issued is logged with its Case and revision, never its content (`Aml.Api.Report`), before the transfer, so the entry does not prove the file arrived. An unknown `format` is `INVALID_REQUEST`; an unknown Case or revision, or a Case without an effective revision and no `?revision=`, is `404`.

The xlsx sink:

- The sheets are 填寫流程圖, 疑似名單 1 to n and 案件總覽, in the bank's layout, colours and words. 人工修正答案, 人工判分 and the manager's mark are empty, for the reviewers to fill; the marks are chosen from a list.
- The scores are formulas over the real pages and rows. Each page keeps its subtotals in hidden columns, and 案件總覽 adds them with a sum across the sheets (`SUM('疑似名單 1:疑似名單 n'!$G$2)`), so a formula does not grow with the number of candidates. The file is recalculated as it opens.
- A row is as high as the lines its answer wraps to at the column's width, from the workbook's own height up to Excel's 409.5 points; a longer answer is whole in its cell.
- An answer is a text cell, never a formula; characters XML cannot carry are dropped, text over 32,767 characters is cut with a note, and literal `_xHHHH_` text is then escaped. The same revision gives the same bytes on the same .NET runtime while the effective revision stays.
- Known limits: the file opens in Excel's Protected View; text given as formula-like (`=`, `+`, `-`, `@` first) can run as a formula once saved as CSV and reopened; cells are inline strings, which a reader that supports only shared strings may fail on.

How it is sent:

- It is written in memory before the response starts, so a failure while building it is a `500` problem, not a cut file, and because `ZipArchive` writes synchronously, which ASP.NET Core forbids on the response body. An xlsx report is tens of kilobytes; a Case large enough for the copy to matter would stream from a temporary file instead. There are no range requests, `ETag` or `Last-Modified`.
- A concurrency limit lets `Api:ReportConcurrency` (default 16) build at once and `Api:ReportQueue` (default 64) wait, oldest first; past both, `429` with `Retry-After: 1` before the Case is read. The limit is per instance, not per user; values that cannot work stop the start. A report takes about 5 ms (debug build, 2026-12-27) and 12 to 16 KB for a Golden Case, so the limit mainly bounds the database reads and memory a burst takes.
- Telemetry: `aml.reports`, `aml.report.duration` (ms, reads included, the wait for a permit not) and `aml.report.size` (bytes); a `BuildCaseReport` span; rejected requests in `aspnetcore.rate_limiting.*`.
- When a deployment adds compression, output caching or CORS: leave the report out of compression (compressing a response that holds secrets over HTTPS invites BREACH) and out of output caching, which ignores `no-store`; a browser client on another origin reads the file name only if CORS exposes `Content-Disposition`. Limits per user and alerts on bulk downloads wait for authentication ([open questions](../plan/open-questions.md#case-and-execution)).

## Durable batch execution

A database job table ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)); its columns are in the schema script ([structure](#structure)). The payload is stored in the job row, so a restart loses nothing. An `ANALYZE_CASE`'s payload is the customer's whole input, so the write that makes the job `SUCCEEDED` clears it (`Job.Complete`). A dead one keeps it for the [resume](#resume), until newer files replace it. The other types' payloads hold no customer data and stay.

| Type | Queued by | Payload | Runs |
|---|---|---|---|
| `ANALYZE_CASE` | `POST /api/v1/cases`, in the Case's transaction; `POST …/analyses`; [resume](#resume) | caseId, the files, `pageUrls` and `searchList` as sent; a resume's names the Case alone | the analysis of those files, or of the latest input; its revision and its own completion are one write |
| `PIN_CASE_DOCUMENTS` | every revision that leaves a page of the Case's URLs still being read or its news not read, in the revision's transaction | caseId, revision | [a Case's URLs](external-sources.md#received-url-source-2) |
| `ADVANCE_CASE` | every revision whose next step is `LOOK_UP_JUDGMENTS` or `SEARCH_WEB`, in the revision's transaction | caseId, revision | [the Case's workflow](#the-cases-workflow); writes no revision |
| `FETCH_PAGE` | receiving URLs or keeping a search's pages (with a platform, its `readUrls` and `searchWeb`), for each page that needs a fetch | documentId, url | [the `FETCH_PAGE` job](external-sources.md#received-url-source-2); completes with no Case |
| `SEARCH_WEB` | `ADVANCE_CASE`, in the transaction that stores the search run | searchId | [grounding search](external-sources.md#grounding-search-source-3) |
| `LOOK_UP_JUDGMENTS` | `ADVANCE_CASE`, in the transaction that stores the lookup run | lookupId | [the judgment lookup](external-sources.md#the-judgment-lookup-of-a-case) |

Each host runs the job types it has the services for, from its own job table, with the same `JobWorker` and `JobDispatcher` (`Aml.Hosting`): the platform `FETCH_PAGE` only; the bank host the Case's, `FETCH_PAGE` only without `Platform:Url`, `SEARCH_WEB` with a provider or `Platform:Url`, and `LOOK_UP_JUDGMENTS` only with `Platform:Url`. A job of a type the host does not run is dead-lettered at once as `JOB_NOT_ON_THIS_HOST`.

Job statuses: `PENDING`, `RUNNING`, `SUCCEEDED`, `DEAD_LETTER`. Every job but a `FETCH_PAGE` names its Case from the start; a succeeded one has the revision it wrote itself, none when it wrote none. No answer of the API shows a job: what a Case waits for or failed at is its [`progress`](#views).

### The Case's workflow

The rule, its steps and what ends it: [order of the sources](../domain/screening-and-sources.md#order-of-the-sources). `CaseWorkflowJob.After` gives each revision the one job of its next step, written with it: `PIN_CASE_DOCUMENTS`, `ADVANCE_CASE` or none.

- `ADVANCE_CASE` (`Services/Cases/CaseJobs/CaseAdvanceJob`) does nothing when the Case has a newer revision, whose own job goes on. Otherwise it queues the lookup or the search with its own job id as the run's id, so a repeated attempt starts none twice.
- **Waiting for a source** (`SourceWait`). A lookup or a search whose source is unavailable is deferred, no attempt spent, until `CaseWorkflow:MaxWaitHours` (default 4, above zero) after the run was asked for. Nothing is stored for it: each pause is half of the time already waited, at least `Batch:RetryDelay`, at most 10 minutes and never past the bound. A provider that said when to ask it again ([a spent quota](platform-contract.md#a-spent-quota)) is not asked before that time, the bound excepted; a shorter time it names changes nothing, since a spent daily quota may come with a second or none. At the bound the source is asked once more, and still unavailable it is written as not asked, with the reason, and the Case goes on. What counts as unavailable, and why a search partly answered does not wait: [grounding search](external-sources.md#grounding-search-source-3), [judgment lookup](external-sources.md#the-judgment-lookup-of-a-case).
- A lookup or search that ends dead-lettered (refused, timed out) ends the Case at that step, with its result standing and the reason in [`progress`](#views). Nothing starts it again by itself; a [resume](#resume) goes on from there.
- A source the host has no configuration for is passed over. The Case's pages are read either way.

### Job handlers

`JobDispatcher` (`Services/Jobs/`) claims, leases and times jobs, hands each to the `IJobHandler` its host registered for the job's type, and records what the attempt came to. Each owner of a job type registers its handler where its host composes it and translates its own exceptions; the dispatcher names none.

An attempt (`JobAttempt`: the job's id and payload, whether it is the last, its deadline, and the lease renewal to call before a write) comes to one outcome (`JobOutcome`):

| Outcome | The job |
|---|---|
| `Done` | `SUCCEEDED`, with the revision when it wrote one |
| `DoneWithItsRevision` | already `SUCCEEDED`, by the write of its revision (`ANALYZE_CASE`) |
| `DeadLetter(code)` | `DEAD_LETTER` at once: running it again cannot help |
| `Retry(code)` | `PENDING` after the backoff, the attempt spent; `DEAD_LETTER` on the last attempt |
| `Defer(code, pause?)` | `PENDING` after the pause, `Batch:RetryDelay` when none is given, the attempt given back; never dead-letters |

An exception goes first to the handler (`IJobHandler.Outcome`), then to the dispatcher:

| Exception | Outcome |
|---|---|
| while the host is stopping, a cancellation, or one that wraps only cancellations | the stop: the job is released, the attempt given back ([job claim](#job-claim)). The code cannot tell the stop from another cancellation, so a handler's own deadline at that moment is released too |
| a cancellation otherwise | `TIMEOUT`, retried |
| `PlatformUnavailableException` | `PLATFORM_UNAVAILABLE`, retried; deferred in a `PIN_CASE_DOCUMENTS`, and in a lookup or search [waiting for its source](#the-cases-workflow) |
| `PlatformRequestRejectedException` | `EXCEPTION:<type>`, dead-lettered |
| any other, while stopping too | `EXCEPTION:<type>`, retried |

A provider fault, a bug or a failed write during a stop is recorded and its attempt spent. An outcome that cannot be written, a completion included, is a warning, and the job returns when its lease expires; after its last attempt it dead-letters (`LEASE_EXPIRED`) with its output stored.

A handler reads its payload inside the attempt with `JobPayload.Read`: one that cannot be read or lacks a field is `INVALID_PAYLOAD`. Before each claim, every handler's upkeep runs (`PageFetcher` queues the jobs of pages left `PENDING` without one).

### Controls

| Control | How |
|---|---|
| bounded workers | at most `Batch:MaxWorkers` (32) jobs running; a finished job's slot is refilled at once; an empty queue is polled every `Batch:PollInterval` (2 s) |
| timeout | `Batch:Timeout` (2 min) per job, on the injected `TimeProvider`; the language-model calls take the job's token, and a job past its deadline writes no revision and fails with `TIMEOUT` |
| host shutdown | the worker waits up to `Batch:ShutdownTimeout` (2.5 min) for every job to settle; an interrupted job goes back to `PENDING`. `Batch:Timeout` must be below `Batch:Lease`, and `Batch:ShutdownTimeout` above `Batch:Timeout`, checked at the start |
| lease | `Batch:Lease` (5 min) from the claim; renewed just before the revision is written; a job that lost its lease stops without writing |
| retry budget | `Batch:MaxAttempts` (3); backoff `Batch:RetryDelay` (10 s), doubling per attempt |
| failed/dead-letter | `DEAD_LETTER` when the budget is spent, or at once for what running again cannot help |
| durability | the submit and every end of a job are durable; a job's other writes commit without a log sync ([group commit](#group-commit)). After a power loss the newest of them may be gone and the job runs again; one on its last attempt is dead-lettered (`LEASE_EXPIRED`) and needs a resume |
| operator repair | the Case's [resume](#resume). A dead search, lookup or page job is not run again; the Case asks again as a new run |

**Missing stage answer.** When a configured stage model's answer is missing on any raised condition (HIT or UNKNOWN with `STAGE_READER_NO_ANSWER`, [a missing answer](../domain/screening-and-sources.md#a-missing-answer)) and the job has attempts left, `CaseService` writes no revision and the job is retried with `STAGE_NO_ANSWER` (`CaseAnalysis.StageAnswerMissing`); a spent language-model budget is a missing answer too. The last attempt writes the revision with the indicator, and the job succeeds: a model that is down leaves a revision a reviewer can see, not a `DEAD_LETTER`. Until then a new Case stays at revision 0, `RUNNING`.

**Platform unavailable.** An `ANALYZE_CASE` waits for no platform: its first attempt writes the revision from what the bank holds, the pages `PENDING` and [the news not read yet](../domain/screening-and-sources.md#news-not-read-yet) marked `STAGE_NEWS_NOT_READ` (`CaseReading`), and that revision's `PIN_CASE_DOCUMENTS` reads both later. A lookup's or a search's own re-analysis is retried with `PLATFORM_UNAVAILABLE`. A platform that refuses the request itself ends the analysis as a dead letter. Each outage passed over is counted in `aml.platform.unavailable`.

**Workers and models.** With the ONNX models configured, a Case's attached news is read on the processor, from tenths of a second to seconds an item ([cost](watchlist-and-adverse-information.md#three-readers)). While the running jobs mostly wait on the language model, more workers finish the waiting Cases sooner; once the processor is saturated they add no throughput, and an attempt that passes `Batch:Timeout` is retried.

**A Case's page job's settings** (`CaseDocumentsOptions`, read on the bank host in either mode), apart from the search's own two: a search's pages are those it found itself, held for a bounded time; a Case's URLs are pages a caller supplied, kept.

| Setting | Default | Rule |
|---|---|---|
| `CaseDocuments:MaxWaitMinutes` | 60 | how long after the Case asked for a page the job waits for it, each page by its own time; when none is within it, the pages still `PENDING` are `DOCUMENT_NOT_SETTLED` and the job pins the rest; news not read, with no page pending, is waited for as long from its revision's time, then tried once more; above zero |
| `CaseDocuments:DocumentWaitSeconds` | 30 | how long one attempt waits before it defers itself ([bounds](#platform-settings)); a page's fetch and reading mostly end within it |

**Checkpoint.** A retry after a crash or a failed completion write finds the work stored:

- `ANALYZE_CASE`: its revision and its completion are one write, under its lease, so it is run again only when it wrote nothing.
- `SEARCH_WEB`: a run already `COMPLETED` is answered with its stored Case and revision. Before the job writes a revision it saves the run's write intent (`search_run.write_intent`, `Search.SaveWriteIntent`): the Case revision it read and the files it is about to write, by name and SHA-256, with those earlier attempts announced. Each found file names its run (`searchId`) and no client can send one, so no other work's revision holds a file of that name and hash. Every later attempt first looks at the revisions after the intent's basis, earliest first: the first whose lineage holds any of its files is the run's, and the attempt writes none and records that one, whatever replaced the input or changed the pages since. Finding none, it works as a first attempt does, except that, the Case still at the revision an earlier attempt announced its write on, it always writes one, `網頁搜尋.json` at least: that attempt may only stand still, and its write, made after all, is then refused.
- `LOOK_UP_JUDGMENTS`: the lookup's result in the input names the run, so the revision it wrote is found by it.
- `PIN_CASE_DOCUMENTS` and `ADVANCE_CASE`: each names the revision that queued it and stops when the Case has a newer one, whose own job goes on; so a retry after its revision was written has nothing left to write.
- `FETCH_PAGE`: a page the job already stored `READ` or `REFUSED` is its result.

**Idempotency keys**, unique across the job table:

- `ANALYZE_CASE:{jobId}`: never a repeat; that a create sent again queues nothing is the Case's own key ([idempotency](#idempotency-and-late-results)).
- `ADVANCE_CASE:{caseId}:{revision}` and `PIN_CASE_DOCUMENTS:{caseId}:{revision}`: one a revision.
- `SEARCH_WEB:{searchId}` and `LOOK_UP_JUDGMENTS:{lookupId}`: the run's id is its `ADVANCE_CASE` job's id.
- `FETCH_PAGE:{documentId}:{UTC date}`.

**Error codes** (`error_code` of a job; `progress.problem` of a Case it ended), each held by its owner, which emits it:

| Code | Means | Then |
|---|---|---|
| `INVALID_PAYLOAD` | bad JSON or a missing field | dead-lettered at once |
| `JOB_NOT_ON_THIS_HOST` | a job type this host has no service for | dead-lettered at once |
| `INVALID_INPUT` | `ANALYZE_CASE` only: the files are unusable (`CaseInputException`, which `TxtCaseReader` also makes of the failures a layout mismatch causes, `CaseExport.ReadOrMalformed` over `ProfileExportReader.IsUnreadable`; an exception outside that set is a fault of the reader) | dead-lettered at once; the fixed files go to a re-analysis. The create checks the files first, so this comes only from what the job adds to them |
| `LIST_CHANGING` | `ANALYZE_CASE` only: its list search found the list database changing on each of three reads | deferred, without a bound of its own: the Case goes on once the import ends |
| `SEARCH_PROVIDER_FAULT` | the search provider refused this host, not the query | deferred while the search [waits for its source](#the-cases-workflow), for an operator to fix the settings; retried once a query was answered |
| `TIMEOUT` | past the deadline | retried |
| `PLATFORM_UNAVAILABLE` | [which answers count](platform-contract.md#operating-it) | retried; a `PIN_CASE_DOCUMENTS` is deferred within the overall wait, a lookup or a search while it [waits for its source](#the-cases-workflow) |
| `EXCEPTION:<type>` | an unexpected exception | retried; `PlatformRequestRejectedException` dead-lettered at once, `WebSearchUnavailableException` and `WebSearchQuotaSpentException` deferred as `SEARCH_PROVIDER_FAULT` is |
| `STAGE_NO_ANSWER` | a missing stage answer in an analysis; in a `FETCH_PAGE`, a missing page assessment | retried; the last attempt writes with the indicator, so it never dead-letters |
| `HTTP_STATUS:<n>`, `ROBOTS_UNAVAILABLE`, `UNREACHABLE` | a transient page problem of a `FETCH_PAGE` | retried; the last attempt stores the page `FAILED`, so it never dead-letters |
| `INPUT_SUPERSEDED` | a job's analysis overtaken by a newer revision; or an `ANALYZE_CASE` whose files newer ones replaced | deferred; the replaced one dead-lettered |
| `SEARCH_DOCUMENTS_PENDING`, `CASE_DOCUMENTS_PENDING` | pages still being fetched within the overall wait | deferred |
| `LEASE_EXPIRED` | an abandoned job on its last attempt | dead-lettered |
| `RELEASE_LIMIT` | interrupted by host stops more than `Batch:MaxReleases` times, its attempts spent | dead-lettered |

### Job claim

Jobs are claimed optimistically with SQL identical on all providers:

```sql
UPDATE job SET status = 'RUNNING', lease_owner = @leaseOwner, lease_expiry = @leaseExpiry,
    attempt_count = attempt_count + 1
WHERE job_id = @jobId AND status = 'PENDING'
```

One affected row means the worker owns the job. The worker gives a new `lease_owner` to every claim round (machine name and a GUID), so an attempt whose lease expired and that the same process claims again is shut out like any other worker. Every later write requires `status = 'RUNNING'` and that lease owner:

- `Job.RenewLease` extends `lease_expiry` just before the job writes; zero rows (the lease was reclaimed) stops the job before it writes;
- `Job.Complete` and `Job.Fail` change only that row; zero rows is a warning, and the job's state is left to its owner;
- `Job.Release`, when the host stops during a job, puts it back to `PENDING`, due at once, and takes back the interrupted attempt while `release_count` is below `Batch:MaxReleases` (5); past that the attempt counts. A resume resets the count with the attempts.

`Job.ReclaimExpired` returns a RUNNING job past its lease to `PENDING`, due after `Batch:RetryDelay`, or dead-letters it when its attempts are spent.

Whenever one of these ends a job, each [job owner](#sql-catalog) is told in the same transaction: the Case store writes the [finish](#the-change-feed) when no other job of the Case is open, and after a dead letter each owner runs its sweep (`Document.FailDeadLettered`, `Search.FailDeadLettered`, `JudgmentLookup.FailDeadLettered`): every page `PENDING`, search run not `COMPLETED` or lookup `QUEUED` under a dead job becomes `FAILED` with that job's error code.

Ceiling: many concurrent workers cause wasted attempts; upgrade to `UPDLOCK, READPAST` (SQL Server) or `FOR UPDATE SKIP LOCKED` (Oracle) when measured.

- The claim and the writes of a job's outcome take no cancellation token: a claim cancelled after its commit would leave jobs `RUNNING` with no task to run or release them, and a stopping host must still record work already stored.
- A claimed job's task is started without the token too: cancelled before it began, it would never reach the code that gives its worker slot back, and the job would stay `RUNNING` until its lease expires.
- A reclaimed job waits `Batch:RetryDelay` before it is due, because it may be the job that crashed its worker and would else take the next one down at once.

## Persistence

SQLite for the PoC, replaced later by Microsoft SQL Server or Oracle; Dapper + DbUp, no EF Core ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).

- A stored `PartialDate` is read through setters compiled once per member (`AmlJson`), because setting the fields by reflection made a stored Case's dates 1.6 times slower to read.

### Structure

`Aml.Infra/Persistence/` holds `SqliteDatabase` (connections, DbUp upgrade, the only place aware of the provider), `SqliteStatements` (running a named statement: one row, all rows, a change, an insert that may be a duplicate), `SqlCatalog`, `Sql/` and `Scripts/Sqlite/`. Each store lives with its owner: `Cases/Persistence/CaseStore` and `JudgmentLookupStore`, `PartiesAndLists/Persistence/ListStore`, `PublicTextReading/Persistence/DocumentStore`, `Search/Persistence/SearchStore`, and the cross-cutting `Jobs/JobStore`. When a second provider is chosen, the provider-specific parts of `SqliteDatabase` move behind an `IDbConnectionFactory` and an `ISqlDialect`.

| Table | Holds |
|---|---|
| `aml_case` | one row per Case; unique on `(trigger_event_id, subject_ref)` |
| `case_finish` | one row each time a Case finished, in the order of the commits: [the change feed](#the-change-feed); never updated or deleted |
| `case_analysis` | every revision with its result, explanation and [lineage](#lineage-and-quality) as JSON, read back into their Core types |
| `case_input` | the input files (decoded text) of each revision, the pinned pages and judgments among them ([what is stored](external-sources.md#what-is-stored-for-how-long)), so the Case's link to a page lives here, never on `document` |
| `search_run`, `judgment_lookup_run` | one row per run, keyed by its random id: status, problem, job and times as columns, the run as JSON; the search's queries hold the subject's name forms, the lookup's run no name |
| `analysis_quality` | [quality](#lineage-and-quality) |
| `job` | [durable batch execution](#durable-batch-execution) |
| `list_profile` | every captured Profile version with the SHA-256 of its normalized export text; rows are never updated or deleted |
| `document` | one row per page, its latest fetch, its reading as JSON, the job it is queued under and whether it is `transient`; a fetch overwrites the previous one. With `Platform:Url` set it stays empty on the bank host |

What the names of the columns and indexes do not say:

| Column or index | What it is |
|---|---|
| `case_input.files_json` | of the latest revision, what a search job re-analyzes and what the Case's candidates are read from |
| `analysis_quality` | cell counts; no rate is stored, being a count over `comparison_cells` |
| `job.payload`; `document.main_text`, `reading_json` | the long columns, kept last because SQLite reads a row's columns in order and a query for the others then never reads them |
| `ix_job_case` | whether a job of a Case is open, read at each `progress` and each finish |
| `document.status`, `problem` | `PENDING`, `READ`, `REFUSED` or `FAILED`, the last two with a `DOCUMENT_PROBLEM` code |
| `document.requested_at`, `job_id` | the request its fetch belongs to, and the `FETCH_PAGE` job it is queued under; an outcome of any other job is not stored |
| `document.published_on`, `published_on_source` | ISO at its precision (`YYYY`, `YYYY-MM`, `YYYY-MM-DD`), null when the source is `MISSING`; else `METADATA`, `TEXT` or `UPDATE_DATE` |
| `document.last_requested_at`, `ix_document_last_request` | a transient page's latest request, from which its [bound](platform-contract.md#transient-bound) counts, null on a kept page; the index holds the transient pages alone, so the bound, which runs in every round of the job worker, reads no kept row |
| `ix_document_pending` | the `PENDING` pages alone with every column the job worker's upkeep reads, so each round reads no page row |
| `search_run.status`, `judgment_lookup_run.status` | `QUEUED`, `WAITING`, `COMPLETED` or `FAILED`; `QUEUED`, `COMPLETED`, `NOT_SUPPORTED` or `FAILED`. `problem` is the dead job's error code; these and `completed_at` are columns beside the JSON, so that the job store fails a run in the transaction that dead-letters its job |
| `search_run.write_intent` | what its job set out to write before it wrote a Case revision, as JSON ([controls](#controls)); null when it never wrote |
| `ix_search_case`, `ix_judgment_lookup_case` | a [Case summary](#views)'s read of the Case's latest run |

The schema is one script, `0001_baseline.sql`. The PoC database is disposable ([decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)): a change to the script or to the stored JSON format raises `StoredFormat.Version` (Core, `SharedKernel`) and the same number in the script, its `PRAGMA user_version`. Startup refuses a database of another version, naming both and saying to delete the file (with its `-wal` and `-shm`). Old formats are never read; a stored record that does not read as its type fails, and so does one missing an enum its record's constructor takes without a default, which would otherwise read as the enum's first value, NO_MATCH or EXACT (`AmlJson`). From the first production database on, every change is an add-only script after this one.

The platform's host keeps its own SQLite file (`Database:ConnectionString`, default `aml-platform.db`; `/data` in its container image) with the same schema and upgrade; only its `document` and `job` tables are ever written, since no Case, list Profile or customer reaches it.

SQLite-specific settings stay in `SqliteDatabase`: foreign keys, busy timeout (5 s) and `temp_store = MEMORY` on every connection, and `journal_mode = WAL`, set once, so readers do not wait for the writer.

### Writing rules

| Rule | Reason |
|---|---|
| ids generated by the application: `Guid.CreateVersion7()`, except a `FETCH_PAGE` job's id, from the SHA-256 of its idempotency key (`PageFetcher.Job`) | no identity/sequence differences; a v7 id is time-ordered; a derived id names the same job wherever it is computed ([the page store's writes](#the-page-stores-writes)) |
| timestamps supplied by `TimeProvider`, always UTC | no database clock functions; testable |
| enums stored as strings | portable and readable |
| JSON columns are never filtered, joined or sorted on in SQL | queried values get their own columns; the one JSON function, `json_array_length` in `Case.Revisions`, has an equivalent in SQL Server (`OPENJSON` with `COUNT`) and Oracle (`JSON_VALUE` with `size()`) |
| parameters written as `@name` | SQLite and SQL Server accept it; the Oracle dialect rewrites to `:name` |
| no `AS` on table aliases | Oracle rejects it |
| unquoted snake_case identifiers, max 30 characters | Oracle upper-cases and limits length; Dapper `MatchNamesWithUnderscores` maps to PascalCase |
| avoid reserved words (`CASE`, `GROUP`, `LEVEL`, `SIZE`, `USER`, `COMMENT`, `DATE`, `NUMBER`) | e.g. table `aml_case`, column `evidence_group` |
| never use `''` to mean missing | Oracle stores `''` as NULL |
| idempotent writes: plain `INSERT`, treat unique violation as "already exists" | avoids `MERGE` / `ON CONFLICT` differences |
| one repository write call is one atomic unit, except the page store's, whose writes are ordered instead; repositories run each unit through `SqliteDatabase.WriteAsync` ([group commit](#group-commit)) | the units below commit whole or not at all on every provider |

### Type mapping

| C# | SQLite | SQL Server | Oracle |
|---|---|---|---|
| `Guid` (v7) | `TEXT` | `char(36)` | `CHAR(36)` |
| UTC time | `TEXT` (ISO-8601) | `datetime2(3)` | `TIMESTAMP(3)` |
| multilingual string | `TEXT` | `nvarchar(n)` | `NVARCHAR2(n)` or `VARCHAR2(n CHAR)` on AL32UTF8 |
| enum | `TEXT` | `varchar(40)` | `VARCHAR2(40)` |
| bool | `INTEGER` | `bit` | `NUMBER(1)` |
| JSON / long text | `TEXT` | `nvarchar(max)` | `CLOB` |

Multilingual names on SQL Server require `nvarchar`; `varchar` without a UTF-8 collation corrupts Chinese and Vietnamese text. Guids are stored as text because `uniqueidentifier` sorts unusually and `RAW(16)` has byte-order issues; v7 text sorts by time.

### Atomic writes

| Repository call | One transaction |
|---|---|
| `CaseStore.CreateAsync` | the Case and its first `ANALYZE_CASE`; when the Case exists, neither |
| `CaseStore.AcceptAnalysisAsync` | the revision with its lineage, quality and alert facts, its input files, the move of the Case to it and its next job; of an `ANALYZE_CASE`, also the job's completion and the Case's finish |
| `ListStore.CaptureAsync` | a new Profile version, read against the current one |
| `JobStore.EnqueueAsync` | the job; of a re-analysis, also the end of the analyses it replaces |
| `JobStore.ResumeAsync` | the check that no job of the Case is open, and the job that goes on |
| `JobStore.CompleteAsync`, `FailAsync`, `ReleaseAsync`, `ReclaimExpiredAsync` | the job's new state, the owners' sweeps after a dead letter and the Case's finish |
| `DocumentStore.SaveAsync` | a fetch outcome, only while the page is queued under that job, so a late earlier job never overwrites a newer fetch |
| `SearchStore.QueueAsync`, `JudgmentLookupStore.QueueAsync` | the job and the run `QUEUED` under it (transactional outbox) |
| `JobStore.ClaimAsync` | the claim of every job taken in one round |

### The page store's writes

The page store's port (`Services/Ports/IDocumentStore`) assumes no transaction, so that a store without one shared with the job queue can take its place: each operation writes in an order whose every prefix is harmless, and the same operation run again completes it and then changes nothing.

| Operation | Writes, in order | A stop after the first leaves | Completed by |
|---|---|---|---|
| `QueueAsync` (a submit's pages to fetch) | each page `PENDING` under its job, unless already under it, and the keep; then the job of each page now `PENDING` | a page `PENDING` with no job | the job worker's upkeep, every round, once the page has been `PENDING` for `PageFetcher.StrandedAfter` (1 min) queues the job under the ids the page names, and the worker logs how many. A `FETCH_PAGE` job row is deleted only by `Document.DeleteFetchJobs`, never while its page is `PENDING`, so a `PENDING` page with no row is one never given its job. The next submit of the URL that day completes it sooner |
| `RemoveExpiredAsync` (the transient bound) | up to 500 transient pages past the bound read, the rest in the next rounds; their jobs deleted, then the pages, each only while the page is still transient, not `PENDING` and past the bound | a settled page with no job: answered as stored | the job worker's next round, which removes it |
| `SaveAsync` (the fetch's outcome), then the job store's `CompleteAsync` | the outcome, only under the page's job; then the job completed | a page stored, its job `RUNNING` | the job's lease expiring: run again, it stores the same outcome and completes |

The dead letter's sweep (`Document.FailDeadLettered`) is the one place left where the job table and the page table commit together. A power loss drops the newest writes first, so the prefixes above are the only states one can leave.

**The second implementation**, `CloudDocumentStore` (`Infra/PublicTextReading/GoogleCloud/Documents/`), keeps each page as an object of Cloud Storage changed only under its generation, and its fetch as a Cloud Tasks task instead of a job. Its writes, their order and what completes a stop are in [the cloud plan](../plan/cloud-platform.md#state). `DocumentStoreRulesTests` holds the port's rules with a row for each store.

`List.ListVersion` counts `list_profile` rows, which, because the table is append-only, changes with every capture and keys the cached retrieval index.

### Group commit

Every write goes through `SqliteDatabase.WriteAsync`. Each write runs as its own savepoint inside a shared transaction, and its caller resumes only after that transaction commits. Writes that arrive while a batch commits wait, then commit together, so concurrent jobs share one sync of the write-ahead log, so batches grow with load and add no delay when idle.

- Writes run in the order they were queued, and each sees the writes before it.
- A write that throws is rolled back to its savepoint alone, and only its caller gets the exception.
- An error after which SQLite rolls back the whole transaction (a full disk, an I/O error), or a failed commit, fails every write of its batch; nothing of the batch is stored.
- A batch that holds a durable write commits with `synchronous = FULL`, so that write survives a power loss once its call returns. A batch of replayable writes only, a job's writes that do not end it, commits with `NORMAL` and may lose its newest writes on power loss ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).
- A write must not call `WriteAsync` again; reads use their own connections.

Measured on golden cases with a scratch database: submitting 500 jobs takes about 0.15 s. The analysis is about 0.6 ms of CPU per case, so throughput is set by the single writer: with every commit synced, about 90 jobs/s with 4 workers, 230 with 16, 390 with 32 (the default) and 470 with 64; without a sync, about 230 with one worker and 480 with 32 or more. Both were measured before the end of a job became a durable write; the figures with every commit synced are the nearer ones. Storing one analysis takes about 1.3 ms without the commit, a claim about 2.7 ms with one worker. This document holds the throughput figures; others link here.

`temp_store = MEMORY` keeps a savepoint's sub-journal in memory for the whole write, so memory peaks at the largest single write: a lease reclaim of very many jobs, since every row it updates carries its payload.

- `synchronous` is set at the start of every batch, because a pooled connection keeps the value of its last batch and a durable write could else commit without a sync.
- A write once queued cannot be cancelled: it runs in some batch whatever its caller does, so the caller waits for its outcome.

### SQL catalog

All DML, and the connection settings (`PRAGMA`), lives in XML catalogs, one complete file per provider (`Aml.Infra/Persistence/Sql/Sql.<provider>.xml`; [decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)); DDL stays in the DbUp script. A statement:

```xml
<module name="Job">
  <statement id="Job.Claim" kind="Update">
    <description>Optimistic claim.</description>
    <sql><![CDATA[ UPDATE job ... ]]></sql>
  </statement>
</module>
```

- **Modules**: `System` (connection settings, ping), `Job` (`JobStore`), and one per store of a Context: `Case`, `List`, `Document`, `Search`, `JudgmentLookup`. The job queue is cross-cutting and knows no Context, so every `Job` statement names the `job` table alone (`RepositoryFilesTests`), and a store's statements about its own jobs live in its module (`Document.DeleteFetchJobs`, `Case.Finish`). Otherwise a statement lives in the module of the table it changes, or reads first.
- **Who runs what**: a statement's id is named only in the file that owns its module (`AML0021`, `build/Aml.Analyzers/Rules/sql-modules.txt`), so only that store runs it, except `Job.Enqueue`, which the other stores run through `JobQueue.TryEnqueueAsync` (in `JobStore.cs`), each in its own write.
- **Job owners** (`Infra/Jobs/IJobOwner`): where an owner's rows must commit with a job statement, the job store has each owner run its own statement in the same transaction: its `FailDeadLettered` with every statement that can dead-letter a job (`Job.Fail`, `Job.ReclaimExpired`, `Job.Release`), and the Case store's `Case.Finish` with every one that can end a job. Owners are registered wherever their table can hold rows: on the bank host the Case, page, search and lookup stores in either mode, since a database once run in process keeps its pages and their jobs; on the platform's host the page store only.
- **Checks** (`Sql.xsd` and `SqlCatalog`, any failure stops the start): the id is `Module.PascalName`, unique, its prefix the module's name; `kind` is `Select | Insert | Update | Delete | Pragma`; every statement has `description` and `sql`; every `Sql.*.xml` defines the same set of ids. The database health check executes `System.Ping`.

### Repository contract tests

`tests/Aml.Tests/Integration/` verifies repository behaviour on SQLite: round-trip, idempotency keys, exclusive job claim, late revisions, and lineage that follows a Profile into a new list version. Replacing the database means running the same suite against SQL Server or Oracle (Testcontainers); passing it is the acceptance criterion.
