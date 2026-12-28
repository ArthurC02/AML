# Scoring Rule

> Cross-cutting: Candidate and Identity Adjudication, Source Screening ([decisions: identity and identification](../decisions.md#identity-and-identification)). What the score is and that it decides nothing (user, 2026-12-07): [case and explanation: the evidence score](../domain/case-and-explanation.md#the-evidence-score). Its points are **proposed, not approved** (`Core/Cases/Scoring/ScoringRule.cs`, `ScoringPolicy`), as the score's own note says. Each alert's explanation carries it ([explanation](#explanation)); the lineage names its policy version. The [direct-evidence condition B′](#candidate-match-condition-b) is approved and decides; it is a rule, not part of the score.

## Purpose

The rules decide and the score accounts for the evidence (user, 2026-12-07; [the ruling](../decisions.md#identity-and-identification)). What it must hold (completeness, determinism, two scores for two questions) has its home in [the evidence score](../domain/case-and-explanation.md#the-evidence-score); this document holds how it is computed and the proposal table, the one place the user edits.

- Only the files that build, carry, store or print the account name the score (the build's `AML0012`). Measurement may rank pairs by it (`tools/Aml.MatchEval`) to judge how well the points describe the evidence.
- The product records no model source kind, so a value a model read on a page counts at the page's news factor like any other (the proposal's `MODEL_READ` factor 0 is not built).
- One combined number was rejected: a reader could not tell which question a point answers.

## How today's pieces map

| Today | In the score |
|---|---|
| alert prerequisites (NAME, GENDER, NATIONALITY) | rows at 0 points (the bank's rule: they carry no weight) |
| `HardConflictGate`, validated rule (the seven in [hard conflict gate](identity-adjudication.md#hard-conflict-gate)) that concluded NO_MATCH | the veto listed by its code alone; its group a row at 0 (the DOB conflict adds no points; under the stated-value veto the stated differences keep their rows) |
| `HardConflictGate`, pending rule; `SOURCE_QUALITY_DOWNGRADE` | the rule's code, the downgrade and `SCORE_HELD_PENDING_VALIDATION` listed, then the caps |
| stage 3 row 1 (identification conflict) | negative row −40 and the note `SCORE_CAPPED_PROFILE_CONFLICT` |
| a Profile DOB within two years, not equal (`DOB_AGREES_WITHIN_TOLERANCE`) | support row at the birth-year level |
| opposite genders: a gender stated next to the name in a text, or the Profile's own `GENDER_CONFLICT` downgraded by HIGH or UNIQUE support | note `SCORE_CAPPED_GENDER_CONFLICT` |
| romanised names agree, Chinese-character names differ (`NATIVE_NAME_CONFLICT`) | negative row −15 and the note `SCORE_CAPPED_NATIVE_NAME_CONFLICT`, no note with an agreeing identification (row 2) |
| a far birth date the Profile notes state (`NOTES_BIRTH_DATE_CONFLICT`) | no points; note `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT` |
| a Profile date of death before the customer's account opening (`DEATH_BEFORE_ACCOUNT_OPENING`) | no points; note `SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING` (read from the pair's reason codes: no evidence group carries it) |
| a Profile full DOB exactly 11 years from the customer's on the same month and day (`DOB_CALENDAR_YEAR_PATTERN`) | no points; note `SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN` |
| stated age, birth date, gender in a source | rows at most MEDIUM, times the source's reliability; a difference is a negative row; a page birth date within two years (`DOCUMENT_BIRTH_DATE_WITHIN_TOLERANCE`) is neutral, 0 |
| entity records | rows from `ENTITY_IDENTIFIER` (an equal number +40, as an identification); note `SCORE_CAPPED_ENTITY_RECORD` until an entity Golden Case, also beside a MATCH: the note marks the record type, whose points no Golden Case checks; an equal valid registration or IMO number concludes by its own rule ([direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match)), not by the points |
| the match weight | not part of the score: a rule that may decide under guards ([calibration weight](identity-adjudication.md#calibration-weight)) |
| retrieval score (BM25, n-gram, RRF) | not scored: ranks candidates only |

## Identity score

`I` = sum of the identity rows. Each evidence group the pair has gives exactly one row: support points at its level, the conflict points, or 0. A stated value gives points × the reliability of its source; a list record's own fields count at the list's factor, and a person read from a received page counts at the news factor for its fields and its stated values (`ScoringRule.RecordSource`). The product does not record whether an item attached to a list Profile is a press release or a court text, so every stated value of attached text counts at the news factor (0.6); the proposal's press-release and court factors are not built.

Notes beside the points (`applied`: what the rules did that the points do not show, each by its code, listed whenever its condition holds; none changes the decision, which is the rules'):

- the rule that concluded the pair, where it concluded: `DIRECT_DOCUMENT_MATCH`, `DIRECT_NAME_BIRTH_MATCH`, `DIRECT_DOCUMENT_BIRTH_MATCH`, `DIRECT_ENTITY_IDENTIFIER_MATCH`, `FS_WEIGHT_MATCH` or `FS_WEIGHT_NO_MATCH`, so a reader sees why 15 points stand beside a NO_MATCH by the weight or 40 beside a MATCH by an identification;
- a validated hard conflict that concluded NO_MATCH: its code alone;
- a pending or downgraded hard conflict: its code, `SOURCE_QUALITY_DOWNGRADE` when present, `SCORE_HELD_PENDING_VALIDATION`, then the caps below;
- `SCORE_CAPPED_ENTITY_RECORD` (the record is not a Person), `SCORE_CAPPED_PROFILE_CONFLICT` (an identification conflict), `SCORE_CAPPED_GENDER_CONFLICT`, `SCORE_CAPPED_NATIVE_NAME_CONFLICT` (without an agreeing identification), `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT`, `SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING`, `SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN`: each marks evidence that stands against the pair whatever the sum; the "capped" in the names is history, kept so the codes stay stable.

**Arithmetic.** Points and factors are exact decimals (no binary floating point); a product is not rounded. So 0.6 × 15 = 9.0.

The Golden Cases' accounts: [evidence score on the Golden Cases](../plan/poc-delivery-plan.md#evidence-score-on-the-golden-cases).

How the sum spreads on the generated sets, among pairs no direct match and no hard conflict settles: no different person scores above 25, and the 76 pairs at 50 or more (sets not used for training) are all the same person, by direct evidence the rules conclude themselves. An identification conflict is no ground for a conclusion: 495 of the 574 pairs at −40 or below are the same person.

## Candidate MATCH condition B′

**B′ is approved and in force.** It is the [direct identification match](../domain/identity-rules.md#direct-identification-match), not a score. The conditions below were measured beside it; what each concludes and misses is in the [adversarial set](../plan/poc-delivery-plan.md#adversarial-synthetic-set).

For comparison only: B, the number agreeing whatever the type and country, with the same name prerequisite and nothing against it, and B′∅, B′ also accepting an identification with no issuing country on either side. Both conclude MATCH on another holder of the same number, which is why a missing country does not count as agreement.

**B″ remains measurement only.** It adds a second direct field: B′ and a list birth date that agrees with the customer's. (It is stricter than B′ and is not the [direct identification and birth match](identity-adjudication.md#direct-identification-and-birth-match), which relaxes B′'s name condition where the full birth date agrees.) **B″-exact**: equal at the list's own precision with no tolerance (the full date, or a year-only value equal to the birth year); a list 1 January (a full date with month 1 and day 1, the likely placeholder) counts as its year only. **B″-tol**: the product's DOB support, two-year tolerance included.

**Limits of B′**, accepted with it: a recycled or reissued number on a list record that carries nothing else (B′ concludes MATCH on all 10 such strangers built, and on the 10 sharing the customer's birth year on a year-only record); reuse of a Taiwan passport number by another person is unverified, a national ID is issued once for life. The kinds and counts are built, not sampled: no rate here is a precision for release.

## Name and full birth date without an identification: opened on name frequency, not on the synthetic sets

The synthetic sets cannot answer whether name and full birth date may conclude MATCH: their strangers agree wherever the generator makes them agree, and the fields that could tell two such people apart (employer, relatives, another identifier) are never on the customer side. The question is how often such a person exists, which depends on how common the name is, so the [direct name and birth match](../domain/identity-rules.md#direct-name-and-birth-match) was opened on base rates from public statistics.

What public text states beside a name does not help either: of 1,409 persons named unmasked in the development judgments and news, 9 (0.6 %) have an age or birth date beside the name, and none an identity number (`tools/Aml.StageEval identity-evidence`; not a population-weighted sample). So a name-only pair stays REVIEW, and no reader is built for this.

## Condition score

`C` per source condition = basis points × source reliability, plus nothing else. For a list Profile the basis is the flag or category mapping, as the rules determined it ([list-type determination](watchlist-and-adverse-information.md#list-type-determination)): a condition the rules make HIT scores 100 (`SCORE_CONDITION_BASIS`), an unmapped category 40 (`UNMAPPED_CATEGORY`), any other UNKNOWN condition (unparseable flag, flag against category, sanction measure not confirmed, official-list entry not active) 40 (`SOURCE_CONDITION_UNKNOWN`), a NO flag 0. For a person read from a received page ([external sources](external-sources.md)) the basis is the person's legal stage as the vote gives it, at the news factor, and the role: a person the rules read as not a suspect (`DOCUMENT_PERSON_NOT_SUSPECT`: a victim or an official) scores 0, also when the stage is UNKNOWN (the row then names the list type; no note, since the condition is NOT_HIT, not UNKNOWN); one for whom a conviction was read too (`DOCUMENT_ROLE_AGAINST_CONVICTION`) scores the conviction, as evidence for the reviewer. A list Profile's ADVERSE_MEDIA condition scores by its list basis like any list condition, whatever the legal stage its attached news gives: the stage is the rules' and stands in the condition, not in the points. For anyone else a stage UNKNOWN, for any reason (the readers disagree, or a reader gave no answer, `STAGE_READER_NO_ANSWER`), gives no row and the note `SCORE_CONDITION_STAGE_UNKNOWN`: an unknown stage is a missing input. A firm a received page's judgment names ([external sources](external-sources.md#a-firm-named-on-a-received-page), basis `PAGE_JUDGMENT`) has no stage read: its UNKNOWN condition gives no row and the note `SCORE_CONDITION_STAGE_UNKNOWN`, its NOT_HIT one a row of 0 at the news factor; the proposed table has no row of its own for it, and its identity scores what the existing entity rows give. The condition's status is the rules' (`SourceConditions`); the score restates its basis.

## Source reliability

One factor per kind of source, applied to stated identity values and to condition basis points; each row carries its source kind and factor. A search result has the reliability of the page it leads to; its snippet is never read as evidence.

| Source kind | Why it differs |
|---|---|
| official list, list vendor Profile field | structured, maintained record |
| court judgment (proposed, not built: no value records this kind) | the court's own finding; party lines are the court's |
| government or prosecutors' press release (proposed, not built, as above) | official, but before the court |
| news on the allowlist | a report of what others said |
| `MODEL_READ` value (proposed, not built: the product records no model source kind) | what a model extracted, not a rule reading |

## Missing data

- A value missing on either side is scored as [the evidence score](../domain/case-and-explanation.md#the-evidence-score) says; the comparison lists it under unknown fields with its finding (`MISSING`, `AMBIGUOUS`, …).
- A missing model answer is not a reading: no row, the stage UNKNOWN with `STAGE_READER_NO_ANSWER`.

## Proposal table

**PROPOSED — not approved by the user.** Policy version `score-proposal-0.4` (`ScoringPolicy.Version`; 0.4 removes the bands and thresholds of 0.3 and keeps its points). Points follow the strength order and roughly round log₂(m/u) of [support strength](identity-adjudication.md#support-strength). Approval would mean the user accepts these points as the way the explanation describes evidence; it changes no decision ([open question](../plan/open-questions.md#identity-policy)).

| Item | Code | Points / value |
|---|---|---|
| DOCUMENT comparable, EXACT (UNIQUE) | `UNIQUE_IDENTIFIER_AGREEMENT` | +40 |
| DATE_OF_BIRTH day, EXACT (HIGH) | `SCORE_DOB_DAY` | +25 |
| DATE_OF_BIRTH month (MEDIUM) | `SCORE_DOB_MONTH` | +15 |
| DATE_OF_BIRTH year only (LOW) | `SCORE_DOB_YEAR` | +8 |
| DATE_OF_BIRTH not equal, within two years (LOW) | `DOB_AGREES_WITHIN_TOLERANCE` | +8, as a birth year |
| ADDRESS same period, house number / district (not built: no address carries a period, so the group never supports) | — | +15 / +5 |
| EMPLOYMENT, COMPANY_ASSOCIATION, RELATIONSHIP explicit, same period | `SCORE_ASSOCIATION` | +15 |
| OTHER_IDENTIFIER EXACT | `SCORE_OTHER_IDENTIFIER` | +5 |
| ENTITY_IDENTIFIER EXACT | `ENTITY_IDENTIFIER_AGREEMENT` | +40 |
| NAME, GENDER, NATIONALITY agreement | — | 0 |
| DATE_OF_BIRTH more than two years apart (validated hard rule, 2026-11-27) | `FULL_DOB_CONFLICT` / `DOB_CONFLICT` | veto listed, row 0 |
| stated birth dates and dated age all more than two years apart, no Profile DOB (validated hard rule, 2026-11-27) | `STATED_DOB_CONFLICT` | veto listed |
| a birth date the Profile notes state for the person more than two years apart, no Profile DOB (a review note) | `NOTES_BIRTH_DATE_CONFLICT` | 0, note `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT` |
| customer under 14 at a dated document naming the person as accused or officer (advisory, 2026-11-27) | `AGE_IMPLAUSIBLE_AT_DOCUMENT` | 0: a weight would be a new unapproved one; the hint is for the reviewer |
| a received page's stated birth date within two years, not equal | `DOCUMENT_BIRTH_DATE_WITHIN_TOLERANCE` | 0 (neutral) |
| DOCUMENT conflict (pending hard rule) | `DOCUMENT_IDENTITY_CONFLICT` | −40 |
| stated age or birth date differs | `AGE_DIFFERENCE_AT_REPORT` / `NEWS_BIRTH_DATE_DIFFERENCE` | −8 × reliability |
| NAME: romanised names agree, complete Chinese-character names differ (pending signal) | `NATIVE_NAME_CONFLICT` | −15 × the record's reliability |
| stated birth date agrees, the Profile's own DOB not agreeing | `NEWS_BIRTH_DATE_AGREES` | the DOB points at its level (full date MEDIUM +15, else LOW +8) × reliability |
| ENTITY_IDENTIFIER conflict; address, employer, location difference | — | 0 |
| reliability: official list / vendor field; court judgment (not built) | — | 1.0 |
| reliability: press release (not built) | — | 0.8 |
| reliability: news on the allowlist (also a list Profile's attached news, and a received page) | — | 0.6 |
| reliability: `MODEL_READ` identity value (not built) | — | 0 (a model reading is not identity evidence) |
| condition basis: flag or category mapping | `SCORE_CONDITION_BASIS` | 100 |
| condition basis: unmapped category, other UNKNOWN | `UNMAPPED_CATEGORY` / `SOURCE_CONDITION_UNKNOWN` | 40 |
| condition basis, source person: CONVICTED / WANTED / INDICTED / ALLEGED | `SCORE_CONDITION_STAGE` | 100 / 90 / 80 / 50 |
| condition basis, source person: ACQUITTED, DISMISSED / not a suspect | `SCORE_CONDITION_STAGE` | 10 / 0 |
| source person not read as no suspect, stage UNKNOWN (any reason) | `SCORE_CONDITION_STAGE_UNKNOWN` | no row, the note |

## Explanation

Each alert of the explanation carries `evidenceScore`, built by `ScoringRule` in `ExplanationBuilder` ([explanation contents](pipeline-api-and-batch.md#explanation-contents)):

- `note`: the score's own text, in the reviewer's language: the points describe the evidence, the rules decide, and the points are proposed, not approved;
- `identity`: `items`, one per evidence group: `of` (the group), `code` (null where the proposal gives no points), `points`, `source`, `reliability`, `status`, `level`, `direction` and `sources` (the documents the evidence rests on, as `Evidence.Sources` gives them); `applied`, the notes above by code (the concluding rule first); `total`;
- `conditions`: one per source condition: `type`, `items`, `applied`, `total`.

The lineage records `scorePolicyVersion`; the [Case report](pipeline-api-and-batch.md#case-report) has a 證據分數 table with one row per item (問題 `IDENTITY` or the list type), its note in the 說明 table (表．證據分數), and the identity sum and notes in the 警示 table. Computing it costs about 1% of an alert's analysis, so it is built eagerly. `alert_evidence` does not carry the points.

The `SCORE_*` codes (kind `SCORE`) are in the code catalog, with each row's source kind (kind `SCORE_SOURCE`: `OFFICIAL_LIST`, `ALLOWLISTED_NEWS`) and the report's `IDENTITY` marker (kind `SCORE_SUBJECT`); each note's text says what it tells the reader and that it changes no result. Each row otherwise reuses the evidence's own code (`UNIQUE_IDENTIFIER_AGREEMENT`, `NEWS_BIRTH_DATE_AGREES` …).

Tests: `ScoringRuleTests` and `ConditionScoreTests` hold every cell of the proposal table, `EvidenceScoreTests` the Golden Case accounts and the stored format. No test re-scores stored revisions.
