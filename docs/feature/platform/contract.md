# Platform Contract

What the bank's KYC system asks the cloud public-data platform, what it gets back, and what never crosses.
Code: the wire types in `src/Aml.Contracts`, the endpoints in `src/Aml.Platform` (`PublicTextReading`, `Search`), the bank's clients in `src/Aml.Infra/*/Platform`.
What may leave the bank is the [personal data boundary](../../domain/contexts-and-boundaries.md#personal-data-boundary)'s to say. Beside this file: [page requests](page-requests.md), [person lookup](person-lookup.md), [operations](operations.md) (settings, callers, errors, logs).

## Principles

1. **The platform only answers.** It never calls the bank, and holds no Case id, no customer record and no result.
2. **A request is keyed by a document, not by a person** (user ruling). The two operations that cannot work without the customer's name, `lookupPersons` and `searchWeb`, are the [two exits](../../domain/contexts-and-boundaries.md#exits-for-customer-data) of the boundary; nothing else of the customer is ever a key or a parameter.
3. **The bank compares facts, it does not read text.** Every text is read on the platform, once, into one [document reading](#the-document-reading).
4. **Every fact carries its evidence**: the sentence it rests on and its place in the text. A fact that cannot be tied to the text is marked, not dropped and not repaired.
5. **Missing stays missing.** No answer from a reader, a date not stated, a stage not agreed: each is a named finding, never a default value.
6. **A reading is reproducible, and a kept one is reused.**
   - A Case revision keeps the pages it used and every whole `readText` reading (`新聞閱讀.json`) under `KeptReadings.ContentKey`: a hash of the news' texts, names and publication dates, `digestOnly` and, where a publication date is missing, the year of the analysis. The revision's lineage names the file by its hash. A file of that name sent by a caller is never used.
   - A re-analysis takes the kept reading where all of these are equal and asks the platform for the rest. A news without an answer is asked again; a reading whose news left the Case goes.
   - News given up at the end of its wait is kept as given up: the Case's own later steps do not ask for it, an analysis the caller asks for does.

## Document keys

`Core/SharedKernel/Ids/DocumentKeys` alone writes and reads the keys.

| Namespace | Key | For |
|---|---|---|
| `WEB:` | SHA-256 of the canonical URL, all 64 hex digits | a web page or PDF |
| `JY:` | the judgment's id on the Judicial Yuan open-data platform | a court judgment |
| `TXT:` | SHA-256 of the text as sent (UTF-8) | a text the bank holds without a usable URL |

- The page id (`DocumentId`) is a value type, never a string, and always the whole hash: the platform keeps documents for every caller over years, and a shortened hash would collide first. Text becomes one only where it enters: a request's by `DocumentId.TryParse` (any other text is an unknown page), a stored row's by `DocumentId.Parse` (which throws).
- A URL's hash hides nothing; the key is allowed because a URL is not sensitive. **A customer's identifier is never hashed into a key**: its space is small enough to reverse.
- A judgment is keyed by the court's own id, not by a URL, since the site's addresses change. Its `documentId` is `DocumentId.Of("JY:" + id)`.
- `contentHash` is of the fetched body, so one article under two URLs usually has two.
- A person in a document is `<document key>-<n>`.

## Operations

The platform's only door. Fields, limits and answers: the endpoints' descriptions, published as `/openapi/v1.json`. Errors are RFC 9457 problems.

| Operation | Route | Leaves the bank | Kept by the platform |
|---|---|---|---|
| `readUrls` | `POST /v1/documents` | URLs, a wait | the URLs, the pages and their readings, the fetch jobs |
| `getDocument` | `GET /v1/documents/{documentId}` | a page id | nothing new |
| `getDocuments` | `POST /v1/documents/lookup` | page ids, a wait | nothing new |
| `readText` | `POST /v1/readings` | list data and public text ([exactly](../../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case)) | nothing |
| `lookupPersons` | `POST /v1/lookups` | **the customer's name forms and birth year**, and whether a natural or a legal person | nothing |
| `searchWeb` | `POST /v1/searches` | **one query string: one of the customer's name forms, quoted, with one fixed keyword list** | nothing of the query; the pages of the results kept, until the [transient bound](page-requests.md#the-transient-bound) |

**A request holds the operation's fields and no other** (`Platform/Host/RequestBody.cs`), matched by case, at any depth. An unknown field, a field given twice or a query string is refused whole, before anything is asked, kept or queued: with a misspelt `waitSeconds` ignored, a caller would take pages still `PENDING` for ones that never settle. A refusal names the parameter and never quotes its value.

- The endpoints read their body themselves and never let the framework bind it: the framework logs the parser's message, which quotes the body.

### `readText`

It reads the news of the Profiles with an alert in one analysis, for their stage and their [digests](../public-text-reading/news-digest.md).

- **Items** (`CaseAnalyzer.NewsReadingRequests`), in this order, because the language model's one time budget is spent across them:
  1. each list Profile whose ADVERSE_MEDIA condition reads the stage, in the analysis's order, with all its texts in file order, since the stage is read across them;
  2. with `digestOnly`, every other list Profile with an alert and news, and as an item of their own each list Profile's pages that do not name it;
  3. every person with a readable name of every pinned page that is no Profile's news, alert or not: for the stage on a web page, with `digestOnly` on a court judgment, whose persons keep the stage of the fetch. A person written only in masked forms is not asked.
- **`digestOnly`** keeps the stage models off texts whose stage the bank does not need: reading them would spend the one budget, could leave an ADVERSE_MEDIA item without an answer, and so change a decision.
- **A text is named or sent** (`AskedText`). A pinned page is named by its page id and `textHash`: the upper-case hex SHA-256 of the page's text in the reading fold (`DocumentRecord.TextHash`, one code on both hosts). It is not `contentHash`, which stays the same when a page is read again by other extraction rules. News without a page is sent as `text`. `PAGE_NOT_HELD` (no such page, not `READ`, or another text) makes the bank ask that item again in the same read, with every text sent. The reading is checked against the pinned text either way.
- **Splitting.** The bank splits what is over `ReadTextRequest.MaxItems` or `MaxBytes` into requests made one after another. An item above `MaxBytes` goes alone, since one page must not stop a Case, so the platform refuses on the body's size by its body limit only.
- **Dates.** Each item may carry one publication date per text and the request the analysis date (`asOf`); the digest resolves written dates by them. No title, publisher or key is sent; the bank cites and summarises the digest itself (`NewsDigestReading.Cite`).
- **One item and the others.** The first questions to the language model are asked in item order; a second look and then the article facts come after all of them, so an early item cannot take the time a later item's stage needs. What an answer holds depends on the other items in two ways only: a stage answer can be missing once the budget is spent (it is asked again), and for a text over 4,000 characters the passages the article facts are read from depend on the items sharing it (they decide nothing).
- **What came is kept, only the rest is asked again.** An item that fails is `ITEM_NOT_READ`, logged by the failure's type alone, since a message can quote the text. An item not read or not borne out, or a last line with items `pending`, makes the read "platform unavailable" only after every other item was given; a cut stream, a line that is not the contract's and either time bound end it at once. A Case analysed meanwhile uses the items read and marks the rest not read yet. In the one-application mode a news model that fails still fails the analysis.
- **Event scores are taken from the store.** The scores the news model gave while a page was read are stored with the page (`EventScores`), and `readText` of a text named by its page uses them: a score depends on the model version and its question alone. A page stored without scores, or by another version, is asked anew. A judgment's are not stored, since no `readText` names one.
- **The bank does not ask the same twice within an hour** (`KeptReadings`, before the client), since each analysis of a Case names all its news. What a revision holds is taken from it first; this memory serves the retries of an analysis that wrote no revision, and other Cases with the same news.
  - It holds only a whole reading, in memory, up to `MaxKept`; when full, nothing more until an hour frees a place. Not whole: a news not read, a stage reader without an answer, a text without `articleFacts`; so a platform without a language model is asked each time.
  - A restart loses what is held: what no revision holds yet is asked, and paid for, again.
  - *Known limit (user ruling):* a model or rule changed on the platform does not re-read news a Case already holds; another Case can take the earlier reading for up to an hour.

### `lookupPersons`

Names find the persons, the birth year only leaves some out, and the answer says when it is incomplete and why. Its rules: [person lookup](person-lookup.md). `evidence-api` alone serves it: a platform run as one process answers `404`.

### `searchWeb`

It serves the [grounding search](../search/grounding-search.md) in one call: the query goes in, the results come back with the evidence of the pages kept (user ruling). The platform runs `Services/Search/GroundingSearch`, the code the bank host runs itself in the one-application mode. Building the queries, the found-page gate, the comparison and the decision never leave the bank.

- **Request.** One query string and a count. No Case id, search id, subject reference, purpose or trace context.
- **Refusals** come before the head line and so keep their status, through `evidence-api` too; a problem names the code only (`SEARCH_*`).
- **Head line.** A result's `url` is the real URL after the redirect link, cut to one character over the longest page URL so that a longer one is still refused when judged again. `allowedHosts` is the allowlist in force, by which the bank's found-page gate judges the final URL. There is no snippet.
- **The bank's job** asks each query without a wait, reads the head line alone, stores the run after each, then asks for all their pages in one `getDocuments` with the job's wait. The run's `provider` is recorded as `platform`. The platform never learns which page or person resembled the customer, what the bank concluded, or that the run is over.
- **Checked before use** (`PlatformSearchTests`): every `outcome` and `documentId` must be exactly what `SearchFilter.Judge` gives for that answer's own results and allowlist, or `NOT_SUBMITTED` where it gives `ALLOWED`.
- **A query is paid for**, so none is asked twice once answered. An answer lost on its way (the client's timeout, a connection cut before the head line) costs its query again.

### A spent quota

`429 SEARCH_QUOTA_SPENT`, on `searchWeb` alone, is the search provider's quota for the platform, shared by every caller.

- `Retry-After` is the provider's own, in seconds; when it gave none, the header is left out: the platform guesses no time.
- The bank defers the job to that time, or longer by its own pause, and spends no attempt, as long as no query of the run was answered.
- `readText` has none: a language model that refuses for its quota is asked again within the call's own time, and after that its answer is missing in the reading.
- A `429` without that code came from no operation, but from what stands in front of the platform, and is the platform unavailable.

### Problem statuses

Each operation declares its own (`Platform/Host/OperationProblems.cs`); the snapshot is the tests' `PlatformContract/openapi.json`. `lookupPersons`, which is not in it: 400, 403, 408, 413, 415, 422, 500, 503.

- `403` is `CALLER_NOT_ALLOWED`. The one process never answers it but declares it, the contract being one.
- `503` on `readUrls` is `search` not answering, and one of the causes on `searchWeb`.
- Not declared: what stands in front of the platform answers for itself (Cloud Run's `401` and `403`, a load balancer's `502`), a path or method that is no operation, and a body sent with `getDocument`.

## The document reading

One shape for every source: `DocumentRecord` and `DocumentPerson`.

- **Stated values are what the bank's identity rules compare** (`StatedAgeCheck`, `NewsStatedCheck`, the hard conflicts on stated values), with `publishedOn` as the report date. The bank reads the stated values of attached news itself, by rules, with no model.
- **Both sides are built from one `Aml.Core`**, each from its own release: they may differ by an [addition](#versions) only.

## The value checked is the value used

The bank's clients read an answer with one strict reading (`PlatformAnswer.Read`, `ExactEnums`), and every check after it runs on the values read, so no check can pass on one value while the reading takes another.

- Property names match by case. A property the type does not have is ignored, since the platform may add one. A property given twice, a value absent or null whose type is not nullable, an enum that is not exactly one of its names, a null in a list: each refuses the answer, naming the place.
- `readText`'s and a page's reading are then checked against the text the bank sent or got (`ReadingFaithfulness`, `StageFaithfulness`, `DocumentFaithfulness`): every quote is a span of its text in the reading fold, every name is written in it (a model entity may carry the merged masked form of one of its forms), every code is of its known set; a stage quote not found in the text is shown as the model's own. The code catalog's check is given to the clients by the composition root, since they may not name the Case's catalog (`AML0008`).
- An answer that fails is the platform unavailable (`PlatformNewsStageRefusalTests`, one row a rule): a page read whole, of `readText` the one item. Nothing is defaulted.

**What the bank takes on trust**: that the text says a thing of that person.

- *Decision-bearing.* Of a `readText` reading: the `stage`, its basis and reason codes, each reader's stage, and the three Article 22 ② facts, which weigh the AML relevance. Of a pinned page's person: the stage and readers, the `party` (a victim's or an official's word concludes `NOT_HIT`), `readBy`, which names belong to one person, and the page's `publishedOn` within its bounds. The text is read once, where the models are; what protects it is the platform's [vote](../public-text-reading/stage-readers.md), where any disagreement or missing answer is `UNKNOWN`. A wrong reading can still change a condition.
- *Explanation only, from a digest*: a digest reaches no decision (`AML0013`), so a wrong one can mislead a reader, never change a result.

## What does not cross

`PersonalDataBoundaryTests` holds every body to exactly the fields of the [boundary](../../domain/contexts-and-boundaries.md#personal-data-boundary).

- **The two name-carrying operations** send their parameters in the request body only and leave nothing in logs, traces, metrics or error texts.
- **Of a `readText` request the platform keeps nothing**: no store, no file, no cache, and no text, name, quote or digest in a log, trace, metric or error text.
- **No trace context, no cookie, no redirect followed.** One trace id on two calls of a Case would let the platform join them; it starts its own trace for each request. The client's handler has no header propagator.
- **No part of the platform's own request URL is kept or returned.** A problem names the route's template; the request spans record neither path nor query.
- **From the platform**: no comparison, no score, no opinion on who a person is.
- **To Google's token endpoints**, with `Platform:Audience` set on the bank's cluster: the cluster's own token, the service account and the audience, nothing of a Case.
- **To the bank's telemetry exporter**, when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (`HostSetup`): request spans with their `url.path`, which holds Case ids and page ids, never `url.query`; the tags `aml.case_id`, `aml.revision` and `aml.case_result`; metrics; no span of an outgoing call; no log entry of a category that writes a URL, a query or a body.

## An Agent as a caller

An Agent calls the same operations by what the OpenAPI document says of them: a description that begins with when to use it, and problems whose `fix` says what to send instead. There is no server or protocol for Agents.

- **Its identity** is a service account of its own, not the bank host's and not a person's.
- **To start with** it gets `readUrls`, `getDocument` and `getDocuments`, without `PageText`. Not `readText`, which reads a list Profile's news. `lookupPersons` and `searchWeb` carry a person's name out of the bank's side, so they need a decision of the bank for that Agent.
- **Why no page text.** A public page's text is untrusted: handed to a model, a sentence in it can pass for an instruction. Short quotes and titles in the evidence come from the page too and are data, never instructions.
- **For one URL**: `readUrls` with `Accept: application/json`, for the head alone; then `getDocument` with its `documentId`, again after some seconds while `PENDING`. The same URL sent again within a day gets the same `REFUSED` or `FAILED`. `getDocuments` answers as lines only.

## Versions

The path alone carries the version. Within `/v1` there are only additions; anything else is `/v2`, served beside `/v1` until the last caller has moved.

- **An addition**: a new operation; a new optional request field whose absence means what it meant before; a new field in an answer or a line, at any depth, that changes the meaning of no other and holds no `null` in a list; a new code on a problem status the operation already declares.
- **Not an addition**: a field removed, renamed, of another type or meaning, or left out where it was always given; a new value of a closed set, since the bank refuses an answer with a value it does not know; a new kind of line in a stream; a new problem status, since the bank takes a `4xx` it does not know for a defect of its own; a request refused that was accepted.
- **Released first**: either, but the platform goes before a caller that sends a new request field, since an unknown field is refused.
