# System Overview

> Which Golden Cases are validated: [golden cases](../plan/poc-delivery-plan.md#summary); what remains is the [validation backlog](../plan/poc-delivery-plan.md#validation-backlog). What is built: [PoC delivery plan](../plan/poc-delivery-plan.md#state).

## Objective

Build a traceable identity adjudication flow for customer and related-party screening against Sanction, PEP/RCA, official-list and adverse-information Profiles.

## Scope

### Included

- structured HTML or controlled source documents (PoC input: the supplied `.txt` exports and HTML pages);
- multilingual names, partial dates, nationality, document and address evidence;
- candidate retrieval and Profile-level deduplication;
- identity decisions NO_MATCH, REVIEW and internal PROBABLE_MATCH; automatic MATCH on [direct document evidence](identity-adjudication.md#direct-document-match), on an [uncommon name with its full birth date](identity-adjudication.md#direct-name-and-birth-match), on the [same document and full birth date beside a name that only relates](identity-adjudication.md#direct-document-and-birth-match), on a legal person's [equal registration or IMO number](identity-adjudication.md#direct-entity-identifier-match) and by the guarded [match weight](identity-adjudication.md#calibration-weight) at its parameter set's thresholds; each hit's explanation carries the [scoring rule](scoring-rule.md)'s evidence score, which decides nothing;
- source-condition HIT, NOT_HIT and UNKNOWN;
- the explanation of every system decision: evidence, comparison table, reason codes and a summary restating recorded facts;
- batch execution, retry, idempotency and analysis revision;
- API with OpenAPI / Swagger UI ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).

### Excluded for Phase 1

- unrestricted web search ([grounding search](external-sources.md#grounding-search-source-3));
- OCR where structured HTML is available;
- universal news event extraction;
- automatic identity decisions for organization, vessel and other non-person Profiles beyond an equal valid registration number of an organisation record or an equal valid IMO number between a ship and a vessel record (MATCH by the user's rulings within their limits, [direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match)): they are retrieved, deduplicated and kept with their source conditions, and every other entity pair stays REVIEW (any other equal number PROBABLE_MATCH, external REVIEW), never NO_MATCH, until the entity rules are validated with an entity Golden Case ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities), [evidence groups](identity-adjudication.md#evidence-groups));
- any model's verdict as the identity decision or the score, and AI-assigned match probabilities ([decisions: identity and identification](../decisions.md#identity-and-identification));
- photo or face comparison;
- the scoring rule's score deciding a result: ruled out, not deferred (user, 2026-12-07: the rules decide, the score is the complete account of the evidence; [scoring rule](scoring-rule.md#purpose)); the match weight's parameter set is the one set the user ruled may decide, under its guards ([calibration weight](identity-adjudication.md#calibration-weight));
- any UI;
- the human workflow: reviewer and approver roles, human decisions, approvals, final disposition, close and reopen. The system does identification only ([decisions: identity and identification](../decisions.md#identity-and-identification)); Golden Case human results are labels for measurement.

## Capability exposure policy

- Automatic NO_MATCH: from the validated hard-conflict rules, listed once in the [hard conflict gate](identity-adjudication.md#hard-conflict-gate), and from the match weight under its guards once its parameter set has a lower threshold, which the default set does not ([calibration weight](identity-adjudication.md#calibration-weight)).
- Automatic MATCH: from the direct document match, the direct name and birth match, the direct document and birth match and, for a legal person, the direct entity identifier match, and from the match weight under its guards once its parameter set has an upper threshold. The scoring rule never concludes: it is the account of the evidence ([scoring rule](scoring-rule.md)). A unique-identifier agreement that none of these concludes is PROBABLE_MATCH ([decision policy](identity-adjudication.md#decision-policy)).
- PROBABLE_MATCH: high-priority review only.
- PEP, Sanction and RCA candidates: no blanket human review; the identity decision gives the [combination matrix](pipeline-api-and-batch.md#combination-matrix)'s cell for every list type ([decisions: identity and identification](../decisions.md#identity-and-identification)). A wrong automatic NO_MATCH on a sanctioned person is the most expensive error the system can make; what guards against it and what is not yet shown: [Sanction review priority](watchlist-and-adverse-information.md#review-priority-and-what-is-not-yet-shown), [open questions](../plan/open-questions.md#identity-policy).
- Decisiveness: the system exists to conclude MATCH or NO_MATCH wherever the evidence allows; REVIEW is the remainder, and the decided rate is the primary measure ([decisions](../decisions.md#identity-and-identification)); the rules conclude, the score explains.
- Article 22 recommendations: advisory only; the final selection happens outside the system ([disposition recommendation](watchlist-and-adverse-information.md)).
- Source updates: create a new analysis revision; do not overwrite history.

## What evidence is worth reading

The principles every reader, rule and measurement is judged by; the specs apply them.

1. **Public documents serve the match.** News, judgments, agency releases and web pages are read to help decide whether a Case matches. A fact is worth extracting only if it can support MATCH or NO_MATCH and has a counterpart on the customer record; anything else is not built, tuned or measured.
2. **Three outcomes change a Case today**: NOT_APPLICABLE, NO_HIT and HIT, by the [combination matrix](pipeline-api-and-batch.md#combination-matrix) (`Assessment/Assessment.cs`, `AssessmentPolicy.Combine`); HIT needs an automatic MATCH ([direct document match](identity-adjudication.md#direct-document-match), [direct name and birth match](identity-adjudication.md#direct-name-and-birth-match), [direct document and birth match](identity-adjudication.md#direct-document-and-birth-match), [direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match), or the match weight at its thresholds) on a HIT condition, and every other pair is REVIEW. Support evidence short of MATCH (PROBABLE_MATCH, partial support) changes only review priority and the explanation, and the legal stage only the explanation and, for a page person, a condition's HIT or UNKNOWN, which combine alike unless the identity is MATCH.
3. **A wrong MATCH or NO_MATCH costs far more than a REVIEW.** A rule concludes only where the evidence is direct or its error risk is measured; the decided rate is judged after that, never in its place.
4. **Synthetic sets check logic.** Decided rates on the synthetic sets show that the rules do what the specs say; they are not performance figures.
5. **The real Case shape** (fields, no data). The customer side has a full birth date, gender, document number with its type and issuing country, nationalities, a coded occupation, alias, title, birth place and addresses; no employer name and no relatives. The vendor Profile is in English, often without a birth date, with names, gender, country rows, a relatives table, a category and free-text notes. Attached news has a dated header. The case file carries the bank's recorded decision and reason per candidate row, read as an imported decision and never used as evidence ([extraction](extraction-and-normalization.md#file-layouts), [legacy review records](extraction-and-normalization.md#legacy-review-records)).
6. **What real documents allow** (the counts: [real material](../plan/poc-delivery-plan.md#real-material)). On agency releases and judgments names are mostly masked and an age or birth date beside a full name is essentially absent, so the [stated-value rule](identity-adjudication.md#two-year-conflict-on-stated-values) rarely fires there. Readings too rare on real material, or without a counterpart on the customer record (company and position: no employer field), are not built ([state](../plan/poc-delivery-plan.md#state)). The rules that read the Profile's own fields instead: [opposite genders](identity-adjudication.md#opposite-genders), [birth date stated in the Profile notes](identity-adjudication.md#birth-date-stated-in-the-profile-notes), [death before account opening](identity-adjudication.md#death-before-account-opening).

## Operating architecture

Rules and algorithms decide: the match is decided by explicit rules, and never by a model; a deterministic [scoring rule](scoring-rule.md) explains each pair's evidence and decides nothing ([decisions: identity and identification](../decisions.md#identity-and-identification)). Models only read text upstream: the news models for the reviewer, and two optional stage models in the vote on the legal stage ([three readers](watchlist-and-adverse-information.md#three-readers)). It has two halves split by personal data.

- **Data Processing** handles lists and public data (official lists for Sanction/PEP/RCA, public news and court rulings, other public sources). It holds and uses no customer personal data and refreshes on a schedule or on an event.
- **Runtime Query** analyzes and adjudicates one Case. Customer personal data enters here and stays inside the bank; what may leave it is listed once in the [personal data boundary](#personal-data-boundary).

| Step | Half | Content | Module and spec | PoC status |
|---|---|---|---|---|
| 1 Acquisition and pre-processing | Data Processing | fetch files or data (PDF / HTML / API), clean and convert formats, parse structure (person, event, role, legal status) | Extraction and Data Quality ([extraction](extraction-and-normalization.md#sources-and-refresh)) | `.txt` and HTML export readers ([encoding](extraction-and-normalization.md#encoding), [HTML processing](extraction-and-normalization.md#html-processing)); a received URL ([received URL](external-sources.md#received-url-source-2)); the other sources: [state](../plan/poc-delivery-plan.md#state) |
| 2 Normalization | Data Processing | text (case, full/half width, Traditional/Simplified, romanization), date precision, fields (country, document, address) | Extraction and Data Quality ([extraction](extraction-and-normalization.md#name-normalization)) | built ([name normalization](extraction-and-normalization.md#name-normalization), [date precision](extraction-and-normalization.md#date-precision), [country roles](extraction-and-normalization.md#country-roles)) |
| 3 List index and Profile | Data Processing | list database of structured Profiles, search index (BM25 / n-gram / alias), Profile deduplication (merge the same person) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#retrieval-modes)) | built ([retrieval modes](identity-adjudication.md#retrieval-modes), [deduplication](identity-adjudication.md#profile-level-deduplication), [Profile import](pipeline-api-and-batch.md#profile-import)) |
| 4 Case input | Runtime Query | customer data (name, DOB, document, address, occupation, related parties) and case settings (chosen sources, query conditions) | Case and Adjudication Management ([pipeline](pipeline-api-and-batch.md#rest-resources)) | `POST /api/cases` and `/api/batches`; no case settings: every source in the input is used |
| 5 Candidate retrieval and deduplication | Runtime Query | name search (exact / BM25 / n-gram), Top N candidate list, merge into one Profile, fetch candidate data (named or automatic) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#profile-level-deduplication)) | built: the case table feeds `POST /api/cases`; the other [retrieval modes](identity-adjudication.md#retrieval-modes) on request |
| 6 Field comparison and evidence | Runtime Query | name (Jaro-Winkler / Levenshtein), DOB (precision / conflict), document (type / issuer / number), address (structured / Jaccard), occupation (job / company), related parties (spouse / parents / related companies) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#comparison-measures)) | built; employment and relatives have no customer-side data yet ([comparison measures](identity-adjudication.md#comparison-measures)) |
| 7 Hard conflict and identity decision | Runtime Query | hard-conflict rules (DOB / document / event time), combined evidence decision (same person / different person / cannot tell) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#hard-conflict-gate)) | built |
| 8 Policy rules and recommendation | Runtime Query | Article 22, the 65% ruling, list conditions; system recommendation (on list / not on list / review) | Source Screening and Risk Assessment; DispositionPolicy ([disposition recommendation](watchlist-and-adverse-information.md)) | list conditions, combination matrix and advisory Article 22 built; the 65% ruling flagged, not applied ([the ruling](watchlist-and-adverse-information.md#direct-identifiers-and-the-2026-10-14-ruling)); no AML risk scoring ([decisions](../decisions.md#validation-backlog-and-deferred-capabilities)) |
| 9 Report | Runtime Query | traceable report, formal record | Explanation and Reporting; Case management | Case summary, hit views and revision records built |

## Deployment

Phase 1 baseline:

- the bank's ASP.NET Core host (`Aml.Api`), which alone holds Cases and decides; by default it also reads attached news and fetches received pages itself, as one application, and with `Platform:Url` set takes both from the public-data platform's host (`Aml.Platform`: `readText`, the stage and the digests of attached news, which keeps nothing of a request, and `readUrl` / `getDocument`, which keep the received page, public data; [platform contract](platform-contract.md));
- one relational database: SQLite in the PoC, replaced by Microsoft SQL Server or Oracle ([persistence](pipeline-api-and-batch.md));
- one durable job table;
- OpenTelemetry traces, metrics and structured logs;
- containerized deployment to approved Kubernetes/OpenShift or server platform.

The deployment the system is headed for, decided by the user, puts the two halves in two systems: Runtime Query on-premises inside the bank, and Data Processing for the public sources on a platform in the cloud. It is a plan; [what the PoC has of it](#what-the-poc-has-of-it) says, component by component, what exists. The rules of each part stay in the feature documents; this section says where each part runs and what crosses between the two.

### The split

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
| Holds | Cases, customer and transaction data, the KYC list, the Sanction / PEP list index (`list_profile`), every comparison, decision and report | public documents, the facts read from them, their sources and versions |
| Never holds | | a customer record, a Case id, a match result, a report or workbook |
| Decides | whether a list or public person is the customer, the source condition, the result | nothing about a customer; it reads public text into facts with their evidence |

The Sanction / PEP list index is on-premises because the list arrives with the case and the list hit checker runs there. The link between a Case and what the cloud returned for it is kept on-premises only.

### On-premises: the KYC system

The bank's AML system creates a case with the customer's data and the KYC list and hands it to the KYC system, which does everything that needs customer data.

| Component | Responsibility | Feature document |
|---|---|---|
| Case reader | finds new cases and reads their content | [extraction](extraction-and-normalization.md), [pipeline](pipeline-api-and-batch.md) |
| External-data connector | sends a news URL or the approved keywords to the cloud's service API; receives the public data and its sources | [external sources](external-sources.md) |
| List hit checker | checks the list candidates against the case's customer data: is the list condition met | [watchlist and adverse information](watchlist-and-adverse-information.md), [sanctions](watchlist-and-adverse-information.md), [PEP / RCA](watchlist-and-adverse-information.md) |
| Customer identity matcher | compares names, aliases and the other fields by algorithm; sorts what agrees, what conflicts and what is missing | [identity adjudication](identity-adjudication.md) |
| Decision and review gate | combines the two by the approved policy (combination matrix); evidence that is insufficient or in conflict gives 待審核, never a guess; the [scoring rule](scoring-rule.md) explains the evidence | [scoring rule](scoring-rule.md), [review and disposition](watchlist-and-adverse-information.md) |
| Result writer | writes the report with its evidence as an Excel workbook, for a person to confirm | [decisions: business API, data and workbook](../decisions.md#business-api-data-and-workbook) |

The result is read by the bank's officers in Taiwan, so the workbook and every reviewer-facing text are in Traditional Chinese. The three results are the identity decision's:

| Shown | Identity decision |
|---|---|
| 符合 | `MATCH` |
| 不符合 | `NO_MATCH` |
| 待審核 | `REVIEW` |

These three are the only results a reviewer is shown: whatever is concluded neither `MATCH` nor `NO_MATCH`, the internal `PROBABLE_MATCH` included, is 待審核. They are defined by the approved comparison policy; none is a finding of money laundering. A person confirms the result; the system has no disposition of its own ([decisions: identity and identification](../decisions.md#identity-and-identification)).

### Cloud: the AML public-data platform

| Service | Runs on | Responsibility |
|---|---|---|
| Service API | Cloud Run | the only door from the bank: link extraction, keyword search, returning results |
| Search orchestration | Cloud Run | calls the approved search interface with the keywords the bank's system supplied; composing further related strings is a later function, internal to the platform |
| Public-data processing | Cloud Run / Jobs | the pipeline below, for all three flows |
| Model inference | Compute Engine (GPU) | Gemma, in the region: reads public text for the extractor, and may be used in the search step (version below) |
| Public document store | Cloud Storage | original documents, their versions, retention |
| Public fact store | BigQuery | structured facts, their sources, the extraction version |
| Scheduler | Cloud Scheduler | starts the timed collection |

No Gemma version is fixed; the 26B model is expected. The GPU is an option GCP offers at its Changhua (彰濱) data centre in Taiwan.

The processing pipeline, one path for every document whatever flow brought it:

| Step | Component | Responsibility |
|---|---|---|
| 1 | Document fetcher and parser | fetches a web page or PDF safely ([URL guard](#external-lookups)), cleans the text, keeps the source URL, the time and a content hash ([web text](external-sources.md)) |
| 2 | Extractor | reads what matters for AML: the persons, organisations and events, each person's legal stage, each with the original text it rests on |
| 3 | Evidence checker | checks the format and that every quote is in the original text; marks what is missing; keeps what is stated apart from what is inferred |
| 4 | Output and storage router | by flow, stores or does not store |
| 5 | Public-data store | removes repeated content; writing the same thing twice adds nothing; records the extraction version |
| 6 | Response assembler | public data, its sources and the checker's findings, for the bank |

**The models in the extractor.** The legal stage is read as today, by the three readers and their vote ([three readers](watchlist-and-adverse-information.md#three-readers)). The classifier and the small news models are ONNX files that ship with the processing service like code; Gemma is the language model, on the inference service. A model reads text; no model decides whether a person is the customer ([decisions: identity and identification](../decisions.md#identity-and-identification)), and that question is not asked in the cloud at all.

### Three data flows

| | A: timed collection | B: link extraction | C: keyword search |
|---|---|---|---|
| Started by | the scheduler | the KYC system sends a news URL | the KYC system sends the approved keywords |
| Leaves the bank | nothing for the collection; the lookup of what was collected carries the name forms and the birth year | the URL | the keywords, which hold the customer's name |
| Cloud does | collects documents from the public sources, processes them | fetches the page, processes it | queries the approved search interface, processes the pages found |
| Stored in the cloud | yes | yes | no |
| Returned | on a lookup, the stored public data and its sources | the extraction, after it is stored | the results |
| Source ([external sources](external-sources.md)) | 1, court judgments, and other public sources | 2, a received URL | 3, grounding search |

- **A is collected without the bank and looked up by the bank.** The collection runs on the schedule and knows no customer. The bank's system then makes a lookup on the platform, through the service API, with fields of the Case, and receives the stored public data that fits. The lookup is the second exit of the [personal data boundary](#personal-data-boundary), and the only one where more than the name leaves ([the lookup](#the-flow-a-lookup)).
- **B returns only what is stored.** The answer to a link extraction is sent after the store succeeded, so the bank never holds a reading the platform cannot show again.
- **C carries the customer's name.** A search for a customer can only be run with the customer's name, so the keywords, which the bank's system supplies, are the first exit of the [personal data boundary](#personal-data-boundary) ([decisions: sources and list types](../decisions.md#sources-and-list-types), D1; [external lookups](#external-lookups)). The platform uses them for the search and stores nothing of a keyword search, its results included (storing them later would be a new decision): the pages found are processed and returned, not written to the platform's stores and not reused for another search; the snapshot a Case uses is pinned in the Case inside the bank, and the record of the search (`search_run`, as designed in [grounding search](external-sources.md#grounding-search-source-3)) stays with the Case too. The PoC's design of the grounding search, which stores and reuses fetched pages, is the one-application form of this flow.
- **The search interface is outside the region.** The external search service is an approved web search interface, a third party: where it processes a query and what the provider keeps are reviewed separately, before flow C is used. Only the pages it finds are used, never a generated answer: what is in them is read by the platform's own pipeline and Gemma, in the region, and no model of the provider reads or answers.

### The flow A lookup

A lookup is candidate retrieval: it brings back the public persons who could be the customer. Whether one of them is the customer is decided inside the bank, so the lookup needs what finds them, the name, and nothing that decides. A second field is sent for one reason only: a common name returns many persons who are plainly someone else, and fetching them serves nobody.

| Field of the Case | In a lookup | Why |
|---|---|---|
| name forms (as written, Traditional, romanized) | always | the key the persons are found by |
| birth year | yes, the year only | leaves out persons whose stated birth year or age cannot be the customer's |
| gender | not sent today | only a list Profile's own gender field concludes `NO_MATCH` (reason below) |
| everything else the [personal data boundary](#personal-data-boundary) names | never | each points at one person, or ties the lookup to a Case |

Gender is not sent because inside the bank only a list Profile's own gender field concludes `NO_MATCH`; a gender read from a text next to a name does not ([opposite genders](identity-adjudication.md#opposite-genders)), and every gender the platform holds is read from a text, so it could leave nobody out by it.

What the platform may do with the birth year:

- **It leaves out a person only where the bank's own rule would conclude `NO_MATCH` on the same facts**, the [two-year conflict on stated values](identity-adjudication.md#two-year-conflict-on-stated-values), under that rule's own conditions, all of them:
  - the person is named by a full name form; a masked or anonymised person (王○明, 王姓男子) is always returned;
  - every stated birth year and age of that person is off, not just one: a stated birth year three or more years from the customer's, a stated age whose possible birth years at the report date are all three or more years away. Two dates in years two apart can be little more than a year apart, so a difference of two years counts as not off;
  - an age counts only against the page's publication date: not against an update date, and never an age the text gives for an earlier time (時年);
  - the person has no published identifier fragment, which the bank could still compare;
  - the birth year comes from a customer whose full date of birth is known; for a customer known by the year only, none is sent.
- **A person with no stated birth year or age is returned**, and so is one whose age has no report date to count from. Missing is not a conflict.
- **The answer says how many persons were left out**, so the Case records that the lookup was narrowed and by how much; the bank does not see who they were.
- The platform compares nothing else and scores nothing: the returned persons carry their stated facts and sources, and the comparison is the bank's.

The narrowing is in the lookup from the start. It applies the conditions of the rule in force inside the bank at year precision, so a person it leaves out is one that rule would have concluded on; a change to that rule changes the narrowing with it. How often that rule is wrong on real labelled pages is not measured yet ([open question](../plan/open-questions.md#external-sources)); a lookup by the name alone, without the birth year, stays possible and returns everyone.

**What the platform keeps of a lookup: nothing.** The parameters travel in the request body, never in the URL, so they stay out of access logs. BigQuery keeps a history of the queries run against it; whether a lookup's parameter values appear there is to be confirmed before the lookup is built, and if they do, lookups are served from a copy without such a history, or that history is handled as data holding customers' names.

**What the fact store holds** is public data only, one extraction version per row, and no lookup, lookup log, customer field or comparison result: [the fact store](platform-contract.md#the-fact-store-bigquery). The operations the bank calls, their keys and the shape of an answer: [platform contract](platform-contract.md).

### Invariants

1. Customer data leaves the bank only as the [personal data boundary](#personal-data-boundary) lists.
2. The cloud stores public data only. Public data can still be personal data (a news page names people, [web text](external-sources.md#sources-whose-text-may-be-used)), so it needs retention and access rules; how long it is kept is [open](../plan/open-questions.md#external-sources).
3. Every fact the cloud returns carries its source and the original text it rests on; a fact the checker cannot tie to the text is marked, not dropped silently and not repaired.
4. A missing reading stays missing from the cloud to the report: no default value stands in for it.

Comparison, the list check, the decision and the report are made on-premises, by rules and algorithms ([the split](#the-split)). Open items of the target deployment: [open questions](../plan/open-questions.md#target-architecture).

### What the PoC has of it

The one place that maps the target's components to today's code.

| Target | In the PoC today |
|---|---|
| Two systems joined by a service API | two hosts: the bank's `Aml.Api` and the platform's `Aml.Platform`, which serves `readText`, `readUrl` and `getDocument` ([platform contract](platform-contract.md)); with `Platform:Url` set the bank host takes a Case's stage readings, the digests of its attached news and its received pages from it, and composes no stage model and no news model, so no public text is read on the bank host; unset (the default) it reads them itself as one application. Each host has a container image (`deploy/Dockerfile`, targets `bank` and `platform`: the unprivileged user, the lock files' packages, a build context that admits `src/` and the licence notices only, so no supplied data can enter an image), and `deploy/compose.yaml` runs the two on one machine joined only by `Platform:Url`, both on a read-only file system with one volume each for its database: the bank host's holds its Cases, lists and jobs, the platform's only the received pages and their fetch jobs. Nothing is deployed to a cloud or a cluster yet; the definitions for both sides are written, never applied ([infrastructure definitions](#infrastructure-definitions)) |
| Flow B | built: `POST /api/pages`, the `FETCH_PAGE` job, the `web_page` record, a Case naming pages by `pageIds` and pinning the snapshot it used ([received URL](external-sources.md#received-url-source-2)); the fetch, the reading and the record run on the bank host in the one-application mode and on the platform with `Platform:Url` set, the bank pinning what it got in either ([where the page lives](external-sources.md#where-the-page-lives)) |
| Flow C | built in the one-application mode without a provider: the queries, the filter, the found-page gate, the `SEARCH_WEB` job, the `search_run` record and `POST`/`GET /api/cases/{caseId}/searches`, every host answering `SEARCH_NOT_CONFIGURED` until the provider (Gemini with Google Search grounding) is built; the platform's `searchWeb` is not built ([grounding search](external-sources.md#grounding-search-source-3)) |
| Flow A | decided for court judgments, not built ([court judgments](external-sources.md#court-judgments-source-1-outline)) |
| Fetcher and parser | built (`Infra/Web`) |
| Extractor with the three readers | built; the language model is reached through an Ollama endpoint, and both models are optional |
| Evidence checker | every field carries its raw value and location, and missing data is a finding; a separate check of quotes against the original text is not built |
| Cloud Storage, BigQuery, Scheduler | SQLite (`web_page`, one row per page, replaced when a new fetch is stored); a scheduler would only enqueue into the job table ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)) |
| List check, identity match, decision gate | built, with the list index in the one application (`list_profile`); 符合 is given on direct document evidence ([direct document match](identity-adjudication.md#direct-document-match)), on an uncommon name with its full birth date ([direct name and birth match](identity-adjudication.md#direct-name-and-birth-match)), on the same document and full birth date beside a name that only relates ([direct document and birth match](identity-adjudication.md#direct-document-and-birth-match)), on a legal person's equal registration or IMO number ([direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match)) and by the guarded match weight at its parameter set's thresholds; the score does not decide |
| Excel result with 符合 / 不符合 / 待審核 | the case workbook of one revision is built ([decisions: business API, data and workbook](../decisions.md#business-api-data-and-workbook)); the three labels are not yet its wording |
| Case reader scanning for new cases | cases arrive by `POST /api/cases` and `POST /api/batches` |

### Infrastructure definitions

`deploy/` holds the definitions of the split as code. **None of it has run against a real environment**: CI checks the syntax only (`tofu fmt`, `tofu validate`, `kubectl kustomize`), no cloud account or cluster is created by this repository, and no key is handled. Who applies them, and when, is the user's decision. How to validate and apply: [`deploy/README.md`](../../deploy/README.md).

| Folder | Defines |
|---|---|
| `deploy/cloud/` (OpenTofu, `asia-east1`) | the platform as one Cloud Run service from the `platform` image, with its own service account and no key; the Artifact Registry repository; egress through Direct VPC egress and Cloud NAT on one reserved address, with firewall rules allowing only TCP 80 and 443 to the internet and denying private and link-local ranges (the second line behind the fetcher's own guard, `UrlGuard`); startup and liveness probes on `/health`; a Cloud Storage bucket for document text, without versioning or soft delete so a deleted text is gone; the BigQuery dataset with the six tables of the [fact store](platform-contract.md#the-fact-store-bigquery), each partitioned one requiring a partition filter |
| `deploy/onprem/` (Kustomize) | the bank host as one Deployment, with its Case database on a persistent volume, its settings in a ConfigMap, the compose file's security context and an in-memory `/tmp` (uploads buffered there are customer data); its network policy |
| `deploy/observability/alerts.yaml` | Prometheus alerting rules on the metrics the hosts emit today |

What the definitions do not yet carry, because the code or the contract does not:

- **The platform loses its pages on restart.** It keeps the received pages and their `FETCH_PAGE` jobs in a SQLite file ([operating it](platform-contract.md#operating-it)), and Cloud Run's file system is in memory, so a restart, a scale-in or a new revision empties it. The service therefore runs as exactly one instance, always on, and no disk or database is added to hide this: it ends when the code writes pages to Cloud Storage and BigQuery.
- **The bucket and the fact-store tables are not written by any code yet.** The tables carry the contract's columns, types, partitioning and clustering ([the fact store](platform-contract.md#the-fact-store-bigquery)); no policy tag, retention or "current" view is defined, as each is open there. The platform's service account is granted no access to either: when the code that writes exists, it gets table-level append rights and `bigquery.jobUser`, not dataset-level `dataEditor`, which could drop the append-only tables and runs no query.
- **The bank cannot yet call the platform as defined.** Only the bank side's identity may invoke the service (no public access; the variable refuses `allUsers` and `allAuthenticatedUsers`), but the bank's client sends no identity token today ([identity of the caller](platform-contract.md#operating-it), not built).
- **Applying it costs money before it is used.** The always-on Cloud Run instance, the Cloud NAT gateway and the reserved address bill continuously from the apply, with no traffic, while the bank cannot call the service yet.
- **The platform's ingress is internal only**: it is reachable from its VPC and from networks joined to it, never from the internet. The bank's connection to it (Interconnect or VPN, with a Private Service Connect endpoint) is not chosen and not defined here.
- **No retention rule** on the bucket: how long public data is kept is [open](../plan/open-questions.md#external-sources).

**What each side's network rule enforces.** On-premises, the namespace denies all traffic by default; the bank host may send only to DNS, to the platform's address and to the telemetry collector inside the cluster, and is reached only from namespaces the bank labels as callers. A network policy limits the addresses and ports a connection may reach, nothing more: it does not by itself make "customer data leaves only as the [personal data boundary](#personal-data-boundary) lists" true, which stays the code's rule (what the bank host puts in a request to the platform, or in the telemetry it exports). What it does not cover:

- **DNS.** Queries go to the cluster resolver, which forwards any name outward, and a name can carry data (a changed `Platform:Url` whose host name encodes a value is resolved even though the connection is then dropped). Closing this needs the cluster network plugin's DNS policy or an egress gateway; not built here. The resolver's labels are per cluster (kube-dns in `kube-system`; OpenShift's in `openshift-dns`, on port 5353) and are to be set.
- **A proxy at the platform's address.** If the address the policy allows is a shared egress proxy or a Private Service Connect endpoint for a bundle of Google APIs, the policy allows the first hop only; the allowlist of the platform's host alone must be enforced there. A standard policy matches addresses, not host names: the platform's address is a placeholder for the bank's network team, and matching by name needs the plugin's FQDN policy or an egress gateway.
- **Telemetry.** The bank host exports to the collector over plain OTLP/gRPC inside the cluster, and the spans carry Case ids (`url.path`, `aml.case_id`; [what does not cross](platform-contract.md#what-does-not-cross)): they are readable on that path and by the collector, and where the collector sends them next is its own configuration.
- **A plugin that does not enforce it.** Kubernetes accepts network policies on any cluster, but only a network plugin that enforces them (Calico, Cilium, OVN-Kubernetes, among others) applies them; on another, nothing is limited. Check the cluster's plugin, and that a connection from the namespace to an address not allowed fails.

In the cloud, the platform's page fetches leave from one reserved address, so a site, or the bank, can tell them apart; its firewall allows TCP 80 and 443 to the internet and denies private and link-local ranges, ranges to revisit when the bank's network is joined to the platform's.

**Alerts.** Each of the four alerts the deployment needs rests on a metric of its whole signal ([telemetry](../plan/poc-delivery-plan.md#service)): the platform's unavailability on the bank host's `503 PLATFORM_UNAVAILABLE` answers (`aml.platform.unavailable`) plus the batch attempts failing with it (`aml.job.attempts`); jobs reaching `DEAD_LETTER`, whichever way (`aml.job.attempts`); the share of stage reader calls without an answer, per host and reader (`aml.stage.reader.calls`; the second look after the vote is not in it); and the share of Case analyses over 10 s (`aml.analysis.duration`; the default buckets end there). The platform's unavailability fires on repeated failures, not one; a dead letter fires on its first occurrence too, including the first of its kind after a process start; the missing-answer share needs a minimum number of calls. A platform that hangs inside a batch job is counted only because `deploy/onprem/bank.yaml` sets `Platform:TimeoutSeconds` below `Batch:Timeout` ([platform settings](pipeline-api-and-batch.md#platform-settings)). The hosts export OTLP over gRPC, traces, metrics and logs to one endpoint, so the metrics reach Prometheus through an OpenTelemetry Collector, and the rules' `job` label holds `service.name` only if the collector and Prometheus are configured to put it there ([`deploy/README.md`](../../deploy/README.md)). No alert probes the platform's health; Cloud Run restarts it when `/health` fails. The rules' expressions are not checked by any tool here, and every threshold is a placeholder, to be measured.

## Security and privacy

### Personal data boundary

This section is the one list of what customer data may leave the bank; other documents link here.

- Data Processing handles list and public data only ([operating architecture](#operating-architecture)). In the target deployment, where it is the cloud platform, the two exits below pass through it on their way, and it stores nothing of either ([three data flows](#three-data-flows)).
- Runtime Query receives customer and related-party data and keeps it inside the bank. Customer data leaves the bank in two places only ([decisions: sources and list types](../decisions.md#sources-and-list-types)):
  1. **a keyword search** (the grounding search, D1; flow C): the screened subject's name forms (as written, Traditional, romanized) with fixed keyword lists, to the search service ([external lookups](#external-lookups)). Built with Gemini (`Infra/Search/GeminiWebSearch`, [grounding search](external-sources.md#grounding-search-source-3)): one `generateContent` request per sent query, whose body holds the query string in `contents[0].parts[0].text` and the fixed tool `{"google_search": {}}`, and nothing else; its headers are the API key (`x-goog-api-key`, the bank's credential, no customer field), `Accept` and `Content-Type`; no trace context or cookie. Then each cited source's Google redirect link (`vertexaisearch.cloud.google.com`) is resolved by a `GET` of the link as Google gave it, with no body and no header of the bank's: it carries no customer field, though Google can tie it to the query it answered;
  2. **a lookup of collected public data** (flow A): the name forms and the customer's birth year, the year only, and only for a customer whose full date of birth is known ([the lookup](#the-flow-a-lookup)).

  Beside these two, list data that came with a Case leaves in one place (user, 2026-12-05; [decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)): **the news attached to a candidate Profile, with that Profile's names**, sent to the platform to be read there. It is the list vendor's public text and the list's names, no customer field; but a candidate is in the Case because its name is like the customer's, so the request shows the platform which list persons the bank is looking at, as a keyword search shows the name. The platform stores nothing of such a request that ties it to a Case. Built as `readText` ([platform contract](platform-contract.md#operations)), used when `Platform:Url` is set; one request per analysis (`CaseAnalyzer.NewsReadingRequests`) carries exactly:
  - per hit list Profile with attached news, its news texts and its names, each text's publication date (a plain date, public metadata of the item) and whether the Profile is read for its digests only (`digestOnly`). The hit list Profiles with news are the candidates the bank's own vendor screening returned for this customer, with the news the vendor attached; a Profile the list search alone found carries no news file, so it is never sent;
  - per pinned page, every person of the page with a readable name, in the page's order: the page's text, the names the platform itself read for that person and the page's publication date. Every pinned page is asked, whether or not anyone on it resembled the customer: the page items are a function of the Case's pinned pages alone, so neither which page nor which person resembled the customer leaves; the bank picks the hit persons' digests from the answer itself and does not use the rest. Which pages a Case pins is known to the platform anyway (it keeps them and served them by id, `getDocument`);
  - once per request, the analysis date (a plain date, the day the analysis runs).

  What this shows the platform, beyond the texts: the names of every list person the Case holds a hit on whose Profile has news, of every list type. Since the digests are read on the platform (change 161) this includes Sanction, PEP and RCA Profiles, so a Case whose only hits are such Profiles with attached news now sends their texts, which shows that the customer was screened with a hit of that kind; `digestOnly` shows, per Profile, whether the Profile's categories and the candidate row's flags gave an ADVERSE_MEDIA condition. `digestOnly` stays: dropping it would have the platform read the stage of every item with its stage models, and the language model's one budget per analysis, spent on texts the bank does not need, could leave an ADVERSE_MEDIA item without an answer (`STAGE_READER_NO_ANSWER`) and so change a decision; a page person's stage is already stored with the page. And one request groups a Case's texts: the platform sees which Profiles and pages one analysis read together. A re-analysis asks again with the same public inputs (the pinned pages, the stored Profiles and news), so the platform sees the same request again. No title, publisher, document id, Profile id, Case id or customer field is sent, and no trace context (`traceparent`, `tracestate`, `baggage`) or cookie: the platform starts its own trace, and a `getDocument` call, a `readText` call and a Case are tied together only by their time. The digest's citation and summary are made in the bank.

  Nothing else of the customer leaves: never a full date of birth, an identifier or a hash of one (the identifier space is small enough to reverse), an address, a phone number, an email, an account, an employer, a related party, `subjectRef` or a Case id. A received URL (flow B) and a page fetch carry no customer data. Results stay in the Case store inside the bank. The keyword search sends the query only on a host with `Search:Provider` set (none by default, [grounding search](external-sources.md#grounding-search-source-3)), and the lookup is not built, so a PoC host without that setting sends no customer data out ([state](../plan/poc-delivery-plan.md#state)).
- No external AI service reads anything for a decision today, in either half; that is the state of the PoC, not a ruling. The one hosted model called is Gemini, as the grounding search's provider (user, 2026-12-08), and only its cited sources are used, never its generated text. Whether the platform, which reads public text only, may call a hosted model of an outside provider is open (user, 2026-12-05: a measurement with one is planned first): what such a call would carry is public text and list persons' names, never a customer field, and what has to be settled is where the provider processes and keeps it, as for the search interface, a pinned model version in the lineage, and what happens when it gives no answer. The models that read attached news run where the news is read: in the one-application mode inside the bank, with `Platform:Url` on the platform's host only (the bank host then composes none): the small ONNX models in the process, and the optional large language model ([three readers](watchlist-and-adverse-information.md#three-readers)) on an Ollama endpoint the bank runs (`StageModels:LlmUrl`). A call to it carries only the attached news text and the Profile's names, as person 1 of a fixed prompt; never a customer or related-party field, and nothing the customer side supplied. The [page judgment](external-sources.md#page-judgment) calls the same endpoint with a received page's text alone, on the host that reads the page. The endpoint is inside the bank's network; its URL is configuration, so pointing it at an outside host is a deployment decision to refuse. The target deployment moves the reading of public text, with these models, to the cloud platform in Taiwan, where they see public text only ([the models in the extractor](#cloud-the-aml-public-data-platform)).

### External lookups

The system's own external calls ([external sources](external-sources.md)) are a received URL, the grounding search and the judgment sync (status per source: [state](../plan/poc-delivery-plan.md#state)); checks made outside the system for [verification records](watchlist-and-adverse-information.md#verification-records) follow the same rules:

- **URL guard** (built, `Infra/Web/UrlGuard`): a URL the system fetches is untrusted input, and a request it makes on someone's behalf must never reach the bank's own network (SSRF). It runs before every request, each `robots.txt` request and every redirect hop included:
  - the URL is absolute `http` or `https`, holds no user name or password, uses port 80 or 443 and has at most 2,048 characters (`Core/Pages/PageUrl.Broken`);
  - every address the host resolves to is public, not just one: no loopback (127/8, `::1`), private (10/8, 172.16/12, 192.168/16), link-local (169.254/16, `fe80::/10`, `fec0::/10`), unique-local (`fc00::/7`), carrier-grade NAT (100.64/10), this-network (0/8), multicast, reserved (240/4) or unspecified (`::`) address, nor 192.0.0/24 or 198.18/15. An IPv4 address inside IPv6 (mapped `::ffff:`, NAT64 `64:ff9b::/96`, 6to4 `2002::/16`) is judged as that IPv4 address; Teredo (`2001::/32`), SIIT (`::ffff:0:0/96`), local-use NAT64 (`64:ff9b:1::/48`), the discard prefix (`100::/64`) and the IPv6 documentation prefixes (`2001:db8::/32`, `3fff::/20`) are refused. The IPv4 documentation ranges (192.0.2/24, 198.51.100/24, 203.0.113/24) count as public: they route nowhere, and the tests' stub site uses one. A host written as a number (`2130706433`, `0x7f000001`, `0177.0.0.1`, `127.1`, `[::ffff:a00:1]`) is the address it denotes;
  - the production handler resolves the host again when it connects and connects only to those checked addresses, so a name that changes its answer between check and connect (DNS rebinding) is refused too. It uses no proxy, so the check sees the real destination, and keeps no cookies.

  A refusal is the page problem `URL_NOT_ALLOWED` (the page `REFUSED`), and the refused address is never requested. Not built: the bank's own public ranges as non-public addresses (added to `UrlGuard.IsPublic`), and the rules an egress proxy would need. The fetcher's own limits (one request at a time per site, per-site state in memory with a cap) are in [external sources](external-sources.md#common-path).

- **Domain allowlist** (decided; the mechanism is built with the grounding search as `Search:AllowedHosts`, its rules in [filtering](external-sources.md#grounding-search-source-3), its content open). New sources come only from a maintainer-managed domain allowlist: company registry (MOEA), government sites (Judicial Yuan, FSC, Banking Bureau), mainstream media. No forums, blogs, content farms, aggregators or wikis. A search engine is only an entry point; the cited URL must be on the allowlist, and so must the URL a found page ends at after its redirects (one test for both; a page that leaves the list is not read into the Case), and a result snippet is never evidence.
- URLs attached to the Profile or case, and a URL received for screening, are recorded as "attached" and exempt from the allowlist (not from the URL checks against internal addresses); that exemption does not mean the full text was read or that the content supports identity. A newly found URL is never marked as attached.
- Queries use only the name or company name (the customer's under D1; as written, Traditional, romanized) plus fixed keyword lists. Dates of birth, document numbers, addresses, phone numbers, emails, accounts, employers, `subjectRef`, Case ids, ID-like strings, a name form holding four or more digits in total, and a name form holding a search operator never go into a query (adding an employer or a city is a planned extension needing its own decision, [external sources](external-sources.md#grounding-search-source-3)); a blocked query is recorded, not rewritten to get around the block.
- Only the search service receives a query (in the target deployment, by way of the public-data platform in the cloud); fetching a page sends no customer data. Query texts are stored with the Case (`search_run`), never in general logs.
- URL present, URL allowed and full text retrieved are recorded separately. A Factiva redirect that does not open is recorded as attached but unread.

**Query and lookup.** A *query* is what the system sends to a search service: name forms and fixed keywords, under the rules above. A *lookup* is the bank's system asking the cloud platform for the public data it collected (flow A), as [the flow A lookup](#the-flow-a-lookup) describes.

### Controls

- least-privilege service and database identities;
- TLS and approved secret management;
- OIDC/OAuth 2.0 authentication with policy-based authorization;
- immutable or tamper-evident audit events;
- no full document number, address, phone, email, DOB or raw Profile Notes in general application logs;
- sensitive evidence returned only by authorized Case API endpoints;
- retention, deletion and access policies aligned with bank compliance requirements.

### Data classification

The JSON Schemas of the stored records ([published schemas](pipeline-api-and-batch.md#published-schemas)) mark personal data with `x-sensitivity`: `PERSONAL` for names, dates of birth and death, addresses and summary text quoting them; `IDENTIFIER` for document, registration and reference numbers, masked or not, and any field that can hold one (the subject and Profile values of a comparison row). The Case, hit and Profile are returned whole by default, identifier values included ([decisions: business API, data and workbook](../decisions.md#business-api-data-and-workbook)). A consumer that passes data on, for example to a model, uses the marks to leave fields out, or asks for `view=summary`: the Case, hit and Profile summaries hold no `IDENTIFIER` field and no compared value, only names ([views](pipeline-api-and-batch.md#views), [retrieval](pipeline-api-and-batch.md#retrieval-and-merges)).

The case workbook leaves the system as a file, so it is the summary by default; `view=full` is asked for explicitly, and every workbook is sent with `Cache-Control: no-store`. Each workbook issued is logged with its Case, revision and view; who downloaded it is known once authentication is wired ([case workbook](pipeline-api-and-batch.md#case-workbook)).

`subjectRef` is the caller's opaque reference for the screened subject and appears in summaries and search URLs, so it must not be a customer, account or document number.

### Stored inputs

- The input files of every revision (`case_input`) and the `ANALYZE_CASE` job payloads are stored unmasked, so a later re-analysis can run on them; database access is restricted accordingly.
- The list database (`list_profile`) holds list data only: Profile versions with their SHA-256. A Profile import compares that hash with the Profile files in the Cases' stored inputs and queues `REANALYZE_CASE` jobs whose payload carries IDs and a version number, no customer data.
- A received page (`web_page`) holds public data only: its URL, main text and the persons it names. Its `FETCH_PAGE` payload is the page id and URL; no customer field reaches the page, its job or its reading. The text names people, so it is personal data like gathered text ([web text](external-sources.md#sources-whose-text-may-be-used)); `GET /api/pages/{pageId}` returns the summary, without text or stated values, unless `view=full` is asked for.

### Test data and documentation

Golden Case material records design test scenarios. It is not a legal finding and should not reproduce unnecessary personal identifiers in logs or public documents.

## Layers

- **L1 Data Integration**: acquire source data, preserve snapshots, technical formats and indexes.
- **L2 Business Capability**: extract business fields, adjudicate identity, evaluate source policy and manage Case decisions.
- **L3 API**: validate request, route Manage/Analyze/Explain operations and return contracts. Authentication is not built (identity provider pending).

## L2 modules

A modular monolith; the modules are folders and namespaces inside the four projects Core, Services, Infra and Api ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)). Beside them, `Aml.Platform` is the platform's host and `Aml.Hosting` the composition both hosts share; neither holds a module ([projects](../../AGENTS.md#projects-and-dependency-rules)).

```text
AML Screening Application
├── Case and Adjudication Management
├── Batch and Work Management
├── Extraction and Data Quality
├── Candidate and Identity Adjudication
├── Source Screening and Risk Assessment
└── Explanation and Reporting
```

| Module | Responsibilities | Spec |
|---|---|---|
| Case and Adjudication Management | create or retrieve Case by trigger idempotency key; accept AnalysisRevision; pin input and policy versions; persist stage outputs; preserve ImportedDecision and SystemDecision; publish an effective result only when completeness and version checks pass | [case management](pipeline-api-and-batch.md#case-management) |
| Batch and Work Management | create BatchJob and BatchItem; control concurrency, timeout, retry and checkpoint; isolate failures; preserve job lineage to Case and AnalysisRevision; prevent repeated aliases from causing repeated Profile work | [pipeline, API and batch](pipeline-api-and-batch.md) |
| Extraction and Data Quality | parse supported source formats; preserve raw value, normalized value, precision and evidence location; normalize multilingual names, dates, countries, documents and Taiwan addresses; emit MISSING, UNPARSEABLE, AMBIGUOUS and FIELD_CONFLICT without inventing data | [extraction and normalization](extraction-and-normalization.md) |
| Candidate and Identity Adjudication | generate CandidateHit records; deduplicate into CandidateProfile by Profile key; group correlated evidence; apply temporal/role consistency and hard-conflict policies; produce NO_MATCH, REVIEW, PROBABLE_MATCH or MATCH (direct document match, direct name and birth match, direct document and birth match, direct entity identifier match, guarded match weight) | [identity adjudication](identity-adjudication.md) |
| Source Screening and Risk Assessment | determine list types and source conditions (`SourceConditions`); combine identity and source condition into ScreeningAssessment (`AssessmentPolicy`); evaluate DispositionPolicy (Article 22, advisory) | [sanctions](watchlist-and-adverse-information.md), [PEP/RCA](watchlist-and-adverse-information.md), [watchlist](watchlist-and-adverse-information.md), [disposition recommendation](watchlist-and-adverse-information.md) |
| Explanation and Reporting | assemble facts, inferences, decisions and limitations without re-deciding; display evidence, reason codes, version and completeness; provide the explanation and audit view as API responses | [pipeline, API and batch](pipeline-api-and-batch.md#rest-resources) |

## Write ownership

Only Case and Adjudication Management publishes Case state. Other modules return typed results. This prevents concurrent modules from overwriting each other.

## Terms

- **CandidateHit**: one retrieval occurrence from a name or route.
- **Code catalog**: the meaning of every code the system emits (reason codes, evidence details, findings, problem types), served by `GET /api/codes`; it is the reference for codes, ahead of any list in these documents.
- **Lineage**: what an analysis revision was computed from: input file hashes, Profile list versions and rule-set versions.
- **CandidateProfile**: a unique source Profile after hit deduplication.
- **EvidenceGroup**: correlated evidence for one identity dimension.
- **HardConflict**: approved, source-supported conflict that can exclude a pair; the rules are listed in the [hard conflict gate](identity-adjudication.md#hard-conflict-gate).
- **PROBABLE_MATCH**: internal high-priority REVIEW classification.
- **ImportedDecision**: decision imported from a legacy or external process.
- **SystemDecision**: automated result of the system's rules, as opposed to an ImportedDecision.
- **GoldenCase**: fixed, versioned regression scenario.
- **ValidationBacklog**: pending scenario that restricts related automation but does not block core design.
- **Screened subject**: the customer or related party actually compared with a Profile; comparisons use only that person's data. Other people in the Case (e.g. the account holder when a related party is hit) are case context only.
- **Related party (關聯方)**: a person screened together with the customer in a Case. Not the list type RCA.
- **Hit**: one distinct Profile matched by the customer or a related party; aliases and repeated rows do not add hits.
- **Hit prerequisite**: NAME, NATIONALITY, GENDER; compared and shown, never counted as support ([hit prerequisites](identity-adjudication.md#hit-prerequisites-and-direct-identifiers)).
- **Direct identifier**: full DOB or comparable document key, usable only when present on both sides; birth year or age alone does not count ([direct identifiers](identity-adjudication.md#hit-prerequisites-and-direct-identifiers)).
- **DispositionRecommendation**: Article 22 recommendation, ON_LIST (符合名單) or NOT_ON_LIST (非名單), separate from identity.
- **VerificationRecord**: a check (employment, region, identity, judgment party, other) with search outcome and conclusion, performed and recorded outside the system; the system lists the triggered checks as pending.
- **PEP**: politically exposed person. **RCA**: a PEP's relative or close associate. **SIE**: state-owned or state-invested enterprise. **SIP**: Dow Jones Special Interest Person; mapped by subcategory, not SIE.
- **Predicate offence**: a crime producing proceeds that can be laundered; counts as AML-related.
- **Delivered judgment (已宣判)**: any instance has ruled, final or not; indictment, procedural rulings and investigation do not count.
- **Query** and **lookup**: [external lookups](#external-lookups).

### States

| Kind | Values |
|---|---|
| Identity | `NO_MATCH \| REVIEW \| PROBABLE_MATCH \| MATCH`; MATCH on direct document evidence, an uncommon name with its full birth date, the same document and full birth date, a legal person's equal registration or IMO number, or the guarded match weight at its parameter set's thresholds ([decision policy](identity-adjudication.md#decision-policy)) |
| Source condition | `HIT \| NOT_HIT \| UNKNOWN` |
| List type | `SANCTION \| PEP \| RCA \| SIE \| OFFICIAL_WANTED_LIST \| OTHER_OFFICIAL_LIST \| ADVERSE_MEDIA \| BANK_INTERNAL_LIST \| UNKNOWN` |
| Comparison | `EXACT \| PARTIAL \| CONFLICT \| UNCERTAIN \| SUBJECT_MISSING \| PROFILE_MISSING` |
| Source flag | `YES \| NO \| MISSING \| UNPARSEABLE` |
| AML relevance | `RELATED \| UNRELATED \| UNCERTAIN` |
| Disposition recommendation | `ON_LIST \| NOT_ON_LIST` |
| Pair screening | `HIT \| NO_HIT \| REVIEW \| NOT_APPLICABLE \| NOT_EVALUATED`; a Case result `NOT_EVALUATED` marks an incomplete analysis, which never becomes the effective revision ([case-level result](pipeline-api-and-batch.md#case-level-result)); queued, running and failed work is the job's status ([job statuses](pipeline-api-and-batch.md#durable-batch-execution)) |
| Value state | `PRESENT \| MISSING \| AMBIGUOUS`; an unreadable value is an `UNPARSEABLE` finding |
| Case | `OPEN \| IN_REVIEW \| CLOSED` |

### Policy families

- `IdentityDecisionPolicy`, with `HardConflictGate`: identity decision
- `SourceConditions`: list-type determination and source conditions for every list type
- `AssessmentPolicy`: [combination matrix](pipeline-api-and-batch.md#combination-matrix) and review priority
- `DispositionPolicy`: advisory Article 22 recommendation

Identity, source-condition, assessment and disposition outputs carry reason codes. Source conditions carry their policy version, and each revision's lineage records the source-condition policy, code catalog, schema and app versions; every code is defined in the [code catalog](#terms).
