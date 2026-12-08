# Scoring Rule

> Cross-cutting: Candidate and Identity Adjudication, Source Screening ([decisions: identity and identification](../decisions.md#identity-and-identification)). The score is **the complete account of a pair's evidence and decides nothing** (user, 2026-12-07). Its points are **proposed, not approved** (`Core/Scoring/ScoringRule.cs`, `ScoringPolicy.Proposed`, approval `PROPOSED`). Each hit's explanation carries it ([explanation](#explanation)); the lineage names its policy version. The [direct-evidence condition B′](#candidate-match-condition-b) is approved and decides; it is a rule, not part of the score.

The scoring rule lays out every piece of evidence of a pair, for and against, each with its points, so a reader sees all of it in one place beside the rules' decision. It is its own spec because it describes both questions of a pair (identity and source condition) and because its proposal table is the one place the user edits.

## Purpose

**The rules evaluate whether the answer is correct; the score is the complete account of the evidence** (user, 2026-12-07: 「規則是評估是否正確，分數是完整說明證據」). Identity and the source condition are concluded by the explicit rules only: the validated [hard conflicts](identity-adjudication.md#hard-conflict-gate), the [direct matches](identity-adjudication.md#direct-document-match), the [stage 3 table](identity-adjudication.md#stage-3-table), the guarded [match weight](identity-adjudication.md#calibration-weight) and the [source conditions](watchlist-and-adverse-information.md). The score decides nothing and orders nothing in the product: it concludes, holds and ranks no pair, has no bands and no thresholds, and only the files that build, carry, store or print the account name it (`AnalysisReadsNoScoreTests`). Measurement may rank pairs by it (an ROC over the points, `tools/Aml.MatchEval`) to judge how well the points describe the evidence; that ranking decides nothing either.

What the score is for is **completeness**: an item of evidence the deciding rule did not need still appears with its points (an agreeing address or employer beside a direct document match; an agreeing name, employer or identifier beside a NO_MATCH by a hard conflict), and an evidence group missing on a side appears as missing with 0 points, never left out. What the rules did that the points do not show is listed by code beside them: the rule that concluded the pair (a direct match or the match weight) and the vetoes, caps and holds that bear on it, so a reader never takes a large sum for a conclusion the rules did not reach, nor a small one beside a MATCH for a doubt.

The score was first designed to decide, up to an automatic MATCH in a match band (2026-11-26), then to assist where no direct evidence settles a pair (2026-11-28); the user's ruling of 2026-12-07 supersedes both ([decisions](../decisions.md#identity-and-identification)).

## Invariants

- **Deterministic.** The same inputs under the same scoring-policy version give the same rows and the same sums.
- **A sum of rule items.** Each score is the sum of its rows; each row names its evidence group or condition, its source, the points and, where the proposal gives points, a code in the [code catalog](pipeline-api-and-batch.md#rest-resources). A row with points and no catalog code is a bug.
- **Complete.** Every evidence group the pair has is a row, the missing ones at 0 with their status (`SUBJECT_MISSING`, `PROFILE_MISSING`); every source condition of the hit has its score.
- **Decides nothing.** No band, no threshold, no "would be MATCH by score". The explanation's decision and reason codes are the rules'; the score's own text says so.
- **No model decides.** No model output is the decision, a score or an item as such; there is no match probability. A model appears only upstream, as an extractor of fields and facts from text; the product records no model source kind, so a value a model read on a page counts at the page's news factor like any other (the proposal's `MODEL_READ` factor 0 is not built). A missing model answer stays missing ([missing data](#missing-data)).
- **Two questions, two scores.** Identity and source condition are scored separately; no point of one is added to the other ([decisions: identity and identification](../decisions.md#identity-and-identification)).
- **Vetoes stay outside the sum.** A veto's own group is a row at 0 points; the veto is listed by its code.
- **Missing is not evidence against.** A value missing on either side scores 0.

## What is scored

| Score | Of | Carries |
|---|---|---|
| identity score `I` | one pair (screened subject × Profile) | one row per evidence group, the concluding rule and the vetoes, caps and holds that apply, the sum |
| condition score `C` | one source condition of the hit | the basis row, a note for an unknown stage, the sum |

One combined number was rejected: a reader could not tell which question a point answers.

## How today's pieces map

| Today | In the score |
|---|---|
| evidence groups and their `strength` | identity rows: points by group and level |
| hit prerequisites (NAME, GENDER, NATIONALITY) | rows at 0 points (the bank's rule: they carry no weight) |
| `HardConflictGate`, validated rule (the seven in [hard conflict gate](identity-adjudication.md#hard-conflict-gate)) that concluded NO_MATCH | the veto listed by its code alone; its group a row at 0 (the DOB conflict adds no points; under the stated-value veto the stated differences keep their rows) |
| `HardConflictGate`, pending rule; `SOURCE_QUALITY_DOWNGRADE` | the rule's code, the downgrade and `SCORE_HELD_PENDING_VALIDATION` listed, then the caps |
| stage 3 row 1 (document conflict) | negative row −40 and the note `SCORE_CAPPED_PROFILE_CONFLICT` |
| a Profile DOB within two years, not equal (`DOB_AGREES_WITHIN_TOLERANCE`) | support row at the birth-year level |
| opposite genders: a gender stated next to the name in a text, or the Profile's own `GENDER_CONFLICT` downgraded by HIGH or UNIQUE support | note `SCORE_CAPPED_GENDER_CONFLICT` |
| romanised names agree, Chinese-character names differ (`NATIVE_NAME_CONFLICT`) | negative row −15 and the note `SCORE_CAPPED_NATIVE_NAME_CONFLICT`, no note with an agreeing document (row 2) |
| a far birth date the Profile notes state (`NOTES_BIRTH_DATE_CONFLICT`) | no points; note `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT` |
| a Profile date of death before the customer's account opening (`DEATH_BEFORE_ACCOUNT_OPENING`) | no points; note `SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING` (read from the pair's reason codes: no evidence group carries it) |
| a Profile full DOB exactly 11 years from the customer's on the same month and day (`DOB_CALENDAR_YEAR_PATTERN`) | no points; note `SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN` |
| stated age, birth date, gender in a source | rows at most MEDIUM, times the source's reliability; a difference is a negative row; a page birth date within two years (`PAGE_BIRTH_DATE_WITHIN_TOLERANCE`) is neutral, 0 |
| entity records | rows from `ENTITY_IDENTIFIER` (an equal number +40, as a document); note `SCORE_CAPPED_ENTITY_RECORD` until an entity Golden Case, also beside a MATCH: the note marks the record type, whose points no Golden Case checks; an equal valid registration or IMO number concludes by its own rule ([direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match)), not by the points |
| `SourceConditions` (flags, category mapping) | condition rows: the basis gives the points |
| three-reader stage vote | a rule over three readings, upstream of the score; its stage is the condition row of a received page's person ([three readers](watchlist-and-adverse-information.md#three-readers)) |
| [`FellegiSunter`](../../src/Aml.Core/Identity/FellegiSunter.cs) | not part of the score: the match weight, a separate stage 3 rule that may decide under guards ([calibration weight](identity-adjudication.md#calibration-weight)); its codes are the decision's, not the score's |
| retrieval score (BM25, n-gram, RRF) | not scored: ranks candidates only |

## Identity score

`I` = sum of the identity rows. Each evidence group the pair has gives exactly one row: support points at its level, the conflict points, or 0. A stated value gives points × the reliability of its source; a list record's own fields count at the list's factor, and a person read from a received page counts at the news factor for its fields and its stated values (`ScoringRule.Account`, `fromPage`). The product does not record whether an item attached to a list Profile is a press release or a court text, so every stated value of attached text counts at the news factor (0.6); the press-release and court factors are kept in the table for a source that records its kind. The synthetic measurement scores a pair through the same `ScoringRule.Account`, so one pair has one score.

Notes beside the points (`applied`: what the rules did that the points do not show, each by its code, listed whenever its condition holds; none changes the decision, which is the rules'):

- the rule that concluded the pair, where it concluded: `DIRECT_DOCUMENT_MATCH`, `DIRECT_NAME_BIRTH_MATCH`, `DIRECT_DOCUMENT_BIRTH_MATCH`, `DIRECT_ENTITY_IDENTIFIER_MATCH`, `FS_WEIGHT_MATCH` or `FS_WEIGHT_NO_MATCH`, so a reader sees why 15 points stand beside a NO_MATCH by the weight or 40 beside a MATCH by a document;
- a validated hard conflict that concluded NO_MATCH: its code alone;
- a pending or downgraded hard conflict: its code, `SOURCE_QUALITY_DOWNGRADE` when present, `SCORE_HELD_PENDING_VALIDATION`, then the caps below;
- `SCORE_CAPPED_ENTITY_RECORD` (the record is not a Person), `SCORE_CAPPED_PROFILE_CONFLICT` (a document conflict), `SCORE_CAPPED_GENDER_CONFLICT`, `SCORE_CAPPED_NATIVE_NAME_CONFLICT` (without an agreeing document), `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT`, `SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING`, `SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN`: each marks evidence that stands against the pair whatever the sum; the "capped" in the names is history, kept so the codes stay stable.

**Arithmetic.** Points and factors are exact decimals (no binary floating point); a product is not rounded. So 0.6 × 15 = 9.0.

With the proposed points the Golden Cases read:

- GC-01: impossible age at an attributed role, validated: the veto `IMPOSSIBLE_AGE_AT_REPORTED_EVENT` listed; `I` = 0.
- GC-02 and GC-12: name and nationality EXACT (0), nothing else comparable: `I` = 0, no note.
- GC-03 and GC-11: name, gender, nationality EXACT; the birth year agrees (+8): `I` = 8, no note.

### How the sum spreads, measured

On the generated sets (2026-12-06, the product's code; [plan](../plan/poc-delivery-plan.md#direct-document-and-birth-match-measured)), among pairs no direct match and no hard conflict settles, no different person scores above 25, and the 76 pairs at 50 or more on the sets not used for training are all the same person. Every one of them has the same unique document and an agreeing birth date (56 EXACT to the day, 20 PARTIAL at MEDIUM) with a name that is only PARTIAL or EXACT beside a nationality that differs: direct evidence, which the [direct document and birth match](identity-adjudication.md#direct-document-and-birth-match) concludes for the full-date pairs that pass its guards. The raw document-conflict row is no ground for a conclusion: in these sets it is carried more often by the same person than by a stranger (495 of the 574 pairs at −40 or below are the same person). These counts describe how the points spread; they decide nothing.

## Candidate MATCH condition B′

**B′ is approved and in force.** It is the direct-evidence condition (`Core/Identity/DirectDocumentMatch`), not a score. After the hard-conflict gate, it gives MATCH only when

- a list document agrees with the customer's in normalized number, document type and issuing country, the number a document number on both sides (`DocumentNumbers.ComparableKey`: not a placeholder, at least 4 characters, not one repeated character, and not masked: masking marks and a run of three or more X or O give no key) and type and country stated on both sides (a Taiwan type implies TW);
- the name prerequisite holds: EXACT after the product's folding, or the same reading across romanisations (`ROMANIZATION_VARIANT`);
- nothing stands against it: no hard conflict, validated or pending, and no `SOURCE_QUALITY_DOWNGRADE`; no evidence group with conflict status or direction; no `NATIVE_NAME_CONFLICT`; a Person record; no `MODEL_READ` person. An entity subject is not eligible. Nor any strong counter-evidence, read whatever the document's strength: `DEATH_BEFORE_ACCOUNT_OPENING`, `NOTES_BIRTH_DATE_CONFLICT`, `NEWS_BIRTH_DATE_DIFFERENCE`, `NEWS_GENDER_DIFFERENCE`, `AGE_DIFFERENCE_AT_REPORT`, `DOB_CALENDAR_YEAR_PATTERN`, and notes the notes rules read but could not read whole (`UNPARSEABLE:ProfileNotes`, `FIELD_TRUNCATED:ProfileNotes`) ([direct document match](identity-adjudication.md#direct-document-match)). The measured counts below hold with these checks; the two notes findings were added after them (2026-12-08), and the counts were not measured again.

A birth date within two years (`DOB_AGREES_WITHIN_TOLERANCE`) does not stand against it. Birth date, gender and nationality may be missing; agreeing values in those fields are not required. For comparison only: B, the number agreeing whatever the type and country, with the same name prerequisite and nothing against it, and B′∅, B′ also accepting a document with no issuing country on either side.

**B″ remains measurement only.** It adds a second direct field: B′ and a list birth date that agrees with the customer's. (It is stricter than B′ and is not the [direct document and birth match](identity-adjudication.md#direct-document-and-birth-match), which relaxes B′'s name condition where the full birth date agrees.) **B″-exact**: equal at the list's own precision with no tolerance (the full date, or a year-only value equal to the birth year); a list 1 January (a full date with month 1 and day 1, the likely placeholder) counts as its year only. **B″-tol**: the product's DOB support, two-year tolerance included.

Measured ([adversarial set](../plan/poc-delivery-plan.md#adversarial-synthetic-set): a realistic group of 260 pairs, 115 of them the customer, and a theoretical-limit group of 75 strangers; [end-to-end set](../plan/poc-delivery-plan.md#synthetic-end-to-end-set): 359 pairs, 126 decided before B′, 133 with B′). The counts are probes, not real-world frequencies.

| Rule | realistic: right / wrong MATCH | customers missed (REVIEW) | end-to-end: right / wrong, decided | cannot see (theoretical, MATCH on another person) |
|---|---|---|---|---|
| B | 70 / 10 (no issuing country) | 45 | 7 / 0, 133/359 | 50 (number under another type 15, another country 15, recycled 20) |
| B′ | 60 / 0 | 55 | 7 / 0, 133/359 | 20 (recycled passport: bare record 10, customer's birth year only 10) |
| B′∅ | 70 / 10 (no issuing country) | 45 | 7 / 0, 133/359 | 20 (recycled) |
| B″-exact | 30 / 0 | 85 | 5 / 0, 131/359 | 10 (recycled, customer's birth year only) |
| B″-tol | 45 / 0 | 70 | 5 / 0, 131/359 | 10 (the same) |

The product never concludes NO_MATCH on a customer in these sets. A customer missed by a document rule remains in REVIEW.

Measured limits and open validation questions:

- **Recycled or reissued numbers** (theoretical limit accepted for B′: reuse of a Taiwan passport number by another person is unverified, a national ID is issued once for life). A list record carrying only the name and the same document is the customer on every field it carries: B′ concludes MATCH on all 10 such strangers, B″ on none (it needs a list birth date). A holder of the same gender and birth year on a year-only record still beats B″ (10 of 10 wrong under both sub-variants). A holder with the same full birth date is not generated: the same failure would be invisible to any rule over these fields.
- **Missing issuing country.** Both sides without a country: B′ and B″ leave the pair to REVIEW; B′∅ (and B) MATCH the customer 10 and another holder of the same number 10, a realistic case, which is why a missing country must not count as agreement.
- **Missed customers.** A mistyped (15) or renewed (15) list number and a list birth date more than two years off (15, the document wins today: the DOB conflict is downgraded to REVIEW) give no MATCH under any rule, no issuing country (10) none under B′ or B″; B″ also misses the customer with no list birth date (15), and B″-exact the one whose list date is within two years but not equal (15).
- **Data.** The kinds and counts are built, not sampled: no rate here is a precision for release. Real labelled pairs, with recycled and reissued documents among them, are still absent.

## Name and full birth date without a document: opened on name frequency, not on the synthetic sets

The synthetic sets cannot answer whether name and full birth date may conclude MATCH. On the end-to-end set name, one list birth date equal to the day and nothing against give right MATCHes only. On the adversarial set they also give 30 wrong ones, because two kinds are built as another person with the same name and full birth date. An agreeing gender or nationality removes none of the 30, and an agreeing address is 0 right and 15 wrong. The fields that could tell two such people apart (employer, relatives, another identifier) are never on the customer side of a synthetic set. The generator's strangers agree wherever we make them agree, so the question is how often such a person exists, and that depends on how common the name is.

The rule was therefore opened on base rates from public statistics, not on a synthetic count: the [direct name and birth match](identity-adjudication.md#direct-name-and-birth-match) concludes MATCH when the Han name is not common by Taiwan's name statistics. It is not a score. On the synthetic sets it concludes no MATCH, because the generator draws common names. It records `COMMON_NAME_NO_DIRECT_MATCH` on 17 end-to-end pairs (all the customer) and 70 adversarial pairs (25 the customer, 45 another person). The decided counts are unchanged: 133 of 359 end-to-end, 105 of 335 adversarial, 3 of 63 real-shape. Whether real customer files and list records both hold an employer or a relative is still a question for real Cases.

## Identity evidence beside a name in public text: counted, not built on

A list record holding only a name is the largest undecided group. What a judgment or news text states beside the
name was counted on the development sets (handoff 066; `tools/Aml.StageEval identity-evidence`; 2,168 labelled
person-in-document units from 35 judgments and 297 news documents, not a population-weighted sample):

| Stated beside the name | All units | Name not masked (1,409) |
|---|---:|---:|
| Age or birth date (what can conclude NO_MATCH today) | 4.3 % | 0.6 % (9) |
| Gender word | 6.0 % | 1.5 % |
| Identity number, full or masked | 0 | 0 |
| Employer or title | 31.2 % (understated: 16 of 22 missed in a 30-unit reading) | 39.6 % |

Age, birth date and gender appear almost only where the name is masked (84 of the 93 age-or-birth units), and a
masked name cannot be matched to a customer. In judgments they are near absent (2 of 599). So public text gives a
name-only pair no evidence that concludes: those pairs stay REVIEW, and no reader is built for this. An employer
or title is common but only supports; it conflicts with nothing a customer record holds reliably.

## Condition score

`C` per source condition = basis points × source reliability, plus nothing else. For a list Profile the basis is the flag or category mapping, as the rules determined it ([list-type determination](watchlist-and-adverse-information.md#list-type-determination)): a condition the rules make HIT scores 100 (`SCORE_CONDITION_BASIS`), an unmapped category 40 (`UNMAPPED_CATEGORY`), any other UNKNOWN condition (unparseable flag, flag against category, sanction measure not confirmed, official-list entry not active) 40 (`SOURCE_CONDITION_UNKNOWN`), a NO flag 0. For a person read from a received page ([external sources](external-sources.md)) the basis is the person's legal stage as the vote gives it, at the news factor, and the role: a person the rules read as not a suspect (`PAGE_PERSON_NOT_SUSPECT`: a victim or an official) scores 0. A list Profile's ADVERSE_MEDIA condition scores by its list basis like any list condition, whatever the legal stage its attached news gives: the stage is the rules' and stands in the condition, not in the points. A stage UNKNOWN, for any reason (the readers disagree, or a reader gave no answer, `STAGE_READER_NO_ANSWER`), gives no row and the note `SCORE_CONDITION_STAGE_UNKNOWN`: an unknown stage is a missing input. A firm a received page's judgment names ([external sources](external-sources.md#a-firm-named-on-a-received-page), basis `PAGE_JUDGMENT`) has no stage read: its UNKNOWN condition gives no row and the note `SCORE_CONDITION_STAGE_UNKNOWN`, its NOT_HIT one a row of 0 at the news factor; the proposed table has no row of its own for it, and its identity scores what the existing entity rows give. The condition's status is the rules' (`SourceConditions`); the score restates its basis.

## Source reliability

One factor per kind of source, applied to stated identity values and to condition basis points; each row carries its source kind and factor. A search result has the reliability of the page it leads to; its snippet is never read as evidence.

| Source kind | Why it differs |
|---|---|
| official list, list vendor Profile field | structured, maintained record |
| court judgment | the court's own finding; party lines are the court's |
| government or prosecutors' press release | official, but before the court |
| news on the allowlist | a report of what others said |
| `MODEL_READ` value (proposed, not built: the product records no model source kind) | what a model extracted, not a rule reading |

## Missing data

- A value missing on either side is a row at 0 points with its status; the comparison lists it under unknown fields with its finding (`MISSING`, `AMBIGUOUS`, …).
- A missing model answer is not a reading: no row, the stage UNKNOWN with `STAGE_READER_NO_ANSWER`, the batch retry as today ([durable batch execution](pipeline-api-and-batch.md#durable-batch-execution)).
- `analysis_quality` gains (not built) the share of rows missing per pair, so a low score from little data is told apart from a low score from conflicts.

## Proposal table

**PROPOSED — not approved by the user.** Policy version `score-proposal-0.4` (`ScoringPolicy.Version`; 0.4 removes the bands and thresholds of 0.3 and keeps its points). Points follow the strength order and roughly round log₂(m/u) of [support strength](identity-adjudication.md#support-strength). Approval would now mean the user accepts these points as the way the explanation describes evidence; it would let no point decide anything.

| Item | Code | Points / value |
|---|---|---|
| DOCUMENT comparable, EXACT (UNIQUE) | `UNIQUE_IDENTIFIER_AGREEMENT` | +40 |
| DATE_OF_BIRTH day, EXACT (HIGH) | `SCORE_DOB_DAY` | +25 |
| DATE_OF_BIRTH month (MEDIUM) | `SCORE_DOB_MONTH` | +15 |
| DATE_OF_BIRTH year only (LOW) | `SCORE_DOB_YEAR` | +8 |
| DATE_OF_BIRTH not equal, within two years (LOW) | `DOB_AGREES_WITHIN_TOLERANCE` | +8, as a birth year |
| ADDRESS same period, house number / district | `SCORE_ADDRESS` | +15 / +5 |
| EMPLOYMENT, COMPANY_ASSOCIATION, RELATIONSHIP explicit, same period | `SCORE_ASSOCIATION` | +15 |
| OTHER_IDENTIFIER EXACT | `SCORE_OTHER_IDENTIFIER` | +5 |
| ENTITY_IDENTIFIER EXACT | `ENTITY_IDENTIFIER_AGREEMENT` | +40 |
| NAME, GENDER, NATIONALITY agreement | — | 0 |
| DATE_OF_BIRTH more than two years apart (validated hard rule, 2026-11-27) | `FULL_DOB_CONFLICT` / `DOB_CONFLICT` | veto listed, row 0 |
| stated birth dates and dated age all more than two years apart, no Profile DOB (validated hard rule, 2026-11-27) | `STATED_DOB_CONFLICT` | veto listed |
| a birth date the Profile notes state for the person more than two years apart, no Profile DOB (a review note) | `NOTES_BIRTH_DATE_CONFLICT` | 0, note `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT` |
| customer under 14 at a dated document naming the person as accused or officer (advisory, 2026-11-27) | `AGE_IMPLAUSIBLE_AT_DOCUMENT` | 0: a weight would be a new unapproved one; the hint is for the reviewer |
| a received page's stated birth date within two years, not equal | `PAGE_BIRTH_DATE_WITHIN_TOLERANCE` | 0 (neutral) |
| DOCUMENT conflict (pending hard rule) | `DOCUMENT_IDENTITY_CONFLICT` | −40 |
| stated age or birth date differs | `AGE_DIFFERENCE_AT_REPORT` / `NEWS_BIRTH_DATE_DIFFERENCE` | −8 × reliability |
| NAME: romanised names agree, complete Chinese-character names differ (pending signal) | `NATIVE_NAME_CONFLICT` | −15 × the record's reliability |
| stated birth date agrees, the Profile's own DOB not agreeing | `NEWS_BIRTH_DATE_AGREES` | the DOB points at its level (full date MEDIUM +15, else LOW +8) × reliability |
| ENTITY_IDENTIFIER conflict; address, employer, location difference | — | 0 |
| reliability: official list / vendor field; court judgment | — | 1.0 |
| reliability: press release | — | 0.8 |
| reliability: news on the allowlist (also a list Profile's attached news, and a received page) | — | 0.6 |
| reliability: `MODEL_READ` identity value (not built) | — | 0 (a model reading is not identity evidence) |
| condition basis: flag or category mapping | `SCORE_CONDITION_BASIS` | 100 |
| condition basis: unmapped category, other UNKNOWN | `UNMAPPED_CATEGORY` / `SOURCE_CONDITION_UNKNOWN` | 40 |
| condition basis, source person: CONVICTED / WANTED / INDICTED / ALLEGED | `SCORE_CONDITION_STAGE` | 100 / 90 / 80 / 50 |
| condition basis, source person: ACQUITTED, DISMISSED / not a suspect | `SCORE_CONDITION_STAGE` | 10 / 0 |
| source person, stage UNKNOWN (any reason) | `SCORE_CONDITION_STAGE_UNKNOWN` | no row, the note |

## Explanation

**Built.** Each hit of the explanation carries `evidenceScore`, built by `ScoringRule.Account` in `ExplanationBuilder` from the same identity result and source conditions the decision used, never from a second reading ([explanation contents](pipeline-api-and-batch.md#explanation-contents)):

- `note`: in the reviewer's language, that the points describe the evidence and the rules decide;
- `policyVersion` and `approval` (`PROPOSED`);
- `identity`: `items`, one per evidence group: `of` (the group), `code` (null where the proposal gives no points), `points`, `source`, `reliability`, `status`, `level`, `direction` and `sources` (the documents the evidence rests on, as `Evidence.Sources` gives them); `applied`, the notes above by code (the concluding rule first); `total`;
- `conditions`: one per source condition: `type`, `items`, `applied`, `total`.

It carries no band, no threshold and no "would be" statement; the hit's conclusion sentence, decision and reason codes are the rules', unchanged. A revision stored before the block reads it as null. The lineage records `scorePolicyVersion`; the [case workbook](pipeline-api-and-batch.md#case-workbook) has a 證據分數 sheet with one row per item (問題 `IDENTITY` or the list type), its note on the 說明 sheet (工作表．證據分數), and the identity sum and notes on the 命中 sheet. Computing it costs about 0.006 ms a hit beside about 0.65 ms a hit for the analysis and explanation (measured 2026-12-07 on a generated two-hit Case, Release build), so it is built eagerly. `hit_evidence` does not carry the points (not built).

The `SCORE_*` codes (kind `SCORE`) are in the code catalog, with each row's source kind (kind `SCORE_SOURCE`: `OFFICIAL_LIST`, `COURT_JUDGMENT`, `PRESS_RELEASE`, `ALLOWLISTED_NEWS`) and the workbook's `IDENTITY` marker (kind `SCORE_SUBJECT`); each note's text says what it tells the reader and that it changes no result. Each row otherwise reuses the evidence's own code (`UNIQUE_IDENTIFIER_AGREEMENT`, `NEWS_BIRTH_DATE_AGREES` …). The band codes of the earlier design were removed with the bands (catalog `codes-35`).

## Validation

- **Approval.** The points stay PROPOSED until the user accepts them as the description of evidence ([open questions](../plan/open-questions.md#identity-policy)); approval changes no decision.
- **Tests.** `ScoringRuleTests` holds every cell of the proposal table and the rows of a direct match with evidence it did not need, a NO_MATCH by a hard conflict with agreeing evidence, a pair with missing groups and pairs with notes; `EvidenceScoreTests` the Golden Case accounts and the stored format; `AnalysisReadsNoScoreTests` that no file under `src/` but the named few that build, carry, store or print the account names the score, and that the analysis takes and returns none.
- **Synthetic sets.** The synthetic measurement keeps each pair's identity score beside the product's decision as a description (the median sum of the same person and of another person per kind); it no longer computes what a score band would decide ([current evidence](../plan/poc-delivery-plan.md#current-evidence)).
- **Determinism** (proposed, not built). A test re-scores stored revisions and fails on any difference under the same policy version.
