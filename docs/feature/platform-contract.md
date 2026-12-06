# Platform Contract

What the bank's KYC system asks the cloud public-data platform, what it gets back, and how the platform keeps what it read. Where each part runs and why: [deployment](system-overview.md#deployment). What may leave the bank: [personal data boundary](system-overview.md#personal-data-boundary). This document is the contract between the two; the rules that read a text stay in [external sources](external-sources.md) and [watchlist and adverse information](watchlist-and-adverse-information.md).

**State: `readText`, `readUrl` and `getDocument` are built; the rest is designed, not built.** The platform's host is `src/Aml.Platform`. The bank side's clients are `Infra/Platform/PlatformNewsStageReadings`, an implementation of the port a Case's analysis takes the stage readings of its attached news through (`Screening/INewsStageReadings`), and `Infra/Platform/PlatformDocuments`, of the port the bank side takes received pages through (`Pages/IReceivedPages`). The bank host uses both when `Platform:Url` is set ([settings](pipeline-api-and-batch.md#platform-settings)); unset, the default, it runs the stage readers in its own process (`InProcessNewsStageReadings`), builds the digests of attached news itself and fetches, reads and keeps received pages itself (`PageService`), the one-application mode ([where the page lives](external-sources.md#where-the-page-lives)). Both hosts compose the job worker and the database with its health check alike (`Aml.Hosting`), and the stage readers, the news models and the page reading too wherever they run: on the platform, and on the bank host only without `Platform:Url`. In the split no public text is read on the bank host: the stage and the digests of attached news come from `readText`, a received page from `getDocument`. The key of `readUrl` and `getDocument` is the `WEB:` [document key](#document-keys), the page id. Everything here may still change before launch.

## Principles

