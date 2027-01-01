# Comparison rules

Decided here: which values count as evidence, how names, birth dates, identifications and the other fields of a pair are compared, and how strong an agreement is.
The code starts at `src/Aml.Core/IdentityAdjudication/PairEvidence/EvidenceBuilder.cs`.
What the evidence concludes: [identity rules](identity-rules.md). How a field is read from its input: [normalization](../feature/parties-and-lists/normalization.md).

## Evidence

- Evidence is grouped by the identity dimension it bears on (`EvidenceGroup`). Correlated measures of one dimension are one group: aliases, former names, maiden names and transliterations are compared inside NAME.
- These groups describe natural persons; an organisation or vessel record uses ENTITY_IDENTIFIER, the names and the senior managers instead.
- Reference numbers and other labelled identifiers that are not identity documents are OTHER_IDENTIFIER. They keep their source label and never become IDENTITY_DOCUMENT evidence, even when one passes a national-ID check.
- Customer number, tax number, Profile id and identity-document number are never treated as one because their strings match.
- Photos are not evidence: appearance never supports or opposes identity, nor estimates age, nationality, gender or name.

### Alert prerequisites and direct identifiers

- NAME, NATIONALITY and GENDER are alert prerequisites: they made the pair a candidate. They are compared in full and shown, but never count as support towards MATCH or PROBABLE_MATCH; at least one other group must support.
- The direct identifiers are a full date of birth (to the day) and a comparable identification. One is usable only when the same one is present on both sides, which means comparable, not equal; otherwise the pair records that no direct identifier is present on both sides.

## Missing, ambiguous and real values

