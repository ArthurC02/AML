# Target Architecture: on-premises KYC and a cloud public-data platform

> The deployment the system is headed for (user, 2026-11-28). It is a plan: the PoC is one application with SQLite ([deployment](../feature/system-overview.md#deployment), [ADR-0006](../adr/0006-one-dotnet-api-application.md)), and [what the PoC has of it](#what-the-poc-has-of-it) says, component by component, what exists. The rules of each part stay in the feature documents; this page says where each part runs and what crosses between the two.

## The split

Two systems, split by personal data, as the [operating architecture](../feature/system-overview.md#operating-architecture) already splits the logic into Runtime Query and Data Processing:

```text
 On-premises, inside the bank                     Cloud, GCP Taiwan (asia-east1)
┌──────────────────────────────┐   news URL /    ┌──────────────────────────────────┐      ┌────────────────────────┐
│ AML system ──► KYC system    │   approved      │ AML public-data platform         │ ◄─── │ public sources         │
│  case, customer data,        │   keywords      │  fetch, parse, extract, check,   │      │ judgments, news, web   │
│  KYC list                    │ ──────────────► │  store public data               │      └────────────────────────┘
│  list check, identity match, │                 │                                  │ ─ ─► ┌────────────────────────┐
│  decision, report            │ ◄────────────── │  no customer record, no Case id, │      │ external search        │
│        │                     │   public data   │  no match result, no report      │ ◄─ ─ │ approved interface     │
│        ▼                     │   and sources   └──────────────────────────────────┘      └────────────────────────┘
│ Excel result ──► reviewer    │
└──────────────────────────────┘
```

| | On-premises (the bank) | Cloud (GCP Taiwan, asia-east1) |
|---|---|---|
| Half | Runtime Query | Data Processing, for the public sources |
| Holds | Cases, customer and transaction data, the KYC list, every comparison, decision and report | public documents, the facts read from them, their sources and versions |
| Never holds | | a customer record, a Case id, a match result, a report or workbook |
| Decides | whether a list or public person is the customer, the source condition, the result | nothing about a customer; it reads public text into facts with their evidence |

The link between a Case and what the cloud returned for it is kept on-premises only.

## On-premises: the KYC system

The bank's AML system creates a case with the customer's data and the KYC list and hands it to the KYC system, which does everything that needs customer data.

| Component | Responsibility | Feature document |
|---|---|---|
| Case reader | finds new cases and reads their content | [extraction](../feature/extraction-and-normalization.md), [pipeline](../feature/pipeline-api-and-batch.md) |
| External-data connector | sends a news URL or the approved keywords to the cloud's service API; receives the public data and its sources | [external sources](../feature/external-sources.md) |
| List hit checker | checks the list candidates against the case's customer data: is the list condition met | [watchlist and adverse information](../feature/watchlist-and-adverse-information.md), [sanctions](../feature/sanctions-screening.md), [PEP / RCA](../feature/pep-rca-screening.md) |
| Customer identity matcher | compares names, aliases and the other fields by algorithm; sorts what agrees, what conflicts and what is missing | [identity adjudication](../feature/identity-adjudication.md) |
| Decision and review gate | combines the two by the approved policy ([scoring rule](../feature/scoring-rule.md), combination matrix); evidence that is insufficient or in conflict gives 待審核, never a guess | [scoring rule](../feature/scoring-rule.md), [review and disposition](../feature/review-and-disposition.md) |
| Result writer | writes the report with its evidence as an Excel workbook, for a person to confirm | [ADR-0023](../adr/0023-business-api-data-and-workbook.md) |

The result is read by the bank's officers in Taiwan, so the workbook and every reviewer-facing text are in Traditional Chinese. The three results are the identity decision's:

| Shown | Identity decision |
|---|---|
| 符合 | `MATCH` |
| 不符合 | `NO_MATCH` |
| 待審核 | `REVIEW` |

These three are the only results a reviewer is shown: whatever is concluded neither `MATCH` nor `NO_MATCH`, the internal `PROBABLE_MATCH` included, is 待審核. They are defined by the approved comparison policy; none is a finding of money laundering. A person confirms the result; the system has no disposition of its own ([ADR-0004](../adr/0004-identification-only.md)).

## Cloud: the AML public-data platform

| Service | Runs on | Responsibility |
|---|---|---|
| Service API | Cloud Run | the only door from the bank: link extraction, keyword search, returning results |
| Search orchestration | Cloud Run | calls the approved search interface with the keywords the bank's system supplied; composing further related strings is a later function, internal to the platform |
| Public-data processing | Cloud Run / Jobs | the pipeline below, for all three flows |
| Model inference | Compute Engine (GPU) | Gemma, in the region: reads public text for the extractor, and may be used in the search step. No version is fixed; the 26B model is expected. The GPU is an option GCP offers at its Changhua (彰濱) data centre in Taiwan |
| Public document store | Cloud Storage | original documents, their versions, retention |
| Public fact store | BigQuery | structured facts, their sources, the extraction version |
| Scheduler | Cloud Scheduler | starts the timed collection |

The processing pipeline, one path for every document whatever flow brought it:

| Step | Component | Responsibility |
|---|---|---|
| 1 | Document fetcher and parser | fetches a web page or PDF safely ([URL guard](../feature/security-and-privacy.md#external-lookups)), cleans the text, keeps the source URL, the time and a content hash ([web text](../feature/web-text.md)) |
| 2 | Extractor | reads what matters for AML: the persons, organisations and events, each person's legal stage, each with the original text it rests on |
| 3 | Evidence checker | checks the format and that every quote is in the original text; marks what is missing; keeps what is stated apart from what is inferred |
| 4 | Output and storage router | by flow, stores or does not store |
| 5 | Public-data store | removes repeated content; writing the same thing twice adds nothing; records the extraction version |
| 6 | Response assembler | public data, its sources and the checker's findings, for the bank |

**The models in the extractor.** The legal stage is read as today: the rules, the stage classifier and the language model each read it, and it is given only where all three agree, else it is unknown, with the missing indicator when a model gave no answer ([three readers](../feature/watchlist-and-adverse-information.md#three-readers)). The classifier and the small news models are ONNX files that ship with the processing service like code; Gemma is the language model, on the inference service. A model reads text; no model decides whether a person is the customer ([ADR-0001](../adr/0001-identity-adjudication.md)), and that question is not asked in the cloud at all.

## Three data flows

| | A: timed collection | B: link extraction | C: keyword search |
|---|---|---|---|
| Started by | the scheduler | the KYC system sends a news URL | the KYC system sends the approved keywords |
| Leaves the bank | nothing for the collection; the lookup of what was collected carries the name forms and the birth year | the URL | the keywords, which hold the customer's name |
| Cloud does | collects documents from the public sources, processes them | fetches the page, processes it | queries the approved search interface, processes the pages found |
| Stored in the cloud | yes | yes | no |
| Returned | on a lookup, the stored public data and its sources | the extraction, after it is stored | the results |
| Source ([external sources](../feature/external-sources.md)) | 1, court judgments, and other public sources | 2, a received URL | 3, grounding search |

- **A is collected without the bank and looked up by the bank.** The collection runs on the schedule and knows no customer. The bank's system then queries the platform, through the service API, with information from the Case, and receives the stored public data that fits (user, 2026-11-28). A lookup carries the name forms and the customer's birth year (user, 2026-11-28): the second place customer data leaves the bank, and the only one where more than the name does ([the lookup](#the-flow-a-lookup)).
- **B returns only what is stored.** The answer to a link extraction is sent after the store succeeded, so the bank never holds a reading the platform cannot show again.
- **C carries the customer's name.** A search for a customer can only be run with the customer's name, so the keywords, which the bank's system supplies, are the screened subject's name forms with the approved fixed keyword lists, and nothing else of the customer ([ADR-0012](../adr/0012-sources-and-web-information.md), D1; [external lookups](../feature/security-and-privacy.md#external-lookups)). This is the one piece of customer data that leaves the bank. The platform uses it for the search and stores nothing of a keyword search, its results included (user, 2026-11-28; storing them later would be a new decision); the record of the search (`search_run`, as designed in [grounding search](../feature/external-sources.md#grounding-search-source-3)) stays with the Case inside the bank.
- **The search interface is outside the region.** The external search service (Google Search / Grounding through an approved interface) is a third party: where it processes a query and what the provider keeps are reviewed separately, before flow C is used. The search only finds web pages: what is in them is read by the platform's own pipeline and Gemma, in the region, and no model of the provider reads or answers.

## The flow A lookup

A lookup is candidate retrieval: it brings back the public persons who could be the customer. Whether one of them is the customer is decided inside the bank, so the lookup needs what finds them, the name, and nothing that decides. A second field is sent for one reason only: a common name returns many persons who are plainly someone else, and fetching them serves nobody.

| Field of the Case | In a lookup | Why |
|---|---|---|
| name forms (as written, Traditional, romanized) | always | the key the persons are found by |
| birth year | yes, the year only | leaves out persons whose stated birth year or age cannot be the customer's |
| gender | not sent today | inside the bank only a list Profile's own gender field concludes `NO_MATCH`; a gender read from a text next to a name does not ([opposite genders](../feature/identity-adjudication.md#opposite-genders)), and every gender the platform holds is read from a text, so it could leave nobody out by it |
| full date of birth, identifier of any kind (a hash of one too: the identifier space is small enough to reverse), address, phone, email, account, employer, related parties, `subjectRef`, Case id | never | each points at one person, or ties the lookup to a Case |

What the platform may do with the birth year:

- **It leaves out a person only where the bank's own rule would conclude `NO_MATCH` on the same facts**, the [two-year conflict on stated values](../feature/identity-adjudication.md#two-year-conflict-on-stated-values), under that rule's own conditions, all of them:
  - the person is named by a full name form; a masked or anonymised person (王○明, 王姓男子) is always returned;
  - every stated birth year and age of that person is off, not just one: a stated birth year three or more years from the customer's, a stated age whose possible birth years at the report date are all three or more years away. Two dates in years two apart can be little more than a year apart, so a difference of two years counts as not off;
  - an age counts only against the page's publication date: not against an update date, and never an age the text gives for an earlier time (時年);
  - the person has no published identifier fragment, which the bank could still compare;
  - the birth year comes from a customer whose full date of birth is known; for a customer known by the year only, none is sent.
- **A person with no stated birth year or age is returned**, and so is one whose age has no report date to count from. Missing is not a conflict.
- **The answer says how many persons were left out**, so the Case records that the lookup was narrowed and by how much; the bank does not see who they were.
- The platform compares nothing else and scores nothing: the returned persons carry their stated facts and sources, and the comparison is the bank's.

The narrowing is in the lookup from the start. It applies the conditions of the rule in force inside the bank at year precision, so a person it leaves out is one that rule would have concluded on; a change to that rule changes the narrowing with it. How often that rule is wrong on real labelled pages is not measured yet ([open question](open-questions.md#external-sources)); a lookup by the name alone, without the birth year, stays possible and returns everyone.

**What the platform keeps of a lookup: nothing.** The parameters travel in the request body, never in the URL, so they stay out of access logs. BigQuery keeps a history of the queries run against it; whether a lookup's parameter values appear there is to be confirmed before the lookup is built, and if they do, lookups are served from a copy without such a history, or that history is handled as data holding customers' names.

**What the fact store holds**, all of it public data, one extraction version per row:

| Table | Holds |
|---|---|
| document | source, URL, fetch time, content hash, kind, publication date and where it was read from, version |
| person, one row per person per document | the name as written and its normalized keys, whether it is masked, the role, the stated age or birth year with its precision, the stated gender, an identifier fragment as published (masked), the area of residence, the occupation |
| event | the legal stage (unknown, with the missing indicator, where the readers do not agree or one gave no answer), the offence category, the court and case number, the dates |
| evidence | for each fact, the sentence it rests on and its place in the text |

No lookup, lookup log, customer field or comparison result is stored there.

## Invariants

1. Customer data leaves the bank in two places only: the name forms in flow C's keywords, and the name forms with the birth year in flow A's lookup. A URL (flow B) carries none. Neither ever holds a full date of birth, an identifier, an address, a `subjectRef` or a Case id.
2. The cloud stores public data only. Public data can still be personal data (a news page names people), so retention and access rules apply to it too ([web text](../feature/web-text.md#sources-whose-text-may-be-used)).
3. Comparison, the list check, the decision and the report are made on-premises, by rules and algorithms.
4. Every fact the cloud returns carries its source and the original text it rests on; a fact the checker cannot tie to the text is marked, not dropped silently and not repaired.
5. A missing reading stays missing from the cloud to the report: no default value stands in for it.

## What the PoC has of it

| Target | In the PoC today |
|---|---|
| Two systems joined by a service API | one ASP.NET Core application; the two halves are separated in the code and the data, not in deployment |
| Flow B | built: `POST /api/pages`, the `FETCH_PAGE` job, the `web_page` record, a Case naming pages by `pageIds` and pinning the snapshot it used ([received URL](../feature/external-sources.md#received-url-source-2)) |
| Flow C | decided, not built ([grounding search](../feature/external-sources.md#grounding-search-source-3)) |
| Flow A | decided for court judgments, not built ([court judgments](../feature/external-sources.md#court-judgments-source-1-outline)) |
| Fetcher and parser | built (`Infra/Web`) |
| Extractor with the three readers | built; the language model is reached through an Ollama endpoint, and both models are optional |
| Evidence checker | every field carries its raw value and location, and missing data is a finding; a separate check of quotes against the original text is not built |
| Cloud Storage, BigQuery, Scheduler | SQLite (`web_page`, one row per page, replaced when a new fetch is stored); a scheduler would only enqueue into the job table ([ADR-0010](../adr/0010-persistence-and-batch.md)) |
| List check, identity match, decision gate | built; automatic `MATCH` waits for the scoring rule's weights to be approved, so 符合 is not given today |
| Excel result with 符合 / 不符合 / 待審核 | the case workbook of one revision is built ([ADR-0023](../adr/0023-business-api-data-and-workbook.md)); the three labels are not yet its wording |
| Case reader scanning for new cases | cases arrive by `POST /api/cases` and `POST /api/batches` |

## Open

Also in [open questions](open-questions.md#target-architecture):

- **External search.** Cross-border processing of the queries and what the provider keeps need their own review.
- **The flow A lookup.** Whether BigQuery's query history holds a lookup's parameter values; how often the two-year rule the narrowing rests on is wrong on real pages; and how many persons a lookup by a common name returns with and without the birth year, which is what the birth year is sent for.