1. **The platform only answers.** It never calls the bank, holds no Case id, no customer record and no result ([the split](system-overview.md#the-split)).
2. **A request is keyed by a document, not by a person** (user, 2026-12-05). The two operations that cannot work without the customer's name, the lookup of collected judgments and the keyword search, are the two exits of the personal data boundary and the only ones; nothing else of the customer is ever a key or a parameter.
3. **The bank compares facts, it does not read text.** Every text is read on the platform, once, into one shape, the [document reading](#the-document-reading). The bank's rules compare the stated values in it with the customer's and never parse a public text themselves.
4. **Every fact carries its evidence**: the sentence it rests on and its place in the text. A fact that cannot be tied to the text is marked, not dropped and not repaired.
5. **Missing stays missing.** A reader that gave no answer, a date not stated, a stage not agreed: each is a named finding in the reading, never a default value.
6. **A reading is reproducible.** It names the versions that produced it; the bank pins the reading a Case revision used with the Case, so a re-analysis never asks the platform again.

## Document keys

| Namespace | Key | For |
|---|---|---|
| `WEB:` | SHA-256 of the canonical URL, all 64 hex digits | a web page or PDF |
| `JY:` | the judgment's id on the Judicial Yuan open-data platform | a court judgment |
| `TXT:` | SHA-256 of the text as sent (UTF-8) | a text the bank holds without a usable URL |

- The canonical URL is `Core/Pages/PageUrl.Canonical`: lower-case scheme and host, no default port, no fragment, no `utm_*` parameter. The `WEB:` key is the page id (`PageUrl.PageId`): the whole hash in lower case, since the platform keeps documents for every caller over years and a shortened hash would collide first.
- A hash of a URL hides nothing: a URL is public and anyone can hash it. The key is allowed because a URL is not sensitive, not because it is hashed. A customer's identifier is never hashed into a key, as its space is small enough to reverse.
- A judgment is keyed by the court's own id, not by a URL: the site's addresses have changed, the id has not.
- Every document also has a `contentHash` (SHA-256 of the main text after the [reading fold](extraction-and-normalization.md#text-cleaning) with white space removed). The same article under several URLs is read once; it is a stored column, not a key the bank asks by. Designed: the PoC's `contentHash` is the SHA-256 of the fetched body, so the same article under two URLs is not yet recognised as one.
- A person in a document is `<document key>-<n>`, as `WEB:<pageId>-<n>` is today.

## Operations

All under the service API, the platform's only door. JSON; errors as RFC 9457 with the codes of [errors](pipeline-api-and-batch.md#errors).

| Operation | Request | Carries from the bank | Answer | Kept by the platform |
|---|---|---|---|---|
| `readUrl` (built) | `POST /v1/documents` `{ url }` | a URL | `200` `{ schemaVersion, document }` with the page when its outcome was fetched within a day, else `202` with the page `PENDING` and `Location: /v1/documents/{pageId}` | the URL, the page and its reading, and the fetch job |
| `getDocument` (built) | `GET /v1/documents/{pageId}` | a page id | `200` `{ schemaVersion, document }` with the page in full, or `404` | nothing new |
| `readText` (built) | `POST /v1/readings` `{ items: [{ texts[], names[], publishedOn[]?, digestOnly? }], asOf? }` | list data and public text: each hit Profile's attached news texts (a received page's text for a page person), its names, each text's publication date, and the analysis date | `200` `{ schemaVersion, readings[], digests[][] }`, per item in the items' order: its stage reading (null when `digestOnly`) and the digest reading of each text | nothing |
| `lookupPersons` | `POST /v1/lookups` `{ nameForms[], birthYear? }` | **the customer's name forms and birth year** | persons with their documents, and how many were left out | nothing |
| `searchWeb` | `POST /v1/searches` `{ nameForms[], keywordLists[] }`, then `GET /v1/searches/{id}` | **the customer's name forms** | readings of the pages found | the request until fetched, at most a day |

- **`readUrl` and `getDocument`** serve the bank's `POST /api/pages` and `GET /api/pages/{pageId}` and the pinning of the pages a Case names ([where the page lives](external-sources.md#where-the-page-lives)). `readUrl` takes `{ "url": "…" }`, the URL in the body only (the platform refuses a query string on its own URLs), checks it by the rules of `POST /api/pages` (`PageUrl.Read`: `400 INVALID_REQUEST` with `errors[]` `{ parameter: "url", rule }`, naming the rule, never the URL), and runs `PageService.SubmitAsync`: a page whose stored outcome was fetched within a day is `200`; otherwise the page is marked `PENDING` with a `FETCH_PAGE` job queued in the same transaction, `202` with `Location: /v1/documents/{pageId}`. `202` comes only with a page still `PENDING`: when the day's job has stored its outcome since the page was read, that outcome is answered `200` as stored. The platform's own worker runs the job with the bank host's retries, deadline, dead letter and shutdown (`JobWorker`, `BatchService`), and runs nothing else. `getDocument` validates `pageId` as 64 lower-case hex digits before anything else; any other path segment, and a page not kept, is `404` naming the route template only. Both answer `{ schemaVersion: 1, document }`, the page record as stored (text, persons, stated values, events, readers) with no `jobId` or `batchId`: the job ran on the platform and its ids mean nothing to the bank's job table, so the bank API answers them `null` in this mode. There is no `view`: the bank host is the only caller and trims for its own callers (`PageReadings.Summary`). The bank's client checks every answer before use: `schemaVersion` 1, the page id the one asked for (for `readUrl`, the id of the URL sent), a known status, `requestedAt`; a `READ` page with its text, content hash, fetch time and persons, each person with its key, name, a known stage, `readBy` and its lists; a `REFUSED` or `FAILED` page with its problem and fetch time; `200` with a page not `PENDING` and `202` with one that is. It then reads the page strictly and checks the page itself: every enum (`status`, `stage`, `readBy`, `publishedOnSource` and the rest) exactly one of its names, never a number, a numeral or a comma list of names; no `null` or other entry in a list (`forms`, `roles`, `stageReasonCodes` …); `url` canonical (`PageUrl.Read` returns it unchanged) and the URL of the page id asked for; `contentHash` 64 lower-case hex digits (a SHA-256 of the fetched body, which the bank cannot recompute, since it never sees those bytes); a `READ` page with `publishedOnSource` and a `publishedOn` exactly when the source is not `MISSING`, any other page with neither. A missing or unknown value refuses the whole answer (`InvalidDataException`); nothing is defaulted. A `404` on `getDocument` is no such page, not a refusal; a page id of another shape is not sent at all.
- **`readText`** reads the news of the hit Profiles of one analysis of a Case, for their stage and for their [digests](watchlist-and-adverse-information.md#news-digest): one item per Profile, with all of its texts in file order, since the stage is read across them (items that differ, the second look), and the Profile's names. The items of one request are one analysis's requests (`CaseAnalyzer.NewsReadingRequests`), read in one call: first each list Profile whose ADVERSE_MEDIA condition reads the stage (`CaseAnalyzer.StageReadingRequests`), in the analysis's order, so the language model's single budget is spent across them and its questions are asked in item order, exactly as in the one-application mode; then, with `digestOnly: true`, every other hit list Profile with news (no ADVERSE_MEDIA condition reads it), in hit order; then, with `digestOnly: true`, for every pinned page with at least one hit person, every person of that page in the page's order, hit or not, each with the page's text, that person's names as the platform read them and the page's publication date, under its `WEB:` key, so that the items of a page are a function of the page alone and do not show which of its persons resembled the customer ([personal data boundary](system-overview.md#personal-data-boundary)); a `digestOnly` item's texts are read for their digests only, so no stage model is asked about them. No Profile is asked twice. The platform reads the digests on the pool while the stage readings are awaited, with one memo of the news model for the request (a page's text is tagged once for all its persons); a cancelled request or a failed stage reading stops them. Each item may carry `publishedOn`, one publication date per text (null where a text has none; left out when none has one), and the request `asOf`, the analysis date: the digest resolves a written date by them (a written year bounded by the publication year, else by the analysis year). Nothing else of a news item is sent: its title and publisher only make the digest's summary, which the bank writes itself, as it sets the citation (`S#`), a reference of its own. The answer is synchronous: `200` with `schemaVersion` (2), `readings`, one `NewsStageReading` per item (stage, basis, reason codes, each reader's result, the Article 22 relevance facts; `null` for a `digestOnly` item), and `digests`, per item one `NewsDigestReading` per text in the texts' order (`people`, `events` and, when the platform has a news model, its `model` readout with its `version`), serialised as the Case's JSON (`CaseJson`). The digest reading is what `NewsDigests.ReadDigest` reads from the text, the Profile's names, the publication date and the analysis date, with the platform's news model if one is configured (`NewsModels:Directory` on the platform), by the rules alone if not; the bank cites and summarises it (`NewsDigests.Cite`), so a digest is the same in both modes, and the lineage's `newsModelVersion` is the version the readouts carry. There is no key in the request: the client matches readings and digests to its Profiles by position. It is the list vendor's text, so the platform keeps nothing of the request: no store, no file, no cache, and no text, name, quote or digest in a log, trace, metric or error text. A news model that fails fails the request (`500`), as it fails the analysis in the one-application mode; the bank sees the platform unavailable (below). A request with no items, an item without a text or without its `names` (a Profile with no readable name sends an empty list), a blank name, a text longer than the longest file a Case accepts (5 MB, counted in characters), a `publishedOn` list of another length than its texts (`COUNT`) or holding a date that is no real publication date (before 1990 or a placeholder, `RANGE`: the bank never sends one, since a Case's and a page's are dropped then, and a relative date such as 去年 could not be counted back from year 1) is `400 INVALID_REQUEST`, `errors[]` naming the item by index, and so is an `asOf` before 1990 (`RANGE`). The endpoint reads the body itself: a body that does not parse is `400 INVALID_REQUEST` with a fixed detail, never a parser's message, which would quote a character of the text and its path, and nothing of it is logged; a body that is not `application/json` is `415`. Whether the vendor's licence allows the text to be processed outside the bank at all is to be confirmed before this operation is used in production. A news item that has a URL the platform may fetch could be asked by `readUrl` instead; how many attached items have one is not known and is counted by the in-bank tool.
- **`lookupPersons`** follows [the flow A lookup](system-overview.md#the-flow-a-lookup): names find, the birth year only leaves out whom the bank's own rule would conclude `NO_MATCH`, and the answer says how many were left out. At most 100 persons are returned, with `truncated` when there were more, as the list search does.
- **`searchWeb`** follows [grounding search](external-sources.md#grounding-search-source-3): the platform runs the queries, reads the allowed pages found and returns their readings without storing them. The search id is random, never derived from a name.
- **The value checked is the value used.** Both clients read an answer with one strict reading (`PlatformCall.Wire`): property names match by case and a property the type does not have refuses the answer, so a key in another casing (`Model` for `model`) is neither read nor taken as an absent optional field; a property given twice refuses the answer; an enum is exactly one of its names; a number is a JSON number, never a quoted numeral. Both clients write their requests as UTF-8 JSON without escaping non-ASCII text (`PlatformCall.Outbound`). The field checks above run on the same JSON, so no check can pass on one value while the reading takes another. The `readText` client also walks the whole answer against its types before reading it (`PlatformCall.Absent`): every property whose type is not nullable (of a reading, a digest, a person, an identifier, an event, a model's entity and event, a date) present and not null, and no key given again in another casing. It then refuses the answer when the count of readings or of digest lists is not the count of items, the count of digests of an item is not the count of its texts, a reading is given for a `digestOnly` item or missing for another, a list holds a `null` entry, a date is out of its range, or a quote (an event's, a model event's) is empty or not a span of the text the bank sent at that item and place, read in the reading fold the digest reads (an event's quote cut at its limit ends with `…`); a person's name, an event's actor, a model entity's name or one of its other forms is not written in that text (ignoring case, as the digest matches a Profile name; an entity may be named by the merged masked form of one of its forms, 王○○ for 王OO); a person's or an entity's mention count is below 1; or a model event's probability is outside [0, 1]. A digest holds no offsets: its quotes are the positions it states. An answer that fails any of these is refused whole (`InvalidDataException`; `PlatformNewsStageReadingsTests`, one row a rule).
- **What the bank cannot check of a digest.** It can check that a quote and a name are in the text it sent, not that they are attached to the right person, event, date or finality: a person's roles, match kind (`PROFILE_NAME`, alias) and identifiers, which person an event or a model entity belongs to, an event's type, certainty, finality, offences and date, an entity's `organisation` and `profileName` flags and its events' types, and the model's `version` are taken as the platform states them; only a re-reading of the text with the same rules and model would show them, which is the work the split moves to the platform. A digest is explanation only and reaches no decision: `CaseService` gives `CaseAnalyzer.Analyze` the stage readings alone, and no deciding code names a digest (`AnalysisReadsNoDigestTests`), so a wrong digest can mislead a reader of the explanation, never change a Case's result.
- **The two name-carrying operations** send their parameters in the request body only, are answered by a serving copy of the name index that keeps no query history, and leave nothing in logs, traces, metrics or error texts; an architecture test on the platform's code holds this. Whether BigQuery's job history would hold a lookup's parameter values is to be measured before the build; the serving copy is the design either way, since a lookup also needs an answer in well under a second.

### What does not cross

- From the bank: only what the table lists. No Case id, job id, Profile id, `subjectRef`, full birth date, identifier, address or result. A request's only correlation value is the W3C `traceparent` of the bank's current span; no baggage and no span tag (`aml.case_id`) is sent: the client sets `traceparent` itself and its handler propagates nothing else. The client's handler keeps and sends no cookie, so nothing set in front of the platform ties one Case's request to the next, and follows no redirect.
- From the bank's page operations: the URL in the body of `readUrl` and the page id in the path of `getDocument`, nothing else; never which Case or customer named the page. The URL, the page and its reading are public data and are kept, by design; `readText` keeps nothing.
- From any caller to the platform: no part of the platform's own request URL is kept or returned. A request with a query string is refused (`400 INVALID_REQUEST`, fixed detail) before anything is read; a problem response names the matched route's template, never the request's path; the request spans record neither path nor query.
- From the platform: no comparison, no score, no opinion on who a person is.
- The bank host's other configured outbound destination is the telemetry exporter, when `OTEL_EXPORTER_OTLP_ENDPOINT` is set (`HostSetup`): a network policy that lets the bank host reach only the platform must allow it as well, or leave it unset. What would be exported today: the request spans with their path (`url.path`), which holds Case ids and page ids (`/api/cases/{caseId}`, `/api/pages/{pageId}`); the span tags `aml.case_id`, `aml.revision`, `aml.case_result` and `aml.view`; the host's metrics; and its log entries.

## The document reading

One shape for every source, whichever operation produced it. It is the PoC's page record ([received URL](external-sources.md#received-url-source-2)) with the lineage added.

| Part | Fields |
|---|---|
| Document | `key`, `kind` (`NEWS`, `PRESS_RELEASE`, `COURT_RELEASE`, `JUDGMENT`), `url`, `finalUrl`, `publisher`, `title`, `fetchedAt`, `contentHash`, `publishedOn` with `publishedOnSource` (`METADATA`, `TEXT`, `UPDATE_DATE`, `MISSING`), `status` (`PENDING`, `READ`, `REFUSED`, `FAILED`) and `problem` |
| Person, each | `personKey`, `name`, `forms[]`, `masked`, `roles[]`, `party`, `readBy` (`RULE_READ`, `MODEL_READ`), `mentions[]` |
| Stated values, per person | `statedAge`, `statedBirthDates[]` with precision, `statedGender`, `identifiers[]` (as published, an ID number masked), `residence`, `occupation`; each with its evidence |
| Stage, per person | `stage`, `stageBasis`, `stageReasonCodes[]`, and `stageReaders[]`: each reader's own answer and quote |
| AML relevance, per person | `datelineStatesJurisdiction`, `mentionsPredicateOffence`, `namedInNonPredicateConduct`: the three facts [Article 22 ②](watchlist-and-adverse-information.md#aml-relevance-of-adverse-news) weighs with the Profile's risk categories and allegation countries |
| Events | per person and `otherEvents[]`: the step, the offence category, court and case number, dates, certainty; each with its evidence |
| Evidence, on every fact | `quote` (the sentence), `offset`, `length` in the main text |
| Lineage | `schemaVersion`, `pipelineVersion`, the rules' version, each model's name and version, the prompt's hash, `readAt` |
| Text | the main text, in `view=full` only |

- **An undecided stage is shown, not hidden.** Where the readers do not agree the stage is `UNKNOWN` with its code, and `stageReaders[]` gives each reader's answer with its quote for the reviewer ([three readers](watchlist-and-adverse-information.md#three-readers)). A missing answer is `STAGE_READER_NO_ANSWER`.
- **Stated values are what the bank's identity rules compare.** Those rules (`StatedAgeCheck`, `NewsStatedCheck`, the hard conflicts on stated values) compare a reading made by one reader from the text and the Profile's names alone (`NewsStated`), never the text; in the PoC that reader runs in the same process. In the split they take `statedAge`, `statedBirthDates`, `statedGender` and `identifiers` from the reading, with `publishedOn` as the report date, under the same conditions ([two-year conflict on stated values](identity-adjudication.md#two-year-conflict-on-stated-values)). Attached news is to arrive from `readText` in the same shape, so one rule serves every source; today `readText` answers the stage reading and the digests, and the bank still reads the stated values of attached news itself (by rules, with no model).
- **The quote travels with the fact**, so the workbook cites a sentence without the bank holding the whole text. The full text is public data and may be asked for (`view=full`) where a reviewer wants the page.
- **Both sides are built from one `Aml.Core`.** The platform reads with it, the bank compares with it, and the reading's `schemaVersion` says which shape was written; the bank refuses a reading newer than it knows.

## The fact store (BigQuery)

Designed, not built: the PoC's platform keeps its pages in its own SQLite file, one `web_page` row per page overwritten by each fetch ([persistence](pipeline-api-and-batch.md#persistence)). Public data only. Append-only: a new reading of a document is new rows under a new `extraction_id`, and a view per table shows the current one. Nothing of a request is stored.

| Table | One row per | Partition, cluster |
|---|---|---|
| `document` | fetched version of a document | by `fetched_at` day; `document_key` |
| `extraction` | reading of a document version | by `read_at` day; `document_key` |
| `person` | person per extraction | by `read_at` day; `document_key` |
| `event` | event per extraction | by `read_at` day; `document_key` |
| `name_key` | name key per person of the current extraction | cluster `name_key` |
| `tombstone` | removed document | none |

The columns of each table follow, in their order; `deploy/cloud/main.tf` defines the tables with the same columns, types and modes. Each type is the one the field it stores has in the code (`Core/Pages/PageReading.cs`: `PageRecord`, `PagePerson`, `PageIdentifier`, `PageEvent`; `NewsEvent`; `StageReaderResult`), or, where the code has no such field yet, the one [the document reading](#the-document-reading) gives it. An enum is a `STRING` holding its code (`EnumCodes.Code`: `READ`, `RULE_READ` …); a hash is a `STRING` of 64 lower-case hex digits; a date known only to its precision is a `STRING` in ISO form at that precision (`YYYY`, `YYYY-MM` or `YYYY-MM-DD`, `PartialDate.ToString`, as the platform's `web_page.published_on` stores it), never a `DATE`, which would invent a month or a day. `REQUIRED` only for keys, the row's own time and a value the code never leaves out; every other column is `NULLABLE` or `REPEATED`, and nothing has a default: a value not read stays null. A `REPEATED` column cannot be null, so a list not read and an empty list are both empty. Columns marked *(tag)* are the name and stated-value columns that would carry a policy tag.

**`document`** (14 columns)

| Column | Type | Mode | Holds | From |
|---|---|---|---|---|
| `document_key` | `STRING` | `REQUIRED` | the [document key](#document-keys) with its namespace | `PageRecord.PageId` as `WEB:<pageId>` |
| `kind` | `STRING` | `NULLABLE` | `NEWS`, `PRESS_RELEASE`, `COURT_RELEASE` or `JUDGMENT` | the reading's `kind`; no code field yet |
| `url` | `STRING` | `NULLABLE` | the canonical URL; null for a `TXT:` document | `PageRecord.Url` |
| `final_url` | `STRING` | `NULLABLE` | the URL after redirects | `PageRecord.FinalUrl` |
| `publisher` | `STRING` | `NULLABLE` | the publisher's name | the reading's `publisher`; no code field yet |
| `title` | `STRING` | `NULLABLE` | the title | `PageRecord.Title` |
| `fetched_at` | `TIMESTAMP` | `REQUIRED` | when this version was fetched; the partition column | `PageRecord.FetchedAt` (`DateTimeOffset`) |
| `content_hash` | `STRING` | `NULLABLE` | 64 lower-case hex; null when nothing was received | `PageRecord.ContentHash` |
| `text_uri` | `STRING` | `NULLABLE` | the Cloud Storage object of the main text; null with no text | the store's own |
| `published_on` | `STRING` | `NULLABLE` | the publication date in ISO form at its precision; null when `MISSING` | `PageRecord.PublishedOn` (`PartialDate`) |
| `published_on_precision` | `STRING` | `NULLABLE` | `YEAR`, `MONTH` or `DAY`; null with `published_on` | `PartialDate.Precision` (`DatePrecision`) |
| `published_on_source` | `STRING` | `NULLABLE` | `METADATA`, `TEXT`, `UPDATE_DATE` or `MISSING`; null for a page not `READ` | `PageRecord.PublishedOnSource` (`PublicationSource`) |
| `status` | `STRING` | `REQUIRED` | `READ`, `REFUSED` or `FAILED` (a fetched version is never `PENDING`) | `PageRecord.Status` (`PageStatus`) |
| `problem` | `STRING` | `NULLABLE` | a `PAGE_PROBLEM` code when `REFUSED` or `FAILED` | `PageRecord.Problem` |

**`extraction`** (10 columns)

| Column | Type | Mode | Holds | From |
|---|---|---|---|---|
| `extraction_id` | `STRING` | `REQUIRED` | the id of this reading, written by the store | the store's own; no code yet |
| `document_key` | `STRING` | `REQUIRED` | the document read | as in `document` |
| `content_hash` | `STRING` | `REQUIRED` | the version read, 64 lower-case hex | `PageRecord.ContentHash` of a `READ` page, which the bank's client refuses without one |
| `schema_version` | `INTEGER` | `REQUIRED` | the reading's shape (1 today) | `schemaVersion`, which the bank refuses a reading without |
| `pipeline_version` | `STRING` | `NULLABLE` | the version of the reading code | the reading's lineage; no code field yet |
| `rules_version` | `STRING` | `NULLABLE` | the version of the rules | the reading's lineage; no code field yet |
| `models` | `RECORD` | `REPEATED` | each model used: `name` `STRING`, `version` `STRING`, both `NULLABLE` | the reading's lineage; no code field yet |
| `prompt_hash` | `STRING` | `NULLABLE` | 64 lower-case hex; null with no language model | the reading's lineage; no code field yet |
| `read_at` | `TIMESTAMP` | `REQUIRED` | when the reading was made; the partition column | the reading's `readAt` |
| `findings` | `STRING` | `REPEATED` | codes of `GET /api/codes` naming what is missing or undecided in the reading | the named findings of [principle 5](#principles); no code field yet |

**`person`** (21 columns)

| Column | Type | Mode | Holds | From |
|---|---|---|---|---|
| `extraction_id` | `STRING` | `REQUIRED` | the reading | as in `extraction` |
| `document_key` | `STRING` | `REQUIRED` | the document | as in `document` |
| `read_at` | `TIMESTAMP` | `REQUIRED` | the reading's `read_at`, repeated here as the partition column | as in `extraction` |
| `person_n` | `INTEGER` | `REQUIRED` | the person's number in the document | the `<n>` of `PagePerson.ProfileKey` (`WEB:<pageId>-<n>`) |
| `name` *(tag)* | `STRING` | `REQUIRED` | the name as read | `PagePerson.Name` |
| `forms` *(tag)* | `STRING` | `REPEATED` | every form the name is written in | `PagePerson.Forms` |
| `masked` | `BOOLEAN` | `NULLABLE` | the name is masked (王姓男子) | the reading's `masked`; no code field yet |
| `roles` | `STRING` | `REPEATED` | the role words before the name, in order | `PagePerson.Roles` |
| `party` | `STRING` | `NULLABLE` | `SUSPECT`, `VICTIM`, `WITNESS` or `OFFICIAL`; null when not told | `PagePerson.Party` (`NewsParty`) |
| `read_by` | `STRING` | `REQUIRED` | `RULE_READ` or `MODEL_READ` | `PagePerson.ReadBy` (`PersonReadBy`) |
| `stated_age` *(tag)* | `INTEGER` | `NULLABLE` | the age stated next to the name | `PagePerson.StatedAge` |
| `stated_birth_dates` *(tag)* | `RECORD` | `REPEATED` | each stated birth date: `value` `STRING` (ISO at its precision) and `precision` `STRING`, both `REQUIRED` | `PagePerson.StatedBirthDates` (`PartialDate`) |
| `stated_gender` *(tag)* | `STRING` | `NULLABLE` | `MALE` or `FEMALE`; null when none or both are stated | `PagePerson.StatedGender` (`Gender`) |
| `identifiers` *(tag)* | `RECORD` | `REPEATED` | each value written next to the name: `kind` `STRING` `REQUIRED` (`NewsIdentifierKind`: `GENDER`, `AGE`, `BIRTH_DATE`, `ID_NUMBER` …), `value` `STRING` `NULLABLE` (as published; an ID number masked) | `PagePerson.Identifiers`: `PageIdentifier.Kind`, and `Text`, or `Number` for an `ID_NUMBER` |
| `residence` *(tag)* | `STRING` | `REPEATED` | the residences written next to the name | the `RESIDENCE` identifiers' `Text` |
| `occupation` *(tag)* | `STRING` | `REPEATED` | the occupations written next to the name | the `OCCUPATION` identifiers' `Text` |
| `stage` | `STRING` | `REQUIRED` | the legal stage (`UNKNOWN`, `ALLEGED`, `INDICTED`, `WANTED`, `CONVICTED`, `ACQUITTED`, `DISMISSED`) | `PagePerson.Stage` (`LegalStage`) |
| `stage_basis` | `STRING` | `NULLABLE` | the code of the rule or vote that gave it | `PagePerson.StageBasis` |
| `stage_reason_codes` | `STRING` | `REPEATED` | the stage's reason codes | `PagePerson.StageReasonCodes` |
| `stage_readers` | `RECORD` | `REPEATED` | each reader's answer: `reader` `STRING` `REQUIRED`, `stage` `STRING` `NULLABLE` (null: no answer, `STAGE_READER_NO_ANSWER`), `quote` `STRING` `NULLABLE` | `PagePerson.StageReaders` (`StageReaderResult`: `Reader`, `Stage`, `Quote`) |
| `evidence` | `RECORD` | `REPEATED` | each fact's evidence: `field` `STRING` (the column), `quote` `STRING`, `offset` `INTEGER`, `length` `INTEGER`, all `NULLABLE` | the reading's evidence; the code keeps the places of names (`PageMention`) and of identifiers (`PageIdentifier.At`), no quote yet |

**`event`** (14 columns)

| Column | Type | Mode | Holds | From |
|---|---|---|---|---|
| `extraction_id` | `STRING` | `REQUIRED` | the reading | as in `extraction` |
| `document_key` | `STRING` | `REQUIRED` | the document | as in `document` |
| `read_at` | `TIMESTAMP` | `REQUIRED` | the reading's `read_at`, repeated here as the partition column | as in `extraction` |
| `event_n` | `INTEGER` | `REQUIRED` | the event's number in the reading | its place among the reading's events |
| `person_n` | `INTEGER` | `NULLABLE` | the person whose event it is; null for the document's other events | `PagePerson.Events` or `PageRecord.OtherEvents` |
| `step` | `STRING` | `REQUIRED` | the event type (`INDICTMENT`, `CONVICTION` …) | `NewsEvent.Type` (`NewsEventType`) |
| `offence_category` | `STRING` | `REPEATED` | the risk categories of the offences in the sentence | `NewsEvent.OffenceCategories` |
| `court` | `STRING` | `NULLABLE` | the court | the reading's events; the code has `NewsEvent.Agency`, any agency, not a court |
| `case_number` | `STRING` | `NULLABLE` | the case number | the reading's events; no code field yet |
| `dates` | `RECORD` | `REPEATED` | each date: `text` `STRING` (as written), `value` `STRING` (ISO at its precision; null when it cannot be resolved), `precision` `STRING`, all `NULLABLE`; at most one today | `NewsEvent.Date`, `NewsEvent.DateValue` (`PartialDate`) |
| `certainty` | `STRING` | `REQUIRED` | `STATED`, `NEGATED`, `HEDGED` or `REQUESTED` | `NewsEvent.Certainty` (`NewsCertainty`) |
| `quote` | `STRING` | `REQUIRED` | the sentence, at most 200 characters (cut with `…`) | `NewsEvent.Quote` |
| `offset` | `INTEGER` | `NULLABLE` | where the quote starts in the main text | `PageEvent.At` |
| `length` | `INTEGER` | `NULLABLE` | the quote's length in the main text | the reading's evidence; no code field yet |

**`name_key`** (8 columns)

| Column | Type | Mode | Holds | From |
|---|---|---|---|---|
| `name_key` *(tag)* | `STRING` | `REQUIRED` | the key a lookup matches; the clustering column | derived from the person's name forms; the derivation is not built |
| `key_kind` | `STRING` | `REQUIRED` | how the key was made: as written, Traditional or romanized | the derivation |
| `document_key` | `STRING` | `REQUIRED` | the document | as in `document` |
| `person_n` | `INTEGER` | `REQUIRED` | the person | as in `person` |
| `masked` | `BOOLEAN` | `NULLABLE` | the name is masked | `person.masked` |
| `stated_birth_year_min` *(tag)* | `INTEGER` | `NULLABLE` | the earliest birth year stated values allow | `person.stated_birth_dates`, `stated_age` and `document.published_on` |
| `stated_birth_year_max` *(tag)* | `INTEGER` | `NULLABLE` | the latest | as `stated_birth_year_min` |
| `has_identifier` | `BOOLEAN` | `NULLABLE` | an identifier is written next to the name | `person.identifiers` |

**`tombstone`** (3 columns)

| Column | Type | Mode | Holds | From |
|---|---|---|---|---|
| `document_key` | `STRING` | `REQUIRED` | the removed document | as in `document` |
| `removed_at` | `TIMESTAMP` | `REQUIRED` | when it was removed | the store's own |
| `reason` | `STRING` | `NULLABLE` | why: a judgment the open-data platform withdrew, a takedown | the removal; its codes are not set |

- **Not yet a column**: `extraction.status` and the `status` of `stage_readers`, which the contract named but no field of the code or the reading holds; they are added, with a type, when the store is built and says what they hold.
- **The original text is in Cloud Storage**, one object per content hash, and the row points at it. Facts are queried without scanning texts, and a removal deletes one object.
- **`name_key` is derived**, rebuilt from the current extractions, and is what the serving copy of `lookupPersons` is loaded from. Its birth-year range is the stated birth year, or the years a stated age allows at the publication date; null when nothing is stated, which is never a conflict.
- **A removal** (a judgment the open-data platform withdrew, a takedown) writes a tombstone, deletes the text object and removes the document's rows from the current views and from `name_key`; later readings and lookups do not return it. How long the earlier rows stay in the append-only tables follows the retention rule.
- **Names of people in public documents are personal data**: access to the tables is by the processing service's identity only, and the columns marked *(tag)* are the ones a policy tag would restrict further.
- Open: how long public data is kept ([open questions](../plan/open-questions.md#external-sources)); the "current" views (which extraction of a document is current, and the views themselves, are not defined); whether the *(tag)* columns get a policy tag, and which; what serves the copy of `name_key` (chosen with the infrastructure code).

## Operating it

Built with `readText`:

- **Time**: the client gives the call one overall timeout, `Platform:TimeoutSeconds`, by default `Batch:Timeout` (the deadline that already bounds one analysis), and never longer. With that default, a platform that hangs inside a batch job is cut off by the job's own deadline first, and the attempt ends as `TIMEOUT`, retried like any attempt; the client's own timeout, `PLATFORM_UNAVAILABLE`, is seen on the synchronous `POST /api/cases` (and `POST …/analyses`), or in a job when `Platform:TimeoutSeconds` is set below the time the job has left. On the platform the language model keeps its budget (`StageModels:LlmBudgetSeconds`), checked against `Batch:Timeout` at its start as on the bank host. The bank's `Platform:TimeoutSeconds` should not be below the platform's `StageModels:LlmBudgetSeconds`, or a slow model becomes an unavailable platform instead of a missing answer; neither host can check this of the other.
- **Errors**: the platform unreachable, past the timeout, answering 5xx, 408 or 429, or a `200` that is not JSON (something between the hosts answered, not the platform) is not a missing model answer, since nothing was read: the analysis fails with `PlatformUnavailableException`, a synchronous `POST /api/cases` answers `503 PLATFORM_UNAVAILABLE` and writes no revision, and a batch job fails with `PLATFORM_UNAVAILABLE`, retried under `Batch:MaxAttempts` ([errors](pipeline-api-and-batch.md#errors), [error codes](pipeline-api-and-batch.md#durable-batch-execution)). Any other refusal (a `400`, or a `3xx`: the client follows no redirect, so the texts are never sent on to another location) is a defect of the client: `PlatformRequestRejectedException`, a `500` on `POST /api/cases`, dead-lettered at once in a batch. JSON of another shape, another or missing `schemaVersion` or another count of readings or digests is refused as a defect too (`InvalidDataException`), and so is the whole answer when any reading lacks a mandatory field: `stage` (one of the stage names), `reasonCodes` (possibly empty), `relevance` with its three booleans, and `reader` on each entry of `stageReaders` when that is present; or when a digest fails the checks of [the value checked](#operations). An omitted field is never read as a default. A news model that fails on the platform makes it answer `500`: the analysis fails as the platform unavailable (`503 PLATFORM_UNAVAILABLE`, no revision; `PLATFORM_UNAVAILABLE` in a batch, retried under `Batch:MaxAttempts`). In the one-application mode the same failure fails the analysis too, with no revision, retried under the same budget, but as an unexpected exception (`500`; `EXCEPTION:<type>` in a batch). The caller's cancellation cancels the request. `readUrl` and `getDocument` map alike through the same code (`Infra/Platform/PlatformCall`): unavailability is `503 PLATFORM_UNAVAILABLE` on `POST /api/pages`, `GET /api/pages/{pageId}` and a Case or batch submission naming pages (the batch refused as a whole, nothing queued); a refusal or an answer that is not the contract's is a `500`.
- **Request size**: the platform's body limit is the bank API's (`Api:MaxRequestBytes`, 100 MB). A body over it is the client's problem, `413` with a problem body, and is not logged as a server error (no Error entry, no stack trace; `HostSetup.UseProblemAnswers`, on both hosts).
- **Storage**: the platform keeps the received pages and their fetch jobs in its own SQLite file (`Database:ConnectionString`, a volume at `/data` in its container image, [persistence](pipeline-api-and-batch.md#persistence)); nothing of a `readText` request is stored. The bank host in this mode keeps no page: what a Case used is its pinned snapshot.
- **Telemetry**: the clients log the count of items (`readText`) or the operation (`readUrl`, `getDocument`), the HTTP status and the duration of each call; the platform logs only what the stage readers log (a missing answer: the reader, the kind of failure, the time), its job worker (job ids, counts, error codes) and a news model's failure (the exception the model threw, which holds no text); neither logs a request body, a name, a text, a quote, a digest or a URL (`PlatformApiTests` holds this for `readText` at Trace, with a news model and with one that fails). The fetcher and the page service log nothing; a host name or a page id would be allowed in a log, a URL's path or query never (`PlatformDocumentsApiTests` holds this at Trace).
- **Request-line logging is off on the platform.** The framework categories that write a request's path or query, `Microsoft.AspNetCore.Hosting.Diagnostics` and `Microsoft.AspNetCore.HttpLogging.HttpLoggingMiddleware` (at Information), `Microsoft.AspNetCore.Routing.Matching.DfaMatcher` and `Microsoft.AspNetCore.Server.Kestrel.BadRequests` (at Debug), are kept at Warning by the host (`Platform/RequestLineLogging.cs`). A setting that turns any of them back on for any provider (`Logging:<provider>:LogLevel:<category>`, or a provider's `Default` below Warning) stops the start with a message naming the categories. The check runs once at the start: a logging setting changed while the host runs (a reloaded configuration file) is not checked, so the platform's logging settings are not to be reloaded at run time.

Decided with the infrastructure code, listed here so the contract is complete:

- **Identity of the caller**: the bank's connector authenticates as one service identity over TLS; there is no per-user identity on the platform, since it knows no user. Not built: no operation checks the caller yet; the place for the check is marked in the platform's `Program.cs`, and the client's in `Api/PlatformReadingsConfiguration.cs`. Until it is, `readUrl` makes the platform fetch any public URL any caller sends and keep the result for any caller that can reach it, so the platform must be reachable by the bank host only: the compose file publishes no port for it (`deploy/compose.yaml`). When it is built, the client will have to classify the platform's `401` and `403`, which it now treats as any other refusal.
- **Versions**: the path carries the major version (`/v1`); a field is only ever added within it.
- **Idempotency**: `readUrl` is idempotent by its key and day (built: the `FETCH_PAGE` job's idempotency key); `searchWeb` returns a new id per request.
- **Limits and time**: `readUrl` and `searchWeb` are jobs (a fetch waits on a site's crawl delay); `readText`, `getDocument` and `lookupPersons` answer at once. Each built call of the bank's clients has the one timeout `Platform:TimeoutSeconds`; the pages one Case or one batch submission names are asked for one after another, one `getDocument` per distinct page, all within one such timeout (`PlatformDocuments.GetAllAsync`), not one each.
- **Telemetry**: counts, durations and codes only; never a request body, a name, a URL's query or a text.
