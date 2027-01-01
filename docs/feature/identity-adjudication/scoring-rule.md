# Scoring rule

Decided here: the points by which an alert's explanation accounts for its evidence, identity and source condition apart.
Code: `ScoringRule` and `ScoringPolicy` in `src/Aml.Core/Cases/Scoring/ScoringRule.cs`; `ExplanationBuilder` puts the result in `evidenceScore`.
Rule: [the evidence score](../../domain/case-and-explanation.md#the-evidence-score); it decides nothing. The points are **proposed, not approved by the user**.

- Only listed files may name the score (build check `AML0012`); no rule and no priority reads it.
- The [match weight](match-weight.md) and the retrieval scores are not part of it.
- The [proposal table](#proposal-table) is the one place the user edits the points. A change to it changes `ScoringPolicy` and its `Version` in the same change; `ScoringRuleTests` and `ConditionScoreTests` hold every cell.

## Identity score

The identity total is the sum of one row for each evidence group the pair has: support points at its level, conflict points, or 0. Points are multiplied by the source's reliability.

- A list record's own fields count at the list's factor; stated values, and every field of a person read from a page or a judgment, at the news factor (`ScoringRule.RecordSource`).
- The product does not record whether an attached item is a press release or a court text, nor whether a model read a value, so all of them count at the news factor. Only the two kinds of `SourceKind` are built.
- Points and factors are exact decimals, and a product is not rounded.
- A gate rule that concluded NO_MATCH is listed as the veto by its code alone, and its own group's row is 0.
- A value missing on either side is a row at 0; the comparison lists its finding.

`applied` says what the rules did that the points do not show. None of it changes the decision or the points:

- the concluding rule's code, so a reader sees why 40 points stand beside a MATCH or 15 beside a NO_MATCH;
- a pending or downgraded gate rule: the pair's codes, then `SCORE_HELD_PENDING_VALIDATION`;
- the `SCORE_CAPPED_*` notes below. "Capped" means "this stands against the pair, whatever the sum"; there is no cap. The names stay because codes are stable.

| Note | Condition |
|---|---|
| `SCORE_CAPPED_ENTITY_RECORD` | the record is not a person, also beside a MATCH: no entity Golden Case checks these points |
| `SCORE_CAPPED_PROFILE_CONFLICT` | an identification conflict |
| `SCORE_CAPPED_GENDER_CONFLICT` | a gender stated in a text differs, or the Profile's own `GENDER_CONFLICT` was downgraded |
| `SCORE_CAPPED_NATIVE_NAME_CONFLICT` | `NATIVE_NAME_CONFLICT` without an agreeing identification |
| `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT` | `NOTES_BIRTH_DATE_CONFLICT` |
| `SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING` | that code among the pair's reason codes; no evidence group carries it |
| `SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN` | `DOB_CALENDAR_YEAR_PATTERN` |

## Condition score

Each source condition gets basis points × source reliability. The condition's status is the rules' ([list conditions](../../domain/list-conditions.md)); the score restates its basis.

- **A list Profile** scores by its list basis, its ADVERSE_MEDIA condition too, whatever legal stage its attached news gives: the stage stands in the condition, not in the points.
- **A person of a page or a judgment** scores by the voted legal stage. One read as not a suspect scores 0, also when the stage is UNKNOWN; one for whom a conviction was read too scores the conviction, as evidence for the reviewer.
- **An unknown stage is a missing input, not 0**: no row, and the note `SCORE_CONDITION_STAGE_UNKNOWN`. This holds whether the readers disagree or one gave no answer.
- **A firm named on a page** has no stage read: UNKNOWN gives no row and the same note, NOT_HIT a row of 0.

## Proposal table

**PROPOSED, not approved by the user.** Points follow the order of [support strength](../../domain/comparison-rules.md#support-strength). Approval would mean the user accepts them as the way the explanation describes evidence; it changes no decision.

| Item | Code | Points |
|---|---|---|
| IDENTITY_DOCUMENT agrees | `UNIQUE_IDENTIFIER_AGREEMENT` | +40 |
| IDENTITY_DOCUMENT conflict | `DOCUMENT_IDENTITY_CONFLICT` | −40 |
| ENTITY_IDENTIFIER agrees; a conflict is 0 | `ENTITY_IDENTIFIER_AGREEMENT` | +40 |
| DATE_OF_BIRTH to the day | `SCORE_DOB_DAY` | +25 |
| DATE_OF_BIRTH to the month | `SCORE_DOB_MONTH` | +15 |
| DATE_OF_BIRTH year only | `SCORE_DOB_YEAR` | +8 |
| DATE_OF_BIRTH not equal, within two years | `DOB_AGREES_WITHIN_TOLERANCE` | +8 |
| DATE_OF_BIRTH more than two years apart | `FULL_DOB_CONFLICT`, `DOB_CONFLICT` | veto listed, row 0 |
| EMPLOYMENT, COMPANY_ASSOCIATION, RELATIONSHIP support | `SCORE_ASSOCIATION` | +15 each |
| OTHER_IDENTIFIER agrees | `SCORE_OTHER_IDENTIFIER` | +5 |
| NAME, GENDER, NATIONALITY agree | none | 0 |
| NAME: Chinese characters differ | `NATIVE_NAME_CONFLICT` | −15 |
| stated birth date agrees, the Profile's own not agreeing | `NEWS_BIRTH_DATE_AGREES` | +15 for a full date, else +8 |
| stated birth date within two years, not equal | `STATED_BIRTH_DATE_WITHIN_TOLERANCE` | 0 |
| stated age or birth date differs | `AGE_DIFFERENCE_AT_REPORT`, `NEWS_BIRTH_DATE_DIFFERENCE` | −8 |
| stated values all more than two years apart | `STATED_DOB_CONFLICT` | veto listed; the stated differences keep their rows |
| implausible age at a dated document | `AGE_IMPLAUSIBLE_AT_DOCUMENT` | 0: a hint for the reviewer |
| far birth date in the Profile notes, death before account opening, calendar pattern | the notes above | 0 |
| ADDRESS; a different employer or place | none | 0: no address carries a period, so it never supports |
| condition of a list Profile: HIT / NOT_HIT | `SCORE_CONDITION_BASIS` | 100 / 0 |
| condition of a list Profile: UNKNOWN | `UNMAPPED_CATEGORY`, `SOURCE_CONDITION_UNKNOWN` | 40 |
| person of a text: CONVICTED / WANTED / INDICTED / ALLEGED | `SCORE_CONDITION_STAGE` | 100 / 90 / 80 / 50 |
| person of a text: ACQUITTED, DISMISSED / not a suspect | `SCORE_CONDITION_STAGE` | 10 / 0 |
| person of a text, stage UNKNOWN | `SCORE_CONDITION_STAGE_UNKNOWN` | no row, the note |
| reliability `OFFICIAL_LIST`: the list record's own fields and flags | | × 1.0 |
| reliability `ALLOWLISTED_NEWS`: attached news, received pages, judgments | | × 0.6 |
