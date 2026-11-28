# System Overview

> Validated with GC-01 to GC-03, GC-11 and GC-12; seven scenarios remain in the [validation backlog](../plan/golden-cases.md#validation-backlog).

## Objective

Build a traceable identity adjudication flow for customer and related-party screening against Sanction, PEP/RCA, official-list and adverse-information Profiles.

## Scope

### Included

- structured HTML or controlled source documents (PoC input: the supplied `.txt` exports and HTML pages);
- multilingual names, partial dates, nationality, document and address evidence;
- candidate retrieval and Profile-level deduplication;
- identity decisions NO_MATCH, REVIEW and internal PROBABLE_MATCH; automatic MATCH in the [scoring rule](scoring-rule.md)'s MATCH band once the score decides (decided, not in effect);
- source-condition HIT, NOT_HIT and UNKNOWN;
- the explanation of every system decision: evidence, comparison table, reason codes and a summary restating recorded facts;
- batch execution, retry, idempotency and analysis revision;
- API with OpenAPI / Swagger UI ([ADR-0006](../adr/0006-one-dotnet-api-application.md)).

### Excluded for Phase 1

- unrestricted web search: the grounding search reads only allowlisted pages ([external sources](external-sources.md));
- OCR where structured HTML is available;
- universal news event extraction;
- automatic identity decisions for organization, vessel and other non-person Profiles: they are retrieved, deduplicated and preserved with their source conditions; entity identifiers (registration number with jurisdiction, IMO number) and a senior manager both sides name can raise review priority, but the external result stays REVIEW until the entity rules are validated with an entity Golden Case;
- any model's verdict as the identity decision or the score, and AI-assigned match probabilities ([ADR-0001](../adr/0001-identity-adjudication.md));
- photo or face comparison;
- scoring weights the user has not approved deciding a result: until approval they are tried in measurement only and the stage 3 table decides ([scoring rule](scoring-rule.md#validation));
- any UI;
- the human workflow: reviewer and approver roles, human decisions, approvals, final disposition, close and reopen. The system does identification only ([ADR-0004](../adr/0004-identification-only.md)); Golden Case human results are labels for measurement.

## Capability exposure policy

- Automatic NO_MATCH: enabled only for validated hard-conflict rules.
- Automatic MATCH: allowed in the scoring rule's MATCH band without a veto or cap, once the score is the decision; until then none, and a unique-identifier agreement is PROBABLE_MATCH.
- PROBABLE_MATCH: high-priority review only.
- PEP, Sanction and RCA candidates: no blanket human review (the user's decision of 2026-11-27). The algorithm's conclusion stands for every list type: an identity NO_MATCH gives NO_HIT today, and the scoring rule's automatic MATCH will apply to them too once it decides. The cost is plain: a wrong automatic NO_MATCH on a sanctioned person is the most expensive error the system can make. What guards against it is that NO_MATCH comes only from validated hard conflicts (an impossible age at a reported event; birth dates more than two years apart; opposite genders in the Profile's own field; each with its downgrades), and a raised Sanction condition left in REVIEW is first in line. Unverified: no real Sanction or PEP Golden Case exists, and a list's 1 January birth date may be a placeholder ([identity adjudication](identity-adjudication.md#hard-conflict-gate)).
- Decisiveness: the system exists to conclude MATCH or NO_MATCH wherever the evidence allows; REVIEW is the remainder, and the decided rate is the primary measure ([scoring rule](scoring-rule.md#purpose)).
- Article 22 recommendations: advisory only; the final selection happens outside the system.
- Source updates: create a new analysis revision; do not overwrite history.

## What evidence is worth reading

The principles every reader, rule and measurement is judged by; the specs apply them.

1. **Public documents serve the match.** News, judgments, agency releases and web pages are read to help decide whether a Case matches. A fact is worth extracting only if it can support MATCH or NO_MATCH and has a counterpart on the customer record; anything else is not built, tuned or measured.
2. **Two outcomes change a Case today.** The [combination matrix](data-contracts.md#combination-matrix) (`Screening/Assessment.cs`) (`AssessmentPolicy.Combine`) gives NOT_APPLICABLE for a NOT_HIT condition whatever the identity; otherwise an identity NO_MATCH gives NO_HIT, and every other combination is REVIEW. A pair takes the highest result over its conditions (NOT_APPLICABLE < NO_HIT < REVIEW), and NOT_APPLICABLE when it has none. While automatic MATCH is not enabled, support evidence (PROBABLE_MATCH, partial support) changes only review priority and the explanation, and the legal stage only the explanation and, for a page person, a condition's HIT or UNKNOWN, which combine alike.
3. **A wrong MATCH or NO_MATCH costs far more than a REVIEW.** A rule concludes only where the evidence is direct or its error risk is measured; the decided rate is judged after that, never in its place.
4. **Synthetic sets check logic.** Decided rates on the synthetic sets show that the rules do what the specs say; they are not performance figures.
5. **The real Case shape** (fields, no data). The customer side has a full birth date, gender, document number with its type and issuing country, nationalities, a coded occupation, alias, title, birth place and addresses; no employer name and no relatives. The vendor Profile is in English, often without a birth date, with names, gender, country rows, a relatives table, a category and free-text notes. Attached news has a dated header. The case file carries the bank's recorded decision and reason per candidate row, read as an imported decision and never used as evidence ([extraction](extraction-and-normalization.md#file-layouts), [legacy review records](extraction-and-normalization.md#legacy-review-records)).
6. **What real documents allow** (the counts: [PoC delivery plan](../plan/poc-delivery-plan.md)). On agency releases and judgments names are mostly masked, and an age or birth date beside a full name is essentially absent, so the stated-value rule ([two-year conflict](identity-adjudication.md#two-year-conflict-on-stated-values)) rarely fires there; a birth date the vendor Profile's own notes state for the person, when the Profile has no birth-date field, is recorded as a conflict (`NOTES_BIRTH_DATE_CONFLICT`) and concludes nothing, as is a Profile date of death before the customer's account-opening date (`DEATH_BEFORE_ACCOUNT_OPENING`). A gender beside the name as a veto, an age read through an anonymised form and visible ID digits are not built: too rare. The Profile's own gender field opposite to the customer's concludes NO_MATCH ([opposite genders](identity-adjudication.md#opposite-genders)). Company and position are frequent in financial-crime media reports, but the customer record has no employer field, so they are not built.

## Operating architecture

Rules and algorithms decide; the match is decided by a deterministic [scoring rule](scoring-rule.md) once its weights are approved, and never by a model ([ADR-0001](../adr/0001-identity-adjudication.md)). Models only read text upstream: the news models for the reviewer, and two optional stage models whose readings a fixed vote rule combines with the rules' on the legal stage ([three readers](watchlist-and-adverse-information.md#three-readers)). It has two halves split by personal data.

- **Data Processing** handles lists and public data (official lists for Sanction/PEP/RCA, public news and court rulings, other public sources). It holds no customer personal data and refreshes on a schedule or on an event.
- **Runtime Query** analyzes and adjudicates one Case. Customer personal data enters here and stays inside the bank, save the customer's name in a grounding-search query ([security and privacy](security-and-privacy.md#personal-data-boundary)).

| Step | Half | Content | Module and spec | PoC status |
|---|---|---|---|---|
| 1 Acquisition and pre-processing | Data Processing | fetch files or data (PDF / HTML / API), clean and convert formats, parse structure (person, event, role, legal status) | Extraction and Data Quality ([extraction](extraction-and-normalization.md#sources-and-refresh)) | `.txt` export reader (strict UTF-8, else CP950 / Big5 with `ENCODING_FALLBACK`); HTML pages converted to the export layout (decoded as a `.txt` is, UTF-16 by byte order mark, else UTF-8, else CP950; the meta charset not followed; form-control values, hidden elements skipped), with labels assumed until HTML samples arrive; no PDF or API adapter for Cases. Web pages and PDFs: `Infra/Web` fetches and reads a received URL (`POST /api/pages`), and a Case names the pages it is screened against by `pageIds`; grounding search and judgments not built ([external sources](external-sources.md)) |
| 2 Normalization | Data Processing | text (case, full/half width, Traditional/Simplified, romanization), date precision, fields (country, document, address) | Extraction and Data Quality ([extraction](extraction-and-normalization.md#name-normalization)) | built; Simplified to Traditional by the OpenCC one-to-one table plus a controlled variant list; romanization by the MOFA table (Hanyu Pinyin, Wade-Giles, Tongyong) plus controlled passport spellings, and Chinese characters by Unihan readings ([third-party data](../plan/implementation-baseline.md#third-party-data)); countries to ISO 3166-1; ROC years only with an explicit 民國 |
| 3 List index and Profile | Data Processing | list database of structured Profiles, search index (BM25 / n-gram / alias), Profile deduplication (merge the same person) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#retrieval-modes)) | built ([ADR-0008](../adr/0008-validation-and-deferred-capabilities.md)): `list_profile` versions with the SHA-256 of the export text (an HTML page and its `.txt` export are one version); exact-alias / BM25 / n-gram / reading-key index, the reading key (shared Pinyin) giving cross-script retrieval between Chinese characters and romanizations; merge on a shared comparable document or a recorded link, refused when DOBs or genders contradict; a changed Profile queues `REANALYZE_CASE` jobs for the Cases that used it |
| 4 Case input | Runtime Query | customer data (name, DOB, document, address, occupation, related parties) and case settings (chosen sources, query conditions) | Case and Adjudication Management ([pipeline](pipeline-api-and-batch.md#rest-resources)) | `POST /api/cases` and `/api/batches`; no case settings: every source in the input is used |
| 5 Candidate retrieval and deduplication | Runtime Query | name search (exact / BM25 / n-gram), Top N candidate list, merge into one Profile, fetch candidate data (named or automatic) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#profile-level-deduplication)) | case table (CONTROLLED_SET) feeds `POST /api/cases`; INDEX_SEARCH (exact alias matches first and never cut, a cut list marked `truncated`), DIRECT_REFERENCE and PREVIOUS_LINK via `GET /api/profiles/search`, `GET /api/profiles/{profileId}` and `GET /api/cases/{caseId}/candidates`; Profile-level deduplication built |
| 6 Field comparison and evidence | Runtime Query | name (Jaro-Winkler / Levenshtein), DOB (precision / conflict), document (type / issuer / number), address (structured / Jaccard), occupation (job / company), related parties (spouse / parents / related companies) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#comparison-measures)) | all measures built; employment and relatives have no subject-side data in the bank export yet (an occupation alone is not compared with Profile roles) |
| 7 Hard conflict and identity decision | Runtime Query | hard-conflict rules (DOB / document / event time), combined evidence decision (same person / different person / cannot tell) | Candidate and Identity Adjudication ([identity](identity-adjudication.md#hard-conflict-gate)) | built |
| 8 Policy rules and recommendation | Runtime Query | Article 22, the 65% ruling, list conditions; system recommendation (on list / not on list / review) | Source Screening and Risk Assessment; DispositionPolicy ([disposition recommendation](review-and-disposition.md)) | list conditions, combination matrix and advisory Article 22 (①②③) built; ② extracts UNRELATED only; the 65% ruling is flagged (`ART22_RULING_20261014_MAY_APPLY`), not applied, while it is an [open question](../plan/open-questions.md#article-22); risk scoring runs only under an approved policy |
| 9 Report | Runtime Query | traceable report, formal record | Explanation and Reporting; Case management | Case summary, hit views and revision records built |

## Layers

- **L1 Data Integration**: acquire source data, preserve snapshots, technical formats and indexes.
- **L2 Business Capability**: extract business fields, adjudicate identity, evaluate source policy and manage Case decisions.
- **L3 API**: validate request, route Manage/Analyze/Explain operations and return contracts. Authentication is not built (identity provider pending).

## L2 modules

A modular monolith; the modules are folders and namespaces inside the four projects ([ADR-0006](../adr/0006-one-dotnet-api-application.md)).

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
| Case and Adjudication Management | create or retrieve Case by trigger idempotency key; accept AnalysisRevision; pin input and policy versions; persist stage outputs; preserve ImportedDecision and SystemDecision; publish an effective result only when completeness and version checks pass | [case management](case-management.md) |
| Batch and Work Management | create BatchJob and BatchItem; control concurrency, timeout, retry and checkpoint; isolate failures; preserve job lineage to Case and AnalysisRevision; prevent repeated aliases from causing repeated Profile work | [pipeline, API and batch](pipeline-api-and-batch.md) |
| Extraction and Data Quality | parse supported source formats; preserve raw value, normalized value, precision and evidence location; normalize multilingual names, dates, countries, documents and Taiwan addresses; emit MISSING, UNPARSEABLE, AMBIGUOUS and FIELD_CONFLICT without inventing data | [extraction and normalization](extraction-and-normalization.md) |
| Candidate and Identity Adjudication | generate CandidateHit records; deduplicate into CandidateProfile by Profile key; group correlated evidence; apply temporal/role consistency and hard-conflict policies; produce NO_MATCH, REVIEW or PROBABLE_MATCH | [identity adjudication](identity-adjudication.md) |
| Source Screening and Risk Assessment | determine list types and source conditions (`SourceConditions`); combine identity and source condition into ScreeningAssessment (`AssessmentPolicy`); evaluate DispositionPolicy (Article 22, advisory); perform AML risk scoring only when an approved policy exists | [sanctions](sanctions-screening.md), [PEP/RCA](pep-rca-screening.md), [watchlist](watchlist-and-adverse-information.md), [disposition recommendation](review-and-disposition.md) |
| Explanation and Reporting | assemble facts, inferences, decisions and limitations without re-deciding; display evidence, reason codes, version and completeness; provide the explanation and audit view as API responses | [pipeline, API and batch](pipeline-api-and-batch.md#rest-resources) |

## Write ownership

Only Case and Adjudication Management publishes Case state. Other modules return typed results. This prevents concurrent modules from overwriting each other.

## Deployment

Phase 1 baseline:

- one ASP.NET Core application;
- one relational database: SQLite in the PoC, replaced by Microsoft SQL Server or Oracle ([persistence](persistence.md));
- one durable job table;
- OpenTelemetry traces, metrics and structured logs;
- containerized deployment to approved Kubernetes/OpenShift or server platform.

The deployment planned after it puts the two halves in two places: Runtime Query inside the bank, and Data Processing for the public sources on a platform in the cloud ([target architecture](../plan/target-architecture.md)).
