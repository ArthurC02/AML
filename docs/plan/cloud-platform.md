# The Platform on GCP

How the public-data platform (`src/Aml.Platform`) runs in the three layers of the user's GCP picture (2026-12-24), which is the target and is not changed here: collection and search, extraction and evidence, the bank's API, over a shared governance layer. What the platform answers is [the platform contract](../feature/platform-contract.md). Nothing here is applied to a cloud account: that needs the user's project and word.

## Services

One image, three Cloud Run services; `Platform:Role` says which one a process is. Unset, a process is all three in one with its SQLite file, as `deploy/compose.yaml` runs it. What each role composes and maps is its file in `src/Aml.Platform/Roles/`, chosen once at the start (`PlatformRole`); an operation it does not map is `404`, or `405` on a path another of its operations has. How they run: [three services](../feature/platform-contract.md#three-services).

| Role | Service in the picture | Serves | Holds rights to |
|---|---|---|---|
| `evidence-api` | Public Evidence API | every operation of the contract, from the bank only. Reads pages itself, waits for them and streams them; for `readUrls` and `searchWeb` it first asks `search` to submit the URLs or to run the search, and answers its head line ([what it asks](../feature/platform-contract.md#three-services)) | read the bucket, read the fact store, invoke `search`, read the language model's key |
| `search` | Search Orchestration | for `evidence-api` alone, `POST /internal/searches`: the search on Vertex AI, its results judged by the allowlist and their pages submitted, and `POST /internal/documents`: URLs submitted; to submit is to write the page `PENDING` and create its task; the sweep, `POST /internal/sweep`; the [collection](#collection) of court judgments, `POST /internal/collection` | write page objects and the collection's progress, create tasks, read the judgment source's account, call Vertex AI |
| `acquisition` | Data Acquisition | the task's endpoint, `POST /internal/tasks/document`, for a web page and a court judgment: fetch, main text, the readings of the rules and the news models, for a web page the page assessment, then the facts; a withdrawn judgment's removal | write the bucket, write the fact store, read the judgment source's account, read the language model's key |

## State

| State | Where | Why there |
|---|---|---|
| A page: its status, the job it is under, kept or transient, its text and reading | Cloud Storage, one object a page, `documents/<documentId>.json`, changed only under its generation (`ifGenerationMatch`) | the page's status changes and must be read back at once; an object is strongly consistent, a BigQuery row is neither cheap to change nor quick to read |
| A page's work not finished | its marker, an empty object `pending/<documentId>`; the marker's generation is the work, and names its task | one listing shows every piece of work left, and is enough to make its task again |
| When a transient page is due to go | an empty object `transient/<latest request>-<documentId>`, written before the page; and the page object's `customTime`, its latest request | the bound is one listing of the names up to the bound, whatever the number of pages; the bucket's lifecycle rule is its backstop |
| When a site may next be asked | Cloud Storage, one object a site, `sites/<SHA-256 of its host and port>`, changed only under its generation; its `customTime` the last turn's, so the bucket's lifecycle rule deletes it two days later | [the turns](../feature/external-sources.md#among-instances) of every instance that fetches |
| How far the collection of court judgments has come | Cloud Storage, one object, `judgments/progress.json`, changed only under its generation | [the collection](#collection) goes on from it, and a lookup tells it |
| Facts of kept pages | BigQuery, where only a removal deletes ([the fact store](../feature/platform-contract.md#the-fact-store-bigquery)) | queried by person and name |
| A fetch to run | a Cloud Tasks task | retried, rate-limited and delivered with no process waiting |

A transient page (flow C) never reaches BigQuery. Its object goes by the [transient bound](../feature/platform-contract.md#transient-bound), which runs with each sweep: one list request (nothing is listed or read inside the bound), and for each page past it one read and two deletes. Should its `transient/` object be gone before it (a submit that stood still for the whole bound, wrote the page and stopped before it marked its work again), the bucket's lifecycle rule deletes the object by its `customTime`. Every write is a whole object, so a page made kept, written without `customTime`, has none.

**A page's object** holds the page, whether it is transient, its job and batch, `factsAt`, the [event scores](../feature/platform-contract.md#readtext) of its reading, and the generation of its latest work's marker (`marker`). A save is refused when the page is under another job, or was requested anew since the page was read (its request time): a fetch begun before a page was removed is not stored for the same day's next request. The SQLite store checks the job alone, so it has that window. A change refused because another landed first is made again on the page as it then stands, five times at most (`CloudDocumentStore.Tries`). A refused write is first read back: a request whose answer was lost is sent again and refused by its own first landing, and the same bytes there are that write. Many pages are read and written 16 at a time.

**The marker is the work.** New work (a page requested, a page requested anew, a page made kept after it was read) writes a new marker, then the page naming it, then its task; making a page kept while it is `PENDING` is no new work. One law holds in whatever order a submit, the sweep, tasks and the bound meet (`CloudDocumentOrderTests` runs every pair of them at every two places of a submit, a task's run and a sweep; [a model](poc-delivery-plan.md#model-of-the-page-store) checks it between any two requests): **a page with a step left always has a marker listed.** It rests on when a marker may go:

- only once its work was claimed, that is the page names it, and the page has no step left or is gone since (removed at its bound, so nothing can still write it for this marker), and only at its own generation, so a newer marker stays. A task whose marker the page does not name first makes the page name it, under the page's generation; that refuses the write of whoever wrote the marker, should it still come, which then marks its work anew. A marker written over by a newer one is no longer there, and its task does nothing;
- with no page there is no generation to refuse that write by. The task answers `DOCUMENT_NOT_WRITTEN` and is tried again, and the marker stays a week (`CloudDocumentStore.AbandonedAfter`), longer than any process that could still write the page lives.

**The task's work, in an order whose every prefix is harmless**, each step skipped when already done, so a repeated delivery changes nothing: fetch and read; save the page under its generation; if the page is kept, append its facts and mark the page `factsAt`; delete the marker. A transient page made kept after it was read has only the facts left. The task's body is the page id and the marker's generation; it says nothing of what to do, which the page shows. The work is `DocumentWork` (`Services/PublicTextReading/Documents/`), which asks the store through `IDocumentTasks`; it makes no task and needs no queue.

**A task's name** is the page id and the marker's generation, so the same work never has two tasks. **The sweep** (`DocumentSweeper`), called by Cloud Scheduler every five minutes, lists the markers and creates the task of each older than the grace again, reading no page: one request a marker, which the name refuses where the task exists. Only for a marker older than a day does it read the page: one still `PENDING` is stored `FAILED` with `LEASE_EXPIRED`, the code of a job whose worker stopped; facts still due get their task again; a page with nothing left has its marker deleted. An object under `pending/`, or under `transient/` past the bound, whose name ends in no page id is left alone and counted (`skipped`). **Cloud Tasks keeps a name taken for up to 24 hours after its task ended**, so work whose task spent its attempts gets another only then: facts that kept failing are written up to a day late.

**The grace** (`IDocumentTasks.StrandedAfter`, 5 minutes) is above the longest a submit takes from its marker's landing to its page's: up to 30 s for the marker's answer, then three sendings of the page of 30 s each, each waiting up to 30 s for a token, and 1.2 s between them: 30 + 3 × 60 + 1.2 = 211.2 s. A process that stands still longer meets a task that ran on no page and may have spent its attempts. When it goes on it writes the page, sees that the grace has passed, and marks the work anew under a new name, so the page is read the same day; if it stops before that, the marker it wrote is still listed, and the sweep stores the page `FAILED` once the marker is a day old. Only a process that went on after more than a week, and then stopped between those two writes, would leave a page unlisted.

**The last attempt** (the task's retry count at the queue's limit) stores the page `FAILED` with the code of [received URL](../feature/external-sources.md#received-url-source-2), as a dead-lettered job does. An attempt ends at `Batch:Timeout` (`TIMEOUT`), at least 30 seconds before the 10 minutes the queue waits for it. Facts that fail never fail their page: it stays `READ` with its marker. The endpoint (`DocumentWorkEndpoints`) answers the queue by the status alone: `503` for an attempt to be made again, `200` for work done or given up, and `200` with a warning for a body that is no order, which would only come again. An attempt cut off because the instance stops answers `503`: the queue counts it, unlike the job table, and the next one goes on from the step the last one ended.

- A request to a Google API is sent again after a transport failure, 408, 429 or 5xx, so a write that did land can be sent twice: every write made through `GoogleApi` must be one whose repeat is harmless or refused.
- A transient page past its bound is deleted before its `transient/` object, so that a stop between the two leaves only the empty marker, and an object of an earlier request of the page is left to its own turn.

## Collection

How [court judgments](../feature/external-sources.md#court-judgments-source-1) are collected on GCP. Built and defined, never run: there is no account.

| Part | How |
|---|---|
| Schedule | `POST /internal/collection` on `search` at a quarter past each hour from 00:15 to 06:15 in Taipei. The first call of a night submits the day's changes, the later ones go on where one stopped and see what has been read since; the last, with the source closed, does only that, so a night's judgments count as covered the same morning |
| Limit | a run ends after 4 minutes (`JudgmentCollector.Budget`), a part being submitted when it passes included; the scheduler waits 5 |
| How far it came | one object, `judgments/progress.json`: the scope, the days covered, within a day the last id submitted, the days and ids submitted that are not read yet, the days asked for and not listed, and by day how many ids could not be parsed; changed only under its generation, so of two runs at once one stops. `evidence-api` reads its coverage for a lookup |
| Work of one judgment | a page object with its marker `pending/judgment-<id>` and a task in the second queue, `aml-judgments`, by the same [law of the marker](#state). Its steps are a page's; withdrawn, they are: remove the facts, delete the object, delete the marker |
| Second queue | the source is closed 18 hours a day, so a task spends most attempts at a closed source (`429`, nothing sent) and gets 100 of them, 5 minutes to an hour apart: about four days (`DocumentWork.JudgmentAttempts`, the queue's `max_attempts`). In the pages' queue they would fill the backlog alert and stand before a page someone waits for. A closed source never fails a judgment: the sweep makes its task again for a week. What becomes of one given up, and when a day is covered: [court judgments](../feature/external-sources.md#court-judgments-source-1) |
| Rights | `search` and `acquisition` read the two secrets; no other account does |

A judgment is due when it is new, `FAILED`, or was fetched before the end of the day its change is listed for; one fetched since already has the change.

**What it can hold** (measured 2026-12-24 outside the repository on invented rows, three a document, network left out; estimates are marked):

| Rows of `name_key` | Read and built | Peak memory |
|---|---|---|
| 1,000,000 | 2.4 s | 0.32 GB |
| 3,000,000 | 6.0 s | 0.67 GB |
| 10,000,000 | 16.8 s | 1.81 GB |
| 30,000,000 | 50.7 s | 4.26 GB |

- **The index in memory holds for criminal judgments.** About 241,000 criminal cases are closed a year (three levels, 2024, from the courts' published summaries); at 0.66 full names a document, as in the project's own labelled texts, that is an estimated 160,000 to 500,000 rows a year. All kinds together: an estimated 600,000 to 1,900,000.
- **At about 2,000,000 rows it gives way to a keyed store.** With the network's estimated 5 to 15 s a million rows, the 60 s a lookup may wait are near at 2,500,000; the service's 1 GiB is passed only at 5,000,000 to 6,000,000. The candidate is Firestore keyed by an HMAC of the name key, its secret in Secret Manager, so no name is stored or sent as such. Not decided, not built; how its writes would stay whole with the fact store's transaction is open. The network's time decides the number and is to be measured first in a real project.
- **Reading keeps up.** An estimated 660 criminal judgments a day (2,600 of all kinds), against about 16,900 a day one after another at the times recorded for the models (5.1 s a document: an estimate from recorded times, not a run). A night's six hours are the narrower bound. A judgment asks no language model ([why](../decisions.md#sources-and-list-types)), so the collection costs none of its calls.
- A judgment's task at a closed source is answered `429` and not `503`, because the alert on 5xx answers would take the source's closed hours for a failure of the service.

## Packages of work

All of it is built or written, and none has run in a real project.

| Package | Where |
|---|---|
| Google identity without keys ([identity of the caller](../feature/platform-contract.md#operating-it)); Gemini through [Vertex AI](../feature/external-sources.md#on-vertex-ai) | `Infra/GoogleCloud` |
| pages in Cloud Storage and their tasks in Cloud Tasks, behind `IDocumentStore`, with the task's work and the sweep | `CloudDocumentStore`, `DocumentWork`, `DocumentSweeper` |
| the facts of a kept page as BigQuery rows, behind `IFactStore` ([how a reading is written](../feature/platform-contract.md#how-a-reading-is-written)) | `AddFactStore` |
| the [infrastructure definitions](../feature/system-overview.md#infrastructure-definitions) of the whole picture | `deploy/cloud` |
| the three roles composed; the task and sweep endpoints; health without a database | `Aml.Platform/Roles` |
| `lookupPersons`: `name_key` written with a reading, and looked up in memory ([below](#choices)); not yet run together with the bank's [judgment lookup](../feature/external-sources.md#the-judgment-lookup-of-a-case) | `AddPersonLookup`, `MapLookups` |
| the [collection](#collection) of court judgments | `JudgmentCollector`, `JudgmentApi`, `JudgmentProgressObject` |
| a site's delay kept [among the instances](../feature/external-sources.md#among-instances) that fetch | `ISiteTurns`, `BucketSiteTurns` |
| the stage classifier and news models from a bucket mounted read-only ([below](#choices)); `models_version` unset by default, and then the rules and the language model alone read | `deploy/cloud/extraction.tf` |

## Rehearsed offline

On 2026-12-24 the whole deployment was rehearsed with no account: real tools and real images against stand-ins for Google. It shows what the tools and our code do; what Google does is only as good as the stand-in.

- **Apply, apply again, interrupt, destroy**, against a fake of Google's API that checks each request against Google's published schema: all 116 resources in one apply when nothing fails. The provider does not retry a right that is not in force yet; applying again converges. A killed apply left 15 resources outside the state, an interrupted one none.
- **The images and the three services**, over emulators of Cloud Storage and BigQuery and a stand-in for Cloud Tasks and the identity services: address to read page to lookup works, also with two instances of each service, a restart in the middle and BigQuery away for 14 s, with nothing written twice; the SQL runs. Ready 1 to 2 s after the start.
- **Rights**: each Google call the code makes against Google's lists of roles, none missing.
- **The bank's side**, on a local Kubernetes with Calico: one apply, ready in about 20 s; the network policy refuses everything it does not name, each refusal checked against the same connection without the policy.

Not shown by any of it: Google's own decisions on rights, keys and quota, the VPN, Cloud Tasks' real timing, and that BigQuery undoes a transaction that fails half way (the emulator does not).

## Choices

**A lookup never becomes a query.** It carries a customer's name forms, and BigQuery keeps a job's configuration, its query parameters included, in the job history. So `evidence-api` loads the whole `name_key` table, public names only, into memory by reading the table's rows, anew when a lookup finds them over five minutes old, and looks the name up there; the persons are read and judged on the page objects it finds. The table's size is the ceiling, at [the bytes and the wait measured](../feature/platform-contract.md#operations): past what a lookup can wait for, a serving store that keeps no query history takes its place.

**The model files are mounted from a bucket, not baked into an image.** Both ways read the files in full when an instance starts, so neither saves that time; which is quicker is not measured, nor are the files' sizes recorded in [model training](model-training.md). The bucket wins on the rest:

| | Bucket, mounted read-only | Derived image |
|---|---|---|
| Start | Cloud Run mounts it before the container starts and fails the start if that takes over 30 s; the files then come over Google's network | the image's size does not slow the start (Cloud Run streams it); the files still have to be read |
| Memory | the mount's small caches, and the loaded models | the loaded models |
| Rights | the two services that read text, read-only, and no other | whoever may pull the image; `search` runs the same image, or there are two to keep |
| Version | the folder's name, in the setting and in the plan; nothing but the operator's care stops a folder being changed, though a reading names its news models' hashes | the image's digest, which cannot change; each new model or release is another build |

The loaded models do not fit the 1 GiB the services have without them: 4 GiB and two processors are set with them, and up to 240 s to start, all placeholders to be measured.

No Google client library is added: each call is one REST request over `HttpClient`, as the Gemini adapter's is. All of it is tested against a fake of the API at the HTTP boundary; **only a run in a real project proves it**, and that has not happened.

## Settings

Under `GoogleCloud:`. `Bucket` and `Platform:Role` are set together or not at all; unset is the SQLite file. A setting a role needs and lacks, and an unknown role, stop the start by the name of the setting.

| Setting | Means |
|---|---|
| `Project`, `Location` | the project id and region |
| `Bucket` | the bucket of the page objects |
| `Dataset` | the BigQuery dataset |
| `Tasks:Queue`, `Tasks:JudgmentQueue`, `Tasks:Url`, `Tasks:ServiceAccount`, `Tasks:MaxAttempts` | the pages' queue's name, the judgments' queue's, the `acquisition` service's root URL (also the audience of the tasks' token; the code appends `/internal/tasks/document`), the identity its tasks carry, the pages' queue's attempts. The first four are needed together by `search`, with `Project` and `Location`; the last by `acquisition`; `evidence-api` has none |
| `Federation:Audience`, `Federation:TokenFile`, `Federation:ServiceAccount` | the bank host only: the workload identity provider, the cluster's projected token, the identity it becomes |

Beside them: `Platform:Role`; `Platform:SearchUrl`, where `evidence-api` finds `search`, and `Platform:Audience`, the audience of the identity token it (or the bank host) sends, both required there; `Platform:TimeoutSeconds`, how long `evidence-api` waits for `search`, required there; on `search`, `Search:Provider`, required, `vertex` with `Search:Vertex:Model` and `Search:Vertex:Location`, project from `GoogleCloud:Project`, and `Search:AllowedHosts:<n>`, at least one required; on `evidence-api` and `acquisition`, `StageModels:LlmUrl`, the Gemini API, with `StageModels:LlmModel`, both required, and `StageModels:LlmApiKey` from its secret ([why](../feature/pipeline-api-and-batch.md#platform-settings)); on `search` and `acquisition`, `Judgments:User` with `Judgments:Password`, and on `search` `Judgments:Kinds:<n>` and `Judgments:Courts:<n>` ([what they mean](../feature/external-sources.md#court-judgments-source-1)).

### Callers

`Callers:<name>:` on `evidence-api`, for each caller; what they do: [callers](../feature/platform-contract.md#callers). `<name>` is 1 to 20 small letters and stands in the [usage lines](../feature/platform-contract.md#usage-lines), so it is a system's name, never a person's. A setting misspelt, an unknown operation and an account given to two callers stop the start by the setting's name. In `deploy/cloud` the bank host's entry is built in (`bank`: every operation, with texts); the others are the variable `other_callers`, which also lets their accounts invoke the service. How another system reaches the load balancer's address is not defined.

| Setting | Means |
|---|---|
| `Account` | the service account its token names; one of its own for each caller |
| `Operations:<n>` | the operations it may call, by their names in the contract, at least one |
| `PageText` | `true`: it may ask for the documents' texts (`includeText`) |

### Usage

A log sink (`deploy/cloud/callers.tf`) copies the [usage lines](../feature/platform-contract.md#usage-lines) of `evidence-api` and `acquisition`, and nothing else, to the BigQuery dataset `aml_usage`, a partition a day; `usage_retention_days` says how long, unset for ever. `search`'s lines repeat `evidence-api`'s and are left out. The services write their log as JSON (`Logging:Console:FormatterName`), so that Cloud Logging has each field apart: the category in `jsonPayload.Category`, the line's fields in `jsonPayload.State`. The sink takes every line with units, 0 for a caller refused at the door, so who was refused is in the table too.

Only the first deployment shows that Cloud Logging reads the line so, what Google names the table and its columns (`run_googleapis_com_stdout` is expected), and that the sink's account may write to a dataset with the project's own key. A log line can be lost or come twice, so the table is for sharing out cost, not an audit record.

## Open, the user's or the architect's

- **How long kept pages and facts are held.** Until set, nothing expires them.
- **Where Vertex AI processes a query**, which holds a customer's name: Google's pages do not promise that a regional endpoint keeps the processing in its region, only that the multi-regions `us` and `eu` keep it in theirs ([on Vertex AI](../feature/external-sources.md#on-vertex-ai)), and which Gemini models `asia-east1` serves was not established.
- **Who holds the judgment source's account**, and which kinds and courts are collected: criminal judgments of every court until set otherwise. Without the account nothing is collected.
- **The Gemini API's rate limit** for `llm_model`, and its price: at 520 Cases a day with 12 short articles each and three calls an article, about 320 USD a month for Gemini 3.5 Flash-Lite, from the token counts of invented short texts. Real articles are longer.

## Integration checks

- **Local split (`deploy/compose.yaml`):** `powershell -File harness/verify-split.ps1 -Compose` runs under its own compose project name (removing its containers, volumes and images on exit) and checks bank `/health`, internal platform `/health`, `POST /v1/documents` NDJSON `"end":true`, a Case with attached news read by the platform, and a degraded run with `platform` stopped confirming `NotRead` (`PENDING` / `WAIT_OVER`) on the Case's news digest.
- **Cloud smoke (`deploy/cloud/smoke.sh`):** checks `/health`, WIF bearer auth, unauthenticated refusal, NDJSON `"end":true` through the internal load balancer, `readUrls` / `getDocuments` / `lookupPersons` / `readText`, alert policies, audit logs, and private `*.run.app` refusal (`sh deploy/cloud/tests/scripts.sh smoke` offline).
