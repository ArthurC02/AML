# Identity rules

Decided here: whether a screened subject and a candidate Profile are the same person, and which evidence may conclude it.
The code starts at `src/Aml.Core/IdentityAdjudication/DecisionOrder/PersonRecordDecision.cs`.
What each field's evidence is worth: [comparison rules](comparison-rules.md); records that are not persons: [legal persons](legal-persons.md); what a text says of a person: [stated values](stated-values.md); the weight: [match weight rules](match-weight-rules.md). Reasons: [decisions](../decisions/identity.md).

## Two questions

- Identity (is the subject the Profile's person or party?) and the source condition (does the Profile's condition hold?) are independent and decided separately: a Profile can be HIT while identity is REVIEW, and NO_MATCH while its condition stays HIT.
- They are combined only per pair, by one matrix, the same for every list type: [pair result](pair-result.md). No list type holds an automatic MATCH or NO_MATCH for human review.

## Outcomes

| Outcome | Meaning |
|---|---|
| `MATCH` | the subject is identified as the Profile's person or party; an identification, not a disposition: humans dispose |
| `PROBABLE_MATCH` | internal: ranks first among the pairs left to review; consumers receive REVIEW, which [leans toward MATCH](pair-result.md#leaning-of-a-review) only on a unique identifier or strong support with no strong counter-evidence |
| `REVIEW` | the evidence concludes neither way; the remainder, not the default |
| `NO_MATCH` | the subject is not the Profile's person or party |

- The rules exist to conclude MATCH or NO_MATCH wherever the evidence allows.
- MATCH comes only from a [direct match](#direct-matches), or from the [match weight](match-weight-rules.md#match-weight) at stage 3 under its guards.
- NO_MATCH comes only from a validated rule of the [hard conflict gate](#hard-conflict-gate) that no downgrade holds, or from the match weight at stage 3 under its guards.
- A missing value never counts against a pair.

## What decides and what does not

- Explicit, deterministic rules decide: the same inputs under the same rules give the same decision.
- No model's verdict is the identity decision, a score or an item of a score. A model may only read fields and facts from text; the rule they enter fixes what they are worth. A missing model answer stays missing and counts for nothing.
- No score decides: the [evidence score](case-and-explanation.md) describes a pair beside the decision and concludes, holds and ranks nothing.
- Retrieval scores rank candidates only; they are not identity evidence. Similarity values only grade a PARTIAL agreement within one evidence group; they are never summed across groups or turned into a likelihood.
- No identity outcome is a probability, and none is shown as one.

## Candidates and Profiles

- All alerts on one Profile are one candidate; aliases and repeated rows add none.
- Two Profiles of one person are never joined; each is decided by its own evidence.
- A candidate the system found in the list is decided by the same rules as one from the bank's candidate table.
- A natural person found through an entity identification (a registration or IMO number) stays REVIEW against a record that is not a Person record. Against a Person record the route of retrieval does not fix the decision: the agreeing number is LOW identification support, and other evidence can give PROBABLE_MATCH (stage 3 rows 3 or 4) or MATCH by the weight under its guards (user ruling).

## The screened subject

- A pair compares one screened subject, the customer or one related party, with one Profile, by that subject's own data throughout. A related-party pair never borrows the customer's date of birth, name or occupation; the account holder's data is case context, never evidence for the pair.
- A subject is a natural person only when its party type is missing, blank, or written wholly in the closed natural-person vocabulary (`TypeWords`); any other value makes it a legal person or group.
- It is affirmatively a legal person only when its party type is written in the legal-person vocabulary. A type neither vocabulary reads (a sole proprietor) is neither compared as a person nor concludes on a registration number.
- It is a ship when its party type names a ship.

## Kinds of record

- By its record type a Profile is a Person record, an organisation record, a vessel record, or none of these; never both an organisation and a vessel.
- Only a Person record is compared by the person rules: the three direct matches of a person, the gate's person rules and the match weight.
- Every other record takes the [entity decision](legal-persons.md). One that is neither an organisation nor a vessel takes it too, but no entity identifier concludes MATCH on it.

## Order of the decision

1. A record that is not a Person record: the [entity decision](legal-persons.md), before the gate.
2. The [hard conflict gate](#hard-conflict-gate): NO_MATCH when a validated rule fires without a downgrade, otherwise REVIEW. Where no rule fires, the [record concerns](#source-quality-downgrade) hold the pair at REVIEW here.
3. The [direct identification match](direct-matches.md#direct-identification-match): MATCH.
4. The [direct name and birth match](direct-matches.md#direct-name-and-birth-match): MATCH.
5. The [direct identification and birth match](direct-matches.md#direct-identification-and-birth-match): MATCH.
6. The [stage 3 table](#stage-3-table): PROBABLE_MATCH or REVIEW.
7. At stage 3, for a person against a Person record, the [match weight](match-weight-rules.md#match-weight) past a threshold under its guards: MATCH or NO_MATCH.

## Hard conflict gate

The code of each rule: [identity decision](../feature/identity-adjudication/identity-decision.md#hard-conflict-gate).

The one list of rules that may close a pair as different persons before stage 3, in the order they are checked. The first that fires wins, so the pending rule never hides a validated one.

| Rule | Validation | Effect |
|---|---|---|
| death before birth: the Profile's latest possible death day more than two calendar years before the customer's earliest possible birth day, both sides a person | validated (user ruling) | NO_MATCH |
| impossible age: the customer under 14 at an explicitly attributed event (a dated role of the Profile) | validated (Golden Case) | NO_MATCH |
| every Profile date of birth more than two years from the customer's ([birth-date tolerance](comparison-rules.md#birth-date-tolerance)), at any precision, none fitting the [calendar pattern](comparison-rules.md#the-calendar-pattern) | validated (user ruling) | NO_MATCH |
| the [two-year conflict on stated values](stated-values.md#two-year-conflict-on-stated-values) | validated (user ruling); for a court judgment (not ruled on by the user) | NO_MATCH |
| [opposite genders](#opposite-genders) in the Profile's own field, on a Person record | validated (user ruling) | NO_MATCH |
| national-ID conflict: both sides a person with a Taiwan national ID; every Profile number of that type valid and differing from the customer's in at least three of the ten positions; the customer's number written in none of the Profile's identification numbers and other identifiers | validated (user ruling) | NO_MATCH |
| impossible role at an explicitly attributed event | pending | REVIEW |

- Only a validated rule closes a pair; a pending rule still fires and records its reason but holds the pair at REVIEW. A rule is validated by a Golden Case or by the user's decision, and concludes when the policy version is released.
- A confirmed hard conflict is never offset by weak supporting attributes.
- Any other comparable identification conflict (same type and country, different real numbers) is no rule of the gate: it is REVIEW by [stage 3](#stage-3-table) row 1, since passports and other identifications are reissued with a new number.
- Impossible age and impossible role need the customer's date of birth to the day; opposite genders and the national-ID conflict need none.
- Neither the death rule nor the national-ID rule applies to an entity on either side.
- The death rule uses the calendar boundary of the birth-date tolerance: exactly two years does not suffice, and two year-only values need a gap of at least three years.
- Impossible role reads a controlled title list; the whole title must be on it. Directors and supervisors need full legal capacity (adulthood is 20 before `2023-01-01`, 18 from then).
- A Taiwan national ID is valid only with its format and check digit and no mask; one that fails is missing. Without an issuing country it is Taiwan's; a stated country other than Taiwan keeps the pair out of the national-ID rule.
- A valid different national ID only one or two positions away is an identification conflict, REVIEW.
- **The customer's national ID anywhere on the Profile cancels the identification conflict and does nothing else** (user ruling). It counts when written inside any of the Profile's identification numbers or other identifiers, whatever stands beside it (a label, a note, a check character, a second number, another width or case, spaces or punctuation), and inside a longer number; not with a mask marker (`?`, `*`) among its ten characters. The Profile's notes and names are not read for it. The conflicting identification is then uncertain and gives the weight no term; the written number is never identification support or a direct match by itself, and the other evidence decides the pair.
- Not covered: a person whose national ID was lawfully changed; an agreeing full date of birth keeps such a pair at REVIEW.

### Source-quality downgrade

A validated rule is held at REVIEW when:

| Rule | Held when |
|---|---|
| every rule | the Profile has data the reader could not parse, except a gender or identification number explicitly identified as a non-value |
| every rule | the pair has HIGH or UNIQUE support (for a date-of-birth conflict: an agreeing identification) |
| every rule | a suspect date of death: one the Profile's own birth date makes impossible, or two or more real dates of death that differ, even when one is after the analysis date |
| impossible age, the stated-value conflict | the Profile has a dated role without its organisation, a role dated to the year only, or its own date of birth makes a role just as impossible, so the role date itself is suspect |
| the date-of-birth conflict, death before birth | the Profile's dates of birth are scattered (three or more, or a span of more than two birth years) |
| death before birth | the Profile is marked not deceased despite holding the death date |
| the national-ID conflict | contradictory national-ID data: the Profile holds two distinct valid Taiwan national IDs, or a valid national ID's gender digit contradicts its holder's stated gender on either side |

- Role-date concerns and scattered birth dates do not downgrade the national-ID conflict or opposite genders; an agreeing full date of birth does.
- **Record concerns** (user ruling). When no hard conflict fires, a suspect date of death, a death date contradicted by the deceased flag (a person subject), or contradictory national-ID data while the identification does not already conflict holds the pair at REVIEW before any direct match is tried, even with an agreeing identification or a date within tolerance. An unparseable Profile field does not.
- With contradictory national-ID data and an identification already in conflict, the conflict prevents a direct MATCH, stage 3 row 1 gives REVIEW, and the suspect national IDs exclude a decision by the weight.
- A date after the analysis date alone downgrades nothing; a second, differing date of death beside it does.

### Opposite genders

- The customer's gender and the Profile's own gender field both present and different, on a Person record, is NO_MATCH. A gender missing on either side is no conflict.
- HIGH or UNIQUE support for the pair, or an unparseable Profile value, holds it at REVIEW: the same number or full date with opposite genders is more likely a data error. Stage 3 is not reached, so an agreeing identification gives REVIEW, not PROBABLE_MATCH.
- Only the Profile's own field concludes; a [gender a text states](stated-values.md#gender-stated-in-a-source) rules out rows 3 and 4 and never concludes.

## Review notes that conclude nothing

Each is recorded for the reviewer, never concludes NO_MATCH, and blocks every automatic MATCH: a [birth date the Profile notes state](comparison-rules.md#birth-date-stated-in-the-profile-notes), an [implausible age at a dated document](stated-values.md#implausible-age-at-a-dated-document), and a death before the account opening.

### Death before account opening

- A Profile date of death before the customer's account opening is a note, not a hard conflict (user ruling). It rules out stage 3 rows 3 and 4.
- It is recorded only when the subject is the customer with an account-opening date, the record is a person, every day the date of death can stand for precedes every day the opening date can stand for, no HIGH or UNIQUE support agrees, and no rule of the gate fires. A deceased flag without a date of death gives nothing.
- Beside an agreeing identification, and where the [direct name and birth match](direct-matches.md#direct-name-and-birth-match) applies to the pair, it is read whatever the support, blocks the automatic MATCH and is among the pair's reason codes; the support then decides the row.

## Direct matches

After the gate, before stage 3: [direct matches](direct-matches.md) says which agreements conclude MATCH at once, and which strong counter-evidence holds them back.

## Stage 3 table

Applied when no hard conflict fired and no direct match concluded. The first matching row wins. The table must reproduce every validated Golden Case; a row that breaks one is wrong, not the case. Strengths: [support strength](comparison-rules.md#support-strength).

| # | Condition | Decision |
|---|---|---|
| 1 | a conflict in IDENTITY_DOCUMENT; or, without UNIQUE support, the advisory implausible age at a dated document, a stated age that differs, or a stated birth date in conflict | REVIEW |
| 2 | UNIQUE support | PROBABLE_MATCH |
| 3 | HIGH support plus at least one other non-prerequisite support | PROBABLE_MATCH |
| 4 | every alert prerequisite EXACT, DATE_OF_BIRTH support at the finest precision both sides allow, and no IDENTITY_DOCUMENT or EMPLOYMENT value in conflict or uncertain, other than not comparable or a possibly overlapping period | PROBABLE_MATCH |
| 5 | at least one non-prerequisite support | REVIEW |
| 6 | none | REVIEW |

- Rows 3 and 4 are ruled out by a stated gender that differs, a native-script name conflict and a death before account opening; beside UNIQUE support the pair stays row 2.
- A date-of-birth conflict and opposite genders in the Profile's own field never reach stage 3: the gate decides them.
- The prerequisites are preconditions of row 4, not support: they never raise a pair on their own.
- Address and other location differences never trigger row 1 and never block row 4. Employment never triggers row 1.
- Review priority follows the row: 2, 3 and 4 first, then 5, then 1 and 6.
- After the row is found the match weight may conclude; otherwise the row's decision stands.
