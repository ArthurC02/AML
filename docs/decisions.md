# Decisions

This document holds the decisions in force and their reasons, one section per subject: the context, the decisions (each with its reason, and its date where the user decided it), then the consequences. Everything here is accepted unless marked proposed or subject to bank governance; a changed decision edits its section, and a new subject that fits a section goes into it. Rules live in the feature documents, build status and measured figures in the plan documents ([state](plan/poc-delivery-plan.md#state)), and git keeps the history.

## Identity and identification

Name-screening systems often reduce identity to one similarity score. Such a score cannot explain why a pair matched, hides conflicting facts and mixes retrieval ranking with identity. Many weak agreements (same name, gender, nationality) can look convincing together even when one reliable fact proves two records are different people. A score that is a sum of named rule items, each from one piece of evidence with its reason code, has none of these faults: every point can be traced, a conflict is a visible negative item, and a veto stays a veto. Fellegi-Sunter, which sums per-field weights log₂(m/u), pays off only once m and u are estimated and calibrated against labelled cases; no population distribution and no labelled set exist yet.

The bank's legacy rules (`Rule.md`) describe an earlier product: an LLM reads each case, writes an Excel report with a match/no-match recommendation and two probabilities, and humans score the report against a 100-point rubric. Many of its evidence rules are sound and are in the feature specs; its decision mechanism is not adopted.

"Does this Profile carry a Sanction/PEP/adverse condition?" and "Is this Profile our customer?" are different questions; merging them lets a strong source condition push identity, or a non-match erase a source fact. The bank's operating procedure, Article 22 "Handling of hits on controlled lists" (觸及管制名單之處理方式), tells the reviewer when to select *on list* (符合名單) or *not on list* (非名單) and when to escalate. Some outcomes are policy presumptions, not identity facts: ① a non-Taiwanese customer hitting a foreign PEP is presumed on list when data is insufficient; ② an adverse-news hit unrelated to money laundering, terrorist financing or proliferation financing is selected not on list, even for the same person; ③ a case not resolved after all channels goes to the approver's senior supervisor. The PoC must prove judgment, evidence and explanation; reviewer roles, approvals and close/reopen add scope without testing identification.

On 2026-11-26 the user decided that everything is scored by a scoring rule and that the score decides whether a case matches (D2), made by a deterministic algorithm, never by a model's judgment (D4). The weights and thresholds are the user's to approve; the current weights are proposed.

Decisions:

- **Two independent questions.** Identity and source conditions are computed separately and combined only at pair level by one [combination matrix](feature/pipeline-api-and-batch.md#combination-matrix), the same for Sanction, PEP/RCA and watchlists. Under the [scoring rule](feature/scoring-rule.md) each question has its own score and bands; no point of one is ever added to the other, and the matrix combines the two bands. A Profile can be HIT while identity is REVIEW, and NO_MATCH while its own condition stays HIT. The IdentityComparison is reused across classifications when customer, Profile and policy versions are identical.
- **Explicit records, decided by a scoring rule.** Adjudication works on CandidateProfile, Evidence, Conflict and SystemDecision. The identity decision is the band of an identity score: the sum of rule items, one per evidence group, each with its points, its source and a reason code in the code catalog; validated hard conflicts and caps stay outside the sum. Every decision lists its evidence, veto, unknown fields and reason codes ([explainability](feature/identity-adjudication.md#explainability)); the revision's lineage names the versions that ran (source policy, code catalog, schema, application), and the score, once it decides, adds its rule items and its scoring-policy version. Retrieval scores (BM25, displayed similarity) rank candidates only and are never part of the identity score.
- **Deterministic, never a model's verdict** (D4). The same inputs under the same rule version give the same score and the same decision. No model output is the decision, the score or one of its items as such. A model may appear only upstream, as an extractor of fields and facts from text (persons, attributes, events, legal stage); what it reads enters the rule as an input marked as model-read, with its provenance, and the rule fixes what it is worth. A missing model answer stays missing and scores nothing. The score is points, never a probability and never shown as a percentage.
- **Three ordered stages** remain: Hard Conflict Gate (vetoes), Evidence Strength Assessment (rule items), Decision Policy (bands). A confirmed hard conflict cannot be offset by weak supporting attributes. Each hard-conflict rule names its evidence and policy version and carries its own validation status; only validated rules close a pair automatically, and a pending rule holds the pair at REVIEW without points of its own ([hard conflict gate](feature/identity-adjudication.md#hard-conflict-gate), [how today's pieces map](feature/scoring-rule.md#how-todays-pieces-map)). A rule is validated by a Golden Case or by the user's decision.
- **Direct evidence concludes first; the score assists** (user, 2026-11-28: 「記分是協助判斷，通常是在沒有直接的關鍵證據可以判斷符合或不符合才使用」). Where direct key evidence settles a pair, it concludes MATCH or NO_MATCH; the score is used for the pairs no such evidence settles. The order is stated in the [scoring rule's purpose](feature/scoring-rule.md#purpose); which direct evidence may conclude MATCH, and whether the score alone may, are still to decide ([open questions](plan/open-questions.md#identity-policy)).
- **Birth dates within two years agree, further apart conclude** (user, 2026-11-27: 「生日兩年內都可以接受」, 「兩年以內可以判定符合」). A Profile DOB more than two years from the customer's is a validated hard conflict, NO_MATCH; within two years it is a birth-date agreement at the weakest level ([birth-date tolerance](feature/identity-adjudication.md#birth-date-tolerance)). Only the conflict side applies to birth dates and ages that attached news or a received page states next to the name: when every comparable one is more than two years off, the Profile has no DOB of its own and no HIGH or UNIQUE support agrees, the pair is NO_MATCH ([two-year conflict on stated values](feature/identity-adjudication.md#two-year-conflict-on-stated-values)). Accepted cost: a same-name stranger born within two years agrees on the birth date, a Profile DOB entered more than two years wrong excludes the right person, and a stated age counted another way can close the same person; the residual risks and their measurements are in those two sections.
- **Opposite genders in the Profile's own field conclude** (user, 2026-11-28: 「性別不同在記分中應該是重大差異」). The Profile's own gender field opposite to the customer's, on a Person record, is a validated hard conflict, NO_MATCH, at the level of a Profile DOB more than two years off. HIGH or UNIQUE support holds it at REVIEW, since the same number with opposite genders is more likely a data error, and a gender stated in a text never concludes ([opposite genders](feature/identity-adjudication.md#opposite-genders)). Accepted and not measured on real Cases: a wrong gender field with only LOW or MEDIUM support closes the same person ([open question](plan/open-questions.md#identity-policy)).
- **A child named as the accused or the officer of a dated item is a hint, not a conclusion** (user, 2026-11-27). A customer under 14, or not yet born, at a dated fact of a Profile person without a DOB of its own (an attached item naming the person as the accused or a company officer, or the earliest event the Profile's English notes date) gives an advisory conflict, REVIEW, never NO_MATCH. Advisory because the rule reads natural language with closed word lists known to be incomplete, and its error rate is not measured on real labelled Cases with the bank's decisions; it becomes a concluding rule only after such a measurement ([implausible age at a dated document](feature/identity-adjudication.md#implausible-age-at-a-dated-document-advisory)).
- **A value stated in a source is weaker than a Profile field.** An age, birth date or gender written next to a person's name in a page or in attached news is evidence ([sources](#sources-and-list-types)), but it is the person's only by standing next to the name. Agreement is at most `MEDIUM`, scaled by the source's reliability, and never a direct identifier; it does not count twice when the Profile says the same. A difference is a soft conflict that never takes a pair below REVIEW, save the two-year conflict above ([spec](feature/identity-adjudication.md#birth-date-and-gender-stated-in-a-source)).
- **Points follow strength, strength follows Fellegi-Sunter order.** Points per group and level (`LOW | MEDIUM | HIGH | UNIQUE`) keep the order of the chance of an accidental agreement, so calibrated weights can later replace them as a new rule version. Hit prerequisites (NAME, NATIONALITY, GENDER) score no points (the bank's rule); they are preconditions of a band. Fellegi-Sunter with term-frequency adjustment and calibration waits for Gate D; until then `FellegiSunter` stays a calibration tool outside every result.
- **The score decides once its weights are approved.** The proposed weights are used for trial calculation: the score is computed and compared with the [stage 3 table](feature/identity-adjudication.md#stage-3-table) in measurement only, and the table decides, until the user approves the weights and the proposed switch gates pass ([validation](feature/scoring-rule.md#validation)).
- **Automatic MATCH in the match band** (user, 2026-11-26). When the identity score reaches the MATCH band and no veto or cap applies, the algorithm concludes MATCH without a reviewer; with a HIT condition the pair result is HIT. It takes effect only when the score becomes the decision, after a measured automatic MATCH precision. It applies to every list type. A MATCH is an identification, not a disposition.
- **No blanket human review for any list type** (user, 2026-11-27). The algorithm's conclusion stands whatever the list type: an identity NO_MATCH gives the combination matrix's NO_HIT on a Sanction, PEP or RCA condition, and an automatic MATCH of the score will not be held either. Accepted cost: a wrong automatic NO_MATCH on a sanctioned person is the most expensive error the system can make; what stands against it is that only the validated rules of the hard conflict gate, with their downgrades, conclude NO_MATCH. They are not yet checked on a real Sanction or PEP Golden Case or against placeholder birth dates on lists ([open questions](plan/open-questions.md#identity-policy)). A raised Sanction condition still makes a REVIEW pair HIGH priority.
- **Decisiveness is a goal** (user, 2026-11-26: a system that leaves everything to review is conservative but worthless). The rule exists to conclude MATCH or NO_MATCH wherever the evidence allows; REVIEW is the remainder, not the default. The decided rate is the primary identity measure, guarded by Auto-MATCH and Auto-NO_MATCH precision ([metrics](plan/poc-delivery-plan.md#metrics)); a missing value still never counts against a pair.
- **PROBABLE_MATCH is internal.** It ranks REVIEW first; consumers receive REVIEW.
- **Article 22 is a separate, advisory policy.** `DispositionPolicy` gives a `DispositionRecommendation` per pair (`ON_LIST | NOT_ON_LIST`) with basis and reason codes; it reads identity and source conditions and never changes them. ② works per condition: only the unrelated `ADVERSE_MEDIA` condition is set aside, not the whole hit as in the legacy system; implemented, pending business approval ([open questions](plan/open-questions.md#article-22)). ③ gives no recommendation; the explanation lists pending checks ([disposition recommendation](feature/watchlist-and-adverse-information.md)).
- **The system identifies; humans decide.** It produces identity evidence, the identity decision, source conditions, the pair result, the advisory recommendation and the explanation. It does not model reviewer or approver roles, HumanDecision, approvals, FinalDisposition, close/reopen or a user interface. Human outcomes in Golden Cases are labels for measurement, not behaviour.
- **Legacy rules not adopted:**

| Legacy rule | Replacement |
|---|---|
| AI-assigned match/no-match probabilities | rule items with points and reason codes; no probability |
| 65% probability threshold | `NO_BILATERAL_DIRECT_IDENTIFIER`; the 2026-10-14 ruling is an [open question](plan/open-questions.md#article-22) |
| case probability not lower than any hit | [case-level precedence](feature/pipeline-api-and-batch.md#case-level-result) |
| LLM reads news, judges AML relevance | [sources](#sources-and-list-types) |
| four-sheet Excel report | [case workbook](#business-api-data-and-workbook) |
| PDF page images, repair loops, 100-point rubric | none |
| photo appearance never used | kept as a rule; `PHOTO` is not an evidence group |

Consequences:

- More data is stored per decision (one row per rule item); that is the price of traceability.
- Every weight, threshold and veto is testable with Golden Cases and readable by the business; a changed weight is a new scoring-policy version recorded in lineage.
- Every new rule-item, band and veto code goes into the code catalog with the build; a code without a catalog entry is a bug.
- An automatic MATCH is only as safe as its band: Auto-MATCH precision on labelled pairs becomes a release measure, beside the decided rate it guards.
- The PROBABLE_MATCH and NO_MATCH bands stay [open questions](plan/open-questions.md#identity-policy), and the 65% ruling an [Article 22 question](plan/open-questions.md#article-22), until GC-06/GC-07 and labelled pairs exist.
- The explanation shows both "who is this person" and "what the procedure requires", with the policy basis named.
- The legacy precedence (② overriding ① for the whole hit) is not carried over; GC-09 and GC-10, in the [validation backlog](plan/poc-delivery-plan.md#validation-backlog), will check ① and ②.
- Case status follows the analysis only. A later phase with a human workflow updates this section.

## Sources and list types

PoC input is supplied files. Later the bank may integrate by API, and data may need to be crawled.

An early design handled Fraud only, but real Profiles carry official-list entries and several overlapping risk categories. The bank's name-screening rules (legacy `Rule.md`) classify every hit into fixed list types and read the source's PEP, blacklist and adverse-news flags before its category. In the Dow Jones data, Financial Crime and Tax Crime are Special Interest Person (SIP) subcategories, i.e. allegations, not list types.

Reviewers read the news and judgments about a listed person to learn who is involved, in what role and what happened: searched, detained, indicted, convicted. The same pages often settle identity: an age, a title, a place or a court case that fits or does not fit the customer. A Profile can carry several attached news items, and several reports of one event are common. Results must be reproducible, explainable and run inside the bank. A large language model is not excluded; whether one is used is decided by measurements on the annotated documents. The rules, a person-stage classifier and a large language model each read the legal stage right where the others fail often enough that combining them helps: a stage all three give is right for nearly every person on every measured set, a stage only two give is wrong too often to stand, and for persons who are not suspects (officials, victims, witnesses) the rules alone give a stage far more often than the three together ([stage model training](plan/model-training.md#decisions-in-force-and-their-evidence)). Models come under [clean licences](#licences). Customer data stays inside the bank ([personal data boundary](feature/system-overview.md#personal-data-boundary)), except where a decision below lets it out.

The system must match the KYC customer against three external sources besides the Sanction / PEP lists (user, 2026-11-26): court judgments fetched periodically from the Judicial Yuan open data; a news page whose URL is received; and a grounding search, where keyword combinations built from the customer's name are searched and the pages found are read. A search for the customer can only be run with the customer's name.

Decisions:

- **Bank list types.** `conditionType` uses the bank's list types: `SANCTION | PEP | RCA | SIE | OFFICIAL_WANTED_LIST | OTHER_OFFICIAL_LIST | ADVERSE_MEDIA | BANK_INTERNAL_LIST`. A Profile can carry several.
- **Risk categories are allegations.** What the source alleges is carried as `riskCategories` and `legalStage` ([data contracts](feature/pipeline-api-and-batch.md#sourceconditionresult)). Financial Crime, Tax Crime and the other SIP subcategories are `riskCategories` on an `ADVERSE_MEDIA` condition; a "Fraud HIT" is an `ADVERSE_MEDIA` HIT with `FRAUD` in `riskCategories`.
- **Flags decide first.** A flag with a value decides the list types it speaks for, and the category mapping is used for a list type only when its own flag is missing. `Is RCA? = Yes` always adds RCA. Unmapped categories give `UNKNOWN`, never a guess ([mapping table](feature/watchlist-and-adverse-information.md#list-type-determination)).
- **Readers and ports.** Customer and list data come through the Infra readers (`Txt/`, `Html/`) into Core records; a page or judgment comes through `Infra/Web` into the same records. Another acquisition path is a new Infra implementation (the search service behind a Core port); normalization and adjudication do not change.
- **Three external sources, one page path** ([external sources](feature/external-sources.md)). A received URL, a grounding-search result and a judgment are each read into persons with their attributes and events, each person a source Profile in its own namespace (`WEB:`, `JY:`), matched against the customer like a list Profile. Build order (D3): the received URL first; grounding search reuses its page path; judgments last.
- **Grounding search may send the customer's name** (D1, user, 2026-11-26). The query to the search service holds the screened subject's name forms (as written, Traditional, romanized) with fixed keyword lists, and nothing else of the customer; what never goes into a query is listed in [external lookups](feature/system-overview.md#external-lookups). Adding an employer, a city or another attribute to the queries is a planned extension that needs its own decision on what leaves. Fetching a result page sends no customer data. Each query is stored with its Case, never in general logs. Following a Profile's own names, aliases and source URLs to the web from the list side is allowed (public list data), not built.
- **Two exits in the target architecture** (user, 2026-11-28). In the [target architecture](feature/system-overview.md#three-data-flows) customer data leaves the bank in two places only: the name forms in a keyword search, which reaches the search service through the bank's public-data platform in the cloud, and the name forms with the customer's birth year in the lookup of the public data the platform collected. The birth year is sent so that a common name does not bring back persons who are plainly someone else; it is the year only, and the platform leaves out a person only where the bank's own two-year rule would conclude. The platform stores nothing of a search or a lookup ([the lookup](feature/system-overview.md#the-flow-a-lookup)).
- **Reading.** Pages are read by rules and the small models into people, roles and events with their dates, agencies, offences, amounts and penalties, and into identity facts about the listed person (age or birth year, title, place, nationality). Every fact keeps its sentence and source.
- **Rules and models side by side.** The rule digest and the models' readout are kept apart in the digest, each with its own provenance; neither overrides the other. The models' known errors are corrected by fixed rules only where a correction measurably helped on the annotated documents, and a rule result is not merged into the models' (on judgments and press releases it made them worse). The models are optional: without them the rules read alone. A model reading is never identity evidence; a person only the models found on a page is still a candidate by name, matched like any page person ([external sources](feature/external-sources.md#common-path)).
- **Web facts are identity evidence.** A fact that fits or contradicts the customer becomes an evidence group with its citation `[S#]`, scored as a rule item weighted by its source's reliability ([scoring rule](feature/scoring-rule.md)). Until a Golden Case validates it, web evidence cannot close a pair as NO_MATCH or raise it above PROBABLE_MATCH; it supports, conflicts and orders review. The same holds for a value stated next to the Profile person's name in attached news ([identity](#identity-and-identification)); the one decided exception is the two-year conflict on stated birth dates and ages.
- **One event, one piece of evidence.** Reports of the same party, event time and charge are one event; the summary lists every source of it. A fact stated by one source is never generalised to all.
- **Every source used has a summary**: publisher, date, title, then the people and events in fixed sentence patterns, each phrase a slot of a cited sentence. Rewording never swaps actor and object, and the event date is never the publication date. A page's date is the publication date it states, or `MISSING`; only when it states none does its update date stand in (user, 2026-11-27), shown and never a report date, since a site's update date can lie far from the publication date ([external sources](feature/external-sources.md#common-path)).
- **Source condition, legal stage and AML relevance** keep their own rules over structured Profile fields; the digest does not set them.
- **The legal stage in attached news is a vote.** The vote is a fixed rule over three readings (D4: no model decides): the rules and two optional stage models behind `IStageReader`, a person-stage classifier in the process and a large language model on an endpoint inside the bank. With both models answering, only a stage all three give decides; otherwise the stage is UNKNOWN and a reviewer reads it with every reader's stage beside it, since a stage only two give is wrong too often to be an automatic answer. With one model or none the rules' stage stands. A configured model that gives no answer is a missing answer, never imputed from the other readers: the stage is UNKNOWN with an indicator, so a missing answer is told apart from a model's UNKNOWN and from a model not configured, and a batch job retries before it writes; a model outage must not hand the stage back to the rules, which alone give a stage to many persons who are not suspects. The vote table, codes and retries are in [three readers](feature/watchlist-and-adverse-information.md#three-readers).
- **The stage rules are only those the vote needs**: a rule is kept only if removing it lowers the three-way vote's precision on a measured set, and may go when no measured set's precision falls ([stage model training](plan/model-training.md#what-is-judged)), so the rules alone are a weaker stage reader than the vote ([stage from attached news](feature/watchlist-and-adverse-information.md#stage-from-attached-news)).

Consequences:

- SIP is not SIE, and RCA is not the Case's related party; both are spelled out in the [terms](feature/system-overview.md#terms).
- The news digest, its codes and its known limits are specified in the [feature spec](feature/watchlist-and-adverse-information.md#news-digest); web identity evidence will add evidence groups and codes there and in [identity adjudication](feature/identity-adjudication.md).
- Customer data leaves the bank in the search query and, in the target architecture, in the lookup of collected data, and nowhere else ([personal data boundary](feature/system-overview.md#personal-data-boundary)); so the provider's terms on keeping queries are part of choosing it ([open question](plan/open-questions.md#external-sources)). List-side queries, once built, carry public list data only. Each query is recorded per Case.
- Model accuracy is measured on the bank's annotated judgments and press releases, outside the repository, and recorded in [stage model training](plan/model-training.md#stage-readers) and [news model training](plan/model-training.md#news-models); there is no Golden Case for web evidence yet.
- With the stage models configured, a revision depends on two models and the language model's answer: temperature 0 and a fixed seed make it repeatable on one server and model build, not across builds. The condition names each reader that voted, not its model version.
- The language model's call takes seconds to minutes, one per news item of a hit. For a Case and for a received page the calls are made before the analysis, which stays pure and synchronous, and awaited with the caller's token: a blocking call would hold a pool thread for each waiting Case and could not be cancelled. One call's timeout and the budget of all calls in one analysis stay below the batch deadline, so a slow server leaves language-model answers missing, never the revision ([cost](feature/watchlist-and-adverse-information.md#three-readers)).

## Validation backlog and deferred capabilities

Only GC-11 and GC-12 are real cases; GC-01 to GC-03 are synthetic stand-ins until their real cases are supplied ([Golden Cases](plan/poc-delivery-plan.md#golden-cases)), and waiting for GC-04 to GC-08 would stall all work. The list database and search index, Profile merging, source refresh, entity identity evidence, Fellegi-Sunter and risk scoring are wanted in the PoC, though no Golden Case validates them yet.

Decisions:

- **Pending Golden Cases do not block development.** The automatic decisions related to each pending case stay disabled or restricted until it is validated ([validation backlog](plan/poc-delivery-plan.md#validation-backlog)), or until the user releases one by decision, as for the DOB conflict, which GC-06 will check when supplied ([hard conflict gate](feature/identity-adjudication.md#hard-conflict-gate)). GC-04 and GC-05 will check PEP/RCA and Sanction acceptance; those list types hold no candidate in human review ([identity](#identity-and-identification)), so until they are supplied a NO_HIT on them rests on the validated hard-conflict rules alone.
- **Deferred capabilities are built without changing any Phase 1 control:**
  - **List database and retrieval**: `list_profile` keeps every captured Profile version with its SHA-256; `Core/Retrieval/ProfileIndex` searches it by exact alias, then by word BM25, character n-grams and a shared reading key fused by reciprocal rank ([retrieval modes](feature/identity-adjudication.md#retrieval-modes)). Scores rank only.
  - **Profile merging**: `ProfileMerge` groups Profiles on a shared comparable document key or a recorded "same as" link, never on names; merged Profiles keep their IDs.
  - **Source refresh**: `case_input` stores the files of every revision; a changed Profile re-analyzes each Case whose latest input used it.
  - **Entity evidence**: registration number with jurisdiction, IMO number. Agreement is PROBABLE_MATCH (external REVIEW); no automatic MATCH or NO_MATCH for entities.
  - **Fellegi-Sunter**: `FellegiSunter.Score` over the hit prerequisites, DATE_OF_BIRTH, DOCUMENT and any other support, with placeholder m and u partly measured on sanctions lists against each other ([calibration weight](feature/identity-adjudication.md#calibration-weight)), outside every result and decision.
  - **Risk scoring**: `RiskScoring` runs only with a bank-approved `RiskPolicy`; none ships, so no pair is scored. It grades AML risk after the decision and is not the [scoring rule](feature/scoring-rule.md) that decides the match; its list and stage weights may be superseded there by the source-condition score (not decided).

Consequences:

- Pending cases block claims of validated automation in their area, not the design.
- Phase 1 behaviour is unchanged for every Golden Case. Thresholds, m/u, entity rules and risk weights are placeholders until calibrated or approved, each marked in code.
- Case-table candidates remain the input of `POST /api/cases`; index search does not feed a Case automatically.

## Business API, data and workbook

The API is integrated by the bank's business systems and reviewers' tools. They read whole business objects and look operations up by business area. The stored results will calibrate thresholds, monitor review rates and missing data, and reproduce any revision for audit; each of those properties is real only if a test fails when it is lost. Provenance practice records what a run actually used (W3C PROV).

Reviewers also read, filter and file cases in Excel. Spreadsheet practice (Broman and Woo, 2018) is one table per sheet, one header row, one value per cell, no meaning carried by colour, and a data dictionary. Text a spreadsheet takes as a formula runs when opened (OWASP CSV injection, CWE-1236).

Decisions:

- **Full objects by default.** `GET /api/cases/{caseId}`, `…/hits/{hit}` and `GET /api/profiles/{profileId}` return the full object; `view=summary` returns pure functions over the stored records, without identifier values and, of personal data, only names. A Case write returns the Case summary with its links; other writes return their own record ([REST resources](feature/pipeline-api-and-batch.md#rest-resources)).
- **Operations.** One tag per operation by business area (`Cases`, `Batches`, `Profiles`, `Sources`, `Reference data`), a unique stable `operationId`, and a description of what it does and its business rules. RFC 9457 problems with a code-catalog `type`, `errors[]` and `fix`; key paging with `nextPageToken`; `top` and `truncated` on candidate lists.
- **Contracts.** The OpenAPI document and every published JSON Schema are snapshots in `tests/Aml.Tests/E2E/Contracts`; any difference fails a test.
- **AI-ready data**, each condition checked by a test:

| Use | Condition |
|---|---|
| Integration | typed records with published JSON Schemas; every field described; every emitted code in the code catalog |
| Calibration, monitoring | fact tables (`case_hit`, `hit_evidence`, `hit_reason`) written with the JSON in one transaction rebuild every Golden decision; `analysis_quality` per revision |
| Audit | `analysis_lineage` names only what ran: input file hashes, each Profile's list version, source-policy, code-catalog, schema and application versions; a model that runs records its version (the news models: `newsModelVersion`), its output kept apart from the decision |
| Minimization | `x-sensitivity` (`PERSONAL`, `IDENTIFIER`) on schema fields |

- **One source of meaning, no old formats.** The code catalog (`GET /api/codes`) and schema descriptions (`GET /api/schemas`) are the one source of meaning. A record change raises `CaseJson.SchemaVersion`, changes the schema script `0001`, and rebuilds the PoC database. A new table, or a new nullable column read as null on rows stored before it, that changes no stored record is an add-only script after it (`0002_web_page.sql`, `0003_web_page_published.sql`), applied to an existing database without a rebuild.
- **Case workbook.** `GET /api/cases/{caseId}/workbook?view=summary|full&revision=` renders one revision as `.xlsx`. It restates the stored revision and adds no finding. Each sheet is one table with a frozen, filterable header; the hit number joins the sheets. **Each fact appears on one sheet only**; other sheets refer to it by hit number, `[S#]` or code (not built: the 命中 sheet's summary columns still restate 比對 and 證據). `view=full` adds identifying values. Text is a text cell, never a formula; text past 32,767 characters is cut with a note. Written with the .NET standard library; the same revision gives the same bytes. `Cache-Control: no-store`.

Consequences:

- A default response can hold identifier values; a consumer that passes data on asks for `view=summary` or drops `x-sensitivity` fields. The OpenAPI examples are GC-03 summaries.
- A route, field or description change updates the snapshots in the same commit (`AML_UPDATE_SNAPSHOTS=1`).
- A schema change other than a new table or nullable column costs a database rebuild in the PoC; before production, add-only migrations from the current schema.
- Calibration recomputes Fellegi-Sunter from stored revisions; only hits are stored, so non-matching pairs must be gathered for it.
- A workbook is a copy outside the system: access control stops at the download, and each issue is logged. There is no batch workbook.

## Application, persistence and batch

The system has six business modules but modest volume and one team. Distributed services would add network, deployment and consistency cost before any measured need. The bank needs a stack with long-term support, a secure supply chain and production support. The PoC must prove adjudication logic and traceability; a UI would test neither. The team wants compile-time layering so decision logic cannot depend on infrastructure.

The PoC needs a database that runs anywhere with no setup; production will use SQL Server or Oracle. Most records are append-only, the job queue needs precise atomic SQL, and bank reviewers prefer SQL they can read. Batch needs durability, retry, dead-letter, idempotency, lineage and progress queries; schedulers such as Quartz.NET handle *when*, not per-item business state, and every trigger in scope is an event. All SQLite writes go through one group-committing writer. With `synchronous = FULL` the log sync dominates batch throughput ([measured](feature/pipeline-api-and-batch.md#group-commit)). With `NORMAL`, WAL stays consistent but may roll back the newest transactions after a power loss; PostgreSQL's asynchronous commit is the same practice, safe when the client takes no external action on the lost write.

Decisions (the application structure and stack are subject to bank technology governance):

- **One deployable.** The six L2 modules are logical boundaries (folders and namespaces), deployed as one application unless measured capacity or operations justify separation. Only Case and Adjudication Management publishes Case state; other modules return typed results ([write ownership](feature/system-overview.md#write-ownership)).
- **Two systems after the PoC** (user, 2026-11-28). Beside the rule above, the two halves are separated by personal data: Runtime Query runs inside the bank, and Data Processing for the public sources runs on a platform in the cloud (GCP Taiwan), reached through one service API ([target architecture](feature/system-overview.md#deployment)). The PoC stays one deployable; the four projects and their dependency rules hold in both systems.
- **Stack.** C# on bank-approved .NET LTS (.NET 10 for the PoC), ASP.NET Core, a relational database, Linux containers.
- **API only.** The PoC delivers an API documented with OpenAPI; no UI is built. Sensitive evidence is returned only by authorized Case endpoints.
- **Four projects, one-way dependencies:**

```text
Api ──► Services ──► Core
 │                    ▲
 └────► Infra ────────┘
```

  - **Core**: domain types, normalization, policies, ports; zero package dependencies.
  - **Services**: orchestration and the Case write path.
  - **Infra**: persistence, readers, job queue, web text; implements Core ports.
  - **Api**: composition root, endpoints, background worker.
- **Database.** SQLite for the PoC, designed for SQL Server or Oracle from day one. This covers the on-premises half; the cloud half of the target architecture keeps public data in its own stores. Dapper for data access, DbUp for schema scripts, no EF Core. Portability rules, type mapping and the dialect seam are in [persistence](feature/pipeline-api-and-batch.md#persistence).
- **SQL catalog.** All DML is in one XML catalog per database (`Sql.sqlite.xml`, later `Sql.sqlserver.xml`, `Sql.oracle.xml`), validated at startup against a shared `Sql.xsd`; startup fails if a catalog lacks an id another defines. DDL stays in DbUp scripts ([SQL catalog](feature/pipeline-api-and-batch.md#sql-catalog)).
- **Job table.** Batch runs from a database job table and a hosted `BackgroundService` with optimistic claiming; the claim SQL is identical on all providers. A scheduler, if timed triggers are ever needed, only enqueues into the same table ([durable batch execution](feature/pipeline-api-and-batch.md#durable-batch-execution)).
- **Replayable job writes.** A write is durable unless made inside `WriteDurability.Replayable()`. The writer commits a batch with `FULL` when it holds a durable write, else `NORMAL`. Every job write (claim, lease, Case creation, analysis, complete, fail) is replayable; every API write is durable. A batch item's new Case takes its job's id.

Consequences:

- Golden Case tests run against Core without database or HTML.
- `CaseService` is the only writer of Case state (through `ICaseStore`), kept so by review: the compiler does not enforce it (Core, Services and Infra expose their internals to `Aml.Tests` only).
- The stack is subordinate to the bank's supply-chain and production standards; packages, build settings and layout are in the [implementation baseline](plan/poc-delivery-plan.md#solution-structure).
- Switching databases means a dialect class, a catalog and DDL scripts; Core and Services do not change. The repository contract tests are the acceptance criterion. Oracle pitfalls (`''` as NULL, `:` parameters, identifier limits) still surface only on Oracle.
- Mapping is hand-written; no automatic migrations.
- Ceiling: many concurrent workers waste claim attempts; move to `UPDLOCK, READPAST` or `FOR UPDATE SKIP LOCKED` when measured.
- Batch throughput is set by the single writer's statements, not by the log sync ([measured](feature/pipeline-api-and-batch.md#group-commit)). After a power loss the newest job writes may be lost, oldest kept first; the job runs again after its lease (`Batch:Lease`, 5 min), or is dead-lettered (`LEASE_EXPIRED`) on its last attempt. A replay has the same inputs and result under the same Case id; its lineage and times are the replay's. A durable write also makes earlier job writes durable, so an API action never refers to a lost Case.

## Licences

MediatR, AutoMapper and FluentAssertions moved to commercial licences in 2025; in a bank each commercial dependency needs procurement and legal review. The PoC reads news with small models run inside the bank beside the rules, and may use a large language model ([sources](#sources-and-list-types)); the same licence rule applies to every model. The Traditional Chinese models of CKIP are GPL-3.0 and were trained on corpora licensed for non-commercial research only (Academia Sinica Balanced Corpus 4.0, OntoNotes 5.0, Chinese Gigaword).

Decisions:

- **Libraries.** No commercially licensed packages: plain handler classes, hand-written mapping, xUnit `Assert`. Built-in .NET capabilities come before new packages; any package goes through the [implementation baseline](plan/poc-delivery-plan.md#packages).
- **Models.** Code and weights are permissive (Apache-2.0, MIT), and no training corpus is known to forbid commercial use. A corpus that is not published does not rule a model out; a corpus known to be licensed for non-commercial use does. CKIP models are not used. The base model is `bert-base-chinese` (Apache-2.0), fine-tuned on court judgments and government press releases (outside copyright under 著作權法 第 9 條) and on news the bank has licensed for training.
- **Training outside, running in .NET.** Training and ONNX export run in Python outside the .NET solution; the system runs the exported models in .NET with ONNX Runtime (MIT). Model files and gathered text stay outside the repository. The person-stage classifier is such a model: `bert-base-chinese` fine-tuned on the same labelled text.
- **The large language model is Gemma** (user, 2026-11-28). Gemma 4, the model measured for the [stage vote](feature/watchlist-and-adverse-information.md#three-readers), has Apache-2.0 weights; its training corpus is not published, as `bert-base-chinese`'s is not, and both stand under the rule above. The reader runs only when `StageModels:LlmUrl` is configured, and the system works without it, the rules' stage standing. Ollama, which serves it, is MIT and runs outside the .NET solution.

Consequences:

- Slightly more hand-written code, no licence exposure.
- Labelled data is made by the bank; ordinary press articles are not used for training until the bank's licence allows it.
- The corpora of `bert-base-chinese` (generally taken to be Chinese Wikipedia) and of Gemma are unpublished: a residual uncertainty, accepted for both.

## Former record numbers

| Former ADR | Now in |
|---|---|
| 0001, 0002, 0003, 0018, 0019; 0004, 0017, 0020 | [Identity and identification](#identity-and-identification) |
| 0005, 0016; 0012, 0028 | [Sources and list types](#sources-and-list-types) |
| 0008, 0021 | [Validation backlog and deferred capabilities](#validation-backlog-and-deferred-capabilities) |
| 0023, 0022, 0024, 0025, 0027 | [Business API, data and workbook](#business-api-data-and-workbook) |
| 0006, 0007, 0009, 0013; 0010, 0011, 0014, 0026 | [Application, persistence and batch](#application-persistence-and-batch) |
| 0015, 0029 | [Licences](#licences) |
