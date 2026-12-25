# Pipeline, API and Batch

> Modules: Case and Adjudication Management owns Case state; Batch and Work Management owns execution; persistence is cross-cutting and lives in Aml.Infra.

## Case management

### Case lifecycle

The rule's home is [case and explanation: Case states](../domain/case-and-explanation.md#case-states), and for a complete and an incomplete revision [its revisions](../domain/case-and-explanation.md#revisions). How it is built: `CaseLifecycle.AfterAnalysis` recomputes the status after an analysis, with the rules of the [hard conflict gate](identity-adjudication.md#hard-conflict-gate) the [calibration weight](identity-adjudication.md#calibration-weight) and the pages the Case named (`RequestedPages.NotRead`) for CLOSED; `CaseLifecycle.IsComplete` tells a complete revision by its Case result ([case-level result](#case-level-result)). Queued, running and failed work is the job's status ([durable batch execution](#durable-batch-execution)).

### Version model

The rules' home is [case and explanation: revisions](../domain/case-and-explanation.md#revisions), what makes a new one [what starts an analysis](../domain/case-and-explanation.md#what-starts-an-analysis), and who writes Case state [who writes Case state](../domain/case-and-explanation.md#who-writes-case-state). How they are built: `CaseService` is the only writer of Case state.

- `currentAnalysisRevision`: latest accepted analysis.
- `effectiveResultRevision`: the effective revision. Step 14 of the [flow](#analyzecase-flow) publishes when the version and completeness checks pass ([case-level result](#case-level-result)). Publication has no endpoint.
- The revisions that come from a job: the pages a grounding search found by `SEARCH_WEB` ([grounding search](external-sources.md#grounding-search-source-3)), the pages of the Case's own URLs by `PIN_CASE_PAGES` ([received URL](external-sources.md#received-url-source-2)), the judgments a lookup found, and what it could not check, by `LOOK_UP_JUDGMENTS` ([the judgment lookup](external-sources.md#the-judgment-lookup-of-a-case)).
- A revision is the Case's current revision + 1, allocated optimistically: the primary key of `case_analysis` rejects a number another analysis already took. The repository then stores nothing and returns false; `CaseService` re-reads the Case, recomputes the number, status and changes, and tries again, at most `CaseService.MaxRevisionAttempts` (3) times before failing (`RevisionConflictException`, nothing written; the API answers it as `409 REVISION_CONFLICT`, [errors](#errors)). A `SEARCH_WEB`, `PIN_CASE_PAGES` or `LOOK_UP_JUDGMENTS` job's re-analysis does not retry this way: it reads the Case before its latest input, so a revision that took its number may carry newer input (corrected customer files from `POST …/analyses`, or another search's pages). Its revision is not written and the job is deferred (`INPUT_SUPERSEDED`): back to `PENDING` after the backoff with the attempt given back, so a lost race neither spends the retry budget nor dead-letters, and the next run reads the new latest input.
- A revision and its input files are written in one transaction ([atomic writes](#atomic-writes)).

### Idempotency and late results

Keys:

- Case creation: triggerEventId + subjectRef.
- Batch item: `ANALYZE_CASE` + triggerEventId + subjectRef (the job's idempotency key).
- Candidate Profile: source namespace + Profile ID.

Only a create and a batch item are idempotent; a re-analysis makes a new revision ([what starts an analysis](../domain/case-and-explanation.md#what-starts-an-analysis); a stage-result key is not built). A create repeated with the same trigger and subject finds the existing Case ([what a Case is](../domain/case-and-explanation.md#what-a-case-is)); two creates running at the same time store one first revision, and a Case left at revision 0 by an interrupted or failed create (the platform unavailable, the process stopped) gets its first analysis when the create is repeated. Such a Case is still being created: its `cases` row is written before the first analysis (so concurrent creates find one row), and the call that writes revision 1 is the one that created it (`201` with `Location`); every other call finds it (`200`). Until then `GET /api/v1/cases/{caseId}` and the list show it as any Case without a revision: status `OPEN`, `currentRevision` 0, no effective record (`view=summary`: no result, no hits, the conclusion 尚未分析), an empty revision list.

Late results ([revisions](../domain/case-and-explanation.md#revisions)): `Case.AcceptAnalysis` moves the Case only while `current_revision < @revision`.

### Case-level result

Proposed default, pending ResultPublicationPolicy approval ([open questions](../plan/open-questions.md#identity-policy)).

A Case aggregates every pair result in its analysis revision by precedence:

```text
NOT_EVALUATED > HIT > REVIEW > NO_HIT > NOT_APPLICABLE
```

- Any candidate not evaluated (`notEvaluatedProfiles`) and any candidate row not read (`unreadCandidateRows`, 1-based lines of 案件資訊, left out when none) makes the revision incomplete, its Case result NOT_EVALUATED: it is persisted but not published as the effective result. No other path gives a Case result NOT_EVALUATED (no pair result is ever NOT_EVALUATED), so the result alone says whether a revision is complete.
- HIT and REVIEW pairs are listed individually; aggregation never hides a pair.
- A Case with zero CandidateProfiles after a completed retrieval is NO_HIT; the retrieval scope is not recorded ([explainability](identity-adjudication.md#explainability)).

### Triggers

The rule's home is [case and explanation: what starts an analysis](../domain/case-and-explanation.md#what-starts-an-analysis) ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)). How it is built: an authorized manual re-analysis is `POST /api/v1/cases/{caseId}/analyses`; a list is imported by the [Profile import](#profile-import). Timed triggers are an [open question](../plan/open-questions.md#technology-governance).

### Decision records

The rules' home is [case and explanation: decision records](../domain/case-and-explanation.md#decision-records). How they are stored:

- **ImportedDecision**: read from the input files, with its verification status (`independentlyVerified`). There is no endpoint to submit decisions ([decisions: identity and identification](../decisions.md#identity-and-identification)).
- **SystemDecision**: [glossary](../domain/glossary.md#terms).
- **DispositionRecommendation**: advisory Article 22 recommendation (ON_LIST / NOT_ON_LIST) and its basis ([record](#dispositionrecommendation), [disposition recommendation](watchlist-and-adverse-information.md)).

## AnalyzeCase flow

1. create Case and accept AnalysisRevision;
2. pin customer, source and policy versions;
3. extract customer snapshot and quality findings;
4. normalize names, dates, documents and addresses;
5. retrieve CandidateHits;
6. deduplicate CandidateProfiles;
7. load pinned source Profile snapshots;
8. create field-level evidence;
9. run temporal/role and Hard Conflict gates;
10. produce SystemDecision;
11. evaluate source-condition policies;
12. form ScreeningAssessments;
13. evaluate DispositionPolicy (Article 22) and assign review priority;
14. assemble explanation and publish if version/completeness checks pass.

## Services

| Service (Aml.Services) | Serves | Calls |
|---|---|---|
| CaseService | the writes of `/api/v1/cases` (create, re-analysis) and of the Case's jobs, on a `CaseInput` read before it (`CaseInputGathering`, `CaseAnalysisJob` and `ListService` call the readers, Extraction and Data Quality) | `INewsStageReadings` (the stage readings of its attached news, awaited before the analysis; read in-process, [read ahead](watchlist-and-adverse-information.md#three-readers), or by the public-data platform with `Platform:Url` set, [platform settings](#platform-settings)), then `CaseAnalyzer` (Candidate and Identity Adjudication, Source Screening and Risk Assessment), `Cases.Explanation` (Explanation and Reporting), and `ProfileLineage` for the revision's lineage |
| StoredCases | the reads of `/api/v1/cases`: a Case and its summary, a hit, the revisions and one revision, the search by subject or trigger, the report's revision | `ICaseStore` only; writes nothing |
| ProfileLineage | `CaseService`, once an analysis, before its write attempts (a write retried after a lost revision number reuses it) | the list database: one query over all the Case's Profiles for the latest list version holding each file's content (`List.ProfileContentVersions`); a host without a list store records every Profile as from the Case's files |
| BatchService | `/api/v1/batches` (the submission through `CaseIntake`) | the job table (Batch and Work Management): it queues the jobs it is handed, reads a batch back (counts and a page of its jobs) and reruns its dead letters; the `JobDispatcher` runs each claimed job by the handler registered for its type ([job handlers](#job-handlers)); neither names a job type's owner |
| CaseIntake | `POST /api/v1/cases`, `POST …/analyses` and `POST /api/v1/batches`: the endpoints check the request's shape (references, the file names and sizes of a JSON body, `searchList`, the page URLs' rules), hand a multipart upload's file reading over unread (`UploadedFiles`, the host's file checks), and map a refusal (`IntakeRefusal`) to its problem; it does the rest | `CaseInputGathering` for the input, then `CaseService` (create or re-analyse) with the summary (`StoredCases`, the Case's `pageReading`; the Case's `PIN_CASE_PAGES` job queued by `CasePagesService`), or `BatchService` (the items as `ANALYZE_CASE` jobs) |
| CaseInputGathering | `CaseIntake` | in order: the named pages pinned (`PagePinning.PinAsync`; a page unknown, `REFUSED`, `FAILED` or still `PENDING` refuses the request as `PagesRefused`, a batch's pages pinned together); a multipart upload's files then read through the endpoint's reading (`UploadRefused` when its file checks refuse them), so a page refused answers before a file; the list search (`CaseListSearch`, after `ICaseInputFiles.RequireFilesOfTableRows`); the `pageUrls` of `POST /api/v1/cases` and of a batch's items received in one call (`CasePagesService.ReceiveAsync`; `…/analyses` takes none). The Case files are read once, once more after the list search, and once more when page URLs were received (each adds at least `網頁網址.json`); a batch item is read only when it asks for the search |
| CaseAnalysisJob | the `ANALYZE_CASE` job's handler; the batch of `/api/v1/batches` built as its jobs | its payload (`INVALID_PAYLOAD`) and the Case files' reader (`INVALID_INPUT`), then CaseService (the first revision) and CasePagesService (the Case's URLs) |
| CaseSearchJob | the `SEARCH_WEB` job's handler, and `POST /api/v1/cases/{caseId}/searches` | the Case (its latest input, its subject), `SearchService` for the run, `KeptPages` for its pages as they settle, the found pages pinned and the Case re-analysed (`CasePageReanalysis`) ([grounding search](external-sources.md#grounding-search-source-3)) |
| SearchService | `CaseSearchJob` (`GET /api/v1/cases/{caseId}/searches/{searchId}` reads the run's store itself) | the search run's store, saved after each query, and `IGroundingSearch` (one query at a time: `GroundingSearch` in process, or the platform); names no Case type |
| GroundingSearch | `SearchService` in the one-application mode; the platform's `searchWeb` | `IWebSearch` (the provider), the allowlist (`SearchFilter.Judge`), `PageReceiver` (the pages of the results kept, submitted transient) |
| KeptPages | `CaseSearchJob` | `IReceivedPages` (a run's kept pages by their ids, the wait and its bounds, `SEARCH_PAGES_PENDING`), and the found-page gate, by the run's own allowlist |
| CaseLookupJob | the `LOOK_UP_JUDGMENTS` job's handler, and `POST /api/v1/cases/{caseId}/lookups` | the Case (its latest input, its subject), `IJudgmentLookup`, `IReceivedPages` for the judgments' text, the run's store, the judgments pinned and the Case re-analysed (`CasePageReanalysis`) ([the judgment lookup](external-sources.md#the-judgment-lookup-of-a-case)) |
| CasePagesService | the `pageUrls` of `/api/v1/cases` and `/api/v1/batches` (through `CaseInputGathering`), and the Case's `pageReading` in its views; on the bank host in either mode | `IReceivedPages` (every URL of a request submitted in one call, the pages read as they stand), the job table (one `PIN_CASE_PAGES` a Case), and, in its job, the routine it shares with the grounding search's job (`CasePageReanalysis`: the Case then its latest input, the pages as they settle, one re-analysis through `CaseService`) ([received URL](external-sources.md#received-url-source-2)) |
| ListService | `/api/v1/profiles`; the `searchList` of `/api/v1/cases` and `/api/v1/batches` (through `CaseInputGathering`) | the list database, `ProfileIndex` and `ProfileMerge`; finds a subject's candidates, with the texts of those evaluated, from one list version (`SearchAsync`) |
| CaseListSearch | `CaseInputGathering`, for the `searchList` of `/api/v1/cases` and `/api/v1/batches` | the subject's search documents (`IdentityDecisionPolicy.SearchDocuments`), `ListService`'s search, and the Case's files that pin it (`名單搜尋.json`, each candidate's Profile text the caller did not send) |
| CaseCandidates | `/api/v1/cases/{caseId}/candidates` | `ICaseStore` (the latest input) and the Case reader: the candidates a Case was screened against, from its candidate table or its kept list search |
| PageReceiver | `/api/v1/pages` and the `pageIds` of `/api/v1/cases` and `/api/v1/batches` (pinned by `CaseInputGathering`), through the port `IReceivedPages`, in the one-application mode; the platform's `readUrls`, `getDocument` and `getDocuments`; `GroundingSearch`, for the pages a search found | the page store: the reuse rule, the pages queued for `FETCH_PAGE`, the [transient bound](platform-contract.md#transient-bound), the read as they settle. The pin of a `READ` page as a Case input file is the bank's, over the port in either mode (`PagePinning.PinAsync`, [where the page lives](external-sources.md#where-the-page-lives)) |
| PageFetcher | the `FETCH_PAGE` job's handler ([job handlers](#job-handlers)) | the fetch (`Infra/PublicTextReading/Web`) through the URL guard (`Infra/Net`), `PageReader` (`PageReadings`: the news digest, stage reading and vote; the page judgment), the page store for the outcome |

The module policies in Aml.Core are plain functions called by these services; they hold no state.

### Platform settings

Where a Case's stage readings and the received pages come from ([platform contract](platform-contract.md)):

- `Platform:Url` unset or empty (the default): `InProcessNewsStageReadings` runs the configured stage readers in the bank host, `CaseService` builds the digests of attached news there with the news model of `NewsModels:Directory`, and `PageReceiver` and `PageFetcher` receive, fetch, read and keep received pages there by the bank host's `FETCH_PAGE` jobs: the one-application mode.
- `Platform:Url` set: the root of the platform's host (`src/Aml.Platform`), an absolute `http` or `https` URL, else the start fails. A Case's stage readings and the digests of its attached news are then one `POST /v1/readings` per analysis (`Infra/PublicTextReading/Platform/PlatformNewsStageReadings`), and received pages are submitted and asked for by `POST /v1/documents` (every URL of one `POST /api/v1/pages` in one request), `GET /v1/documents/{pageId}` and `POST /v1/documents/lookup` (`Infra/PublicTextReading/Platform/PlatformDocuments` and `PlatformSubmission`: the same HttpClient, handler, timeout and error mapping), and each query of a grounding search is one `POST /v1/searches` (`Infra/Search/Platform/PlatformSearch`, the same again), and each answer of a judgment lookup one `POST /v1/lookups` (`Infra/PublicTextReading/Platform/PlatformJudgmentLookup`). The bank host then composes no fetcher and no page service, writes no `web_page` row and runs no `FETCH_PAGE` job ([where the page lives](external-sources.md#where-the-page-lives)), and composes no stage model, no news model and no search provider: it reads no `StageModels:*`, `NewsModels:*`, `Search:Provider` or `Search:Gemini:*` setting, so one the one-application start would refuse (a `NewsModels:Directory` that holds no models, an unknown `Search:Provider`) does not stop it. A `Search:AllowedHosts` does: the list is the platform's, and one kept here would seem to be in force.
  - The pages a Case or a batch submission names (`pageIds`) cost one `getDocuments` request each 500 distinct page ids of the whole submission, each distinct page id once however many items name it, asked with no wait and read as a stream a page a line; the read is bounded by `PlatformDocuments.IdleBound` (30 s without a line from when the next is read) and by `Platform:TimeoutSeconds` from its start ([the bank's client](platform-contract.md#operations)); a failure of it is `503 PLATFORM_UNAVAILABLE` and nothing is written. No limit on the number of `pageIds` exists beyond the request size (`Api:MaxRequestBytes`).
  - A Case's `pageUrls` (or every item's of one batch submission) are one `readUrls` request each 500 URLs and one `getDocuments` request each 500 distinct page ids, asked with no wait; its `PIN_CASE_PAGES` job asks for the pages still being read in one `getDocuments` with the wait `CasePages:PageWaitSeconds` (at most 500 ids, as a Case takes at most 500 URLs; [durable batch execution](#durable-batch-execution)), bounded by that wait plus `Platform:TimeoutSeconds`.
  - The grounding search's job asks for its kept pages with a wait, `Search:PageWaitSeconds` (default 30; whole seconds, as `getDocuments` takes them; at most half of `Batch:Timeout` and at most 300, the most `getDocuments` takes, the bounds every page-waiting job's wait obeys, `PageReceiving.ValidateWaits`; with a wait, `Search:MaxQueries` at most 50, as 50 queries × 10 results is the 500 distinct ids one read with a wait takes, `IReceivedPages.MaxWaitedPageIds`, the port's bound on either host; all checked by `SearchOptions.Validate`, else the start fails, its message naming the setting to lower; 0 turns the wait off and lifts the query bound; and, on a host that searches, so is that a run by `Search:MaxWaitMinutes` and the `Batch` settings ends within the [transient bound](platform-contract.md#transient-bound) of its pages), so its read is bounded by that wait plus `Platform:TimeoutSeconds` ([grounding search](external-sources.md#grounding-search-source-3)); past `Search:MaxWaitMinutes` an attempt asks with no wait. In the one-application mode the wait holds a worker while the pages' `FETCH_PAGE` jobs need one: with `Batch:MaxWorkers` 1 nothing is fetched during it, so it only delays the attempt, and `Search:PageWaitSeconds` 0 is the setting for such a host.
  - What a Case's news may weigh: its `readText` body carries every attached text once per item that asks for it (an ADVERSE_MEDIA Profile's or another hit Profile's), each pinned page's text once per person of the page, the names, and the JSON around them, written as UTF-8 without escaping (a CJK character is 3 bytes, not the 6 of `\uXXXX`). It is bounded by the platform's own `Api:MaxRequestBytes` (100 MB by default), which the bank host's limit on the Case it received does not bound: a page read once per person, or one text attached to several hit Profiles, can make the `readText` body larger than the Case's request. Above the platform's limit the platform answers `413`; the bank takes it, as any 4xx but 401, 403, 408 and 429, as a request the platform refused (`PlatformRequestRejectedException`): `500 INTERNAL_ERROR` on a synchronous call, and in a batch `EXCEPTION:PlatformRequestRejectedException`, dead-lettered at once without retry, since the same Case would be refused again. Set the platform's `Api:MaxRequestBytes` at least as high as the bank host's, with room for the pages' persons.
- `Platform:TimeoutSeconds`: one overall timeout for each call to the platform, by default `Batch:Timeout` (2 min), the deadline that already bounds one analysis; above zero and at most `Batch:Timeout`, else the start fails. It must be above the platform's own `Search:TimeoutSeconds` (its search provider's limit, 10 s by default) with 10 s for submitting the pages kept, so a provider timing out is answered `503`, and a paid answer given, before the client gives up ([platform contract](platform-contract.md#operations)).
  - With the default, a platform that hangs inside a batch job is cut off by the job's own deadline first: the attempt ends as `TIMEOUT` and is retried like any attempt. The client's timeout, `PLATFORM_UNAVAILABLE`, is seen on the synchronous `POST /api/v1/cases` and `POST …/analyses`, or in a job when `Platform:TimeoutSeconds` is set below the time the job has left.
  - It should not be set below the platform's `StageModels:LlmBudgetSeconds`, or a slow language model on the platform turns into an unavailable platform instead of a missing answer. Neither host can check this of the other: the two settings live on different hosts.

The platform's host reads the same `StageModels:*`, `NewsModels:Directory` (the news model of the digests `readText` answers, and of the received pages), `Batch:*` (`Batch:Timeout` also bounds its language-model budget; the rest govern its `FETCH_PAGE` worker as on the bank host) and `Api:MaxRequestBytes` settings as the bank host, and `Database:ConnectionString` for its own SQLite file (default `aml-platform.db`, [persistence](#persistence)). The two hosts must not share one database file: each host's worker dead-letters the job types it does not run, so the platform's would take the bank's Case jobs as `JOB_NOT_ON_THIS_HOST`. Its `/health` checks its database as the bank host's does (one query).

With `Platform:Role` (`evidence-api`, `search`, `acquisition`) that host is one of [three services](platform-contract.md#three-services) instead: it reads no `Database:ConnectionString`, and of `Batch:*` only `Batch:Timeout`, and it needs the [settings of its role](../plan/cloud-platform.md#settings). `evidence-api` reads `Platform:SearchUrl` where the bank host reads `Platform:Url`, with the same `Platform:Audience` and `Platform:TimeoutSeconds` (`Hosting/Host/PlatformClientConfiguration.cs`). There the timeout has no default: it should be above `search`'s `Search:TimeoutSeconds` and below both the bank host's `Platform:TimeoutSeconds` and the service's own Cloud Run timeout, so each side hears of a failure before it gives up. The settings live on different hosts, so no process checks that order; the definitions keep it (10 s, 90 s, 100 s and 120 s: `deploy/cloud/bank-api.tf`, `deploy/onprem/bank.yaml`). The code checks only that it is above zero and at most `Batch:Timeout`.

What stops the start: an unknown role; a role without `GoogleCloud:Bucket`, or a bucket without a role; a setting the role needs that is missing. That includes two the one process may leave out: `Search:Provider` on `search`, which would otherwise answer `501` for ever, and `StageModels:LlmUrl` on `evidence-api` and `acquisition`, without which attached news would be read by fewer readers and a page kept `READ` with no [judgment](external-sources.md#page-judgment), and nothing would read it again. The [judgment source](external-sources.md#court-judgments-source-1)'s account may be unset, and so may the classifier's and news models' directories; one half of the account without the other stops the start.

## REST resources

```text
POST /api/v1/cases
POST /api/v1/cases/{caseId}/analyses
POST /api/v1/cases/search                {subjectRef?, triggerEventId?, pageSize?, pageToken?}
GET  /api/v1/cases/{caseId}?view=full|summary
GET  /api/v1/cases/{caseId}/hits/{hit}?view=detail|summary&revision=
GET  /api/v1/cases/{caseId}/revisions
GET  /api/v1/cases/{caseId}/revisions/{revision}
GET  /api/v1/cases/{caseId}/report?view=summary|full&revision=&format=xlsx
GET  /api/v1/cases/{caseId}/candidates?source=table|search&top=
POST /api/v1/batches
GET  /api/v1/batches/{batchId}?view=summary|full&status=&pageSize=&pageToken=
POST /api/v1/batches/{batchId}/rerun
POST /api/v1/profiles/import
POST /api/v1/profiles/search             {name, top?}
GET  /api/v1/profiles/{profileId}?view=full|summary&version=
GET  /api/v1/profiles/{profileId}/versions
GET  /api/v1/profiles/merges
POST /api/v1/pages
GET  /api/v1/pages/{pageId}?view=summary|full
POST /api/v1/cases/{caseId}/searches
GET  /api/v1/cases/{caseId}/searches/{searchId}
POST /api/v1/cases/{caseId}/lookups
GET  /api/v1/cases/{caseId}/lookups/{lookupId}
GET  /api/v1/codes?kind=
GET  /api/v1/codes/{code}?kind=
GET  /api/v1/schemas
GET  /api/v1/schemas/{name}
```

Every route is in the group `/api/v1` (`BusinessApi.Root`, the prefix's one home, which the links and `Location` headers in answers start with too); when the version rises: [decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report). `/health` and `/openapi/v1.json` have no version.

A customer's name or reference is in no URL, since proxies and servers log URLs: the two searches that take one are `POST` with a JSON body. What a URL holds is a random Case, batch, search or lookup id, a page id, a Profile ID, a code, a page token (a creation time and a Case or job id) or an option. An export file's name and a page's URL travel in a body as well.

`/api/v1/codes` is the code catalog (`Core/Cases/Codes/CodeCatalog`): every code the system emits, with its kind, Chinese name, one-line meaning, the rule that emits it (a code an input file's reading gives names every reader that emits it: `TxtCaseReader`, `ProfileExportReader`, `CaseExport`) and the document section that defines it. A value with detail attached is listed under its key (`SOFT_DIFFERENCE（Jaccard …）` → `SOFT_DIFFERENCE`, `ENCODING_FALLBACK:<file>` → `ENCODING_FALLBACK`); a value joined with `；` holds several codes, each looked up on its own. Every enum a response, the report or a stored record writes is a kind with an entry for each value, among them `IDENTITY_DECISION`, `EVIDENCE_GROUP`, `RECOMMENDATION`, `PAIR_CHANGE`, `CASE_STATUS`, `JOB_STATUS`, `PAGE_STATUS`, `PUBLICATION_SOURCE`, `SEARCH_RUN_STATUS`, `NEWS_IDENTIFIER_KIND`, `SENSITIVITY` (the `x-sensitivity` of the [published schemas](#published-schemas)), `ASSUMPTION` (`wouldChangeIf[].assume`), `AML_RELEVANCE`, `RETRIEVAL_MODE`, `DATE_PRECISION` and `PERSON_GENDER` (a person's gender field, a kind apart from the evidence group `GENDER`); so is every closed set of string codes one writes: `JOB_TYPE` (the job table's `job_type`), `PROFILE_ORIGIN` (the lineage's `profiles[].origin`, listed in the report's 代碼), `SCORE_APPROVAL` (`evidenceScore.approval`), `U_SOURCE` (a match weight term's `uSource`, `NAME_STATISTICS:<country>` under its key) and `RELATED_PARTY_SIDE` (`relatedParties[].side`). A value whose type Core's catalog cannot name (`CASE_STATUS`, `PAIR_CHANGE`, and `JOB_STATUS` and `JOB_TYPE` of `Aml.Services`) is looked up by its kind. A test (`CodeCatalogFileTests`) reads every `enum` of the bank's and the platform's contract snapshots and fails on a value with no entry under its enum's kind, and on an enum array no kind is known for; another (`CodeCatalogTests`) holds each closed string set equal to its kind's entries. An entry is keyed by its kind and code together, so one spelling can be a code of several kinds (`CONFLICT` a comparison status, an evidence direction and an assumption; `UNCERTAIN` a comparison status and an AML relevance; `NONE` a support strength and a page category; `HIGH` and `LOW` a support strength and a review priority; `REVIEW` an identity decision and a result; `GENDER` and `NATIONALITY` an evidence group and a news identifier kind; `DOCUMENT` an evidence group and a list search route (`RETRIEVAL_ROUTE`, every route a Case's `retrieved[].route` or a Profile search writes); `PENDING` a job and a page status; `FAILED` a page and a search run status; `MISSING` an input problem and a publication source): `GET /api/v1/codes/{code}` then needs `kind=` (any case), and without it answers `400` `INVALID_REQUEST` naming the kinds; the list shows each such code once a kind ([decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)). `/api/v1/schemas` publishes the JSON Schemas of the stored records and of the views ([published schemas](#published-schemas)).

Every operation in the OpenAPI document (`/openapi/v1.json`) has a unique `operationId` (`createCase`, `getCase`, `getHit`, …), one tag for its business area (`Cases`, `Batches`, `Profiles`, `Sources` or `Reference data`) and a description of what it does and the business rules that apply ([decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)). The response examples are the GC-03 Case and hit summaries (`src/Aml.Api/Examples`), with a made-up Case id, subject reference, trigger event id and Profile name: the example of `createCase` and the `view=summary` example of `getCase` and `getHit`; and an invented search run (`search-run.json`) and judgment lookup (`judgment-lookup-run.json`), the examples of `getSearch` and `getLookup`, checked only against their schemas. The full views have no example, since they hold identifier values. A Golden Case test fails when GC-03's summaries no longer match the examples. The document and the published schemas are kept as contract snapshots; a test fails on any difference.

`POST /api/v1/cases` takes multipart form fields (`subjectRef`, `triggerEventId`, `files`, optional repeated `pageIds` and `pageUrls`, optional `searchList`) or a JSON body shaped as one batch item (`{subjectRef, triggerEventId, files: {name: text}, pageIds?: [..], pageUrls?: [..], searchList?}`); `POST …/analyses` takes `files`, `pageIds` and `searchList` as multipart, and each batch item may carry `pageIds`, `pageUrls` and `searchList`. Each named page must be `READ`, checked before the uploaded files and before the Case of `…/analyses` is looked up (a multipart request naming a pending page and sending no files is `409 PAGE_NOT_READY`; an unknown page on an unknown Case is `400 PAGE_UNUSABLE`, not `404`); it is pinned into the Case's input files as `網頁_<pageId>.json` and its persons screened by name (`SOURCE_PAGE`, [external sources](external-sources.md#matched-against-the-customer)). A batch pins its items' pages at submit. `pageUrls` (at most 500, `PageUrls.Max`) gives URLs whose pages the Case does not wait for: the pages already `READ` are pinned as a named page is, every URL is named in the input's `網頁網址.json`, and the pages still being read come later as a new revision by the Case's `PIN_CASE_PAGES` job ([received URL](external-sources.md#received-url-source-2)); a batch takes its items' URLs at submit, and the job of an item carries the pages, not the URLs. The answer of `POST /api/v1/cases` then holds `pageUrls` (`pinned`, `pending`, `notRead`: the pages by what they gave revision 1; only when this call created the Case), and both views of `GET /api/v1/cases/{caseId}`, and that answer, hold `pageReading` when the Case has the job: its `jobId`, `batchId` (the batch its job is queued under, which `POST /api/v1/batches/{batchId}/rerun` takes), `status` (`PENDING` or `RUNNING` while pages are still being read), `revision` (the one it wrote) and `errorCode` (`CASE_PAGES_PENDING` while it waits), read from the job row before the Case, so a job read as done has its revision in the Case read after it. `searchList` (a form field `true`/`false`, a JSON boolean, default `false`; on `POST /api/v1/cases`, `POST …/analyses` and each batch item) also has the subject's candidates found in the list database ([the list search of a Case](identity-adjudication.md#the-list-search-of-a-case)): after the subject is read, the input gains `名單搜尋.json` (the candidates and the list database version searched) and `名單資料_<id>.txt` with the stored text of each evaluated candidate the caller sent no file for, all of one list database version; a Profile or news file the request sends for a Profile that is no row of the candidate table is refused (`INPUT_UNREADABLE`, `NOT_IN_CASE_TABLE`). A batch searches at submit: such a file refuses the whole batch, and an item whose files cannot be read is queued unsearched and fails as `INVALID_INPUT` when it runs. Another value is `INVALID_REQUEST`. `POST /api/v1/batches` returns `202` with `Location: /api/v1/batches/{batchId}` and a `BatchSubmitted` body (`batchId`, `queued`, `duplicates`: the items whose idempotency key a job not dead-lettered already holds, which are not queued again, each naming that job by `idempotencyKey`, `batchId`, `jobId` and `status`, so the caller reads it at `GET /api/v1/batches/{batchId}`; when every item is a duplicate the new `batchId` has no job and reads as `404`). `POST /api/v1/cases` returns `201` with `Location` when this call wrote the Case's first revision, and `200` when a Case for the trigger and subject already had one: created earlier, or by a concurrent request. A Case whose first analysis failed (`503 PLATFORM_UNAVAILABLE`, say) has no revision yet and is still being created: the same request sent again writes revision 1 and answers `201` with `Location` ([idempotency](#idempotency-and-late-results)). A request body over `Api:MaxRequestBytes` (100 MB) is refused with `413` (`HTTP_ERROR`), multipart or JSON. Every `/api` response, errors included, is sent with `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`: answers hold personal data. For the same reason no framework log line carries the URL, its query or a body, and no request span carries the query ([request-line logging](platform-contract.md#operating-it), both hosts alike), and an uploaded file up to 5 MB is buffered in memory, not in a temp file.

- The revision record (`GET …/revisions/{revision}`) is the explanation and audit view ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).
- Authentication is OIDC/OAuth 2.0 with policy-based authorization, against the bank's Entra ID, wired when the user says ([decisions](../decisions.md#application-persistence-and-batch)).

### Profile import

`POST /api/v1/profiles/import` takes `名單資料_<id>.txt`, `.html` or `.htm` files (file pattern matched in any case), decoded as Case files are (UTF-16 by its byte order mark, else strict UTF-8, else CP950), and returns:

```text
profiles[]          profileId, profileKey, version, changed
rejected[]          file names not imported
encodingFallback[]  file names that are not UTF-8 and were read as CP950, imported or not
```

- The content hash is the SHA-256 of the normalized export text: an HTML page is first converted to its export text; the BOM is dropped, line endings become LF, trailing blanks on each line and trailing empty lines are removed. CRLF and LF copies, and the `.txt` and `.html` of one Profile, therefore hash the same.
- An unchanged hash keeps the current version; a different one captures a new version, and the old one is kept.
- Rejected: a name that is not a Profile file; one Profile twice in one import (for example `.txt` and `.html`); content whose `Profile_ID` is not the ID in the file name, or that the Profile reader cannot read.
- An import changes no Case: a Case that used an earlier version keeps it, and the next Case asking for the list search reads the new one ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).

### Retrieval and merges

- `POST /api/v1/profiles/search` (`INDEX_SEARCH`) and `GET /api/v1/cases/{caseId}/candidates` (`source=table`, the default: the Case's own candidate table, `CONTROLLED_SET`; `source=search`: the list search kept with its latest input, `INDEX_SEARCH`, empty when it asked for none) return candidates with `profileId`, `profileKey` (`DJ:<id>`), `matchedName`, `route`, `score`, `mode` and `truncated`, at most `top` (1 to 100, default 10). `truncated` is true on every candidate when the result holds fewer Profiles than matched, or more than `top` because exact alias and reading matches are never cut. The `INDEX_SEARCH` index is built from one list database version (the version is read before and after its Profiles, and a change in between reads them again; a list still changing after three reads fails the request with 503 `LIST_CHANGING`) and rebuilt on the first search after a capture.
- `GET /api/v1/profiles/{profileId}` (`DIRECT_REFERENCE`) returns one captured Profile, at its latest version unless `?version=` names another, with `profileId`, `profileKey`, `version`, `latestVersion`, `contentHash` and `capturedAt`. `view=full` (the default) adds the Profile as read. `view=summary` adds the record type, gender, names, citizenship, categories, keywords, roles, official-list entries and findings, and `full`, the link to the full view; like the Case summaries it holds no field marked `IDENTIFIER` and, of the `PERSONAL` fields, only names, so dates of birth and death, documents, other identifiers, addresses, relationships and sources are left out. Any other view is `INVALID_REQUEST`. Routes take the Profile ID with or without the `DJ:` prefix. `GET …/versions` lists every version with its content hash.
- `GET /api/v1/profiles/merges` returns `{ groups, rejected }`. Each group has `profileIds`, `profileKeys`, `edges` (each accepted merge with `a`, `b`, `basis` and `documentKey`) and `basis`; `rejected` lists every link of a would-be group that merges nothing, with `conflict`: the group's first contradicting pair as `MERGE_GENDER_CONFLICT(a,b)` or `MERGE_DOB_CONFLICT(a,b)`, or `OVERSIZED_GROUP` ([Profile-level deduplication](identity-adjudication.md#profile-level-deduplication)).

## Views

A Case, a hit and a Profile are returned whole by default; `view=summary` returns a summary, which leaves detail out and never adds any (`Core/Cases/State/CaseViews`, pure functions over the stored revision):

- **Case** (`GET /api/v1/cases/{caseId}`, `view=full` by default): the Case record (ids, status, current and effective revision, times), the full record of its effective revision (`effective`, left out when there is none) and the link to its revision list. Both Case views add `pageReading`, the Case's `PIN_CASE_PAGES` job, when it has one under a batch (a stored job without a batch id cannot be rerun and is left out) ([REST resources](#rest-resources)); each URL's outcome is the revision's `result.requestedPages`.
- **Case summary** (`view=summary`, also returned by `POST /api/v1/cases` and `POST …/analyses`): the Case's ids and status, the effective revision and its time, the case result, a conclusion sentence (`案件結果 <label>（<case result>，revision <n>）：<hits> 個 hit，<label> <k> 個…`, the hits counted by [result label](#result-labels) in the labels' order, each label once, followed by `；revision <m> 未完成，未取代此結果` when a newer revision is not complete) and one line per hit (Profile ID, key and name, pair result, review priority, identity decision, and a link to that hit's summary in the same revision). Hits whose pair result is HIT come first, then the rest by review priority, then hit number; at most 10 are listed and the rest counted in `omitted`, so a HIT is never omitted while a non-HIT line is listed. Without an effective revision there is no result, the conclusion says why and `revision` links the latest one (none before the first analysis). `newerRevisionIncomplete` marks a newer revision that is not complete and so did not replace the result. `judgmentLookup` (status, `complete`, the `incomplete` codes, `coverage`) and `webSearch` (status, `pagesNotRead`) say in fields what the Case's latest [judgment lookup](external-sources.md#the-judgment-lookup-of-a-case) and [grounding search](external-sources.md#grounding-search-source-3) did not check, each left out when the Case never asked for one. They are the runs' own, not the effective revision's: a run queued or failed shows, and so does one that came to the same and wrote no revision.
- **Hit** (`GET …/hits/{hit}`, `view=detail` by default): the full hit explanation ([explanation contents](#explanation-contents)).
- **Hit summary** (`view=summary`): the Profile, the source condition types that are HIT, the identity decision with its hard conflict or stage 3 row and its reason codes, the pair result and priority, up to 3 decisive pieces of evidence and `wouldChangeIf`. A direct document MATCH lists DOCUMENT as decisive evidence; a [direct name and birth MATCH](identity-adjudication.md#direct-name-and-birth-match) lists DATE_OF_BIRTH. Stage 3 rows 2 to 5 list the strongest support; otherwise the view lists conflicts whose code appears in the hit's reason codes, in reason-code order, so the deciding conflict comes first. A rule with no evidence of its own, such as a death before the subject's birth, lists none. On row 6 without conflicts the note 「僅前提條件相符」 stands in. The reason codes name the rule, such as a hard conflict downgraded to REVIEW for source quality (`SOURCE_QUALITY_DOWNGRADE`). Evidence is listed by group, status, strength and code, without the compared values; `detail` links the full hit.
- **Revision** (`GET …/revisions/{revision}`): the full record of one revision: result, explanation, lineage and data quality. Nothing is left out of it, unlike the summaries. `GET …/revisions` lists every revision with its time, case result, whether it is effective and how many changes it made against the previous effective revision (none for the first analysis or a revision without an explanation).

The hit views read the effective revision unless `?revision=` names another; any other `view` is `INVALID_REQUEST`. The full views hold identifier values; the summaries hold no field marked `IDENTIFIER` and, of the `PERSONAL` fields, only names ([data classification](system-overview.md#data-classification)). Views and revision records leave out null fields; the Case and hit summaries also leave out empty lists.

## Pagination

`POST /api/v1/cases/search` needs `subjectRef`, `triggerEventId` or both. It returns Cases ordered by creation time, then id, in pages of `pageSize` (default 20, at most 100), with `nextPageToken` only when more follow. The token is the sort key of the page's last Case, base64url-encoded; it is passed back unchanged as `pageToken`, and one this API did not issue is `INVALID_REQUEST`. Paging by key, not offset, never repeats a Case and skips none that existed when paging started; a Case created meanwhile appears on a later page if its creation time sorts after the current position.

`GET /api/v1/batches/{batchId}` pages its items the same way, by creation time, then job id, with `nextPageToken` null on the last page: `view=summary` (the default) lists the items not yet succeeded, `view=full` every item, and `status=` (`PENDING`, `RUNNING`, `SUCCEEDED`, `DEAD_LETTER`) the items in one status. A filter applies when each page is read, so an item whose status changes while paging can drop out of a filtered listing. The counts per status cover the whole batch as of that read.

## Errors

Every 4xx and 5xx response is an RFC 9457 problem (`application/problem+json`): `type`, `title`, `status`, `detail`, `errors[]` (what is wrong where) and `fix` (what to send instead). `type` is the problem's entry in the code catalog (kind `PROBLEM`, under which the bank host looks it up), `/api/v1/codes/{code}`, and `title` that entry's name, set as the problem is written (`Hosting/Host/ProblemResponses`) from the code texts each host composes: the bank host the whole catalog; the platform only the codes it answers with, the shared kernel's (`Core/SharedKernel/ProblemCodes`), the search's (`WebSearchCodes`) and the lookup's (`PersonLookupCodes`), never the Case's catalog. The catalog lists those same entries. A problem the framework raises (an unmatched route or unknown id, a parameter of the wrong type, a body that cannot be read, is over the size limit or arrives too slowly, a method the route does not allow, an unhandled exception) has the catalog description as `detail`, the request's `method` and `path` in `errors[]`, and the fix of its code:

| Code | Status | When |
|---|---|---|
| `INVALID_REQUEST` | 400 | a parameter or body the endpoint cannot use: a page URL that cannot be fetched (`errors[]` gives the `rule` it breaks, [received URL](external-sources.md#received-url-source-2)), a Case's `pageUrls` holding one (`{parameter: "pageUrls", index, rule}` per URL, never the URL) or more than 500 (`{parameter: "pageUrls", problem: "COUNT"}`), the whole request refused, no files, a `subjectRef` or `triggerEventId` missing, repeated, over 128 characters, with spaces at either end or holding control or format characters, a batch item that breaks any rule of `POST /api/v1/cases`, its file rules included (`errors[]` holds `{item, error}`: the item's index and the error `POST /api/v1/cases` would give), an unknown candidate source or view, a Profile search without `name`, a Case search without `subjectRef` or `triggerEventId`, a `top` or page size out of range or not a number, a page token this API did not issue, a field the operation does not have ([unknown fields](#unknown-fields)); `errors[]` lists the batch items by index or names the parameter, except for a value of the wrong type or a body that is not JSON, which the framework reports as above |
| `UNSUPPORTED_FILE` | 400 | a file that is not `.txt`, `.html` or `.htm`, or over 5 MB, or two files that read as one name (letter case is ignored), or a name that is not plain (a folder, a control character or one of `\ / : * ? " < > \|`, the same rule on every OS), as multipart or JSON; a multipart client's folder is dropped first and never echoed back. `errors[]` gives each file, cut to 100 characters, with its size and `problem` (`TYPE`, `SIZE`, `NAME`, `DUPLICATE`, `MISSING`) |
| `INPUT_INCOMPLETE` | 400 | a required input file is missing or not unique: exactly one `案件資訊*.txt`, and the subject's own file (`客戶-背景資料.txt` for a customer, `客戶-關聯人背景資料.txt` for a related party) |
| `INPUT_UNREADABLE` | 400 | a file that is not in the export layout; `errors[]` gives `file`, `table` and `problem` (`MISSING_SECTION`, `MISSING_COLUMN`, `MALFORMED`); also a `名單資料_<id>` file whose body declares another Profile_ID (`PROFILE_ID_MISMATCH`), and with `searchList` a Profile or news file for a Profile that is no row of the candidate table (`NOT_IN_CASE_TABLE`, [the list search of a Case](identity-adjudication.md#the-list-search-of-a-case)) |
| `PAGE_UNUSABLE` | 400 | `pageIds` names a page that is unknown, `REFUSED` or `FAILED`; `errors[]` gives `{parameter: "pageIds", pageId, status, problem}` per page; for a batch, any item's page refuses the whole batch |
| `PAGE_NOT_READY` | 409 | `pageIds` names a page still `PENDING` (and none unusable); `errors[]` gives each page with its status; fix: wait until `GET /api/v1/pages/{pageId}` says `READ` |
| `REVISION_CONFLICT` | 409 | `POST /api/v1/cases/{caseId}/analyses` while other analyses of the Case take its revision number at each of the three attempts ([version model](#version-model)); no revision written; fix: send the same request again |
| `NOT_FOUND` | 404 | an unknown case, revision, hit, batch, Profile, page, search run (or one of another Case), code or schema, or no such route; a search asked for a Case without an analysis |
| `SEARCH_NOT_CONFIGURED` | 501 | `POST /api/v1/cases/{caseId}/searches` on a host with no web search provider (`Search:Provider` unset) and no `Platform:Url`; nothing queued ([grounding search](external-sources.md#grounding-search-source-3)). The platform's `searchWeb` answers it too, and `SEARCH_UNAVAILABLE` (503) and `SEARCH_REJECTED` (422), to the bank host only ([platform contract](platform-contract.md#operations)) |
| `LOOKUP_NOT_CONFIGURED` | 501 | `POST /api/v1/cases/{caseId}/lookups` on a host without `Platform:Url`; nothing queued, and not an answer that no judgment names the customer ([the judgment lookup](external-sources.md#the-judgment-lookup-of-a-case)) |
| `HTTP_ERROR` | other 4xx | e.g. a method the route does not allow |
| `LIST_CHANGING` | 503 | a list search (`POST /api/v1/profiles/search`, or `searchList` on `POST /api/v1/cases`, `POST /api/v1/cases/{caseId}/analyses` or `POST /api/v1/batches`, where it refuses the whole batch) found the list database changing on each of three reads, as while a Profile import runs; `Retry-After: 1`; fix: send the same request again after it ([the list search of a Case](identity-adjudication.md#the-list-search-of-a-case)) |
| `PLATFORM_UNAVAILABLE` | 503 | with `Platform:Url` set, the public-data platform that reads the stage and the digest of attached news and keeps the received pages could not be reached, did not answer within `Platform:TimeoutSeconds`, answered 5xx, 408 or 429, or answered 200 with something that is not JSON, as a proxy's page; this host had no identity token to send, or the platform refused its identity with 401 or 403 ([identity of the caller](platform-contract.md#operating-it)); a news model that fails on the platform (its `500`) also arrives as this code (`PlatformUnavailableException`: on any endpoint that analyses a Case, on `POST /api/v1/pages` and `GET /api/v1/pages/{pageId}`, and on a Case or batch naming pages, the whole batch refused); the bank host analysed and queued nothing and wrote no revision; fix: send the same request again later |
| `LOOKUP_NOT_READY` | 503 | the platform's `lookupPersons` only, when its index is over five minutes old and could not be read anew ([platform contract](platform-contract.md#operations)); fix: send the same request again later |
| `LOOKUP_KIND_NOT_SUPPORTED` | 422 | the platform's `lookupPersons` only, for a `subjectKind` of `LEGAL_PERSON` ([platform contract](platform-contract.md#operations)): legal persons are not looked up yet, nothing was searched, and it is not an answer that nothing was found |
| `INTERNAL_ERROR` | 5xx | an unexpected failure (not a list being imported, which is `LIST_CHANGING`, nor the platform unavailable, `PLATFORM_UNAVAILABLE`); also the platform refusing the client's request (`PlatformRequestRejectedException`), a defect of the client, and an answer of the platform that is not the contract's (`InvalidDataException`: another shape, a value missing, unknown or not found in the text it was read from, [checked before use](platform-contract.md#operations)), with nothing written or pinned |

### Declared problems

The OpenAPI document declares these problem statuses for each operation, each as `application/problem+json` of the one schema `ProblemDetails`, whose shape is the one above (`Hosting/Host/ProblemSchema`; `traceId` is the framework's). `ContractTests` holds this table equal to the document. Two more can come from any URL and are declared nowhere: `404` where no route matches, and `405`.

| Operation | Problem statuses |
|---|---|
| `createCase` | 400, 408, 409, 413, 500, 503 |
| `reanalyzeCase` | 400, 404, 408, 409, 413, 415, 500, 503 |
| `findCases` | 400, 408, 413, 415, 500 |
| `getCase` | 400, 404, 500 |
| `getHit` | 400, 404, 500 |
| `listCaseCandidates` | 400, 404, 500 |
| `listRevisions` | 404, 500 |
| `getRevision` | 404, 500 |
| `getCaseReport` | 400, 404, 429, 500 |
| `searchWeb` | 404, 500, 501 |
| `getSearch` | 404, 500 |
| `lookUpJudgments` | 404, 500, 501 |
| `getLookup` | 404, 500 |
| `submitBatch` | 400, 408, 409, 413, 415, 500, 503 |
| `getBatchStatus` | 400, 404, 500 |
| `rerunBatch` | 404, 500 |
| `importProfiles` | 400, 408, 413, 415, 500 |
| `searchProfiles` | 400, 408, 413, 415, 500, 503 |
| `getProfile` | 400, 404, 500 |
| `listProfileVersions` | 404, 500 |
| `listProfileMerges` | 500 |
| `fetchPages` | 400, 408, 413, 415, 500, 503 |
| `getPage` | 400, 404, 500, 503 |
| `listCodes` | 500 |
| `getCode` | 400, 404, 500 |
| `listSchemas` | 500 |
| `getSchema` | 404, 500 |

`createCase` takes two content types and reads them itself, so another one is its `400`, not a `415`.

### Unknown fields

A JSON body with a property its type does not have, or a multipart form with a field or file part the operation does not have, is refused whole with `400 INVALID_REQUEST`: `errors[]` is `{parameter: "body", problem: "UNKNOWN_FIELD"}`, inside `{item, error}` for a batch item, and `fix` lists the fields the operation takes. Otherwise a misspelt `pageIds` or `pageUrls` would analyse a Case without the page and say nothing. The name sent is the caller's text and is never echoed. Names are matched in any letter case, as both readers match them. A file name (a key of `files`) is not a field. A JSON body holding a field or a file name twice is unreadable, `400 INVALID_REQUEST`: the last would win, and an earlier `pageIds` be dropped as silently. An unknown query parameter is ignored.

The rule belongs to the request types and to the options requests are read with (`Api/Host/RequestFields`, `UnmappedMemberHandling`), not to `AmlJson.Options`, which reads stored records. The schemas of those types say `additionalProperties: false`; an answer's schema does not.

### Input files

A missing Profile file is not an input problem: that candidate is `NOT_EVALUATED` and so is the revision's Case result (incomplete). The required-file check runs in the case reader (`TxtCaseReader.RequiredFileProblem`), which reports every unusable input as `CaseInputException`; the endpoints turn it into a problem, and a batch job into `INVALID_INPUT`.

Uploads accept `.txt`, `.html` and `.htm` files (extension in any case) up to 5 MB each: a multipart file by its own bytes, a file sent as JSON text (a batch item or a JSON `POST /api/v1/cases`) by its UTF-8 encoding, so the same CP950 export counts larger as JSON. A JSON item that is null, lacks `subjectRef` or `triggerEventId`, has a file name with a path or characters not allowed in a file name, or has a null file content is refused, as is a form that repeats `subjectRef` or `triggerEventId`. Multipart uploads are read as raw bytes, and every file, an HTML page included, is decoded by the same rule ([encoding](extraction-and-normalization.md#encoding)): UTF-16 when a UTF-16 byte order mark says so, else strict UTF-8 (BOM dropped), else CP950 (Big5) with an `ENCODING_FALLBACK:<file>` finding; a page's meta charset is not followed. A page fetched for a received URL is decoded otherwise ([web text](external-sources.md#main-text-of-a-web-page)). The reader records each file's SHA-256 as its source hash on the case input (`SourceHashes`): of the uploaded bytes for an upload, of the UTF-8 encoding of the text for JSON input and for the search job's re-analysis (`SEARCH_WEB`, run on the stored text); `POST …/analyses` is multipart and hashes the uploaded bytes. The hashes are stored in the revision's lineage ([lineage and quality](#lineage-and-quality)). Each revision stores its input files as decoded text for re-analysis.

## Data contracts

### Published schemas

The stored analysis result and explanation, each revision's lineage and quality, and the [views](#views) over them are Core records serialized with `AmlJson.Options` (camelCase, enums as UPPER_SNAKE strings, nulls left out). Their JSON Schemas are generated from the records with the .NET `JsonSchemaExporter` and served by `GET /api/v1/schemas/{name}`: the stored records `case-analysis`, `case-explanation`, `analysis-lineage`, `analysis-quality` and `revision`, and the views `case-detail`, `case-summary`, `hit-summary`, `revision-line` and `case-page`. A Profile key or page id is a string, and a list of them a list of strings none of which may be null, as reading a null id fails; a Case, trigger event or search run id is a string too, and so are a job id, a batch id and an idempotency key in the schemas and the OpenAPI document (a page-reading job's `jobId` and `batchId`, a batch's `duplicates` a list of strings). The schemas are the reference for field names and meanings; this section explains the main records and concepts.

- Every field carries a description, taken from `[Description]` on the record.
- `schemaVersion` is in every stored result and explanation and in the schema `$id` (`aml:CaseAnalysis:v<schemaVersion>`). A changed record raises it (an added optional field does not), and the PoC database is rebuilt ([structure](#structure)).
- Personal data is marked `x-sensitivity`: `PERSONAL` for names, dates of birth and death, addresses and text quoting them; `IDENTIFIER` for document and identifier numbers, masked or not. A field that can hold either, such as the subject and Profile values of a comparison row, carries `IDENTIFIER`. An unmarked field is public ([security and privacy](system-overview.md#data-classification)).
- Codes in any field are explained by `GET /api/v1/codes` ([code catalog](#rest-resources)).

### Core identifiers

- `caseId`
- `subjectRef`
- `triggerEventId`
- `revision` (`analysisRevision` on a batch item)
- `profileKey = "DJ:" + profileId` for a list Profile; the Case and hit views carry both. `WEB:<pageId>-<n>` is a person on a page, the same key whether the page was received (retrieval mode `SOURCE_PAGE`) or found by the grounding search (`SOURCE_SEARCH`), `candidateRows` 0; `JY:<judgment id>-<n>` a person of a court judgment (`SOURCE_JUDGMENT`), `candidateRows` 0 too ([external sources](external-sources.md#common-path))
- `pageId` of each page a revision used, with its text hash (lineage `pages`)
- `listVersion` and `contentHash` of each Profile a revision used (lineage)
- `batchId / jobId`

### CustomerSnapshot

The record is `ScreenedSubject`, the customer or one related party: role and relationship, names, gender, date of birth, nationalities, document, reference number, tax ID, occupation, addresses, employments, relatives, party type and findings. It is not part of the stored result: the revision stores its input files instead, with their hashes in the lineage.

### SourceProfileSnapshot

The record is `SourceProfile`, at `profile` of each hit: profile key, record type, gender, names, dates of birth and death with precision, countries (citizenship, address, allegation), documents and other identifiers, address lines, categories, keywords, roles, relationships, official-list entry, findings and source references.

### CandidateRow

One row of the candidate table in 案件資訊, read by header label ([candidate table](extraction-and-normalization.md#candidate-table)):

```yaml
matchedName: 張文華       # 姓名/名稱
profileId: "14001741"     # 名單資料編號
legacyReason: null        # 理由; ImportedDecision only, never evidence
isRca: false              # true when Is RCA? reads YES
flags:                    # source flags exactly as read
  pep: YES | NO | MISSING | UNPARSEABLE           # Name Property → PEP
  blacklist: YES | NO | MISSING | UNPARSEABLE     # Name Property → 黑名單
  adverseNews: YES | NO | MISSING | UNPARSEABLE   # Name Property → 負面新聞
  rca: YES | NO | MISSING | UNPARSEABLE           # Is RCA? as read
```

`NO` is a value, not unknown ([flag reading](extraction-and-normalization.md#source-flags)). `rca` is kept so a NO can be told apart from a blank; it is not one of the three list flags. How the flags, `isRca` and the categories decide the list types, and how several rows of one Profile are merged flag by flag, is in [screening and sources: flags and category](../domain/screening-and-sources.md#flags-and-category); a flag no row gives stays MISSING.

### CandidateHit

A retrieval occurrence produced by a name or route. It is not a person and not a decision.

### CandidateProfile

A deduplicated Profile with all matching hits attached.

### Evidence

```yaml
group: DATE_OF_BIRTH
direction: PREREQUISITE | SUPPORT | CONFLICT | NEUTRAL
status: EXACT | PARTIAL | CONFLICT | UNCERTAIN
      | SUBJECT_MISSING | PROFILE_MISSING
strength: NONE | LOW | MEDIUM | HIGH | UNIQUE
detail: BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE   # code, see /api/v1/codes
note: null                # reviewer text
sources: null             # text-read evidence only (STATED_*, the AGE_IMPLAUSIBLE_AT_DOCUMENT hint): the documents it rests on,
                          # by the explanation's source ids (DOC1, <key>#news-2, a page id, <key>#notes); left out when null
                          # (evidence sources: identity-adjudication.md#calibration-weight)
isSupport: false          # derived: direction is SUPPORT
```

| status | When |
|---|---|
| `EXACT` | values identical after normalization |
| `PARTIAL` | only part agrees (spelling variant, name order, birth year only); the explanation says which part |
| `CONFLICT` | same field, same period, values genuinely differ |
| `UNCERTAIN` | both present but ambiguous, from different periods or period unknown; direction is NEUTRAL |
| `SUBJECT_MISSING` / `PROFILE_MISSING` | one side has no value; no other status is allowed then |

`PREREQUISITE` marks NAME, NATIONALITY and GENDER evidence: compared and shown, never counted as support ([identity adjudication](identity-adjudication.md#hit-prerequisites-and-direct-identifiers)).

### IdentityResult

The identity decision of one hit, at `identity` in the stored result; the hit's `profile` carries the `profileKey`.

```yaml
evidence: {}              # one Evidence per evidence group, keyed by group
hardConflict: null        # stage 1 code, e.g. IMPOSSIBLE_AGE_AT_REPORTED_EVENT
stage3Row: 4              # 1 to 6; null for direct MATCH, hard conflicts and some non-Person records
decision: NO_MATCH | REVIEW | PROBABLE_MATCH | MATCH
reasonCodes: []           # the first is the deciding reason
matchWeight:              # person subject against a Person record only, else null; never a probability
  parameterVersion: fs-synthetic-2-t1   # the set in force: the default set or Identity:FellegiSunterParameters
  total: 1.48             # bits: the sum of the terms
  terms: [{ level: NAME:EXACT, m: 0.784, u: 0.281, weight: 1.48, uSource: null }]   # one a compared group; m, u null: unweighted
```

`Identity:FellegiSunterParameters` names a JSON file that replaces the default parameter set at startup; the file may be partial (each field it leaves out takes the default's value, a `levels` object replaces the whole table), and one that is not a valid set stops the start ([calibration weight](identity-adjudication.md#calibration-weight)).

What an identity MATCH (made in one of the ways of the [decision policy](identity-adjudication.md#decision-policy)) is: [case and explanation: identification, not disposition](../domain/case-and-explanation.md#identification-not-disposition); what the explanation restates of the decision: [the explanation](../domain/case-and-explanation.md#the-explanation).

### SourceConditionResult

```yaml
type: SANCTION | PEP | RCA | SIE | OFFICIAL_WANTED_LIST
    | OTHER_OFFICIAL_LIST | ADVERSE_MEDIA | BANK_INTERNAL_LIST | UNKNOWN
status: HIT | NOT_HIT | UNKNOWN
basis: FLAG | CATEGORY_MAPPING | UNMAPPED | PAGE_READING | PAGE_JUDGMENT
                          # PAGE_READING: a received page's person; PAGE_JUDGMENT: a firm its judgment names
riskCategories: []        # e.g. [FRAUD, TAX_EVASION]; ADVERSE_MEDIA only
legalStage: UNKNOWN       # UNKNOWN | ALLEGED | INDICTED | WANTED | CONVICTED | ACQUITTED | DISMISSED;
                          # source wording preserved, never upgraded
amlRelevance: null        # ADVERSE_MEDIA only: RELATED | UNRELATED | UNCERTAIN
policyVersion: source-policy-0.5
reasonCodes: []
pepType: null             # PEP and RCA only, see /api/v1/codes
program: null             # SANCTION with a confirmed measure: the list name
jurisdiction: null        # SANCTION with a confirmed measure: the authority
legalStageBasis: null     # the rule that gave legalStage (kind LEGAL_STAGE_BASIS in /api/v1/codes);
                          # null exactly when legalStage is UNKNOWN
```

The record is `SourceCondition`, at `conditions` of each hit. `type` is the bank's list type; `UNKNOWN` is an unmapped source category, left for the reviewer; `riskCategories` carries what the source alleges ([decisions: sources and list types](../decisions.md#sources-and-list-types)). What a "Fraud HIT" is, and the category and legal-stage values: [screening and sources: risk categories](../domain/screening-and-sources.md#risk-categories), [legal stage](../domain/screening-and-sources.md#legal-stage). `legalStageBasis` names the rule that read the stage from attached news (ADVERSE_MEDIA) or `STAGE_OFFICIAL_WANTED_LIST` for an active official wanted list; the explanation shows it as `法律階段 CONVICTED（依據：<name>（<code>））` ([stage from attached news](watchlist-and-adverse-information.md#stage-from-attached-news)). `amlRelevance` feeds Article 22 ② ([disposition recommendation](watchlist-and-adverse-information.md#article-22-2-adverse-news-unrelated-to-mltfpf)).

### ScreeningAssessment

```text
HIT | NO_HIT | REVIEW | NOT_APPLICABLE | NOT_EVALUATED
```

#### Combination matrix

The matrix and its rules have their home in [screening and sources: combination matrix](../domain/screening-and-sources.md#combination-matrix) (the ruling: [decisions: identity and identification](../decisions.md#identity-and-identification)). `AssessmentPolicy` applies it; a candidate Profile not evaluated is listed in `notEvaluatedProfiles`. Case-level aggregation is the [case-level result](#case-level-result).

#### Result labels

The three labels, the label of each matrix cell and of each Case result, and how results are counted have their home in [screening and sources: result labels](../domain/screening-and-sources.md#result-labels) (the ruling: [decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)). One function words a result, `Cases/Assessment/ResultLabels.Of`, and a pair's result with its [leaning](../domain/screening-and-sources.md#leaning-of-a-review), `ResultLabels.Of(result, leaning)`, which words a REVIEW leaning toward NO_MATCH `ResultLabels.ReviewLeaningNoMatch` (不符合（待審核）), one leaning toward MATCH `ResultLabels.ReviewLeaningMatch` (符合（待審核）), and any other result by its own label. The leaning is decided once, by `AssessmentPolicy.Assess` (`PairAssessment.Leaning`, one value `Leaning`: `NONE`, `TOWARD_NO_MATCH` or `TOWARD_MATCH`, beside the reason code it still emits, `REVIEW_LEANS_NO_MATCH` or `REVIEW_LEANS_MATCH`), and carried as the hit's `leaning` in the stored result and the explanation, and as each side's `fromLeaning` / `toLeaning` of a change. Every pair result worded for a person reads the second: the hit summary's conclusion, the report's 命中 結果 cell and the 變更 table's results. A Case result reads the first: the Case summary's conclusion, its counts ([how they are counted](../domain/screening-and-sources.md#result-labels)) and the 說明 Case result. No other word table exists. Where results are counted (the Case summary's conclusion), `ResultLabels.InOrder` gives the order. Every result code is in the code catalog named by its label, so `/api/v1/codes` and the report's 代碼 table resolve it: `NO_HIT`, `REVIEW`, `NOT_APPLICABLE` and `NOT_EVALUATED` as `SCREENING_RESULT` (`REVIEW` also says what it means as an identity decision), and `HIT`, one code that is also a condition status, in its single `CONDITION_STATUS` entry named 條件成立／符合, with both meanings.

### DispositionRecommendation

```yaml
recommendation: ON_LIST | NOT_ON_LIST   # null when no rule resolves the pair
reasonCodes: []           # e.g. ART22_FOREIGN_PEP_PRESUMPTION
pendingChecks: []         # checks still to run outside the system, with or without a recommendation
advisory: true            # always: the final selection happens outside the system
```

The recommendation's rules, that it never changes the IdentityResult or the SourceConditionResults among them: [screening and sources: disposition recommendation](../domain/screening-and-sources.md#disposition-recommendation).

### VerificationRecord

The system has no verification-record type. It lists each triggered check as a code in `pendingChecks` of the DispositionRecommendation: `EMPLOYMENT_RELEVANCE`, `FORMER_PEP_INFLUENCE`, `REGION_RELEVANCE`, `IDENTITY_CHECK`, `JUDGMENT_PARTY_IDENTITY`, and `CONFIRM_NATIONALITY` from ①. The checks are performed and recorded outside the system ([decisions: identity and identification](../decisions.md#identity-and-identification)); their types, search outcomes, conclusions and rules are in [screening and sources: verification records](../domain/screening-and-sources.md#verification-records).

### Field value state

An input field that can be absent or unclear carries a value state: `FieldValue` (the tax ID) and each `Address`.

```yaml
value: null               # the value as read; null when MISSING
state: PRESENT | MISSING | AMBIGUOUS
detail: null              # finding code, e.g. MALFORMED, POSTAL_CODE_ONLY
```

An address keeps its raw and normalized text, its country and a `conflict` flag set when the block's country field contradicts the address text (FIELD_CONFLICT). A value the reader cannot parse is a finding (`UNPARSEABLE:<field>`), not a state; a date carries its precision (YEAR, MONTH or DAY).

"Missing" is always expressed by the state, never by an empty string (Oracle stores `''` as NULL; see [writing rules](#writing-rules)).

### Explanation contents

What a hit's explanation must hold has its home in [case and explanation: what a hit's explanation holds](../domain/case-and-explanation.md#what-a-hits-explanation-holds). How the revision record's `explanation` carries it, per pair:

- hit reason: the hit number, the screened subject (`customer` or `related party` with name), `profileId`, `profileKey`, `profileName`, `matchedNames`, `isRca` (the table's `Is RCA?`), `sourceCategories`, `attachedNews`, and the source conditions below;
- comparison table ([the nine fields](../domain/case-and-explanation.md#the-comparison-table)): each row with subject value, Profile value, comparisonStatus, `difference` (codes, joined with `；`) and `note`; the Profile's related people past the first five are in `relatedParties`;
- related parties named by the bank data (`SUBJECT`) and by the Profile (`PROFILE`);
- evidence, conflicts, unknown fields and reason codes;
- `wouldChangeIf` ([what would change the decision](../domain/case-and-explanation.md#what-would-change-the-decision)): an agreeing document that would be a direct document match has no `stage3Row` and the decision MATCH, and a full DOB more than two years off, or a different valid national identity number where the gate would close it, is the stage 1 rule, so its line has no `stage3Row` and the decision NO_MATCH ([contrastive explanation](identity-adjudication.md#contrastive-explanation));
- source conditions, DispositionRecommendation and the pending verification checks;
- the five-part summary;
- `evidenceScore` ([the evidence score](../domain/case-and-explanation.md#the-evidence-score), [scoring rule](scoring-rule.md#explanation)): one row per evidence group and per source condition, each with its points, source kind and factor, status, level, direction, code and the documents it rests on; the notes by code; the sums; the policy version and its approval (`PROPOSED`); and the note. A revision stored before it reads it as null.

Only a pair in REVIEW carries `reviewPriority`, the order of the review queue. It is HIGH for a MATCH whose source condition is UNKNOWN, a raised Sanction condition or a PROBABLE_MATCH; NORMAL for stage 3 row 5, and for a PROBABLE_MATCH whose attached news [disagrees with the Profile](identity-adjudication.md#birth-date-and-gender-stated-in-a-source), unless a raised Sanction condition takes precedence; LOW otherwise. Every pair carries `pairReasonCodes` (e.g. `SOURCE_CONDITION_UNKNOWN`, `ATTACHED_NEWS_DISAGREES_WITH_PROFILE`, `REVIEW_LEANS_NO_MATCH` and `REVIEW_LEANS_MATCH`: [leaning of a REVIEW](../domain/screening-and-sources.md#leaning-of-a-review), which word the result [不符合（待審核） or 符合（待審核）](#result-labels); `SUBJECT_KEY_DATA_MISSING`: [insufficient data of a REVIEW](../domain/screening-and-sources.md#insufficient-data-of-a-review), the missing fields listed in the identity result's `missingKeyFields` and named in the summary's `keyEvidenceOrGaps`); per Case, `notEvaluatedProfiles` and `changesFromPreviousRevision`, compared against the last effective revision (`ADDED`, `REMOVED`, `RESULT_CHANGED`, `IDENTITY_CHANGED`, `REASONS_CHANGED`, each with `profileId`, `profileKey`, from and to, and a result's leaning on each side). The comparison (`RevisionChanges`) keeps each pair's leaning beside its result and leaves the leaning's own pair code (`REVIEW_LEANS_NO_MATCH`, `REVIEW_LEANS_MATCH`) out of the reasons it compares: that code changes only the wording, so a pair that stays REVIEW and gains or loses a leaning toward NO_MATCH, whose identity reasons are unchanged, has no change. A leaning toward MATCH follows a PROBABLE_MATCH's stage 3 row and the strong counter-evidence beside it, so a pair that gains or loses it shows what changed under it: `IDENTITY_CHANGED` for the decision, `REASONS_CHANGED` for a row's reason or a counter-evidence code, and `RESULT_CHANGED` with each side's leaning where its result changed too; counter-evidence held only in the evidence (a conflict status, a model-read Profile) changes the wording alone and shows no change, as the leaning toward NO_MATCH does.

The summary's rules have their home in [case and explanation: the summary](../domain/case-and-explanation.md#the-summary). A decision in words with its code in brackets, so a reviewer can read the sentence and an auditor can still look the code up in `/api/v1/codes`: `身分判斷：很可能是同一人（PROBABLE_MATCH，第三階段第 4 列）；對外結果：待審核（REVIEW），複核優先序高（HIGH）；理由：在可得精度內一致（CONSISTENT_AT_AVAILABLE_PRECISION）…`. Each source is listed with `ref`. `ExplanationBuilder` decides which sentence a hit gets and with what values; the sentences themselves are pure members of `SummarySentences` (summary, conclusion, key evidence, conditions) and `ComparisonWords` (the nine fields and the comparison table's values), values in and text out.

### Lineage and quality

Each revision is stored with:

- **lineage**, whose content has its home in [case and explanation: lineage](../domain/case-and-explanation.md#lineage); how it is stored: each input file's SHA-256; each Profile's source, `LIST_DATABASE` with the list database version or `CASE_FILES`; the stored format's version is `StoredFormat.Version` ([structure](#structure)); the analysis date is `as_of`, the bank's local date in `Analysis:TimeZone` ([real dates](identity-adjudication.md#real-dates)); the [news models](watchlist-and-adverse-information.md#news-models)' version is `news_model_version`, else null; the received pages are `pages_json`, else null; the name statistics are the statistics file with the factor and the whole-number limit of the [common-name guard](identity-adjudication.md#direct-name-and-birth-match), each within the range the start checks (`name_frequency_json`; null on a revision stored before it); the [match weight](identity-adjudication.md#calibration-weight)'s parameter set is `match_weight_parameters` (script 0005; null on a revision stored before it); the [scoring rule](scoring-rule.md)'s policy version is `score_policy_version`, `scorePolicyVersion` (script 0007; null on a revision stored before it);
- **quality**: comparison cells in total and by missing, uncertain and conflict, with their rates; Profiles not evaluated; data quality findings counted by code, once per hit. The Golden metrics compute their cell rates with the same function (`AnalysisQuality.Of`).

## Case report

`GET /api/v1/cases/{caseId}/report` returns the report of the effective revision, or `?revision=`, in the format `?format=` names (`xlsx`, the default and the one built; [decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)). The report is built once and knows no format: `CaseReport.Of` (`Core/Cases/Report/`) restates the stored revision as twelve named tables (`ReportTable`, its columns `ReportColumn` with header, field, meaning and whether the column identifies) and adds nothing; the view (`ReportView`, summary or full) decides which columns it holds. Every table's name and columns and every fixed cell text are in `CaseReport.Wording.cs`; the methods that fill the rows hold no wording. A sink writes it in one format (`ICaseReportSink` in `Services/Ports`, beside the storage ports, since a port taking a `Stream` is I/O that Core may not name; its `ReportFormat` gives the name, media type and file extension). The xlsx sink, `Infra/Cases/Report/Xlsx/XlsxReportSink`, writes each table as a sheet with a bold, frozen and filterable header row through `Xlsx`, with the standard library. The composition root registers the sinks, and the endpoint picks the one whose format is asked for. The hit number joins the tables:

| Table | Rows |
|---|---|
| 說明 | the Case (ids, status, revision, analysis time in UTC, case result as its [label](#result-labels) (結果) and code (結果代碼), conclusion, changes, and where there are any the unread candidate rows by line and the number of named pages not read), lineage (input file hashes, Profile versions, rule versions, the news model version when the models ran, each country's name statistics with its two numbers, the scoring policy of the evidence score), quality counts and rates (named by the statuses they count: 無資料, 無法判定, 不一致), and a data dictionary naming the field and meaning of every column |
| 命中 | one per hit: Profile, list categories, HIT conditions, identity decision, stage 3 row, hard conflict, reason codes, pair result as its [label](#result-labels) (結果) and code (結果代碼), review priority worded as 比對 words a status, `一般（NORMAL）` (kind `REVIEW_PRIORITY`, in the words of [review priority](../domain/screening-and-sources.md#review-priority)), Article 22 recommendation, findings, unknown fields, `wouldChangeIf`, the summary sentences, the news summary (full view only), the evidence score's identity sum and its notes by code |
| 比對 | one per comparison row: field, the compared values (full view only; a missing one reads 無資料, the JSON keeps null), status worded by its catalog name with the code, `一致（EXACT）` (一致, 部分一致, 不一致, 無法判定, 無資料: [decisions](../decisions.md#business-api-data-and-case-report); the code also in 代碼) and difference |
| 證據 | one per support and conflict item: group (kind `EVIDENCE_GROUP`, named as the summary names it), direction, status, strength and detail; the direction and the status worded as 比對 words a status, `支持（SUPPORT）`, `一致（EXACT）` (the directions 前提, 支持, 不一致 and 中性 are catalogued as `EVIDENCE_DIRECTION`, the direction `CONFLICT` an entry of its own beside the status's); the strength worded the same way, `高（HIGH）` (kind `EVIDENCE_STRENGTH`, in the words of [support strength](../domain/identity-rules.md#support-strength)); each code also in 代碼, under its kind |
| 證據分數 | one per row of the [evidence score](scoring-rule.md#explanation): the question (identity or the list type), group or condition, direction, status and level (worded as in 證據), code, source kind, factor, points and the documents it rests on; it decides nothing |
| 來源 | one per source: ref, id, name and URL (full view only), dates, use and whether it is attached to the Profile |
| 新聞人物 | one per person the [news digest](watchlist-and-adverse-information.md#news-digest) names: name (full view only), match to the Profile person, roles, party, mentions and the identifiers written next to the name (full view only) |
| 新聞事件 | one per news event: type, certainty, source, actor (full view only), actor match, date as written and resolved, agency, offences and their risk categories, amount, penalty, requested penalty, finality and the quoted sentence (full view only) |
| 模型人物 | one per person or organisation the [news models](watchlist-and-adverse-information.md#news-models) found: name and other forms (full view only), organisation or not, party, whether it is the Profile person, mentions and model version; empty without the models |
| 模型事件 | one per event the news models read: name (full view only), type, certainty, probability and the sentence (full view only) |
| 變更 | one per change from the previous effective revision; every result on it (an added pair's to, a removed pair's from, both sides of a result change; `RevisionChanges.Result`) worded as [label](#result-labels) and code, `待審核（REVIEW）`, a leaning REVIEW `不符合（待審核）（REVIEW）` or `符合（待審核）（REVIEW）`, any other value as stored; none where there is no earlier effective revision, which 說明 says, none for a Profile this revision could not evaluate, which 說明 lists (its pair is not gone), and none for a leaning that alone changes ([explanation contents](#explanation-contents)) |
| 代碼 | every catalogued code the other tables show, with its kind, Chinese name and meaning; a code whose value's type a table knows under that type's kind (a strength `NONE` as a strength, never as the page category; the identity decision and the result `REVIEW`, each evidence group, the Case status, a news person's identifier kinds, both sides of an identity change), any other bare cell whose code is of several kinds not at all; a typed code belongs to its column, so a column the summary view leaves out (a news person's 識別資訊) takes its codes out of 代碼 too |

`view=summary`, the default, holds what the summaries hold: no `IDENTIFIER` field, no compared value or note and, of personal data, only the Profile's main name. `view=full` adds the screened subject, matched names, the five summary sentences (they quote compared values and notes; the decision, its reason codes, the result and the priority have columns of their own in both views), compared values, notes, and source names and URLs (a news title can quote personal data). The 說明 conclusion is the Case summary's for the effective revision; another revision's says which revision is effective. A value joined with `；`, or with `,` in a change, is looked up as several codes for 代碼. A cell is a value (text, a number, a time or empty), never formatted text: how it looks is the sink's. Times are UTC. The file is named `case-<caseId>-revision-<n>.<extension>`, the extension and media type the sink's format's, and sent with `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`, and each report issued is logged with its Case, revision and view, never its content (`Aml.Api.Report`); the entry is written before the transfer, so it does not prove the file arrived. An unknown `view` or `format` is `INVALID_REQUEST` (its `fix` names the formats built), checked before the Case is read; an unknown Case or revision, or a Case without an effective revision and no `?revision=`, is `404`.

In xlsx, text is a text cell formatted as Text, never a formula, and Excel does not flag text that looks like a number; characters XML cannot carry are dropped, text over 32,767 characters is cut with a note, and literal `_xHHHH_` text is then escaped so Excel shows it as given (the limit counts the text shown, not the escapes). URLs are text, not links. The same revision gives the same bytes on the same .NET runtime; another runtime may compress differently.

Known limits of the xlsx sink:

- A downloaded file opens in Excel's Protected View (Mark of the Web); it has no macros, links or external references to enable.
- Excel saves text it was given as formula-like (`=`, `+`, `-`, `@` first) as text in `.xlsx`; saved as CSV and reopened, such a value can run as a formula. The sink does not alter values to prevent it.
- Cells are inline strings, which Excel, LibreOffice and openpyxl read; a reader that supports only shared strings may fail on them.

How it is sent:

- The report is written in memory before the response starts, so a failure while building it is a `500` problem, not a cut file (a transfer the client aborts can still end short of `Content-Length`), and the response carries `Content-Length` and `Content-Disposition: attachment` with the file name, encoded by ASP.NET Core. `ZipArchive` writes synchronously, which ASP.NET Core forbids on the response body, so the xlsx sink never writes there. An xlsx report is tens of kilobytes; a Case large enough for the copy to matter would stream from a temporary file instead.
- There are no range requests, `ETag` or `Last-Modified`: a `no-store` response is not resumed or revalidated.
- Reports are built a few at a time: a concurrency limit (ASP.NET Core rate limiting) lets `Api:ReportConcurrency` (default 16) build at once and `Api:ReportQueue` (default 64) wait, oldest first. A request past both is refused before the Case is read, with `429`, `Retry-After: 1` and an `HTTP_ERROR` problem; other endpoints are not limited. The limit is per instance, not per user; values that cannot work (concurrency under 1, a negative queue) stop the start. An xlsx report takes about 1 ms of CPU and 13 KB for a Golden Case, so the limit mainly bounds the database reads and memory a burst takes.
- Telemetry: each report issued adds to `aml.reports` and records `aml.report.duration` (ms, reads included, the wait for a permit not: that is `aspnetcore.rate_limiting.request.time_in_queue`) and `aml.report.size` (bytes), each tagged with `view`; a `BuildCaseReport` trace span carries the view and, once the Case is found, its id and the revision. Rejected requests appear in ASP.NET Core's own rate-limiting metrics (`aspnetcore.rate_limiting.*`) and as `429` in the HTTP server metrics.
- The app adds no response compression, output caching or CORS. When a deployment adds them: leave the report out of compression (an `.xlsx` is already a zip, and compressing a response that holds secrets over HTTPS invites BREACH) and out of output caching, which caches whatever it is told regardless of `no-store`; a browser client on another origin reads the file name only if CORS exposes `Content-Disposition`. The endpoint needs an authorization policy once authentication is wired; limits per user and alerts on bulk downloads of personal data wait for it ([open questions](../plan/open-questions.md#case-and-execution)).

## Durable batch execution

A database job table ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)) with:

```text
jobId, jobType, batchId, idempotencyKey, caseId, analysisRevision,
status, priority, attemptCount, nextAttemptAt, leaseOwner, leaseExpiry,
createdAt, completedAt, errorCode, releaseCount, payload
```

The payload is stored in the job row, so a restart loses nothing. An `ANALYZE_CASE`'s payload is the customer's whole input, so the write that makes the job `SUCCEEDED` clears it (`Job.Complete`): nothing reads it afterwards, and the Case's input is in `case_input`. A `DEAD_LETTER` job keeps its payload, which a rerun needs, until its item is submitted again (`Job.GiveUpKey`). The other types' payloads hold no customer data and stay; a succeeded `FETCH_PAGE` can be queued again from its own (`Page.RequeueFetchJob`, [the page store's writes](#the-page-stores-writes)). Indexes and column order are in [structure](#structure).

Job types:

| Type | Queued by | Payload | Runs |
|---|---|---|---|
| `ANALYZE_CASE` | `POST /api/v1/batches` | subjectRef, triggerEventId, files | Case creation and first analysis, as `POST /api/v1/cases`; then the Case's `PIN_CASE_PAGES` queued when its files name pages still being read |
| `PIN_CASE_PAGES` | `POST /api/v1/cases` with `pageUrls`, or an `ANALYZE_CASE` whose item had them, after the first revision, when some page was still being read; with `caseId` set from the start | caseId, the ids of the pages still being read, the time they were asked for (no URL, no customer data) | read those pages, waiting up to `CasePages:PageWaitSeconds` an attempt, defer itself (`CASE_PAGES_PENDING`) while any is `PENDING` within `CasePages:MaxWaitMinutes` of the request, then pin the pages `READ` into the Case's latest input and re-analyse it as one new revision ([received URL](external-sources.md#received-url-source-2)) |
| `FETCH_PAGE` | `POST /api/v1/pages` (one-application mode) or the platform's `readUrls`, for each page that needs a fetch, in the transaction that marks the page `PENDING` | pageId, url (no customer data) | fetch through the URL guard, read the persons, store the page `READ`, `REFUSED` or `FAILED`, also `FAILED` with the error code when dead-lettered by any path, in the dead letter's transaction ([external sources](external-sources.md#received-url-source-2)); completes with no Case |
| `SEARCH_WEB` | `POST /api/v1/cases/{caseId}/searches` (a provider composed, or `Platform:Url` set), in the transaction that stores the search run | searchId (no customer data) | build the queries from the Case's latest input, ask each of the grounding search (which queues or reuses the pages of the results kept), storing the run after each, defer itself (`SEARCH_PAGES_PENDING`) while any is `PENDING`, then re-analyse the Case with the pages the found-page gate lets through as a new revision; the run `FAILED` with the error code when dead-lettered by any path, in the dead letter's transaction ([grounding search](external-sources.md#grounding-search-source-3)) |
| `LOOK_UP_JUDGMENTS` | `POST /api/v1/cases/{caseId}/lookups` (`Platform:Url` set), in the transaction that stores the lookup run | lookupId (no customer data) | ask the platform for the judgments naming the Case's subject, every answer read, pin those found and re-analyse the Case as a new revision when anything changed; the run `FAILED` as a search run is ([the judgment lookup](external-sources.md#the-judgment-lookup-of-a-case)) |

Each host runs the job types it has the services for, from its own job table, with the same `JobWorker` and `JobDispatcher` (`Aml.Hosting`; retries, deadline, dead letter and shutdown alike): the bank host `ANALYZE_CASE`, `PIN_CASE_PAGES` and `FETCH_PAGE` in the one-application mode, and `SEARCH_WEB` there when a search provider is composed (`Search:Provider`); `ANALYZE_CASE`, `PIN_CASE_PAGES`, `SEARCH_WEB` and `LOOK_UP_JUDGMENTS` with `Platform:Url` set; the platform `FETCH_PAGE` only. A job of a type the host does not run, such as a `FETCH_PAGE` left in the bank's table from before the switch to `Platform:Url`, is dead-lettered at once as `JOB_NOT_ON_THIS_HOST`; a type no host knows (`JobTypes.All`), as `INVALID_PAYLOAD`.

Job statuses: `PENDING`, `RUNNING`, `SUCCEEDED` (with `caseId` and `analysisRevision`; a `FETCH_PAGE` has neither, its outcome is on the page; a `SEARCH_WEB`, a `PIN_CASE_PAGES` and a `LOOK_UP_JUDGMENTS` have the Case and the revision they wrote themselves, none when they wrote none; a `PIN_CASE_PAGES` has its Case from when it is queued), `DEAD_LETTER`. `GET /api/v1/batches/{batchId}` reports counts per status and, a page at a time ([pagination](#pagination)), the items with their idempotency key (every job queued here has one; a row stored without one is answered without it), attempts, `caseId`, `analysisRevision` and `errorCode`, for every batch.

### Job handlers

`JobDispatcher` (`Services/Jobs/`) claims, leases and times jobs, and hands each to the `IJobHandler` its host registered for the job's type (`Services/Jobs/JobHandler.cs`); what an attempt came to is written by its `JobOutcomeRecorder`: the outcome under the lease (complete, fail with the backoff, defer, release on a stop), the lease renewal before a handler's write, and the outcome of an exception the handler leaves unmapped. The job error codes the dispatcher and the store write are held by `JobOutcome`. It names no owner of a job type; each owner registers its handler where its host composes it and translates its own exceptions. `BatchService` is the caller's side of a batch only (submit, read, rerun), on the bank host.

| Type | Handler (registered by) |
|---|---|
| `ANALYZE_CASE` | `CaseAnalysisJob` (the bank host's `Program`) |
| `PIN_CASE_PAGES` | `CasePagesService` (the bank host's `Program`) |
| `SEARCH_WEB` | `CaseSearchJob` (the bank host's `Program`; without a provider it dead-letters `JOB_NOT_ON_THIS_HOST`) |
| `LOOK_UP_JUDGMENTS` | `CaseLookupJob` (the bank host's `Program`; without `Platform:Url` it dead-letters `JOB_NOT_ON_THIS_HOST`) |
| `FETCH_PAGE` | `PageFetcher` (`AddPageReading`: the bank host in the one-application mode, and the platform) |

An attempt (`JobAttempt`: the job's id and payload, whether it is the last, its deadline, and the lease renewal to call before a write) comes to one outcome (`JobOutcome`):

| Outcome | The job |
|---|---|
| `Done` | `SUCCEEDED`, with the Case and revision when it wrote one |
| `DeadLetter(code)` | `DEAD_LETTER` at once: running it again cannot help |
| `Retry(code)` | `PENDING` after the backoff, the attempt spent; `DEAD_LETTER` on the last attempt |
| `Defer(code)` | `PENDING` after `Batch:RetryDelay`, or the backoff, the attempt given back; never dead-letters |

An exception goes first to the handler (`IJobHandler.Outcome`), then to the dispatcher, which knows only the shared kernel's: while the host is stopping, an exception that is a cancellation (`OperationCanceledException`), or wraps only cancellations (along its `InnerException`s; an `AggregateException` with inners all of which are, or wrap, cancellations), is taken as the stop, and the job is released ([job claim](#job-claim); the attempt given back, not a failed attempt recorded). The code cannot tell the stop from another cancellation, so a handler's own deadline or an HTTP timeout surfacing as a cancellation at that moment is released too, as before, not retried as `TIMEOUT`. An aggregate holding a cancellation beside another exception is not the stop: while stopping, its first inner that is not a cancellation, nested aggregates flattened (`AggregateException.Flatten`), is the exception judged, so a nested aggregate is judged as the flat one with the same inners (elsewhere an aggregate is judged whole, `EXCEPTION:AggregateException`). Decided 2026-12-11, replacing the release of 2026-11-07 whatever threw, which left a provider fault, a bug or a failed write unrecorded and its attempt refunded; the wrapping case keeps that rule's reason, a store's error wrapping the cancellation. Microsoft.Data.Sqlite (10.0) surfaces a cancelled command as `TaskCanceledException` (before the command or between rows; a running statement is not interrupted), so a store needs no other case. Anything else thrown while stopping is recorded as when the host is not stopping, every outcome write taking no token; an outcome that cannot be written is logged as a warning and the job returns when its lease expires. The completion write is never the stop: its failure is an attempt failed, as any other, so a job whose work is stored but whose completion write fails on its last attempt dead-letters as `EXCEPTION:<type>` with its output already stored (what a retry of each type does then: checkpoint, under [controls](#controls)). `PlatformRequestRejectedException` dead-letters as `EXCEPTION:<type>`; a cancellation retries as `TIMEOUT`; `PlatformUnavailableException` as `PLATFORM_UNAVAILABLE`; any other as `EXCEPTION:<type>`. A handler whose `Outcome` throws, or answers `Done` for a failed attempt, is at fault itself: the dispatcher records the attempt's own exception as above and logs a warning, so no job is left `RUNNING` and no failure is recorded as a success. A handler reads its payload inside the attempt, under its deadline, with `JobPayload.Read`, the same for every job type: a payload whose JSON reading throws `JsonException`, `ArgumentNullException` or `NotSupportedException`, or that lacks a field, is `INVALID_PAYLOAD`, dead-lettered (for `FETCH_PAGE` the last two were faults before the handlers), and anything else thrown while reading it is a fault, `EXCEPTION:<type>`, retried as any. Before each claim, every handler's upkeep runs (`PageFetcher` queues the jobs of pages left `PENDING` without one).

### Controls

Jobs are claimed optimistically ([job claim](#job-claim)).

| Control | How |
|---|---|
| bounded workers | at most `Batch:MaxWorkers` (32) jobs running; an empty queue is polled every `Batch:PollInterval` (2 s) |
| timeout | `Batch:Timeout` (2 min) per job; past it the job writes no revision and fails with `TIMEOUT` |
| host shutdown | the worker waits up to `Batch:ShutdownTimeout` (2.5 min) for every job to settle; an interrupted job goes back to `PENDING` |
| lease | `Batch:Lease` (5 min) from the claim; renewed just before the revision is written; a job that lost its lease stops without writing ([job claim](#job-claim)) |
| retry budget | `Batch:MaxAttempts` (3); backoff `Batch:RetryDelay` (10 s), doubling per attempt |
| missing stage answer | before the last attempt: no revision, fails with `STAGE_NO_ANSWER`, retried; the last attempt writes the revision and succeeds. A `FETCH_PAGE` job's missing [page judgment](external-sources.md#page-judgment) answer is the same: retried under this code, the last attempt stores the page `UNANSWERED` |
| superseded re-analysis | the re-analysis of a `SEARCH_WEB`, a `PIN_CASE_PAGES` or a `LOOK_UP_JUDGMENTS` overtaken by a newer revision writes nothing and is deferred with `INPUT_SUPERSEDED`: `PENDING` after the backoff, the attempt given back, never dead-lettered from here ([version model](#version-model)) |
| pages pending | a `SEARCH_WEB` whose kept pages are not all read after the attempt's wait (`Search:PageWaitSeconds`, default 30 s) writes nothing more and is deferred with `SEARCH_PAGES_PENDING`: `PENDING` after `Batch:RetryDelay`, the attempt given back, never dead-lettered from here; each page's own `FETCH_PAGE` ends `READ`, `REFUSED` or `FAILED`, and `Search:MaxWaitMinutes` (default 60) after the search the run goes on without the pages still `PENDING` ([grounding search](external-sources.md#grounding-search-source-3)), so the wait ends. A `PIN_CASE_PAGES` is the same under `CASE_PAGES_PENDING` with its own two settings (below) |
| idempotency key | unique across the job table; a repeated `ANALYZE_CASE` is reported as a duplicate, with the job that holds the key, unless that job is in `DEAD_LETTER` ([idempotency keys](#durable-batch-execution)) |
| checkpoint | a retry after a crash or a failed completion write finds the work stored. `LOOK_UP_JUDGMENTS`: the lookup's result in the Case's input names the run, so the revision it wrote is found by it ([once each](external-sources.md#the-judgment-lookup-of-a-case)). `ANALYZE_CASE`: the Case takes the job's id, and `CaseService.CreateOrGetAsync` returns a Case already past revision 0 as it stands, writing no second revision ([idempotency](#idempotency-and-late-results)); the pages job it queued is not queued again (one idempotency key per Case). `SEARCH_WEB`: the run is saved `COMPLETED` before the job's completion write, and a run already `COMPLETED` is answered with its stored Case and revision (`CaseSearchJob.RunAsync`). Each found page's file the run writes names the run (`searchId`, [grounding search](external-sources.md#grounding-search-source-3)), and no client can send one (`搜尋網頁_<pageId>.json`, not an accepted type), and a file's hash covers the run's id, so no other work's revision holds a found file of that name and hash. Before the job writes a revision it saves the run's write intent in its own write, ahead of the Case's: the Case revision it read and the found files it is about to write, by name and SHA-256 as the revision's lineage will hold them (`search_run.write_intent`, `Search.SaveWriteIntent`, through `SearchService`; not part of the run the API answers, kept by a rerun's `Search.RequeueRerun`). Every attempt, once its pages are settled, reads the intent (`Search.GetWriteIntent`) and looks at the revisions after its basis, earliest first: the first whose lineage holds any of its files is the run's, and the attempt writes none, saves the run `COMPLETED` and succeeds naming that revision. This holds whatever happened between the attempts: the input replaced (run A writes revision 2 and fails before its save, `POST /api/v1/cases/{caseId}/analyses` replaces the input without the found files as revision 3: A's retry, or the rerun of its dead letter, records revision 2 and writes nothing, so the Case has revisions 1 to 3 and its latest input no found page, the request's effect, not undone), a pinned page read again since with a new record, or both. No revision holding them (the write refused as `INPUT_SUPERSEDED`, failed, or never reached), or no intent, means no write happened: the attempt compares the pages with the input as a first attempt does and, writing, saves a new intent over the old. `PIN_CASE_PAGES`: one job a Case, queued with at least one page (a payload without one is `INVALID_PAYLOAD`), and only it settles the pages it was queued with (no client can send `網頁網址.json`: every intake takes only `.txt`, `.html` and `.htm` files, `Uploads.Accepted`), so a latest input holding all of them settled (each with its use in `網頁網址.json`) means the job wrote its revision: the retry writes none, even when a page it found unsettled has settled since, and succeeds naming that revision, the first of the latest revisions whose results all hold its pages settled (`CasePagesService.RunAsync`); a re-analysis with new files between the attempts drops `網頁網址.json`, and the retry pins the pages into that input as a new revision. `FETCH_PAGE`: a page the job already stored `READ` or `REFUSED` is its result: the retry fetches nothing, calls no model and succeeds (`PageFetcher.FetchAsync`), and `Page.SavePage` stores nothing over it; a page still `PENDING` after a retryable failure is fetched again. `FAILED` is stored only on a last attempt or for a dead job, so only a rerun meets it, and a rerun fetches again |
| durability | the submit is durable; a job's own writes commit without a log sync |
| failed/dead-letter | `DEAD_LETTER` when the budget is spent, or at once for an unusable payload or input; error codes below |
| outcome not recorded | a database error while recording the result is logged as a warning; the job returns to the queue when its lease expires |
| operator re-run | `POST /api/v1/batches/{batchId}/rerun` gives dead-lettered items a fresh budget, except one submitted again since; in the same transaction, before the jobs leave `DEAD_LETTER`, the `FAILED` search run of each rerun `SEARCH_WEB` goes back to `WAITING` when it had searched, else `QUEUED`, its problem and completion cleared (`Search.RequeueRerun`, run by the search store as a [job owner](#sql-catalog), then `Job.Rerun`), and a `FAILED` judgment lookup back to `QUEUED` (`JudgmentLookup.RequeueRerun`); a Case's `PIN_CASE_PAGES` job is queued under a batch of its own, named by the Case's `pageReading.batchId`, so its dead letter is rerun the same way; a page's `FETCH_PAGE` job too, by the `batchId` of `GET /api/v1/pages/{pageId}` (on a host that reads pages itself; with `Platform:Url` the job is the platform's) |

**A Case's page job's settings** (`CasePagesOptions`, read on the bank host in either mode):

| Setting | Default | Rule |
|---|---|---|
| `CasePages:MaxWaitMinutes` | 60 | how long after the Case asked for its pages the `PIN_CASE_PAGES` job waits for them; then the pages still `PENDING` are `PAGE_NOT_SETTLED` and the job pins the rest; above zero |
| `CasePages:PageWaitSeconds` | 30 | how long one attempt waits for them before it defers itself; whole seconds, 0 to half of `Batch:Timeout` and at most 300 |

The judgment lookup's one setting is `JudgmentLookup:MaxJudgments` ([the client](external-sources.md#the-judgment-lookup-of-a-case)).

The page job's are the search's two settings for another job, not the same keys: each job's overall wait is its own operational choice (a search's pages are those it found itself, held for a bounded time; a Case's URLs are pages a caller supplied, kept), while both waits obey one set of bounds (`PageReceiving.ValidateWaits`, checked at the start, else it fails naming the setting), since both read the pages the same way (one `getDocuments` an attempt, at most 300 s). The defaults are the search's: a page's fetch and reading mostly end within 30 s, so most jobs complete in their first attempt.

**Bounded workers.** A finished job's slot is refilled at once. With the ONNX models configured, a Case's attached news is read on the processor, from tenths of a second for a short item to seconds for a long one ([cost](watchlist-and-adverse-information.md#three-readers)). While the running jobs mostly wait on the language model, more workers finish a batch sooner; once the processor is saturated they add no throughput, every running job takes longer, and an attempt that passes `Batch:Timeout` is retried. The model work of the running jobs is not limited further inside the process.

**Timeout and cancellation.**

- The timeout is measured on the injected `TimeProvider`, like every other time of a job.
- The analysis itself is not interrupted, but the language-model calls awaited before it take the job's token (its deadline linked with the host stopping, [cost](watchlist-and-adverse-information.md#three-readers)), so on either no further call starts. A job past its deadline does not write its revision.
- On host shutdown the running analyses are cancelled and the worker waits for every job to settle; `Batch:ShutdownTimeout` sets the host's shutdown timeout. An analysis already stored records its outcome. Any other job goes back to `PENDING` at once without spending an attempt, within the release limit ([job claim](#job-claim)); its Case, if stored, is reused when it runs again.
- The settings are checked at startup: `Batch:Timeout` must be below `Batch:Lease`, and `Batch:ShutdownTimeout` above `Batch:Timeout`.

**Missing stage answer.** It applies to `ANALYZE_CASE` and to the re-analysis of a `SEARCH_WEB` or a `LOOK_UP_JUDGMENTS` alike.

- When a configured stage model's answer is missing on any raised condition (HIT or UNKNOWN with `STAGE_READER_NO_ANSWER`, [a missing answer](watchlist-and-adverse-information.md#three-readers)) and the job has attempts left, `CaseService` writes no revision and the job fails with `STAGE_NO_ANSWER`, retried after the backoff (`CaseLifecycle.StageAnswerMissing`). `JobDispatcher` passes whether the claimed attempt is the last (`attemptCount` ≥ `Batch:MaxAttempts`). A NOT_HIT condition keeps the indicator and is written at once.
- The last attempt writes the revision, with UNKNOWN and the indicator on the hits whose answer is still missing, and the job succeeds: a model that is down leaves a revision a reviewer can see, not a `DEAD_LETTER`.
- Until then the Case (a batch item's, created on the first attempt under the job's id) stays at revision 0: `GET /api/v1/cases/{caseId}` answers `200` with the Case at status `OPEN`, `currentRevision` 0 and no effective record (`view=summary`: no effective revision, no result, no hits and the conclusion 尚未分析), and its revision list is empty. The batch item reads `PENDING` with `errorCode` `STAGE_NO_ANSWER`, its `attemptCount`, and no `caseId` or `analysisRevision` until it succeeds. A re-analysis keeps the Case at its last revision the same way.
- A spent language-model budget is a missing answer and retries the same way.
- `POST /api/v1/cases` and `POST /api/v1/cases/{caseId}/analyses` write at once, with the indicator; the caller can re-analyse.

**Idempotency keys.**

- `ANALYZE_CASE:{length of triggerEventId}:{triggerEventId}:{subjectRef}`: a repeat is reported as a duplicate, not queued. The length keeps a `:` inside a ref from making two alerts one key. A dead-lettered job gives its key up to the same item submitted again (user, 2026-12-24): the item is queued as a new job in the new batch, with its own files; the dead job stays `DEAD_LETTER` in its batch without `idempotencyKey` and payload, and a re-run of that batch leaves it (`Job.GiveUpKey`). If the Case already has a revision (the dead job wrote it, or `POST /api/v1/cases` did), the new job succeeds naming it, and the files sent are not analysed: they go to `POST /api/v1/cases/{caseId}/analyses`.
- `SEARCH_WEB:{searchId}`: the search id is random, so every `POST …/searches` is a new run with its own job; two requests are two runs. `LOOK_UP_JUDGMENTS:{lookupId}` is the same for `POST …/lookups`.
- `PIN_CASE_PAGES:{caseId}`: one a Case, so the same `POST /api/v1/cases` sent again, or a batch job run again after a lost write, queues none; the Case's views find the job by it (`Job.GetByKey`).

**Durability.** The job's own writes are replayable ([group commit](#group-commit), [decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)). After a power loss the newest of them may be gone: the job reads PENDING, or RUNNING until its lease expires, and runs again; a job on its last attempt is dead-lettered (`LEASE_EXPIRED`) and needs a re-run. A batch item's new Case takes the job's id, so the re-run finds or stores the same Case.

**Error codes** (`errorCode` of a job). Each is held by its owner, which emits it: the dispatcher's own (held by `JobOutcome`: `INVALID_PAYLOAD`, `JOB_NOT_ON_THIS_HOST`, `TIMEOUT`, `EXCEPTION:<type>`, and the store's `LEASE_EXPIRED` and `RELEASE_LIMIT`; `PLATFORM_UNAVAILABLE` by `PlatformUnavailableException`); `INVALID_INPUT` `CaseAnalysisJob`; `STAGE_NO_ANSWER` `StageAnswerMissingException`; `INPUT_SUPERSEDED` `CasePageReanalysis`; `SEARCH_PAGES_PENDING` `KeptPages`; `CASE_PAGES_PENDING` `CasePagesService`; `SEARCH_PROVIDER_FAULT` `WebSearchCodes`; a page problem the page's (`PageProblems`).

- `INVALID_PAYLOAD`: unknown job type, bad JSON or a missing field; dead-lettered at once, without retry.
- `JOB_NOT_ON_THIS_HOST`: a job type this host has no service for (a `FETCH_PAGE` on the bank host with `Platform:Url` set, a Case job on the platform); dead-lettered at once, without retry; its page is `FAILED` with this code in a table nothing reads, and the URL is sent to `POST /api/v1/pages` again.
- `INVALID_INPUT`: the files are unusable (the case reader's `CaseInputException`); dead-lettered at once, without retry. The item is submitted again with the fixed files in a new batch (idempotency keys, above). Unusable means a `CaseInputException`, the failure the port of a Case's input files declares (`Services/Ports/ICaseInputFiles`, `CaseInputException` beside it; `CaseAnalysisJob` turns it into `INVALID_INPUT`), which the case reader also makes of the failures a layout mismatch causes: `TxtCaseReader.ReadFiles` reads its parts through `CaseExport.ReadOrMalformed`, which turns `IndexOutOfRangeException`, `KeyNotFoundException`, `InvalidOperationException`, `FormatException`, `ArgumentException` (and its subtypes), `IOException` and `JsonException` into a MALFORMED one. Only an exception outside that set is a fault of the reader, not unusable input: `EXCEPTION:<type>`, retried. A Profile import uses the same set, which is its own (`ProfileExportReader.IsUnreadable`, which `ReadOrMalformed` asks too): a file whose reading throws one of them is rejected; any other failure of the reader fails the import. `INVALID_INPUT` is for `ANALYZE_CASE` only.
- `TIMEOUT`: past the deadline.
- `STAGE_NO_ANSWER`: a missing stage answer, or a missing page judgment answer in a `FETCH_PAGE` job, before the last attempt; never dead-letters.
- `INPUT_SUPERSEDED`: a `SEARCH_WEB`'s, `PIN_CASE_PAGES`'s or `LOOK_UP_JUDGMENTS`'s re-analysis overtaken by a newer revision (it reads the Case before its input, so a revision written in between takes its number); deferred with its attempt given back, never dead-letters.
- `SEARCH_PAGES_PENDING`: a `SEARCH_WEB` whose kept pages are still being fetched; deferred with its attempt given back, never dead-letters.
- `CASE_PAGES_PENDING`: a `PIN_CASE_PAGES` whose pages are still being fetched within `CasePages:MaxWaitMinutes`; deferred with its attempt given back, never dead-letters.
- `HTTP_STATUS:<n>`, `ROBOTS_UNAVAILABLE`, `UNREACHABLE`: a transient page problem for a `FETCH_PAGE` before its last attempt; the last attempt stores the page `FAILED` instead, so it never dead-letters.
- `PLATFORM_UNAVAILABLE`: with `Platform:Url` set, the platform could not read the Case's attached news or answer a `SEARCH_WEB`'s query or a judgment lookup (its `501` and `503` too; unreachable, no identity token to send, 5xx, 401, 403, 408 or 429, a 200 that is not JSON, or past `Platform:TimeoutSeconds` when that is set below the time the job has left; with the default a hung platform ends the attempt as `TIMEOUT` instead, [platform settings](#platform-settings)); no revision, retried after the backoff while attempts are left, then dead-lettered. A platform that refuses the request itself (a 3xx, since no redirect is followed, or any other 4xx but `searchWeb`'s `424`, `PlatformRequestRejectedException`) is a defect of the client: `EXCEPTION:PlatformRequestRejectedException`, dead-lettered at once without retry.
- `SEARCH_PROVIDER_FAULT`: a `SEARCH_WEB` whose search provider refused this host, not the query (`WebSearchProviderFaultException`: its key, model, project or region; the platform's `424` with `Platform:Url` set); dead-lettered at once without retry, the run `FAILED` with this code; an operator fixes the provider's settings and reruns the batch ([the Gemini provider](external-sources.md#the-gemini-provider)).
- `EXCEPTION:<type>`: an unexpected exception, retried while attempts are left.
- `LEASE_EXPIRED`: an abandoned job.
- `RELEASE_LIMIT`: a job interrupted by host stops more than `Batch:MaxReleases` times.

### Job claim

Jobs are claimed optimistically with SQL identical on all providers:

```sql
UPDATE job SET status = 'RUNNING', lease_owner = @leaseOwner, lease_expiry = @leaseExpiry,
    attempt_count = attempt_count + 1
WHERE job_id = @jobId AND status = 'PENDING'
```

One affected row means the worker owns the job. The worker gives a new `lease_owner` to every claim round (machine name and a GUID), so an attempt whose lease expired and that the same process claims again is shut out like any other worker. Every later write requires `status = 'RUNNING'` and that lease owner:

- `Job.RenewLease` extends `lease_expiry` just before the job writes its analysis revision; zero rows (the lease expired and was reclaimed) stops the job before it writes;
- `Job.Complete` and `Job.Fail` change only that row, on the attempt it claimed; zero rows means the lease was reclaimed or the job already finished, and the worker logs a warning and leaves the job's state to its owner;
- `Job.Release`, when the host stops during a job, puts it back to `PENDING`, due at once, and takes back the interrupted attempt (`attempt_count - 1`) while `release_count` is below `Batch:MaxReleases` (5); past that the attempt counts, and a job whose attempts are spent is dead-lettered (`RELEASE_LIMIT`). `release_count` rises on every release, and a re-run resets it with the attempts.

`Job.ReclaimExpired` returns a RUNNING job past its lease (its worker died) to `PENDING`, due after `Batch:RetryDelay`, or dead-letters it when its attempts are spent.

Whenever `Job.Fail`, `Job.ReclaimExpired` or `Job.Release` dead-letters a job, the job store has each of its [job owners](#sql-catalog) run its sweep in the same transaction, the page store `Page.FailDeadLettered` and the search store `Search.FailDeadLettered`: every page still `PENDING` under a `FETCH_PAGE` job in `DEAD_LETTER` becomes `FAILED` with that job's error code ([external sources](external-sources.md#received-url-source-2)), and so does every search run not `COMPLETED` under a `SEARCH_WEB` job in `DEAD_LETTER`, with the dead letter's time ([grounding search](external-sources.md#grounding-search-source-3)). The lookup store does the same for a judgment lookup still `QUEUED` (`JudgmentLookup.FailDeadLettered`).

Ceiling: many concurrent workers cause wasted attempts; upgrade to `UPDLOCK, READPAST` (SQL Server) or `FOR UPDATE SKIP LOCKED` (Oracle) when measured.

## Persistence

SQLite for the PoC, replaced later by Microsoft SQL Server or Oracle; Dapper + DbUp, no EF Core ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).

### Structure

```text
Aml.Infra/Persistence/
├── SqliteDatabase.cs         # connections, DbUp upgrade, the only place aware of the provider
├── SqlCatalog.cs             # loads Sql.<provider>.xml
├── Sql/                      # Sql.xsd, Sql.sqlite.xml
└── Scripts/Sqlite/           # DbUp DDL: 0001_schema.sql, then the add-only scripts in number order (listed in poc-delivery-plan.md#service)
```

Each store lives with its owner, under `Aml.Infra`: `Cases/Persistence/CaseStore` and `JudgmentLookupStore`, `PartiesAndLists/Persistence/ListStore`, `PublicTextReading/Persistence/PageStore`, `Search/Persistence/SearchStore`, and the cross-cutting `Jobs/JobStore`.

When a second provider is chosen, the provider-specific parts of `SqliteDatabase` move behind `IDbConnectionFactory` and an `ISqlDialect` (parameter prefix rewrite, unique-violation detection).

| Table | Holds |
|---|---|
| `aml_case` | one row per Case; unique on `(trigger_event_id, subject_ref)` (`uq_case_trigger`), indexed by `subject_ref` |
| `case_analysis` | every analysis revision with its result and explanation as JSON, read back into their Core types |
| `case_input` | the input files (decoded text) of each revision, read back by a search's re-analysis and a Case's candidates; a received page the analysis named is one of them, `網頁_<pageId>.json`, the page record as read, so the Case's link to a page lives here, never on `web_page` ([external sources](external-sources.md#matched-against-the-customer)); a page a search run pinned is `搜尋網頁_<pageId>.json`; a judgment a lookup found is `裁判書_<pageId>.json` and what the latest lookup came to `裁判書查詢.json`; the URLs a Case was given, each page's id, status and use, are `網頁網址.json` |
| `search_run` | one row per grounding search run, keyed by its random search id, with its Case: status, problem, the `SEARCH_WEB` job (indexed), request and completion times as columns, and the run (queries, results) as JSON. The query texts are the subject's name forms, so this is Runtime Query data kept with the Case ([grounding search](external-sources.md#grounding-search-source-3)) |
| `judgment_lookup_run` | one row per judgment lookup of a Case, keyed by its random lookup id: status, problem, the `LOOK_UP_JUDGMENTS` job (indexed), request and completion times as columns, and the run as JSON, which holds no name and no birth year ([the judgment lookup](external-sources.md#the-judgment-lookup-of-a-case)) |
| `analysis_lineage` | what a revision was computed from ([lineage and quality](#lineage-and-quality)) |
| `analysis_quality` | data quality of a revision: comparison cells by status, Profiles not evaluated, findings counted by code |
| `case_hit`, `hit_evidence`, `hit_reason` | queryable facts of each hit (identity decision, stage 3 row, hard conflict, pair result, priority; each evidence group's direction, status, strength and detail code; identity, pair and disposition reason codes in order); `hit_reason` indexed by `reason_code` |
| `job` | batch jobs ([durable batch execution](#durable-batch-execution)); unique on `idempotency_key` (`uq_job_idempotency`), indexed by `(batch_id, status)` and, for claiming, `(status, priority DESC, created_at, next_attempt_at)`; `payload` is the last column, NULL on an `ANALYZE_CASE` that succeeded or was submitted again |
| `list_profile` | every captured Profile version with the SHA-256 of its normalized export text ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities)); rows are never updated or deleted |
| `web_page` | one row per page received by URL, keyed by its page id; details below. With `Platform:Url` set it stays empty on the bank host: the page lives on the platform |

`web_page` holds the canonical URL, status (`PENDING`, `READ`, `REFUSED`, `FAILED`) and problem, the `FETCH_PAGE` job and batch it is queued under, and its latest fetch: final URL, media type, title, time, body SHA-256, main text, the publication date at its precision and its source `METADATA`, `TEXT`, `UPDATE_DATE` or `MISSING` (both NULL until read), and the reading as JSON ([external sources](external-sources.md#received-url-source-2)), and whether the page is `transient` (1: only grounding searches submitted it, removed with its `FETCH_PAGE` jobs by the [transient bound](platform-contract.md#transient-bound), counted from `last_requested_at`; 0, the default: kept). A fetch overwrites the previous one. The long columns are last, as in `job`.

The platform's host keeps its own SQLite file (`Database:ConnectionString`, default `aml-platform.db`; `/data` in its container image) with the same schema and the same upgrade, so one format and one upgrade path serve both hosts. Only its `web_page` and `job` tables are ever written; the Case, list and analysis tables exist and stay empty, since no Case, list Profile or customer reaches it. A schema of its own would leave those tables out altogether; the shared one was chosen as the smaller change while the platform's store is SQLite ([platform contract](platform-contract.md#the-fact-store-bigquery)).

The schema is `0001_schema.sql` plus add-only scripts, each a new table, a new nullable column, a new column with a default or a new index (`0002_web_page.sql`, `0003_web_page_published.sql`, `0004_lineage_name_frequency.sql`, `0005_lineage_match_weight.sql`, `0006_job_batch_order.sql`: `ix_job_batch_order (batch_id, created_at, job_id)`, so a page of a batch's items is read in its keyset order without sorting the batch, `0007_lineage_score_policy.sql`, `0008_search_run.sql`, `0009_web_page_transient.sql`: `web_page.transient`, 0 on rows stored before, `0010_web_page_transient_index.sql`: its partial index, replaced in `0013`, `0011_web_page_pending_index.sql`, `0012_search_run_write_intent.sql`: `search_run.write_intent`, null on runs stored before, `0013_web_page_last_request.sql`: `web_page.last_requested_at`, a transient page's latest request, null on kept pages, and over it the partial index `ix_web_page_last_request` the transient bound reads, `0014_judgment_lookup_run.sql`, `0015_latest_run_indexes.sql`: `ix_judgment_lookup_case` and `ix_search_case`, by which a Case summary reads the Case's latest runs), run in name order. The PoC database is disposable ([decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)): when an existing column or the stored JSON format changes, `StoredFormat.Version` (Core, `SharedKernel`) is raised and `0001` with it. `0001` records the format as `PRAGMA user_version` (17 today, since the identity result carries `strongWithoutConcludingRule`, always written), and startup refuses an existing database whose version is not `StoredFormat.Version`, so a development database of an earlier format must be rebuilt as below. An older development database is not migrated: stop the service, delete the database file with its `-wal` and `-shm` files, and start; the schema is created afresh. A script that only adds a table, an index, a nullable column (read as null on rows stored before it) or a column with a default (read as the default) leaves the format as it is, and DbUp applies it to an existing database at startup. Old formats are never read; a stored record that does not read as its type fails, and so does one missing an enum its record's constructor takes without a default (an identity decision, an evidence's comparison status or direction), which would otherwise read as the enum's first value, NO_MATCH or EXACT (`AmlJson`). Before a production database exists, an ADR switches every change to add-only migrations starting from this schema.

The JSON in `case_analysis` is the full record; the fact tables are an index of it for calibration and monitoring queries, written in the same transaction, so they never disagree with it.

Configuration: `"Database": { "ConnectionString": "..." }`. SQLite-specific settings stay in `SqliteDatabase`: foreign keys, busy timeout (5 s) and in-memory temporary storage (`temp_store = MEMORY`) on every connection, and write-ahead logging (`journal_mode = WAL`), set once after the upgrade and kept in the database file, so readers do not wait for the writer.

### Writing rules

| Rule | Reason |
|---|---|
| ids generated by the application: `Guid.CreateVersion7()`, except a `FETCH_PAGE` job's id and its batch's id, the SHA-256 of its idempotency key split in two (`PageFetcher.Job`) | no identity/sequence differences; a v7 id is time-ordered; a derived id names the same job wherever it is computed, so a submit repeated after a stop, and the worker's upkeep, queue the job the page already names ([the page store's writes](#the-page-stores-writes)) |
| timestamps supplied by `TimeProvider`, always UTC | no database clock functions; testable |
| enums stored as strings | portable and readable |
| JSON columns are never filtered, joined or sorted on in SQL | queried values get their own columns; the one JSON function is noted below |
| parameters written as `@name` | SQLite and SQL Server accept it; the Oracle dialect rewrites to `:name` |
| no `AS` on table aliases | Oracle rejects it |
| unquoted snake_case identifiers, max 30 characters | Oracle upper-cases and limits length; Dapper `MatchNamesWithUnderscores` maps to PascalCase |
| avoid reserved words (`CASE`, `GROUP`, `LEVEL`, `SIZE`, `USER`, `COMMENT`, `DATE`, `NUMBER`) | e.g. table `aml_case`, column `evidence_group` |
| never use `''` to mean missing | Oracle stores `''` as NULL; use `valueState` |
| idempotent writes: plain `INSERT`, treat unique violation as "already exists" | avoids `MERGE` / `ON CONFLICT` differences |
| one repository write call is one atomic unit, except the page store's, whose writes are ordered instead ([the page store's writes](#the-page-stores-writes)); repositories run each unit through `SqliteDatabase.WriteAsync` ([group commit](#group-commit)) | the units below commit whole or not at all on every provider |

The one JSON function, `json_array_length` in `Case.Revisions` (the change count of a revision listing), has an equivalent in each target dialect: `OPENJSON` with `COUNT` in SQL Server, `JSON_VALUE` with the `size()` item method in Oracle.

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

| Repository call | One transaction | Statements |
|---|---|---|
| `CaseStore.AcceptAnalysisAsync` | the analysis revision with its lineage, quality and hit facts, its input files and the move of the Case to it; a revision is never stored without the input it was run on | `Case.InsertAnalysis`, `Case.InsertLineage`, `Case.InsertQuality`, `Case.InsertHit`, `Case.InsertEvidence`, `Case.InsertReason`, `Case.InsertInput`, `Case.AcceptAnalysis` |
| `ListStore.CaptureAsync` | a new Profile version, read against the current one | `List.GetLatestProfile`, `List.InsertProfile` |
| `JobStore.EnqueueAsync` (list) | every item of one `POST /api/v1/batches`; an item whose idempotency key or job id is already queued is skipped (a job id is a fresh v7 GUID or, for a `FETCH_PAGE`, a hash of its key, so an id already there is that same job, never an error hidden), except that a dead-lettered `ANALYZE_CASE` gives its key up to it | `Job.Enqueue`, `Job.GiveUpKey` |
| `PageStore.SaveAsync` | a fetch outcome, only while the page is queued under that job (`job_id`), so a late earlier job never overwrites a newer fetch | `Page.SavePage` |
| `SearchStore.QueueAsync` | the `SEARCH_WEB` job and the search run `QUEUED` under it (transactional outbox) | `Job.Enqueue` (the job store's enqueue), `Search.InsertRun` |
| `JudgmentLookupStore.QueueAsync` | the `LOOK_UP_JUDGMENTS` job and the lookup `QUEUED` under it | `Job.Enqueue`, `JudgmentLookup.InsertRun` |
| `JobStore.ClaimAsync` | the claim of every job taken in one round | `Job.ListClaimable`, `Job.Claim`, `Job.GetClaimed` |

The job store's enqueue reads a job whose idempotency key or id is already in the job table as already queued (a unique or primary key violation, that statement alone undone); in the outbox the search store then refuses the queue, as a new search id is never queued twice.

### The page store's writes

The page store's port (`Services/Ports/IPageStore`) assumes no transaction, so that a store without one shared with the job queue (the platform's pages in Cloud Storage and BigQuery, [architecture review](../plan/architecture-review.md#order-of-work)) can take its place: each operation writes in an order whose every prefix is harmless, and the same operation run again completes it and then changes nothing. Nothing in `PageReceiver` or `PageFetcher` rests on two writes committing together. `SqliteDatabase.WriteAsync` runs each write below as its own unit.

| Operation | Writes, in order | A stop after the first leaves | Completed by |
|---|---|---|---|
| `QueueAsync` (a submit's pages to fetch) | each page `PENDING` under its job, unless already under it, and the keep (`Page.QueuePage`, else `Page.InsertPage`; `Page.KeepPages`; `Page.GetPageReceipts`); then the job of each page now `PENDING` (`Job.Enqueue` through the job store's enqueue, a key or id already there skipped; when the key is held by a job under another id, as in a store written before job ids followed from the key, the page is put under that job and its batch in the same write, `Page.PageUnderKeyJob`, and that job stores its outcome; a job that has finished, `SUCCEEDED` or `DEAD_LETTER`, would never run again and leave the page `PENDING`, so just before, in that write, it goes back to `PENDING` with a fresh retry budget as an operator re-run gives one, due at the page's request (`Page.RequeueFetchJob`), and the worker fetches the page under it: no new state, and the fetch the submit asked for happens that day rather than the page being answered as a failure nothing tried; a job `PENDING` or `RUNNING` is left as it is; both statements commit in one write, and were they cut apart, the job queued and the page not moved would be a page stranded again, which the same repair completes) | a page `PENDING` with no job: read as pending, and a reader waiting on it waits | the job worker's upkeep, every round (at most `Batch:PollInterval` apart, 2 s by default), once the page has been `PENDING` for `PageFetcher.StrandedAfter` (1 min): `QueueStrandedAsync` queues the job under the job and batch ids the page names, the payload and key built from the page row, or puts the page under the job that holds its key (queued again when it had finished), by the same code as `QueueAsync`, and the worker then runs it; the worker logs how many pages were repaired either way. Its probe (`Page.StrandedPages`) reads the page ids from the partial index `ix_web_page_pending` (`0011`: `requested_at`, `job_id`, `page_id` over the `PENDING` rows) alone, each job by its primary key, so a round reads no page row; only the pages found stranded are then read whole (`Page.GetPages`; measured in the [architecture review](../plan/architecture-review.md#platform-host)). The minute is far above the moment between the two writes of a live submit, and a job queued inside it changes nothing (the submit's own insert of the same id then reads as already there). A `FETCH_PAGE` job row is deleted only by `Page.DeleteFetchJobs`, never while its page is `PENDING`, and is kept when its job ends, so a `PENDING` page with no row under its job id is one never given its job. The next submit of the URL that day completes it sooner: the job's id and batch id follow from the key `FETCH_PAGE:<pageId>:<day>` (`PageFetcher.Job`), so the job is queued under the id the page names. A page marked here is answered as given, any other as stored |
| `SubmittedAsync` (a submit's reuse read) | the transient pages past the bound read (`Page.ExpiredTransientPages`); their `FETCH_PAGE` jobs deleted (`Page.DeleteFetchJobs`), then the pages (`Page.RemoveExpiredPages`), each only while the page is still as found: transient, not `PENDING` and past the bound, so a submit between the read and the deletes (a page kept, or requested again) keeps the page and its jobs; with the keep (a submit by URL) or the new latest request (a search's, `Page.RequestAgain`) and the receipts' read | a page `READ`, `REFUSED` or `FAILED` with no job: answered as stored within the bound | the next submit, which finds it again and removes it |
| `SaveAsync` (the fetch's outcome), then the job store's `CompleteAsync` | the outcome, only under the page's job; then the job completed | a page stored, its job `RUNNING` | the job's lease expiring: run again, it stores the same outcome under the same job and completes |

The job store's dead letter still fails a dead `FETCH_PAGE` job's page in its own transaction (the page store, as a [job owner](#sql-catalog), runs `Page.FailDeadLettered`, a sweep of every page `PENDING` under a dead job, [received URL](external-sources.md#received-url-source-2)); it is the one place left where the job table and the page table commit together. Where a write's durability is replayable (inside a job, [group commit](#group-commit)), a power loss drops the newest writes first, so the prefixes above are the only states one can leave. Tested by `PageStopTests` (a trigger refusing the second write, or changing a page between a removal's read and its deletes; a key held by a finished job), `PageStopGraceTests` (the upkeep after its grace, the page put under the job that holds its key), `PlatformSplitTests.The_job_worker_of_a_host_that_keeps_pages_queues_a_page_left_without_its_job` (the upkeep on the platform's host and on the bank host without `Platform:Url`; with it the bank host composes no `PageFetcher` and runs none) and `PageRetryTests.A_job_replayed_after_its_page_was_stored_stores_one_page_with_the_same_result`.

**The second implementation** of the port, `CloudPageStore` (`Infra/PublicTextReading/GoogleCloud/Pages/`), keeps each page as an object of Cloud Storage changed only under its generation, and its fetch as a Cloud Tasks task instead of a job; the [cloud roles](../plan/cloud-platform.md#packages-of-work) compose it. Its writes, their order and what completes a stop are in [the cloud plan](../plan/cloud-platform.md#state). Of a `NewJob` it keeps the job and batch ids alone, by which a page is known to be queued today; the key and payload are the job table's. `QueueStrandedAsync` goes by the `pending/` objects, not by a job row, and counts the tasks it made. `PageStoreRulesTests` holds the port's rules with a row for each store; `CloudPageStoreStopTests` the stop before each write, a lost answer and two writers on one page; `CloudPageOrderTests` a submit, a task's run or a sweep standing still at each of its writes while the others go on.

Other statements used by these flows: `Case.GetAnalysis`, `Case.GetLineage` and `Case.GetQuality` read one revision back; `Case.LatestInput` reads a Case's latest stored input; `List.ProfileContentVersions` gives a revision's lineage, in one query over all the Case's Profiles, the latest list version holding each content (hashes and versions, no source text); `List.ListVersion` counts `list_profile` rows, which, because the table is append-only, changes with every capture and keys the cached retrieval index; `Page.GetPages` reads pages by their ids (one page, or the pages of one Case, 500 ids a statement); `Search.GetRun` reads one search run and `Search.SaveRun` writes its next state (its job, before each write, renews its lease), `Search.SaveWriteIntent` and `Search.GetWriteIntent` its job's write intent ([checkpoint](#controls)); `JudgmentLookup.GetRun` and `JudgmentLookup.SaveRun` read and write a judgment lookup; `JudgmentLookup.LatestRun` and `Search.LatestRun` read the run a Case asked for last; `Job.GetByKey` reads the job of one idempotency key and its batch (a Case's `PIN_CASE_PAGES`, through the unique index). A job that writes no Case (`FETCH_PAGE`, or a `SEARCH_WEB` that pinned no page) completes with null `case_id` or `analysis_revision`; `Job.Enqueue` sets `case_id` at once only for a `PIN_CASE_PAGES`.

### Group commit

Every write goes through `SqliteDatabase.WriteAsync`. Each write runs as its own savepoint inside a shared transaction, and its caller resumes only after that transaction commits. Writes that arrive while a batch commits wait, then commit together. Concurrent jobs therefore share one sync of the write-ahead log instead of paying one each. The batching follows the LMAX Disruptor's smart batching under a single writer: whoever holds the writer slot drains every pending write, so batches grow with load and add no delay when idle.

- Writes run in the order they were queued, and each sees the writes before it, as if run one by one.
- A write that throws is rolled back to its savepoint alone, and only its caller gets the exception.
- An error after which SQLite rolls back the whole transaction (a full disk, an I/O error), or a failed commit, fails every write of its batch with that error; nothing of the batch is stored.
- A batch that holds a durable write commits with `synchronous = FULL`, so that write survives a power loss once its call returns. A batch of replayable writes only commits with `NORMAL` and may lose its newest writes on power loss. Replayable writes are the writes a batch job makes, which the job table replays ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)). Every other write is durable.
- A write must not call `WriteAsync` again; reads use their own connections.

Measured on golden cases with a scratch database: submitting 500 jobs takes about 0.15 s. The analysis itself is about 0.6 ms of CPU per case, so throughput is set by the single writer: its statements plus the batch commits. More workers make larger batches, so each job pays less of a commit: with every commit synced, about 90 jobs/s with 4 workers, 230 with 16, 390 with 32 (the default) and 470 with 64. Batch jobs commit without a sync ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)), which gives about 230 jobs/s with one worker and about 480 with 32 or more; the writer's statements are then the limit. This document holds the throughput figures; others link here.

Every write runs inside a savepoint, which keeps a sub-journal of the pages it changes. By default SQLite holds that sub-journal in memory up to 64 KiB, then spills it to a temporary file. `temp_store = MEMORY` keeps it in memory for the whole write; storing one analysis (`AcceptAnalysisAsync`) takes about 1.3 ms without the commit. The sub-journal only undoes a statement or a savepoint and holds nothing durable. It is freed when the write's savepoint is released, so memory peaks at the largest single write. A re-run or lease reclaim of very many jobs is the largest, since every row it updates carries its payload.

In the job table the payload, which holds the case files, is the last column. SQLite reads a row's columns in order, so the claim and status queries never read the payload; updates of a job still rewrite the whole row. The claim index follows the claim order and holds `next_attempt_at`, so a claim neither sorts the queue nor reads the rows of jobs still waiting out a retry delay. A claim takes about 2.7 ms with one worker, which is one commit.

### SQL catalog

All DML, and the connection settings (`PRAGMA`), lives in XML catalogs, one complete file per provider; the file name selects the provider ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)):

```text
Aml.Infra/Persistence/Sql/
├── Sql.xsd
├── Sql.sqlite.xml
├── Sql.sqlserver.xml   # when SQL Server is adopted
└── Sql.oracle.xml      # when Oracle is adopted
```

```xml
<sqlCatalog xmlns="urn:aml:sql:v1" version="1">
  <module name="Job">
    <statement id="Job.Claim" kind="Update">
      <description>Optimistic claim.</description>
      <sql><![CDATA[ UPDATE job ... ]]></sql>
    </statement>
  </module>
</sqlCatalog>
```

Schema rules (`Sql.xsd`):

- modules: `System` (connection settings, ping), `Job` (the job table, `JobStore`), and one per store of a Context: `Case` (`CaseStore`), `List` (`ListStore`), `Page` (`PageStore`), `Search` (`SearchStore`), `JudgmentLookup` (`JudgmentLookupStore`); each at most once. Direction: the job queue is cross-cutting and knows no Context; a Context's store may use the queue. So every `Job` statement names the `job` table alone (`RepositoryFilesTests.Every_job_statement_names_only_the_job_table`), and a store's statements about its own jobs live in its module: `Page.DeleteFetchJobs` and `Page.RequeueFetchJob` change the job table but are the page store's, about its `FETCH_PAGE` jobs; `Page.StrandedPages`, `Page.PageUnderKeyJob` and the dead-letter and rerun sweeps read it. Otherwise a statement lives in the module of the table it changes (a read, of the table it reads first). A statement's id is named only in the file that owns its module, which the build holds (`AML0021`, `build/Aml.Analyzers/Rules/sql-modules.txt`: `SqliteDatabase` and the health check `System`, each store its own module); so a statement is run only by the store of its module, with one exception: `Job.Enqueue`, which the other stores run through the job store's enqueue (`JobStore.TryEnqueueAsync`, the one way any store queues a job), each in its own write (that each runs in its own write is read, not checked). Where an owner's rows must commit with a job statement, the job store is given its owners (`Infra/Jobs/IJobOwner`, registered wherever the owner's table can hold rows: on the bank host the page, search and judgment lookup stores in either mode, the page store with `Platform:Url` set as an owner alone (not its page port), since a database once run in process keeps its pages and their `FETCH_PAGE` jobs, which then dead-letter as `JOB_NOT_ON_THIS_HOST`; on the platform's host the page store only, as it composes no other) and has each run its own statement on the connection and transaction of the job store's write: its module's `FailDeadLettered` with every statement that can dead-letter a job (`Job.Fail`, `Job.ReclaimExpired`, `Job.Release`), and the search's and the lookup's `RequeueRerun` before `Job.Rerun`, or a page, search run or lookup would be left `PENDING`, waiting or `FAILED` behind a job that is dead or rerun ([job claim](#job-claim)). `Page.DeleteFetchJobs` runs in a write of its own before `Page.RemoveExpiredPages`, ordered, not atomic: a stop between them leaves pages without jobs, which the next removal takes ([the page store's writes](#the-page-stores-writes));
- statement id format `Module.PascalName`, unique within the file;
- `kind`: `Select | Insert | Update | Delete | Pragma`;
- every statement has `description` and `sql`; SQL is wrapped in CDATA.

Startup checks in `SqlCatalog` (beyond XSD 1.0):

- the id prefix equals its module name;
- every `Sql.*.xml` defines the same set of statement ids.

Any failure stops the application at startup. The catalog is an embedded resource, validated with the built-in `XmlReaderSettings` schema validation, and cached per id. The database health check executes `System.Ping`.

DDL is not in the catalog; it stays in the DbUp script under `Scripts/<Provider>/`.

### Repository contract tests

`tests/Aml.Tests/Integration/` verifies repository behaviour: round-trip, idempotency keys, exclusive job claim, late revisions not overwriting a newer effective result, fact tables that rebuild every decision in the stored JSON of each Golden Case, and lineage that follows a Profile into a new list version. It runs on SQLite. Replacing the database means running the same suite against SQL Server or Oracle (Testcontainers); passing it is the acceptance criterion.
