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
- the explanation of every system decision ([case and explanation: the explanation](../domain/case-and-explanation.md#the-explanation));
- batch execution, retry, idempotency and analysis revision;
- API with OpenAPI / Swagger UI ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).

### Excluded for Phase 1

- unrestricted web search ([grounding search](external-sources.md#grounding-search-source-3));
- OCR where structured HTML is available;
- universal news event extraction;
- automatic identity decisions for organization, vessel and other non-person Profiles beyond an equal valid registration number of an organisation record or an equal valid IMO number between a ship and a vessel record (MATCH by the user's rulings within their limits, [direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match)): they are retrieved, deduplicated and kept with their source conditions, and every other entity pair stays REVIEW (any other equal number PROBABLE_MATCH, external REVIEW), never NO_MATCH, until the entity rules are validated with an entity Golden Case ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities), [evidence groups](identity-adjudication.md#evidence-groups));
- any model's verdict as the identity decision or the score, and AI-assigned match probabilities ([decisions: identity and identification](../decisions.md#identity-and-identification));
- photo or face comparison;
- the scoring rule's score deciding a result: ruled out, not deferred (user, 2026-12-07; [case and explanation: the evidence score](../domain/case-and-explanation.md#the-evidence-score), [scoring rule](scoring-rule.md#purpose)); the match weight's parameter set is the one set the user ruled may decide, under its guards ([calibration weight](identity-adjudication.md#calibration-weight));
- any UI;
- the human workflow ([case and explanation: identification, not disposition](../domain/case-and-explanation.md#identification-not-disposition); [decisions: identity and identification](../decisions.md#identity-and-identification)).

## Capability exposure policy

- Automatic NO_MATCH: from the validated hard-conflict rules, listed once in the [hard conflict gate](identity-adjudication.md#hard-conflict-gate), and from the match weight under its guards once its parameter set has a lower threshold, which the default set does not ([calibration weight](identity-adjudication.md#calibration-weight)).
- Automatic MATCH: from the direct document match, the direct name and birth match, the direct document and birth match and, for a legal person, the direct entity identifier match, and from the match weight under its guards once its parameter set has an upper threshold. The scoring rule: [the evidence score](../domain/case-and-explanation.md#the-evidence-score) ([scoring rule](scoring-rule.md)). A unique-identifier agreement that none of these concludes is PROBABLE_MATCH ([decision policy](identity-adjudication.md#decision-policy)).
- PROBABLE_MATCH: high-priority review only.
- PEP, Sanction and RCA candidates: no blanket human review; the identity decision gives the [combination matrix](../domain/screening-and-sources.md#combination-matrix)'s cell for every list type ([decisions: identity and identification](../decisions.md#identity-and-identification)). A wrong automatic NO_MATCH on a sanctioned person is the most expensive error the system can make; what guards against it and what is not yet shown: [Sanction review priority](../domain/screening-and-sources.md#review-priority), [what is not yet shown](watchlist-and-adverse-information.md#review-priority-and-what-is-not-yet-shown), [open questions](../plan/open-questions.md#identity-policy).
- Decisiveness: the system exists to conclude MATCH or NO_MATCH wherever the evidence allows; REVIEW is the remainder, and the decided rate is the primary measure ([decisions](../decisions.md#identity-and-identification)); the rules conclude, the score explains.
- Article 22 recommendations: [identification, not disposition](../domain/case-and-explanation.md#identification-not-disposition) ([disposition recommendation](../domain/screening-and-sources.md#disposition-recommendation)).
- Source updates: [what starts an analysis](../domain/case-and-explanation.md#what-starts-an-analysis) ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).

## What evidence is worth reading

The principles every reader, rule and measurement is judged by; the specs apply them.

1. **Public documents serve the match.** News, judgments, agency releases and web pages are read to help decide whether a Case matches. A fact is worth extracting only if it can support MATCH or NO_MATCH and has a counterpart on the customer record; anything else is not built, tuned or measured.
2. **Three outcomes change a Case today**: NOT_APPLICABLE, NO_HIT and HIT, by the [combination matrix](../domain/screening-and-sources.md#combination-matrix) (`Cases/Assessment/Assessment.cs`, `AssessmentPolicy.Combine`); HIT needs an automatic MATCH ([direct document match](identity-adjudication.md#direct-document-match), [direct name and birth match](identity-adjudication.md#direct-name-and-birth-match), [direct document and birth match](identity-adjudication.md#direct-document-and-birth-match), [direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match), or the match weight at its thresholds) on a HIT condition, and every other pair is REVIEW. Support evidence short of MATCH (PROBABLE_MATCH, partial support) changes only review priority and the explanation, and the legal stage only the explanation and, for a page person, a condition's HIT or UNKNOWN, which combine alike unless the identity is MATCH.
3. **A wrong MATCH or NO_MATCH costs far more than a REVIEW.** A rule concludes only where the evidence is direct or its error risk is measured; the decided rate is judged after that, never in its place.
4. **Synthetic sets check logic.** Decided rates on the synthetic sets show that the rules do what the specs say; they are not performance figures.
5. **The real Case shape** (fields, no data). The customer side has a full birth date, gender, document number with its type and issuing country, nationalities, a coded occupation, alias, title, birth place and addresses; no employer name and no relatives. The vendor Profile is in English, often without a birth date, with names, gender, country rows, a relatives table, a category and free-text notes. Attached news has a dated header. The case file carries the bank's recorded decision and reason per candidate row, read as an imported decision and never used as evidence ([extraction](extraction-and-normalization.md#file-layouts), [legacy review records](extraction-and-normalization.md#legacy-review-records)).
6. **What real documents allow** (the counts: [real material](../plan/poc-delivery-plan.md#real-material)). On agency releases and judgments names are mostly masked and an age or birth date beside a full name is essentially absent, so the [stated-value rule](identity-adjudication.md#two-year-conflict-on-stated-values) rarely fires there. Readings too rare on real material, or without a counterpart on the customer record (company and position: no employer field), are not built ([state](../plan/poc-delivery-plan.md#state)). The rules that read the Profile's own fields instead: [opposite genders](identity-adjudication.md#opposite-genders), [birth date stated in the Profile notes](identity-adjudication.md#birth-date-stated-in-the-profile-notes), [death before account opening](identity-adjudication.md#death-before-account-opening).

## Operating architecture

Rules and algorithms decide: the match is decided by explicit rules, and never by a model; a deterministic [scoring rule](scoring-rule.md) explains each pair's evidence ([the evidence score](../domain/case-and-explanation.md#the-evidence-score); [decisions: identity and identification](../decisions.md#identity-and-identification)). Models only read text upstream: the news models for the reviewer, and two optional stage models in the vote on the legal stage ([three readers](watchlist-and-adverse-information.md#three-readers)). It has two halves split by personal data.

- **Data Processing** handles lists and public data (official lists for Sanction/PEP/RCA, public news and court rulings, other public sources). It holds and uses no customer personal data and refreshes on a schedule or on an event.
- **Runtime Query** analyzes and adjudicates one Case. Customer personal data enters here; what may leave the bank is listed once in the [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary).

| Step | Half | Content | Module and spec | PoC status |
|---|---|---|---|---|
| 1 Acquisition and pre-processing | Data Processing | fetch files or data (PDF / HTML / API), clean and convert formats, parse structure (person, event, role, legal status) | Extraction and Data Quality ([extraction](extraction-and-normalization.md#sources-and-refresh)) | `.txt` and HTML export readers ([encoding](extraction-and-normalization.md#encoding), [HTML processing](extraction-and-normalization.md#html-processing)); a received URL ([received URL](external-sources.md#received-url-source-2)); the other sources: [state](../plan/poc-delivery-plan.md#state) |
| 2 Normalization | Data Processing | text (case, full/half width, Traditional/Simplified, romanization), date precision, fields (country, document, address) | Extraction and Data Quality ([extraction](extraction-and-normalization.md#name-normalization)) | built ([name normalization](extraction-and-normalization.md#name-normalization), [date precision](extraction-and-normalization.md#date-precision), [country roles](extraction-and-normalization.md#country-roles)) |
| 3 List index and Profile | Data Processing | list database of structured Profiles, search index (BM25 / n-gram / alias), Profile deduplication (merge the same person) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#retrieval-modes)) | built ([retrieval modes](identity-adjudication.md#retrieval-modes), [deduplication](identity-adjudication.md#profile-level-deduplication), [Profile import](pipeline-api-and-batch.md#profile-import)) |
| 4 Case input | Runtime Query | customer data (name, DOB, document, address, occupation, related parties) and case settings (chosen sources, query conditions) | Case and Adjudication Management ([pipeline](pipeline-api-and-batch.md#rest-resources)) | `POST /api/v1/cases` and `/api/v1/batches`; no case settings: every source in the input is used |
| 5 Candidate retrieval and deduplication | Runtime Query | name search (exact / BM25 / n-gram), Top N candidate list, merge into one Profile, fetch candidate data (named or automatic) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#profile-level-deduplication)) | built: the case table feeds `POST /api/v1/cases`; the other [retrieval modes](identity-adjudication.md#retrieval-modes) on request |
| 6 Field comparison and evidence | Runtime Query | name (Jaro-Winkler / Levenshtein), DOB (precision / conflict), document (type / issuer / number), address (structured / Jaccard), occupation (job / company), related parties (spouse / parents / related companies) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#comparison-measures)) | built; employment and relatives have no customer-side data yet ([comparison measures](identity-adjudication.md#comparison-measures)) |
| 7 Hard conflict and identity decision | Runtime Query | hard-conflict rules (DOB / document / event time), combined evidence decision (same person / different person / cannot tell) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#hard-conflict-gate)) | built |
| 8 Policy rules and recommendation | Runtime Query | Article 22, the 65% ruling, list conditions; system recommendation (on list / not on list / review) | Source Screening and Risk Assessment; DispositionPolicy ([disposition recommendation](../domain/screening-and-sources.md#disposition-recommendation)) | list conditions, combination matrix and advisory Article 22 built; the 65% ruling flagged, not applied ([the ruling](../domain/screening-and-sources.md#the-2026-10-14-ruling)); no AML risk scoring ([decisions](../decisions.md#validation-backlog-and-deferred-capabilities)) |
| 9 Report | Runtime Query | traceable report, formal record | Explanation and Reporting; Case management | Case summary, hit views and revision records built |

## Deployment

Phase 1 baseline:

- the bank's ASP.NET Core host (`Aml.Api`), which alone holds Cases and decides; by default it also reads attached news, fetches received pages and asks the search provider itself, as one application, and with `Platform:Url` set takes all three from the public-data platform's host (`Aml.Platform`: `readText`, the stage and the digests of attached news, which keeps nothing of a request, `readUrls` / `getDocument` / `getDocuments`, which keep the received page, public data, and `searchWeb`, the grounding search, its provider and allowlist the platform's, which keeps nothing of a query and the pages it found for a bounded time; [platform contract](platform-contract.md));
- one relational database: SQLite in the PoC, replaced by Microsoft SQL Server or Oracle ([persistence](pipeline-api-and-batch.md));
- one durable job table;
- OpenTelemetry traces, metrics and structured logs; trace context stays inside the bank host, and a platform request is joined to the bank call that caused it, inside the bank only, by a random [request id](platform-contract.md#request-id) the bank makes and logs before sending;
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
│ report (xlsx) ──► reviewer   │
└──────────────────────────────┘
```

| | On-premises (the bank) | Cloud (GCP Taiwan, asia-east1) |
|---|---|---|
| Half | Runtime Query | Data Processing, for the public sources |
| Holds | Cases, customer and transaction data, the KYC list, the Sanction / PEP list index (`list_profile`), every comparison, decision and report | public documents, the facts read from them, their sources and versions |
| Never holds | | a customer record, a Case id, a match result, a report |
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
| Result writer | writes the Case report with its evidence, through a sink a format (xlsx today), for a person to confirm | [decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report) |

The result is read by the bank's officers in Taiwan, so the report and every reviewer-facing text are in Traditional Chinese. A hit's and the Case's result are shown as 符合, 不符合 or 待審核, read from the pair and Case result of the combination matrix ([result labels](../domain/screening-and-sources.md#result-labels)): a source condition that does not hold is 不符合, and whatever is not concluded is 待審核, worded 符合（待審核） or 不符合（待審核） where it [leans](../domain/screening-and-sources.md#leaning-of-a-review) (the internal `PROBABLE_MATCH` on a unique identifier or strong support toward MATCH). They are defined by the approved comparison policy; none is a finding of money laundering. A person confirms the result ([identification, not disposition](../domain/case-and-explanation.md#identification-not-disposition); [decisions: identity and identification](../decisions.md#identity-and-identification)).

### Cloud: the AML public-data platform

| Service | Runs on | Responsibility |
|---|---|---|
| Service API | Cloud Run | the only door from the bank: link extraction, keyword search, returning results |
| Search orchestration | Cloud Run | calls the approved search interface with the keywords the bank's system supplied; composing further related strings is a later function, internal to the platform |
| Public-data processing | Cloud Run / Jobs | the pipeline below, for all three flows |
| Model inference | Compute Engine (GPU) | Gemma, in the region: reads public text for the extractor, and may be used in the search step (version below) |
| Public document store | Cloud Storage | original documents, their versions, retention |
| Public fact store | BigQuery | structured facts, their sources, the extraction version |
| Scheduler | Cloud Scheduler | starts the collection of court judgments |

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

| | A: court judgments, collected on a schedule | B: link extraction | C: keyword search |
|---|---|---|---|
| Started by | the scheduler | the KYC system sends news URLs, all of one request together | the KYC system sends the approved keywords |
| Leaves the bank | nothing for the collection; the lookup carries the name forms, the birth year and whether the customer is a natural or a legal person | the URLs | the keywords, which hold the customer's name |
| Cloud does | collects the judgments that changed, processes them | fetches the page, processes it | queries the approved search interface, filters the results by its allowlist, fetches and processes the pages of those kept, as in B |
| Stored in the cloud | yes | yes | nothing of the search; the pages found are held for a bounded time only ([the transient bound](platform-contract.md#transient-bound)) |
| Returned | on a lookup, the persons found, each with its document | the extraction, after it is stored | the results, and the extraction of the pages kept of them |
| Source ([external sources](external-sources.md)) | 1, court judgments | 2, a received URL | 3, grounding search |

- **A is collected without the bank and looked up by the bank.** The collection runs on the schedule and knows no customer. The bank's system then makes a lookup on the platform, through the service API, with fields of the Case, and receives the persons of that name with the judgments that name them; the news of flow B the platform has kept can be looked up with them. The lookup is the second exit of the [personal data boundary](../domain/contexts-and-boundaries.md#exits-for-customer-data), and the only one where more than the name leaves ([the lookup](#the-flow-a-lookup)).
- **B returns only what is stored.** The answer to a link extraction is sent after the store succeeded, so the bank never holds a reading the platform cannot show again.
- **C carries the customer's name.** A search for a customer can only be run with the customer's name, so the keywords, which the bank's system supplies, are the first exit of the [personal data boundary](../domain/contexts-and-boundaries.md#exits-for-customer-data) ([decisions: sources and list types](../decisions.md#sources-and-list-types), D1; [external lookups](#external-lookups)). The platform uses one query at a time for the search (`searchWeb`); what it keeps of the search and learns of the pages: [what the platform keeps](../domain/contexts-and-boundaries.md#what-the-platform-keeps). One call answers it: the platform filters the results by its allowlist and fetches, reads and judges the pages of those kept as in B, public data shared by page id with any received URL. Unlike B's, they are held for a bounded time only ([the transient bound](platform-contract.md#transient-bound), [decisions: sources and list types](../decisions.md#sources-and-list-types)). The snapshot a Case uses is pinned in the Case inside the bank, and the record of the search (`search_run`, [grounding search](external-sources.md#grounding-search-source-3)) stays with the Case too ([platform contract](platform-contract.md#operations)).
- **The search interface is outside the region.** The external search service is an approved web search interface, a third party: where it processes a query and what the provider keeps are reviewed separately, before flow C is used. Only the pages it finds are used, never a generated answer: what is in them is read by the platform's own pipeline and Gemma, in the region, and no model of the provider reads or answers.

### The flow A lookup

A lookup is candidate retrieval: it brings back the public persons who could be the customer. Whether one of them is the customer is decided inside the bank, so the lookup needs what finds them, the name, and nothing that decides. It looks in two sources, together or one of them: the court judgments the platform collects on a schedule, and the news submitted before by its URL and kept. Of news it can say only what those pages say, never that there is none. The birth year is sent for one reason only: a common name returns many persons who are plainly someone else, and fetching them serves nobody.

| Field of the Case | In a lookup | Why |
|---|---|---|
| name forms (as written, Traditional, romanized) | always | the key the persons are found by |
| natural or legal person | always | a legal person is not covered (below), so a lookup for one is refused instead of finding nobody |
| birth year | yes, the year only | leaves out persons whose stated birth year or age cannot be the customer's |
| the sources | when not both | the bank's choice of where to look, nothing of the customer |
| gender | not sent today | only a list Profile's own gender field concludes `NO_MATCH` (reason below) |
| everything else the [personal data boundary](../domain/contexts-and-boundaries.md#what-never-leaves) names | never | each points at one person, or ties the lookup to a Case |

Gender is not sent because inside the bank only a list Profile's own gender field concludes `NO_MATCH`; a gender read from a text next to a name does not ([opposite genders](identity-adjudication.md#opposite-genders)), and every gender the platform holds is read from a text, so it could leave nobody out by it.

What the platform may do with the birth year:

- **It leaves out a person only where the bank's own rule would conclude `NO_MATCH` on the same facts**, the [two-year conflict on stated values](identity-adjudication.md#two-year-conflict-on-stated-values), under that rule's own conditions, all of them:
  - the person is named by a full name form ([which forms conclude](identity-adjudication.md#age-stated-in-a-source));
  - every stated birth year and age of that person is off, not just one: a stated birth year three or more years from the customer's, a stated age whose possible birth years at the report date are all three or more years away. Two dates in years two apart can be little more than a year apart, so a difference of two years counts as not off;
  - an age counts only against the page's publication date: not against an update date, and never an age the text gives for an earlier time (時年);
  - the person has no published ID number, whole or masked, which the bank could still compare;
  - every day of the birth year is one the bank takes as a date of birth. It concludes nothing on a placeholder (1899-12-31, 1900-01-01) or on a day still to come, and the year alone does not say which day it is, so the years 1899 and 1900 and the current year leave nobody out;
  - the birth year comes from a customer whose full date of birth is known; for a customer known by the year only, none is sent.
- **A person with no stated birth year or age is returned**, and so is one whose age has no report date to count from. Missing is not a conflict.
- **The answer says how many persons were left out**, so the Case records that the lookup was narrowed and by how much; the bank does not see who they were.
- The platform compares nothing else and scores nothing: the returned persons carry their stated facts and sources, and the comparison is the bank's.

**Whom the name finds** is whom the bank would make a candidate: a document's person one of whose names, none masked, is EXACT to one of the customer's in the bank's own name comparison (`PersonKeys`). Not found, since the bank makes none of them a candidate: a masked or anonymised person (王○明, 王姓男子), and a name that agrees by its romanized reading alone.

**A legal person is not covered.** The keys are made of the persons a document names; the firms on a page are the [page judgment](external-sources.md#page-judgment)'s parties and have none. A lookup says whether its subject is a natural or a legal person, and one for a legal person is refused as not supported yet, never answered with nobody found ([open](../plan/open-questions.md#target-architecture)).

**An answer can be incomplete, and says so.** It says whether it is complete and, when not, why: more answers follow, judgments were asked for and no day's have all been collected and read, a part of the index could not be read, a document the name was found on holds no reading now, or some judgments of the days collected could not be read ([the codes](platform-contract.md#operations)). The bank must not then take a missing person as none. A common name comes in several answers, each with a token for the next; all of them together are the lookup. The answer also says which days' judgments are collected and read, how many of theirs could not be read, and of which kinds and courts: a judgment of another day, kind or court, or one of that number, is not known to be absent.

The narrowing is in the lookup from the start. It applies the conditions of the rule in force inside the bank at year precision, so a person it leaves out is one that rule would have concluded on (`StatedBirthYears`; `LookupNarrowingSweepTests` compares the two over the stated values, dates and birth years, for a customer with every field and pages that state more). It keeps one range of years a person, so where the stated values lie on both sides of the customer's year the person is returned, though that rule would conclude. The bank's rule gives way to strong support elsewhere; no fact of a page can give it today, since a page's person is compared by name and stated values alone (`PageCandidates.Profile`), so no other fact of the page holds a person. The judgment is made when the lookup is answered, on the page as it then stands, and nothing of it is stored: a change to that rule, to the reader or to the page changes the narrowing with it. How often that rule is wrong on real labelled pages is not measured yet ([open question](../plan/open-questions.md#external-sources)); a lookup by the name alone, without the birth year, stays possible and returns everyone.

**What the platform keeps of a lookup** is [nothing](../domain/contexts-and-boundaries.md#what-the-platform-keeps). The parameters travel in the request body, never in the URL, so they stay out of access logs. BigQuery keeps a history of the queries run against it, their parameters included, so a lookup is never one: it is answered from a copy of the name keys in memory ([a lookup never becomes a query](../plan/cloud-platform.md#packages-of-work)).

**What the fact store holds** is public data only, one extraction version per row, and no lookup, lookup log, customer field or comparison result: [the fact store](platform-contract.md#the-fact-store-bigquery). The operations the bank calls, their keys and the shape of an answer: [platform contract](platform-contract.md).

### Invariants

1. Customer data leaves the bank only as the [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary) lists.
2. The cloud stores public data only. Public data can still be personal data (a news page names people, [web text](external-sources.md#sources-whose-text-may-be-used)), so it needs retention and access rules; how long it is kept is [open](../plan/open-questions.md#external-sources).
3. Every fact the cloud returns carries its source and the original text it rests on; a fact the checker cannot tie to the text is marked, not dropped silently and not repaired.
4. A missing reading stays missing from the cloud to the report: no default value stands in for it.

Comparison, the list check, the decision and the report are made on-premises, by rules and algorithms ([the split](#the-split)). Open items of the target deployment: [open questions](../plan/open-questions.md#target-architecture).

### What the PoC has of it

The one place that maps the target's components to today's code.

| Target | In the PoC today |
|---|---|
| Two systems joined by a service API | two hosts: the bank's `Aml.Api` and the platform's `Aml.Platform`, which serves `readText`, `readUrls`, `getDocument`, `getDocuments` and `searchWeb` ([platform contract](platform-contract.md)); with `Platform:Url` set the bank host takes a Case's stage readings, the digests of its attached news, its received pages and the grounding search's results from it, and composes no stage model, no news model and no search provider, so no public text is read and no search service is called on the bank host; unset (the default) it reads them itself as one application. Each host has a container image (`deploy/Dockerfile`, targets `bank` and `platform`: the unprivileged user, the lock files' packages, a build context that admits `src/` and the licence notices only, so no supplied data can enter an image), and `deploy/compose.yaml` runs the two on one machine joined only by `Platform:Url`, both on a read-only file system with one volume each for its database: the bank host's holds its Cases, lists and jobs, the platform's only the received pages and their fetch jobs. Nothing is deployed to a cloud or a cluster yet; the definitions for both sides are written, never applied ([infrastructure definitions](#infrastructure-definitions)) |
| Flow B | built: `POST /api/v1/pages` (the URLs of one request together, a kept page read answered at once whatever its age), the `FETCH_PAGE` job, the `web_page` record, a Case naming pages by `pageIds` and pinning the snapshot it used, and a Case carrying its URLs (`pageUrls`: all submitted together, analysed at once with the pages already read, the rest pinned by its `PIN_CASE_PAGES` job as a new revision) ([received URL](external-sources.md#received-url-source-2)); the fetch, the reading and the record run on the bank host in the one-application mode and on the platform with `Platform:Url` set, the bank pinning what it got in either ([where the page lives](external-sources.md#where-the-page-lives)) |
| Flow C | built in both modes: the queries, the found-page gate, the `SEARCH_WEB` job, the `search_run` record and `POST`/`GET /api/v1/cases/{caseId}/searches` on the bank host, and the orchestration with its allowlist and provider (Gemini with Google Search grounding, composed when `Search:Provider` is set; not yet run against the live API) on the bank host in the one-application mode, else `SEARCH_NOT_CONFIGURED`, and on the platform behind `searchWeb` with `Platform:Url` set, which reads the pages found too ([platform contract](platform-contract.md#operations)); the presentation of results and the search in the report are not built ([grounding search](external-sources.md#grounding-search-source-3)) |
| Flow A | the platform's side of the lookup is built and runs in the service `evidence-api`: the name keys written with a reading, the index in memory and `lookupPersons` ([platform contract](platform-contract.md#operations)); on the bank host a Case's [judgment lookup](external-sources.md#the-judgment-lookup-of-a-case) asks it for judgments alone, the two not yet run together. The collection of [court judgments](external-sources.md#court-judgments-source-1) is built, started in the service `search` and read in `acquisition`; without the source's account, which does not exist yet, it collects nothing |
| Fetcher and parser | built (`Infra/PublicTextReading/Web`) |
| Extractor with the three readers | built; the language model is reached through an Ollama endpoint, and both models are optional |
| Evidence checker | every field carries its raw value and location, and missing data is a finding; a separate check of quotes against the original text is not built |
| Cloud Storage, BigQuery, Scheduler | SQLite (`web_page`, one row per page, replaced when a new fetch is stored); a scheduler would only enqueue into the job table ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)) |
| List check, identity match, decision gate | built, with the list index in the one application (`list_profile`); 符合 is given on direct document evidence ([direct document match](identity-adjudication.md#direct-document-match)), on an uncommon name with its full birth date ([direct name and birth match](identity-adjudication.md#direct-name-and-birth-match)), on the same document and full birth date beside a name that only relates ([direct document and birth match](identity-adjudication.md#direct-document-and-birth-match)), on a legal person's equal registration or IMO number ([direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match)) and by the guarded match weight at its parameter set's thresholds; the score does not decide |
| Excel result with 符合 / 不符合 / 待審核 | the Case report of one revision is built, written as an .xlsx file by its one sink ([decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)) and, like the API's summary sentences, words each hit's and the Case's result with the three labels ([result labels](../domain/screening-and-sources.md#result-labels)) |
| Case reader scanning for new cases | cases arrive by `POST /api/v1/cases` and `POST /api/v1/batches` |

### Infrastructure definitions

`deploy/` holds the definitions of the split as code. **None of it has run against a real environment**: CI checks them offline only (`tofu fmt`, `tofu validate`, `tofu test` against a mocked provider, a list of every resource that gives access, the deployment scripts against canned answers, `kubectl kustomize`, a build of both images), no cloud account or cluster is created by this repository, and no key is handled. Who applies them, and when, is the user's decision. How to validate and apply: [`deploy/README.md`](../../deploy/README.md).

| Folder | Defines |
|---|---|
| `deploy/cloud/` (OpenTofu, `asia-east1`) | the platform as the three services of [the platform on GCP](../plan/cloud-platform.md#services), a file a layer (below) |
| `deploy/onprem/` (Kustomize) | the bank host as a StatefulSet of one pod (the next starts only when the old one is gone, since both would write one SQLite file) with its own Kubernetes service account and a mounted token only Google accepts, with its Case database on a persistent volume, its settings in a ConfigMap, the compose file's security context and an in-memory `/tmp` (uploads buffered there are customer data); its network policy |
| `deploy/observability/alerts.yaml` | Prometheus alerting rules on the metrics the hosts emit today |

The cloud side, by layer:

- **Collection and search** (`collection.tf`): the Cloud Run services `search` and `acquisition`, from the one image with `Platform__Role`; the two Cloud Tasks queues between them, one for pages and one for court judgments, whose tasks may invoke `acquisition` only; the names of the two secrets that hold the judgment source's account, readable by these two services alone, their values added by hand and never in the state; the Cloud Scheduler calls `POST /internal/sweep` and `POST /internal/collection`, which may invoke `search` only. The kinds and courts collected are the variables `judgment_kinds` (criminal by default) and `judgment_courts` (every court). `acquisition` scales to `acquisition_max_instances` (2 by default) for the pages' queue and one more for the judgments', and the queues send as many tasks at once as those instances take; a site's delay [holds among them](external-sources.md#among-instances).
- **Extraction and evidence** (`extraction.tf`, `facts.tf`): Gemma behind Ollama's API on one L4 instance with no external address and no way to the internet, its weights on a read-only disk made from a snapshot; the bucket of page objects, without versioning or soft delete so a deleted text is gone; the six tables of the [fact store](platform-contract.md#the-fact-store-bigquery), each partitioned one requiring a partition filter; a second bucket for the model files, a folder a version, which `evidence-api` and `acquisition` alone read, mounted read-only.
- **The bank's API** (`bank-api.tf`): `evidence-api`, scaling between a least and a most number of instances, behind a regional internal load balancer with the bank's certificate, reached over HA VPN with BGP. The bank learns one route, the load balancer's address. Cloud Interconnect is not defined.
- **Identity** (`identity.tf`): an account for each service, for the Gemma instance, for the tasks, for the schedules and for the bank host, with no key for any. The bank host becomes its account by workload identity federation, which accepts one Kubernetes service account of one cluster, and may invoke `evidence-api` only. The four invoker bindings are one list; no service is public.
- **Governance** (`governance.tf`): customer-managed keys, rotated, for the bucket, the dataset, the instance's disks and the services; the log of every read and write of a page object; alerts on service errors, failing task attempts, waiting tasks, the backlog and a Gemma instance that is down.

What they do not carry, or what nothing uses yet:

- **The three roles have run over a fake of the cloud only**, never in a real project ([three services](platform-contract.md#three-services)). The collection of court judgments has asked its source nothing: there is no account.
- **Applying it costs money before it is used**, the GPU instance most of all ([what bills](../../deploy/README.md#apply-for-the-person-who-applies-it)).
- **Where a right is wider than its use.** Object rights are limited by name prefix, but listing the bucket cannot be, so each service can list every object's name (a document's id, a site's hash). The three services leave through one subnet, so the firewall lets `evidence-api` and `search` reach web servers too, though only `acquisition` fetches pages and judgments, and `search` asks only the judgment source and the links of the search's results. Adding a reading's rows and removing a withdrawn judgment's take rights by which `acquisition` could also change or delete any row by a query, though not drop a table: that it does neither is held by the code.
- **The bucket's own deletion of transient pages is a backstop.** The [transient bound](platform-contract.md#transient-bound) is the code's, by the `transient/` markers, which `search` alone may touch ([state](../plan/cloud-platform.md#state)). Kept and transient pages share the prefix `pages/`, so a rule by age would delete both; the bucket's rule deletes an object two days after its `Custom-Time`, a transient page's latest request. An object without one, a kept page, is never deleted by that rule. The same rule is the only cleanup of the `sites/` objects.
- **No retention of kept pages.** `kept_page_retention_days` is unset, so nothing expires; set, it covers the page objects and not the BigQuery facts. How long is [open](../plan/open-questions.md#external-sources).
- **The stage classifier and news models are used only once a version is named.** The image holds no model files; an operator uploads them ([deploy/README.md](../../deploy/README.md#apply-for-the-person-who-applies-it), step 8) and `models_version` names their folder. It is unset by default, and then the platform reads by the rules and Gemma alone. The [paired evidence](watchlist-and-adverse-information.md#paired-evidence-opt-in) of the news models stays off.
- **Cloud Tasks has no customer-managed key** (the provider version has no argument for it); a task holds a page id.
- **Cloud Run ends a stopping instance after 10 s** by default (a longer grace period is a preview feature), so the job worker's 150 s wait (`Batch:ShutdownTimeout`), for which the bank's StatefulSet and the compose file give 180 s, is not available there.

**What each side's network rule enforces.** On-premises, the namespace denies all traffic by default; the bank host may send only to DNS, to the platform's address, to the way to Google's token endpoints and to the telemetry collector inside the cluster, and is reached only from namespaces the bank labels as callers. A network policy limits the addresses and ports a connection may reach, nothing more: it does not by itself make "customer data leaves only as the [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary) lists" true, which stays the code's rule (what the bank host puts in a request to the platform, or in the telemetry it exports). What it does not cover:

- **DNS.** Queries go to the cluster resolver, which forwards any name outward, and a name can carry data (a changed `Platform:Url` whose host name encodes a value is resolved even though the connection is then dropped). Closing this needs the cluster network plugin's DNS policy or an egress gateway; not built here. The resolver's labels are per cluster (kube-dns in `kube-system`; OpenShift's in `openshift-dns`, on port 5353) and are to be set.
- **What lies behind the way to Google's token endpoints.** The bank host needs `sts.googleapis.com` and `iamcredentials.googleapis.com` for its token. The address the policy allows for them is the bank's egress proxy or Google's shared private address, and either leads to every Google API or further; the policy allows the first hop only. A standard policy matches addresses, not host names: the two hosts alone must be allowlisted at the proxy, or by the plugin's FQDN policy or an egress gateway. The address is a placeholder for the bank's network team.
- **Telemetry.** The bank host exports to the collector over plain OTLP/gRPC inside the cluster, and the spans carry Case ids (`url.path`, `aml.case_id`; [what does not cross](platform-contract.md#what-does-not-cross)): they are readable on that path and by the collector, and where the collector sends them next is its own configuration.
- **A plugin that does not enforce it.** Kubernetes accepts network policies on any cluster, but only a network plugin that enforces them (Calico, Cilium, OVN-Kubernetes, among others) applies them; on another, nothing is limited. Check the cluster's plugin, and that a connection from the namespace to an address not allowed fails.

In the cloud, the platform's page fetches leave from one reserved address, so a site, or the bank, can tell them apart. Its firewall is the second line behind the fetcher's own guard (`UrlGuard`): it allows TCP 80 and 443 to the internet and the Gemma server's one address and port to `evidence-api` and `acquisition`, and denies every other private, shared and link-local range, so the routes the VPN brings lead no service into the bank.

**Alerts.** Each of the six alerts the deployment needs rests on a metric of its whole signal ([telemetry](../plan/poc-delivery-plan.md#service)): the platform's unavailability on the bank host's `503 PLATFORM_UNAVAILABLE` answers (`aml.platform.unavailable`) plus the batch attempts failing with it (`aml.job.attempts`); jobs reaching `DEAD_LETTER`, whichever way (`aml.job.attempts`); the share of stage reader calls without an answer, per host and reader (`aml.stage.reader.calls`; the second look after the vote is not in it); the share of Case analyses over 10 s (`aml.analysis.duration`; the default buckets end there); jobs reclaimed because their worker died or lost its lease (`aml.job.attempts`); and the job worker's rounds that keep failing, so no job starts (`aml.job.rounds.failed`). The platform's unavailability and the failing rounds fire on repeated failures, not one; a dead letter and a reclaimed job fire on the first occurrence too, including the first of its kind after a process start; the missing-answer share needs a minimum number of calls. A platform that hangs inside a batch job is counted only because `deploy/onprem/bank.yaml` sets `Platform:TimeoutSeconds` below `Batch:Timeout` ([platform settings](pipeline-api-and-batch.md#platform-settings)). The hosts export OTLP over gRPC, traces, metrics and logs to one endpoint, so the metrics reach Prometheus through an OpenTelemetry Collector, and the rules' `job` label holds `service.name` only if the collector and Prometheus are configured to put it there ([`deploy/README.md`](../../deploy/README.md)). No alert probes the platform's health; Cloud Run restarts it when `/health` fails, and the cloud side's own alerts (service errors, the queue, the Gemma instance) are Cloud Monitoring's, in `deploy/cloud/governance.tf`. The rules' expressions are not checked by any tool here, and every threshold is a placeholder, to be measured.

## Security and privacy

### Personal data boundary

The rule, what customer data may leave the bank and what list data leaves with a Case, has its home in [contexts and boundaries: personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary). This section says how it is built.

- In the [operating architecture](#operating-architecture), Data Processing is the platform's public data and Runtime Query the bank's screening ([two sides](../domain/contexts-and-boundaries.md#two-sides)); the flows the exits belong to: [three data flows](#three-data-flows).
- The two exits ([exits for customer data](../domain/contexts-and-boundaries.md#exits-for-customer-data)) as built:
  1. **a keyword search** (the grounding search, D1; flow C; [external lookups](#external-lookups)). Built with Gemini (`Infra/Search/Gemini/GeminiWebSearch`, [grounding search](external-sources.md#grounding-search-source-3)): one `generateContent` request per sent query, whose body holds the query string in `contents[0].parts[0].text` and the fixed tool `{"google_search": {}}`, and nothing else; its headers are the API key (`x-goog-api-key`, the bank's credential, no customer field), `Accept` and `Content-Type`; no trace context or cookie. Then each cited source's Google redirect link (`vertexaisearch.cloud.google.com`) is resolved by a `GET` of the link as Google gave it, with no body and no header of the bank's: it carries no customer field, though Google can tie it to the query it answered. With `Platform:Url` set both are sent by the platform, and what leaves the bank is one `searchWeb` request per sent query to the platform, whose body holds the query string and the count (`{ query, count }`) and nothing else, with `Accept` and `Content-Type` as its only headers ([platform contract](platform-contract.md#operations)); what the platform keeps of it: [what the platform keeps](../domain/contexts-and-boundaries.md#what-the-platform-keeps);
  2. **a lookup of the judgments and news the platform holds** (flow A): [the lookup](#the-flow-a-lookup). Built for judgments alone, asked for one Case at a time ([what is sent](external-sources.md#the-judgment-lookup-of-a-case)).

  The list data that leaves with a Case ([list data that leaves with a Case](../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case); [decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)) is built as `readText` ([platform contract](platform-contract.md#operations)), used when `Platform:Url` is set; its one request per analysis is `CaseAnalyzer.NewsReadingRequests`, whether a Profile is read for its digests only is `digestOnly`, and a pinned page is served by id by `getDocument`. Since the digests are read on the platform (change 161) the Profiles sent include Sanction, PEP and RCA Profiles. `digestOnly` stays: dropping it would have the platform read the stage of every item with its stage models, and the language model's one budget per analysis, spent on texts the bank does not need, could leave an ADVERSE_MEDIA item without an answer (`STAGE_READER_NO_ANSWER`) and so change a decision; a page person's stage is already stored with the page. The same public inputs of a re-analysis are the pinned pages, the stored Profiles and news. The trace context not sent is `traceparent`, `tracestate` and `baggage`: the platform starts its own trace, so a `getDocument` call, a `readText` call and a Case are tied together only by their time.

  What never leaves: [what never leaves](../domain/contexts-and-boundaries.md#what-never-leaves) (the caller's reference for the screened subject is `subjectRef`). The keyword search sends the query only on a host with `Search:Provider` set, or with `Platform:Url` set to a platform with it set (none by default, [grounding search](external-sources.md#grounding-search-source-3)), and the lookup is sent only with `Platform:Url` set, so a PoC host with neither setting sends no customer data out ([state](../plan/poc-delivery-plan.md#state)).
- No external AI service reads anything for a decision today, in either half; that is the state of the PoC, not a ruling. The one hosted model called is Gemini, as the grounding search's provider (user, 2026-12-08); what of its answer is used: [models that read for the bank](../domain/contexts-and-boundaries.md#models-that-read-for-the-bank). Whether the platform, which reads public text only, may call a hosted model of an outside provider is open (user, 2026-12-05: a measurement with one is planned first): what such a call would carry is public text and list persons' names, never a customer field, and what has to be settled is where the provider processes and keeps it, as for the search interface, a pinned model version in the lineage, and what happens when it gives no answer. The models that read attached news run where the news is read: in the one-application mode inside the bank, with `Platform:Url` on the platform's host only (the bank host then composes none): the small ONNX models in the process, and the optional large language model ([three readers](watchlist-and-adverse-information.md#three-readers)) on an Ollama endpoint the bank runs (`StageModels:LlmUrl`). What a call to it carries ([models that read for the bank](../domain/contexts-and-boundaries.md#models-that-read-for-the-bank)): the Profile's names go in as person 1 of a fixed prompt. The [page judgment](external-sources.md#page-judgment) calls the same endpoint, on the host that reads the page. The endpoint's URL is configuration (`StageModels:LlmUrl`). The target deployment moves the reading of public text, with these models, to the cloud platform in Taiwan, where they see public text only ([the models in the extractor](#cloud-the-aml-public-data-platform)).

### External lookups

What a query may hold, who receives it and where it is kept have their home in [contexts and boundaries: queries](../domain/contexts-and-boundaries.md#queries); the terms query and lookup in [its terms](../domain/contexts-and-boundaries.md#terms); the domain allowlist and the attached URLs in [screening and sources](../domain/screening-and-sources.md#sources-that-may-enter-a-case). This section says how the external calls are guarded and built.

The system's own external calls ([external sources](external-sources.md)) are a received URL, the grounding search and the judgment sync (status per source: [state](../plan/poc-delivery-plan.md#state)); checks made outside the system for [verification records](../domain/screening-and-sources.md#verification-records) follow the same rules:

- **URL guard** (built, `Infra/Net/UrlGuard`): a URL the system fetches is untrusted input, and a request it makes on someone's behalf must never reach the bank's own network (SSRF). It runs before every request, each `robots.txt` request and every redirect hop included:
  - the URL is absolute `http` or `https`, holds no user name or password, uses port 80 or 443, names a host a name can hold and has at most 2,048 characters, as written and in its [canonical form](external-sources.md#fetching) (`Core/PublicTextReading/Pages/PageUrl.Broken`);
  - every address the host resolves to is public, not just one: no loopback (127/8, `::1`), private (10/8, 172.16/12, 192.168/16), link-local (169.254/16, `fe80::/10`, `fec0::/10`), unique-local (`fc00::/7`), carrier-grade NAT (100.64/10), this-network (0/8), multicast, reserved (240/4) or unspecified (`::`) address, nor 192.0.0/24 or 198.18/15. An IPv4 address inside IPv6 (mapped `::ffff:`, NAT64 `64:ff9b::/96`, 6to4 `2002::/16`) is judged as that IPv4 address; Teredo (`2001::/32`), SIIT (`::ffff:0:0/96`), local-use NAT64 (`64:ff9b:1::/48`), the discard prefix (`100::/64`) and the IPv6 documentation prefixes (`2001:db8::/32`, `3fff::/20`) are refused. The IPv4 documentation ranges (192.0.2/24, 198.51.100/24, 203.0.113/24) count as public: they route nowhere, and the tests' stub site uses one. A host written as a number (`2130706433`, `0x7f000001`, `0177.0.0.1`, `127.1`, `[::ffff:a00:1]`) is the address it denotes;
  - the production handler resolves the host again when it connects and connects only to those checked addresses, so a name that changes its answer between check and connect (DNS rebinding) is refused too. It uses no proxy, so the check sees the real destination, and keeps no cookies.

  A refusal is the page problem `URL_NOT_ALLOWED` (the page `REFUSED`), and the refused address is never requested. Not built: the bank's own public ranges as non-public addresses (added to `UrlGuard.IsPublic`), and the rules an egress proxy would need. The fetcher's own limits (one request at a time per site, per-site state in memory with a cap) are in [external sources](external-sources.md#common-path).

- **Domain allowlist.** The rule has its home in [screening and sources: the domain allowlist](../domain/screening-and-sources.md#the-domain-allowlist). The mechanism is built with the grounding search as `Search:AllowedHosts`, a setting of the host that runs the search, its rules in [filtering](external-sources.md#grounding-search-source-3), its content open; one test serves the cited URL and the URL a found page ends at.
- **Attached URLs.** Which URLs are attached, what that exempts them from and what is recorded of them: [screening and sources: attached URLs](../domain/screening-and-sources.md#attached-urls).
- Queries: [what a query may hold](../domain/contexts-and-boundaries.md#queries) (the caller's reference is `subjectRef`; a blocked query is recorded as `FORM_REFUSED` or `TOO_MANY_DIGITS`, [external sources](external-sources.md#grounding-search-source-3)). Adding an employer or a city is a planned extension needing its own decision. Query texts are stored with the Case in `search_run`.

### Controls

- least-privilege service and database identities;
- TLS and approved secret management;
- OIDC/OAuth 2.0 authentication with policy-based authorization;
- immutable or tamper-evident audit events (not built, [architecture review](../plan/architecture-review.md));
- no full document number, address, phone, email, DOB or raw Profile Notes in general application logs;
- sensitive evidence returned only by authorized Case API endpoints;
- retention, deletion and access policies aligned with bank compliance requirements.

### Data classification

The JSON Schemas of the stored records ([published schemas](pipeline-api-and-batch.md#published-schemas)) mark personal data with `x-sensitivity`: `PERSONAL` for names, dates of birth and death, addresses and summary text quoting them; `IDENTIFIER` for document, registration and reference numbers, masked or not, and any field that can hold one (the subject and Profile values of a comparison row). The Case, hit and Profile are returned whole by default, identifier values included ([decisions: business API, data and case report](../decisions.md#business-api-data-and-case-report)). A consumer that passes data on, for example to a model, uses the marks to leave fields out, or asks for `view=summary`: the Case, hit and Profile summaries hold no `IDENTIFIER` field and no compared value, only names ([views](pipeline-api-and-batch.md#views), [retrieval](pipeline-api-and-batch.md#retrieval-and-merges)).

The Case report leaves the system as a file, so it is the summary by default; `view=full` is asked for explicitly, and every report is sent with `Cache-Control: no-store`. Each report issued is logged with its Case, revision and view; who downloaded it is known once authentication is wired ([Case report](pipeline-api-and-batch.md#case-report)).

`subjectRef` is the caller's opaque reference for the screened subject and appears in summaries and search URLs, so it must not be a customer, account or document number.

### Stored inputs

- The input files of every revision (`case_input`) are stored unmasked, so a later re-analysis can run on them, and so is an `ANALYZE_CASE` job's payload until the job succeeds ([job table](pipeline-api-and-batch.md#durable-batch-execution)); database access is restricted accordingly.
- The list database (`list_profile`) holds list data only: Profile versions with their SHA-256. A Profile import reads no Case.
- A received page (`web_page`) holds public data only: its URL, main text and the persons it names. Its `FETCH_PAGE` payload is the page id and URL; no customer field reaches the page, its job or its reading. The text names people, so it is personal data like gathered text ([web text](external-sources.md#sources-whose-text-may-be-used)); `GET /api/v1/pages/{pageId}` returns the summary, without text or stated values, unless `view=full` is asked for.

### Test data and documentation

Golden Case material records design test scenarios. It is not a legal finding and should not reproduce unnecessary personal identifiers in logs or public documents.

## Layers

- **L1 Data Integration**: acquire source data, preserve snapshots, technical formats and indexes.
- **L2 Business Capability**: extract business fields, adjudicate identity, evaluate source policy and manage Case decisions.
- **L3 API**: validate request, route Manage/Analyze/Explain operations and return contracts. Authentication is not built (the bank's Entra ID, [decisions](../decisions.md#application-persistence-and-batch)).

## L2 modules

A modular monolith; the modules are folders and namespaces inside the five projects Core, Contracts, Services, Infra and Api ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)). Beside them, `Aml.Platform` is the platform's host and `Aml.Hosting` the composition both hosts share; neither holds a module ([projects](../../AGENTS.md#projects-and-dependency-rules)).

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

The rule's home is [case and explanation: who writes Case state](../domain/case-and-explanation.md#who-writes-case-state). It prevents concurrent modules from overwriting each other; the writer is `CaseService` ([version model](pipeline-api-and-batch.md#version-model)).

## Terms

The terms have their home in the [glossary](../domain/glossary.md#terms).

### States

The values each state takes: [glossary: states](../domain/glossary.md#states).

### Policy families

- `IdentityDecisionPolicy`, with `HardConflictGate`: identity decision
- `SourceConditions`: list-type determination and source conditions for every list type
- `AssessmentPolicy`: [combination matrix and review priority](../domain/screening-and-sources.md#combination-matrix)
- `DispositionPolicy`: advisory Article 22 recommendation

Identity, source-condition, assessment and disposition outputs carry reason codes. Source conditions carry their policy version; what each revision's lineage records: [lineage](../domain/case-and-explanation.md#lineage); every code is defined in the [code catalog](../domain/glossary.md#terms) ([codes](../domain/case-and-explanation.md#codes)).
