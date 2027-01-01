# Platform Contract

What the bank's KYC system asks the cloud public-data platform, what it gets back, and how the platform keeps what it read. Where each part runs and why: [deployment](system-overview.md#deployment). What may leave the bank: [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary). The rules that read a text stay in [external sources](external-sources.md) and [watchlist and adverse information](watchlist-and-adverse-information.md).

**State:** the six operations are built; `lookupPersons` is served by `evidence-api` alone. Everything here may still change before launch.

| Operation | The bank's client (`Infra`) | Port |
|---|---|---|
| `readText` | `PublicTextReading/Platform/PlatformNewsStageReadings` | `INewsStageReadings` |
| `readUrls`, `getDocuments` | `PublicTextReading/Platform/PlatformDocuments`, `PlatformSubmission` | `IPublicDocuments` |
| `searchWeb` | `Search/Platform/PlatformSearch` | `IGroundingSearch` |
| `lookupPersons` | `PublicTextReading/Platform/PlatformJudgmentLookup` | `IJudgmentLookup` |

The platform's host is `src/Aml.Platform`; the wire types are in `src/Aml.Contracts`, shared by its endpoints and the bank's clients. The bank host uses the clients when `Platform:Url` is set, and then reads no public text itself; unset, the default, the same code runs in its own process, the one-application mode ([settings](pipeline-api-and-batch.md#platform-settings), [where the page lives](external-sources.md#where-the-page-lives)).

## Principles

1. **The platform only answers.** It never calls the bank, holds no Case id, no customer record and no result ([the split](system-overview.md#the-split)).
2. **A request is keyed by a document, not by a person** (user, 2026-12-05). The two operations that cannot work without the customer's name, the lookup and the grounding search, are the [two exits](../domain/contexts-and-boundaries.md#exits-for-customer-data) of the personal data boundary; nothing else of the customer is ever a key or a parameter.
3. **The bank compares facts, it does not read text.** Every text is read on the platform, once, into one shape, the [document reading](#the-document-reading).
4. **Every fact carries its evidence**: the sentence it rests on and its place in the text. A fact that cannot be tied to the text is marked, not dropped and not repaired.
5. **Missing stays missing.** A reader that gave no answer, a date not stated, a stage not agreed: each is a named finding in the reading, never a default value.
6. **A reading is reproducible.** It names the versions that produced it. The bank keeps with a Case revision the pages it used and every whole `readText` reading (`新聞閱讀.json`), under a hash of the news' texts, names and publication dates, `digestOnly` and, where a publication date is missing, the year of the analysis (`KeptReadings.ContentKey`). A re-analysis takes the kept reading where all of these are equal and asks the platform for the rest; a news without an answer is asked again, and a reading whose news left the Case goes. News given up at the end of its [wait](../domain/screening-and-sources.md#news-not-read-yet) is kept there as given up: the Case's own later steps do not ask for it, an analysis the caller asks for does. The revision's lineage names the file it holds by its hash. A file of that name sent by a caller is never used.

## Document keys

| Namespace | Key | For |
|---|---|---|
| `WEB:` | SHA-256 of the [canonical URL](external-sources.md#fetching), all 64 hex digits | a web page or PDF |
| `JY:` | the judgment's id on the Judicial Yuan open-data platform | a court judgment |
| `TXT:` | SHA-256 of the text as sent (UTF-8) | a text the bank holds without a usable URL |

- The page id (`Core/SharedKernel/Ids/DocumentId`) is a value type, never a string: 64 lower-case hex digits, the whole hash, since the platform keeps documents for every caller over years and a shortened hash would collide first. Text becomes one only where it enters: a request's id by `DocumentId.TryParse` (any other text is the unknown page's answer), a stored row by `DocumentId.Parse` (a row that is no id throws).
- A hash of a URL hides nothing; the key is allowed because a URL is not sensitive. A customer's identifier is never hashed into a key, as its space is small enough to reverse.
- A judgment is keyed by the court's own id, not by a URL: the site's addresses have changed, the id has not. The id it is held under, asked for by and answered as `documentId`, is `DocumentId.Of("JY:" + id)`. `Core/SharedKernel/Ids/DocumentKeys` alone writes and reads the keys. Wherever a document is answered or stored whole it says `documentKey` and `source` (`WEB_PAGE`, `JUDGMENT`), so that a caller can cite it.
- `contentHash` is the SHA-256 of the fetched body. *Designed:* of the main text after the [reading fold](extraction-and-normalization.md#text-cleaning), so that the same article under two URLs is recognised as one.
- A person in a document is `<document key>-<n>`.

## Operations

All under the service API, the platform's only door. JSON; errors as RFC 9457 with the codes of [errors](pipeline-api-and-batch.md#errors).

| Operation | Request | Carries from the bank | Answer | Kept by the platform |
|---|---|---|---|---|
| `readUrls` | `POST /v1/documents` `{ urls[], waitSeconds?, includeText? }` | 1 to 500 URLs, a wait of 0 to 300 s, whether the texts are wanted | a stream: the head line `{ documents[] }`, per URL in order `{ receipt }` or `{ rule }`; then, for the accepted pages, the lines of `getDocuments` | the URLs, the pages and their readings, the fetch jobs |
| `getDocument` | `GET /v1/documents/{documentId}` | a page id | `{ document }`, never its text, or `404` | nothing new |
| `getDocuments` | `POST /v1/documents/lookup` `{ documentIds[], waitSeconds?, includeText? }` | 1 to 500 page ids, a wait, whether the texts are wanted | a stream: a line `{ documentId, document }` a page as it settles | nothing new |
| `readText` | `POST /v1/readings` `{ items: [{ texts: [{ text } or { documentId, textHash }], names[], publishedOn[]?, digestOnly? }], asOf? }` | 1 to 100 items; list data and public text ([exactly](../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case)) | a stream: a line `{ item, reading?, digests[] }` or `{ item, problem }` an item as it is read | nothing |
| `lookupPersons` | `POST /v1/lookups` `{ nameForms[], subjectKind, birthYear?, sources[]?, pageSize?, pageToken? }` | **the customer's name forms and birth year**, and whether a natural or a legal person | `{ complete, incomplete[], coverage, persons[], leftOut, nextPageToken? }` | nothing |
| `searchWeb` | `POST /v1/searches` `{ query, count, waitSeconds?, includeText? }` | **one query string: one of the customer's name forms, quoted, with one fixed keyword list** | a stream: the head line `{ results[], allowedHosts[], searchSuggestions? }`; then, for the pages kept, the lines of `getDocuments` | nothing of the query; the pages of the results kept, until the [transient bound](#transient-bound) |

**A request holds the operation's fields and no other** (`Platform/Host/RequestBody.cs`). Not `application/json` is `415`; over the operation's limit `413`; not readable JSON, a value of another type or a field given twice `400 INVALID_REQUEST` `{ parameter: "body", problem: "MALFORMED" }`; a field the request does not have, at any depth and matched by case, `UNKNOWN_FIELD`. Each is refused whole before anything is asked, kept or queued, with a detail that quotes nothing of the body; `fix` names every field the operation takes. A field ignored would mislead: with a misspelt `waitSeconds` a caller would take the pages still `PENDING` for ones that never settle. A query string on any operation is refused too.

- The platform's endpoints read their request body themselves (`RequestBody`) and never let the framework bind it, because the framework logs the parser's message, which quotes the body.

### Reading pages

`readUrls` and `getDocuments` serve a Case's URLs with their job, the judgments a lookup found, and a search run's pages. The bank does not call `getDocument`; it is there for another caller.

- **`readUrls`** takes every news URL of one request ([the ruling](../decisions.md#sources-and-list-types)). No `urls`, an empty list, or more than 500 (`ReadUrlsRequest.MaxUrls`) is `400` with `{ parameter: "urls", problem }` (`MISSING`, `COUNT`), the request refused whole. A URL that breaks a rule (`PageUrl.Read`) is `{ rule }`, never the URL, and nothing is queued for it. A receipt (`DocumentReceipt`) holds the page's id, URL, status, problem and times, never its text, persons or reading: as stored when it is reused (below), else `PENDING` with its `FETCH_PAGE` job queued.
- **`getDocuments`** answers the same pages by their ids, for a caller that did not wait or whose stream was cut off (`GetDocumentsRequest.MaxDocumentIds`, refused whole as `readUrls` is).
- **`getDocument`** answers `404`, naming the route template only, for a path segment that is no page id and for a page not kept.
- **The wait**, the same field of the three streaming operations: 0 to 300 seconds (`GetDocumentsRequest.MaxWaitSeconds`; absent is 0; out of range `RANGE`).
- **The text.** An answer carries the evidence, and a page's text only for `includeText: true` (`DocumentStream.Evidence` drops it): a public page's text is untrusted input, and a caller that need not check the quotes against it, a later Agent among them, is not handed it unasked. The bank asks for it, since it pins the page and checks each quote.
- **One stream, a page at a time** (`application/x-ndjson`; [the ruling](../decisions.md#sources-and-list-types)). The status and headers are sent at once (`readUrls` and `searchWeb` first submit, so a refusal keeps its status). Each line is flushed as soon as it is known:
  1. `document: null` for every id no page has, then every page already settled (`READ`, `REFUSED`, `FAILED`), in the request's order, each distinct id once;
  2. while the wait lasts, a line for each page as it settles;
  3. whenever no line was written for 10 s (`GetDocumentsRequest.HeartbeatInterval`), a heartbeat `{ waiting[] }`, the ids not yet answered: it keeps a proxy from closing a quiet stream and lets the client's idle bound be a plain 30 s;
  4. the last line `{ end: true, complete, pending[] }`, `complete` true exactly when `pending` is empty.
- **The head line alone.** A `readUrls` or `searchWeb` request whose `Accept` names `application/json` and nothing else is answered with the head line's object, and no page is read for it. The bank asks so, since it asks for the pages by their ids afterwards.
- **A stream without its last line was cut off**; the caller takes it as the platform unavailable. **The fetches do not depend on a connection:** every fetch is a job queued before the head line, so a caller that has it goes on by `getDocuments`, and no URL is submitted and no query asked again.
- **Memory.** `DocumentReceiver.GetAllAsync` is the one way pages are read in number on either host: 20 pages a read (`DocumentReceiver.DocumentsPerRead`; a text is at most 5,242,880 characters, about 10 MB, so 200 MB in all), then, while the wait lasts, the receipts of the pages still `PENDING` once a second (`DocumentReceiver.SettlePoll`). So memory holds one read's pages, not the request's.

**Reuse and the store's cost.** This is the reuse rule's one home; `DocumentReceiverTests` holds the matrix.

| The page | A submit |
|---|---|
| kept and `READ` | answered as stored whatever its age ([the ruling](../decisions.md#sources-and-list-types)); a deliberate re-read is not built |
| `REFUSED`, `FAILED`, or transient and `READ` | answered as stored when fetched within a day (`DocumentReceiver.MaxAge`), else queued again |
| `PENDING`, or no fetch time | queued: the day's job if it is there, else a new one |
| transient, past its bound | removed first, so queued as a new page |

A submit by URL makes the page kept before it is read. A stored page has at most one fetch job a UTC day (`FETCH_PAGE:<documentId>:<day>`). One request costs at most three writes whatever its number of URLs, 500 ids a statement (`DocumentStore.IdsPerStatement`), none sharing a transaction with another ([the page store's writes](pipeline-api-and-batch.md#the-page-stores-writes)); 500 stored kept `READ` pages cost one read of the bound's index and one write.

**The bank's client** (`PlatformDocuments`, `PlatformSubmission`) sends the URLs of one call in `readUrls` requests of up to 500 under one deadline, `Platform:TimeoutSeconds`, with no wait, reads the head lines alone, and asks for the pages by `getDocuments` requests of up to 500, a line at a time (`PlatformCall.SendStreamedAsync`). A wait is asked in one request only, so a wait for more than 500 distinct ids (`IPublicDocuments.MaxWaitedDocumentIds`, the port's bound on either host) or one that is not whole seconds is an `ArgumentException`.

- *Two bounds*: no line for 30 s from when the read of the next line starts (`PlatformDocuments.IdleBound`), and the whole read no longer than the wait plus `Platform:TimeoutSeconds`. A known limit: the length of one line is not bounded, so a line that never ends is cut only by the overall bound.
- *Unavailable* (`PlatformUnavailableException`): an answer that is not `application/x-ndjson`, a stream without its last line, a line that is not JSON, a transport failure, either bound passing.
- *An answer this client cannot read*, unavailable too: a line that is JSON but not the contract's: a page id not asked for or given twice, a page `PENDING`, a heartbeat or last line naming other ids than those not answered.
- **A partial read is never whole:** a page is yielded once its line is checked, but the caller acts on the set only when the read has ended with its last line, so a failure pins and settles nothing.
- *What it checks of a page* (`PlatformReadDocumentTests`, one row a rule; beside [the value checked](#the-value-checked-is-the-value-used)):
  - the page: a canonical URL that is the page id's, a judgment under the id its key gives; the fields its status needs and no others; a `contentHash` of 64 hex digits, which the bank cannot recompute; a publication date exactly when the source is not `MISSING`, 1990 or later and not after the fetch;
  - the reading against the text: names, forms, mentions, offsets, quotes, the stage's basis, the models' readout, as for a digest; the text no longer than `readText` takes, so a pinned page never makes a later `readText` fail;
  - the page assessment: only on a `READ` page; `ASSESSED` with the `tier` the fixed rule gives its category, `organised` only with `SCAM_CLAIM`, no party with `NONE`, at most 30 parties, each written in the text and none twice; `UNANSWERED` with nothing else.

  A wrong value refuses the whole answer and nothing is defaulted. The persons' keys are not taken from the platform: the client numbers them itself, so a key cannot name a list Profile or another person.

<a id="transient-bound"></a>

### The transient bound

How long a page only a grounding search submitted is held. The submitting operation alone says which a page is (`GroundingSearch` submits through a `DocumentReceiver` of its own, made `transient`): no caller states how long a page is held, and none can remove what another may be reading ([decisions: sources and list types](../decisions.md#sources-and-list-types)). **Kept wins**: a submit by URL makes a transient page kept, a search's submit of a kept page leaves it kept.

- *The rule.* A transient page is removed once its latest request (`document.last_requested_at`) is `DocumentReceiver.TransientFor`, **2 hours**, ago or more, and never while `PENDING`. Two searches that share a page move the bound for both; reading a page by its id is no request. Its `FETCH_PAGE` jobs go with it, their payload holding the URL.
- *Why 2 hours.* It is above the longest a search run can need its pages, computed in one place (`SearchOptions.LongestRun`): 90 minutes by the defaults, which are the wait (`Search:MaxWaitMinutes`, 60), 7 attempts that spend no budget (`Batch:Timeout`, 14 in all), 3 attempts whose worker died (`Batch:Lease`, 15), and the back-offs and polls. A bank host that searches does not start when its own settings come to more than the bound, and names them (`HeldDocumentsWaitTests`). The hours a search may wait for a source before any query is answered ([waiting for a source](pipeline-api-and-batch.md#the-cases-workflow)) are not in it: a page exists only from the first answer on, and from then the search no longer waits but spends its attempts. Not counted: how long a host stays down between attempts, and an attempt given back to another revision of the Case.
- *A page gone while a run still waits* is `null` in `getDocuments`, and the run counts it as [not read](external-sources.md#grounding-search-source-3): never as read, and never asked for again, since only a new, paid query could submit it.
- *What runs it.* One timer a store, and no submit: in the cloud the schedule (`POST /internal/sweep`, every five minutes, [three services](#three-services)), in one process every round of the job worker (`PageFetcher.UpkeepAsync`). Until that timer comes, a page past the bound is still answered, and a submit reuses it as one within the bound. The bucket's lifecycle rule repairs one failure in the cloud ([the platform on GCP](../plan/cloud-platform.md#state)). The bound reads through a partial index over the transient rows alone; the jobs are deleted before the page, so that a stop between leaves a page without jobs for the next removal.

### `readText`

It reads the news of the Profiles with an alert in one analysis, for their stage and for their [digests](watchlist-and-adverse-information.md#news-digest).

- **Items** (`CaseAnalyzer.NewsReadingRequests`), in this order: first each list Profile whose ADVERSE_MEDIA condition reads the stage, in the analysis's order, with all its texts in file order, since the stage is read across them and the language model's one budget is spent across the items; then, with `digestOnly: true`, every other list Profile with an alert and news, and as an item of their own each list Profile's pages that [do not name it](../domain/screening-and-sources.md#attached-urls); then every person with a readable name of every pinned page that is no Profile's news, alert or not, for the stage on a web page and with `digestOnly` on a court judgment, whose persons keep [the stage of the fetch](external-sources.md#matched-against-the-customer) ([why](../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case); [what it costs](../plan/poc-delivery-plan.md#pinned-pages-asked-without-an-alert)). A person written only in masked forms is not asked.
- **`digestOnly`** keeps the stage models off texts whose stage the bank does not need: reading them would spend the one budget, could leave an ADVERSE_MEDIA item without an answer, and so change a decision.
- **A text is named or sent** (`AskedText`). A text that is a page the bank pinned is named by its page id and `textHash`, the SHA-256 (upper-case hex) of the very string to be read: the page's text in the reading fold (`TextFolding.ForReading`), as UTF-8. Both hosts compute it by `DocumentRecord.TextHash`. It is not the page's `contentHash`, which stays the same when a page is read again by other extraction rules. Attached news without a page is sent as `text`. When the platform holds no such page, not as `READ`, or with another text, the item's line is `PAGE_NOT_HELD`, and the bank asks that item again in the same read, every text sent as pinned. The reading is checked against the pinned text either way.
- **At most 100 items** a request (`ReadTextRequest.MaxItems`), else `400` (`COUNT`). The bank splits what is more than that or than 10 MB of items (`MaxBytes`) into requests made one after another; an item above 10 MB goes alone, since one page's text may be larger and must not stop a Case, so the platform refuses by its [body limit](#operating-it) only.
- **Dates.** Each item may carry one publication date per text (null where it has none), and the request `asOf`, the analysis date: the digest resolves a written date by them. No title, publisher or key is sent; `item` is the item's place in the request, digests are in the texts' order, and the bank cites and summarises the digest itself (`NewsDigestReading.Cite`).
- **Answer.** The lines, the heartbeat and the last line are those of [the page reads](#reading-pages) (`AnswerLines`), with items for page ids. `reading`, a `NewsStageReading` (absent for `digestOnly`): stage, basis, reason codes, each reader's result, the Article 22 relevance facts. `digests`, one `NewsDigestReading` per text: `people`, `events` and, with a news model, its `model` readout with its `version`, and with a language model `articleFacts` ([article facts](watchlist-and-adverse-information.md#article-facts)). A digest is the same in both modes. One memo of the news model serves the request, so a page's text is tagged once for all its persons.
- **One item and the others.** The first questions to the language model are asked in item order against the request's one budget, a second look and then the article facts after them, so an early item cannot take the time a later item's stage needs. An item's line therefore waits for its own stage and, with a language model, for the stages of the whole request before its article facts. What an answer holds does not depend on the other items, but for two things: a stage answer can be missing once the budget is spent (it is asked again), and for a text over 4,000 characters the passages the facts are read from depend on the items that share the text in the request (they decide nothing).
- **An item that fails** is `ITEM_NOT_READ`, logged by the type of the failure alone, since a model's or a parser's message can quote the text; the others are read. In the one-application mode a news model that fails still fails the analysis.
- **What came is kept, only the rest is asked again.** The client gives each item as its line is checked. An item not read, or whose line does not bear out, makes the read [the platform unavailable](#operating-it) only after every other item was given; so does a last line with items still `pending`; a cut stream, a line that is not the contract's and either bound (`PlatformDocuments.IdleBound`; `Platform:TimeoutSeconds` over all requests of one read) end it at once. A Case analysed meanwhile uses the items read and marks the rest [not read yet](../domain/screening-and-sources.md#news-not-read-yet); its job's next attempt asks for the rest alone.
- **What a page's reading already asked is not asked again.** The event scores the news model gave while a page was read are stored with that page, and `readText` of a text named by its page takes them from there (`EventScores`; user, 2026-12-29: what is stored is taken from the store). A score depends on the model and its question alone, so it answers exactly the same mention and sentence for the same model version, whichever Case or caller asks, and anything else is asked of the model: a page stored without scores, or by another version, is read as before. The scores are in no answer, and their number is bounded by the questions a page may cost (`EventQuestions.MaxClassifications`, 1,200, and the re-asks of `EvidenceBounds`). A judgment's are not stored, since no `readText` names one. Measured on 25 public queries with the real models, one local pass each way, page reading and digest sharing the store alone (2026-12-29): every output the same, the digests' event computations 1,207 before and 2 after, the median Case 8.7 s and 7.8 s, the 95th percentile 23.4 s and 15.7 s, a page's object 7 KB and 62 KB (median).
- **Of a `readText` request the platform keeps nothing**: no store, no file, no cache, and no text, name, quote or digest in a log, trace, metric or error text.
- **The bank does not ask the same twice within an hour** (`Services/PublicTextReading/Stages/KeptReadings`, before the client). A Case is analysed when created and again when its pages, its search and its judgment lookup are in, and each analysis names all its news, so without it each text is read once an analysis, and all of them again when a job retries for one missing answer or a broken read. The bank host holds each reading as it comes, in memory, 5,000 items at most, under the [content key](#principles) of the item (6); any other value is asked. What a revision holds is taken from it before this memory is looked at, so it serves the retries of an analysis that wrote no revision, and other Cases with the same news. Not held: a news not read, a stage reader without an answer, and an item with a text without `articleFacts`, so a platform without a language model is asked each time, after a broken read too. When full, nothing more is held until an hour frees a place. For a text over 4,000 characters the passages the facts are read from depend on the items asked together, so a held item can carry other sentences than asked alone; they decide nothing. A restart of the bank host loses what is held: what no revision holds yet is asked, and paid for, again. *Known limit:* a model or rule changed on the platform reads no news a Case already holds again (user, 2026-12-31); another Case can take the earlier reading for up to an hour.
- **Refused** (`400`, `errors[]` naming the item by index): no items, an item without a text, with one given neither way or both, or without `names` (a Profile with no readable name sends an empty list), a blank name, a text over 5,242,880 characters, a `publishedOn` list of another length (`COUNT`) or with a date before 1990 or a placeholder (`RANGE`), an `asOf` before 1990.
- *Open:* whether the vendor's licence allows its text to be processed outside the bank at all is to be confirmed before this operation is used in production. How many attached items have a URL that `readUrls` could be asked by instead is not known; the in-bank tool counts it.

### `lookupPersons`

It follows [the flow A lookup](system-overview.md#the-flow-a-lookup): names find, the birth year only leaves out whom the bank's own rule would conclude `NO_MATCH`, and the answer says how many were left out. A legal person is not covered, so a request for one is refused, never answered with nobody found.

- **Complete or not.** `complete` is true exactly when `incomplete` is empty; otherwise the bank must not take a missing person as none. It speaks of the documents in the index as last read (`coverage.indexReadAt`); of news that is what was submitted by its URL and kept, never the news there is. `incomplete` (kind `LOOKUP_INCOMPLETE`) names each cause once, in this order: `MORE_PAGES`, `nextPageToken` is given; `JUDGMENTS_NOT_COLLECTED`, judgments were asked for and no day is covered; `INDEX_ROW_UNREADABLE`, a row of the index could not be read; `DOCUMENT_NOT_READ`, a document the name was found on holds no reading now; `JUDGMENTS_NOT_READ`, the coverage counts judgments not read.
- **Request.** 1 to 50 name forms of at most 200 characters; `subjectKind`, `NATURAL_PERSON` or `LEGAL_PERSON`; for a customer whose full birth date is known, the year, 1800 to this year; `sources`, `JUDGMENT`, `WEB_PAGE` or both (absent: both); `pageSize`, 1 to 100 persons (absent: 100); `pageToken`. Problems name the parameter only (`MISSING`, `COUNT`, `SIZE`, `RANGE`, `MALFORMED`). A body over 65,536 bytes is `413`: 50 forms of 200 escaped characters are 60,000.
- **Coverage.** `judgments` is `{ from, through, notRead, kinds, courts }` (`JudgmentCoverage`; the term: [judgment coverage](../domain/contexts-and-boundaries.md#terms), how it moves: [when a day is covered](external-sources.md#court-judgments-source-1)); `courts` empty is every court. `notRead` is of the whole coverage, not of the name looked up, so one judgment that stays unread makes every lookup of judgments incomplete while its day is covered. The coverage is read just before the index and kept with it, so the days named are never ones whose names the index was read too early to hold. Left out when judgments were not asked for, or no day is covered yet.
- **The next answer.** The same request with `pageToken`, a position: a document's id, how many of its persons are passed, and the instant of the reading they were counted in. The platform keeps no lookup open, so any instance answers it, at any time. An answer reads on until it meets a person it has no place for, so the one that ends the list has no token.
- **While documents change between two answers.** The order is the documents' ids'. A document read again while an answer had ended inside it is given from its first person: some can come twice, none is passed over. A document added before the position is not given, one added after it is; one removed is no longer given. **The lookup as a whole is complete when its last answer is `complete` and no answer before it names a cause other than `MORE_PAGES`**; it then misses nobody who was on a document held from the earliest `indexReadAt` of its answers to the last (the earliest, because instances' indexes differ by up to five minutes).
- **Order of refusals.** First the index: not ready is `503 LOOKUP_NOT_READY` with the body unread, since a body read before would hold the customer's name while the index loads. Then the body; then `422 LOOKUP_KIND_NOT_SUPPORTED`, before anything is searched.
- **Answer.** `person` is the person of the [document reading](#the-document-reading) with its stated values and its stage with the evidence; `document` is the document's own facts, without its text, its other persons and its events. `leftOut` counts what this answer left out for the year; the sum over a lookup's answers is an upper bound.
- **Documents read.** The index says which documents hold the name, and of which source; the persons are matched and judged on the page objects as they now stand (`PersonLookup`). An answer reads at most 500, 20 at a time and 16 at once (`CloudDocumentStore`), and then ends with a token, whatever number of persons it holds. Estimated, not measured: 500 objects take 2.5 to 5 s and cost about 0.0002 USD.
- **The index** (`PersonIndex`) is the whole `name_key` table in memory, read by `tabledata.list` a part at a time, never by a query, without the documents in `tombstone`. A lookup that finds it older than five minutes reads it anew and waits (`FreshPersonIndex`): nothing is read between requests, so `evidence-api` needs no processor there. All who wait share one read; it is given up after 60 s, below the bank's 100 s, and then the answer is `503`, never one from an index past its age. So a name written is found at the latest five minutes after its reading is stored. An unreadable row is skipped, counted in a Warning, and makes every answer from that index incomplete.
- **Its size and wait.** **22.71 bytes a row measured** on 1,000,000 invented rows, three a page (`PersonIndexMemoryTests`); reading them took **10 to 11 s measured** on a developer's machine, the network left out. With the network estimated at 5 to 15 s more, about 15 to 25 s for the first lookup in five minutes on each instance; at about 2,500,000 rows the 60 s are near. To be measured in a real project.
- *Open:* which Cases look up unasked.
- A read of the person index still unfinished after its 60 s is replaced by the next lookup, because an instance has no processor time between requests and the read may have stood still.
- The index in memory holds a 64-bit hash of each name key, so two keys can share one: a document it gives is only one to read, and a person counts only after the name is matched on the page itself.

### `searchWeb`

It serves the [grounding search](external-sources.md#grounding-search-source-3) in one call (user, 2026-12-24): the query goes in, and the results come back with the evidence of the pages kept. The platform runs the whole orchestration (`Services/Search/GroundingSearch`), the same code the bank host runs in process in the one-application mode; the queries' building, the found-page gate, the comparison and the decision never leave the bank.

- **Request.** Any one query string of at most 500 characters and how many results, 1 to 10 (`SearchWebRequest`; the bank asks 10). No Case id, search id, subject reference, purpose or trace context. A value out of bounds is `400` naming the parameter (`MISSING`, `SIZE`, `RANGE`), never its value.
- **Refusals** come before the head line and so keep their status, through `evidence-api` too: no provider `501 SEARCH_NOT_CONFIGURED`; the provider cannot answer now `503 SEARCH_UNAVAILABLE`; its quota for the platform is spent [`429 SEARCH_QUOTA_SPENT`](#a-spent-quota); it refuses the query `422 SEARCH_REJECTED`; it refuses this host `424 SEARCH_PROVIDER_FAULT` ([which answer is which](external-sources.md#the-gemini-provider)). A problem names the code only.
- **Head line.** `results`: `rank` from 1 in order; `url` the real URL after the redirect link (absent when none; cut to 2,049 characters, one over the longest page URL, so a longer one is still refused when judged again); `title` cut to 300; `unresolved`, the page problem that stopped a redirect link; `outcome` (`ALLOWED`, `NOT_ALLOWED`, `DUPLICATE_URL`, `URL_REFUSED`, `LINK_UNRESOLVED`, `NOT_SUBMITTED`, [filtering](external-sources.md#grounding-search-source-3)), and `documentId` with `ALLOWED` alone. `allowedHosts`, the allowlist in force, by which the bank's found-page gate judges the final URL. No snippet. `searchSuggestions`, the provider's HTML block as given.
- **What the bank does with it.** Its job asks each query without a wait and reads the head line alone, stores the run after each, then asks for the pages of all of them in one `getDocuments` with the job's wait. The run's `provider` is recorded as `platform`. The platform never learns which page or person resembled the customer, what the bank concluded, or that the run is over.
- **Checked before use** (`PlatformSearchTests`, one row a rule): no more results than asked for, each `rank` its place, each allowed host as `PageHosts.Entry` writes it, and every `outcome` and `documentId` exactly what `SearchFilter.Judge` gives for that answer's own results and allowlist (or `NOT_SUBMITTED` where it gives `ALLOWED`); `searchSuggestions` at most 2 MiB.
- **Retries.** A query is paid for, so none is asked twice once answered ([the job](external-sources.md#grounding-search-source-3)). An answer lost on its way, by the client's timeout or a connection cut before the head line, costs its query again.
- **Time limits.** The bank's `Platform:TimeoutSeconds`, up to the head line, must be above the platform's `Search:TimeoutSeconds` (10 s) and the 10 s the submission of the kept pages may take, so the provider's own timeout, or its paid answer, comes before the client gives up. A wait is above it all: whatever stands in front of the platform must let one answer last 300 s and more.

### The value checked is the value used

The bank's clients read an answer with one strict reading (`PlatformCall.AskAsync`: `PlatformAnswer.Read` by `PlatformJson.Wire`, its enums by `ExactEnums`), and every check after it runs on the values read, so no check can pass on one value while the reading takes another. Property names match by case; a property the type does not have is ignored, since the platform [may add one](#limits-identity-and-versions); one given twice refuses the answer, and so does one whose type is not nullable when absent or null; an enum is exactly one of its names; a number is a JSON number; no list holds a null. The refusal names the place; for an absent property, the object that lacks it. `readText`'s and a page's reading are then checked against the text the bank sent or got (`ReadingFaithfulness`):

- an item has as many digests as texts, and a reading unless it is `digestOnly`;
- every quote (an event's, a model event's, an article fact's) is a span of its text in the reading fold; every person's name, event's actor and model entity's name or form is written in it (an entity may be named by the merged masked form of one of its forms); a mention count is at least 1, a probability within [0, 1];
- every stage reader, basis, pattern, outcome and reason code is of its known set (the code catalog's check given to the client by the composition root, `PlatformReadingsConfiguration.KnownCode`, since these clients may not name the Case's catalog, `AML0008`), and a quote marked as found in the text is found there; one marked as not found is shown as the model's own.

An answer that fails any of these is refused, as [the platform unavailable](#operating-it) (`PlatformNewsStageRefusalTests`, one row a rule): a page read whole, of `readText` the one item.

**What the bank cannot check, and takes on trust.** That the text says a thing of that person:

- *Decision-bearing.* Of a `readText` reading: the `stage`, its basis and reason codes, each reader's stage, and the three Article 22 ② facts, which [weigh the AML relevance](watchlist-and-adverse-information.md#aml-relevance-of-adverse-news). Of a pinned page's person: the stage and readers, the `party` (a victim's or an official's word concludes `NOT_HIT`), `readBy`, which names belong to one person, and the page's `publishedOn` within its bounds. That is the design ([decisions: sources and list types](../decisions.md#sources-and-list-types)): the text is read once, where the models are. What protects it is the platform's [vote](watchlist-and-adverse-information.md#three-readers), where any disagreement or missing answer is `UNKNOWN`. A wrong reading can still change a condition; only a re-reading on the bank side would catch it.
- *Explanation only, from a digest*: roles, party, identifiers, whose an event is, its type, offences, dates and amounts, a model's readout and version, an article fact's kind. A digest reaches no decision (`AML0013`), so a wrong one can mislead a reader of the explanation, never change a result.

**The two name-carrying operations** send their parameters in the request body only and leave nothing in logs, traces, metrics or error texts. A lookup is answered from the index in memory, so no request to Google holds a name form or the year (`PlatformLookupApiTests`, `PlatformLookupRefusalApiTests`, `PersonalDataBoundaryTests`).

### A spent quota

`429 SEARCH_QUOTA_SPENT`, on `searchWeb` alone: the quota the search provider gives the platform, met by every caller. There is no other: the platform [limits no caller](#callers).

- **`Retry-After`** is in seconds, the provider's own handed on. When the provider gave none, or no number of seconds, the header is left out: the platform guesses no time.
- **The bank** defers the job to that time, or longer by its own pause, and spends no attempt, as long as no query of the run was answered ([waiting for a source](pipeline-api-and-batch.md#the-cases-workflow)). In the one-application mode the provider's answer does the same.
- **`readText` has none.** A language model that refuses for its quota is asked again within the call's own time, and after that its answer is missing in the item's reading ([the readers](watchlist-and-adverse-information.md#three-readers)).
- A `429` without that code came from no operation (what stands in front of the platform can answer one) and is the platform unavailable.

### Problem statuses

Every problem status an operation can answer, as its OpenAPI description declares it (`Platform/Host/OperationProblems.cs`; `PlatformRoleContractTests` holds the two equal):

| Operation | Statuses |
|---|---|
| `readText` | 400, 403, 408, 413, 415, 500 |
| `readUrls` | 400, 403, 408, 413, 415, 500, 503 |
| `getDocuments` | 400, 403, 408, 413, 415, 500 |
| `getDocument` | 400, 403, 404, 500 |
| `searchWeb` | 400, 403, 408, 413, 415, 422, 424, 429, 500, 501, 503 |
| `lookupPersons` | 400, 403, 408, 413, 415, 422, 500, 503 |

- `403` is `CALLER_NOT_ALLOWED` ([callers](#callers)). The one process never answers it but declares it, the contract being one.
- `400` is a query string too; `408` a body that arrives too slowly; `503` on `readUrls` is `search` not answering ([three services](#three-services)), and one of the causes on `searchWeb`.
- Not declared: what stands in front of the platform answers for itself (Cloud Run's `401` and `403`, a load balancer's `502`), a path or method that is no operation (`404`, `405`), and a body sent with `getDocument`.

### Request id

The rule, a fresh `X-Request-Id` on every request to the platform, derived from nothing, has its home in [contexts and boundaries](../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case); it is the one join between a bank call and the platform's record of it.

- **Made** by one handler on the platform's named HTTP client (`Infra/Platform/PlatformRequestIds`, composed in `Api/Host/PlatformReadingsConfiguration.cs`), so every client carries it without naming it. The transport does not retry: a job's retry is a new call with a new id.
- **Recorded by the bank before it is sent**: a log entry `Platform {Operation}: sending request {RequestId}` (never the path, which can hold a page id), and the tag `aml.platform.request_id` on the current span, which carries the Case id; so a call that times out after the platform did the work is still joined.
- **Recorded by the platform**: one [usage line](#usage-lines) a request when it ends (`RequestLineLogging.UseRequestLine`), and the id and the caller (`aml.platform.caller`) as tags on its request span. The header is untrusted input: anything but exactly 32 characters of `0-9a-f` given once is recorded as absent, never written to a log or tag, and refuses nothing (`RequestIdTests`).
- **The caller** is the service account (`email`) named by the token Cloud Run checked, `X-Serverless-Authorization` before `Authorization`, because Cloud Run checks the first alone when both are sent and the other could then name anybody (`Infra/GoogleCloud/CloudRunCaller`). Anything but one service account's address is recorded as absent, a person's address too, and refuses nothing. The platform does not check the signature: behind Cloud Run the caller is proven, anywhere else it is only claimed, so it decides a right on `evidence-api` alone ([callers](#callers)). That Cloud Run hands the checked header on is [Google's page](https://docs.cloud.google.com/run/docs/authenticating/service-to-service), not yet seen: at the first deployment, send both headers with two accounts and read which one the line names. On `search` the caller is `evidence-api`'s account; the request id joins its line to the system that asked.
- The id is not echoed in the answer.
- The request id's handler stands inside the identity's, so that a request for which no token could be had is not logged as sent.

### Usage lines

What each caller used, for its cost to be told: one log line for each request and one for each page fetched, and no other record. In the cloud a log sink copies them to a BigQuery table of their own ([usage](../plan/cloud-platform.md#usage)).

| Line | Written by | Units |
|---|---|---|
| `Request {Operation}: status {Status}, caller {Caller}, request id {RequestId}, name {CallerName}, units {Units}` | the service that answers the request, when it ends | what was asked for, whatever the answer: the URLs of `readUrls`, the ids of `getDocuments`, the items of `readText`, 1 for `getDocument`, `searchWeb` and `lookupPersons`; 0 for a caller refused at the door, none for a body that could not be read |
| `Work fetchPage: outcome {Outcome}, request id {RequestId}, name {CallerName}, units 1` | `acquisition`, when a page's fetch has ended | one page; the outcome is `READ` or the page's problem. An attempt that will be made again leaves none |

- **Nothing of the request is in a line**: no URL, page id, name or query. `CallerName` is the caller's name in the [settings](#callers), `Caller` its account.
- **A fetch is recorded under who caused it.** The page's task carries the name and the request id of the request that queued it (`DocumentTaskOrder.Asker`; from `evidence-api` to `search` the name travels as `X-Aml-Caller`, made from the token, never copied from the request). A page already held or already waiting is not charged to a later caller: it has the line of its own request and no fetch.
- **Without a name or an id**: the fetch of a page whose task the sweep made again, and of a judgment the [collection](../plan/cloud-platform.md#collection) asked for. A page the sweep gives up leaves no line. A task delivered twice at once can leave two.
- The one process writes the request's line, without a caller's name, and none for a fetch.

### What does not cross

What may leave the bank, and what the platform keeps: [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary); `PersonalDataBoundaryTests` holds every body to exactly the fields of the table. How the rest is kept from crossing:

- **No trace context, no cookie, no redirect followed.** `PlatformCall.Post` sets only `Accept`, the request-id handler only `X-Request-Id`, the identity handler only the host's own [token](#operating-it), and the client's handler has no header propagator: one trace id on two calls of a Case would let the platform join them. The platform starts its own trace for each request.
- **No part of the platform's own request URL is kept or returned.** A problem names the matched route's template, never the path; the request spans record neither path nor query.
- **From the platform**: no comparison, no score, no opinion on who a person is.
- **To Google's token endpoints.** With `Platform:Audience` set on the bank's cluster, the bank host also calls `sts.googleapis.com` and `iamcredentials.googleapis.com` for its token: the cluster's own token, the service account and the audience, nothing of a Case. They go through the system's proxy (`HTTPS_PROXY`) where one is set. A network policy must allow them.
- **To the telemetry exporter**, when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (`HostSetup`): the request spans with their path (`url.path`), which holds Case ids and page ids, never their query (`url.query` is removed); the span tags `aml.case_id`, `aml.revision` and `aml.case_result`; no span of an outgoing call; metrics; and log entries, none from the categories that write a URL, a query or a body.

## The document reading

One shape for every source, whichever operation produced it: the page record ([received URL](external-sources.md#received-url-source-2)) with the lineage added. `kind`, `publisher`, `masked`, an event's court and case number, a fact's `quote` beside its place, and the lineage's versions are designed; no field of the code holds them yet.

| Part | Fields |
|---|---|
| Document | `key`, `kind` (`NEWS`, `PRESS_RELEASE`, `COURT_RELEASE`, `JUDGMENT`), `url`, `finalUrl`, `publisher`, `title`, `fetchedAt`, `contentHash`, `publishedOn` with `publishedOnSource`, `status` and `problem` |
| Person, each | `personKey`, `name`, `forms[]`, `masked`, `roles[]`, `party`, `readBy`, `mentions[]` |
| Stated values, per person | `statedAge`, `statedBirthDates[]` with precision, `statedGender`, `identifiers[]` (as published, an ID number masked), `residence`, `occupation` |
| Stage, per person | `stage` and `stageBasis`, the rules' alone; what the stage models read comes with `readText` |
| AML relevance, per person | `datelineStatesJurisdiction`, `mentionsPredicateOffence`, `namedInNonPredicateConduct` |
| Events | per person and `otherEvents[]`: the step, the offence category, court and case number, dates, certainty |
| Evidence, on every fact | `quote` (the sentence), `offset`, `length` in the main text, so the Case report cites a sentence without the bank holding the whole text |
| Lineage | `pipelineVersion`, the rules' version, each model's name and version, the prompt's hash, `readAt` |
| Text | the main text, only when asked for |

- **Stated values are what the bank's identity rules compare** (`StatedAgeCheck`, `NewsStatedCheck`, the hard conflicts on stated values), with `publishedOn` as the report date ([two-year conflict on stated values](identity-adjudication.md#two-year-conflict-on-stated-values)): a reading made by one reader from the text and the Profile's names alone (`NewsStated`), never the text. Attached news is to arrive from `readText` in the same shape; today the bank still reads the stated values of attached news itself, by rules, with no model.
- **Both sides are built from one `Aml.Core`**, each from its own release: they may differ by an [addition](#limits-identity-and-versions) only.

## The fact store (BigQuery)

**State:** writing `document`, `extraction`, `person`, `event` and `name_key`, and removing a withdrawn judgment, is built (`Infra/PublicTextReading/GoogleCloud/Facts`, behind `Services/Ports/IFactStore`) and tested against a fake of the API, never against a real project; `acquisition` calls it for each kept page ([the plan](../plan/cloud-platform.md#packages-of-work)). The views are written by nothing yet. As one process the platform keeps its pages in its own SQLite file alone. Public data only; nothing of a request is stored. Nothing written is changed, and only a removal deletes: a new reading is new rows under a new `extraction_id`.

| Table | One row per | Partition, cluster |
|---|---|---|
| `document` | fetched version of a document | by `fetched_at` day; `document_key` |
| `extraction` | reading of a document version | by `read_at` day; `document_key` |
| `person` | person per extraction | by `read_at` day; `document_key` |
| `event` | event per extraction | by `read_at` day; `document_key` |
| `name_key` | name key per document | cluster `name_key` |
| `tombstone` | removed document, with when its withdrawal was fetched and why (`JUDGMENT_WITHDRAWN`) | none |

`FactTables` states each column with the value it takes, `deploy/cloud/facts.tf` its type and mode, and `FactTableSchemaTests` holds the two equal. What neither says:

- An enum is a `STRING` holding its code; a hash 64 lower-case hex digits; a date known only to its precision a `STRING` in ISO form at that precision, never a `DATE`, which would invent a month or a day.
- `REQUIRED` only for keys, the row's own time and a value the code never leaves out. Nothing has a default: a value not read stays null. A `REPEATED` column cannot be null, so a list not read and an empty list are both empty.
- A query of a partitioned table must name the days it reads (`require_partition_filter`), so none scans a whole table by accident.
- `extraction_id` is `<document_key>@<read_at>`, the instant in UTC to the microsecond. `extraction.schema_version` is the shape of these rows; the wire has no such field. A `document` row has no `PENDING`, since a fetched version never is.
- A column exists only for a value the code holds: what the [document reading](#the-document-reading) designs and no field holds yet has no column, and gets one with its value.
- **Names of people in public documents are personal data**: access to the tables is by the processing service's identity only. The columns a policy tag would restrict further are `person`'s `name`, `forms`, `stated_age`, `stated_birth_dates`, `stated_gender`, `identifiers`, `residence` and `occupation`, and `name_key.name_key`.

How the store behaves:

- **The original text is in Cloud Storage**, so facts are queried without scanning texts, and a removal deletes one object.
- **`name_key` is derived** as a reading is written, in its transaction, and is what the index of `lookupPersons` is loaded from. It finds the page and holds nothing of its persons, which a lookup judges on the page itself, so no row goes on leaving somebody out after the rule, the reader or the page has changed. One function makes the keys of a page's names and of a lookup's (`PersonKeys.Of`): each unmasked name, folded and in Traditional characters, in each order of its words, so that two names share one exactly where the bank compares them as EXACT. A change to that comparison needs the table written anew.
- **A removal** (a [judgment its source withdrew](external-sources.md#court-judgments-source-1); a takedown of a page is not built) deletes the document's rows of all five tables and writes a tombstone, in one transaction, and then the document's object goes. A lookup's index leaves out what has a tombstone. A judgment published again comes back by its next reading, which deletes the tombstone in its own transaction. **Of readings and removals the one made last holds, in whatever order they reach the store**: a reading adds nothing over a tombstone whose `removed_at` is at or after its `read_at`; a removal does nothing once the document has a later fetch. So a worker that stood still cannot bring a withdrawn judgment back.
  - *The instants* are the ends of fetches by the clock of the instance that made them; `CloudDocumentStore` keeps each at least a microsecond after the page's fetch before it, so clocks that differ do not reorder them. Only a judgment read again within the clocks' difference of its withdrawal would stay hidden until its next reading; hours lie between the two.
  - *Two transactions at the same moment* do not see each other, and to BigQuery an `INSERT` and a `DELETE` do not conflict: a late reading's rows can stay in the store beside the tombstone, found by no lookup but not deleted, or a new reading be hidden by a late removal until the next one.
- Open: how long public data is kept ([open questions](../plan/open-questions.md#external-sources)); the "current" views (which extraction of a document is current); whether the columns above get a policy tag.

### How a reading is written

`BigQueryFactStore` starts one query job (`jobs.insert`, under an id it chooses) holding one multi-statement transaction: an `INSERT … SELECT` a table, its rows a JSON array in a query parameter. No row's value is in the SQL. It then asks for the job (`jobs.get`) every 2 seconds until it ends. A lone surrogate is written as U+FFFD.

- **Whole or not there.** An error before the commit rolls every table back. Rows over 4 MB of JSON (a request may be 10 MB, and escaping can double them) go in several jobs, one after another, and the extraction's row is in the last. So **a reading is complete exactly when its `extraction` row exists**: a reader joins `person` and `event` to `extraction` by `extraction_id` and never reads them alone.
- **A repeat adds nothing.** Each insert skips a row whose number (`person_n`, `event_n`) or key the partition already holds for that document; a `name_key` row, whose table has no partition, is skipped when the document has that key from any reading; a fetched version read again adds no second `document` row.
- **One job at a time, and every delivery a real attempt.** A part has a series of job ids, `facts-<hash>-1`, `-2` and on, the hash of the reading's id and each row's table and key. BigQuery refuses an id used before and keeps the job for six months. A delivery walks the series from 1: failed, look at the next; none, start it; running, follow it; done, nothing to do. So two deliveries at once share a job, and each of the queue's five attempts either follows a job still running or runs one of its own.
- **What is still possible.** Two versions of the code side by side can write rows twice where they split the rows otherwise and run in the same moment, and so can a delivery whose job has left the history while another is running, six months on.
- **A job done counts as written for as long as BigQuery keeps it**, whatever became of its rows: after a removal the same reading appended again would not be written again; a document read anew has another id, and is.
- **A page `REFUSED` or `FAILED`** is a `document` row only; a `PENDING` one is refused.
- **A failure** is a `GoogleApiException` that quotes nothing: a job with an `errorResult` (its `errors` alone can be warnings), an answer that cannot be read, a job not ended in 10 minutes (`jobTimeoutMs`, best effort: one that runs on is followed by the next delivery). The caller (`DocumentWork`) treats every one alike: try again, and the page stays `READ` with its work marked ([the plan](../plan/cloud-platform.md#state)). That holds for a transaction conflict too: a transaction that deletes locks the whole table, and BigQuery cancels a conflicting one instead of queueing it.
- **Rights**: on the six tables `bigquery.tables.updateData` and `bigquery.tables.getData`; on the project `roles/bigquery.jobUser`. That this role may read its own jobs (`jobs.get`) is inferred: [managing jobs](https://docs.cloud.google.com/bigquery/docs/managing-jobs) says so, the role's list in [access control](https://docs.cloud.google.com/bigquery/docs/access-control) does not name the permission. To check in a real project.

Why this way, by [Google's documentation](https://docs.cloud.google.com/bigquery/docs/transactions):

| Way | Repeat | Half a reading | Removal soon after | Cost and limit |
|---|---|---|---|---|
| **`INSERT` in a transaction (chosen)** | the job id, and the insert itself looks | none within a job | at once | 10 MB at least a table read, so about 50 MB a reading at 6.25 USD a TiB, the first TiB a month free, and more as the unpartitioned `name_key` grows, which is read whole to skip a repeat; 25 statements in 10 s a table |
| `tabledata.insertAll` (or the Storage Write API over REST) | `insertId` is best effort, for a minute | each table apart, a row at a time | rows cannot be changed for 30 minutes | 0.01 USD for 200 MiB, 1 KB a row at least |
| The same by `jobs.query` | `requestId`, for 15 minutes; what a repeat of a failed request gets is not said | none within a request | at once | as chosen |
| A load job a table | the job id | each table apart | at once | free; 1,500 jobs a day a table, so 1,500 readings |
| Storage Write API over gRPC | stream offsets | each table apart | at once | needs a client library or a gRPC stack, which is not added |

A known limit: a job keeps its query parameters in BigQuery's job history for six months. It is public data and no customer's, but a removal does not reach it; to whom it shows them is to be seen in a real project.

- The reading's instant is written into the SQL as a constant and not as a parameter, because only then does BigQuery read one partition.
- A tombstone is deleted only inside an `IF EXISTS`, because a `DELETE` that removes nothing still conflicts with another document's transaction.

## Operating it

- **Time**: one overall timeout a call, `Platform:TimeoutSeconds`; its default, bounds and order against the platform's own limits: [platform settings](pipeline-api-and-batch.md#platform-settings).
- **Errors**, mapped by one code for every client (`Infra/Platform/PlatformCall`):

  | The platform | The bank |
  |---|---|
  | unreachable, past the timeout, 5xx, 401, 403, 408, a `429` that is no [spent quota](#a-spent-quota), a `200` that is not JSON, or that this client cannot read (a value missing, one it does not know, one the text does not bear out), no identity token to send | `PlatformUnavailableException`: `503 PLATFORM_UNAVAILABLE` on the page endpoints; a Case goes on without the platform and is read further later ([platform unavailable](pipeline-api-and-batch.md#durable-batch-execution)); in a job `PLATFORM_UNAVAILABLE`, retried or deferred. Not a missing model answer, since nothing was read |
  | any other refusal, a `3xx` included | a defect of the client, `PlatformRequestRejectedException`: `500`, dead-lettered at once in a job |

  An answer the client cannot read never holds a Case: the Case is analysed without it, says so, and its job asks again within its wait. The sign is `PLATFORM_UNAVAILABLE` beside a logged status of `200`: the platform has a defect, or changed by more than an [addition](#limits-identity-and-versions).

  `searchWeb`'s `422`, `424`, `429 SEARCH_QUOTA_SPENT` and `503 SEARCH_UNAVAILABLE` are the [provider's](external-sources.md#grounding-search-source-3); a `404` on `getDocument` is no such page. A news model that fails arrives as an [item not read](#readtext), where the one-application mode fails as an unexpected exception.
- **Request size**: the platform's body limit is the bank API's (`Api:MaxRequestBytes`, 100 MB), lower for `lookupPersons`. A body over it is `413` and not logged as a server error.
- **Telemetry**: the clients log the count of items or the operation, the HTTP status, the duration and the request id; the platform its request line, what the stage readers log of a missing answer (the reader, the kind of failure, the time), its job worker's ids, counts and error codes, and a news model's failure. Neither logs a request body, a name, a text, a quote, a digest, a query or a URL (`RequestLoggingTests`, at Trace).
- **Request-line logging is off on both hosts.** The framework categories that write a request's path, query or body are kept above the level they write it at, for every provider (`Hosting/Host/RequestLineLogging.cs`): `Microsoft.AspNetCore.Hosting.Diagnostics` is off, since while it is enabled at any level it also begins the log scope whose `RequestPath` every line would carry; `HttpLoggingMiddleware`, `DfaMatcher`, `Kestrel.BadRequests` and `RequestDelegateFactory` are at Warning. A setting that turns any of them back on stops the start with a message naming the categories (`RequestLineLogging.ThrowIfOn`). The check runs once, so neither host's logging settings are to be reloaded at run time.
- Every named `HttpClient` that calls the platform, `search`, Google, Gemini or the judgment source is registered with `RemoveAllLoggers`, because the client factory's own log lines write the URL, which can name a page, an object, an audience or a redirect link; a new client needs the same.
- The Windows event log provider has a filter rule of its own that outranks a rule for every provider, so each silenced category is silenced for it by name as well.

### Three services

With `Platform:Role` the platform is three services ([the plan](../plan/cloud-platform.md#services)) with the pages in Cloud Storage and no database file, job table or job worker; unset, it is one process. The bank sees one contract either way: `evidence-api` serves all of it and adds `lookupPersons`, which needs the fact store (`PlatformRolesTests`, `PlatformRoleContractTests`).

- **What `evidence-api` asks of `search`.** The public operations are one code in both forms, over the ports `IDocumentSubmission` and `IGroundingSearch`. The one process composes them in process; `evidence-api` composes the bank's own clients of them (`Roles/SearchClients.cs`) on `POST /internal/documents` and `POST /internal/searches`, which take the public operations' body and answer the head line's JSON at once; it then waits for the pages and streams them itself from the bucket. It checks the request before `search` is asked, and sends on only the URLs, or the query and the count, with a well-formed request id, the [caller's name](#callers) and this service's own identity token; nothing of either body is logged.
- **When `search` does not answer** within `Platform:TimeoutSeconds`, cannot be reached, or no token can be had, the answer is `503 PLATFORM_UNAVAILABLE` and a warning is logged. The provider's `422`, `424`, `429 SEARCH_QUOTA_SPENT` with its `Retry-After`, and `503 SEARCH_UNAVAILABLE` keep their status and code. Any other answer that is not a head line (a `401`, `403`, `404`, a redirect, a proxy's page) is `503` too: passed on, the bank would take it for its request refused and dead-letter it at once.
- **How long an answer may last.** A stream lasts its wait, at most 300 s, after the submit and the head line, so `evidence-api`'s Cloud Run `timeout` is 450 s (`deploy/cloud/bank-api.tf`). That the load balancer lets a quiet stream with a heartbeat every 10 s last this long is to be checked at the first deployment; an answer cut off all the same is gone on with by `getDocuments`.
- **What is not the bank's.** `POST /internal/documents` and `POST /internal/searches` (`search`, called by `evidence-api`), `POST /internal/tasks/document` (`acquisition`, called by the two queues), `POST /internal/sweep` and `POST /internal/collection` (`search`, called by the schedules) are in no OpenAPI document. Cloud Run's IAM checks their caller; the code does not check it again.
- **Health.** `/health` answers whenever the process can serve and asks the storage nothing: restarting every instance would not mend an outage of it.
- **Stopping.** Cloud Run kills an instance 10 s after it is told to stop; requests under way have 8 s. `acquisition` cuts its page's work off at once and answers `503`, and the queue's next attempt goes on where it stood. A stream cut off ends without its last line.
- **Telemetry** is the one process's: a page task's attempt counts in `aml.job.attempts` as a `FETCH_PAGE` job's does (`RELEASED` when the instance stops), and a page the sweep fails is a `DEAD_LETTER` with `LEASE_EXPIRED`.

### Callers

Who calls and what it may do: in the settings, never in a request (`Platform/Host/Callers.cs`, `CallerChecks.cs`; the [settings](../plan/cloud-platform.md#callers)). `evidence-api` starts only with at least one caller, all of them well formed. The one process has no proven caller, so it takes no such settings and does not start with them.

- **Refused**, as `403 CALLER_NOT_ALLOWED`: a token of no configured account, and an operation the caller was not given, before the body is read; `includeText: true` from a caller without the right to texts, once the body is read and before anything is done. The answer says neither who called nor which right is missing. `/health` and `/openapi/v1.json` ask for no right.
- **To the bank host** the `403` is its identity refused, so the platform unavailable: its jobs wait, and nothing is dead-lettered at once.
- **Nothing limits a caller, and none goes before another** (user, 2026-12-29; [the ruling](../decisions.md#business-api-data-and-case-report)). One queue serves all, first come first served, so one caller can use up the search provider's quota, or the instances, for the rest. The [usage lines](#usage-lines) show who used what.

### An Agent as a caller

An Agent calls the same operations as any system, by what the OpenAPI document (`/openapi/v1.json`) says of them: each has an `operationId`, a description that begins with when to use it, a request schema with its required fields and limits, and problems whose `fix` says what to send instead. There is no server or protocol for Agents.

- **Its identity** is a service account of its own, not the bank host's and not a person's.
- **To start with** it gets `readUrls`, `getDocument` and `getDocuments`, without `PageText`. Not `readText`, which reads a list Profile's news and answers as a stream only. `lookupPersons` and `searchWeb` carry a person's name out of the bank's side, so they need a decision of the bank for that Agent.
- **Why no page text.** A public page's text is untrusted: handed to a model, a sentence in it can pass for an instruction. The evidence has the persons, values and events; short quotes and titles in it come from the page too and are data, never instructions.
- **The order of calls for one URL**, each answered as plain JSON:
  1. `readUrls` with `{"urls": ["…"]}` and `Accept: application/json`: the head alone, with the page's `documentId` and `status`, or the `rule` its URL breaks.
  2. `getDocument` with that id, again after some seconds while `status` is `PENDING`.
  3. `READ` has the evidence. `REFUSED` and `FAILED` have a `problem`, and the same URL sent again within a day gets the same answer.
- **`getDocuments`** is for many pages and answers as lines (`application/x-ndjson`) only; a client that reads whole JSON alone uses `getDocument` for each.

### Limits, identity and versions

- **Identity of the caller**: the bank's connector authenticates as one service identity over TLS; there is no per-user identity on the platform, since it knows no user.
  - *Sent (built, never run against Google).* With `Platform:Audience` set, every request of the bank's clients carries `Authorization: Bearer <identity token>`: a Google-signed token for that audience, naming the bank host's service account and nothing of a user, a Case or a person (`PlatformIdentity`). Unset, no such header is sent (the compose file). An audience with a `Platform:Url` that is not `https` stops the start.
  - *Where the token comes from* (`Infra/GoogleCloud`, settings in [the platform on GCP](../plan/cloud-platform.md#settings)). On the bank's cluster, workload identity federation: the cluster's projected token is exchanged for a federated token, which asks for the service account's identity token. On Google Cloud, the metadata server, never through a proxy. No key is stored on either. A token is kept until three minutes before it expires, asked for once however many calls wait for it, and never in a log or an exception's text.
  - *No token, or the platform's `401` and `403`*, counts as the platform unavailable: a right just granted takes minutes to reach Cloud Run, so a retry can cure it. The bank logs a warning that names the cause, so it does not read as an outage; an operator then checks `Platform:Audience` and the service account's right to invoke, and resumes the Cases that ended without the platform.
  - *Checked.* Cloud Run checks the token before the request reaches the platform; the platform itself checks only [what its caller may do](#callers). Where nothing in front of it does, `readUrls` makes the platform fetch any public URL any caller sends, so it must then be reachable by the bank host only: the compose file publishes no port for it.
- **Before a second system calls the platform** ([the ruling](../decisions.md#business-api-data-and-case-report)): an entry of its own in [`other_callers`](../plan/cloud-platform.md#callers), with a service account that is never the bank host's and the operations it needs; for `lookupPersons` and `searchWeb`, which carry a person's name, a decision of the bank for that caller. And first the check of [which token header Cloud Run hands on](#request-id): until it is seen, a second system that may invoke the service could name itself the bank host in the other header. None of it changes the contract.
- **Versions**: the path alone carries the version; no request, answer or line says one. Within `/v1` there are only additions; anything else is `/v2`, served beside `/v1` until the last caller has moved.
  - *An addition*: a new operation; a new optional request field, whose absence means what it meant before; a new field in an answer or a line, at any depth, which changes the meaning of no other and holds no `null` in a list; a new code on a problem status the operation already declares.
  - *Not an addition*: a field removed, renamed, of another type or meaning, or left out where it was always given; a new value of a field with a closed set of values, since the bank refuses an answer with a value it does not know; a new kind of line in a stream; a new problem status, since the bank takes a `4xx` it does not know for a defect of its own; a request refused that was accepted.
  - *Which is released first*: either, but for one case. A request field the platform does not know is refused, so the platform goes before a caller that sends a new one.
- **Idempotency**: `readUrls` is idempotent by each page's key and day; `searchWeb` keeps nothing of the query, so asking it again asks the provider again.
- An HTTP client that carries a credential (a Google token, the judgment source's account) follows no redirect, because a redirect would hand the credential to another host.
- The three minutes a token is dropped before its expiry must stay under five, because the metadata server gives a new token only in the last five minutes and before that returns the one it holds.
- The request to `sts.googleapis.com` carries no `Authorization` header, which the token exchange may refuse.
- The cluster's projected token is read from its file at every exchange and never kept, because the cluster replaces the file before the token expires.
- Work that several callers wait for (a Google token, the judgment source's `Auth`, the read of the person index) runs under its own time limit and under no caller's cancellation, so one caller that goes away does not fail the others.
