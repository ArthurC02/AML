# Operating the Platform

The settings of both sides, who may call, how a failure is told, and what is logged of a request.
Code: `Hosting/Host/PlatformClientConfiguration` and `RequestLineLogging`, `Platform/Roles/`, `Platform/Host/Callers`, `Infra/Platform/PlatformCall`, `Infra/GoogleCloud`.
The operations themselves: [contract](contract.md). The three services: [on GCP](on-gcp.md). Unfinished work and the sweep: [page store](page-store.md). Applying it: [deploy](../../../deploy/README.md).

## Platform settings

**The bank host.**

- **`Platform:Url` unset** (the default) is the one-application mode: the bank host runs the stage readers and the news model itself, and receives, fetches, reads and keeps pages itself.
- **`Platform:Url` set** makes stage readings, digests, pages, searches and judgment lookups calls to it. The bank host then composes no fetcher, page service, model or search provider, and reads no `StageModels:*`, `NewsModels:*`, `Search:Provider` or `Search:Gemini:*` setting.
- A `Search:AllowedHosts` beside `Platform:Url` stops the start: the list is the platform's, and one kept on the bank host would seem to be in force.
- A Case's URLs cost its analysis one `readUrls` and one `getDocuments` request each 500, with no wait; while the platform is unavailable the pages stay `PENDING` for the Case's `PIN_CASE_DOCUMENTS` job.
- **`Platform:TimeoutSeconds`** is one overall timeout for each call, by default five sixths of `Batch:Timeout`, and at most `Batch:Timeout`.
  - It must be above the platform's `Search:TimeoutSeconds` plus the 10 s for submitting the kept pages, so that a provider timing out is answered `503`, and a paid answer is given, before the client gives up.
  - The rest of `Batch:Timeout` lets a job's last attempt write its revision after a platform that hangs. A call that starts too late in the job for that is cut off by the job's own deadline (`TIMEOUT`).
  - It should not be below the platform's `StageModels:LlmBudgetSeconds`, or a slow language model becomes an unavailable platform instead of a missing answer.

**The platform as one process** reads the same `StageModels:*`, `NewsModels:Directory`, `Batch:*` and `Api:MaxRequestBytes` settings, and `Database:ConnectionString` for its own SQLite file.

- The two hosts must not share one database file: each host's worker dead-letters the job types it does not run.
- A body above `Api:MaxRequestBytes` is `413`, which the bank takes as a request refused: the job is dead-lettered at once. Set the platform's limit at least as high as the bank host's, so that the largest single item passes.

**One of the three services** (`Platform:Role`) reads no `Database:ConnectionString`, and of `Batch:*` uses only `Batch:Timeout`. `deploy/cloud/*.tf` sets each value; the classes `CloudDocumentSettings`, `FactStoreSettings` and `FederationSettings` say what each must look like.

| Setting | Needed by |
|---|---|
| `GoogleCloud:Bucket` | every role; a bucket without a role stops the start too |
| `GoogleCloud:Project` | every role |
| `GoogleCloud:Location` | `search`; and with `Dataset` the two roles that read or write facts |
| `GoogleCloud:Dataset`, `StageModels:LlmUrl`, `LlmModel`, `LlmApiKey` | `evidence-api`, `acquisition` |
| `GoogleCloud:Tasks:Queue`, `JudgmentQueue`, `Url`, `ServiceAccount` | `search`, all four together; `Url` is `acquisition`'s root, also the audience of the tasks' token |
| `GoogleCloud:Tasks:MaxAttempts` | `acquisition`; equal to the pages' queue's own number |
| `Platform:SearchUrl`, `Platform:Audience`, `Platform:TimeoutSeconds`, `Callers` | `evidence-api`, none with a default |
| `Search:Provider`, `Search:Vertex:Model` and `Location`, `Search:AllowedHosts` | `search` |
| `Judgments:User` with `Judgments:Password` | `search` and `acquisition`, optional; one without the other stops the start |
| `Judgments:Kinds`, `Judgments:Courts` | `search`, optional |
| `GoogleCloud:Federation:*` | the bank host only |

- Two that the one process may leave out stop a role's start: `Search:Provider`, since `search` would otherwise answer `501` for ever, and `StageModels:LlmUrl`, without which a page would be kept `READ` with no assessment and nothing would read it again.
- **The timeouts must rise outward, and no process checks it**, since they live on different hosts: `search`'s `Search:TimeoutSeconds` (10 s), `evidence-api`'s `Platform:TimeoutSeconds` (90 s), the bank host's (100 s), `evidence-api`'s Cloud Run timeout (450 s). So each side hears of a failure before it gives up.

