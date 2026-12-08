# Pipeline, API and Batch

> Modules: Case and Adjudication Management owns Case state; Batch and Work Management owns execution; persistence is cross-cutting and lives in Aml.Infra.

## Case management

### Case lifecycle

Case status follows the latest analysis; no person moves a Case ([decisions: identity and identification](../decisions.md#identity-and-identification)).

| Status | When |
|---|---|
| OPEN | created; no analysis accepted yet |
| IN_REVIEW | published result contains at least one REVIEW or HIT pair |
| CLOSED | published result has no REVIEW or HIT pair, and every NO_HIT relies on a validated automatic rule ([hard conflict gate](identity-adjudication.md#hard-conflict-gate)) or the match weight's guarded NO_MATCH (`FS_WEIGHT_NO_MATCH`, [calibration weight](identity-adjudication.md#calibration-weight)) |

A new analysis revision recomputes the status; an incomplete one (Case result NOT_EVALUATED) leaves it as it was (`CaseLifecycle.AfterAnalysis`). Every change records the analysis revision it is based on.

A revision has no execution status of its own. It is written once, when its analysis has finished, so it is complete or incomplete, and its Case result says which: NOT_EVALUATED exactly when the analysis is incomplete (`CaseLifecycle.IsComplete`, [case-level result](#case-level-result)). Queued, running and failed work is the job's status, and an analysis that fails stores no revision ([durable batch execution](#durable-batch-execution)). A complete analysis can still produce REVIEW.

### Version model

Case state is append-only, and `CaseService` is its only writer.

- `currentAnalysisRevision`: latest accepted analysis.
- `effectiveResultRevision`: latest published result. A revision is published automatically when it is complete ([case-level result](#case-level-result)): step 14 of the [flow](#analyzecase-flow) publishes when the version and completeness checks pass. Publication has no endpoint.
- A new revision comes from an analysis request (create, re-analysis, a batch item) or a changed source Profile (`REANALYZE_CASE`, [re-analysis after a Profile change](#re-analysis-after-a-profile-change)). A change of customer data, scope or policy version starts nothing by itself (not built); it takes a re-analysis request.
- A revision is the Case's current revision + 1, allocated optimistically: the primary key of `case_analysis` rejects a number another analysis already took. The repository then stores nothing and returns false; `CaseService` re-reads the Case, recomputes the number, status and changes, and tries again, at most `CaseService.MaxRevisionAttempts` (3) times before failing. A `REANALYZE_CASE` job does not retry this way: it reads the Case before its latest input, so a revision that took its number may carry newer input (corrected customer files from `POST …/analyses`). Its revision is not written and the job is deferred (`INPUT_SUPERSEDED`): back to `PENDING` after the backoff with the attempt given back, so a lost race neither spends the retry budget nor dead-letters, and the next run reads the new latest input. A re-analysis never writes a revision built from an input older than the latest stored one.
- Each revision is stored together with the input files it was run on, in one transaction ([atomic writes](#atomic-writes)).
- The changes listed in a revision are compared against the last effective revision, never an incomplete one.

### Idempotency and late results

Keys:

- Case creation: triggerEventId + subjectRef.
- Batch item: `ANALYZE_CASE` + triggerEventId + subjectRef (the job's idempotency key).
- Candidate Profile: source namespace + Profile ID.

Only a create and a batch item are idempotent: a re-analysis request with identical inputs and policies makes a new revision (a stage-result key is not built). Repeating a create with the same trigger and subject returns the existing Case; two creates running at the same time store one first revision, and a Case left at revision 0 by an interrupted or failed create (the platform unavailable, the process stopped) gets its first analysis when the create is repeated. Such a Case is still being created: its `cases` row is written before the first analysis (so concurrent creates find one row), and the call that writes revision 1 is the one that created it (`201` with `Location`); every other call finds it (`200`). Until then `GET /api/cases/{caseId}` and the list show it as any Case without a revision: status `OPEN`, `currentRevision` 0, no effective record (`view=summary`: no result, no hits, the conclusion 尚未分析), an empty revision list.

Late results are retained in their original revision and cannot overwrite or republish over a newer effective result: `Case.AcceptAnalysis` moves the Case only while `current_revision < @revision`.

### Case-level result

Proposed default, pending ResultPublicationPolicy approval ([open questions](../plan/open-questions.md#identity-policy)).

A Case aggregates every pair result in its analysis revision by precedence:

```text
NOT_EVALUATED > HIT > REVIEW > NO_HIT > NOT_APPLICABLE
```

- Any NOT_EVALUATED pair makes the revision incomplete, its Case result NOT_EVALUATED: it is persisted but not published as the effective result. No other path gives a Case result NOT_EVALUATED (no pair result is ever NOT_EVALUATED), so the result alone says whether a revision is complete.
- HIT and REVIEW pairs are listed individually; aggregation never hides a pair.
- A Case with zero CandidateProfiles after a completed retrieval is NO_HIT; the retrieval scope is not recorded ([explainability](identity-adjudication.md#explainability)).

### Triggers

- watchlist/source Profile addition, change, removal or correction (a list import queues `REANALYZE_CASE`);
- authorized manual re-analysis (`POST /api/cases/{caseId}/analyses`);
- customer or related-party data change, policy-version change: not built (a re-analysis request carries them).

All triggers are events; timed triggers are an [open question](../plan/open-questions.md#technology-governance).

### Re-analysis after a Profile change

When a Profile import captures a new version, every Case whose latest stored input holds that Profile with different content gets a `REANALYZE_CASE` job, written in the same transaction as the version ([durable batch execution](#durable-batch-execution)). The job re-analyzes the Case's latest stored input with each Profile file replaced, matched by Profile ID, by the current list version, whatever name or format the Case used for it. The list search the input holds (`名單搜尋.json`) is kept as it is: the job does not search again, so a Profile that entered the list since is not added. When the input already matches the list database, the Case is left unchanged and no revision is created. `POST …/analyses` with `searchList=true` searches the list database as it is now; without it that revision has no list search.

### Decision records

- **ImportedDecision**: external or legacy decision read from the input files, stored with its verification status (`independentlyVerified`). Includes earlier manual results found in the input; never used as evidence. There is no endpoint to submit decisions ([decisions: identity and identification](../decisions.md#identity-and-identification)).
- **SystemDecision**: decision produced by a named policy version.
- **DispositionRecommendation**: advisory Article 22 recommendation (ON_LIST / NOT_ON_LIST) and its basis ([record](#dispositionrecommendation), [disposition recommendation](watchlist-and-adverse-information.md)).

### Decision preservation rules

- Imported decisions never masquerade as system output: they never become SystemDecisions.
- System decisions never rewrite source attributes.
- Every system decision identifies its policy version and evidence.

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
| CaseService | `/api/cases`, on a `CaseInput` read before it (the endpoints, `BatchService` and `ListService` call the readers, Extraction and Data Quality) | `INewsStageReadings` (the stage readings of its attached news, awaited before the analysis; read in-process, [read ahead](watchlist-and-adverse-information.md#three-readers), or by the public-data platform with `Platform:Url` set, [platform settings](#platform-settings)), then `CaseAnalyzer` (Candidate and Identity Adjudication, Source Screening and Risk Assessment), `Explanation` (Explanation and Reporting) |
| BatchService | `/api/batches` | CaseService and ListService, through the job table (Batch and Work Management) |
| ListService | `/api/profiles`, `/api/cases/{caseId}/candidates`; the `searchList` of `/api/cases` and `/api/batches` | the list database, `ProfileIndex` and `ProfileMerge`; queues and runs the re-analysis of Cases whose Profile changed; finds a Case's candidates and gives the files that pin them (`SearchFilesAsync`) |
| PageService | `/api/pages` and the `pageIds` of `/api/cases` and `/api/batches`, through the port `IReceivedPages`, in the one-application mode; the platform's `readUrl` and `getDocument` | the page store; queues `FETCH_PAGE` and runs it: the fetch through the URL guard (`Infra/Web`), `PageReadings` (the news digest, stage reading and vote). The pin of a `READ` page as a Case input file is the bank's, over the port in either mode (`PagePinning.PinAsync`, [where the page lives](external-sources.md#where-the-page-lives)) |

The module policies in Aml.Core are plain functions called by these services; they hold no state.

### Platform settings

Where a Case's stage readings and the received pages come from ([platform contract](platform-contract.md)):

- `Platform:Url` unset or empty (the default): `InProcessNewsStageReadings` runs the configured stage readers in the bank host, `CaseService` builds the digests of attached news there with the news model of `NewsModels:Directory`, and `PageService` fetches, reads and keeps received pages there by the bank host's `FETCH_PAGE` jobs: the one-application mode.
- `Platform:Url` set: the root of the platform's host (`src/Aml.Platform`), an absolute `http` or `https` URL, else the start fails. A Case's stage readings and the digests of its attached news are then one `POST /v1/readings` per analysis (`Infra/Platform/PlatformNewsStageReadings`), and received pages are submitted and asked for by `POST /v1/documents` and `GET /v1/documents/{pageId}` (`Infra/Platform/PlatformDocuments`: the same HttpClient, handler, timeout and error mapping). The bank host then composes no fetcher and no page service, writes no `web_page` row and runs no `FETCH_PAGE` job ([where the page lives](external-sources.md#where-the-page-lives)), and composes no stage model and no news model: it reads no `StageModels:*` or `NewsModels:*` setting, so one the one-application start would refuse (a `NewsModels:Directory` that holds no models) does not stop it.
  - Each page a Case or a batch submission names (`pageIds`) costs one `getDocument` call, once per distinct page id however many items name it, asked one after another within one `Platform:TimeoutSeconds` for the whole submission; past it the submission is `503 PLATFORM_UNAVAILABLE` and nothing is written. No limit on the number of `pageIds` exists beyond the request size (`Api:MaxRequestBytes`).
  - What a Case's news may weigh: its `readText` body carries every attached text once per item that asks for it (an ADVERSE_MEDIA Profile's or another hit Profile's), each pinned page's text once per person of the page, the names, and the JSON around them, written as UTF-8 without escaping (a CJK character is 3 bytes, not the 6 of `\uXXXX`). It is bounded by the platform's own `Api:MaxRequestBytes` (100 MB by default), which the bank host's limit on the Case it received does not bound: a page read once per person, or one text attached to several hit Profiles, can make the `readText` body larger than the Case's request. Above the platform's limit the platform answers `413`; the bank takes it, as any 4xx but 408 and 429, as a request the platform refused (`PlatformRequestRejectedException`): `500 INTERNAL_ERROR` on a synchronous call, and in a batch `EXCEPTION:PlatformRequestRejectedException`, dead-lettered at once without retry, since the same Case would be refused again. Set the platform's `Api:MaxRequestBytes` at least as high as the bank host's, with room for the pages' persons.
- `Platform:TimeoutSeconds`: one overall timeout for each call to the platform, by default `Batch:Timeout` (2 min), the deadline that already bounds one analysis; above zero and at most `Batch:Timeout`, else the start fails.
  - With the default, a platform that hangs inside a batch job is cut off by the job's own deadline first: the attempt ends as `TIMEOUT` and is retried like any attempt. The client's timeout, `PLATFORM_UNAVAILABLE`, is seen on the synchronous `POST /api/cases` and `POST …/analyses`, or in a job when `Platform:TimeoutSeconds` is set below the time the job has left.
  - It should not be set below the platform's `StageModels:LlmBudgetSeconds`, or a slow language model on the platform turns into an unavailable platform instead of a missing answer. Neither host can check this of the other: the two settings live on different hosts.

The platform's host reads the same `StageModels:*`, `NewsModels:Directory` (the news model of the digests `readText` answers, and of the received pages), `Batch:*` (`Batch:Timeout` also bounds its language-model budget; the rest govern its `FETCH_PAGE` worker as on the bank host) and `Api:MaxRequestBytes` settings as the bank host, and `Database:ConnectionString` for its own SQLite file (default `aml-platform.db`, [persistence](#persistence)). The two hosts must not share one database file: each host's worker dead-letters the job types it does not run, so the platform's would take the bank's Case jobs as `JOB_NOT_ON_THIS_HOST`. Its `/health` checks its database as the bank host's does (one query).

## REST resources

```text
POST /api/cases
POST /api/cases/{caseId}/analyses
GET  /api/cases?subjectRef=&triggerEventId=&pageSize=&pageToken=
GET  /api/cases/{caseId}?view=full|summary
GET  /api/cases/{caseId}/hits/{hit}?view=detail|summary&revision=
GET  /api/cases/{caseId}/revisions
GET  /api/cases/{caseId}/revisions/{revision}
GET  /api/cases/{caseId}/workbook?view=summary|full&revision=
GET  /api/cases/{caseId}/candidates?source=table|previous|search&top=
POST /api/batches
GET  /api/batches/{batchId}?view=summary|full&status=&pageSize=&pageToken=
POST /api/batches/{batchId}/rerun
POST /api/profiles/import
GET  /api/profiles/search?name=&top=
GET  /api/profiles/{profileId}?view=full|summary&version=
GET  /api/profiles/{profileId}/versions
GET  /api/profiles/merges
POST /api/pages
GET  /api/pages/{pageId}?view=summary|full
POST /api/cases/{caseId}/searches
GET  /api/cases/{caseId}/searches/{searchId}
GET  /api/codes?kind=
GET  /api/codes/{code}
GET  /api/schemas
GET  /api/schemas/{name}
```

`/api/codes` is the code catalog (`Core/Codes/CodeCatalog`): every code the system emits, with its kind, Chinese name, one-line meaning, the rule that emits it and the document section that defines it. A value with detail attached is listed under its key (`SOFT_DIFFERENCE（Jaccard …）` → `SOFT_DIFFERENCE`, `ENCODING_FALLBACK:<file>` → `ENCODING_FALLBACK`); a value joined with `；` holds several codes, each looked up on its own. `/api/schemas` publishes the JSON Schemas of the stored records and of the views ([published schemas](#published-schemas)).

Every operation in the OpenAPI document (`/openapi/v1.json`) has a unique `operationId` (`createCase`, `getCase`, `getHit`, …), one tag for its business area (`Cases`, `Batches`, `Profiles`, `Sources` or `Reference data`) and a description of what it does and the business rules that apply ([decisions: business API, data and workbook](../decisions.md#business-api-data-and-workbook)). The response examples are the GC-03 Case and hit summaries (`src/Aml.Api/Examples`), with a made-up Case id, subject reference, trigger event id and Profile name: the example of `createCase` and the `view=summary` example of `getCase` and `getHit`; and an invented search run (`search-run.json`), the example of `getSearch`, checked only against its schema. The full views have no example, since they hold identifier values. A Golden Case test fails when GC-03's summaries no longer match the examples. The document and the published schemas are kept as contract snapshots; a test fails on any difference.

`POST /api/cases` takes multipart form fields (`subjectRef`, `triggerEventId`, `files`, optional repeated `pageIds`) or a JSON body shaped as one batch item (`{subjectRef, triggerEventId, files: {name: text}, pageIds?: [..]}`); `POST …/analyses` takes `files` and `pageIds` as multipart, and each batch item may carry `pageIds`. Each named page must be `READ`; it is pinned into the Case's input files as `網頁_<pageId>.json` and its persons screened by name (`SOURCE_PAGE`, [external sources](external-sources.md#matched-against-the-customer)). A batch pins its items' pages at submit. `searchList` (a form field `true`/`false`, a JSON boolean, default `false`; on `POST /api/cases`, `POST …/analyses` and each batch item) also has the subject's candidates found in the list database ([the list search of a Case](identity-adjudication.md#the-list-search-of-a-case)): after the subject is read, the input gains `名單搜尋.json` (the candidates and the list database version searched) and `名單資料_<id>.txt` with the stored text of each evaluated candidate the caller sent no file for, all of one list database version; a Profile or news file the request sends for a Profile that is no row of the candidate table is refused (`INPUT_UNREADABLE`, `NOT_IN_CASE_TABLE`). A batch searches at submit: such a file refuses the whole batch, and an item whose files cannot be read is queued unsearched and fails as `INVALID_INPUT` when it runs. Another value is `INVALID_REQUEST`. `POST /api/batches` returns `202` with `Location: /api/batches/{batchId}` and a `BatchSubmitted` body (`batchId`, `queued`, `duplicates`: the idempotency keys of the items already queued, which are not queued again). `POST /api/cases` returns `201` with `Location` when this call wrote the Case's first revision, and `200` when a Case for the trigger and subject already had one: created earlier, or by a concurrent request. A Case whose first analysis failed (`503 PLATFORM_UNAVAILABLE`, say) has no revision yet and is still being created: the same request sent again writes revision 1 and answers `201` with `Location` ([idempotency](#idempotency-and-late-results)). A request body over `Api:MaxRequestBytes` (100 MB) is refused with `413` (`HTTP_ERROR`), multipart or JSON. Every `/api` response, errors included, is sent with `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`: answers hold personal data. For the same reason no framework log line carries the URL, its query or a body, and no request span carries the query ([request-line logging](platform-contract.md#operating-it), both hosts alike), and an uploaded file up to 5 MB is buffered in memory, not in a temp file.

- The revision record (`GET …/revisions/{revision}`) is the explanation and audit view ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).
- Authentication is OIDC/OAuth 2.0 with policy-based authorization, wired once the identity provider is known.

### Profile import

`POST /api/profiles/import` takes `名單資料_<id>.txt`, `.html` or `.htm` files (file pattern matched in any case), decoded as Case files are (UTF-16 by its byte order mark, else strict UTF-8, else CP950), and returns:

```text
profiles[]          profileId, profileKey, version, changed
batchId             the batch of queued re-analyses, or null when none was queued
queuedReanalyses[]  jobId, caseId, profileId, profileKey, version
rejected[]          file names not imported
```

- The content hash is the SHA-256 of the normalized export text: an HTML page is first converted to its export text; the BOM is dropped, line endings become LF, trailing blanks on each line and trailing empty lines are removed. CRLF and LF copies, and the `.txt` and `.html` of one Profile, therefore hash the same.
- An unchanged hash keeps the current version; a different one captures a new version, and the old one is kept.
- Rejected: a name that is not a Profile file; one Profile twice in one import (for example `.txt` and `.html`); content whose `Profile_ID` is not the ID in the file name, or that the Profile reader cannot read.
- A new version queues the re-analysis of the Cases that hold it ([re-analysis after a Profile change](#re-analysis-after-a-profile-change)). All jobs of one import share `batchId`; track them with `GET /api/batches/{batchId}`.

### Retrieval and merges

- `GET /api/profiles/search?name=` (`INDEX_SEARCH`) and `GET /api/cases/{caseId}/candidates` (`source=table`, the default: the Case's own candidate table, `CONTROLLED_SET`; `source=previous`: the Profiles of its latest input, `PREVIOUS_LINK`; `source=search`: the list search kept with its latest input, `INDEX_SEARCH`, empty when it asked for none) return candidates with `profileId`, `profileKey` (`DJ:<id>`), `matchedName`, `route`, `score`, `mode` and `truncated`, at most `top` (1 to 100, default 10). `truncated` is true on every candidate when the result holds fewer Profiles than matched, or more than `top` because exact alias and reading matches are never cut. The `INDEX_SEARCH` index is built from one list database version (the version is read before and after its Profiles, and a change in between reads them again; a list still changing after three reads fails the request with 503 `LIST_CHANGING`) and rebuilt on the first search after a capture.
- `GET /api/profiles/{profileId}` (`DIRECT_REFERENCE`) returns one captured Profile, at its latest version unless `?version=` names another, with `profileId`, `profileKey`, `version`, `latestVersion`, `contentHash` and `capturedAt`. `view=full` (the default) adds the Profile as read. `view=summary` adds the record type, gender, names, citizenship, categories, keywords, roles, official-list entry and findings, and `full`, the link to the full view; like the Case summaries it holds no field marked `IDENTIFIER` and, of the `PERSONAL` fields, only names, so dates of birth and death, documents, other identifiers, addresses, relationships and sources are left out. Any other view is `INVALID_REQUEST`. Routes take the Profile ID with or without the `DJ:` prefix. `GET …/versions` lists every version with its content hash.
- `GET /api/profiles/merges` returns `{ groups, rejected }`. Each group has `profileIds`, `profileKeys`, `edges` (each accepted merge with `a`, `b`, `basis` and `documentKey`) and `basis`; `rejected` lists every link of a would-be group that merges nothing, with `conflict`: the group's first contradicting pair (a DOB or gender conflict) or `OVERSIZED_GROUP` ([Profile-level deduplication](identity-adjudication.md#profile-level-deduplication)).

## Views

A Case, a hit and a Profile are returned whole by default; `view=summary` returns a summary, which leaves detail out and never adds any (`Core/CaseState/CaseViews`, pure functions over the stored revision):

- **Case** (`GET /api/cases/{caseId}`, `view=full` by default): the Case record (ids, status, current and effective revision, times), the full record of its effective revision (`effective`, left out when there is none) and the link to its revision list.
- **Case summary** (`view=summary`, also returned by `POST /api/cases` and `POST …/analyses`): the Case's ids and status, the effective revision and its time, the case result, a conclusion sentence (`案件結果 <case result>（revision <n>）：<hits> 個 hit，<k> 個需複核`, k the hits whose pair result is REVIEW or HIT, followed by `；revision <m> 未完成，未取代此結果` when a newer revision is not complete) and one line per hit (Profile ID, key and name, pair result, review priority, identity decision, and a link to that hit's summary in the same revision). Hits whose pair result is HIT come first, then the rest by review priority, then hit number; at most 10 are listed and the rest counted in `omitted`, so a HIT is never omitted while a non-HIT line is listed. Without an effective revision there is no result, the conclusion says why and `revision` links the latest one (none before the first analysis). `newerRevisionIncomplete` marks a newer revision that is not complete and so did not replace the result.
- **Hit** (`GET …/hits/{hit}`, `view=detail` by default): the full hit explanation ([explanation contents](#explanation-contents)).
- **Hit summary** (`view=summary`): the Profile, the source condition types that are HIT, the identity decision with its hard conflict or stage 3 row and its reason codes, the pair result and priority, up to 3 decisive pieces of evidence and `wouldChangeIf`. A direct document MATCH lists DOCUMENT as decisive evidence; a [direct name and birth MATCH](identity-adjudication.md#direct-name-and-birth-match) lists DATE_OF_BIRTH. Stage 3 rows 2 to 5 list the strongest support; otherwise the view lists conflicts whose code appears in the hit's reason codes, in reason-code order, so the deciding conflict comes first. A rule with no evidence of its own, such as a death before the subject's birth, lists none. On row 6 without conflicts the note 「僅前提條件相符」 stands in. The reason codes name the rule, such as a hard conflict downgraded to REVIEW for source quality (`SOURCE_QUALITY_DOWNGRADE`). Evidence is listed by group, status, strength and code, without the compared values; `detail` links the full hit.
- **Revision** (`GET …/revisions/{revision}`): the full record of one revision: result, explanation, lineage and data quality. Nothing is left out of it, unlike the summaries. `GET …/revisions` lists every revision with its time, case result, whether it is effective and how many changes it made against the previous effective revision (none for the first analysis or a revision without an explanation).

The hit views read the effective revision unless `?revision=` names another; any other `view` is `INVALID_REQUEST`. The full views hold identifier values; the summaries hold no field marked `IDENTIFIER` and, of the `PERSONAL` fields, only names ([data classification](system-overview.md#data-classification)). Views and revision records leave out null fields; the Case and hit summaries also leave out empty lists.

## Pagination

`GET /api/cases` needs `subjectRef`, `triggerEventId` or both. It returns Cases ordered by creation time, then id, in pages of `pageSize` (default 20, at most 100), with `nextPageToken` only when more follow. The token is the sort key of the page's last Case, base64url-encoded; it is passed back unchanged as `pageToken`, and one this API did not issue is `INVALID_REQUEST`. Paging by key, not offset, never repeats a Case and skips none that existed when paging started; a Case created meanwhile appears on a later page if its creation time sorts after the current position.

`GET /api/batches/{batchId}` pages its items the same way, by creation time, then job id, with `nextPageToken` null on the last page: `view=summary` (the default) lists the items not yet succeeded, `view=full` every item, and `status=` (`PENDING`, `RUNNING`, `SUCCEEDED`, `DEAD_LETTER`) the items in one status. A filter applies when each page is read, so an item whose status changes while paging can drop out of a filtered listing. The counts per status cover the whole batch as of that read.

## Errors

Every 4xx and 5xx response is an RFC 9457 problem (`application/problem+json`): `type`, `title`, `status`, `detail`, `errors[]` (what is wrong where) and `fix` (what to send instead). `type` is the problem's entry in the code catalog, `/api/codes/{code}`. A problem the framework raises (an unmatched route or unknown id, a parameter of the wrong type, a body that cannot be read, is over the size limit or arrives too slowly, a method the route does not allow, an unhandled exception) has the catalog description as `detail`, the request's `method` and `path` in `errors[]`, and the fix of its code:

| Code | Status | When |
|---|---|---|
| `INVALID_REQUEST` | 400 | a parameter or body the endpoint cannot use: a page URL that cannot be fetched (`errors[]` gives the `rule` it breaks, [received URL](external-sources.md#received-url-source-2)), no files, a `subjectRef` or `triggerEventId` missing, repeated, over 128 characters, with spaces at either end or holding control or format characters, a batch item that breaks any rule of `POST /api/cases`, its file rules included (`errors[]` holds `{item, error}`: the item's index and the error `POST /api/cases` would give), an unknown candidate source or view, a Profile search without `name`, a Case search without `subjectRef` or `triggerEventId`, a `top` or page size out of range or not a number, a page token this API did not issue; `errors[]` lists the batch items by index or names the parameter, except for a value of the wrong type or a body that is not JSON, which the framework reports as above |
| `UNSUPPORTED_FILE` | 400 | a file that is not `.txt`, `.html` or `.htm`, or over 5 MB, or two files that read as one name (letter case is ignored), or a name that is not plain (a folder, a control character or one of `\ / : * ? " < > \|`, the same rule on every OS), as multipart or JSON; a multipart client's folder is dropped first and never echoed back. `errors[]` gives each file, cut to 100 characters, with its size and `problem` (`TYPE`, `SIZE`, `NAME`, `DUPLICATE`, `MISSING`) |
| `INPUT_INCOMPLETE` | 400 | a required input file is missing or not unique: exactly one `案件資訊*.txt`, and the subject's own file (`客戶-背景資料.txt` for a customer, `客戶-關聯人背景資料.txt` for a related party) |
| `INPUT_UNREADABLE` | 400 | a file that is not in the export layout; `errors[]` gives `file`, `table` and `problem` (`MISSING_SECTION`, `MISSING_COLUMN`, `MALFORMED`); also a `名單資料_<id>` file whose body declares another Profile_ID (`PROFILE_ID_MISMATCH`), and with `searchList` a Profile or news file for a Profile that is no row of the candidate table (`NOT_IN_CASE_TABLE`, [the list search of a Case](identity-adjudication.md#the-list-search-of-a-case)) |
| `PAGE_UNUSABLE` | 400 | `pageIds` names a page that is unknown, `REFUSED` or `FAILED`; `errors[]` gives `{parameter: "pageIds", pageId, status, problem}` per page; for a batch, any item's page refuses the whole batch |
| `PAGE_NOT_READY` | 409 | `pageIds` names a page still `PENDING` (and none unusable); `errors[]` gives each page with its status; fix: wait until `GET /api/pages/{pageId}` says `READ` |
| `NOT_FOUND` | 404 | an unknown case, revision, hit, batch, Profile, page, search run (or one of another Case), code or schema, or no such route; a search asked for a Case without an analysis |
| `SEARCH_NOT_CONFIGURED` | 501 | `POST /api/cases/{caseId}/searches` on a host with no web search provider (`Search:Provider` unset) or with `Platform:Url` set; nothing queued ([grounding search](external-sources.md#grounding-search-source-3)) |
| `HTTP_ERROR` | other 4xx | e.g. a method the route does not allow |
| `LIST_CHANGING` | 503 | a list search (`GET /api/profiles/search`, or `searchList` on `POST /api/cases`, `POST /api/cases/{caseId}/analyses` or `POST /api/batches`, where it refuses the whole batch) found the list database changing on each of three reads, as while a Profile import runs; `Retry-After: 1`; fix: send the same request again after it ([the list search of a Case](identity-adjudication.md#the-list-search-of-a-case)) |
| `PLATFORM_UNAVAILABLE` | 503 | with `Platform:Url` set, the public-data platform that reads the stage and the digest of attached news and keeps the received pages could not be reached, did not answer within `Platform:TimeoutSeconds`, answered 5xx, 408 or 429, or answered 200 with something that is not JSON, as a proxy's page; a news model that fails on the platform (its `500`) also arrives as this code (`PlatformUnavailableException`: on any endpoint that analyses a Case, on `POST /api/pages` and `GET /api/pages/{pageId}`, and on a Case or batch naming pages, the whole batch refused); the bank host analysed and queued nothing and wrote no revision; fix: send the same request again later |
| `INTERNAL_ERROR` | 5xx | an unexpected failure (not a list being imported, which is `LIST_CHANGING`, nor the platform unavailable, `PLATFORM_UNAVAILABLE`); also the platform refusing the client's request (`PlatformRequestRejectedException`), a defect of the client, and an answer of the platform that is not the contract's (`InvalidDataException`: another shape, a value missing, unknown or not found in the text it was read from, [checked before use](platform-contract.md#operations)), with nothing written or pinned |

A missing Profile file is not an input problem: that candidate is `NOT_EVALUATED` and so is the revision's Case result (incomplete). The required-file check runs in the case reader (`TxtCaseReader.RequiredFileProblem`), which reports every unusable input as `CaseInputException`; the endpoints turn it into a problem, and a batch job into `INVALID_INPUT`.

Uploads accept `.txt`, `.html` and `.htm` files (extension in any case) up to 5 MB each: a multipart file by its own bytes, a file sent as JSON text (a batch item or a JSON `POST /api/cases`) by its UTF-8 encoding, so the same CP950 export counts larger as JSON. A JSON item that is null, lacks `subjectRef` or `triggerEventId`, has a file name with a path or characters not allowed in a file name, or has a null file content is refused, as is a form that repeats `subjectRef` or `triggerEventId`. Multipart uploads are read as raw bytes, and every file, an HTML page included, is decoded by the same rule ([encoding](extraction-and-normalization.md#encoding)): UTF-16 when a UTF-16 byte order mark says so, else strict UTF-8 (BOM dropped), else CP950 (Big5) with an `ENCODING_FALLBACK:<file>` finding; a page's meta charset is not followed. A page fetched for a received URL is decoded otherwise ([web text](external-sources.md#main-text-of-a-web-page)). The reader records each file's SHA-256 as its source hash on the case input (`SourceHashes`): of the uploaded bytes for an upload, of the UTF-8 encoding of the text for JSON input and for the re-analyses a Profile import queues (`REANALYZE_CASE`, run on the stored text); `POST …/analyses` is multipart and hashes the uploaded bytes. The hashes are stored in the revision's lineage ([lineage and quality](#lineage-and-quality)). Each revision stores its input files as decoded text for re-analysis.

## Data contracts

### Published schemas

The stored analysis result and explanation, each revision's lineage and quality, and the [views](#views) over them are Core records serialized with `CaseJson.Options` (camelCase, enums as UPPER_SNAKE strings, nulls left out). Their JSON Schemas are generated from the records with the .NET `JsonSchemaExporter` and served by `GET /api/schemas/{name}`: the stored records `case-analysis`, `case-explanation`, `analysis-lineage`, `analysis-quality` and `revision`, and the views `case-detail`, `case-summary`, `hit-summary`, `revision-line` and `case-page`. The schemas are the reference for field names and meanings; this section explains the main records and concepts.

- Every field carries a description, taken from `[Description]` on the record.
- `schemaVersion` is in every stored result and explanation and in the schema `$id` (`aml:CaseAnalysis:v<schemaVersion>`). A changed record raises it, and the PoC database is rebuilt ([structure](#structure)).
- Personal data is marked `x-sensitivity`: `PERSONAL` for names, dates of birth and death, addresses and text quoting them; `IDENTIFIER` for document and identifier numbers, masked or not. A field that can hold either, such as the subject and Profile values of a comparison row, carries `IDENTIFIER`. An unmarked field is public ([security and privacy](system-overview.md#data-classification)).
- Codes in any field are explained by `GET /api/codes` ([code catalog](#rest-resources)).

### Core identifiers

- `caseId`
- `subjectRef`
- `triggerEventId`
- `revision` (`analysisRevision` on a batch item)
- `profileKey = "DJ:" + profileId` for a list Profile; the Case and hit views carry both. `WEB:<pageId>-<n>` is a person on a page, the same key whether the page was received (retrieval mode `SOURCE_PAGE`) or found by the grounding search (`SOURCE_SEARCH`), `candidateRows` 0; `JY:` (judgments) is proposed ([external sources](external-sources.md#common-path))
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

`NO` is a value, not unknown ([flag reading](extraction-and-normalization.md#source-flags)). `rca` is kept so a NO can be told apart from a blank; it is not one of the three list flags. How the flags, `isRca` and the categories decide the list types is in [list-type determination](watchlist-and-adverse-information.md#list-type-determination). Several rows of one Profile are merged flag by flag: YES wins, then UNPARSEABLE, then NO, else MISSING.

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
detail: BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE   # code, see /api/codes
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
  parameterVersion: fs-synthetic-2-t1   # the set in force: the embedded default or Identity:FellegiSunterParameters
  total: 1.48             # bits: the sum of the terms
  terms: [{ level: NAME:EXACT, m: 0.784, u: 0.281, weight: 1.48, uSource: null }]   # one a compared group; m, u null: unweighted
```

`Identity:FellegiSunterParameters` names a JSON file that replaces the default parameter set at startup; the file may be partial (each field it leaves out takes the default's value, a `levels` object replaces the whole table), and one that is not a valid set stops the start ([calibration weight](identity-adjudication.md#calibration-weight)).

An identity MATCH is an identification by a [direct document match](identity-adjudication.md#direct-document-match), a [direct name and birth match](identity-adjudication.md#direct-name-and-birth-match) or the [match weight](identity-adjudication.md#calibration-weight) under its guards, not a disposition. The explanation restates the decision with its support, conflicts and unknown fields ([explainability](identity-adjudication.md#explainability)).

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
policyVersion: source-policy-0.3
reasonCodes: []
pepType: null             # PEP and RCA only, see /api/codes
program: null             # SANCTION with a confirmed measure: the list name
jurisdiction: null        # SANCTION with a confirmed measure: the authority
legalStageBasis: null     # the rule that gave legalStage (kind LEGAL_STAGE_BASIS in /api/codes);
                          # null exactly when legalStage is UNKNOWN
```

The record is `SourceCondition`, at `conditions` of each hit. `type` is the bank's list type; `UNKNOWN` is an unmapped source category, left for the reviewer; `riskCategories` carries what the source alleges ([decisions: sources and list types](../decisions.md#sources-and-list-types)). A "Fraud HIT" is therefore an `ADVERSE_MEDIA` SourceConditionResult with `status: HIT` and `FRAUD` in `riskCategories`, not a separate condition type. Category and legal-stage values are listed in [watchlist and adverse information](watchlist-and-adverse-information.md). `legalStageBasis` names the rule that read the stage from attached news (ADVERSE_MEDIA) or `STAGE_OFFICIAL_WANTED_LIST` for an active official wanted list; the explanation shows it as `法律階段 CONVICTED（依據：<name>（<code>））` ([stage from attached news](watchlist-and-adverse-information.md#stage-from-attached-news)). `amlRelevance` feeds Article 22 ② ([disposition recommendation](watchlist-and-adverse-information.md#article-22-2-adverse-news-unrelated-to-mltfpf)).

### ScreeningAssessment

```text
HIT | NO_HIT | REVIEW | NOT_APPLICABLE | NOT_EVALUATED
```

#### Combination matrix

Canonical pair-level matrix ([decisions: identity and identification](../decisions.md#identity-and-identification)), applied by `AssessmentPolicy` to Sanction, PEP/RCA and watchlist conditions alike.

| Source condition | Identity | Pair result |
|---|---|---|
| HIT | MATCH | HIT |
| HIT | NO_MATCH | NO_HIT |
| HIT | REVIEW / PROBABLE_MATCH | REVIEW |
| NOT_HIT | any | NOT_APPLICABLE |
| UNKNOWN | MATCH | REVIEW (HIGH) |
| UNKNOWN | REVIEW / PROBABLE_MATCH | REVIEW |
| UNKNOWN | NO_MATCH | NO_HIT |

- MATCH settles identity, not the source condition. If the condition is UNKNOWN, the reviewer still needs to settle it.
- A pair with an UNKNOWN condition carries `SOURCE_CONDITION_UNKNOWN`, whatever its result.
- A pair with several conditions takes the highest result (NOT_APPLICABLE < NO_HIT < REVIEW < HIT); a pair with none is NOT_APPLICABLE.
- The matrix is the same for every list type: an identity NO_MATCH on a HIT or UNKNOWN Sanction, PEP or RCA condition gives NO_HIT, as on adverse media (no blanket human review; the user's decision of 2026-11-27). MATCH with a HIT condition gives HIT for those list types too.
- A candidate Profile without Profile data is not evaluated: it is listed in `notEvaluatedProfiles`, and the Case result is NOT_EVALUATED.

PROBABLE_MATCH is never exposed as the pair or Case result: the stored identity decision holds it, and the pair surfaces as REVIEW with high priority (normal when the attached news disagrees with the Profile). Case-level aggregation is the [case-level result](#case-level-result).

### DispositionRecommendation

```yaml
recommendation: ON_LIST | NOT_ON_LIST   # null when no rule resolves the pair
reasonCodes: []           # e.g. ART22_FOREIGN_PEP_PRESUMPTION
pendingChecks: []         # checks still to run outside the system, with or without a recommendation
advisory: true            # always: the final selection happens outside the system
```

Never changes the IdentityResult or the SourceConditionResults ([decisions: identity and identification](../decisions.md#identity-and-identification)).

### VerificationRecord

The system has no verification-record type. It lists each triggered check as a code in `pendingChecks` of the DispositionRecommendation: `EMPLOYMENT_RELEVANCE`, `FORMER_PEP_INFLUENCE`, `REGION_RELEVANCE`, `IDENTITY_CHECK`, `JUDGMENT_PARTY_IDENTITY`, and `CONFIRM_NATIONALITY` from ①. The checks are performed and recorded outside the system ([decisions: identity and identification](../decisions.md#identity-and-identification)); their types, search outcomes, conclusions and rules are in [disposition recommendation](watchlist-and-adverse-information.md#verification-records).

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

The revision record's `explanation` holds, per pair:

- hit reason: hit number, screened subject (`customer` or `related party` with name), `profileId`, `profileKey` and main name (`profileName`), the names the candidate table matched (`matchedNames`), `isRca` (the table's `Is RCA?`), the list categories (`sourceCategories`), whether news is attached (`attachedNews`), and the source conditions below, which say why the flags or category were used;
- comparison table: the nine fields of the bank's screening specification, in its order and wording: 中文姓名 (with aliases, former and maiden names), 英文姓名 (romanizations and name order), 國籍／所在地國家 (the status is the nationality comparison; the countries of the addresses follow as 所在地 and the note says whether they agree, which is never a conflict), 年齡（出生日期） (the birth date is what is compared; the age on the analysis date follows it, two ages when the date is known to the year), 性別, 證件號碼／統編 (the identity document, or the registration or IMO number against an organization record; a legal person's tax number is shown masked, a natural person's is compared with nothing and not shown), 地址, 職業／任職機構, 其他可識別身分資訊 (reference numbers and other labelled identifiers, relatives, related companies and a legal person's senior managers; the status is that of the group that says the most, and the first five related people of the Profile are named, the rest are in `relatedParties`); each row has subject value, Profile value, comparisonStatus, `difference` (codes, joined with `；`) and `note` (reviewer text, such as how a stated age was reckoned);
- related parties named by the bank data (`SUBJECT`) and by the Profile (`PROFILE`);
- evidence, conflicts, unknown fields and reason codes;
- `wouldChangeIf`: the stage 3 row and code the identity decision would move to if a document of the same type, or a full DOB, were comparable and agreed or conflicted; an agreeing document that would be a direct document match has no `stage3Row` and the decision MATCH, and a full DOB more than two years off, or a different valid national identity number where the gate would close it, is the stage 1 rule, so its line has no `stage3Row` and the decision NO_MATCH ([contrastive explanation](identity-adjudication.md#contrastive-explanation)); it never states an external result;
- source conditions, DispositionRecommendation and the pending verification checks;
- a five-part summary: internal data, external data, agreements and differences, key evidence or gaps, conclusion;
- `evidenceScore`: the complete account of the pair's evidence ([scoring rule](scoring-rule.md#explanation)): one row per evidence group (missing groups at 0 points) and per source condition, each with its points, source kind and factor, status, level, direction, code and the documents it rests on; what the rules did that the points do not show, by code (the rule that concluded the pair, and the vetoes, caps and holds that apply); the sums; the policy version and its approval (`PROPOSED`); and a note that the points describe the evidence and the rules decide. It is built from the same identity result and conditions as the decision, carries no band or threshold, and changes no decision, reason code or summary sentence; a revision stored before it reads it as null.

Only a pair in REVIEW carries `reviewPriority`, the order of the review queue. It is HIGH for a MATCH whose source condition is UNKNOWN, a raised Sanction condition or a PROBABLE_MATCH; NORMAL for stage 3 row 5, and for a PROBABLE_MATCH whose attached news [disagrees with the Profile](identity-adjudication.md#birth-date-and-gender-stated-in-a-source), unless a raised Sanction condition takes precedence; LOW otherwise. Every pair carries `pairReasonCodes` (e.g. `SOURCE_CONDITION_UNKNOWN`, `ATTACHED_NEWS_DISAGREES_WITH_PROFILE`); per Case, `notEvaluatedProfiles` and `changesFromPreviousRevision`, compared against the last effective revision (`ADDED`, `REMOVED`, `RESULT_CHANGED`, `IDENTITY_CHANGED`, `REASONS_CHANGED`, each with `profileId`, `profileKey`, from and to).

The summary only restates recorded facts; it adds none. Its conclusion and key-evidence parts say each decision in words first and keep the code after it in brackets, so a reviewer can read the sentence and an auditor can still look the code up in `/api/codes`: `身分判斷：很可能是同一人（PROBABLE_MATCH，第三階段第 4 列）；對外結果：需人工複核（REVIEW），複核優先序高（HIGH）；理由：在可得精度內一致（CONSISTENT_AT_AVAILABLE_PRECISION）…`. Reason codes, Article 22 codes and pending checks take their name from the code catalog; nothing is left out: the external-data part names every reason code of every source condition, HIT or not. Sources are listed with `ref` (`S1`, `S2`, …), id, name, URL, retrieval date, where used and whether attached to the Profile; the summary's external-data part cites them as `[S1]`. Nothing is dropped to shorten the response.

### Lineage and quality

Each revision is stored with:

- **lineage**: every input file with its SHA-256; every Profile the analysis used, with the list database version holding the same content (`LIST_DATABASE`) or `CASE_FILES` when it came from the Case's files only, and its content hash; the versions of the source policy, the code catalog, the stored schema (`CaseJson.SchemaVersion`, the format the database holds, [structure](#structure)) and the application; the analysis date (`as_of`: the bank's local date in `Analysis:TimeZone`, [real dates](identity-adjudication.md#real-dates)) the time-dependent rules ran on; the news model version when the [news models](watchlist-and-adverse-information.md#news-models) read an article (`news_model_version`, else null); and each received page used with its URL, fetch time, body hash and text hash (`pages_json`, else null); and, for each country with name statistics, the statistics file and the two numbers of the [common-name guard](identity-adjudication.md#direct-name-and-birth-match) in force, the factor and the whole-number limit, each within the range the start checks (`name_frequency_json`; null on a revision stored before it), so a decision made under other numbers can be told apart; and the version of the [match weight](identity-adjudication.md#calibration-weight)'s parameter set in force (`match_weight_parameters`, script 0005; null on a revision stored before it); and the [scoring rule](scoring-rule.md)'s policy version the explanation's evidence score was built with (`score_policy_version`, `scorePolicyVersion`, script 0007; null on a revision stored before it);
- **quality**: comparison cells in total and by missing, uncertain and conflict, with their rates; Profiles not evaluated; data quality findings counted by code, once per hit. The Golden metrics compute their cell rates with the same function (`AnalysisQuality.Of`).

## Case workbook

`GET /api/cases/{caseId}/workbook` returns the effective revision, or `?revision=`, as an Excel workbook (`Infra/Excel/CaseWorkbook`, written by `Infra/Excel/Xlsx` with the standard library; [decisions: business API, data and workbook](../decisions.md#business-api-data-and-workbook)). It restates the stored revision and adds nothing. Its twelve sheets are each one table with a bold, frozen and filterable header row, and the hit number joins them:

| Sheet | Rows |
|---|---|
| 說明 | the Case (ids, status, revision, analysis time in UTC, case result, conclusion, changes), lineage (input file hashes, Profile versions, rule versions, the news model version when the models ran, each country's name statistics with its two numbers, the scoring policy of the evidence score), quality counts and rates, and a data dictionary naming the field and meaning of every column |
| 命中 | one per hit: Profile, list categories, HIT conditions, identity decision, stage 3 row, hard conflict, reason codes, pair result, review priority, Article 22 recommendation, findings, unknown fields, `wouldChangeIf`, the summary sentences, the news summary (full view only), the evidence score's identity sum and its notes by code |
| 比對 | one per comparison row: field, status and difference |
| 證據 | one per support and conflict item: group, direction, status, strength and detail |
| 證據分數 | one per row of the [evidence score](scoring-rule.md#explanation): the question (identity or the list type), group or condition, direction, status, level, code, source kind, factor, points and the documents it rests on; it decides nothing |
| 來源 | one per source: ref, id, name and URL (full view only), dates, use and whether it is attached to the Profile |
| 新聞人物 | one per person the [news digest](watchlist-and-adverse-information.md#news-digest) names: name (full view only), match to the Profile person, roles, party, mentions and the identifiers written next to the name (full view only) |
| 新聞事件 | one per news event: type, certainty, source, actor (full view only), actor match, date as written and resolved, agency, offences and their risk categories, amount, penalty, requested penalty, finality and the quoted sentence (full view only) |
| 模型人物 | one per person or organisation the [news models](watchlist-and-adverse-information.md#news-models) found: name and other forms (full view only), organisation or not, party, whether it is the Profile person, mentions and model version; empty without the models |
| 模型事件 | one per event the news models read: name (full view only), type, certainty, probability and the sentence (full view only) |
| 變更 | one per change from the previous effective revision; none for a first analysis, which 說明 says |
| 代碼 | every catalogued code the other sheets show, with its kind, Chinese name and meaning |

`view=summary`, the default, holds what the summaries hold: no `IDENTIFIER` field, no compared value or note and, of personal data, only the Profile's main name. `view=full` adds the screened subject, matched names, the internal and external data sentences, compared values, notes, and source names and URLs (a news title can quote personal data). The 說明 conclusion is the Case summary's for the effective revision; another revision's says which revision is effective. A value joined with `；`, or with `,` in a change, is looked up as several codes for 代碼. Text is a text cell formatted as Text, never a formula, and Excel does not flag text that looks like a number; characters XML cannot carry are dropped, text over 32,767 characters is cut with a note, and literal `_xHHHH_` text is then escaped so Excel shows it as given (the limit counts the text shown, not the escapes). URLs are text, not links. Times are UTC. The same revision gives the same bytes on the same .NET runtime; another runtime may compress differently. The file is named `case-<caseId>-revision-<n>.xlsx` and sent with `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`, and each workbook issued is logged with its Case, revision and view, never its content (`Aml.Api.Workbook`); the entry is written before the transfer, so it does not prove the file arrived. An unknown `view` is `INVALID_REQUEST`; an unknown Case or revision, or a Case without an effective revision and no `?revision=`, is `404`.

Known limits:

- A downloaded file opens in Excel's Protected View (Mark of the Web); it has no macros, links or external references to enable.
- Excel saves text it was given as formula-like (`=`, `+`, `-`, `@` first) as text in `.xlsx`; saved as CSV and reopened, such a value can run as a formula. The workbook does not alter values to prevent it.
- Cells are inline strings, which Excel, LibreOffice and openpyxl read; a reader that supports only shared strings may fail on them.

How it is sent:

- The workbook is built in memory before the response starts, so a failure while building it is a `500` problem, not a cut file (a transfer the client aborts can still end short of `Content-Length`), and the response carries `Content-Length` and `Content-Disposition: attachment` with the file name, encoded by ASP.NET Core. `ZipArchive` writes synchronously, which ASP.NET Core forbids on the response body, so it never writes there. A workbook is tens of kilobytes; a Case large enough for the copy to matter would stream from a temporary file instead.
- There are no range requests, `ETag` or `Last-Modified`: a `no-store` response is not resumed or revalidated.
- Workbooks are built a few at a time: a concurrency limit (ASP.NET Core rate limiting) lets `Api:WorkbookConcurrency` (default 16) build at once and `Api:WorkbookQueue` (default 64) wait, oldest first. A request past both is refused before the Case is read, with `429`, `Retry-After: 1` and an `HTTP_ERROR` problem; other endpoints are not limited. The limit is per instance, not per user; values that cannot work (concurrency under 1, a negative queue) stop the start. A workbook takes about 1 ms of CPU and 13 KB for a Golden Case, so the limit mainly bounds the database reads and memory a burst takes.
- Telemetry: each workbook issued adds to `aml.workbooks` and records `aml.workbook.duration` (ms, reads included, the wait for a permit not: that is `aspnetcore.rate_limiting.request.time_in_queue`) and `aml.workbook.size` (bytes), each tagged with `view`; a `BuildCaseWorkbook` trace span carries the view and, once the Case is found, its id and the revision. Rejected requests appear in ASP.NET Core's own rate-limiting metrics (`aspnetcore.rate_limiting.*`) and as `429` in the HTTP server metrics.
- The app adds no response compression, output caching or CORS. When a deployment adds them: leave the workbook out of compression (an `.xlsx` is already a zip, and compressing a response that holds secrets over HTTPS invites BREACH) and out of output caching, which caches whatever it is told regardless of `no-store`; a browser client on another origin reads the file name only if CORS exposes `Content-Disposition`. The endpoint needs an authorization policy once authentication is wired; limits per user and alerts on bulk downloads of personal data wait for it ([open questions](../plan/open-questions.md#case-and-execution)).

## Durable batch execution

A database job table ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)) with:

```text
jobId, jobType, batchId, idempotencyKey, caseId, analysisRevision,
status, priority, attemptCount, nextAttemptAt, leaseOwner, leaseExpiry,
createdAt, completedAt, errorCode, releaseCount, payload
```

The payload is stored in the job row, so a restart loses nothing. Indexes and column order are in [structure](#structure).

Job types:

| Type | Queued by | Payload | Runs |
|---|---|---|---|
| `ANALYZE_CASE` | `POST /api/batches` | subjectRef, triggerEventId, files | Case creation and first analysis, as `POST /api/cases` |
| `REANALYZE_CASE` | `POST /api/profiles/import`, in the capture transaction | jobId, caseId, profileId, profileKey, version | re-analysis of the Case's latest input with the current list versions of its Profiles |
| `FETCH_PAGE` | `POST /api/pages` (one-application mode) or the platform's `readUrl`, in the transaction that marks the page `PENDING` | pageId, url (no customer data) | fetch through the URL guard, read the persons, store the page `READ`, `REFUSED` or `FAILED`, also `FAILED` with the error code when dead-lettered by any path, in the dead letter's transaction ([external sources](external-sources.md#received-url-source-2)); completes with no Case |
| `SEARCH_WEB` | `POST /api/cases/{caseId}/searches` (one-application mode, a provider composed), in the transaction that stores the search run | searchId (no customer data) | build the queries from the Case's latest input, search, filter, queue or reuse the kept pages, defer itself (`SEARCH_PAGES_PENDING`) while any is `PENDING`, then re-analyse the Case with the pages the found-page gate lets through as a new revision; the run `FAILED` with the error code when dead-lettered by any path, in the dead letter's transaction ([grounding search](external-sources.md#grounding-search-source-3)) |

Each host runs the job types it has the services for, from its own job table, with the same `JobWorker` and `BatchService` (`Aml.Hosting`; retries, deadline, dead letter and shutdown alike): the bank host the Case types and `FETCH_PAGE` in the one-application mode, and `SEARCH_WEB` there when a search provider is composed (`Search:Provider`); the two Case types with `Platform:Url` set; the platform `FETCH_PAGE` only. A job of a type the host does not run, such as a `FETCH_PAGE` left in the bank's table from before the switch to `Platform:Url`, is dead-lettered at once as `JOB_NOT_ON_THIS_HOST`.

Job statuses: `PENDING`, `RUNNING`, `SUCCEEDED` (with `caseId` and `analysisRevision`; a `FETCH_PAGE` has neither, its outcome is on the page; a `SEARCH_WEB` has the Case and the revision it wrote itself, none when it wrote none), `DEAD_LETTER`. `GET /api/batches/{batchId}` reports counts per status and, a page at a time ([pagination](#pagination)), the items with their idempotency key, attempts, `caseId`, `analysisRevision` and `errorCode`, for submitted batches and re-analysis batches alike.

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
| superseded re-analysis | a `REANALYZE_CASE` (or the re-analysis of a `SEARCH_WEB`) overtaken by a newer revision writes nothing and is deferred with `INPUT_SUPERSEDED`: `PENDING` after the backoff, the attempt given back, never dead-lettered from here ([version model](#version-model)) |
| pages pending | a `SEARCH_WEB` whose kept pages are not all read writes nothing more and is deferred with `SEARCH_PAGES_PENDING`: `PENDING` after `Batch:RetryDelay`, the attempt given back, never dead-lettered from here; each page's own `FETCH_PAGE` ends `READ`, `REFUSED` or `FAILED`, and `Search:MaxWaitMinutes` (default 60) after the search the run goes on without the pages still `PENDING` ([grounding search](external-sources.md#grounding-search-source-3)), so the wait ends |
| idempotency key | unique across the job table; a repeated `ANALYZE_CASE` is reported as a duplicate, a repeated `REANALYZE` is skipped in the outbox |
| checkpoint | a retry after a crash reuses the stored revision ([idempotency](#idempotency-and-late-results)); a re-analysis whose input already matches the list database creates no revision |
| durability | the submit is durable; a job's own writes commit without a log sync |
| failed/dead-letter | `DEAD_LETTER` when the budget is spent, or at once for an unusable payload or input; error codes below |
| outcome not recorded | a database error while recording the result is logged as a warning; the job returns to the queue when its lease expires |
| operator re-run | `POST /api/batches/{batchId}/rerun` gives dead-lettered items a fresh budget; in the same transaction, before the jobs leave `DEAD_LETTER`, the `FAILED` search run of each rerun `SEARCH_WEB` goes back to `WAITING` when it had searched, else `QUEUED`, its problem and completion cleared (`Batch.RequeueRerunSearches`, then `Batch.Rerun`) |

**Bounded workers.** A finished job's slot is refilled at once. With the ONNX models configured, a Case's attached news is read on the processor, from tenths of a second for a short item to seconds for a long one ([cost](watchlist-and-adverse-information.md#three-readers)). While the running jobs mostly wait on the language model, more workers finish a batch sooner; once the processor is saturated they add no throughput, every running job takes longer, and an attempt that passes `Batch:Timeout` is retried. The model work of the running jobs is not limited further inside the process.

**Timeout and cancellation.**

- The timeout is measured on the injected `TimeProvider`, like every other time of a job.
- The analysis itself is not interrupted, but the language-model calls awaited before it take the job's token (its deadline linked with the host stopping, [cost](watchlist-and-adverse-information.md#three-readers)), so on either no further call starts. A job past its deadline does not write its revision.
- On host shutdown the running analyses are cancelled and the worker waits for every job to settle; `Batch:ShutdownTimeout` sets the host's shutdown timeout. An analysis already stored records its outcome. Any other job goes back to `PENDING` at once without spending an attempt, within the release limit ([job claim](#job-claim)); its Case, if stored, is reused when it runs again.
- The settings are checked at startup: `Batch:Timeout` must be below `Batch:Lease`, and `Batch:ShutdownTimeout` above `Batch:Timeout`.

**Missing stage answer.** It applies to `ANALYZE_CASE` and `REANALYZE_CASE` alike.

- When a configured stage model's answer is missing on any raised condition (HIT or UNKNOWN with `STAGE_READER_NO_ANSWER`, [a missing answer](watchlist-and-adverse-information.md#three-readers)) and the job has attempts left, `CaseService` writes no revision and the job fails with `STAGE_NO_ANSWER`, retried after the backoff (`CaseLifecycle.StageAnswerMissing`). `BatchService` passes whether the claimed attempt is the last (`attemptCount` ≥ `Batch:MaxAttempts`). A NOT_HIT condition keeps the indicator and is written at once.
- The last attempt writes the revision, with UNKNOWN and the indicator on the hits whose answer is still missing, and the job succeeds: a model that is down leaves a revision a reviewer can see, not a `DEAD_LETTER`.
- Until then the Case (a batch item's, created on the first attempt under the job's id) stays at revision 0: `GET /api/cases/{caseId}` answers `200` with the Case at status `OPEN`, `currentRevision` 0 and no effective record (`view=summary`: no effective revision, no result, no hits and the conclusion 尚未分析), and its revision list is empty. The batch item reads `PENDING` with `errorCode` `STAGE_NO_ANSWER`, its `attemptCount`, and no `caseId` or `analysisRevision` until it succeeds. A re-analysis keeps the Case at its last revision the same way.
- A spent language-model budget is a missing answer and retries the same way.
- `POST /api/cases` and `POST /api/cases/{caseId}/analyses` write at once, with the indicator; the caller can re-analyse.

**Idempotency keys.**

- `ANALYZE_CASE:{length of triggerEventId}:{triggerEventId}:{subjectRef}`: a repeat is reported as a duplicate, not queued. The length keeps a `:` inside a ref from making two alerts one key.
- `REANALYZE:{caseId}:{profileId}:{version}`: a repeat is skipped in the outbox.
- `SEARCH_WEB:{searchId}`: the search id is random, so every `POST …/searches` is a new run with its own job; two requests are two runs.

**Durability.** The job's own writes are replayable ([group commit](#group-commit), [decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)). After a power loss the newest of them may be gone: the job reads PENDING, or RUNNING until its lease expires, and runs again; a job on its last attempt is dead-lettered (`LEASE_EXPIRED`) and needs a re-run. A batch item's new Case takes the job's id, so the re-run finds or stores the same Case.

**Error codes** (`errorCode` of a job):

- `INVALID_PAYLOAD`: unknown job type, bad JSON or a missing field; dead-lettered at once, without retry.
- `JOB_NOT_ON_THIS_HOST`: a job type this host has no service for (a `FETCH_PAGE` on the bank host with `Platform:Url` set, a Case job on the platform); dead-lettered at once, without retry; its page is `FAILED` with this code in a table nothing reads, and the URL is sent to `POST /api/pages` again.
- `INVALID_INPUT`: the files are unusable (the case reader's `CaseInputException`); dead-lettered at once, without retry. The fixed files go to `POST /api/cases`, since the idempotency key refuses a second batch item. Unusable means a `CaseInputException`, which the case reader also makes of the failures a layout mismatch causes: `TxtCaseReader.ReadFiles` reads its parts through `CaseInputException.ReadOrMalformed`, which turns `IndexOutOfRangeException`, `KeyNotFoundException`, `InvalidOperationException`, `FormatException`, `ArgumentException` (and its subtypes), `IOException` and `JsonException` into a MALFORMED one. Only an exception outside that set is a fault of the reader, not unusable input: `EXCEPTION:<type>`, retried. A Profile import uses the same set (`CaseInputException.IsUnreadable`, beside `ReadOrMalformed` in `Infra/Txt/CaseInputException.cs`): a file whose reading throws one of them, or a `CaseInputException`, is rejected; any other failure of the reader fails the import. `INVALID_INPUT` is for `ANALYZE_CASE` only: a `REANALYZE_CASE` whose stored input, with its Profiles replaced, no longer reads fails as `EXCEPTION:CaseInputException`, retried while attempts are left and then dead-lettered, and writes no revision.
- `TIMEOUT`: past the deadline.
- `STAGE_NO_ANSWER`: a missing stage answer, or a missing page judgment answer in a `FETCH_PAGE` job, before the last attempt; never dead-letters.
- `INPUT_SUPERSEDED`: a `REANALYZE_CASE`, or a `SEARCH_WEB`'s re-analysis, overtaken by a newer revision (each reads the Case before its input, so a revision written in between takes its number); deferred with its attempt given back, never dead-letters.
- `SEARCH_PAGES_PENDING`: a `SEARCH_WEB` whose kept pages are still being fetched; deferred with its attempt given back, never dead-letters.
- `HTTP_STATUS:<n>`, `ROBOTS_UNAVAILABLE`, `UNREACHABLE`: a transient page problem for a `FETCH_PAGE` before its last attempt; the last attempt stores the page `FAILED` instead, so it never dead-letters.
- `PLATFORM_UNAVAILABLE`: with `Platform:Url` set, the platform could not read the Case's attached news (unreachable, 5xx, 408 or 429, a 200 that is not JSON, or past `Platform:TimeoutSeconds` when that is set below the time the job has left; with the default a hung platform ends the attempt as `TIMEOUT` instead, [platform settings](#platform-settings)); no revision, retried after the backoff while attempts are left, then dead-lettered. A platform that refuses the request itself (a 3xx, since no redirect is followed, or any other 4xx, `PlatformRequestRejectedException`) is a defect of the client: `EXCEPTION:PlatformRequestRejectedException`, dead-lettered at once without retry.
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

- `Batch.RenewLease` extends `lease_expiry` just before the job writes its analysis revision; zero rows (the lease expired and was reclaimed) stops the job before it writes;
- `Batch.Complete` and `Batch.Fail` change only that row, on the attempt it claimed; zero rows means the lease was reclaimed or the job already finished, and the worker logs a warning and leaves the job's state to its owner;
- `Batch.Release`, when the host stops during a job, puts it back to `PENDING`, due at once, and takes back the interrupted attempt (`attempt_count - 1`) while `release_count` is below `Batch:MaxReleases` (5); past that the attempt counts, and a job whose attempts are spent is dead-lettered (`RELEASE_LIMIT`). `release_count` rises on every release, and a re-run resets it with the attempts.

`Batch.ReclaimExpired` returns a RUNNING job past its lease (its worker died) to `PENDING`, due after `Batch:RetryDelay`, or dead-letters it when its attempts are spent.

Whenever `Batch.Fail`, `Batch.ReclaimExpired` or `Batch.Release` dead-letters a job, the job store runs `Batch.FailDeadLetteredPages` and `Batch.FailDeadLetteredSearches` in the same transaction: every page still `PENDING` under a `FETCH_PAGE` job in `DEAD_LETTER` becomes `FAILED` with that job's error code ([external sources](external-sources.md#received-url-source-2)), and so does every search run not `COMPLETED` under a `SEARCH_WEB` job in `DEAD_LETTER`, with the dead letter's time ([grounding search](external-sources.md#grounding-search-source-3)). A re-run leaves the run `FAILED` until its job writes the run's next state.

Ceiling: many concurrent workers cause wasted attempts; upgrade to `UPDLOCK, READPAST` (SQL Server) or `FOR UPDATE SKIP LOCKED` (Oracle) when measured.

## Persistence

SQLite for the PoC, replaced later by Microsoft SQL Server or Oracle; Dapper + DbUp, no EF Core ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).

### Structure

```text
Aml.Infra/Persistence/
├── SqliteDatabase.cs         # connections, DbUp upgrade, the only place aware of the provider
├── SqlCatalog.cs             # loads Sql.<provider>.xml
├── Repositories/             # CaseStore, ListStore, PageStore, SearchStore (JobStore lives in Aml.Infra/Jobs)
├── Sql/                      # Sql.xsd, Sql.sqlite.xml
└── Scripts/Sqlite/           # DbUp DDL: 0001_schema.sql, then add-only 0002 to 0008
```

When a second provider is chosen, the provider-specific parts of `SqliteDatabase` move behind `IDbConnectionFactory` and an `ISqlDialect` (parameter prefix rewrite, unique-violation detection).

| Table | Holds |
|---|---|
| `aml_case` | one row per Case; unique on `(trigger_event_id, subject_ref)` (`uq_case_trigger`), indexed by `subject_ref` |
| `case_analysis` | every analysis revision with its result and explanation as JSON, read back into their Core types |
| `case_input` | the input files (decoded text) of each revision, for re-analysis after a source update; a received page the analysis named is one of them, `網頁_<pageId>.json`, the page record as read, so the Case's link to a page lives here, never on `web_page` ([external sources](external-sources.md#matched-against-the-customer)); a page a search run pinned is `搜尋網頁_<pageId>.json` |
| `search_run` | one row per grounding search run, keyed by its random search id, with its Case: status, problem, the `SEARCH_WEB` job (indexed), request and completion times as columns, and the run (queries, results) as JSON. The query texts are the subject's name forms, so this is Runtime Query data kept with the Case ([grounding search](external-sources.md#grounding-search-source-3)) |
| `analysis_lineage` | what a revision was computed from ([lineage and quality](#lineage-and-quality)) |
| `analysis_quality` | data quality of a revision: comparison cells by status, Profiles not evaluated, findings counted by code |
| `case_hit`, `hit_evidence`, `hit_reason` | queryable facts of each hit (identity decision, stage 3 row, hard conflict, pair result, priority; each evidence group's direction, status, strength and detail code; identity, pair and disposition reason codes in order); `hit_reason` indexed by `reason_code` |
| `job` | batch jobs ([durable batch execution](#durable-batch-execution)); unique on `idempotency_key` (`uq_job_idempotency`), indexed by `(batch_id, status)` and, for claiming, `(status, priority DESC, created_at, next_attempt_at)`; `payload` is the last column |
| `list_profile` | every captured Profile version with the SHA-256 of its normalized export text ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities)); rows are never updated or deleted |
| `web_page` | one row per page received by URL, keyed by its page id; details below. With `Platform:Url` set it stays empty on the bank host: the page lives on the platform |

`web_page` holds the canonical URL, status (`PENDING`, `READ`, `REFUSED`, `FAILED`) and problem, the `FETCH_PAGE` job and batch it is queued under, and its latest fetch: final URL, media type, title, time, body SHA-256, main text, the publication date at its precision and its source `METADATA`, `TEXT`, `UPDATE_DATE` or `MISSING` (both NULL until read), and the reading as JSON ([external sources](external-sources.md#received-url-source-2)). A fetch overwrites the previous one. The long columns are last, as in `job`.

The platform's host keeps its own SQLite file (`Database:ConnectionString`, default `aml-platform.db`; `/data` in its container image) with the same schema and the same upgrade, so one format and one upgrade path serve both hosts. Only its `web_page` and `job` tables are ever written; the Case, list and analysis tables exist and stay empty, since no Case, list Profile or customer reaches it. A schema of its own would leave those tables out altogether; the shared one was chosen as the smaller change while the platform's store is SQLite ([platform contract](platform-contract.md#the-fact-store-bigquery)).

The schema is `0001_schema.sql` plus add-only scripts, each a new table, a new nullable column or a new index (`0002_web_page.sql`, `0003_web_page_published.sql`, `0004_lineage_name_frequency.sql`, `0005_lineage_match_weight.sql`, `0006_job_batch_order.sql`: `ix_job_batch_order (batch_id, created_at, job_id)`, so a page of a batch's items is read in its keyset order without sorting the batch, `0007_lineage_score_policy.sql`, `0008_search_run.sql`), run in name order. The PoC database is disposable ([decisions: business API, data and workbook](../decisions.md#business-api-data-and-workbook)): when an existing column or the stored JSON format changes, `CaseJson.SchemaVersion` is raised and `0001` with it. `0001` records the format as `PRAGMA user_version` (14 today), and startup refuses an existing database whose version is not `CaseJson.SchemaVersion`, so a development database of an earlier format must be rebuilt as below. An older development database is not migrated: stop the service, delete the database file with its `-wal` and `-shm` files, and start; the schema is created afresh. A script that only adds a table, an index or a nullable column (read as null on rows stored before it) leaves the format as it is, and DbUp applies it to an existing database at startup. Old formats are never read; a stored record that does not read as its type fails, and so does one missing an enum its record's constructor takes without a default (an identity decision, an evidence's comparison status or direction), which would otherwise read as the enum's first value, NO_MATCH or EXACT (`CaseJson`). Before a production database exists, an ADR switches every change to add-only migrations starting from this schema.

The JSON in `case_analysis` is the full record; the fact tables are an index of it for calibration and monitoring queries, written in the same transaction, so they never disagree with it.

Configuration: `"Database": { "ConnectionString": "..." }`. SQLite-specific settings stay in `SqliteDatabase`: foreign keys, busy timeout (5 s) and in-memory temporary storage (`temp_store = MEMORY`) on every connection, and write-ahead logging (`journal_mode = WAL`), set once after the upgrade and kept in the database file, so readers do not wait for the writer.

### Writing rules

| Rule | Reason |
|---|---|
| ids generated by the application with `Guid.CreateVersion7()` | no identity/sequence differences; time-ordered |
| timestamps supplied by `TimeProvider`, always UTC | no database clock functions; testable |
| enums stored as strings | portable and readable |
| JSON columns are never filtered, joined or sorted on in SQL | queried values get their own columns; the one JSON function is noted below |
| parameters written as `@name` | SQLite and SQL Server accept it; the Oracle dialect rewrites to `:name` |
| no `AS` on table aliases | Oracle rejects it |
| unquoted snake_case identifiers, max 30 characters | Oracle upper-cases and limits length; Dapper `MatchNamesWithUnderscores` maps to PascalCase |
| avoid reserved words (`CASE`, `GROUP`, `LEVEL`, `SIZE`, `USER`, `COMMENT`, `DATE`, `NUMBER`) | e.g. table `aml_case`, column `evidence_group` |
| never use `''` to mean missing | Oracle stores `''` as NULL; use `valueState` |
| idempotent writes: plain `INSERT`, treat unique violation as "already exists" | avoids `MERGE` / `ON CONFLICT` differences |
| one repository write call is one atomic unit; repositories run it through `SqliteDatabase.WriteAsync` ([group commit](#group-commit)) | the units below commit whole or not at all on every provider |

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
| `ListStore.CaptureAsync` | a new Profile version and the `REANALYZE_CASE` jobs it causes (transactional outbox) | `Extraction.GetLatestProfile`, `Extraction.InsertProfile`, `Batch.Enqueue` |
| `JobStore.EnqueueAsync` (list) | every item of one `POST /api/batches`; an item whose idempotency key is already queued is skipped | `Batch.Enqueue` |
| `PageStore.QueueAsync` | the `FETCH_PAGE` job and the page marked `PENDING` under it (transactional outbox); when the job's key is already queued nothing changes and the stored page is returned | `Batch.Enqueue`, `Extraction.QueuePage` or `Extraction.InsertPage`, `Extraction.GetPage` |
| `PageStore.SaveAsync` | a fetch outcome, only while the page is queued under that job (`job_id`), so a late earlier job never overwrites a newer fetch | `Extraction.SavePage` |
| `SearchStore.QueueAsync` | the `SEARCH_WEB` job and the search run `QUEUED` under it (transactional outbox) | `Batch.Enqueue`, `Case.InsertSearch` |
| `JobStore.ClaimAsync` | the claim of every job taken in one round | `Batch.ListClaimable`, `Batch.Claim`, `Batch.GetClaimed` |

In the outbox, a job whose idempotency key is already in the job table is skipped (unique violation on that statement only); the version and the other jobs still commit.

Other statements used by these flows: `Case.GetAnalysis`, `Case.GetLineage` and `Case.GetQuality` read one revision back; `Case.LatestInput` and `Case.LatestInputs` read the latest stored input of one Case or of every Case; `Extraction.ProfileContentVersions` gives a revision's lineage, in one query over all the Case's Profiles, the latest list version holding each content (hashes and versions, no source text); `Extraction.ListVersion` counts `list_profile` rows, which, because the table is append-only, changes with every capture and keys the cached retrieval index; `Extraction.GetPage` reads one page; `Case.GetSearch` reads one search run and `Case.SaveSearch` writes its next state (its job, before each write, renews its lease). A job that writes no Case (`FETCH_PAGE`, or a `SEARCH_WEB` that pinned no page) completes with null `case_id` or `analysis_revision`.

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
  <module name="Batch">
    <statement id="Batch.Claim" kind="Update">
      <description>Optimistic claim.</description>
      <sql><![CDATA[ UPDATE job ... ]]></sql>
    </statement>
  </module>
</sqlCatalog>
```

Schema rules (`Sql.xsd`):

- modules: `System`, `Case`, `Batch`, `Extraction` (the modules that store data); each at most once;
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
