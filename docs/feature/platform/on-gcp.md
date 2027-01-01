# The Platform on GCP

How the public-data platform is laid out on Google Cloud, why so, and what the definitions do not enforce.
Code: `src/Aml.Platform/Roles/` (one file a role, chosen once by `PlatformRole`), `deploy/cloud/` (OpenTofu, a file a layer).
Nothing here has run in a real project, and applying it needs the user's word: [deploy](../../../deploy/README.md). Which setting a role needs: [operations](operations.md#platform-settings).

## Services

One image, three Cloud Run services; `Platform:Role` says which one a process is. Unset, a process is all three in one with its SQLite file, as `deploy/compose.yaml` runs it. The three layers (collection and search, extraction and evidence, the bank's API) are the user's target picture and are not changed here.

| Role | Serves |
|---|---|
| `evidence-api` | every operation of the [contract](contract.md). Reads pages itself, waits for them and streams them; for `readUrls` and `searchWeb` it first asks `search` |
| `search` | for `evidence-api` alone, `POST /internal/searches` (the search on Vertex AI, its results judged and their pages submitted) and `POST /internal/documents` (URLs submitted: the page written `PENDING` and its task created); for the schedules, `POST /internal/sweep` and `POST /internal/collection` |
| `acquisition` | the two queues' `POST /internal/tasks/document`: fetch, main text, readings of the rules and the news models, for a web page the assessment, then the facts; a withdrawn judgment's removal |

- **`/internal/*` is in no OpenAPI document.** Cloud Run's IAM checks its caller; the code does not check it again.
- An operation a role does not map is `404`, or `405` on a path another of its operations has.
- **What `evidence-api` asks of `search`** (`Roles/SearchClients.cs`): the bank's own clients, on the internal paths, which take the public operations' body and answer the head line's JSON at once. It checks the request before `search` is asked, and sends on only the URLs, or the query and the count, with a well-formed request id, the caller's name and its own identity token; nothing of either body is logged.
- **When `search` does not answer**, or answers anything that is neither a head line nor one of the provider's own refusals, `evidence-api` answers `503 PLATFORM_UNAVAILABLE`. A `401`, `404` or proxy's page passed on would be taken by the bank for its request refused, and dead-lettered at once.

## Choices

- **The model files are mounted from a bucket, not baked into an image.** Both ways read the files in full at the start. The bucket gives read rights to the two services that read text and no other, and a version is a folder's name in the plan. The price: nothing but the operator's care stops a folder being changed, though a reading names its news models' hashes. Cloud Run fails a start whose mount takes over 30 s; the start probe allows 240 s, a placeholder.
- **With models mounted, `evidence-api` and `acquisition` get 8 processors and 4 GiB** instead of 1 and 1 GiB (`extraction.tf`): on two cores one article can pass the bank's call timeout. The larger size costs mainly while an instance stands idle. Compare the processors of both services at their most instances with the Cloud Run quota before applying. How many readings one instance can take at once is not measured.
- **No Google client library is added**: each call is one REST request over `HttpClient`, tested against a fake of the API at the HTTP boundary.
- **A lookup never becomes a query**: [person lookup](person-lookup.md#what-it-is).

## Time and stopping

- `evidence-api`'s Cloud Run `timeout` is 450 s, above the longest wait (300 s) after the submit and the head line. Whatever stands in front of the platform must let one answer last that long.
- **Cloud Run kills an instance 10 s after it is told to stop**; requests under way have 8 s (`PlatformRole`). `acquisition` cuts its page's work off at once and answers `503`; a stream cut off ends without its last line. The job worker's `Batch:ShutdownTimeout` wait is therefore not available there.
- `/health` answers whenever the process can serve and asks the storage nothing: restarting every instance would not mend an outage of it.

## Network and rights

- **The bank learns one route of the platform**, the internal load balancer's address, over HA VPN with BGP. No service is public.
- Page fetches leave from one reserved address, so a site, or the bank, can tell them apart. The firewall is the second line behind `UrlGuard`: it allows TCP 80 and 443 to the internet and denies every private, shared and link-local range, so the routes the VPN brings lead no service into the bank. An instance always reaches its metadata server (`169.254.169.254`, which also answers DNS), whatever the rules say.
- **Where a right is wider than its use:**
  - each service can list every object's name (a document's id, a site's hash), because listing cannot be limited by prefix, and without it Cloud Storage answers `403`, not `404`, for an object that does not exist;
  - the three services leave through one subnet, so `evidence-api` and `search` can reach web servers too, though only `acquisition` fetches;
  - `acquisition` could change or delete any fact row by a query, though not drop a table: that it does neither is held by the code.
- Cloud Tasks and the three secrets have no customer-managed key. A task holds a page id, the caller's name and its request id.
- Cloud Run has no setting for a read-only root file system.

## Retention

- The bucket has no versioning and no soft delete: a deleted text is gone at once.
- The bucket's own rule deletes an object two days after its `customTime` (a transient page's latest request, a `sites/` object's last turn). It is a backstop of the [transient bound](page-requests.md#the-transient-bound), which the code keeps; a kept page has no `customTime`.
- `kept_document_retention_days` is unset, so nothing kept expires; set, it covers the page objects and not the BigQuery facts.

What waits on the user or the architect (retention, where Vertex AI processes a query, who holds the judgment source's account): [open questions](../../open/questions.md).

## What only a real project shows

- Google's own decisions on rights, keys and quota, and the VPN;
- Cloud Tasks' real timing, and that BigQuery undoes a transaction that fails half way;
- that `roles/bigquery.jobUser` may read its own jobs (`jobs.get`);
- that the load balancer lets a quiet stream with a heartbeat every 10 s last its wait;
- [which token header Cloud Run hands on](operations.md#request-id), and the [usage lines' way to BigQuery](operations.md#usage-lines).