## Callers

Who calls and what it may do is in the settings of `evidence-api`, never in a request: `Callers:<name>:` with `Account`, `Operations` and `PageText` (`Platform/Host/Callers.cs`). A wrong or missing entry stops the start. The one process has no proven caller, so it does not start with such settings.

- `<name>` stands in the [usage lines](#usage-lines), so it is a system's name, never a person's. Each caller has a service account of its own.
- In `deploy/cloud` the bank host's entry is built in (`bank`: every operation, with texts); the others are the variable `other_callers`, which also lets their accounts invoke the service. How another system reaches the load balancer's address is not defined.
- **Refused as `403 CALLER_NOT_ALLOWED`**: a token of no configured account, or an operation the caller was not given, before the body is read; `includeText: true` without `PageText`, before anything is done. The answer says neither who called nor which right is missing. `/health` and `/openapi/v1.json` ask for no right.
- **Nothing limits a caller, and none goes before another** (user ruling). One queue serves all, first come first served, so one caller can use up the search provider's quota, or the instances, for the rest. The usage lines show who used what.
- **Before a second system calls the platform**: an entry of its own, never the bank host's account; for `lookupPersons` and `searchWeb` a decision of the bank for that caller; and first the check of [which token header Cloud Run hands on](#request-id), since until it is seen that system could name itself the bank host in the other header.

## Identity

- With `Platform:Audience` set, every request of the bank's clients carries a Google-signed identity token for that audience, naming the bank host's service account and nothing of a user, a Case or a person. Unset, no such header is sent (the compose file). An audience with a URL that is not `https` stops the start.
- **Where the token comes from**: on the bank's cluster, workload identity federation (the cluster's projected token, exchanged for a federated one, which asks for the service account's identity token); on Google Cloud, the metadata server, never through a proxy. No key is stored on either.
- **Cloud Run checks the token before the request reaches the platform**; the platform checks only what its caller may do. Where nothing in front of it checks, it must be reachable by the bank host only, since `readUrls` makes it fetch any public URL any caller sends: the compose file publishes no port for it.
- **No token, or a `401` or `403`, counts as the platform unavailable**: a right just granted takes minutes to reach Cloud Run, so a retry can cure it. The bank logs a warning that names the cause. The operator checks `Platform:Audience` and the account's right to invoke, and resumes the Cases that ended without the platform.
- A token is kept until three minutes before its expiry, never in a log or an exception's text. The margin must stay under five minutes, because the metadata server gives a new token only in the last five and before that returns the one it holds.
- The cluster's projected token is read from its file at every exchange and never kept, because the cluster replaces the file before the token expires.
- The request to `sts.googleapis.com` carries no `Authorization` header, which the exchange may refuse.
- **An HTTP client that carries a credential follows no redirect**, since a redirect would hand the credential to another host.
- **Work that several callers wait for** (a Google token, the judgment source's token, the read of the person index) runs under its own time limit and under no caller's cancellation, so one caller that goes away does not fail the others.

## Errors

One code maps them for every client of the bank (`PlatformCall`):

| The platform | The bank |
|---|---|
| unreachable, past the timeout, 5xx, 401, 403, 408, a `429` that is no [spent quota](contract.md#a-spent-quota), a `200` that is not the media type or that this client cannot read, no identity token to send | `PlatformUnavailableException`: `503 PLATFORM_UNAVAILABLE` on the page endpoints; a Case goes on without the platform and is read further later; in a job retried or deferred. Not a missing model answer, since nothing was read |
| any other refusal, a `3xx` included | a defect of the client, `PlatformRequestRejectedException`: `500`, dead-lettered at once in a job |

- **An answer the client cannot read never holds a Case.** The sign is `PLATFORM_UNAVAILABLE` beside a logged status of `200`: the platform has a defect, or changed by more than an [addition](contract.md#versions).
- `searchWeb`'s `422`, `424`, `429 SEARCH_QUOTA_SPENT` and `503 SEARCH_UNAVAILABLE` are the [provider's](../search/grounding-search.md); a `404` on `getDocument` is no such page. A news model that fails arrives as an item not read, where the one-application mode fails as an unexpected exception.
- The transport does not retry: a job's retry is a new call.

## Request id

A fresh `X-Request-Id` on every request, derived from nothing ([the rule](../../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case)), is the one join between a bank call and the platform's record of it.

- **Made** by one handler on the platform's named HTTP client (`PlatformRequestIds`). It stands inside the identity's handler, so that a request for which no token could be had is not logged as sent.
- **Recorded by the bank before it is sent**, in a log entry (never with the path, which can hold a page id) and on the current span beside the Case id; so a call that times out after the platform did the work is still joined.
- **Recorded by the platform** in one [usage line](#usage-lines) and as a span tag. The header is untrusted input: anything but exactly 32 characters of `0-9a-f` given once is recorded as absent, never written to a log or tag, and refuses nothing. The id is not echoed in the answer.
- **The caller** is the service account named by the token Cloud Run checked: `X-Serverless-Authorization` before `Authorization`, because Cloud Run checks the first alone when both are sent, and the other could then name anybody (`CloudRunCaller`). Anything but one service account's address is recorded as absent, a person's address too.
- **The platform does not check the signature**: behind Cloud Run the caller is proven, anywhere else only claimed, so it decides a right on `evidence-api` alone. That Cloud Run hands the checked header on is [Google's page](https://docs.cloud.google.com/run/docs/authenticating/service-to-service), not yet seen: **at the first deployment, send both headers with two accounts and read which one the line names.**
- On `search` the caller is `evidence-api`'s account; the request id joins its line to the system that asked.

## Usage lines

What each caller used, for its cost to be told: one log line for each request, and one for each page fetched (`RequestLineLogging`). No other record.

- **Units** are what was asked for, whatever the answer: the URLs, ids or items of a request, 1 for the other operations and for a page fetched; 0 for a caller refused at the door; none for a body that could not be read.
- **Nothing of the request is in a line**: no URL, page id, name or query.
- **A fetch is recorded under who caused it.** The page's task carries the caller's name and the request id of the request that queued it (from `evidence-api` to `search` the name travels as `X-Aml-Caller`, made from the token, never copied from the request). A page already held or waiting is not charged to a later caller. An attempt that will be made again leaves no line.
- **Without a name or an id**: the fetch of a page whose task the sweep made again, and of a judgment the collection asked for. A page the sweep gives up leaves no line; a task delivered twice at once can leave two. The one process writes no caller's name and no line for a fetch.
- **In the cloud** a log sink (`deploy/cloud/callers.tf`) copies the lines of `evidence-api` and `acquisition` to the BigQuery dataset `aml_usage`; `search`'s repeat `evidence-api`'s and are left out. It selects by the JSON fields `jsonPayload.Category` and `jsonPayload.State.Units`, so the services must log as JSON (`Logging:Console:FormatterName`), and renaming the class or the field empties the table without an error.
- A log line can be lost or come twice, so the table is for sharing out cost, not an audit record. Only the first deployment shows that Cloud Logging reads the line so, what Google names the table and its columns, and that the sink's account may write to a dataset with the project's own key.

## What is logged

- The clients log the count of items or the operation, the HTTP status, the duration and the request id; the platform its usage line, a missing answer's reader and kind of failure, and its jobs' ids, counts and codes. **Neither logs a body, a name, a text, a quote, a digest, a query or a URL** (`RequestLoggingTests`, at Trace).
- **Request-line logging is off on both hosts** (`RequestLineLogging.Categories`): the framework categories that write a request's path, query or body are kept above that level for every provider. `Microsoft.AspNetCore.Hosting.Diagnostics` is off whole, since while it is enabled at any level it begins the log scope whose `RequestPath` every line would carry.
- A setting that turns any of them back on stops the start (`ThrowIfOn`). The check runs once, so neither host's logging settings are to be reloaded at run time.
- The Windows event log provider has a filter rule of its own that outranks a rule for every provider, so each category is silenced for it by name as well.
- **Every named `HttpClient` that calls the platform, `search`, Google, Gemini or the judgment source is registered with `RemoveAllLoggers`**, because the client factory's own log lines write the URL, which can name a page, an object, an audience or a redirect link. A new client needs the same.
- Page tasks count in the metric `aml.job.attempts` as a `FETCH_PAGE` job's attempts do: `RELEASED` when the instance stops, `DEAD_LETTER` with `LEASE_EXPIRED` for a page the sweep fails.
