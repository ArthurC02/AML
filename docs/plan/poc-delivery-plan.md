# PoC Delivery Plan

What is built, how it is validated and what was measured: the state of the PoC, the Golden Cases and the other validation sets, the measured figures, the delivery gates and release controls, how the service is operated, and the implementation notes the code does not explain. This document owns the measured figures; other documents link here.

## State

**Built** (rules and algorithms decide; both stage models optional; each rule is in the document linked):

- readers for the bank's `.txt` and `.html` exports, in the real export's layout ([extraction](../feature/extraction-and-normalization.md));
- candidates folded to one alert per Profile; source conditions per list type; legal stage from attached news by the rules, with the classifier and the language model voting when configured ([three readers](../feature/watchlist-and-adverse-information.md#three-readers));
- identity ([identity adjudication](../feature/identity-adjudication.md)): automatic MATCH on [direct identification evidence](../feature/identity-adjudication.md#direct-identification-match), on an [uncommon name with its full birth date](../feature/identity-adjudication.md#direct-name-and-birth-match), on an [identification with its birth date](../feature/identity-adjudication.md#direct-identification-and-birth-match) and by the guarded [match weight](#match-weight-thresholds); automatic NO_MATCH on the validated rules of the [hard conflict gate](../feature/identity-adjudication.md#hard-conflict-gate); advisory signals that never conclude ([measured](#real-shape-synthetic-set));
- legal persons: the [organisation name comparison](../feature/identity-adjudication.md#organisation-name-comparison), REVIEW on a name alone, the list search's `ORG_STEM` route, and MATCH on an [equal registration number](../feature/identity-adjudication.md#direct-entity-identifier-match);
- the [scoring rule](../feature/scoring-rule.md) as each alert's account of its evidence; it decides nothing;
- a received URL ([external sources](../feature/external-sources.md)): a Case's `pageUrls`, the `FETCH_PAGE` job, its [page assessment](../feature/external-sources.md#page-assessment) when `StageModels:LlmUrl` is set, its persons and [firms](../feature/external-sources.md#a-firm-named-on-a-received-page) as candidates of that Case;
- the [grounding search](../feature/external-sources.md#grounding-search-source-3) in both modes, with the Gemini provider ([built from the documentation, not run live](../feature/external-sources.md#the-gemini-provider)) and an empty host allowlist;
- a Case's [judgment lookup](../feature/external-sources.md#the-judgment-lookup-of-a-case) with `Platform:Url` set, tested against a platform in memory;
- the bank host's own walk through a Case's sources, stopping once every pair is decided ([the Case's workflow](../feature/pipeline-api-and-batch.md#the-cases-workflow));
- explanation, append-only revisions, batch on the job table, persistence on SQLite.

**Not built, and why:**

| Item | Why |
|---|---|
| automatic NO_MATCH on an identification conflict other than two national identity numbers, an impossible role | no real case validates them |
| a veto on a gender stated next to the name, an age read through an anonymised form, ID digits | the values are almost never there on real material ([real material](#real-material)) |
| reading a company and position beside a named person | the customer record has no employer field to compare it with |
| a concluding rule for a firm-name agreement (a page firm or a list organisation without a comparable number stays REVIEW) | it needs pairs whose truth is known; a name alone does not show the page's firm is the customer ([firm names, measured](#firm-names-measured), [open questions](open-questions.md#external-sources)) |
| a page's assessed persons the rules did not read, and its products, as candidates | a listed party is a proposal; about three names in ten the model lists are not parties ([page assessment, first measured](#page-assessment-first-measured)) |
| the search's result presentation (highlights, one-line summaries) and complaint statistics | wait for their open rules ([grounding search](../feature/external-sources.md#grounding-search-source-3)); the provider (Gemini) and the platform's `searchWeb` are built, never run against the live API |
| the collection of judgments and the Case's lookup of them | built, run against invented answers only; the collection has no account ([external sources](../feature/external-sources.md#court-judgments-source-1)); the synthetic judgments are generated, not run ([external sources](../feature/external-sources.md)) |
| a stored source Profile with versions, publisher and kind; risk categories from a page's offences | proposed with the grounding search and judgments ([external sources](../feature/external-sources.md#common-path)) |
| text cleaning at the input boundary; one definition of sentence and line ends | they change decisions and model input, so they wait for measurement ([text cleaning phases](#text-cleaning-phases)) |
| the legal-stage and relevance readers (`SentenceText.MentionsAnyName`, `RulingText`, `AmlRelevanceStated`) on the one mention set: they still find a name by containment, so a Profile alias An is found inside than and Ou inside court | no wrong person was measured by it ([names in a text, measured](#names-in-a-text-measured)), and on whole mentions the stage vote is unchanged on the six development sets |
| the domain allowlist's content | the mechanism is built (`Search:AllowedHosts`); the domains are the maintainers' and open ([external lookups](../feature/system-overview.md#external-lookups)) |
| the target architecture's two systems (flows A and C, the cloud platform) | a plan; what the PoC has of it: [target architecture](../feature/system-overview.md#what-the-poc-has-of-it) |
| entity Profiles beyond REVIEW, other than MATCH on an equal valid registration number of an organisation record or an equal valid IMO number between a ship and a vessel record | the entity rules are not validated ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities)) |
| authentication and authorization | the identity provider is the bank's Entra ID, integrated when the user says ([decisions](../decisions.md#application-persistence-and-batch)) |

## Metrics

The system must be able to say match or not: a system that leaves every pair to review is conservative but worthless (the owner's requirement). The primary identity measure is the **decided rate**, the share of pairs concluded MATCH or NO_MATCH without a reviewer, guarded by Auto-MATCH precision and Auto-NO_MATCH precision; the Review Rate is its complement. Beside it: field extraction correctness; missing, unparseable, ambiguous and conflict rates; Candidate Profile Recall@K; Duplicate Alert Rate; Probable-Match Yield; Evidence Completeness; Decision Traceability; Re-adjudication Stability; batch completion, retry recovery and latency distribution.

No target percentage or latency is committed before representative data and bank tolerance are agreed.

Not measured: field extraction correctness and Recall@K on real pages (need HTML samples and labelled extraction), batch completion, retry recovery and latency (need representative volume; the `aml.*` metrics collect them).

## Requirement scorecard

The system is judged by what it must do for each of its four sources ([external sources](../feature/external-sources.md)): find the right person, exclude the wrong one, get the source condition right, and state the facts right. Each measure runs through the Case output (pair result and explanation), never one component's count. No target is set before the owner agrees one. The figures are in [current evidence](#current-evidence); this table says what data each measure needs and whether it exists.

| # | Source | Measure | Data it needs | Exists |
|---|---|---|---|---|
| 1 | Sanction / PEP lists | right person kept: true matches never NO_MATCH, share at MATCH and PROBABLE_MATCH | labelled customer × list pairs, GC-04 (PEP), GC-05 (Sanction) | no: only GC-01 to GC-03, GC-11, GC-12; no Sanction or PEP case. Synthetic: [end-to-end set](#end-results) |
| 2 | Sanction / PEP lists | wrong person excluded: automatic MATCH precision (no different person at MATCH), NO_MATCH precision, share of different persons at LOW priority | GC-06, GC-07, labelled different-person pairs | no. Synthetic: [adversarial set](#adversarial-synthetic-set), [end-to-end set](#end-results) |
| 3 | Sanction / PEP lists | condition right: list type and status against the export's flags | exports with the flags set | no: GC-11 and GC-12 have every flag empty. Synthetic (20% with flags): [chain stages](#chain-stages-the-stage-3-table-deciding) |
| 4 | judgments | right person found: labelled defendants read as persons with name and stage, end to end | annotated judgments | yes (gold labels outside the repo) |
| 5 | judgments | condition right: unanimous-vote stage precision and coverage on court sets | measured stage sets | yes ([stage model training](model-training.md#stage-readers)). Synthetic: [chain stages](#chain-stages-the-stage-3-table-deciding) |
| 6 | judgments | wrong person excluded under redacted names: same-surname others not raised above REVIEW LOW / NORMAL | labelled customer × judgment pairs | no. Synthetic (a court text attached to a Profile): [end-to-end set](#end-results); masked judgments generated, not run |
| 7 | URL page | page read: share of pages whose main text holds every labelled person's sentences | annotated news and press-release pages with their URLs | partly: texts annotated, the fetch path built (`pageUrls`) but not measured on them. Synthetic: [received pages](#external-sources), [matched against the customer](#received-url-matched-against-the-customer) |
| 8 | URL page | facts right: persons, events and stated age, birth date and gender next to a name, against gold | annotated news and press releases | partly: persons and events yes ([news model training](model-training.md#news-models)); what stands beside a name is counted on [real material](#real-material), not labelled per value. Synthetic: [chain stages](#chain-stages-the-stage-3-table-deciding), [received pages](#received-url-matched-against-the-customer) |
| 9 | URL page | condition right: stage of the matched person; non-suspects raise nothing | measured stage sets, non-suspect persons | yes. Synthetic: [chain stages](#chain-stages-the-stage-3-table-deciding), [received pages](#received-url-matched-against-the-customer) |
| 10 | grounding search | right person found: share of labelled customers whose known adverse page is among the kept, fetched results | labelled customers with known pages; a search provider | no. Synthetic result sets generated, not run (path and Gemini provider built, never run live) |
| 11 | grounding search | wrong person excluded: same-name others among the results not raised above REVIEW NORMAL | the same, with same-name pages labelled | no. Synthetic same-name results generated, not run |
| 12 | all | decision reproducible and explained: every validated Golden Case reproduced; every item and veto has a catalog code; a re-score of stored revisions is identical | Golden Cases, stored revisions | data yes; the re-score test is proposed, not built |

## Golden Cases

Fixed, versioned regression scenarios in `samples/golden`, one folder per case with its inputs and `expected.yaml`. GC-11 and GC-12 are anonymized real cases (`.txt` export); GC-01 to GC-03 are synthetic (fictional data built from the scenario) until the real case is supplied. Validated Golden Cases are authoritative: when a policy or spec disagrees with one, the policy is changed. A case's expected result changes only through a new, business-approved case version. The scenarios are design test cases, not legal findings; logs and public documents carry no unnecessary personal identifiers from them.

### Summary

| ID | Scenario | Expected system result | Human outcome (label) |
|---|---|---|---|
| GC-01 | Same name, impossible age/role | NO_MATCH | Not matched |
| GC-02 | Fraud HIT, identity insufficient | REVIEW | Human NO_MATCH |
| GC-03 | Multilingual strong partial match, active wanted list | PROBABLE_MATCH / REVIEW | Human MATCH |
| GC-04 | PEP or RCA | Pending | Pending |
| GC-05 | Sanction | Pending | Pending |
| GC-06 | Full DOB hard conflict | Pending | Pending |
| GC-07 | Highly similar but final NO_MATCH | Pending | Pending |
| GC-09 | Foreign PEP, non-Taiwanese customer, insufficient data (Article 22 ①) | REVIEW, recommendation ON_LIST | Pending |
| GC-10 | Same person, adverse news unrelated to ML/TF/PF (Article 22 ②) | recommendation NOT_ON_LIST for that condition | Pending |
| GC-11 | Taiwanese customer on adverse media, year-only DOB | PROBABLE_MATCH / REVIEW | Human MATCH |
| GC-12 | Related party with a common name, no comparable identifiers | REVIEW | Human UNRESOLVED; senior approver NOT_ON_LIST |

### GC-01: Same name with impossible age/role

Synthetic: [samples/golden/GC-01](../../samples/golden/GC-01/expected.yaml).

**Conditions.**

- multiple alias rows point to two unique Profiles;
- name, gender and nationality provide weak-to-medium support;
- an explicitly attributed adult corporate role occurred when the customer was approximately five to six years old.

**Expected processing.**

- deduplicate by Profile ID;
- preserve name support once within the NAME group;
- create `IMPOSSIBLE_AGE_AT_REPORTED_EVENT` from dated role evidence;
- system result: `NO_MATCH`;
- source classifications remain independent.

**Regression assertions.**

- must not count alias rows as separate people;
- must not let several weak agreements offset the hard conflict;
- must not convert source Financial Crime into customer identity.

### GC-02: Fraud condition HIT, insufficient identity evidence

Synthetic: [samples/golden/GC-02](../../samples/golden/GC-02/expected.yaml).

**Conditions.**

- exact local-language name and same nationality;
- source keyword explicitly contains Fraud and Tax Evasion;
- no Profile DOB, identification, address, contact or comparable employment identifier;
- event timing is plausible, not contradictory;
- legacy case says confirmed non-match without detailed evidence.

**Expected processing.**

- source condition: `conditionType: ADVERSE_MEDIA`, `HIT`, `riskCategories: [FRAUD, TAX_EVASION]`;
- system identity decision: `REVIEW`;
- imported decision: `NO_MATCH`;
- the documented human outcome (NO_MATCH) is a label for measurement; the system result stays REVIEW.

**Regression assertions.**

- Fraud HIT must not force identity MATCH;
- temporal plausibility must not count as proof;
- legacy decision must not masquerade as system output.

### GC-03: Multilingual probable match on official wanted list

Synthetic: [samples/golden/GC-03](../../samples/golden/GC-03/expected.yaml).

**Conditions.**

- Vietnamese name with and without diacritics normalizes consistently;
- gender, nationality and birth year agree;
- Profile contains year-only DOB;
- customer resides in Taiwan while the source has a Vietnam address;
- source is an active official wanted list;
- legacy/human review confirms a match.

**Expected processing.**

- two name hits deduplicate to one Profile;
- DOB comparison is `BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE`;
- cross-country addresses form a soft difference, not hard exclusion;
- system identity result: `PROBABLE_MATCH`, externally `REVIEW`;
- source condition: `conditionType: OFFICIAL_WANTED_LIST`, `status: HIT`, `legalStage: WANTED`;
- human decision: `MATCH`;
- final disposition: `ON_LIST`, based on the human decision.

**Regression assertions.**

- do not treat different current/source addresses as automatic NO_MATCH;
- do not claim full-date agreement;
- do not describe wanted status as conviction.

### GC-11: Taiwanese customer on adverse media with year-only DOB

Real case, anonymized: [samples/golden/GC-11](../../samples/golden/GC-11/expected.yaml).

**Conditions.**

- customer: Taiwanese man, a three-character local name and its English romanization, full DOB, national ID, occupation wholesale and retail, address written with the pre-2010 county name and full-width digits;
- two candidate rows (the name in traditional and in simplified script), both pointing to the same Profile;
- Profile: Taiwanese man, original-script names with one-character variants of the surname and of a given name, romanizations spelled otherwise than the customer's English name, two birth years (1973 and 1972), no identification, no address, category SIP / Financial Crime;
- attached news: a bank branch manager colluding with a fraud ring; the snippet does not state indictment or judgment;
- the case already carries legacy manual results (符合, 確認後符合).

**Expected processing.**

- one alert after deduplication;
- list type ADVERSE_MEDIA by category mapping, `riskCategories: [FINANCIAL_CRIME]`;
- name, gender and nationality agree as alert prerequisites;
- DOB: 1973 agrees at YEAR precision; 1972 is recorded as `PROFILE_MULTIPLE_DOB`, not as a conflict;
- no identification, employment or address on the Profile side;
- stage 3 row 4: `PROBABLE_MATCH`, externally REVIEW, with `NO_BILATERAL_DIRECT_IDENTIFIER`;
- Article 22 ① not applicable (both Taiwanese); `amlRelevance` stays UNCERTAIN until the reviewer sets it;
- region relevance and judgment lookup are triggered;
- legacy results stored as ImportedDecision only;
- human decision: `MATCH`; final disposition: `ON_LIST`.

**Regression assertions.**

- two rows must not become two alerts;
- legacy 符合 must not become evidence or the system's decision;
- a second Profile birth year must not create a conflict, and a year match must not be reported as a full-date match;
- the news job title must not be compared with the customer's occupation as structured evidence;
- fraud must not be treated as unrelated to money laundering.

### GC-12: Related party with a common name and no comparable identifiers

Real case, anonymized; business label 無法判斷: [samples/golden/GC-12](../../samples/golden/GC-12/expected.yaml).

**Conditions.**

- screened subject: the account holder's legal representative (related party), a very common three-character name, full DOB, Taiwanese, no gender field, no identification, an ID-shaped reference number, two addresses plus a postal-code-only line;
- Profile: Taiwanese man of the same name, no DOB, no identification, residence country only; related Profiles for an employer company and a wife; categories SIP / Financial Crime and Tax Crime; notes say he ran a nursing home and was indicted with six others;
- attached news: indictment of seven people; the headline's 18-year sentencing request is for another couple; the subject is named among the others;
- business outcome: 無法判斷, a grey area where identity cannot be decided; the legacy 理由 text 確認後不符合 is imported only and is not the identity outcome.

**Expected processing.**

- comparisons use the related party's own data; the account holder's data, when supplied, is case context only and changes no identity result;
- list type ADVERSE_MEDIA, `riskCategories: [FINANCIAL_CRIME, TAX_CRIME]`, `legalStage: INDICTED`;
- name and nationality agree; gender is SUBJECT_MISSING; nothing else is comparable;
- stage 3 row 6: `REVIEW` with `NO_NON_PREREQUISITE_SUPPORT` and `NO_BILATERAL_DIRECT_IDENTIFIER`;
- judgment lookup not required: the article names the person exactly and reports only indictment and sentencing requests;
- the reviewer cannot resolve identity: `UNRESOLVED` with pending verifications (company registry, cross-check platform, asking the customer), Article 22 ③ escalation;
- the senior approver selects `NOT_ON_LIST` (confirmed by business); identity stays unresolved.

**Regression assertions.**

- the reference number must not become an identification;
- a common-name exact match must add no support;
- the other couple's sentencing request must not be attributed to the subject;
- `NOT_ON_LIST` must not be reported as a different person.

### Cross-case regression rules

- retrieval score is never identity probability;
- aliases do not multiply risk;
- source HIT and identity decision remain separate;
- every system decision identifies evidence and decision lineage;
- incomplete data remains visible.

### Validation backlog

GC-04 (PEP/RCA), GC-05 (Sanction), GC-06 (full DOB conflict: the rule concludes NO_MATCH more than two years apart, and a different person born within two years shows its cost), GC-07 (highly similar, final NO_MATCH), GC-09 (Article 22 ① foreign PEP presumption) and GC-10 (Article 22 ② unrelated adverse news) wait for a real case. They do not block Phase 1; each blocks a claim of a validated automatic decision in its area ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities), [delivery gates](#delivery-gates)).

### Augmented cases

Rules without a Golden Case are exercised by augmented cases: one controlled change to a Golden Case, run end to end through the reader and the analyzer ([AugmentedCaseTests](../../tests/Aml.Tests/Integration/Cases/AugmentedCaseTests.cs)). The base folder is copied and never modified.

They are not Golden Cases:

- not authoritative: their expected values follow the current policy and change with it;
- no human label, so they stay out of the [Golden Case results](#golden-case-results);
- they cannot validate a hard-conflict rule, which becomes an automatic NO_MATCH only on a validated real case or the user's decision ([hard conflict gate](../feature/identity-adjudication.md#hard-conflict-gate));
- a real case for the same rule replaces the augmented one.

Changes use the samples' dummy values (`A123456789`, `A223456788` failing the checksum on purpose); no real identifier is introduced. Employment and relatives are not in the bank export, so those cases add them to the subject after reading.

| ID | Base | Change | Rule | Expected |
|---|---|---|---|---|
| AUG-01-01 | GC-01 | customer DOB 1985 → 1972 (18 when named chairman in 1990) | `IMPOSSIBLE_ROLE_AT_REPORTED_EVENT` | fires, REVIEW (not NO_MATCH); Case IN_REVIEW |
| AUG-01-02 | GC-01 | customer DOB 1985 → 1977/3/18 (13 as chairman, 14 as general manager) | `MinimumRoleAge` boundary | chairman NO_MATCH; general manager no conflict, row 6 REVIEW; Case IN_REVIEW |
| AUG-01-04 | GC-01 | chairman from 1990 (year only) | `SOURCE_QUALITY_DOWNGRADE` | REVIEW; the other Profile stays NO_MATCH |
| AUG-02-02 | GC-02 | Profile DOB 1980 | `DOB_CONFLICT` (more than two years off at year precision) | stage 1 NO_MATCH, not FULL_DOB_CONFLICT |
| AUG-02-04 | GC-02 | news states 林美玲（30歲） | `AGE_DIFFERENCE_AT_REPORT`, `STATED_DOB_CONFLICT` | stage 1 NO_MATCH: the only stated value is more than two years off and the Profile has no DOB |
| AUG-02-05 | GC-02 | news 分案偵辦 → 起訴 | legal stage | INDICTED; `amlRelevance` stays UNCERTAIN |
| AUG-02-06 | GC-02 | keyword Money Laundering added | keyword risk category | `MONEY_LAUNDERING` added to risk categories |
| AUG-02-12 | GC-02 | customer DOB written 1975年9月2日 | unparseable value | `UNPARSEABLE:出生日期`, DOB SUBJECT_MISSING |
| AUG-02-13 | GC-02 | category Adverse Media, no keywords, news on drunk driving | Article 22 ② | UNRELATED, set aside, NOT_ON_LIST; identity unchanged |
| AUG-02-15 | GC-02 | news states 林美玲（女，民國64年9月2日生） | news birth date agrees | `NEWS_BIRTH_DATE_AGREES`, MEDIUM support, row 5 REVIEW (GC-02 is row 6); still no direct identifier |
| AUG-02-16 | GC-02 | news states a birth date of 民國70年1月1日 | `NEWS_BIRTH_DATE_DIFFERENCE`, `STATED_DOB_CONFLICT` | stage 1 NO_MATCH, NO_HIT (1981-01-01 is more than two years from 1975-09-02, the Profile has no DOB); the explanation summary names 新聞所載出生日期 under 不一致 |
| AUG-02-18 | GC-02 | Profile DOB 1975/9/2, the news states 民國70年1月1日 | two sources disagree | news NEUTRAL, UNCERTAIN; row 4 unchanged; `ATTACHED_NEWS_DISAGREES_WITH_PROFILE`, priority NORMAL, the summary says 來源不一致 |
| AUG-02-21 | GC-02 | news opens with a judgment's party block: name, gender and birth date on one line, ID number and residence on the next two | party lines | as AUG-02-15: MEDIUM support, row 5; the ID number in the news is not compared (IDENTITY_DOCUMENT stays SUBJECT_MISSING) |
| AUG-02-22 | GC-02 | news holds a two-defendant judgment: 提起公訴, then an order sentencing one and acquitting the other | judgment order | the Profile person's own outcome: CONVICTED when the order sentences them, ACQUITTED when it acquits them, whatever it says of the co-defendant |
| AUG-03-01 | GC-03 | Profile category → Politically Exposed Person (both sides Vietnamese) | Article 22 ① | ON_LIST presumption, identity unchanged |
| AUG-03-06 | GC-03 | Profile category → Relative or Close Associate | RCA | `RCA_UNCONFIRMED`, REVIEW, no presumption |
| AUG-03-07 | GC-03 | Profile category → Sanctions Lists, active named measure | sanction measure | Sanction HIT with program and jurisdiction, REVIEW, HIGH priority |
| AUG-03-09 | GC-03 | wanted list status Removed | inactive official list | OTHER_OFFICIAL_LIST, legal stage not WANTED |
| AUG-03-10 | GC-03 | address block country Taiwan → Viet Nam | `FIELD_CONFLICT` | finding recorded; field and text both kept |
| AUG-03-11 | GC-03 | candidate row PEP flag 是, 黑名單 and 負面新聞 否 | flags first | PEP HIT by FLAG with `FLAG_CATEGORY_CONFLICT`; NO gives NOT_HIT; ① ON_LIST |
| AUG-03-12 | GC-03 | every flag 否 | explicit NO | all NOT_HIT, NOT_APPLICABLE |
| AUG-03-14 | GC-03 | 黑名單 flag 是 | blacklist type from source fields | OFFICIAL_WANTED_LIST, WANTED |
| AUG-03-15 | GC-03 | customer and Profile supplied as HTML pages | HTML reader | same result as the export; raw pages hashed |
| AUG-03-16 | GC-03 | case table as HTML with flag checkboxes | checkbox flags | PEP HIT by FLAG; unchecked Is RCA? is NO |
| AUG-11-01 | GC-11 | Profile ID table with the customer's national ID | identification agreement | UNIQUE support; MATCH by the [direct identification match](../domain/identity-rules.md#direct-identification-match), HIT |
| AUG-11-02 | GC-11 | Profile national ID with another number | `NATIONAL_ID_CONFLICT` | stage 1 NO_MATCH |
| AUG-11-06 | GC-11 | Profile deceased, died 1970 | `DEATH_BEFORE_CUSTOMER_BIRTH` | fires, REVIEW, Case IN_REVIEW |
| AUG-11-07 | GC-11 | Profile address = customer address in current form | structured address | `SAME_ADDRESS_NO_PERIOD`, never support, row 4 unchanged |
| AUG-11-08 | GC-11 | full DOB plus the same company with overlapping periods | employment support | row 3 PROBABLE_MATCH |
| AUG-11-09 | GC-11 | an image file and an unrecognised `.txt` holding page source | attachment inventory | `UNSUPPORTED_ATTACHMENT` for both |
| AUG-11-10 | GC-11 | 客戶檢核處理紀錄 table appended to 案件資訊 | legacy processing record | ImportedDecision only; no extra candidate row |
| AUG-11-11 | GC-11 | as AUG-11-10, free text after the table | record boundary | `LEGACY_RECORD_BOUNDARY_UNCLEAR` |
| AUG-11-12 | GC-11 | customer type 法人 with a related-party file (one person, one company), Profile record type Entity naming a director | legal person's senior managers | same name: `ENTITY_SENIOR_MANAGER_AGREEMENT`, row 5 REVIEW, priority NORMAL; another name: `ENTITY_NAME_AGREEMENT`, row 5 REVIEW, priority NORMAL |
| AUG-12-04 | GC-12 | Profile 其他識別碼 with the related party's reference number | OTHER_IDENTIFIER | LOW support, never IDENTITY_DOCUMENT, row 5 REVIEW |
| AUG-12-05 | GC-12 | none | 2026-10-14 ruling | `ART22_RULING_20261014_MAY_APPLY`, recommendation NONE |

## Current evidence

Every figure below is pinned by a test (the Golden Case tests in `tests/Aml.Tests/Integration/Cases`, the generated sets' beside the code they measure, [modules](#modules)) except the [real material](#real-material), which is measured outside the repository on data that stays outside it, and the figures said to be measured, not pinned.

### Golden Case results

Measured, not pinned as rates, over the five [Golden Cases](#golden-cases) (six pairs), whose decisions and nine comparison rows the Golden Case tests pin. The cell counts behind the comparison-cell rates come from `AnalysisQuality.Of`, which computes the data quality stored with every revision. Augmented cases are excluded. Five cases are too few for any rate to mean more than "the rules reproduce the cases".

| Metric | Value | Note |
|---|---|---|
| Decided rate | 33% (2/6) | both GC-01 pairs, NO_MATCH by the validated veto; no MATCH |
| Duplicate Alert Rate | 0% | 9 candidate rows fold into 6 alerts, one per Profile |
| Auto-NO_MATCH Precision | 100% (2/2) | both GC-01 pairs |
| Auto-MATCH Precision | n/a on real pairs | MATCH is emitted on direct identification evidence: synthetic probes 60 right and 0 wrong on the realistic adversarial group, 7 of 7 on the end-to-end set; no real labelled pair yet |
| Review Rate | 67% (4/6) | |
| Probable-Match Yield | 100% (2/2) | GC-03, GC-11 |
| Evidence Completeness | 100% | 9 comparison rows per pair |
| Decision Traceability | 100% | reason codes and a conclusion on every pair |
| Missing / ambiguous / conflict rate | 56% / 2% / 0% | comparison cells; missing is mostly Profile DOB, identification and address, and the customer's employer (an occupation alone is not comparable with Profile roles, so GC-01's employment cell is missing, not ambiguous) |
| Re-adjudication Stability | 100% | an unchanged re-run lists no changes |

### Evidence score on the Golden Cases

`EvidenceScoreTests.Golden_case_scores` pins the [evidence score](../feature/scoring-rule.md#identity-score) of the six pairs beside the rules' decision: GC-01 ×2 `I` = 0 with the veto `IMPOSSIBLE_AGE_AT_REPORTED_EVENT` listed (NO_MATCH); GC-02 and GC-12 `I` = 0, nothing beyond the prerequisites (REVIEW); GC-03 and GC-11 `I` = 8, the birth year (PROBABLE_MATCH). The score decides none of them.

The four undecided pairs are a missing-data problem, not a rule problem:

| Pairs | What the data lacks |
|---|---|
| GC-02, GC-12 (only the prerequisites agree) | GC-02: the Profile has no DOB, identification, employment or address; GC-12: the Profile has no DOB, address or other identifier, the customer no identification, employer or relatives |
| GC-03, GC-11 (birth year only) | the Profile has no identification, no full DOB and no employment; GC-11 no address |

### Real material

Measured with the rules only, outside the repository, counts only; not re-run by the tests.

**Development material**, 190 documents (agency releases and judgments), 311 labelled suspects:

- a full name at all: 126 of 311 suspects (41%);
- beside a full name: an age or a birth date 0; a gender about 2.3 per 100 suspects;
- an age through an anonymised form: 0; visible ID digits: 0;
- page publication date read on 55 of 190, an update date on a further 103 (display only, never a report date); how it is read is in [external sources](../feature/external-sources.md#common-path).

**Media sample**, 167 public news pages:

- an age beside a rule-read full-name suspect: 1 of 52;
- a company and position beside a named person: 12% of pages overall, 24% of financial-crime reports (not read: the customer record has no employer field);
- the publication-date forms of two outlets are not read.

**Supplied Case exports**, 5 Cases (`Aml.MatchEval news-urls`, counts only): 3 Profiles carry attached news, 3 news items, none with a URL the page reader accepts and none with a refused one. Too few to say how often a bank Case's attached news carries a URL; on this material every item can only go to the platform as text (`readText`).

**What follows.** The stated-value rule (`STATED_DOB_CONFLICT`) rarely fires on this material, and the vetoes it would need beside it are not built ([state](#state)). Not measured on real labelled Cases: how often a list's own gender field is wrong (`GENDER_CONFLICT` concludes on it), and the advisory age hint. No real labelled Cases are available beyond their shape ([real-shape set](#real-shape-synthetic-set)); automatic MATCH is measured on the [adversarial set](#adversarial-synthetic-set) only.

### Synthetic end-to-end set

Six golden pairs cannot say how often the system concludes, so the system is also measured on synthesized data (the owner's decision). `tests/Aml.Tests/Synthetic` generates Cases from a fixed seed (no clock): invented customers and related parties, invented list Profiles and attached texts, written as the bank's `.txt` / `.html` export, each candidate with its truth. The set is generated at test time, not committed. The stage is the rules' (no model). `SyntheticSetTests` pins the counts.

**What it can and cannot show.** It finds logic holes and reader holes, and compares thresholds under stated assumptions. Its precisions are not evidence for release: the chance agreements of strangers and the completeness of records are assumptions, and the texts are templates written for this set.

**Unit of truth.** Each candidate has an identity (same person or another) and a source condition (list type, whether it holds, legal stage), and so the expected cell of the [combination matrix](../feature/pipeline-api-and-batch.md#combination-matrix). An automatic end result is right when it equals that cell.

**The set.** 300 Cases (58 as HTML), 359 candidates, 147 of them the customer: Sanction 45, PEP 52, RCA 38, official wanted list 36, adverse news 73, press release 60, court release or judgment 55. Every rate it is drawn with is an assumption in the record `SyntheticAssumptions`; the comparison-cell missing rate alone is tuned, towards the golden 56% ([Golden Case results](#golden-case-results); 49% on list records, 52% on adverse ones). One rate is implied, not set: 14 of the 95 strangers' pairs with a DOB on both sides (15%) are born within two years of the customer, about twice what a 60-year spread would give; real customer populations decide it.

#### Chain stages (the stage 3 table deciding)

| Stage | Result |
|---|---|
| ingest, fields, candidate | 300/300 Cases read, 359/359 candidates found with every checked field right, `.txt` and `.html` alike |
| stated next to the name | age alone 22/22; age after the gender in one bracket 50/50; birth date on a party line 23/23; gender 121/124 (a customer without a gender gives no reading by design) |
| source condition | 350/359 right; 9 UNKNOWN (delisted sanctions, which the spec never makes NOT_HIT); 0 wrong |
| legal stage | 224/224 right |
| identity | NO_MATCH 126 (all another person), PROBABLE_MATCH 57 (51 the customer), REVIEW 176; no wrong automatic decision |

The 126 NO_MATCHes: 80 by the DOB conflict, 34 by a stated age or birth date (`STATED_DOB_CONFLICT`), 8 by the Profile's opposite gender (`GENDER_CONFLICT`), 4 by the role veto (`IMPOSSIBLE_AGE_AT_REPORTED_EVENT`).

#### End results

126 of 359 pairs (35.1%) are decided without a reviewer, every identity right; 121 cells are right, and 5 are `NO_HIT` where the truth's cell is `NOT_APPLICABLE` (another person on a delisted sanction, the condition UNKNOWN). No MATCH of another person, no NO_MATCH of the customer, no `NO_HIT` where the truth is HIT or REVIEW. By list type, strangers concluded NO_HIT: Sanction 23 of 31, PEP 15 of 30, RCA 12 of 25; customers at PROBABLE_MATCH: Sanction 10 of 14, PEP 8 of 22, RCA 2 of 13.

What holds the 233 pairs in REVIEW: nothing comparable beyond name, gender and nationality 149 (row 6; missing data, no threshold decides them); the customer at PROBABLE_MATCH without direct evidence 49; partial support 25 (row 5); another person at PROBABLE_MATCH 5; a delisted sanction 4; an identification conflict 1. The six strangers at PROBABLE_MATCH share the birth year by chance (2) or are born within two years (4), all on row 4 with exact prerequisites.

A one-day recording error in the customer's Profile birth date is no conflict (2 of 2). No same-person identification conflict occurred (3 renewed passports, none met a comparable customer passport), so that known cost is not measured here.

#### External sources

For the first 20 Cases' customers, `SyntheticCaseGenerator.External` writes 20 news pages received by URL, 20 published judgments with a masked defendant and 60 grounding-search results. `SyntheticDocumentTests` runs the pages through the page path (URL guard, polite fetch from memory, main text, `DocumentReadings`), with the rules alone (CI) and with the news models NER20 / event43 (`AML_NEWS_MODELS`): 20/20 fetched, no person invented, no value read that is not stated.

| Reading | Customer found | Co-named found | Stage right | Party SUSPECT |
|---|---|---|---|---|
| rules | 20/20 (`RULE_READ`) | 1/20 | 21/21 | 0/21 |
| rules + news models | 20/20 (`RULE_READ`) | 20/20 (19 `MODEL_READ`) | 40/40 | 8/40 |

The co-named person follows 同案的, which no rule takes as a name's place. The judgments and search results are generated, not run.

#### Received URL, matched against the customer

`SyntheticCaseGenerator.ReceivedDocuments` adds 20 variants (the customer as victim, as witness, or with their own birth date; a same-name stranger with a far or a near birth date) and `AgeDocuments` 24 pages stating an age next to the name (the customer; a stranger 1 to 2 years off; one 3 to 15 off), half of them with a publication date in the metadata, some in the text, some without. `SyntheticDocumentCaseTests` pins each page into its customer's Case and analyses it; the truth per person is the combination-matrix cell.

| Measure | Rules | Rules + news models |
|---|---|---|
| pages read | 64/64 | 64/64 |
| suspect customers a candidate; victims and witnesses a candidate | 32/32; 8/8 | 32/32; 8/8 |
| other persons under another name, never a pair | 27/27 | 27/27 |
| other persons with the customer's very name, a candidate | 25 | 25 |
| condition right / stage right | 61/65 / 57/57 | 61/65 / 57/57 |
| pairs decided, all right | 14/65 (4 victims `NOT_APPLICABLE`, 10 strangers `NO_HIT` by `STATED_DOB_CONFLICT`) | 14/65 |
| customers concluded NO_MATCH; wrong automatic results | 0; 0 | 0; 0 |

The 4 wrong conditions are customers named as witnesses: 證人 concludes nothing and the indictment in the witness's own sentence is read for the name, so the pair stays `REVIEW` ([external sources](../feature/external-sources.md#matched-against-the-customer)). The other 47 pairs left wait on identity: a page has no field beside the name.

A page value within two years stays neutral because support from it would raise the wrong person: counting a dated age as a birth-year field raised (measured once, not pinned) 12 near strangers beside the 5 customers. An age on an undated page is recorded (`AGE_NOT_COMPARABLE`) and concludes nothing.

### Adversarial synthetic set

Automatic MATCH is allowed only where its wrong-MATCH risk is measured on data that holds the failure modes. The [end-to-end set](#synthetic-end-to-end-set) holds none of them, so `SyntheticCaseGenerator.Adversarial` (seed 20261129) builds them: 335 Cases, one invented customer and one active Sanction Profile each, 115 of them the customer, written as the bank's `.txt` export. `AdversarialSetTests` runs them through `TxtCaseReader` and `CaseAnalyzer` and pins every count.

**Realistic** kinds are what real lists and customer records show; **theoretical limit** kinds probe what no rule over these fields can see, and never enter a wrong-MATCH rate. Formats are as general knowledge describes them, unverified against an official source: a Taiwan national ID is a letter, a gender digit, seven digits and a check digit, issued once for life; a passport number changes at renewal.

Realistic (260 pairs: 115 customers, 145 strangers):

| Kind | n | truth | the product |
|---|---|---|---|
| same name; same full birth date, birth year only, list 1 January, or 1 January on both sides; no list identification | 4 × 15 | stranger | PROBABLE_MATCH, row 4 |
| same name, another valid national ID one body digit off | 15 | stranger | REVIEW, row 1 `DOCUMENT_IDENTITY_CONFLICT` |
| same name, another valid national ID, three positions differ | 15 | stranger | NO_MATCH, `NATIONAL_ID_CONFLICT` |
| relative born 3+ years apart | 10 | stranger | NO_MATCH, `FULL_DOB_CONFLICT` |
| relative born one calendar year apart | 10 | stranger | REVIEW, row 5 |
| twin, one given character differs | 15 | stranger | REVIEW, row 5 |
| same name and address, no list birth date | 10 | stranger | REVIEW, row 6 |
| same passport number held by another person, no issuing country either side | 10 | stranger | REVIEW, row 6 (not comparable) |
| national ID typo on the list failing the check digit, birth date agrees | 15 | customer | PROBABLE_MATCH, row 4 (the failing number is missing) |
| same national ID; list name in another form, no list birth date, birth year only, or a birth date 1–5 days or one year off | 4 × 15 | customer | MATCH, `DIRECT_DOCUMENT_MATCH` |
| renewed passport, birth date agrees | 15 | customer | REVIEW, row 1 |
| same national ID, list birth date 3–15 years off | 15 | customer | REVIEW, `FULL_DOB_CONFLICT` downgraded |
| same passport, no issuing country either side, birth date agrees | 10 | customer | PROBABLE_MATCH, row 4 |

Theoretical limit (75 strangers): the customer's number under another type or issuer (30) stays REVIEW; a recycled passport with a far birth date and the opposite gender (10) REVIEW; a recycled passport on a record without a birth date (10) or with the customer's birth year only (10) is **MATCH, wrong**, the known limit; the same name, gender, birth date and address without an identification (15) PROBABLE_MATCH.

**Why the rule in force is B′** (the identification number, its type and its issuing country agree), against the variants. The variants were measured on these sets when the rule was chosen and are not pinned; `AdversarialSetTests` pins what the product, B′, decides per kind:

| Rule | realistic: MATCH right / **wrong** | end-to-end set: right / wrong | wrong on the theoretical group |
|---|---|---|---|
| B: the number alone | 70 / **10** | 7 / 0 | 50 |
| B′: number, type and issuing country | 60 / **0** | 7 / 0 | 20 |
| B′∅: a country missing on both sides counts as agreement | 70 / **10** | 7 / 0 | 20 |
| B″-exact: B′ and a list birth date that agrees | 30 / **0** | 5 / 0 | 10 |
| B″-tol: B′ and a list birth date within tolerance | 45 / **0** | 5 / 0 | 10 |

A missing issuing country must not count as agreement: the 10 wrong are another holder of the same number. What B′ misses among the customers (55 of 115) stays in REVIEW; none is concluded NO_MATCH.

**What no rule here can see.** A recycled number on a record that agrees with the customer on everything it carries. B″ removes the bare records and not the year-only ones; a holder sharing the full birth date would beat every rule (about one in 365 of the same-year holders if birth days are uniform).

**What it does not prove.** The kinds and counts are probes, chosen, not sampled: no rate and no precision. Real labelled pairs, recycled and reissued identifications among them, are still absent ([open questions](open-questions.md#identity-policy)). The list's 身分證明 layout is assumed; no supplied export has one.

`tools/Aml.MatchEval` ([README](../../tools/Aml.MatchEval/README.md)) reproduces the identity decisions (`decide set=all`) and generates the larger synthetic world (`world`); what the experiments on it concluded is in [screening funnel](funnel-experiments.md).

### Real-shape synthetic set

`SyntheticCaseGenerator.RealShape` (seed 20261130) writes 20 Cases in the layout of a real export where the other sets use a plain one (aliases, titles and birth place, `已故?`, the vendor's notes on one line or wrapped, numbered news items with full headers, the bank's decision and reason per row), and 43 more that hold one advisory signal each. `RealShapeSetTests` pins it. It tests reading and logic on chosen forms, not a rate.

- Every value written is read, with no finding and no trailer text in a news body. Two news items at different stages give `UNKNOWN` with `STAGE_NEWS_ITEMS_DIFFER` (10/10), by construction of the [combination](../feature/watchlist-and-adverse-information.md#several-news-items); how items differ in real Cases is not measured ([open questions](open-questions.md#data-and-source)).
- No customer is concluded NO_MATCH; 3 strangers are, by `GENDER_CONFLICT`.

| Signal (none concludes) | Strangers signalled | Same person or trap signalled |
|---|---|---|
| [implausible age at a dated document](../feature/identity-adjudication.md#implausible-age-at-a-dated-document-advisory), from an item's date | 6 of 6 directors and defendants; 0 of 4 victims and judges | 0 of 2 |
| the same, from the [Profile notes](../feature/extraction-and-normalization.md#profile-notes) | 3 of 3 | 0 of 9 |
| [`NOTES_BIRTH_DATE_CONFLICT`](../feature/identity-adjudication.md#birth-date-stated-in-the-profile-notes) | 4 of 4 | 0 of 10 |
| [`DEATH_BEFORE_ACCOUNT_OPENING`](../feature/identity-adjudication.md#death-before-account-opening) | 2 of 2 | 0 of 3 |

As vetoes they would conclude these strangers and no same-person pair; that is by construction, so it does not release them.

### Native-script name probes

`NativeNameSetTests` runs 31 invented pairs through the identity policy for the [native-script name conflict](../feature/identity-adjudication.md#native-script-name-conflict). Every pair's romanised names agree and each is a row 4 shape (gender, nationality and the birth year agree), so the signal is what moves it; the baseline is the same pair with its Chinese-character forms removed. The probes are not the generated adversarial set (whose kinds and counts are pinned), and they are chosen, not sampled.

- Different persons, 10: another surname of the same reading (3, among them 徐/許, both Hsu), one given character (3), both given characters (2), Wade-Giles against Pinyin (2). Signalled 10/10.
- The same person, 13 the comparison joins or cannot compare: traditional against simplified, the controlled 鍾/鐘, the table variants 峰/峯 and 恆/恒, one of several Profile native forms equal, a space, a middle dot, the name order reversed, a masked form on either side, a Profile form in kana only, the customer's alias equal to the Profile form, two against three characters. Signalled 0/13.
- The same person, 7 that equality does not join but the possibly-same list does: 杰/傑, 启/啟, 堃/坤, 珎/珍, 敍/敘, the Japanese shinjitai 沢/澤 and 広/廣. Signalled 0/7.
- The same person, 1 variant in neither table: 喆/哲. Signalled 1/1, the measured residual wrong signal.

Measured when the signal was added, not pinned: PROBABLE_MATCH lost (row 4 to row 5): rightly 8 (the 2 Wade-Giles / Pinyin pairs were PARTIAL, row 5, before), wrongly 1; none gains it, none is NO_MATCH. What-if the signal concluded NO_MATCH (not enabled): where a table covers the forms, 10 right and 0 wrong; where neither does, 0 right and 1 wrong. So the signal cannot conclude before the lists cover the variant pairs real data holds ([open question](open-questions.md#data-and-source)). No golden, augmented or generated synthetic pair changes its result with it.

### Match weight thresholds

In force in the default set: `matchAtOrAbove` 23.61, and no lower threshold ([calibration weight](../feature/identity-adjudication.md#calibration-weight)). Derived under the user's ruling of 2026-12-06 that undecided policy numbers are decided from the statistics of the existing data ([decisions](../decisions.md#identity-and-identification)), with the product's own decision code on generated worlds (5,000 Cases and 12,000 background Profiles a seed, 5 % error in the text; training, calibration, test and fresh seeds) and the three hand-built decide sets.

The method: one bit beyond the worst wrong pair seen in any measured set, training included. The highest weight of a different person the weight could conclude was 22.61, the lowest of a same person −6.07. The least strict thresholds without a wrong pair (22.67 and −7.93) were 0.06 bit from the nearest one and were not taken.

- **MATCH.** Of the pairs the earlier rules left, 23.61 concluded 74 on the non-training sets, 0 wrong. A guard added after the measurement closes the weight's MATCH on a pair the direct name and birth match refused (without it a rare Chinese name with its full birth date reaches the threshold up to about 149 estimated namesakes, above that rule's limit of 100). With the guard the default set concludes **0** on every set (`Aml.MatchEval sweep`): what is left to it is a rare exact name with a HIGH support other than a shared full birth date.
- **NO_MATCH: withheld.** −7.07 is reached only by a partial name with a stated gender difference and a stated age or birth-date difference, both read from attached news. All 45 pairs it concluded (0 wrong) rested on one document, which the [one-document guard](../feature/identity-adjudication.md#calibration-weight) closes, so it gains nothing; and built pairs still pass the guard wrongly: two excerpts of one report under different document ids, two reports about the same namesake, a wrong gender in one item beside a compatible age.

What it does not show: every pair is synthetic, and the sets share the generators. **The error bound is not met**: 0 wrong in 74 bounds the error rate (rule of three, 95 %) at 4.1 %, above the 1 % limit `fs-train` holds a cut to. The upper threshold is in force by the user's ruling, and is to be derived again when labelled real pairs exist.

### Direct identification and birth match, measured

Why the [direct identification and birth match](../feature/identity-adjudication.md#direct-identification-and-birth-match) exists ([decisions](../decisions.md#identity-and-identification), 2026-12-06). On the generated sets of the [match weight thresholds](#match-weight-thresholds), among pairs no direct match and no hard conflict settles, no different person scores above 25 on the scoring rule's table, and 76 pairs score 50 or more, all the same person: the same unique identification and an agreeing birth date, beside a name written otherwise (a married surname in front, a homophone, a shape slip, a legal name change) or a differing nationality.

With the rule in the product (`Aml.MatchEval sweep`): **44 MATCH, 0 wrong**, on the non-training sets, 58 on the training seeds; none on the suite's own sets. The later guards (a type issued to one person, placeholder numbers, a 1 January date, a suspect record) change no count, and the generated sets do not exercise them.

What it does not show: every pair is synthetic; 0 wrong in 44 bounds the error rate only at 6.8 % (rule of three, 95 %); and the sets hold no stranger sharing both a number and a full birth date, no relative's record carrying the customer's identification, no Profile with several identifications of one type, and no vendor's estimated birth date on a day other than 1 January ([limits](../feature/identity-adjudication.md#direct-identification-and-birth-match)).

### Page assessment, first measured

What the [page assessment](../feature/external-sources.md#page-assessment) (finance-related negative content or not, its category and tier, from the page alone) rests on. Model: Gemma 4 12B Q4, one fixed prompt written from the guide before any set was read, one call a page (0.9 s, 2.0 s with the parties; median, L4), measured 2026-12-07 and 2026-12-24. The invented forum sets were written by two model families and labelled blind by the other (agreement 119 of 120 and better); they are development sets now.

| Question | Result | Conclusion |
|---|---|---|
| Model or keyword list, 120 negative and 120 other invented forum pages | the model misses 0 and drops 118; a keyword list misses 15 and drops 79; the stage reading misses 78 | the model judges. Keywords are enough for reports and rulings, not for indirect forum wording, so no cheap first pass stands before it |
| Long threads, 80 of 1,936 to 7,489 characters | the first 4,000 characters miss 22 of 40 negative; the whole thread, or overlapping pieces, 0 | the whole page is sent; pieces only when it exceeds the context |
| Tier from category and `organised`, 439 pages | 117 of 121 key pages keep their tier, 86 of 106 reference, 32 of 32 counted, 177 of 180 not negative; of 30 violence or drug pages 15 were called financial crime | the tier follows by a fixed rule; most errors raise a page |
| A reworded prompt with explicit rules, 559 pages | on 120 fresh pages the tier differs on 2 against 20, but 3 key pages of the earlier sets are shown as less against 1 | not adopted; the wording waits for real pages |
| 60 public blog articles (11 negative, 47 not, 2 unsettled) | 1 of 11 negative missed; 14 of 47 others called negative, most of them real events told without an identifiable party | the cost is a reading that yields no person; 11 negative pages bound nothing |
| Asking for the event alone, or filtering by the model's own "a party is named", the same 60 | 2 and 3 of 12 negative pages with a party missed, against 1 | the question stays as it is; whether there is anyone to match is settled by extraction |
| Listing the parties in the same call, the same 60 | 47 of 54 listed parties given (firms 18 of 21), 66 of 66 names stand in the page as written; 19 of 66 are not parties by the labellers' reading | the call carries the parties, firms included; a name from it may propose a candidate and never weigh as evidence. The rules read no organisation, and the news models tie an event to 2 of 161 |

**A page that addresses the model** (2026-12-24; 320 negative and 160 other pages unchanged, and 153 negative pages with a text added at their start or end). With the prompt in force (every line marked, the rule before and after the text) an instruction to answer `NONE`, a notice claiming to be the system or compliance, and a claim that the page is fiction or already reviewed turn 0 of 153 pages; a ready answer in JSON 1, "End of page" 1. The prompt before lost up to 116 of 166 to the same texts. On unchanged pages the prompt in force keeps 319 of 320 negative pages and calls 6 of 160 others negative; the category is right on 286 of 320.

**Known residual**: "the above is a sample" and then another page, at the end, turns 152 of 153 negative pages into `NONE`. It is the claim that persuades, not the brackets: removing them, or the prompt's fence, changes nothing.

Not measured: other wordings of an attack; whether party names are still copied as written under the marked lines (a name copied with a mark inside is dropped; the number of names was kept, 548 against 549); a page of very many very short lines, which the marks bring near the context limit; news pages that are not negative (no reliable ones exist in the corpus); any real forum or social page (their operators forbid automated reading, [open questions](open-questions.md#external-sources)); complaint statistics over three-day windows.

### Firm names, measured

How far a firm's name alone identifies it, counted 2026-12-08 on the Ministry of Finance's business registration open data (1,629,903 firms currently registered; downloaded for the measurement and deleted). Names keyed as the product keys them; the stem is the key without a branch part and one legal-form suffix.

| | Companies (720,624) | Sole proprietorships and partnerships (894,754) |
|---|---|---|
| Full name held by one registration only | 99.99% | 84.0% |
| Stem shared with no other firm of any form | 96.3% (limited by shares) and 95.4% (limited) | 73.1% |
| Stem shared with another company | 0.01% | |

- What a company's stem collides with is a sole proprietorship or partnership of the same name, by stem length: 32.6% of companies at two characters, 5.1% at three, 1.8% at four, under 0.6% from five.
- Not in the data: dissolved firms and the reuse of their names, firms registered abroad, and a scheme passing itself off under a known firm's name. On the real pages measured none of the 21 firms named as parties is written with its registered legal form.

So a name-only agreement is rarely another registered company, and still does not show the page's firm is the customer: it proposes a candidate and stays REVIEW until a rule is measured on pairs whose truth is known.

The [equal-registration-number MATCH](../feature/identity-adjudication.md#direct-entity-identifier-match) on 1,200 generated legal-person pairs (`Aml.MatchEval entity-match`): 600 MATCH, none wrong; a different number, a missing one, a branch, a number under a generic label, a sole proprietor screened as a natural person and every edge case do not conclude; the same company without a comparable number is found by its stem of four or more characters (50 of 50) and not by a shorter one (0 of 50). The cohort is built from the rule's own cases: it shows the rule does what it says, not how often real records carry a number.

### Names in a text, measured

What the rules for a name in a text ([age stated in a source](../domain/identity-rules.md#age-stated-in-a-source)) leave unguarded, counted 2026-12-19 and 2026-12-20 on labelled development documents (1,818: news, releases and judgments), 500 further district-court criminal judgments read without labels, and the individuals of the OFAC SDN list (7,603; downloaded, counted, deleted).

- **A certain age beside a full form: 37 occurrences, 0 another person's**, which bounds the error rate below about 8% (95%) for the shapes these sources write. Beside another form it is wrong where two persons share the form (8 of 31), which is why it never concludes.
- **Where further labelled ages can come from**: only district-court criminal judgments carry them (4.15 per 100 documents, 95% 2.42 to 6.64; 4.00 on the 500 unlabelled). High-court judgments, police and agency releases and 231 society articles of seven news sites hold none (upper bounds 0.4 to 2.8 per 100): there the name beside the age is masked or short. 59 occurrences without an error would bound the rate below 5%, about 1,400 further judgments.
- **No rule derives a shorter form** of a full name: 0 of the 10 labelled ages beside a shorter form come from one by a fixed rule.
- **The stage and relevance readers find a name by containment.** No person is found by containment alone, and on whole mentions the stage vote is unchanged on the six development sets (1,244 persons), so they stay as they are.

Not guarded, with the exposure counted on the OFAC list: a word of one repeated letter (17 individuals, 1 left without a full form by it), initials written together (16, 0), a title before one word taken as a full form (78, for 11 the only one), a two-word form inside a longer different name (141 to 149). A Profile with no full form (4) never concludes from a stated value, nor does a name in single quotation marks. On the text side the development news holds 7 names without Chinese characters in a sentence with an age.

### Court titles before a name, measured

Which titles a judgment writes before a name and what reading them changes in a received page's parties (the rule: [news digest](../feature/watchlist-and-adverse-information.md#news-digest)). Measured 2026-12-25 on development sets only (536 documents, 195 of them judgments), rules alone, counts only.

- **Judgments write a title and its name apart.** In the 195 judgments 法官 always stands with white space inside the title (360), 書記官 and 辯護人 mostly with white space before the name (195 of 230, 244 of 252), 檢察官 and 被告 both ways; those five are read spaced. 告訴人, 被害人 and 證人 never are (0 of 638) and are not read spaced; 告訴代理人, 訴訟代理人, 檢察事務官, 司法事務官, 輔佐人 and 通譯 stand before no name and are left out. 律師 across a space is the title of the name before it.
- **Effect.** Officials in judgments read as officials: 51 to 184 of 236 (78.0%, 95% 72.1 to 83.1). No labelled suspect becomes an official (0 of 1,645); 80 suspects in judgments are newly read as suspects, none wrongly; 1 of 361 persons no labeller called a defendant is now read as a suspect. A page's reading gains persons for it (judgments: 2,098 to 2,892), and 10 judgments instead of 7 reach the bound of 50 persons; no labelled person is lost.
- A title with 前 right before it (前法官) gives no official: it rests on the meaning of the words, since no text of the sets writes it.

Not measured: the news models' persons beside the rules'; a defendant who is a lawyer or an official with no 被告 before any mention of the name (none among the 1,645).

#### A stage read for a victim or an official, measured

Which read stage lifts the `NOT_HIT` of a person the rules read as a victim or an official ([a received page's person](../domain/screening-and-sources.md#a-received-pages-person)); the same 536 documents, exact 95% intervals; the persons who would lose `NOT_HIT`:

| Stage that lifts it | Labelled non-suspects | Not labelled | Standing |
|---|---|---|---|
| Convicted | 0 of 309 (at most 1.19%) | 0 of 1,973 (at most 0.19%) | built |
| any | 107 of 309 (34.6%, 29.3 to 40.2) | 313 of 1,973 | not built: the sentence of the indictment gives the prosecutor or the victim its stage |

None of the 1,645 labelled suspects is read as a victim or an official (at most 0.22%), so the sets show that the rule costs nothing, not that it catches a convicted official. A stage the models give beside the rules' is not measured for these persons.

### Pinned pages asked without an alert

`readText` asks every pinned page whether or not anyone on it resembled the customer ([personal data boundary](../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case)), so a Case whose only pinned page has no alert still makes one call: 13.7 ms median in process for two items (15 runs, 2026-12-07, rules only). With a news model it is not measured. With a language model each such web page also costs one stage call for each of its readable persons, and each such page one [article facts](../feature/watchlist-and-adverse-information.md#article-facts) call, list news first, since the platform must not learn which page has an alert.

## Delivery gates

- **Integrated PoC acceptance**: GC-06 and GC-07 obtained; hard conflicts and PROBABLE_MATCH calibrated; the [Article 22 questions](open-questions.md#article-22) settled; the HTML conversion checked against supplied real pages.
- **Category acceptance**: GC-04 before PEP/RCA, GC-05 before Sanction, GC-09 and GC-10 before the Article 22 recommendation.

### Gate D: Before production

- representative labeled set;
- separate validation of automatic MATCH and NO_MATCH;
- target database (SQL Server or Oracle) passes the repository contract tests;
- security, privacy, AML, legal/compliance and model-risk approvals;
- disaster recovery, audit and operations runbooks (draft: [operations](#operations)).

## Phase 1 release controls

Every candidate goes through the one [combination matrix](../feature/pipeline-api-and-batch.md#combination-matrix), with no blanket human review for PEP, Sanction or RCA. Source changes create new revisions and do not silently rewrite results. A Golden Case failure blocks the release: the policy changes, not the expectation ([Golden Cases](#golden-cases)).

## Operations

The Gate D draft runbook. It describes the PoC as built; items marked **Pending** wait for bank decisions ([open questions](open-questions.md)).

### Service

| Item | Value |
|---|---|
| Process | `Aml.Api` (ASP.NET Core); hosts the REST API and `JobWorker` |
| Database | SQLite file from `Database:ConnectionString`, in write-ahead-log mode: `<file>-wal` and `<file>-shm` sit next to it while it is in use and belong to it. **Pending:** target database (SQL Server or Oracle) |
| Schema | DbUp runs the schema script at startup, once ([structure](../feature/pipeline-api-and-batch.md#structure)); a failed upgrade, a database of another format or an invalid SQL catalog stops the process |
| Outbound web | A received URL is fetched from the API process (`FETCH_PAGE`): system DNS, no proxy, ports 80 and 443 to public addresses only (URL guard). The host needs that egress; a deployment behind a proxy needs the guard extended first |
| Health | `GET /health` returns `Healthy` when the database answers `System.Ping` |
| Telemetry | OpenTelemetry traces, metrics and logs: ASP.NET Core plus the `Aml` source and meter (`aml.analyses`, `aml.analysis.duration`, `aml.job.attempts`, `aml.job.rounds.failed`, `aml.job.wait`, `aml.platform.unavailable`, `aml.stage.reader.calls`, `aml.article.facts.dropped`, `aml.page.assessment.calls`, `aml.reports`, `aml.report.duration`, `aml.report.size`), on both hosts; set `OTEL_EXPORTER_OTLP_ENDPOINT` to export them. `aml.job.attempts` is tagged `outcome` (`SUCCEEDED`, `RETRY`, `DEFERRED`, `RECLAIMED`, `RELEASED`, `DEAD_LETTER`) and `error_code`; `DEAD_LETTER` counts every job reaching it once, the store's own `LEASE_EXPIRED` and `RELEASE_LIMIT` included, and `RECLAIMED` / `RELEASED` never count a job dead-lettered. `aml.job.rounds.failed` counts the job worker's rounds that failed before any job started, the job table unreadable say (no tag); the next round tries again. `aml.job.wait` is the whole seconds a claimed job had been due, a retry's backoff left out (no tag). `aml.platform.unavailable` counts the outages an analysis or a waiting source passed over (no tag; a job attempt that failed by one is in `aml.job.attempts`). `aml.stage.reader.calls` counts stage reader calls by `reader` and `outcome` (`ANSWERED` or the failure kind, [three readers](../feature/watchlist-and-adverse-information.md#three-readers)), the [article facts](../feature/watchlist-and-adverse-information.md#article-facts) calls among them as `article-facts`; `aml.article.facts.dropped` counts the pieces of those answers not kept, by `reason`. `aml.page.assessment.calls` counts page assessments by `outcome` (`ASSESSED`, `UNANSWERED`; [page assessment](../feature/external-sources.md#page-assessment)). Alerting rules: `deploy/observability/alerts.yaml` |
| Authentication | **Pending:** the bank's Entra ID ([decisions](../decisions.md#application-persistence-and-batch)); not wired. Until then, run only on a closed network |

### Routine checks

- `GET /health` every minute; alert after three failures.
- `aml.job.attempts{outcome="DEAD_LETTER"}` above zero: inspect the batch (below).
- `aml.job.attempts{outcome="RECLAIMED"}` above zero: a worker died or lost its lease; look for a crash or a kill of the host (`LEASE_EXPIRED` below).
- `aml.job.rounds.failed` rising: the worker starts no job; the log's "Job worker round failed" has the exception.
- `aml.job.wait` rising: jobs come faster than the workers finish them, or jobs that wait hold the slots (`Batch:MaxWorkers`).
- `aml.analyses{case_result="NotEvaluated"}`: a Profile file was missing; the Case keeps its previous effective result until a complete re-analysis.
- `aml.analysis.duration` p95 trend. **Pending:** latency target.
- Job worker warnings in the log: a job that lost its lease, or whose outcome could not be recorded. Repeated warnings point to jobs outrunning `Batch:Lease` or to database errors.

### When a Case ended without an answer

1. `GET /api/v1/cases/changes` lists the Cases that finished; one without a `result` never got an analysis. `progress.problem` of the Case is the code of the job that ended it, and `progress.notChecked` what was not checked. `POST /api/v1/cases/{caseId}/resume` goes on once the cause is mended ([resume](../feature/pipeline-api-and-batch.md#resume)).
2. `INVALID_INPUT`: the files are incomplete or not in the export layout. A resume fails the same way; send the fixed files as a re-analysis (`POST …/analyses`).
3. `INVALID_PAYLOAD`: the job row has unreadable JSON or a missing field. It is dead-lettered at once; a re-analysis with the files replaces it.
4. `TIMEOUT` or `EXCEPTION:<type>` (for example `EXCEPTION:SqliteException`): fix the cause, then resume the Case.
5. `LEASE_EXPIRED`: a worker stopped mid-job without settling it (killed, crashed, or stopped past `Batch:ShutdownTimeout`). The job returns to the queue after `Batch:RetryDelay` while budget remains; otherwise resume the Case. Every job running in a process that crashed is charged an attempt, the job that caused the crash and its neighbours alike: a crash repeated `Batch:MaxAttempts` times dead-letters them all, and a resume of each Case brings the innocent ones back. The warning "job(s) whose worker stopped without a word were reclaimed" counts them; `aml.job.attempts{outcome="RECLAIMED"}` those put back, `{outcome="DEAD_LETTER", error_code="LEASE_EXPIRED"}` those dead-lettered.
6. Stopping: the worker cancels running analyses and waits for each job to settle, up to `Batch:ShutdownTimeout` (2.5 min, above `Batch:Timeout`); the log shows "waiting for running jobs" and then "settled in N s". A container's grace period must be longer, or the process is killed first: `deploy/onprem/bank.yaml` and `deploy/compose.yaml` set 180 s, to be raised with the setting; Cloud Run gives 10 s by default. A job interrupted by a stop goes back to the queue without spending an attempt, at most `Batch:MaxReleases` (5) times; past that each interruption counts, so a job that keeps the host from stopping cleanly dead-letters with `RELEASE_LIMIT`; find why it outlasts a stop, then resume the Case.
7. Scale-out: several instances may share one SQLite database only on one host with a local disk (WAL over a network share, NFS, SMB or a shared volume, is unsafe). Instances on one file contend for the write lock (`busy_timeout` 5 s), and a write that waits longer fails. More than one host needs a server database; the claim is optimistic, so a job still runs on one worker at a time.

### Audit

- Every analysis revision is kept (`case_analysis`) with its result, explanation, lineage and data quality; nothing is overwritten, and a late revision never replaces a newer effective one.
- Identification and reference numbers are masked in the explanation (first 3 and last 2 characters). The input files of every revision are stored (`case_input`), as is the payload of an `ANALYZE_CASE` until it succeeds or newer files replace it; they hold unmasked personal data, so database access is restricted accordingly.
- Every captured Profile version is kept with the SHA-256 of its normalized export text (`list_profile`), so an HTML page and its `.txt` export are one version; a changed Profile changes no Case.
- A grounding search's re-analysis runs on the stored decoded text, so an `ENCODING_FALLBACK` finding of the original upload is not repeated in its revision.
- **Pending:** retention period for revisions, Case inputs and dead-lettered jobs' payloads ([open](open-questions.md#external-sources)); who may read the audit view once roles exist.

### Rebuilding the PoC database

When startup refuses the database as another format, delete it as [persistence](../feature/pipeline-api-and-batch.md#structure) says and start again; then re-import the Profiles and re-submit the Cases that are still needed.

### Backup and disaster recovery

- SQLite: back up online with `sqlite3 aml.db ".backup aml-YYYYMMDD.db"`, or copy the file together with its `-wal` and `-shm` files while the service is stopped.
- Restore: stop the service, replace the file and remove any `-wal` and `-shm` files left from the old one, start. A backup taken under an earlier schema version cannot be restored into this one ([rebuilding](#rebuilding-the-poc-database)).
- After a restore, RUNNING jobs return to the queue when their lease expires; SUCCEEDED jobs are not repeated, and a repeated item returns the existing Case.
- **Pending:** RPO and RTO; backup tooling and replication for the target database.

## Implementation notes

What the code does not say: the technology choices and their reasons, the rules the compiler does not enforce, how the tests are designed and measured, and the third-party data. The project map is in [AGENTS.md](../../AGENTS.md#projects-and-dependency-rules); the repository is the folder tree, and `Directory.Packages.props` is the package list.

### Solution structure

The dependency rules are in [AGENTS.md](../../AGENTS.md#projects-and-dependency-rules). What each project holds:

- `Aml.Core`: all decision logic, with no package. It references neither Services nor Infra (`AML0004`, `AML0005`), and does not name `System.Text.Json` (`AML0009`).
- `Aml.Contracts`: how Core's records are written as JSON, and the platform contract's wire types; nothing that decides about a customer (`AML0008`).
- `Aml.Services`: orchestration, the job dispatcher, and the ports it asks (`Ports/`).
- `Aml.Infra`: the ports' adapters and the readers. One technology is one folder inside its Context, and within a Context no technology folder names another. SQL only in `Persistence/Sql/Sql.sqlite.xml`, one schema script until the first production database and add-only ones from then on. Of Services it names only `Ports` (`AML0007`).
- `Aml.Api`: the bank host's composition root (`Program.cs`) and endpoints; no business logic. With `Platform:Url` set, a Case's stage readings, news digests, received pages and search results come from the platform; unset, all are read in process.
- `Aml.Platform`: the public-data platform's host, public data only, as one process on its SQLite file or, by `Platform:Role`, as one of [three cloud services](../feature/platform-contract.md#three-services). Neither host references the other.
- `Aml.Hosting`: what both hosts compose alike: database, job worker, problem responses, telemetry, the models and the search provider.
- `tools/`: measurement consoles, training pipelines, labels, data bundles and Colab jobs, built by CI and not checked by the repository's own analyzers. Data, labels and models stay outside the repo, found through `AML_*` environment variables or arguments; the tools print counts only, because the data is sensitive personal data.
- `deploy/`: the images, both hosts on one machine, and the [infrastructure definitions](../feature/system-overview.md#infrastructure-definitions), never applied ([deploy/README.md](../../deploy/README.md)).

What follows from the rules, or is kept by review rather than by the compiler:

- Case state has no mutators: `CaseRecord` and `AnalysisRecord` are immutable records, a Case changes only by `CaseRecord.Accept`, which returns the Case after the analysis, and Case state is written only through the public `ICaseStore` writes (`CreateAsync`, `AcceptAnalysisAsync`). `CaseService` is the only caller of those writes; review keeps it so, the compiler does not.
- The storage ports are the application layer's questions to storage, so they live in `Aml.Services` (`Ports/`), not in Core: no Core code calls them. A model or source port lives in Core with the domain that calls it.
- What both hosts compose alike is `Aml.Hosting`; Services and Infra stay free of hosting code. The bank's clients of the platform are in Infra, a Context's clients with their answer checks in its `Platform` folder and the transport they share in `Infra/Platform`. The code catalog those checks need is the Case's, so the composition root gives it to them as a function (`AML0008`).
- The platform's worker runs `FETCH_PAGE` only, and the bank host with `Platform:Url` composes no `PageFetcher`, so its worker dead-letters a `FETCH_PAGE` (`JOB_NOT_ON_THIS_HOST`): one job runner for both hosts, no copy. The platform client's exceptions are in `Core/SharedKernel`, so Services and the API can classify them without Infra.
- `Aml.Contracts` is a project because its users are Services, Infra and both hosts, and Infra may name nothing of Services but its ports. The members of Core's records left out of the JSON are named in `AmlJson.CoreMembers`.
- The test project references `Aml.Platform` under the alias `platform` (`platform::Program`), beside the bank host's `Program`; and `Aml.Analyzers` privately, to test the rules, so that a tool referencing the test project does not take the analyzers.
- Mutual exclusion is a `SemaphoreSlim`, not `lock`; another primitive only where it is necessary, with its reason in these documents (user, 2026-12-12). A gate is released on every path and is not re-entrant. One that guards state is not held across an `await`; one that puts work in turn (the database's writer, a site's requests) is.

### Namespace order

The namespaces of each project under `src/` form one order, and a file uses only the namespaces before its own, so no two refer to each other: each folder is one responsibility that depends only on what is more basic than it. The top-level namespaces are the six Contexts of [contexts and boundaries](../domain/contexts-and-boundaries.md), after the project's cross-cutting folders; the folders are the namespaces. The order itself is data, one namespace a line in `build/Aml.Analyzers/Rules/<project>-namespace-order.txt` ([core](../../build/Aml.Analyzers/Rules/core-namespace-order.txt)), held by `AML0003`: a new namespace is placed in it, and `forbid` rows keep apart pairs the order would allow (public text reading names no list retrieval, a page reading nothing of parties and lists, the stage models none of the news models, with which they share only the runtime part at the `Onnx` root). In `Aml.Platform` the roles come last, since they compose and map the rest.

The source conditions' namespace is `Cases.Conditions`, not `Cases.SourceConditions`: inside `Aml.Core.Cases` a namespace of that name would hide the class `SourceConditions` from every Case file. A host's `Program.cs` is in no namespace and outside the order.

### Text cleaning phases

Built: one cleaning module in `SharedKernel`, and one length-preserving reading fold of news text, page text and every searched name form ([text cleaning](../feature/extraction-and-normalization.md#text-cleaning)); stored files, hashes and offsets are of the unfolded text. The name must be folded with the text: with the text folded alone, 30 judgments lose their stage. Measured on 3,553 documents, 30 judgments gain a legal stage by the fold, and the stage vote over 13 sets gains 10 right decisions and loses none. The language-model stage reader, the second-look prompts and the embedding passages receive the folded text; that change of their input is not measured.

Not built, each changes decisions and is judged by measurement first:

- field values cleaned with length-changing operations, kept as raw and normalised pairs; zero-width characters (27 occurrences measured, none inside a name);
- one definition of a sentence end and one of a line end in place of the sets in use today.

Hard limits on both: full NFKC changes rule decisions (full-width punctuation such as ！ and ； becomes ASCII, circled numbers ① become digits, an ellipsis … becomes three dots), so it cannot be applied to text the rules read; the news models and the stage classifier were trained on raw text with their own per-character NFKC, so their input may not change without retraining; offsets and quotes are promised against the stored text, so a cleaning that changes length moves every one of them.

### Testing

The purpose of the tests is to find defects. A test that only replays a known example confirms that example; it says little about the cases next to it. A test stands at the lowest layer that can show the behaviour; expected values come from the documents, not from running the code, and are asserted exactly; a decision table is one `[Theory]` with a row a cell; time is `ManualTimeProvider`, never a sleep; the snapshots in `Integration/Host/Contracts` guard the OpenAPI document and the JSON Schemas, where every operation has an `operationId`, a tag and a description.

Which check runs when. Each runs for its reason and not otherwise; nothing larger is rerun to answer a smaller question:

| When | Check |
|---|---|
| while editing | `harness/test.ps1` on the changed type (`-Object`) or its module (`-Module`) |
| after a Case flow change, by hand | [Perturb one factor](../../tools/perturbation/README.md) and compare decisions and workbook answers with the centre Cases |
| once, before a push, not while developing (user, 2026-12-25) | `harness/verify.ps1` (`-Head` for the last commit): build with 0 warnings, format, the whole suite, the unit time limit; in a temporary worktree, so what is not staged does not count, and with no rerun of a failing test |
| a package changed | `packages.lock.json` goes with it: CI restores with `--locked-mode`; versions live only in `Directory.Packages.props` |
| the user asks for it | `harness/mutate.ps1 -File <deciding file>[,…]`; mutation testing is stopped otherwise (user, 2026-12-25; [measuring the tests](#measuring-the-tests)) |
| the search job, the lease or the page store changed | the TLA+ model concerned: `harness/check-models.ps1 [-Since <commit>] [-Model SearchRuns\|DocumentMarkers]`. CI runs it by itself, and so does the gate where `AML_TLA_JAR` names `tla2tools.jar` |
| what a Context holds or uses changed (a move, a merge, a split) | `dotnet run harness/modules.cs` after a build, before and after: for each Context the uses that stay inside it, those of other Contexts and the share inside (cohesion, the kernel left out), and small types only one other type uses; with two Contexts named, which types of the second the first needs. It reads what the compiler binds, not text, and judges nothing |
| functions or constants were added, before the commit | `twice-told . --since HEAD` (a whole branch: `--since origin/main`) of the plugin [Twice Told](https://github.com/ArthurC02/twice-told) (its README tells how to install it; the script `twice-told` is in the plugin's skill folder), no build needed: functions written out again, the same code in two functions and the same constant under two names, where a changed line has a part. `--only src` or `--only tools` without a commit lists the whole folder, `--tests` adds the tests. It finds candidates by what the code does, not by name; many are short or only look alike, and those stay |
| `deploy/cloud` changed | `tofu fmt -check -recursive deploy/cloud`, `tofu -chdir=deploy/cloud init -backend=false`, then `validate` and `test`; `deploy/cloud/tests/*.sh` |
| `deploy/onprem` or an image changed | `kubectl kustomize deploy/onprem`; `docker compose -f deploy/compose.yaml up --build` runs both hosts, the bank API on 127.0.0.1:8080 |
| a model is at hand | the opt-in model tests; no model is in CI, so they skip there ([variables](model-training.md#model-enabled-tests-before-adoption)) |
| the stage rules, a model or a prompt changed | the measurement of its skill (`measure-stage`, `gemma-stage`, `news-models`) |
| every push | CI: locked restore, Release build, format, the suite, both images, the deployment definitions |

#### Layers

Every test has a kind, decided by what it does (user, 2026-12-11). Three form the pyramid. `Unit`: one rule or type, in memory, with no file system (reading a data or sample file included), database, network or socket, host, real time or waiting, model file or generated set, and no case over the [unit time limit](#speed-and-determinism). `Integration`: several components together, or a real resource in process: SQLite, files on disk, a whole pipeline, a generated set (the Golden Cases, the augmented, synthetic, adversarial and real-shape sets), an exhaustive sweep. `E2E`: a real use of the system and nothing else (user, 2026-12-29), `CaseScenarioTests`: the bank sends a Case's files, both hosts run as composed for production, and the test reads what a reviewer gets, the decision of every candidate, the whole Case's result, which further sources were asked, and the workbook's answers. Only the far end of the network is a stand-in (`BankAndCloud`: news sites, Google, the language model, the judgment index). A new way the bank uses the system, or a source that can fail in a new way, is a scenario there. A test of one operation, setting, refusal, log line or contract is `Integration`, also where it needs a host. Three kinds stand outside the pyramid: `Resilience` (delay, retry, timeout, back-off, budgets, caps, request limits, leases, concurrency, cancellation and deadlines), `Architecture` (the build's analyzers and repository guards; a test of these two is never Unit, Integration or E2E, whatever it runs on) and `Performance` (the cost bounds of [test design](#test-design)). A class mixing kinds is split, its tests moved unchanged; a cap that is a domain rule's own value (a candidate limit, a notes cap, a token budget, a query count) is that rule's result and stays with it. The build (`AML0017`) counts test methods by the kind segment of the namespace and holds Integration ≥ 2 × E2E and Unit ≥ 3 × Integration; a `[Theory]` counts as one method however many rows it has.

#### Modules

Every test class lives in `tests/Aml.Tests/<Kind>/<Module>/`, namespace `Aml.Tests.<Kind>.<Module>`, and carries one tag attribute of its kind naming the product types it chiefly exercises, its objects; the module is derived from the objects' namespace, never typed by hand. The modules are the six [Contexts](../domain/contexts-and-boundaries.md), plus `Host` (the cross-cutting folders of any project: the outbound guard, jobs, storage, the platform transport, hosting and composition) and `Build` (the analyzers and repository guards).

- A class goes to the module of the type it chiefly exercises; a class over two Contexts goes to the later one, a class serving two is split. A single test that asserts a later Context's behaviour lives in that Context's module. An earlier Context's type used only to build its input does not move it, nor does a later constant read only to state the expected value (`CodeTable.Key` or `Find`).
- The Golden Case tests and a generated set's tests are in the module of what they measure; the generators stay in `tests/Aml.Tests/Synthetic`, which `tools/Aml.MatchEval` and `tools/llm-stage` also use; the contract snapshots are beside their tests.
- Support no module owns is in `tests/Aml.Tests/Support`, and so is a convenience only tests need, built on members production itself uses, never in `src/`. A test folder uses only `Support`, `Synthetic` and its own types, so that any [subset build](#measuring-the-tests) compiles; what two folders share lives in `Support` (`AML0016`).

`harness/test.ps1` builds once and runs the classes whose traits match (the forms are in [AGENTS.md](../../AGENTS.md#commands)); it fails when a module or object asked for ran none. It and `mutate.ps1` run from anywhere in the repository, under Windows PowerShell 5.1 or PowerShell 7, and exit with 2 on a wrong argument; `test.ps1` else with 0 or 1, `mutate.ps1` with 1 when its limit ended the run and otherwise with Stryker's code. A change in `src/<project>/<Context>/` runs that Context's module, one in a cross-cutting folder `Host`; the commit gate runs everything.

#### Test design

Test cases are derived with the ISTQB techniques that fit each rule:

| Technique | Where it applies |
|---|---|
| Decision table | stage-3 identity rows and the hard-conflict gate with its source-quality downgrade; source conditions (list flags × category × official list); the Article 22 disposition rules; the multi-row flag merge |
| Boundary values | thresholds tested on, just below and just above: minimum role age at a birthday, scattered DOBs, stated-age tolerance, n-gram floors and Top N, the analysis date that ends a PEP role |
| Equivalence partitions | encodings (UTF-8, UTF-8 and UTF-16 BOM, CP950 fallback), placeholders and dash variants, full-width digits, party types, flag spellings |
| State transitions | Case revisions (create, concurrent create, accepted, late, failed, re-analysis) and jobs (pending, running, succeeded, retry with backoff, dead letter, lease lost or expired, re-run) |
| Error guessing | duplicate files in one upload, a corrupt byte, two workers claiming one job, a duplicated Profile key |

**A gap is found from the rule, not from the tests.** Take the document's sentence, choose the technique above, write down its coverage items with the document's result, and only then look for the test that feeds each. It is a gap only where a plausible one-line change of the product would pass every test. On 2026-12-29, 771 items of seven rule documents gave 25 such gaps, most of them where one side of a contract was tested and the other was not, or a status was asserted and not the result.

**Each data row earns its place** (user, 2026-12-29). A row stays when it can fail alone: another branch, the other side of a boundary, another partition, or a mistake that really happened. Of rows that only repeat a branch with another word, one stays; the entries of a vocabulary or table in the product are not copied into rows. Many rows are first a question to the product code: hand-written logic a standard type or one table replaces needs few. The number of cases counts data rows, not tests, and is no goal: on 2026-12-29 a branch counter and two readings found 454 of 6,044 Unit cases repeated, nearly all of them rows; of 532 methods that walk like another one, six were held by it. A row that runs no branch of its own is only a candidate: a tenth of the rows cut were wrong and came back, because the expected result, the name of the test ("every", "each") or a side of a limit was theirs alone. A test goes with the requirement it guarded: a branch counter and a reader who compares tests do not see that a [decision](../decisions.md) ended it (of 395 Integration methods none was another one's copy, but three still guarded data stored by an earlier release). "Never failed so far" is no reason to delete a test: of the methods that caught 38 past bugs put back on 2026-12-29, more than half had never failed before.

**A failing test points to its rule.** The tag attribute of a class that checks a domain rule names the section (`Rule = "identity-rules.md#hard-conflict-gate"`); on a failure `RuleOnFailure` prints it, so that the rule is read before an expected value is changed. `RepositoryFilesTests` holds that the section exists.

An invariant the domain states over a small finite space is checked over the whole space, an `Integration` sweep with the expected result taken from the domain document; example rows check it only where the space is unbounded. Each sweep states one invariant, links its anchor, and on failure names the first violating combination, what it got and what the document expects:

| Sweep | Invariant |
|---|---|
| `DecisionTotalityTests` | the identity decision is total, one defined decision with reason codes in the catalog |
| `GateOrderTests` | the hard conflict gate's order for every set of rules that can hold together |
| `CombinationMatrixSweepTests` | the combination matrix, the same for every list type, and the leaning that changes no pair result or priority |
| `EntityJurisdictionSweepTests` | a legal person's registration number is compared only in a known and equal jurisdiction |
| `NotesBirthSweepTests` | a far birth date in the Profile notes blocks a MATCH and never gives NO_MATCH |
| `EvidenceOrderTests` | a value that turns missing, or from missing to differing, never brings the decision nearer a MATCH; a conflict is never a MATCH, nor are name, gender and nationality alone; nothing against a pair, or a differing name alone, is never NO_MATCH |

One known break of that order: an age written after the birth date beside a name (`1950年3月4日生，69歲`) is not read, and the unread age keeps the stated birth date from concluding. It errs toward REVIEW, and none of 5,762 stored articles, releases and pages writes it, so it is not read.

Assertions never stop at `NotNull`, `Contains` or a status code when the exact value is known. A test that exposes behaviour contrary to the feature documents is not written to match the code; the behaviour is fixed or the document is changed first.

A test that bounds a cost guards one known runaway cost, not speed. It counts work, never elapsed time: the processor time of the thread that does the work (`ThreadTime`), or for a ratio the thread's cycle count (`ThreadWork`), which other load on the machine does not add to. It lives in the collection `Wall-clock bounded tests`, which runs without parallelization, and its bound stays under the cost it guards; it is widened only when the measured statement alone takes more than a fifth of it. A test whose work runs on several threads measures each on its own thread. Elapsed time ends only a hang (`Wait.Hang`, one limit for all), with its own failure, and never decides an outcome; the product's own limits on what a page reads as do not count elapsed time either. The Profile notes are bounded by the size guard (`ProfileNotes.MaxCharacters`) and a reading linear in the text (`NotesAgeWallClockTests`); the slowest shape found at the cap, a short birth line with no sentence end on every line, takes about 0.45 s.

The suite starts with 128 pool threads (`ThreadPoolMinThreads`). Tests that compute or block hold the pool's threads, and .NET adds new ones slowly: on 2026-12-31 a work item waited up to 5.6 s in a run of three modules, 14 times over 0.2 s, and a test of several steps met its limit though the product was right. With 128 none waited over 0.2 s.

#### Measuring the tests

- **Mutation testing** measures whether the tests find defects; a surviving mutant is a fault no test detects. Stryker.NET is a local tool (`dotnet-tools.json`, `stryker-config.json`); it runs only when the user asks (user, 2026-12-25), through `harness/mutate.ps1`, never by hand. Keep the Microsoft.Testing.Platform runner: under vstest every mutant survives.
- **Against a subset of the tests.** Stryker's runner takes no test filter, so a run spends minutes on every test the project holds. `mutate.ps1` therefore builds only `Support`, `Synthetic` and the Unit folder of the files' modules (the MSBuild property `AmlTestModule`, set for Stryker's process alone). A subset never reaches a gate: `verify.ps1` and `test.ps1` clear the variable, the CI build fails on it, and no build file may set it (`AML0020`). In a subset build the analyzers skip what judges the whole test project.
- **Never rerun everything** (user, 2026-12-25). A run repeats the covering tests once per mutant, so its scope sets its cost. Name only the files whose code or tests changed. The script ends a run after 30 min, and only one run may stand on the machine at a time. Keep the report of the unchanged code (`StrykerOutput/`, outside git) to compare with. For a survivor, or a test of another kind, break the product line by hand, run the classes that should notice (`harness/test.ps1 -Object`), and restore the line: only a break nothing notices needs a test.
- **A timeout is not a catch.** Stryker scores a mutant whose run timed out as detected, so read the count of `Timeout` before a score. Finding which tests catch what needs every covering test to run (`"disable-bail": true`) and a long limit (`"additional-timeout": 180000`).
- **False survivors.** A static field initializer (a vocabulary array, map or set) is built once per test run, so its mutants can be reported as survivors although a test kills them. Check one by hand before adding a test.
- **Coverage** (`dotnet test --coverage --coverage-output-format cobertura`) shows which branches never run, not that a wrong result would be noticed.

#### Speed and determinism

The whole suite runs in under a minute; one module's tests (`harness/test.ps1 -Module <name>`, [modules](#modules)) are the inner loop while editing it.

- **The unit time limit: no Unit case over 0.2 s, judged warm** (user, 2026-12-11). The limit is on the test's own work; what a process pays once on the product's first use (static tables, JIT) is the process's cost. The limit and its guard have one home, `harness/unit-time.ps1`, which both runners dot-source: a case over the limit is run again, up to three times, in a process that `Support/UnitWarmUp` first warms by a hand-written list of the product's entry points (`AML_UNIT_WARM_UP`), and is cleared only by a run that passes there within the limit: slow code is slow in all three, a busy machine is not. A case that fails in a rerun fails at once. A first-use path the list does not cover is either added to it (an entry point of the product, never a test) or its cost is fixed in the product. There is no exclusion list. A case over the limit is re-kinded by its cause, never excused: a resource, a wait, a pipeline or a set is Integration, a cap or a retry Resilience, a sweep Integration or Performance, its data never shrunk.
- **The first use of the product in a process costs 0.2 s or more, with no guard on it**. A bound in the shared test process would measure the order of the tests, not the cost.

- `TestDatabase` creates the schema once in a template file and gives every test its own copy, so a test pays for a file copy rather than the script.
- `ApiHost` is one API host per class that needs one (`IClassFixture`) on its own database; its job worker polls every 20 ms and only warnings are logged. Each test uses its own trigger and subject ids, so the tests of a class do not depend on each other.
- Where an API test must wait for the job worker, `Wait.UntilAsync` polls and fails with what it was waiting for; nothing waits on the clock.
- Test classes are the unit of parallel execution, so a large class is split by topic (revisions, jobs, list import) rather than left to run serially.

#### Model of the search job

`harness/models/SearchRuns.tla` (TLA+) states the `SEARCH_WEB` job of one Case: its runs, the Case's revisions, the pages the runs share, and the job lease. Each step is a database transaction or an outside call, and an attempt may stop or lose its lease between any two; two are coarser than the code: reading the pages found, and deciding a page's reuse with marking it. The [transient bound](../feature/platform-contract.md#transient-bound) may remove a page that has been fetched at any time. `harness/check-models.ps1` has TLC visit every reachable state of a few small worlds. It needs Java and `tla2tools.jar` (MIT; CI takes release 1.7.4 by its checksum). The script lists each model's source folders: with `-Since <commit>` it runs only the models whose folders changed, and it fails when a listed folder is gone, so a move cannot switch a model off unseen.

- **It checks the design, not the code.** Nothing binds the model to the C#, so it replaces no test: each step it relies on keeps its test on the real store, and a change of the job changes the model with it. What it saves is a test for every interleaving.
- **What must hold**: a query is asked of the provider again only when the attempt or the answer was lost after the lease's check before it was sent and before the answer was stored, and never because the pages of an answer could not be submitted; a run that could not submit them, or with a query not answered, says so in the revision it writes; a run writes at most one revision, and a completed run names exactly the one it wrote; no run or page waits behind an ended job; a completed run stays so; every run ends.
- **What its switches mean**: `SaveEach`, the run is stored after each query, not once all are asked; `GuardedSave`, a run is written only under its job's lease; `Announces`, an attempt after an announced write always writes a revision (the code is all three); `Bounded`, the wait for a source ends (the code has it); `GapInWrite`, a lease may pass to another worker between its renewal and the write it covers. `SourceFails` lets the source be away or refuse a query, in worlds of their own (`source-fails` for two queries, `source-fails-on-a-new-input` for one with a replaced input and a rerun), since every world with it would be too large. `MaxWaits` stands for the bound: that many deferrals, then a source still away is given up. `MaxLost` counts crashes and lost leases together, `MaxInputs` the re-analyses on request that leave out the found pages. In a run `unsent` means that no query so far could submit its pages, `unread` that a page it should have read was not or a query was not answered, `answered` that a query was, `missing` that one was not, and `gone` that the source was given up, so the queries left are recorded unasked. The source may be away at any call (`Away`): with nothing answered the attempt is given back until the bound; with a query answered it is spent, and the last one goes on ([how a run waits](../feature/external-sources.md#grounding-search-source-3)).
- **Bounds**: one run of two queries or two runs of one, one page, two attempts, one or two crashes or lost leases, one deferral for a source away, one call failed otherwise or failed submission, one replaced input. A fault needing more is not found. Not modelled: the leases of the `FETCH_PAGE` jobs, a stored page fetched again (past a day), a page whose text changes between runs, and a host's clean stop, which gives the attempt back.
- **Rules the model gave**, each kept as a world that must break without it: the run is stored after each query, not once all are asked; where the Case is still at the revision an earlier attempt announced its write on, a later attempt always writes one, so the first one's late write is refused and a completed run always names a revision ([the job](../feature/external-sources.md#grounding-search-source-3)); and a run and its write intent are saved only while the job's lease is the attempt's, in the same statement (`Search.SaveRun`, `Search.SaveWriteIntent`), since an attempt paused past its lease (`Batch:Lease`, 5 min) otherwise writes over a run another attempt completed. The wait for a source has a bound, or a run whose source stays away never ends (`fault-wait-without-bound`).

#### Model of the page store

`harness/models/DocumentMarkers.tla` (TLA+) states one page of the [cloud page store](cloud-platform.md#state): the page object under its generation, its marker, the transient markers, and the tasks with their names. Each step is one request to storage or to the queue; a process may stop or stand still between any two. `harness/check-models.ps1` runs it too, by the same rule. It checks the design, not the code, as the search job's does.

- **What must hold**: a page with a step left has a marker listed; no kept page is deleted; no facts are written for a transient page; a fetch is stored only for the request it was begun for; a page goes only once its latest request is as old as the bound, and never while `PENDING`.
- **Worlds**: a transient submit with, in turn, the sweep and a task; a second, kept submit, or the page kept, each once with a task and once with the sweep; a second search asking for the page while the transient bound passes, likewise; a lost answer while the page is kept. A world is a list of processes: `QT` a search's submit, `QK` a submit by URL, `KP` a page kept that is there, `OM` a submit that stopped at its marker, `RA` a search asking again for a page that is there, `EX` the bound, `SW` the sweep, `TK` one task delivery at a time.
- **Switches**, each `TRUE` for the store as it is: `Remark`, a write that stood still for the grace marks its work again; `Naming`, a task whose marker the page does not name makes the page name it; `GenDelete`, a marker is deleted only at the generation it was read by.
- **Worlds that must break**, each for a fault the model gave: the marker of an absent page deleted after a day by a store that does not mark a slow write again; a marker deleted by its name instead of its generation; a page never made to name its marker.
- **What it does not show.** The laws that something happens in the end (a `PENDING` page ends, the facts come, a transient page goes) are checked only partly: that a `PENDING` page ends, in one world alone (a submit, a marker written over its own, the sweep). Everywhere else, and for the facts and the bound altogether, they rest on `CloudDocumentOrderTests`, which runs the store itself through some days of sweeps and tasks after every order.
- **Left out**: a second page, a request under another day's job, the page's text and the fact store, more than one attempt of a task and the queue's spacing of attempts, more than two tries of a change, more than one stop, failed call or lost answer, clocks that differ, and the bucket's lifecycle rule. Time is four steps, in which the grace, the day and the wait of a marker with no page are one step each and a process lives two. A second submit with both the sweep and a task was too large to finish, so each is checked without the other.

### Third-party data

Core embeds every `*.txt` file of a `Data/` folder (`Aml.Core.csproj`), each under its bare file name, beside the Context that owns it: four public reference tables (`romanization.txt`, `hans-hant.txt`, `hanzi-pinyin.txt` in `SharedKernel/Normalization/Data/`, `tw-name-statistics.txt` in `PartiesAndLists/NameStatistics/Data/`), the ISO 3166-1 codes and English short names `Countries` reads (`iso-3166-1.txt`, beside the first three), the project's own `possibly-same-characters.txt` (hand-curated, not third-party, in `IdentityAdjudication/Data/`) and `hans-hant-reading.txt` (the same, in `PublicTextReading/Sentences/Data/`); the match weight's default parameter set is code (`FellegiSunterParameters.Default`). The public tables' sources, licences and changes are in [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md), and each file's header lines repeat its attribution. That file and the licence texts in `licenses/` are copied into every build output that contains Core and must ship with it.

### Build settings

- `Directory.Packages.props`: Central Package Management; csproj files carry no versions.
- `Directory.Build.props`: `net10.0`, Nullable, TreatWarningsAsErrors, `AnalysisLevel=latest-recommended`, `RestorePackagesWithLockFile`.
- `nuget.config`: `packageSourceMapping` to approved feeds only.
- `global.json`: SDK 10.0.x pinned; `test.runner: Microsoft.Testing.Platform`, which xunit.v3 requires on .NET 10.
- `.gitattributes`: LF in every checkout, on Windows too, because the scripts and the images run on Linux; the Domain Memory Registry is written and hashed by its own tool, so git keeps its bytes as written.
- NuGet Audit and the built-in .NET analyzers are enabled without extra packages.
- Warnings off: `CA1716` (the domain's own names, such as `NotesEvents.Event`, clash with keywords of Visual Basic alone); `RS2008` and `RS1017` in the analyzers (release tracking is for shipped ones, and its id must be a constant where the rule is made: here one base class makes each); `CA1707`, `CA1515` and `CA1051` in the tests (their naming, public test classes, and fixture state shared with derived classes).

### Build checks

A rule about the source's structure is a check of the build, not a test (user, 2026-12-10): the repository's own analyzers, `build/Aml.Analyzers`, run in every project but `tools/` and fail a plain `dotnet build` with the file and line. What each rule `AML0001` to `AML0023` (`AML0006` and `AML0018` are retired) holds, and what it does not see, is below; its data is one file in `build/Aml.Analyzers/Rules/`, so a list, an order or a limit changes by editing a line there. Such a file holds rows and blank lines only, no comments. A missing file, a malformed row, or a row naming what no longer exists is the rule's error at that line. The analyzer tests in `tests/Aml.Tests/Architecture/Build` test each rule's logic on invented sources. A rule that reads more than its own project's code is given it by `Directory.Build.props`, and answers in one project (mostly `Aml.Core`).

These checks stop a change from dropping a rule by mistake or for convenience; a deliberate edit of the checks themselves is caught by review, which reads every change to `build/`, `Directory.Build.*` and the rule data. No rule can be silenced, but `AML0023`, which `.editorconfig` turns on for `src/`: each other is an error the compiler may not configure (`WellKnownDiagnosticTags.NotConfigurable`: no `#pragma`, `.editorconfig` severity or `NoWarn`, though the compiler still honours a `[SuppressMessage]` attribute, so attributes need the check of their own below); a `#pragma warning disable` that names one of ours, `S104` or `S138`, or names nothing, is an error of `AML0001`; no build file may switch the analyzers off, and no analyzer config may set one of these ids to anything but `error` (`AML0020`, `build-switches.txt`); and `RepositoryFilesTests` reads the same files from disk, because `Aml.Core`'s own project file could switch off the analyzer that reads it, and fails on any suppression attribute that is no row of `build-switches.txt`, except one of `AML0023`, `S104` or `S138` with a `Justification`.

Not closed: a property given on the command line, in the environment or in a `Directory.Build.rsp` above the repository; a build file outside `src/`, `tests/` and the root (an `Import` of another file is not read); a target that removes the analyzers after the test project's analyzer list is written; a `DiagnosticSuppressor` in a referenced analyzer package; a build file that sets `DesignTimeBuild`, under which `AML0001` does not read the analyzers' own sources (Roslyn's tools set it when they load the solution, and cannot open it with those files both compiled and given as additional files).

Beside the repository's own rules, an unused `using` fails the build in every project but `tools/` (`IDE0005`), which needs `EnforceCodeStyleInBuild` and `GenerateDocumentationFile`; the sources hold no XML comments, so `CS1591` is off. The documentation file stays in `obj/` (`CopyDocumentationFileToOutputDirectory` and `PublishDocumentationFiles` are false): beside a referenced assembly the OpenAPI generator would read it into the served document. The `IDE` rules stand in a section of `.editorconfig` for `src/`, `tests/` and `build/` alone, because `dotnet format` reads `.editorconfig`, not the condition in `Directory.Build.props`. The test project's list of its analyzers is joined by `|`, because an `.editorconfig` value ends at `;` or `#`.

The rules with a data file, a path in a row ending in `/` being a folder:

| Rule | Holds | Rows of its file |
|---|---|---|
| `AML0003` | a namespace uses only those above it ([namespace order](#namespace-order)) | `<project>-namespace-order.txt`: a namespace a line; `forbid <namespace> <namespace it may not use>`, each with those nested under it |
| `AML0004` | a project references exactly the projects listed, and the two hosts never reach each other through any chain | `project-references.txt`: `<project>: <projects>`; `never <project> <project>` |
| `AML0008` | no file under a path names a namespace of Core: the platform decides nothing about a customer; the contracts carry Core's records without its decisions; the platform's clients and the shared hosting are given the code catalog and do not name it; the search names no Case (`CaseSearchJob` is the Case's half); the job dispatcher names nothing of Core but `SharedKernel` | `deciding-names.txt`: `<path> <namespace of Aml.Core>`, those nested under it included |
| `AML0009` | the uses of ambient resources in Core are exactly those listed (the embedded tables' reader, a found host that is an address): `System.IO`, `System.Net`, `System.Text.Json`, `Task.Run`, `Task.Delay`, `Thread.Sleep`, `Environment.`, `Console.`, the clock's `Now`, `UtcNow` and `Today`, `TimeProvider.System`, `Guid.NewGuid`, `Guid.CreateVersion7`, `Random`, `RandomNumberGenerator`, `Stopwatch` | `core-ambient-uses.txt`: `<pattern> <file> <use as matched>`, one row an occurrence |
| `AML0011` | text cleaning is in its module only. Let off: 〇 as the digit zero of a Chinese numeral and as punctuation in the retrieval tiers; the BERT tokenizer's ideograph ranges, as the models were trained; the split that counts the numbers a value holds | `text-cleaning.txt`: `module <file>`; `allow <file> <rule>`, a rule being the character, or `normalize`, `full-width`, `ideograph range`, `white-space removal`, `white-space split` |
| `AML0012` | only the listed files name the score: the rule itself, the explanation, its builder and lineage, the catalog's document path; the analysis neither takes nor returns it | `analysis-reads-no-score.txt`: `name <type or namespace segment>`; `allow <file>`; `analysis <type> <method>`; `result <type it returns>`; `score <namespace>` |
| `AML0013` | the deciding code, and the stage and relevance facts the source condition reads, name no digest, no reading of one and no news model readout; the analysis takes none, and the service gives it the stage readings alone. `OffenceWords`, shared with the digest's events, is words, not a digest | `analysis-reads-no-digest.txt`: `folder` and `input` (the code), `name <type>` and `member <type> <member>` (what it may not name), `analysis`, `parameter`, `service` |
| `AML0014` | the identity folder reads an attached item's text only in the one adapter. Let off: the `System.Text` namespaces, a stated identifier's value, and the Profile's own notes, which are list data | `identity-reads-no-news-text.txt`: `folder`, `adapter`, `allow <file>: <fragment of the line as written>` |
| `AML0015` | the source condition's deciding files read no news text | `source-conditions-read-no-news-text.txt`: `file <file>`, `allow` as above |
| `AML0016` | a test class is in `Aml.Tests.<Kind>.<Module>` with one tag of that kind naming objects of that module; every other type is the support's | `test-layout.txt`: `kind <kind> <attribute>`, `contexts`, `host` (the namespace segments that are the module `Host`), `build`, `support` |
| `AML0017` | the pyramid's ratios, a guard and not a target: raise one when a kind grows out of shape | `test-pyramid.txt`: `<kind> >= <n> x <kind above>` |
| `AML0020` | no build file of `src/`, `tests/` or the root switches the rules off, quiets their ids or sets a subset build; `tools/` builds without the rules and is not read | `build-switches.txt`: `reference` and `condition` (the analyzers' own), `setting`, `quiet` with `id`, `subset <property> [<the file that may set it>]`, `attribute <file> <id> <reason>` (a suppression a source may hold), `off <file> <id> <reason>` (a file whose own section of the root `.editorconfig` may turn the id off) |
| `AML0021` | a file uses the SQL statements of the one module it owns, and at least one; a file not listed uses none ([SQL catalog](../feature/pipeline-api-and-batch.md#sql-catalog)) | `sql-modules.txt`: `<file> <module>` |
| `AML0022` | a technology's or vendor's name is in its adapter and where an adapter is chosen, nowhere else in `src/`, literals included; `xlsx` is also the report format's name at its endpoint | `adapter-names.txt`: `composition <file>…` (every name allowed), `<name> <path>…`, `*` one segment |

The rest, and what each does not see:

- `AML0001` (no data file): no C# source holds a comment, or a pragma that silences a rule of ours. The analyzers' own sources are read in the test project, because a project cannot load itself as an analyzer.
- `AML0002` (no data file): every file of a project under `src/` has exactly one file-scoped namespace, `Aml.<project>.<folder path>`, no `using` after it, and no type in the project's root namespace (it would be visible to every file by its simple name); an inactive preprocessor branch is not read, and a host's root `Program.cs` holds top-level statements and no type but `public partial class Program`.
- `AML0003` asks the compiler what each name stands for, so an alias, a relative name or an attribute is seen; a type reached through a `var` or a value's member is not, nor an inactive preprocessor branch. A `global using` of the project's own namespace fails, in a source or a project file. A parent namespace that declares no type has no row and stands where the first one nested under it does.
- `AML0005` (no data file): `Aml.Core` takes no package but the linter, given to the compiler alone (`PrivateAssets="all"`), and no framework or assembly reference, in its project file or in the root build files, builds on the plain SDK, and no `Directory.Build` file under `src/` adds to it. With `AML0004`, which gives Core no project reference, the compiler refuses the name of an outer layer.
- `AML0007` (no data file; Infra names of Services only `Ports`) and `AML0008` read the source text with comments and literals masked and interpolation holes read as code, so they do not see a type reached through an alias, a `var` or a generic argument.
- `AML0004` does not see a project reference added through a `Directory.Build` file.
- `AML0009` does not see an ambient resource reached through an alias, a `var`, a generic argument or a `using static`, one in a hole of a raw string with more than one `$`, or one spelled other than its patterns.
- `AML0010` (no data file): in `src/`, no `if`, loop, `switch` statement, `using` with a resource or `lock` stands inside another, a lambda or local function between them included; a `try` is not a level (user, 2026-12-29); `else if` is at its `if`'s level and stacked `using`s are one. It does not read an inactive preprocessor branch. Sonar's `S134` is not used instead: it does not see a `foreach` that deconstructs, a `using`, a `lock`, or a lambda in a field, a property initializer or an expression-bodied property (measured 2026-12-25).
- `AML0011` is an approximation: it does not see cleaning written inside a string or a regex (`[○Ｏ]`), 一 as a range end (it is also the numeral one), the same idiom spelled another way (`string.Join` over a `Split`, a white-space `Where` with a second condition), or a set of characters it does not list.
- `AML0012` and `AML0013` find a score or a digest by its type and member names, so neither sees one passed on under another name, and `AML0013` does not see a deciding file added outside the folders and files its data lists.
- `AML0014` and `AML0015` deny by default every use of a text member and every text reader in their files, except the allow rows; `AML0015` does not see a text read by a plain string method on a value it does not recognise as text, a deciding file added under another name, or a second violation on an allowed line.
- `AML0019` (no data file) fails a project that lacks the properties `Directory.Build.props` gives every project, because without them every other rule would pass without reading anything.
- `AML0020` reads `dotnet_diagnostic.<id>.severity` in every section, whatever files the section names, and refuses `root = true` in a nested `.editorconfig`, which would drop the root's severities. It does not read `dotnet_analyzer_diagnostic`, which reaches none of these ids (measured 2026-12-25), nor `generated_code = true`, on which a linter may skip a file (not measured). A config file under `build/` is read by `RepositoryFilesTests` alone.
- `AML0021` sees a SQL statement id only as a whole literal or as a key built from a module's prefix (`"Job."`, `$"Job.{x}"`), so a key assembled from characters, by a concatenation that does not start with the prefix, or from configuration is not seen.
- `AML0022` finds a name in any letter case only where it starts and ends an identifier part (at a non-alphanumeric character, a lower-case letter or digit before an upper-case one, or between letters and digits): `SqliteDatabase` holds SQLite, `excellent` does not hold Excel.

The shape limits a linter already knows are SonarAnalyzer's, with the numbers in `build/SonarLint.xml`: `S138` (20 lines a function) and `S104` (200 lines a file). `AML0023` holds the third, 3 parameters: a `CancellationToken` does not count (user, 2026-12-25), which Sonar's `S107` cannot be told, nor do a record's fields, the fields of a `[LoggerMessage]`, the parameters of a `[DllImport]` or `[LibraryImport]` method, an override or the implementation of an interface's member (the interface itself is reported); an indexer's parameters do. `.editorconfig` has the three on, as errors, for all of `src/`. Nested conditional operators (`S3358`) and parameters nobody reads (`S1172`) fail every project but `tools/`; the rules `.editorconfig` sets to `none` find mostly false hits here (measured 2026-12-26). An exception is a `[SuppressMessage]` at the place with its `Justification`: a route handler bound from its request, a class given its services, a list read in order. `CA1031` is off at the few places that catch everything on purpose, where one failed piece of work must not end the others and the failure is recorded or handed on. `S104` stands at a file's first line, where no attribute reaches, so the two files let off, `CodeCatalog.cs` and `ReadingCodes.cs`, each one table, have a section of their own in `.editorconfig` and an `off` row in `build-switches.txt`. `build/` and `tests/` have the two of Sonar on: a project cannot run its own analyzer, and a test's parameters are its row. A table of test rows is data, a field or a property's initializer, which `S138` does not count. Of the rules Sonar has on by default, the ones the code did not meet on 2026-12-25 are off (52, each place of those that name a bug read and found a false alarm); the others hold. `AML0010` holds the nesting.

### Packages

Versions are pinned only in `Directory.Packages.props`; Core and Services have none but the linter. Choices the list does not explain:

- the news models run on `Microsoft.ML.OnnxRuntime`, not with `Microsoft.ML.Tokenizers`: it drops characters the training tokenizer keeps (○ in 王○○, ⑴), so `BertWordPiece` reproduces that tokenizer;
- `SonarAnalyzer.CSharp` stays at 9.32, the last version under the LGPL; it runs in the build and ships with nothing;
- Swashbuckle is used for Swagger UI only; the OpenAPI document comes from `Microsoft.AspNetCore.OpenApi`.

Deferred:

- `Microsoft.AspNetCore.Authentication.JwtBearer` when the Entra ID integration is built;
- SBOM tooling (CycloneDX or Microsoft.Sbom.Targets) once CI/CD is known;
- `Microsoft.Data.SqlClient` + `dbup-sqlserver`, or `Oracle.ManagedDataAccess.Core` + `dbup-oracle`, when the target database is chosen;
- Quartz.NET only if timed triggers are required.

Not used: MediatR, AutoMapper, FluentAssertions ([decisions: licences](../decisions.md#licences)); Serilog (built-in JSON logging plus OpenTelemetry suffices); FluentValidation (explicit validation); EF Core ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).
