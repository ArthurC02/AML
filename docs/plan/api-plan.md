# API plan

How both APIs are to change before launch, from who calls them, where each half runs, and what they must withstand. **Proposed by Claude and adopted by the user (2026-12-28: 「全部採用」); what is built says so in its [slice](#order-of-work).** What is in force: the bank's [REST resources](../feature/pipeline-api-and-batch.md#rest-resources), the [platform contract](../feature/platform-contract.md) and the [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary). Neither API is deployed, so nothing has to stay compatible yet.

## Who calls, and what each needs

| # | Scenario | Side | Needs |
|---|---|---|---|
| 1 | The AML system opens a Case when a list or a customer changes, or for periodic tracking; about 520 a day, spread out | bank | a quick receipt, safe to send again |
| 2 | The AML system learns which Cases are finished | bank | one question for all, not one a Case |
| 3 | A reviewer opens a Case and downloads the workbook | bank | to know whether it is final, and what was not checked |
| 4 | An operator repairs a Case that stopped | bank | one action by Case id |
| 5 | An auditor asks why | bank | the revisions as they were |
| 6 | The bank host reads a Case's news, by the hundred at worst | bank to cloud | partial results kept; no text sent twice |
| 7 | The bank host looks up judgments and searches the web for a pair still in REVIEW | bank to cloud | the two name-carrying exits and no third; a paid query not repeated |
| 8 | The cloud collects judgments at night | cloud | nothing of the bank |
| 9 | Another system of the bank, later an Agent, reads public data | to cloud | its own identity and rights; what it used is known |
| 10 | The cloud, a provider or its quota is away | both | the Case still ends, and says what is missing |

## What stood in the way

As found on 2026-12-28; A to D are mended by slices 1 and 2, F by slice 3, E by slice 4, G by slice 5.

| | Finding | Hurts |
|---|---|---|
| A | `createCase` analyses before it answers: with a platform that hangs, up to three timeouts of 100 s. Its answer is not final either, since the workflow goes on after it | 1 |
| B | No field says "finished". A caller must combine `step`, `documentPinning`, `judgmentLookup` and `webSearch`, and poll each Case. The report does not say that a newer revision is unfinished | 2, 3 |
| C | A web search that cannot be made is tried three times within about a minute, then dead-lettered, and the Case stays at `SEARCH_WEB`. A provider's `429` counts as such, so once a daily quota is spent, every later Case of the day that needs a search stops until somebody asks again | 4, 10 |
| D | A rerun is by batch id, and each workflow job has a batch of its own | 4 |
| E | `readText` is one answer for all news of a Case: one failure loses all of it, and it is read and paid for again. A page the platform holds goes down to the bank and back up as text, once for each person asked about | 6, 10 |
| F | A changed answer is announced twice, by the path (`/v1`) and by `schemaVersion`, and the bank refuses any other `schemaVersion` as "unavailable". A platform released first would so cut the bank off until the bank releases too | 6, 7 |
| G | No caller is told apart, for rights or for what it used | 9 |

## The bank's API

One way in, one state, one repair. From 27 operations to 19.

| Change | Operation | Why |
|---|---|---|
| **Changed** | `POST /cases` always answers `202` with the Case id, after checking the files, which needs no network. A repeat answers the same Case. The analysis is a job | A |
| **Changed** | `GET /cases/{id}` and the report carry `progress`: `RUNNING` or `FINISHED`, the `step`, since when, and `notChecked[]` (which source was not asked, and why). A report of a running Case says on 案件總覽 that it is not final | B |
| **New** | `GET /cases/changes?after=<cursor>`: the Cases that finished since, oldest first; ids, result and revision, no name. The caller keeps the cursor | B |
| **New** | `POST /cases/{id}/resume`: goes on with whatever is not checked. It replaces the batch rerun and the two requests for a lookup and a search | C, D |
| **Removed** | `submitBatch`, `getBatchStatus`, `rerunBatch` | with a queued create, a batch is many creates. The job table, its retries and idempotency stay |
| **Removed** | `submitDocuments`, `getStoredDocument`, and the field `documentIds` | `pageUrls` does the same in one step and waits for nobody |
| **Removed** | `searchWeb`, `lookUpJudgments` as requests; `getSearch` and `getLookup` stay, for the audit | the workflow makes them, `resume` repeats them |
| **Kept** | re-analysis with new files (queued as the create is, and taking `pageUrls`, since `documentIds` went), alert, revisions, report, find, Profiles, codes, schemas | unchanged |
| **Removed** | `listProfileMerges`, `listCaseCandidates`, `listProfileVersions` | nobody needs them (user, 2026-12-30). A revision holds what the list search found (`result.retrieved`), and a Profile is read at a version by `getProfile` |

**A Case always finishes.** A source that cannot be asked is tried again with growing pauses up to a bound (proposed: 4 hours, a spent daily quota included), then written as not checked, as an unreachable judgment lookup already is, and the Case goes on to `FINISHED`. `resume` can ask later. A failed first analysis finishes too, with its reason.

**No callback to the AML system.** The change feed gives the same with nothing to deliver, sign or repeat, and works after an outage of either side.

## The platform's API

The six operations stay: judgments, news and Grounding Search are the three capabilities, and reading text and the page reads serve them. What changes is how they fail and who may ask.

| Change | What | Why |
|---|---|---|
| **`readText` by page** | an item names a page the platform holds by `documentId` instead of sending its text back; attached text without a page is sent as today. When the platform no longer holds the page, the bank sends the text it pinned | E |
| **`readText` as a stream** | one line an item, in the form `readUrls` already streams, and at most 100 items or 10 MB a request. What arrived is kept, only the rest is asked again | E |
| **One version mechanism** | the path alone. Within `/v1` only additions; a breaking change is `/v2`, served beside `/v1` until the last caller has moved. `schemaVersion` goes | F |
| **`429` with `Retry-After`** | for the provider's quota. The bank waits as told and spends no attempt | C |
| **Caller, rights, usage** | the caller from its token, never a field; rights by operation; who used what, down to each fetch. The quota and the turns by caller proposed here at first were ruled out ([decided](#decided)) | G |

Rights to start with:

| Caller | `readUrls`, `getDocument(s)` | `readText` | `lookupPersons`, `searchWeb` |
|---|---|---|---|
| the bank host | yes | yes | yes |
| another system of the bank | yes | when asked for | only by a decision of its own, since they carry a person's name |
| an Agent | yes, without a page's text | no | the same |

**What does not change, on purpose.**

- `searchWeb` gets no idempotency key. To answer a repeat, the platform would have to keep what a query with a customer's name returned. A lost answer costs a query again.
- The platform never calls the bank, and gets no Case id and no trace context.
- The bank checks every answer before using it.

**Effect on the personal data boundary.** `readText` by page sends less than before, and a page id beside a Case's request, which the user allowed; the rule is in [the boundary](../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case).

## Non-functional requirements

Numbers marked *target* are adopted to start with and are to be corrected by measurement; the others are measured or documented where linked.

| Quality | Requirement | How it is met | Checked by |
|---|---|---|---|
| Response | receipt of a Case under 1 s, reading a Case under 0.5 s, a report under 2 s, at the 95th percentile (*target*) | nothing on the bank's API waits for the cloud | a load run on synthetic Cases |
| Time to finish | 15 minutes at the 95th percentile with the cloud up (*target*); 4 hours a source at the most | the workflow and its bound | synthetic Cases, the cloud switched off half way |
| Load | 520 Cases a day; a peak of 60 an hour (*assumed*) | the job table; bounded workers | the same load run |
| Provider quota | 520 Cases × 4 queries are 2,080 calls, over the 1,500 a day [documented as the default](open-questions.md#external-sources) if every Case were searched | search only for pairs in REVIEW; a spent quota waits, it does not fail | counting queries a day; the share of Cases searched is not measured |
| Availability | the cloud away stops no Case; the bank host away loses none | bounded waiting; the job table | the outage run above |
| Consistency | sent twice, stored once | one Case per trigger and subject; append-only revisions | existing tests, moved to the new create |
| Privacy | two name-carrying exits, no third; nothing personal in a URL or a log | unchanged | `PersonalDataBoundaryTests` |
| Security | every caller known by a token of the bank's Entra ID; the platform by service account | waits for the bank's tenant; until then a closed network only | — |
| Evolution | either side can be released first | additions only within a version; the older version served beside | the bank's client of the last release run against the new platform |
| Observability | each Case's state and age, each source's failures, the quota left | `progress` and the metrics there are; an alert on a Case running past its bound | alert rules |
| Cost | what a Case cost can be told; no text read twice for one failure | streamed readings; [usage lines](../feature/platform-contract.md#usage-lines) by caller | the usage table |

## Order of work

Each slice stands alone and can be merged alone.

| # | Slice | Side | Before launch |
|---|---|---|---|
| 1 | **Built**: a Case always finishes, a failed first analysis too; `progress` and `notChecked`; the report says when it is not final ([in force](../feature/pipeline-api-and-batch.md#the-cases-workflow)) | bank | yes |
| 2 | **Built**: the create and the re-analysis queued ([in force](../feature/pipeline-api-and-batch.md#rest-resources)); [the change feed](../feature/pipeline-api-and-batch.md#the-change-feed); [`resume`](../feature/pipeline-api-and-batch.md#resume); batches, documents and the two requests removed, 22 operations left | bank | yes |
| 3 | **Built**: [one version mechanism](../feature/platform-contract.md#limits-identity-and-versions); [`429` with `Retry-After`](../feature/platform-contract.md#a-spent-quota) for the provider's quota | both | yes |
| 4 | **Built**: [`readText`](../feature/platform-contract.md#readtext) by page and as a stream | both | yes |
| 5 | **Built**: [callers and their rights](../feature/platform-contract.md#callers), [usage lines](../feature/platform-contract.md#usage-lines) down to the fetch, [an Agent as a caller](../feature/platform-contract.md#an-agent-as-a-caller) | cloud | before a second caller |

Slice 1 comes first because it mends what stops Cases today and needs no decision on the shape of the API.

## Decided

By the user, 2026-12-28 (「全部採用」):

1. The create is queued, and the batch operations go. "Batch execution" is in the PoC's [scope](../feature/system-overview.md#included): the ability stays, its own endpoints do not.
2. A page id may be sent in `readText`.
3. The targets above, and 4 hours as the most a Case waits for one source.

By the user, 2026-12-29: no precedence between callers and no quota a caller ([the ruling](../decisions.md#business-api-data-and-case-report)). So turns by caller, interactive work ahead of bulk, and a caller's daily number are no requirements any more.