- Only a value whose sole meaning is "no data" is missing; a value with any other content is a value. A value that cannot be a valid form of its field is ambiguous: neither a value nor missing.
- Each kind of field (name, organisation, date, age, gender) has one test of whether a value is real, and every comparison of that field uses it. A value that is not real (a placeholder, a mask, a sentinel date, a label) is missing with a finding: it never agrees, conflicts, supports or blocks.
- Missing or unreadable data becomes a finding, never an invented value. The causes are kept apart (absent, blank, a dash, placeholder text, a format not supported, not parsed), and the findings stay visible to the decision and the explanation.
- A value missing on either side is shown as missing for that side; two valid values that cannot be compared (identifications of another type or country) are not comparable, not missing.
- **User ruling, for every field**: a value that cannot give its field correct and sufficient information is the field not filled in, unless other fields supply it; an empty field, a placeholder, an ambiguous value and an unrecognised word are then one case (not ruled on by the user). **It is built for one field only**, the nationality where it gives [the tax field's jurisdiction](legal-persons.md#the-tax-fields-jurisdiction). Every other field follows the bullets above until a change builds the ruling there.

### Dates

- A date keeps the precision it was written with (year, month or day); a year is never rewritten as a full date, nor a full date as a year.
- A date that cannot be read is unparseable, never a guessed value; a two- or three-digit year without its era is never guessed.
- A date is real only when it is no placeholder date, its year lies in 1800 to 9998, and it does not begin after the analysis date. A date after the analysis date is missing, not suspect.
- The analysis date is the bank's local date, Taipei time, not the UTC date.
- A publication date before 1990 is no publication date.
- Several source dates are all kept, each with its time point and source.

### Identifications

- An identification is comparable only by its type, its issuing country or authority, and its number together; its type must not be a placeholder.
- A number is real, and so comparable, only when it is not a placeholder (one character or one digit repeated, a plain ascending or descending run of digits), not masked, not a date or a label, and has at least four letters or digits. One that is not real is missing for comparison, even when its written form is kept.
- Stricter by type: a Taiwan national ID needs its format and check digit; a registration number at least one digit; a Taiwan resident certificate the format and check digit of either generation (user ruling): since `2021-01-02` one letter, 8 or 9 and eight digits; before, two letters, the second A to D, and eight digits.
- A Taiwan identification type without an issuing country is Taiwan's, unless the country was read as ambiguous. A Profile's identification is of a Taiwan type by its Chinese or English name (身分證, 居留證, National ID) only where its country says Taiwan; the customer's own 證件種類 also where 發照地 is blank.
- The types issued to one natural person are the national ID, the passport and the resident certificate; an entity identification type never identifies a natural person.
- For a person, the same number under any other type (a household card, a membership number, a type kept as written) is LOW support, never UNIQUE and never a direct match; a different number under such a type is still an identification conflict.
- A related party's registration number has the issuing country its own record names, read strictly, never presumed.

### Countries

- Citizenship, residence, the country of an allegation, an identification's issuing country and an address's country are kept apart. Nationality comes only from nationality-labelled fields. The same country in several roles is not independent nationality evidence.
- Only a value that names one country unambiguously is a country; anything else is ambiguous and is not compared.
- A country a deciding rule rests on (an identifier's issuing country, the subject's nationality, the Profile's citizenship) is read strictly: a bracketed code and the text after it must name the same country, or only one of them is written; otherwise there is no country.

## Comparison of fields and periods

- Values from different periods are compared at the same time point; different values from different or unknown periods are uncertain and neutral. A report date or account-opening date is not an employment or residence period.
- Two values from different records or sources are not independent unless their source relationship is known; otherwise the explanation says it is unknown. Several reports of the same event are one piece of evidence.
- Precision is never lowered: a year agreeing is never a full-date agreement.
- **Address**: a different one is never a conflict. Different residence, registration or incident locations are weak evidence and never, alone or as the main reason, push towards NO_MATCH. An event location is not a residential address.
- **Employment** never conflicts: a different employer is not evidence against identity. The same employer is support only over periods that overlap under every reading of the dates as written; an overlap that is only possible is shown and neither supports nor blocks a conclusion. A placeholder organisation is no employer on either side.
- Employment and address are same-period support only when both sides give an explicit attribution and validity period; without them they are uncertain and neutral, with the limitation recorded. As built the comparison gives an address no period, so an address is never support.
- **Other identifiers**: the same one on both sides is LOW support whose nature is unconfirmed; a different one is never a conflict.
- **Relatives and related companies** named on both sides support only with the same relation and an EXACT name.

## Names

- A name is EXACT only when it is the same after normalization, with each relaxation used disclosed: the surname moved to the other end, diacritics folded, controlled variant characters folded. Distinct surnames that look alike are never folded together.
- A masked name, or one holding a character the source could not render, is never EXACT, not even against the same masked form.
- A value that is not a name (a placeholder, digits only, the form of an identification number) is no name: a side left without a name is missing.
- Romanized names that read the same in different romanization systems are PARTIAL, never EXACT. Names in no shared script are not comparable. Otherwise the names are PARTIAL, graded by their similarity.
- A PARTIAL name is never support, a conflict or an alert, whatever the similarity.
- A romanized-only name is never back-converted to Chinese characters; a romanization is a search variant, never a new source name. Names recorded in separate fields are not joined into a full name the source never states. A Chinese–English name relationship is compared only when the source gives both forms for the same person.

### Native-script name conflict

- Romanized names that agree over complete Chinese-character names that differ are evidence of another person. The conflict keeps the NAME status: the romanized names do agree.
- It is recorded only when all hold: the names agree by romanization; both sides have a Han form; every Han form on either side is complete (Han characters only, not masked, not anonymised, no unknown or private character); no customer form may be the same as a Profile form; no two forms are one character apart; at least one customer and one Profile form have the same length.
- Each boundary errs to silence: one masked, partial or mixed-script form anywhere silences the pair. Characters that may be the same (variant forms) only silence the conflict; they never make an agreement.
- It is not a hard conflict and never gives NO_MATCH. It blocks every automatic MATCH and rules out stage 3 rows 3 and 4; beside an agreeing identification the pair stays PROBABLE_MATCH on row 2.
- Agreement in native script adds no support.

## Birth dates

### Birth-date tolerance

The customer's date of birth against the Profile's own date-of-birth field (user ruling: within two years agrees, further apart concludes):

| Customer against the Profile's dates, the best value first | Evidence | Decision |
|---|---|---|
| a value agrees at the precision both sides have | support: HIGH to the day, MEDIUM to the month, LOW to the year | stage 3 by its level |
| none agrees, a value is two years or less away | support at LOW, as a birth year agreeing | stage 3 row 4 where its other conditions hold, else row 5; never row 3 |
| none agrees or is within two years, and one fits [the calendar pattern](#the-calendar-pattern) | neutral, uncertain | stage 3 as with no date-of-birth support, unless another rule decides |
| every value is more than two years away | conflict | [hard conflict](identity-rules.md#hard-conflict-gate): NO_MATCH |
| either side has no date of birth | neutral, missing | no conflict, no support |

- Each value stands for the days it can mean: a full date one day, a year-month its month, a year its year. Two values are more than two years apart only when the later one's first possible day comes after the earlier one's last possible day plus two calendar years; 29 February plus two years is 28 February. A difference that may be two years or less is never a conflict.
- A 民國 date is read as its Western year first; 民國 year 0 is no year.
- A coarser Profile date that a more precise one already covers is dropped before comparison. Of several Profile dates the best agreeing one is used at its own precision; the others are source ambiguity, not a conflict.
- Scattered Profile dates (three or more values, or a span of more than two years): agreeing with one is no rare coincidence, so it is neutral and never support; a conflict with all of them is held at REVIEW by the [source-quality downgrade](identity-rules.md#source-quality-downgrade).
- Within two years is support only in the Profile's own field; a [birth date stated in a source](stated-values.md#birth-date-stated-in-a-source) within two years is neutral.

### The calendar pattern

- Full dates on both sides exactly 11 years apart, either way, on the same month and day are no conflict and stay for review (user ruling): a two-digit 民國 year read as a Western 19yy year gives exactly that error. One Profile date fitting is enough, whatever the others.
- It applies only in the Profile's own date-of-birth field. A year-only or year-month value 11 years off is still a conflict, and so is a day or a year beyond the pattern. The offset is Taiwan's misreading only; other eras come with another country.
- It is never birth-date support: no stage 3 row, no direct name and birth match. It blocks every automatic MATCH: beside an agreeing identification the pair is PROBABLE_MATCH on row 2.
- Opposite genders, the national-ID conflict, an impossible age and a death before birth still conclude beside it. A far birth date stated in attached news does not: the stated-value conflict needs a Profile without a date of birth.

### Birth date stated in the Profile notes

- A birth date the Profile's own notes state for the person, more than two years from the customer's, is a review note that concludes nothing: no rule of the gate, never NO_MATCH. Making it conclude again is the user's decision ([decisions](../decisions/identity.md)). An agreeing notes date adds nothing.
- It blocks every automatic MATCH; otherwise the pair is decided as if the notes stated no birth date: REVIEW on stage 3, or PROBABLE_MATCH on row 2 beside an agreeing identification or other HIGH or UNIQUE support.
- The notes are read for it only when the customer has a birth date, the Profile has none of its own, is a person and has a name in Latin letters.
- It is recorded only when no age a text states is compatible, no birth date a text states agrees (one only within two years hides nothing), and no rule of the gate, validated or pending, fires.
- It is recorded only for a sentence that gives the birth date to the person by a whole name of two words or more; a pronoun, a one-word alias or a label alone gives nothing.
- It is recorded only when nothing in the notes may fit the customer: every birth date any birth sentence holds is more than two years off, no year anywhere in the notes is within two years of the customer's birth year, and the notes state no age.
- The reading that blocks is deliberately generous: when in doubt it reads a birth date and blocks, since its only effect is PROBABLE_MATCH instead of MATCH.
- Notes these rules read but could not read whole (too long, or cut) fail closed: they block every automatic MATCH, since the unread part may state a far birth date.

## Support strength

The level of an agreement follows the chance that it occurs by accident: the rarer, the higher.

| Group | Comparison | Strength |
|---|---|---|
| IDENTITY_DOCUMENT | comparable, equal, a type issued to one natural person | UNIQUE |
| IDENTITY_DOCUMENT | comparable, equal, any other type | LOW |
| DATE_OF_BIRTH | equal to the day on both sides | HIGH |
| DATE_OF_BIRTH | agrees to the month | MEDIUM |
| DATE_OF_BIRTH | the year only agrees; or not equal, within two years | LOW |
| ADDRESS | same period, house-number level | MEDIUM (not reached by the code) |
| ADDRESS | same period, district level only | LOW (not reached by the code) |
| EMPLOYMENT, RELATIONSHIP | explicit, same period | MEDIUM |
| COMPANY_ASSOCIATION | explicit, same period | LOW (user ruling) |
| OTHER_IDENTIFIER | equal, nature unconfirmed | LOW |
| NAME, NATIONALITY, GENDER | any | none: alert prerequisite |

- An age compatible with the customer's and a role plausible in time have no strength: they are not support. What a text states is weaker: [stated values](stated-values.md).
- For a person the strengths are worded 唯一, 高, 中, 低 and 無 (not support), the code beside the word (not ruled on by the user).
