# Grounding search

How the system searches the web for the customer: the queries, the provider, the filtering of results, and the `SEARCH_WEB` job that brings the pages found into the Case.
Code starts at `SearchQueries` (`Core/Search/SearchRules.cs`), `SearchService` and `GroundingSearch` (`Services/Search`), `CaseSearchJob` (`Services/Cases/CaseJobs`) and `GeminiWebSearch` (`Infra/Search/Gemini`).
Rules: [source admission](../../domain/source-admission.md) (order of the sources, allowlist, found-page gate) and [what a query may hold](../../domain/contexts-and-boundaries.md#queries). A found page is read as any page: [page reading](../public-text-reading/page-reading.md).

## Who does what

- The bank builds the queries, keeps the run, lets a found page in and re-analyses the Case.
- `GroundingSearch` asks the provider, judges the results by the allowlist and submits the pages: in the bank host with `Platform:Url` unset, else on the platform behind `searchWeb` ([contract](../platform/contract.md)), with the platform's provider and allowlist.
- Two ports in `Core/Search/WebSearch.cs`: `IGroundingSearch` is what the job asks; `IWebSearch` is what `GroundingSearch` asks of a provider.
- Only the Case's workflow starts a search ([jobs](../cases/jobs.md)), so none is made while a page is still being read or once every pair is decided. `getSearch` returns the run.
- `search_run` holds the subject's name forms: personal data, never in a log. The host logs a change of state by search id, status and counts.

## Queries

`SearchQueries.Build`:

- **Cleaning** removes invisible, unassigned and private-use characters first, so none can hide an operator from the checks below; then NFKC, and quotes, backslash, pipe and line breaks go. The brackets 「」 stay: they quote nothing in a query.
- **Name forms**, from the screened subject's names only: each name not in Latin script, its Traditional form, then at most two of the subject's own romanized names; none is generated. A placeholder, an identification number and a masked name give no form.
- The Traditional form uses OpenCC's one-to-one table alone: the name key's fold also merges variants such as 鍾/鐘, which a query must not.
- **Keyword lists** are `SearchQueries.Taiwan`, a parameter another country profile replaces. A query is one quoted form and one list: `"王大明" (詐欺 OR 洗錢 OR 貪污 OR 賄賂 OR 背信)`. The lists stay apart: one query with all of them found far fewer pages.
- The first `Search:MaxQueries` are kept, the first form with every list before the next form.
- **Checks.** A form holding a search operator or a parenthesis, with fewer than two letters or over 100 characters, is `FORM_REFUSED`; one with four or more digits is `TOO_MANY_DIGITS`. Both are recorded, not sent, not rewritten and not replaced.

## Filtering

`SearchFilter.Judge`, by rank. A query is at most `SearchWebRequest.MaxQueryLength` characters and asks for 1 to 10 results, and only that many are read:

- A link the provider could not resolve is `LINK_UNRESOLVED`, a URL that breaks the page-URL rules `URL_REFUSED`, a host off `Search:AllowedHosts` `NOT_ALLOWED`, a canonical URL kept before in any query of the run `DUPLICATE_URL`. The rest are `ALLOWED`.
- An allowlist entry (`PageHosts.Entry`) is an exact host or, with a leading dot, every host under it and not the domain itself.
- An entry that is no host name, an IP literal, or a leading dot before one label (`.com`) or a listed public suffix (`.com.tw`) stops the start; `.gov.tw` is allowed as written.
- A host with a provider and an empty list does not start, since every search would be paid for and find nothing. Nor does a bank host with `Platform:Url` and a list of its own.
- The kept pages are submitted together, transient, within 10 s. A submission that fails costs no answer, which is already paid for: its results are given as `NOT_SUBMITTED`.

The found-page gate is `FoundPages.Use`; it judges a page's final URL again, against the allowlist the run was answered with.

## The `SEARCH_WEB` job

**Asking** (`SearchService`). Each `SENT` query is asked after renewing the lease, and the run is stored after each, so an answered query is not asked again.

- One window is left in which a query is paid twice: its answer is lost before the run is stored, because the attempt stops or outlives its lease, or on its way to the caller.

| Exception | Means | The job |
|---|---|---|
| `WebSearchRejectedException` | the provider refused the query | records `PROVIDER_REFUSED` and asks the others |
| `WebSearchProviderFaultException` | the provider refused this host: key, model, project, region | waits for an operator; past the wait `PROVIDER_FAULT` |
| `WebSearchUnavailableException` | unavailable now | waits; past the wait `PROVIDER_NOT_ANSWERING` |
| `WebSearchQuotaSpentException` | the quota is spent (`429`) | the same, until the time the provider said, if any |
| `PlatformUnavailableException` | the platform itself is unavailable | waits; past the wait `PLATFORM_NOT_ANSWERING` |

- *No query answered yet* (a refused one does not count): the job is deferred, no attempt spent, for as long as the wait for a source lasts ([jobs](../cases/jobs.md)).
- *One answered*: the pages found are held for a bounded time only, so the job is retried under `Batch:MaxAttempts`, whatever time a spent quota named.
- *Past the wait, or at the last attempt*: that query and those left are recorded with the reason, unasked, and the run goes on with what was found.

**Waiting** (`HeldDocuments`). It reads the kept pages of all queries as they settle, up to `Search:DocumentWaitSeconds`, and defers itself (`SEARCH_DOCUMENTS_PENDING`) while one is `PENDING` or the platform cannot be reached.

- `Search:MaxWaitMinutes` after the last query it goes on; each page still `PENDING` is `DOCUMENT_NOT_SETTLED`.
- A bank host that searches does not start when a run could need its pages longer than they are held (`SearchOptions.LongestRun`).

**Re-analysing** (`CaseSearchJob`), through [the shared re-analysis](../public-text-reading/received-url.md#the-shared-re-analysis):

- The `PINNED` pages are added as `搜尋網頁_<documentId>.json` and screened with mode `SOURCE_SEARCH`. A page the input holds as received stays that, its persons screened once.
- `網頁搜尋.json` holds how many pages were not read (`FoundPages.NotRead`) and the outcomes of the queries not answered. The Case says both.
- So a Case's first completed search always writes a revision, which records that it was made. A later run writes one only when it pins a page or its numbers differ. A run no query of which was answered leaves an earlier search standing.
- Before writing, the run stores the hashes of the files it will write (`SearchWriteIntent`), by which a retry finds the revision an earlier attempt wrote.

**Dead letter.** The run becomes `FAILED` with the job's code and stays so; a resume starts a new run. A host without a provider and without `Platform:Url` dead-letters the job as `JOB_NOT_ON_THIS_HOST`.

## The Gemini provider

`Search:Provider` chooses `gemini` (the Gemini API with a key) or `vertex` (Vertex AI); unset, there is no search. The client follows the vendor's documentation and has never asked Google: check the answer's shape and the redirect host at the first live run.

- **Only the query is sent**: no Case id, subject reference or trace header. The key is in the `x-goog-api-key` header only, never in the URL, a log line, an exception message or a span. The connection goes through the URL guard's handler.
- The results are the web sources of `groundingMetadata.groundingChunks`; the generated text is not used.
- **Redirect links.** The cited links point at `vertexaisearch.cloud.google.com`. `RedirectLinks` resolves them hop by hop, at most 5, by a GET that does not follow by itself, each hop and the URL reached through the URL guard; the redirect link is never stored. Vertex AI's guide does not name the host; a link on any other host is taken as it is.
- `Search:Gemini:BaseUrl` is an absolute `https` URL without user info, query or fragment, and the model one path segment of ASCII letters, digits, `.`, `-` and `_`; anything else stops the start, because the key and a customer's name are sent there.
- **Search suggestions** (`searchEntryPoint`) are kept because Google's terms require showing them with the results. They hold the searches Google ran, so they are personal data. They are provider HTML: nothing here renders it, and a consumer that does must sanitise it first.
- `Search:TimeoutSeconds` covers the call with its redirect hops; a hop still waiting then fails the whole call.

**Failures** (`GenerateContentCall`, `GeminiFailures`):

- Only `400 INVALID_ARGUMENT` without a host reason, and a blocked prompt, reject the query. A `400` with a host reason (`API_KEY_INVALID`) or `FAILED_PRECONDITION` is a provider fault, as is a `401`, `403`, `404`, any other 4xx and a 3xx.
- A `400` that cannot be classified is unavailable: neither the query nor the settings are known to be at fault.
- `429` is the spent quota, with `Retry-After` when it is a number of seconds. 408, 5xx, a timeout and an answer that is cut off, too large or malformed are unavailable.
- A candidate without a web source is zero results when it ended normally, and unavailable when it ended otherwise (`SAFETY`).
- Messages hold the kind and a status or reason code only, never the query, the key or the answer.

**Settings** (`GeminiSettings`; each error stops the start):

- A model has no default, since model names change. The key is refused, never trimmed, when it holds white space, a secret file's trailing newline included.
- `Search:Vertex:Location` is required and has no default, because the query holds a customer's name. By Google's locations page only the `us` and `eu` multi-region endpoints keep the processing in their jurisdiction; other endpoints do not guarantee it, and with `global` the region cannot be known.
- On Vertex the host's own access token replaces the key and is never sent on a redirect hop. Google refusing the host's identity is a provider fault; any other failure to get a token is unavailable.
- With `Platform:Url` set, the provider, its settings and the allowlist are the platform's. The bank host still reads `Search:MaxQueries`, `Search:MaxWaitMinutes` and `Search:DocumentWaitSeconds`.
