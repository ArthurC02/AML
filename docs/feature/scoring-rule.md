# Scoring Rule

> Cross-cutting: Candidate and Identity Adjudication, Source Screening and Risk Assessment ([decisions: identity and identification](../decisions.md#identity-and-identification)). The score's weights and thresholds are **proposed, not approved** (`Core/Scoring/ScoringRule.cs`, `ScoringPolicy.Proposed`) and are carried by no Case output, API contract or stored revision ([validation](#validation)). The [direct-evidence condition B′](#candidate-match-condition-b) is approved and decides before the table; it is not part of the score.

Once its weights are approved and its gates passed, the scoring rule decides whether a pair matches, up to an automatic MATCH. It is its own spec, not a section of [identity adjudication](identity-adjudication.md), because it scores both questions of a pair (identity and source condition) and the combination of the two, and because its proposal table is the one place the user edits.

## Purpose

The rule exists to **conclude**: MATCH or NO_MATCH wherever the evidence allows (user, 2026-11-26: a system that leaves everything to review is conservative but worthless). REVIEW is the remainder the evidence cannot settle, not the default. The primary measure is therefore the **decided rate**, the share of pairs concluded MATCH or NO_MATCH without a reviewer, guarded by Auto-MATCH precision and Auto-NO_MATCH precision; the Review Rate is its complement. No target is set. Decisiveness never overrides the invariants below: a missing value is still no evidence against, and only validated items close a pair. Where pairs stay undecided, the [measurement](../plan/poc-delivery-plan.md#scoring-rule-beside-the-stage-3-table) says whether the rule or the missing data holds them.

**The score assists; direct key evidence concludes first** (the user's decision). A validated [hard conflict](identity-adjudication.md#hard-conflict-gate) without a downgrade gives NO_MATCH; [B′](#candidate-match-condition-b) gives MATCH after the gate. The proposed sum of items would be used only for a pair that no such evidence concludes: it bands it PROBABLE_MATCH or REVIEW, and reaches NO_MATCH only through validated negative items. **The sum alone does not conclude MATCH** ([decisions: identity and identification](../decisions.md#identity-and-identification), 2026-12-06): the score stays measurement only, and the pairs it would have concluded are concluded as direct evidence by the [direct document and birth match](identity-adjudication.md#direct-document-and-birth-match) ([measured](#what-the-sum-would-conclude-measured)).

## Invariants

- **Deterministic.** The same inputs under the same scoring-policy version give the same scores, the same bands and the same decision. The algorithm only adds rule items and compares the sums with thresholds.
- **A sum of rule items.** Each score is the sum of items; each item names its evidence group or condition, its source `[S#]`, the points and a reason code in the [code catalog](pipeline-api-and-batch.md#rest-resources). An item without a catalog code is a bug.
- **No model decides.** No model output is the decision, a score or an item as such; there is no match probability. A model appears only upstream, as an extractor of fields and facts from text: persons, attributes, events, the legal stage. What it extracts is an input with provenance `MODEL_READ` (and the model named in lineage); the rule decides what it is worth, through a reliability factor in the proposal table. A missing model answer stays missing ([missing data](#missing-data)).
- **Two questions, two scores.** Identity and source condition are scored separately; no point of one is added to the other ([decisions: identity and identification](../decisions.md#identity-and-identification)). A strong condition never makes a person more likely the customer.
- **Vetoes stay outside the sum.** A veto sets or bounds a band whatever the points; it is listed with its code.
- **Missing is not evidence against.** A value missing on either side scores 0 and can never move a pair towards NO_MATCH.

## What is scored

| Score | Of | Bands | Replaces |
|---|---|---|---|
| identity score `I` | one pair (screened subject × Profile) | NO_MATCH, REVIEW, PROBABLE_MATCH, MATCH (automatic) | the stage 3 table |
| condition score `C` | one source condition of a Profile | NOT_HIT, UNKNOWN, HIT | the flag / mapping outcome, the stage for external sources |
| pair result | the two bands | the [combination matrix](pipeline-api-and-batch.md#combination-matrix), unchanged | nothing: the matrix stays |

One combined number was rejected: it would let a strong source condition push identity, the fault the [identification decision](../decisions.md#identity-and-identification) exists to prevent, and a reviewer could not tell which question a point answers.

## How today's pieces map

| Today | In the scoring rule |
|---|---|
| evidence groups and their `strength` | identity items: points by group and level |
| hit prerequisites (NAME, GENDER, NATIONALITY) | 0 points (the bank's rule: they carry no weight); all three EXACT is a precondition of the lower PROBABLE_MATCH threshold, as in row 4 |
| `HardConflictGate`, validated rule (the seven in [hard conflict gate](identity-adjudication.md#hard-conflict-gate)) | veto: NO_MATCH, outside the sum (the DOB conflict adds no item; under the stated-value veto the stated differences stay listed as their items) |
| `HardConflictGate`, pending rule; `SOURCE_QUALITY_DOWNGRADE` | the band is REVIEW whatever the sum, listed with the rule's code and `SCORE_HELD_PENDING_VALIDATION`; no points are proposed, so it adds no item (as stage 3, which stops there) |
| stage 3 row 1 (document conflict) | negative item; held like a pending hard rule |
| a Profile DOB within two years, not equal (`DOB_AGREES_WITHIN_TOLERANCE`) | support item at the birth-year level |
| stage 3 rows 2 to 6 | identity bands and review priority |
| opposite genders: the Profile's own field is the `GENDER_CONFLICT` veto above (downgraded to REVIEW by HIGH or UNIQUE support, such as an agreeing document); a gender stated next to the name in a text blocks rows 3 and 4 | cap: no PROBABLE_MATCH (`SCORE_CAPPED_GENDER_CONFLICT`), for the stated gender and listed beside a downgraded `GENDER_CONFLICT` |
| romanised names agree, Chinese-character names differ (`NATIVE_NAME_CONFLICT`, blocks rows 3 and 4) | negative item −15 from a pending signal and a cap at REVIEW (`SCORE_CAPPED_NATIVE_NAME_CONFLICT`), none with an agreeing document (row 2) |
| a far birth date the Profile notes state: the review note `NOTES_BIRTH_DATE_CONFLICT`, which concludes nothing; beside HIGH or UNIQUE support it blocks every automatic MATCH (row 2) | no item; a cap at REVIEW (`SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT`) |
| a Profile date of death before the customer's account opening (`DEATH_BEFORE_ACCOUNT_OPENING`, blocks rows 3 and 4) | no item; a cap at REVIEW (`SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING`) |
| a Profile full DOB exactly 11 years from the customer's on the same month and day (`DOB_CALENDAR_YEAR_PATTERN`, neutral, blocks the direct document match) | no item; a cap at REVIEW (`SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN`) |
| stated age, birth date, gender in a source | items at most MEDIUM, times the source's reliability; a difference is a negative item that never takes the pair below REVIEW (every value more than two years off: the veto above); a page birth date within two years (`PAGE_BIRTH_DATE_WITHIN_TOLERANCE`) is neutral, no item |
| entity records | items from `ENTITY_IDENTIFIER`; cap at REVIEW until an entity Golden Case |
| `SourceConditions` (flags, category mapping) | condition items: the basis gives the points |
| three-reader stage vote | a rule over three readings, upstream of the score; its stage is a condition item ([three readers](watchlist-and-adverse-information.md#three-readers)) |
| combination matrix | unchanged |
| list type (Sanction, PEP, RCA) | not part of the rule: automatic MATCH and NO_MATCH apply to every list type, as today's NO_MATCH does ([combination matrix](pipeline-api-and-batch.md#combination-matrix)) |
| review priority | from `I` and a raised Sanction |
| [`FellegiSunter`](../../src/Aml.Core/Identity/FellegiSunter.cs) | not part of the rule: the match weight, a separate stage 3 rule in the identity result ([calibration weight](identity-adjudication.md#calibration-weight)); its `FS_WEIGHT_NO_MATCH` and `FS_WEIGHT_MATCH` give the NO_MATCH and MATCH bands as a validated hard conflict does, so the score never contradicts them |
| retrieval score (BM25, n-gram, RRF) | not scored: ranks candidates only |

## Identity score

`I` = sum of identity items. Each comparable evidence group gives at most one item: support points at its level, or the conflict points. A stated value gives points × the reliability of its source; the same fact from several reports of one event counts once, at its most reliable source ([one event](external-sources.md#same-event)); a stated value the Profile's own field already gives does not count again.

Bands, applied in order:

1. a validated hard conflict → NO_MATCH (veto);
2. `I ≥ T_match` with no veto or cap → MATCH, concluded without a reviewer (automatic MATCH, [decisions: identity and identification](../decisions.md#identity-and-identification)), for a pair no direct key evidence concluded ([purpose](#purpose); the sum alone does not conclude it, so this band is measurement only). It takes effect only once the score is the decision ([validation](#validation)); not emitted today ([state](../plan/poc-delivery-plan.md#state)). It applies to every list type ([combination matrix](pipeline-api-and-batch.md#combination-matrix)). An automatic MATCH is an identification, not a disposition: the Article 22 recommendation stays advisory ([decisions: identity and identification](../decisions.md#identity-and-identification));
3. `I ≥ T_probable`, or `I ≥ T_probable_exact` with all three prerequisites EXACT and no DOCUMENT or EMPLOYMENT value CONFLICT or UNCERTAIN (other than `NOT_COMPARABLE` and `SAME_ORGANIZATION_POSSIBLE_PERIOD`) → PROBABLE_MATCH, unless capped;
4. `I ≤ T_no_match`, reached only through items whose rules are validated → NO_MATCH; reached otherwise → REVIEW with `SCORE_HELD_PENDING_VALIDATION`;
5. otherwise REVIEW.

Caps (proposed), each outside the sum and listed with its code:

- a CONFLICT in the Profile's own DOCUMENT (pending rule) caps the pair at REVIEW (`SCORE_CAPPED_PROFILE_CONFLICT`), so stage 3 row 1 is kept: without it a full DOB, two associations and more could outweigh the −40. A DOB conflict needs no cap: it is the validated veto, and with an agreeing document it is downgraded and held at REVIEW;
- opposite genders cap at REVIEW (`SCORE_CAPPED_GENDER_CONFLICT`): a gender stated next to the name in the attached news, or the Profile's own gender whose `GENDER_CONFLICT` veto an agreeing document downgraded (the cap is then listed after `SCORE_HELD_PENDING_VALIDATION`); the Profile's gender alone is the veto;
- romanised names that agree over complete Chinese-character names that differ ([native-script name conflict](identity-adjudication.md#native-script-name-conflict)) cap at REVIEW (`SCORE_CAPPED_NATIVE_NAME_CONFLICT`), so a full DOB and associations do not lift a homophone past REVIEW; with an agreeing document there is no cap, as stage 3 keeps such a pair on row 2 (the −15 item stays listed, and a document, a full DOB and an association, 65, still reach `T_match`); its −15 item is pending, so a sum that reaches `T_no_match` with it is held at REVIEW;
- a far birth date the Profile notes state ([birth date stated in the Profile notes](identity-adjudication.md#birth-date-stated-in-the-profile-notes)) concludes nothing (beside HIGH or UNIQUE support it blocks a [direct document match](identity-adjudication.md#direct-document-match)); it caps at REVIEW (`SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT`) and gives no item (a weight would be a new unapproved one);
- a Profile date of death before the customer's account opening ([death before account opening](identity-adjudication.md#death-before-account-opening)) caps at REVIEW (`SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING`) and gives no item, for the same reason; it too is present beside HIGH or UNIQUE support only where it blocks a direct document match, and it is read from the pair's reason codes (no evidence group carries it);
- a Profile full DOB fitting the calendar pattern ([birth-date tolerance](identity-adjudication.md#birth-date-tolerance), `DOB_CALENDAR_YEAR_PATTERN`) caps at REVIEW (`SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN`) and gives no item: it is uncertain, not agreement, and blocks the direct document match, so an agreeing document with other support (+40, +15, +5) never sums to a MATCH band beside it;
- an entity record caps at PROBABLE_MATCH, and at REVIEW without an agreeing entity identifier (`SCORE_CAPPED_ENTITY_RECORD`);
- a Profile from an external source caps at PROBABLE_MATCH and cannot reach NO_MATCH by the sum until its Golden Case ([external sources](external-sources.md)); not built: a received page's persons are candidates (`Core/Cases/PageCandidates`), but `ScoringRule` has no such cap.

A cap is listed only when it lowered the band; the threshold the sum crossed is kept beside it.

Review priority among REVIEW pairs (not built in the trial calculation): HIGH for a raised Sanction or the PROBABLE_MATCH band (NORMAL when the news disagrees with the Profile, as today), NORMAL for `I > 0`, LOW otherwise.

NO_MATCH comes today from the validated vetoes only ([hard conflict gate](identity-adjudication.md#hard-conflict-gate)). The NO_MATCH band of the sum cannot be reached: every negative item left (the document conflict, a stated difference, the native-script name conflict) comes from a pending rule or is soft by design. It opens only when such a rule is validated and released as a negative item.

**Arithmetic.** Points and factors are exact decimals (no binary floating point); a product is not rounded; a sum equal to a threshold reaches it (`≥`, and `≤` for `T_no_match`). So 0.6 × 100 = 60 reaches `T_hit` 60.

With the proposed numbers the Golden Cases come out as today:

- GC-01: impossible age at an attributed role, validated → NO_MATCH (veto).
- GC-02: name and nationality EXACT (0), nothing else comparable → `I` = 0, REVIEW LOW.
- GC-12: name and nationality EXACT, gender missing (0), no Profile DOB → `I` = 0, REVIEW LOW.
- GC-03: name, gender, nationality EXACT; birth year agrees, Profile year only (+8); cross-country address (0) → `I` = 8 = `T_probable_exact`, PROBABLE_MATCH.
- GC-11: name, gender, nationality EXACT; one of two Profile birth years agrees (+8) → `I` = 8 = `T_probable_exact`, PROBABLE_MATCH.

GC-03 and GC-11 sit exactly on the threshold, with zero margin: any change to the year points or to `T_probable_exact` moves them.

Off the Golden Cases the rule differs from the stage 3 table where points add up. Each difference must be accepted or changed by the user:

- **two MEDIUM supports** (for example DOB to the month +15 and an address at house number +15 = 30) reach `T_probable` and give PROBABLE_MATCH; the table gives row 5, REVIEW;
- **weak items with exact prerequisites**: two LOW items (an address at district +5 and an other identifier +5 = 10), or one agreeing employer (+15), reach `T_probable_exact` 8 without any DOB support and give PROBABLE_MATCH; the table's row 4 needs DOB support, so it gives row 5, REVIEW;
- **a stated age or birth-date difference** in the attached news that does not conclude (the Profile has an agreeing DOB, or a birth date within two years): the table puts the pair on row 1, REVIEW; the score subtracts 4.8 and the pair can still reach PROBABLE_MATCH (a full DOB +25 and an employer +15 give 35.2).

These differences are what the [validation](#validation) measures; none occurs on the Golden Cases.

### Proposal: reaching MATCH and NO_MATCH by the sum

**PROPOSED — not approved; nothing here is a new number.** It reads the proposal table for what the [purpose](#purpose) asks: which evidence lets the sum conclude.

MATCH (`T_match` 60) is reached by these combinations of the table's items, among others:

- a document (+40) with a full DOB (+25) = 65, or with a DOB to the month (+15) and one LOW item (+5) = 60;
- a document and one association (+15) and an other identifier (+5) = 60;
- a full DOB (+25) and two associations or an association and an address at house number (+30) and one LOW item (+5) = 60;
- without any direct identifier: a DOB to the month and three MEDIUM groups (employment, relationship, address at house number, +45) = 60. None of these concludes while the sum alone concludes nothing ([purpose](#purpose)).

On today's data these combinations are rare: an address is never support (no validity periods on either side), and the bank supplies no customer employer or relatives, so in practice MATCH needs a Profile document or full DOB.

NO_MATCH by the sum needs a negative item from a validated rule. The DOB conflict is not such an item (user, 2026-11-27): a Profile DOB more than two years off is a veto, a difference of two years or less is agreement within tolerance, and no DOB item is negative ([birth-date tolerance](identity-adjudication.md#birth-date-tolerance); scattered or UNPARSEABLE Profile values downgrade it to REVIEW; a placeholder day is not checked). The candidates left, with what each needs:

| Item | Points | Alone reaches `T_no_match` −25 | Needs before release |
|---|---|---|---|
| `DOCUMENT_IDENTITY_CONFLICT` (same type and country, different number) | −40 | yes | a Golden Case; a rule for documents that are reissued with a new number (a passport). When the [hard conflict gate](identity-adjudication.md#hard-conflict-gate) concludes `NATIONAL_ID_CONFLICT`, the veto decides; the −40 document item is still listed beside it. |
| stated age or birth-date difference that does not conclude | −8 × reliability | no (at most −8) | stays a soft conflict by design; more than two years off, it is the `STATED_DOB_CONFLICT` veto |
| `NATIVE_NAME_CONFLICT` (romanised names agree, Chinese-character names differ) | −15 | no | a measured wrong-signal rate on real Cases, with the variant pairs the fold table misses ([open question](../plan/open-questions.md#data-and-source)) |

Each validated item is released as its own policy version; agreeing evidence in other groups still offsets it (a document conflict −40 and a full DOB +25 give −15, REVIEW). A missing value never scores, so a pair with only the prerequisites (GC-02, GC-12) can reach neither band: that is missing data, not the rule.

#### What the sum would conclude, measured

On the generated sets (2026-12-06, the product's code; [plan](../plan/poc-delivery-plan.md#direct-document-and-birth-match-measured)), among pairs no direct match and no hard conflict settles, no different person scores above 25, and the 76 pairs at 50 or more on the sets not used for training are all the same person. Every one of them has the same unique document and an agreeing birth date (56 EXACT to the day, 20 PARTIAL at MEDIUM) with a name that is only PARTIAL or EXACT beside a nationality that differs: direct evidence, which the [direct document and birth match](identity-adjudication.md#direct-document-and-birth-match) now concludes for the full-date pairs that pass its guards; the others stay as they were. NO_MATCH by the sum stays held (above), and the raw document-conflict item is no ground to open it: in these sets it is carried more often by the same person than by a stranger (495 of the 574 pairs at −40 or below are the same person).

### Candidate MATCH condition B′

**B′ is approved and in force.** It is the direct-evidence condition (`Core/Identity/DirectDocumentMatch`), not a score. After the hard-conflict gate, it gives MATCH only when

- a list document agrees with the customer's in normalized number, document type and issuing country, the number a document number on both sides (`DocumentNumbers.ComparableKey`: not a placeholder, at least 4 characters, not one repeated character, and not masked: masking marks and a run of three or more X or O give no key) and type and country stated on both sides (a Taiwan type implies TW);
- the name prerequisite holds: EXACT after the product's folding, or the same reading across romanisations (`ROMANIZATION_VARIANT`);
- nothing stands against it: no hard conflict, validated or pending, and no `SOURCE_QUALITY_DOWNGRADE`; no evidence group with conflict status or direction; no `NATIVE_NAME_CONFLICT`; a Person record; no `MODEL_READ` person. An entity subject is not eligible. Nor any strong counter-evidence, read whatever the document's strength: `DEATH_BEFORE_ACCOUNT_OPENING`, `NOTES_BIRTH_DATE_CONFLICT`, `NEWS_BIRTH_DATE_DIFFERENCE`, `NEWS_GENDER_DIFFERENCE`, `AGE_DIFFERENCE_AT_REPORT`, `DOB_CALENDAR_YEAR_PATTERN` ([direct document match](identity-adjudication.md#direct-document-match)). The measured counts below hold with these checks.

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

### Name and full birth date without a document: opened on name frequency, not on the synthetic sets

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

`C` per source condition = basis points × source reliability, plus nothing else. For a list Profile the basis is the flag or category mapping, as today ([list-type determination](watchlist-and-adverse-information.md#list-type-determination)): a condition today's determination makes HIT scores 100 (`SCORE_CONDITION_BASIS`), an unmapped category 40 (`UNMAPPED_CATEGORY`), any other UNKNOWN condition (unparseable flag, flag against category, sanction measure not confirmed, official-list entry not active) 40 (`SOURCE_CONDITION_UNKNOWN`), a NO flag 0. For a source person read from a page or judgment ([external sources](external-sources.md)) the basis is the person's legal stage as the vote gives it, and the role: a person who is not a suspect (victim, witness, official) has no adverse basis and scores 0.

Bands: `C ≥ T_hit` → HIT; `T_unknown ≤ C < T_hit` → UNKNOWN; below → NOT_HIT. One proposed rule stands outside the sum: a source person's condition whose stage is UNKNOWN, for any reason (the readers disagree, or a reader gave no answer, `STAGE_READER_NO_ANSWER`), is UNKNOWN whatever the source's factor and the role (`SCORE_CONDITION_STAGE_UNKNOWN`); an unknown stage is a missing input and is never scored down to NOT_HIT. AML relevance does not score: Article 22 ② still sets an unrelated condition aside in the [disposition recommendation](watchlist-and-adverse-information.md).

## Source reliability

One factor per kind of source, applied to stated identity values and to condition basis points. A search result has the reliability of the page it leads to; its snippet is never read as evidence. *Built* (measurement only): `ScoringRule.Identity` takes the source kind of the record's field values (`record`, default the official list) and of the attached text's stated values (`text`, default allowlisted news), so a received page's person is scored with the news factor for both; the synthetic measure passes each Profile's kind.

| Source kind | Why it differs |
|---|---|
| official list, list vendor Profile field | structured, maintained record |
| court judgment | the court's own finding; party lines are the court's |
| government or prosecutors' press release | official, but before the court |
| news on the allowlist | a report of what others said |
| `MODEL_READ` value | what a model extracted, not a rule reading |

## Missing data

- A value missing on either side scores 0 and is listed under unknown fields with its finding (`MISSING`, `AMBIGUOUS`, …).
- Missing data never reaches NO_MATCH: only negative items do, and only validated ones close.
- A missing model answer is not a reading: no item, the stage UNKNOWN with `STAGE_READER_NO_ANSWER`, the batch retry as today ([durable batch execution](pipeline-api-and-batch.md#durable-batch-execution)).
- `analysis_quality` gains (not built) the share of items missing per pair, so a low score from little data is told apart from a low score from conflicts.

## Proposal table

**PROPOSED — not approved by the user.** Policy version `score-proposal-0.3` (`ScoringPolicy.Version`; the DOB conflict is a veto, not an item; 0.3 adds the native-script name conflict). Points follow the strength order and roughly round log₂(m/u) of [support strength](identity-adjudication.md#support-strength), so calibration can replace them.

| Item | Code | Points / value |
|---|---|---|
| DOCUMENT comparable, EXACT (UNIQUE) | `UNIQUE_IDENTIFIER_AGREEMENT` | +40 |
| DATE_OF_BIRTH day, EXACT (HIGH) | `SCORE_DOB_DAY` | +25 |
| DATE_OF_BIRTH month (MEDIUM) | `SCORE_DOB_MONTH` | +15 |
| DATE_OF_BIRTH year only (LOW) | `SCORE_DOB_YEAR` | +8 |
| DATE_OF_BIRTH not equal, within two years (LOW) | `DOB_AGREES_WITHIN_TOLERANCE` | +8, as a birth year; the user may raise it (+25, the full-date value, changes no band on the synthetic set) |
| ADDRESS same period, house number / district | `SCORE_ADDRESS` | +15 / +5 |
| EMPLOYMENT, COMPANY_ASSOCIATION, RELATIONSHIP explicit, same period | `SCORE_ASSOCIATION` | +15 |
| OTHER_IDENTIFIER EXACT | `SCORE_OTHER_IDENTIFIER` | +5 |
| ENTITY_IDENTIFIER EXACT | `ENTITY_IDENTIFIER_AGREEMENT` | +40 |
| NAME, GENDER, NATIONALITY agreement | — | 0 |
| DATE_OF_BIRTH more than two years apart (validated hard rule, 2026-11-27) | `FULL_DOB_CONFLICT` / `DOB_CONFLICT` | veto NO_MATCH, no item |
| stated birth dates and dated age (attached news or a received page) all more than two years apart, no Profile DOB (validated hard rule, 2026-11-27) | `STATED_DOB_CONFLICT` | veto NO_MATCH |
| a birth date the Profile notes state for the person more than two years apart, no Profile DOB (a review note; its conclusion withdrawn 2026-12-04) | `NOTES_BIRTH_DATE_CONFLICT` | no item, a cap at REVIEW |
| customer under 14 on the header date of an attached item naming the person as accused or officer, or at the earliest event the Profile notes date for the person, no Profile DOB (advisory, 2026-11-27: a hint until measured on real Cases) | `AGE_IMPLAUSIBLE_AT_DOCUMENT` | no item (0) and no veto: an unapproved weight would be a new weight; the hint is for the reviewer, and stage 3 row 1 holds the pair at REVIEW |
| a received page's stated birth date within two years, not equal | `PAGE_BIRTH_DATE_WITHIN_TOLERANCE` | 0 (neutral) |
| DOCUMENT conflict (pending hard rule) | `DOCUMENT_IDENTITY_CONFLICT` | −40 |
| stated age or birth date differs | `AGE_DIFFERENCE_AT_REPORT` / `NEWS_BIRTH_DATE_DIFFERENCE` | −8 × reliability |
| NAME: romanised names agree, complete Chinese-character names differ (pending signal) | `NATIVE_NAME_CONFLICT` | −15 × the record's reliability, and the cap `SCORE_CAPPED_NATIVE_NAME_CONFLICT` at REVIEW unless a document agrees |
| stated birth date agrees, the Profile's own DOB not agreeing | `NEWS_BIRTH_DATE_AGREES` | the DOB points at its level (full date MEDIUM +15, else LOW +8) × reliability |
| ENTITY_IDENTIFIER conflict | — | 0 (the entity cap holds the pair at REVIEW) |
| address, employer, location difference | — | 0 |
| `T_match` (automatic MATCH once the score decides) | `SCORE_BAND_MATCH` | 60 |
| `T_probable` | `SCORE_BAND_PROBABLE_MATCH` | 30 |
| `T_probable_exact` (prerequisites EXACT) | `SCORE_BAND_PROBABLE_MATCH` | 8 |
| `T_no_match` (validated items only) | `SCORE_BAND_NO_MATCH` | −25 |
| reliability: official list / vendor field | — | 1.0 |
| reliability: court judgment | — | 1.0 |
| reliability: press release | — | 0.8 |
| reliability: news on the allowlist (also a list Profile's attached news) | — | 0.6 |
| reliability: `MODEL_READ` identity value | — | 0 (as today: a model reading is not identity evidence) |
| condition basis: flag or category mapping | `SCORE_CONDITION_BASIS` | 100 |
| condition basis: unmapped category | `UNMAPPED_CATEGORY` | 40 |
| condition basis, source person: CONVICTED / WANTED / INDICTED / ALLEGED | `SCORE_CONDITION_STAGE` | 100 / 90 / 80 / 50 |
| condition basis, source person: ACQUITTED, DISMISSED / not a suspect | `SCORE_CONDITION_STAGE` | 10 / 0 |
| source person, stage UNKNOWN (any reason) | `SCORE_CONDITION_STAGE_UNKNOWN` | UNKNOWN by rule, outside the sum |
| `T_hit` / `T_unknown` | `SCORE_CONDITION_BAND` | 60 / 30 |

With these, a vendor Profile's conditions come out as today (flag or mapping 100 → HIT, unmapped 40 → UNKNOWN); a news report of an indictment (0.6 × 80 = 48) is UNKNOWN, a press release of it (0.8 × 80 = 64) is HIT, and a conviction in the news (0.6 × 100 = 60) is HIT exactly at the threshold; an allegation in the news (0.6 × 50 = 30) is UNKNOWN exactly at `T_unknown`; an acquittal (at most 10) is NOT_HIT; a stage left UNKNOWN is UNKNOWN by rule.

## Explanation

Not built: while the score is measurement only, no explanation, lineage or `hit_evidence` carries it. Once it decides, each pair's explanation gains a score block, restating the record and adding nothing:

- per item: group or condition, comparison status, level, source `[S#]` and its reliability, provenance (`RULE_READ`, `MODEL_READ`, `PROFILE_FIELD`), points and code;
- the vetoes and caps that applied, each with its code;
- the sum, the band, the threshold it crossed and the policy version with its approval state; the summary's conclusion says the band in words first and the codes after it, as today;
- `wouldChangeIf` re-runs the sum with one assumed item, as the [contrastive explanation](identity-adjudication.md#contrastive-explanation) does with the table.

The policy version is recorded in lineage; `hit_evidence` gains the points per item, so calibration and monitoring read the items, not the JSON. The `SCORE_*` codes (kind `SCORE`, among them `SCORE_HELD_PENDING_VALIDATION`, `SCORE_CAPPED_PROFILE_CONFLICT`, `SCORE_CAPPED_GENDER_CONFLICT`, `SCORE_CAPPED_NATIVE_NAME_CONFLICT`, `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT`, `SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING`, `SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN`, `SCORE_CAPPED_ENTITY_RECORD`, `SCORE_CONDITION_STAGE_UNKNOWN`) are in the code catalog; each item otherwise reuses the evidence's own code (`UNIQUE_IDENTIFIER_AGREEMENT`, `FULL_DOB_CONFLICT` …).

## Validation

- **Trial calculation** (user, 2026-11-26). The score runs in measurement only, computed beside the stage 3 table and compared with it on the Golden Cases and labelled sets; it is not the decision, is not in a Case's result, and the weights stay PROPOSED. `ScoringRuleTests` holds every cell of the table, `GoldenMetricsTests` the Golden Case lines and the comparison.
- **Synthetic sets** (user, 2026-11-26). The end-to-end, adversarial and real-shape synthetic sets run generated Cases with known truth through the readers, `CaseAnalyzer` and this rule; they find logic holes and compare thresholds under stated assumptions, so their counts are not evidence for release and real labelled pairs are still needed. Figures: [current evidence](../plan/poc-delivery-plan.md#current-evidence).
- **Switch gates (proposed).** The score replaces the stage 3 table in the analysis only when the user has approved the table above, it reproduces every validated Golden Case, it is not worse than the table on the [scorecard](../plan/poc-delivery-plan.md#requirement-scorecard) on the labelled sets, and the precision of its automatic MATCH has been measured on labelled pairs and accepted by the user.
- **Pair measures.** Decided rate (MATCH or NO_MATCH without a reviewer) first, guarded by the two precisions below; right person kept (true matches not at NO_MATCH, share at MATCH and PROBABLE_MATCH), automatic MATCH precision (different persons at MATCH), wrong person excluded (different persons at LOW priority or NO_MATCH, never a true match there), per source; NO_MATCH precision stays 100% on every labelled set before any NO_MATCH band opens.
- **Data.** Golden Cases (GC-01 to GC-03, GC-11, GC-12; no Sanction or PEP case yet), labelled customer × Profile pairs (none yet beyond the Golden Cases), the annotated judgments, press releases and news for the extracted inputs ([news model training](../plan/model-training.md#news-models), [stage model training](../plan/model-training.md#stage-readers)).
- **Determinism** (proposed, not built). A test re-scores stored revisions and fails on any difference under the same policy version.
