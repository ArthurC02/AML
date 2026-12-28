# Identity rules

The rules by which the system decides whether a screened subject and a candidate Profile are the same person or party, one statement a line or a table row. This is their home: the feature specifications link here instead of restating a rule, and the rulings with their reasons stay in [decisions: identity and identification](../decisions.md#identity-and-identification). How each rule is computed, the values of its replaceable parameters and what has been measured are in [identity adjudication](../feature/identity-adjudication.md), [extraction and normalization](../feature/extraction-and-normalization.md) and the plan documents they link to. The terms are in the [glossary](glossary.md).

## Two questions

- Identity (is the screened subject the Profile's person or party?) and the source condition (does the Profile's condition hold?) are two independent questions, decided separately.
- The two are combined only per pair, by the one [combination matrix](../feature/pipeline-api-and-batch.md#combination-matrix), the same for every list type.
- A Profile can be HIT while identity is REVIEW, and NO_MATCH while its own condition stays HIT.
- The identity decision gives the combination matrix its cell whatever the list type: no list type holds an automatic MATCH or NO_MATCH for human review.

## Outcomes

| Outcome | Meaning |
|---|---|
| `MATCH` | the screened subject is identified as the Profile's person or party; an identification, not a disposition: humans dispose |
| `PROBABLE_MATCH` | internal: ranks first among the pairs left to review; consumers receive REVIEW, which [leans toward MATCH](screening-and-sources.md#leaning-of-a-review) only on a unique identifier or strong support with no strong counter-evidence |
| `REVIEW` | the evidence concludes neither way; the remainder, not the default |
| `NO_MATCH` | the screened subject is not the Profile's person or party |

- The rules exist to conclude MATCH or NO_MATCH wherever the evidence allows.
- MATCH is concluded only by a [direct match](#direct-matches) or by the [match weight](#match-weight) at stage 3 under its guards.
- NO_MATCH is concluded only by a validated rule of the [hard conflict gate](#hard-conflict-gate) that no downgrade holds, or by the [match weight](#match-weight) at stage 3 under its guards.
- A missing value never counts against a pair.

## What decides and what does not

- The identity decision comes from explicit, deterministic rules: the same inputs under the same rules give the same decision.
- No model's verdict is the identity decision, a score or one of its items. A model may only read fields and facts from text; what it reads enters a rule as an input, and the rule fixes what it is worth.
- A missing model answer stays missing and counts for nothing.
- No score decides identity: the [evidence score](../feature/scoring-rule.md) describes a pair's evidence beside the decision; it concludes, holds and ranks no pair.
- Retrieval scores (word ranking, displayed similarity) rank candidates only; they are not identity evidence and not identity probabilities.
- Similarity values only grade a PARTIAL agreement within one evidence group; they are never summed across groups or turned into a likelihood.
- No identity outcome is a probability, and none is shown as one.

## Candidates and Profiles

- All alerts on the same Profile are one candidate; aliases and repeated rows do not add candidates.
- Profiles that describe the same person are merged when the list is built, never per Case.
- A merge needs a shared direct identifier (the same identification of a known type, issuing country and comparable number, compared as the [direct identification match](#direct-identification-match) compares them) or a link the source records as the same person; name similarity alone never merges.
- An identification of a free-text type, an unknown type or country, or a number the identification comparison refuses gives no merge.
- Merged Profiles keep their own ids and sources, so every value stays traceable, and every accepted link keeps its own basis.
- A would-be group (all Profiles the links join) in which any two members contradict each other (opposite genders, or no agreeing date of birth) merges nothing: every link in it is refused and the group is reported for a person to resolve; no member merges through or around the contradicting ones.
- A would-be group larger than the group-size limit merges nothing either; its links are refused for a person to resolve. The limit's value: [Profile-level deduplication](../feature/identity-adjudication.md#profile-level-deduplication).
- Merges do not depend on the order of the input.
- A candidate the system found in the list itself is decided by the same rules as one from the bank's candidate table.
- A natural person found through an entity identification (a registration or IMO number) stays REVIEW against a record that is not a Person record: an entity identification does not identify a natural person.
- Against a Person record the route of retrieval does not fix the decision: an agreeing registration or IMO number is LOW identification support, and other evidence can give PROBABLE_MATCH (stage 3 rows 3 or 4) or MATCH by the [match weight](#match-weight) under its guards (user, 2026-12-09).

## The screened subject

- Each pair compares one screened subject, the customer or one related party, with one Profile.
- Every comparison, nationality test and age calculation uses that subject's own data; a related-party pair never borrows the customer's date of birth, name or occupation.
- When the pair is on a related party, the account holder's data is case context and never evidence for the pair.
- A customer or related party is a natural person only when its party type is missing, blank, or written wholly in the closed natural-person vocabulary; any other value makes it a legal person or group. The vocabulary: [evidence groups](../feature/identity-adjudication.md#evidence-groups).
- A legal person is affirmatively one only when its party type is written in the legal-person vocabulary; a type neither vocabulary reads (a sole proprietor, for instance) is neither compared as a person nor concludes on a registration number.
- A ship is a subject whose party type names a ship.

## Kinds of record

- A Profile is a Person record, an organisation record, a vessel record, or none of these, by its record type.
- Only a Person record is compared by the person rules: the direct identification match, the direct name and birth match, the direct identification and birth match, the hard conflict gate's person rules and the match weight.
- Every record that is not a Person record is decided by the [entity decision](#legal-persons-organisations-and-ships).
- A record that is none of the three takes the entity decision but is neither an organisation nor a vessel, so no entity identifier concludes MATCH on it.
- A record is never both an organisation and a vessel.

## Evidence

- Evidence is grouped by the identity dimension it bears on: NAME, DATE_OF_BIRTH, GENDER, NATIONALITY, IDENTITY_DOCUMENT, ADDRESS, RELATIONSHIP, EMPLOYMENT, COMPANY_ASSOCIATION, STATED_AGE, STATED_BIRTH_DATE, STATED_GENDER, TEMPORAL_ROLE, OTHER_IDENTIFIER and ENTITY_IDENTIFIER.
- Correlated measures of one dimension are one group: aliases, former names, maiden names and transliterations are compared inside NAME, not as extra groups.
- These groups describe natural persons; an organisation or vessel record uses ENTITY_IDENTIFIER, the names and the senior managers instead.
- Reference numbers and other labelled identifiers that are not identity documents are OTHER_IDENTIFIER; they keep their source label and never become IDENTITY_DOCUMENT evidence, however much they look like one, even when a reference number passes a national-ID check.
- Customer number, tax number, Profile id and identity-document number are never treated as one because their strings match.
- Photos are not evidence: appearance is never used to support or oppose identity, nor to estimate age, nationality, gender or name.

### Alert prerequisites and direct identifiers

- NAME, NATIONALITY and GENDER are alert prerequisites: they are what made the pair a candidate.
- The prerequisites are compared in full and shown, but never count as support towards MATCH or PROBABLE_MATCH; at least one other group must support.
- The direct identifiers are a full date of birth (to the day) and a comparable identification.
- A direct identifier is usable only when the same one is present on both sides; otherwise the pair records that no direct identifier is present on both sides. Present on both sides means comparable, not equal.

## Missing, ambiguous and real values

- Only a value whose sole meaning is "no data" is missing; a value with any other content is a value.
- A value that cannot be a valid form of its field is ambiguous: neither a value nor missing.
- Each kind of field has one test of whether a value is real (a name, an organisation, a date, an age, a gender), and every comparison of that field uses it.
- A value that is not real (a placeholder, a mask, a sentinel date, a label) is missing with a finding: it never agrees, conflicts, supports or blocks.
- **A value that cannot give its field correct and sufficient information is the field not filled in, unless other fields supply it** (user, 2026-12-21: 「只要輸入的內容，無法提供該欄位正確且足夠的資訊，都是採用相同邏輯：若其他欄位的資訊無法覆蓋或是提供，則視為該欄位沒有填寫。」): an empty field, a placeholder, an ambiguous value and an unrecognised word are one case (the Claude session's reading of the ruling's scope, 2026-12-21). The ruling is recorded for every field; today it is built for one only, the nationality where it gives [the tax field's jurisdiction](#direct-entity-identifier-match). Every other field keeps the behaviour these bullets describe until a change builds the ruling there: an ambiguous value is still neither a value nor missing.
- Missing or unreadable data becomes a finding (missing, blank, placeholder, ambiguous, unparseable), never an invented value.
- The causes of "no data" are kept apart: a field absent, a field blank, a dash, placeholder text, a format not supported, a value that could not be parsed.
- A value missing on either side is shown as missing for that side; two valid values that cannot be compared (identifications of another type or country) are not comparable, not missing.
- Findings stay visible to the decision and to the explanation.

### Dates

- A date keeps the precision it was written with (year, month or day); a year is never rewritten as a full date, nor a full date as a year.
- A date that cannot be read is unparseable, never a guessed value; a two- or three-digit year without its era is never guessed.
- A date is real only when it is no placeholder date, its year lies in 1800 to 9998, and it does not begin after the analysis date.
- A date after the analysis date is missing, not suspect.
- The analysis date is the bank's local date, Taipei time, not the UTC date.
- A publication date before 1990 is no publication date.
- Several source dates are all kept, each with its time point and source.

### Identifications

- An identification is comparable only by its type, its issuing country or authority, and its number together.
- A number is comparable only when it is a real number: not a placeholder (one character or one digit repeated, a plain ascending or descending run of digits), not masked, not a date or a label, and at least four letters or digits.
- A Taiwan national ID is a real number only with its format and check digit; a registration number only with at least one digit.
- A Taiwan resident certificate number is a real number only with the format and check digit of either generation (user, 2026-12-28): one letter, 8 or 9 and eight digits since 2021-01-02; before, two letters, the second A to D, and eight digits.
- A number that is not real is missing for comparison, even when its written form is kept.
- An identification's type must not be a placeholder.
- A Taiwan identification type without an issuing country is Taiwan's, unless the country was read as ambiguous.
- A Profile's identification is of a Taiwan type by its Chinese or English name (身分證, 居留證, National ID) only where its country says Taiwan; the customer's own 證件種類 also where 發照地 is blank.
- The types issued to one natural person are the national ID, the passport and the resident certificate; an entity identification type never identifies a natural person.
- For a person, the same number under any other type (a household card, a membership number, a type kept as written) is LOW support and never UNIQUE, so never a direct match; a different number under such a type is still an identification conflict.
- A related party's registration number has the issuing country its own record names, read strictly, never presumed.
- When the comparable details of an identification are given: [identifications](../feature/extraction-and-normalization.md#identifications).

### Countries

- Citizenship, residence, the country of an allegation, an identification's issuing country and an address's country are kept apart.
- Nationality comes only from nationality-labelled fields; a residence or allegation country is not nationality.
- The same country seen in several roles is not independent nationality evidence.
- Only a value that names one country unambiguously is a country; anything else is ambiguous and does not enter comparison.
- A country a deciding rule rests on (an identifier's issuing country, the subject's nationality, the Profile's citizenship) is read strictly: a bracketed code and the text after it must name the same country, or only one of them is written; otherwise there is no country.

## Comparison rules

- Values from different periods are compared at the same time point; different values from different or unknown periods are uncertain and neutral.
- Employment and address count as same-period support only when both sides give an explicit attribution and validity period; without them they are uncertain and neutral, with the limitation recorded.
- Different residence, registration or incident locations are weak evidence and can never alone, or as the main reason, push towards NO_MATCH.
- An event location is not a residential address; a report date or account-opening date is not an employment or residence period.
- Two values from different records or sources are not independent unless their source relationship is known; otherwise the explanation says the relationship is unknown.
- Several reports of the same event are one piece of evidence.
- Precision is never lowered: a year agreeing is never a full-date agreement.
- A different employer is not evidence against identity: employment never conflicts.
- The same employer counts as support only over periods that overlap under every reading of the dates as written; an overlap that is only possible is shown and neither supports nor blocks a conclusion. A placeholder organisation is no employer on either side.
- A different address is never a conflict of identity.
- The same other identifier on both sides is LOW support whose nature is unconfirmed; a different one is never a conflict.
- Relatives and related companies named on both sides support only with the same relation and an EXACT name.

## Names

- A name is EXACT only when it is the same after normalization, with each relaxation used disclosed: the surname moved to the other end, diacritics folded, controlled variant characters folded.
- Distinct surnames that look alike are never folded together.
- A masked name, or one holding a character the source could not render, is never EXACT, not even against the same masked form.
- A value that is not a name (a placeholder, digits only, the form of an identification number) is no name: a side left without a name is missing, never EXACT.
- Romanized names that read the same in different romanization systems are PARTIAL, never EXACT.
- Names in no shared script are not comparable.
- Otherwise the names are PARTIAL, graded by their similarity.
- A PARTIAL name is never support, a conflict or an alert, whatever the similarity.
- A romanized-only name is never back-converted to Chinese characters; a romanization is a search variant, never a new source name.
- Names recorded in separate fields are not joined into a full name the source never states.
- A Chinese–English name relationship is compared only when the source gives both forms for the same person.

### Native-script name conflict

- Romanized names that agree over complete Chinese-character names that differ are evidence of another person: the native-script name conflict.
- It is recorded only when the names agree by romanization, both sides have a Han form, every Han form on either side is complete (Han characters only, not masked, not anonymised, no unknown or private character), no customer form may be the same as a Profile form, no two forms are one character apart, and at least one customer and one Profile form have the same length.
- Characters that may be the same (variant forms) only silence the conflict; they never make an agreement.
- Each boundary errs to silence: one masked, partial or mixed-script form anywhere silences the pair.
- The conflict keeps the NAME status: the romanized names do agree.
- It rules out stage 3 rows 3 and 4; rows 1 and 2 keep their place, so beside an agreeing identification the pair stays PROBABLE_MATCH.
- It is not a hard conflict and never gives NO_MATCH.
- It blocks every automatic MATCH: the direct matches and the match weight.
- Agreement in native script adds no support.

## Birth dates

### Birth-date tolerance

The customer's date of birth against the Profile's own date-of-birth field (user, 2026-11-27: birth dates within two years agree, further apart conclude):

| Customer against the Profile's dates of birth (the best value first) | Evidence | Decision |
|---|---|---|
| a value agrees at the precision both sides have | support at that level: HIGH to the day, MEDIUM to the month, LOW to the year | stage 3 by its level |
| none agrees, a value is two years or less away | support at the weakest level, LOW, as a birth year agreeing | stage 3 like a birth year: row 4 with every prerequisite EXACT and nothing unsettled in IDENTITY_DOCUMENT or EMPLOYMENT, else row 5; never row 3 |
| none agrees or is within two years; both are full dates and a Profile value has the customer's month and day with the year exactly 11 apart, either way (the calendar pattern) | neutral, uncertain: no support, no conflict | no hard conflict from the date of birth; stage 3 as with no date-of-birth support, unless another rule decides |
| every value is more than two years away | conflict | [hard conflict](#hard-conflict-gate), validated: NO_MATCH |
| either side has no date of birth | neutral, missing | no conflict, no support |

- Each value stands for the days it can mean: a full date one day, a year-month its month, a year its year.
- Two values are more than two years apart only when the later one's first possible day comes after the earlier one's last possible day plus two calendar years; 29 February plus two years is 28 February.
- A difference that may be two years or less is never a conflict.
- A 民國 date is read as its Western year first; 民國 year 0 is no year.
- A coarser Profile date of birth that a more precise one already covers is dropped before comparison.
- When the Profile lists several dates of birth, the best agreeing one is used at its own precision; the others are source ambiguity, not a conflict.
- A conflict needs every Profile date of birth to be more than two years from the customer's.
- Agreeing with one of many or scattered Profile dates of birth (three or more values, or a span of more than two years) is no rare coincidence: it is neutral and never support.
- A conflict with all of scattered Profile dates of birth is held at REVIEW by the source-quality downgrade.
- Within two years counts as support only in the Profile's own date-of-birth field; a birth date stated in a source within two years is [neutral](#birth-date-stated-in-a-source).

### The calendar pattern

- Full dates exactly 11 years apart on the same month and day are no conflict and stay for review (user, 2026-12-03): a two-digit 民國 year read as a Western 19yy year gives exactly that error.
- It applies only to full dates on both sides in the Profile's own date-of-birth field; a year-only or year-month value 11 years off is still a conflict, and so is a day or a year beyond the pattern.
- One Profile date fitting the pattern is enough, whatever the others.
- The offsets the pattern reads are Taiwan's two-digit 民國 misreading only; other eras come with another country.
- It is never birth-date support: no stage 3 row, no direct name and birth match.
- It blocks every automatic MATCH: beside an agreeing identification the pair is PROBABLE_MATCH on row 2, never MATCH.
- Opposite genders, the national-ID conflict, an impossible age and a death before birth still conclude beside it.
- A far birth date stated in attached news does not conclude beside it: the stated-value conflict needs a Profile without a date of birth of its own.

### Birth date stated in the Profile notes

- A birth date the Profile's own notes state for the person, more than two years from the customer's, is a review note that concludes nothing: it is no rule of the gate and never gives NO_MATCH.
- It blocks every automatic MATCH: the direct matches and the match weight.
- It is recorded only when the customer has a birth date, the Profile has none of its own and is a person, no age a text states is compatible and no birth date it states agrees (one only within two years hides nothing), and no rule of the gate, validated or pending, fires.
- It is recorded only for a sentence that gives the birth date to the person by a whole name of two words or more; a pronoun, a one-word alias or a label alone gives nothing.
- It is recorded only when nothing in the notes may fit the customer: every birth date any birth sentence holds is more than two years off, no year anywhere in the notes is within two years of the customer's birth year, and the notes state no age.
- The reading that blocks is deliberately generous: when in doubt it reads a birth date and blocks, since its only effect is PROBABLE_MATCH instead of MATCH.
- Notes these rules read but could not read whole (too long to read, or cut) fail closed: they block every automatic MATCH, since the unread part may state a far birth date.
- These rules read the notes only for a Profile without a birth date of its own, against a customer with one, and a Profile with a name in Latin letters.
- With the note the pair is decided as if the notes stated no birth date: REVIEW on stage 3, or PROBABLE_MATCH on row 2 beside an agreeing identification or other HIGH or UNIQUE support, never MATCH.
- An agreeing notes date adds nothing.
- Restoring it as a conclusion is the user's decision ([decisions](../decisions.md#identity-and-identification)).

## Values stated in a source

- An age, birth date or gender written next to a person's name in attached news or on a received page is evidence, but it is the person's only by standing next to the name, so it weighs less than a Profile field.
- Its agreement is at most MEDIUM, scaled by the source's reliability, and it is never a direct identifier.
- It does not count twice when the Profile's own field says the same.
- A difference is a soft conflict that never takes a pair below REVIEW, save the [two-year conflict on stated values](#two-year-conflict-on-stated-values).
- A stated birth date, gender or age that differs from the customer's blocks every automatic MATCH: the direct matches and the match weight. A birth date within two years is neutral and blocks nothing: in attached news when every stated date is that near, on a received page or a judgment when one is (user, 2026-12-28: 「之前有說過相差兩年內可以視為同一人」).
- The values are read by fixed rules, not by a model, beside a mention of a Profile name form by the rule of [age stated in a source](#age-stated-in-a-source), in either case (JOHN SMITH（1980年1月1日生）); a form an apostrophe-like mark touches is read but never concludes (O'Connor for Connor, 'John Smith'（男，1980年1月1日生）), one in quotation marks is read as the bare one (「John Smith」（男，1980年1月1日生）), and a shorter form inside an occurrence that is no mention is read as itself (Smith in McJohn Smith gives the loose values, no full-form value, Smith being one word); the full forms are read where the mention set over all the Profile's names keeps them.
- A place in a text, in either script, is a searched name exactly when the [name comparison](#names) calls the two the same name and the text does not also hold the searched name itself in other characters: 张文华 is 張文華, 後文華 is not 后文華, and 鍾大明 beside 鐘大明 is somebody else (user, 2026-12-27).
- A nationality or residence written next to the name is shown and never compared.
- A stated value concludes only from a complete read: a reader that stopped at one of its bounds may have left a compatible value unread, so then its values block like any, but never conclude.
- An agreeing identification outranks what a text states: with UNIQUE support a stated birth date or age that differs does not make row 1 nor the hard conflict; the pair is row 2, the difference recorded alongside.

### Age stated in a source

- Only an age explicitly stated for a named person counts, read adjacent to the Profile person's name in the same sentence.
- An age needs its unit and lies from 1 to 120; a number without its unit, a range or a statistic is no stated age; an approximation or a threshold of one number is an uncertain one, as below.
- The age belongs to the person the sentence refers to, never by default to the Profile's person; a list of names and ages (分別) pairs nobody with an age.
- Ages are compared at the same time point: the one the source states, else the report date. Today's age is never compared with an old report.
- The comparison needs a full customer date of birth and a report date; otherwise the age is not comparable.
- The report date of attached news is its published date; of a received page, the publication date the page states. A page without one, or dated only by its update date, has no report date, and its ages are not comparable.
- An age stated as the age when the reported event happened (時年 before it, or 時 after its unit: 45歲時) is never compared with the report date and is not comparable.
- An age is read only in a closed form beside the name. After the name: an optional bracket or comma, an optional gender item, 男 or 女 with a comma or 、 after it (男，), or without one where white space or an opener stands before it (張文華 男 45歲 and 張文華（男45歲） are 45; 張文華男45歲 is no closed form, as 歐陽勝 in 歐陽勝男今年45歲 would read another person's age; 9 of 9 such occurrences were written with white space, 0 without, and 0 of 161 four-character names end in 男 or 女, development news 2026-12-19; 男子 and 男友 are none), an optional 今年 or 現年, the number (Arabic or Chinese numerals) and its unit (歲 or 岁; 足歲, 周歲 and 週歲 mean 歲), then a bracket, opening or closing, a clause mark (，,、；;！？!?) or the sentence's or a line's end (張文華（45歲）, 張文華（男，44歲）, 張文華，45歲，, 張文華 男 45歲(住臺北市); the opening bracket made 7 of 25 labelled full-form ages certain, 0 of another person, development news 2026-12-19); 的 after the unit is no end, whatever noun follows. Not guarded: 的 after the bracket that follows the age (張文華，30歲（無業）的共犯 reads 30 as 張文華's; of 14 ages followed by a bracket in that news, 0 have 的 after it). Before the name: the number and its unit starting a clause, an optional 的, then the name (45歲的張文華); white space skipped, a clause starts only at the sentence's start, clause punctuation, an opening bracket, or a word that joins no numbers (no numeral, none of 至到和或及與跟歲岁) and is a role word or a safe preceder of a whole name, so a number after any other symbol, a numeral, a unit, a range or choice word, 、 or a decimal point is no closed form (30歲及40歲的, 2.5歲的, ＞30歲的, ≈30歲的, 約45歲的, 找不到25歲的). English: Name, aged N, then a comma (, ，), a semicolon, a full stop, a closing bracket () ）) or the end (a decimal point is no end: aged 3.5 months; Chang Wen-hua, aged 45，was indicted is 45); Name (aged N); Name, N years old, ended the same way; N-year-old Name (any dash in -year-old), where N starts a clause as above and the word before it is none of to, or, and, through, thru, about, nearly, almost, over, under, around, approximately, roughly, least, than, circa, some, approx (30-40-year-old, 30 / 40-year-old, ~30-year-old, approx. 30-year-old, over-30-year-old are no closed form). An age followed by 的 and a noun (張文華，30歲的李四, 張文華，45歲的被告) may be that noun's: it is no closed form.
- An age N at the report date stands for the births it allows; it is compatible when those births are within two years of the customer's full date of birth, as for birth dates, and different when they are more than two years from it.
- A compatible age is not support.
- An age read next to a mention that is not a whole name on its open side is uncertain: it may be another person's.
- Every age read in every item, certain or uncertain, next to any of the Profile's name forms, counts; the outcome depends neither on their order in the text nor on the order of the name forms.
- One far age read, certain or uncertain, blocks every automatic MATCH.
- The stated-value conflict needs at least one certain far age read next to a full name form, and no compatible age of any kind anywhere.
- So an uncertain far age alone, or a far age beside a compatible one, ends at REVIEW (PROBABLE_MATCH beside an agreeing identification), never MATCH, never NO_MATCH.
- Any age marker (歲, 岁, age, aged, year-old, years old, y/o, months, weeks or days old, a decade such as 40s) in a sentence that names the Profile person, left unread by the closed forms, is an age the text states that the rules did not read. The stated-value conflict never concludes on a text that holds one, wherever it stands in the sentence and whatever its number.
- Such an unread age close to a Profile name form gives uncertain ages, each number of the expression its own age, ranges included (1. 60歲, 30或40歲, aged 20 and 60, the parts of a date before the age: every number apart, a four-digit year none; 30至40歲 is 30 and 40, aged 40 to 50 is 40 and 50): no two numbers ever join, since a join could make a far age compatible while a separate number can only block. A customer strictly inside a written range therefore differs from both ends and ends at REVIEW (PROBABLE_MATCH beside an agreeing identification). A number that does not parse or is no age (五六十歲, 150歲, 0歲) drops only itself; the other numbers of the expression, an earlier unit it crosses included (25歲或五六十歲 is 25), still count. A decimal's fraction is dropped (2.5歲 is 2; 1. 60歲 is 1 and 60). 多, 餘, 余, 幾 and 數 reach nine further only directly after the number (40多歲, 40餘歲, 十幾歲, 十數歲, 四十幾歲), as does a plus, + or ＋, between the number and the unit (60+歲 is 60 to 69), and the widened span never passes 120 (115多歲 is 115 to 120); nothing before a number widens it (最多38歲, 至多35歲, 其餘38歲, 多數38歲, 全數十八歲 are 38, 35, 38, 38, 18; 幾十歲 and 數十歲 are 10); in his 40s is 40 to 49. Each age is far when the customer's births lie more than two years outside its births: one far age blocks every automatic MATCH; otherwise it holds the pair open; it never concludes. An event age (時年 before a number, 時 after its unit) drops only its own number, the others of the expression still count (25歲或45歲時 is 25, 時年30歲及40歲 is 40); an age in months, weeks or days gives none (3-month-old).
- Which numbers of a sentence belong together follows one rule, the same in every form (before or after the name, before years old, y/o or -year-old, after age or aged, Arabic or Chinese numerals around an English or a Chinese marker):
  - A number is a run of digits, with a decimal fraction if one follows (45.5 is one number, 45), or a run of Chinese numerals (四十五, 廿二, 五六十). When in doubt a number is a number: a single numeral is no number only as a weekday, 一 to 六 directly after 週, 周, 星期 or 禮拜 (上週三, 星期五, 禮拜六), or as a part, 一 directly after 之 (主嫌之一); never when that word lies inside a name mention (李明之五歲左右 is 5; 林文周八多歲 is 8 to 17), never when an age unit follows it, after white space, a vague word, a plus or 足周週 at most (之五歲 is 5), and after any other word it is one (被告王一，四十五歲 is 1 and 45; 被告周八，60歲 is 8 and 60; 涉案之五，60歲 is 5 and 60; 年約三、五歲 is 3 and 5; 約五多歲 is 5 to 14). The numerals inside a name mention of the Profile are no numbers, so no chain enters a name (張正一，45歲 and 林文九, 45 years old read 45 certain). For the numbers and the reach, a Latin name form touching a Latin letter on its Latin side (Ou in about, An in than, Ro in around; Latin Extended Additional, as in Nguyễn, included) is no mention, while one beside a Chinese character stays one (被告John Smith年約60歲 is 60, uncertain), and neither is a single word written entirely in lower case (to in up to, more, an, no, so, in, he), since names are written capitalised; so a sentence naming the Profile only by such a word names nobody (Chang Wen-hua, aged 45, said he was innocent gives a Profile He Wen-hua no age); otherwise a mention decides nothing but the reach: a short alias inside a link word leaves the link (An Wen-hua, aged 45 and 60 is 45 and 60, uncertain; Ou Wen-hua, aged about 60 is 60, uncertain; To Wen-hua, aged up to 60 is 60, uncertain). The limits: a capitalised word that equals an alias is a mention and bounds the reach, the chains staying whole (45 TO 60 beside a Profile named To; in an all-capitals text, AGED UP TO 60 beside a Profile To loses 60); and a single-word name written in lower case in the text is not taken as a mention (chang, aged 45 gives a Profile Chang Wen-hua no age). The closed forms read beside a mention only, by the same rule (said he, aged 45 and Ryan, aged 45 give Profiles He Wen-hua and An Wen-hua no age, and the item is read completely), and a full name form beside Chinese characters is one (60歲的Chang Wen-hua is 60, certain, by the full form). Every reader of a stated value (ages, identifiers, the child role, the digest's people) asks one mention set: an occurrence that is no mention silences nothing, and a value belongs only to the mention with exactly the span of the form that read it (45-year-old Chang Wen-Huason is 45 for a Profile Chang Wen-Hua with the alias Chang, by the alias alone, never a full-form value; 45-year-old Chen and his partner is 45 by the alias Chen for a Profile Chen An; man Chen An, aged 45 is 45 for a Profile An Chen and Chen An, an Chen inside man holding nothing of it), and of overlapping mentions the longer alone is kept, two as long both (He spoke to An Li reads both to An and An Li), also where the kept one is uncertain (45-year-old Chang Wen-hua-Lin is 45, uncertain; with forms Chang Wen and Wen-hua, Chang Wen-hua, aged 45 is read by Chang Wen alone, which -hua joins: 45, uncertain). One stated number is one age, since the forms are compared once each, whatever their case, and only the kept occurrence is read (45-year-old Ou Wen-hua with the alias Ou is 45 once; Chang Wen-hua and CHANG WEN-HUA read 45 once); two numbers of equal value stay two.
  - Two neighbouring numbers are linked when nothing stands between them but link material: white space, a comma (, ， 、), a hyphen, minus or dash (- ‐ ‑ ‒ – — ― − －), a tilde (～ 〜 ~), a slash (/ ／), an ampersand (& ＆), the words to, or, and, through and thru, and 至 到 和 或 及 與 跟, in any number and order (45, & 60; 45, and 60; 45–to–60; 四十五至to六十). There is no distance limit: link material alone is the bound (aged 45, and or and or and or 60 links). Linking is transitive: the numbers form a chain, and what follows the last number does not matter (aged 45, 60 respectively; 60, 45 years old; 60、45-year-old). A plus is no link: after a number it widens it.
  - Every number of a chain of two or more is uncertain: a closed form whose number is in a chain is not read as certain, the item is not read completely, and every number of the chain that is an age (1 to 120) is an uncertain age, whichever marker, script or side reads it (aged 45, 六十 is 45 and 60; 張文華（四十五，五十，五十五，六十歲） is all four). A number of the chain that is no age (0, 150, 五六十) gives nothing itself, but it still links and the chain runs on across it (aged 45, 150 and 60 is 45 and 60; 五六十，六十歲的 is 60, uncertain).
  - Only two things link nothing, each as narrow as it can be. A four-digit year from 1900 to 2100, the four digits alone and touching no other digit: it gives no age, links nothing and ends a chain, while the other parts of a date beside it are numbers (aged 30, through 2025 and aged 45, 2024-05-01 read 30 and 45 certain, since the year stands next to the age; aged 45, 05/01/2024 is 45, 5 and 1; aged 60—2024 is 60, uncertain; aged 45, 2024—60 is 45 certain, 60 having no marker of its own). The walk from a Chinese unit stops at a year (22-2024-60歲 is 60). An unread English marker reads every number on its side within its reach, years and durations aside, and the whole of their chains (age (2024) 60 is 60; aged as of 2024-05-01: 60 is 5, 1 and 60); when the number nearest it on its side, years aside, is a duration, it states an age in months, weeks or days and gives no age at all (aged 3 months, faced 5 counts and aged 60 days, faced 5 counts give none); the limit: a duration standing between the marker and an age in years hides it (age 6 months ago: 60 gives none). And a duration: a number directly followed by white space or by one hyphen (- ‐ ‑) with no space around it, then a month, week or day unit (6 months, 6-month, 90 days, 3.5 months): it gives no age and makes no neighbour uncertain (aged 60, to 6 months in prison is 60 certain; aged 3 months and aged 60 days after his arrest give no age, the marker staying unread; aged 3 to 5 months is 3, uncertain). A dash that is no hyphen, or one with spaces, is no duration: aged 60—days after his arrest and aged 60 — days after his arrest are 60, uncertain.
  - The accepted cost: any other number joined to an age by link material alone makes it uncertain: a count (aged 45, to 10 years in prison is 45 and 10; aged 45 & 10 others), a date part (5/20，45歲; On May 20, 45-year-old; March. 25, 30-year-old; 2026-03-01 — 60-year-old is 3, 1 and 60), a clock time (14:30，45歲), a sub-article ending in a digit (第339條之4，45歲), an amount's digits ($1,050, 45-year-old), a numeral clause (百分之二十，45歲; 排名第十，四十五歲; 犯罪事實一，45歲). It holds a MATCH back to REVIEW and never concludes, which is preferred to a wrong conclusion. A word between keeps the age certain (aged 45, sentenced to 10 years; 判刑10年，45歲的張文華; 罰金三十萬元，四十五歲的).
  - The reading's limits: a neighbour with any other word or a bracket between (aged 45 or so, 60; aged 45 (60)) or across a sentence end is not linked: a closed form reads the nearer age alone as certain, and an unread English marker reads both, uncertain, when the neighbour is within its reach (aged 45 or so, 60 and aged 45 (60) are 45 and 60, uncertain, since no closed form reads them). An expression is read only within reach of a mention, measured from its chain's nearest number, so a year or other numbers standing between the name and the age can put it out of reach.

### Birth date stated in a source

| What the text states against the customer | The Profile's own date of birth | Evidence |
|---|---|---|
| a stated date agrees | not support | support one level below a Profile field: MEDIUM for a full date on both sides, else LOW |
| a stated date agrees | support | neutral: the same fact told twice is one piece of evidence |
| a stated date agrees, but the stated dates are scattered (three or more, or over two years apart) | any | neutral: several people written the same way |
| no stated date agrees, none further than two years off | any | neutral: no support and no difference |
| no stated date agrees | not support | conflict, stage 3 row 1, REVIEW; every one more than two years off and no Profile date of birth: the [two-year conflict](#two-year-conflict-on-stated-values) |
| no stated date agrees | support | neutral, uncertain: two sources disagree with each other, not with the customer |
| the customer has no birth date | any | neutral, the customer's side missing |

- A stated birth date agrees only when equal at its precision.
- A Profile date of birth within two years of the customer's counts as the Profile's date of birth agreeing here: the same fact told twice.
- A year under 1000 is a 民國 year, with or without 民國; 民國 year 0 is no year; the precision is kept as written.
- A stated birth date never satisfies row 4, which needs the Profile's own date of birth, and its MEDIUM is below the HIGH row 3 needs.
- A coarser stated date that a more precise one covers is dropped.
- A stated date read next to a mention that is not whole on its open side is uncertain: it counts like any, but never grounds the stated-value conflict.

### Gender stated in a source

Read only when the customer has a gender and exactly one gender stands next to the names.

| What the text states against the customer | The Profile's own gender | Evidence |
|---|---|---|
| same | any | neutral; shown, never support |
| different | missing | conflict: rules out rows 3 and 4; never concludes |
| different | different | conflict, as above; the gate's [opposite genders](#opposite-genders) on the Profile's field decides the pair |
| different | same as the customer | neutral, uncertain: two sources disagree |

### When the sources disagree

- Where the Profile's own birth date or gender agrees with the customer and the text next to the name says otherwise, the decision stands on the Profile's fields, and the pair is marked as carrying attached news that disagrees with the Profile, whatever its result.
- Such a PROBABLE_MATCH is reviewed at NORMAL priority instead of HIGH; a raised Sanction condition keeps HIGH.

### Several items

- Every attached item is read; with one item the rules reduce to the single-item rules.
- Every age read in every item, each at its item's report date, is one reading: a far age anywhere blocks every automatic MATCH; a compatible age in any item keeps the pair from closing.
- The stated birth dates and genders of all items are one reading, as if written in one item; two different genders across items give no gender reading.
- The two-year conflict keeps its meaning across items: at least one value compared, and every compared value, in every item, more than two years off; one near item beside one far item never concludes; an item whose value is not compared neither blocks nor concludes.
- One qualifying item gives the [implausible-age hint](#implausible-age-at-a-dated-document), whatever the others say.

### Two-year conflict on stated values

What attached news of a list Profile, or a received page, states next to the name, against the customer's date of birth, concludes on the different-person side only (user, 2026-11-27):

| What the text states | Evidence | Decision |
|---|---|---|
| every comparable value (each stated birth date; the age at the report date) more than two years off, the Profile with no date of birth of its own and no HIGH or UNIQUE support | the values' own differences | hard conflict, the stated-value conflict: NO_MATCH |
| the same, but the Profile has a date of birth (which, reaching the check, agrees with the customer's exactly or within two years) | the values' own rules: the age a conflict, the birth date neutral | stage 3: the text may be about someone else |
| the same, but HIGH or UNIQUE support for the pair | the values' own rules | stage 3 row 2, the difference recorded alongside |
| a birth date not equal but within two years | neutral; in attached news beside a date further off: a conflict, row 1 | stage 3; blocks the conflict |
| an age compatible, or an equal birth date | the values' own rules | stage 3; blocks the conflict |
| an age not comparable, or no customer date of birth | not compared | nothing changes |

- A stated birth date is compared as a Profile date of birth is, at its precision; with either date coarser than a day the age is not compared, so it never concludes.
- Every comparable value must be off; a value not compared does not block.
- A court judgment's stated values are compared and conclude as a received page's, the same comparison for every public document (*briefing*, 2026-12-25; the user's ruling covers attached news and received pages).
- Only a value read next to a full name form concludes: a Chinese-character form of three characters or more that names somebody, or a form without Chinese characters of at least two words parted by white space that each hold two different letters or more (one word, Smith or Wen-hua, and an initial or a letter mask, J. Smith, Chen X, John XXX, are aliases: read, they may block, they never conclude, so a Profile without a full form never concludes from a stated value; not guarded, each counted in [names in a text, measured](../plan/poc-delivery-plan.md#names-in-a-text-measured): a title before a surname, Mr. Smith, counts as a full form, and a two-word form inside a longer different name with white space between is read as the form, Michael Smith in John Michael Smith, Chang Wen in Chang Wen Huason beside a Profile Chang Wen Hua, the twin of a three-character name inside a four-character one) standing as a whole word for a stated birth date (no letter of any script, digit, hyphen, apostrophe-like mark or combining mark beside it, deliberately stricter than for an age; a listed boundary, quotation marks included, bounds it: 被告「John Smith」（1980年1月1日生） concludes, 被告John Smith（1980年1月1日生） does not), and for a stated age a mention (no Latin letter touching it, not one lower-case word: [age stated in a source](#age-stated-in-a-source)) whole on the side away from the age (60歲的Chang Wen-hua, 被告Chang Wen-hua（45歲）). Wholeness is a list of what may bound a name, and when unsure a side is not whole: the text's edge, white space, a comma, full stop, semicolon, colon, exclamation or question mark, a bracket, their Chinese forms and 、, and beside Chinese characters the role words, safe preceders and safe followers, and a quotation mark (" “ ” 「 」 『 』 ＂), which never joins inside a name (「張文華（45歲）涉嫌詐欺。」 and 45歲的「張文華」 read as the bare name; not looked at: what stands beyond the mark, 林-「張文華」 reads as 「張文華」). Anything else touching the name leaves that side not whole: an apostrophe-like mark (' ’ ‘ ＇) whatever stands beyond it, never a pair, so a name in single quotation marks is read but never concludes ('John Smith', aged 45 is 45, uncertain), a hyphen, a name separator, a combining mark, any other symbol (O'Connor, O‘Connor, O＇Connor, aged 45, 45-year-old John Jones' brother, Chang-'John Smith', aged 45 are uncertain; 林-'張文華'（男，1980年1月1日生） gives no full-form birth date). No possessive may follow a name the age stands before (45-year-old John Smith's brother, 45歲的張文華的兒子 are uncertain). 的 after such a name leaves the age uncertain whatever noun follows, an opening quotation mark or bracket included, since the reading cannot tell a possession from a person, an accepted cost as uncertain only holds back (45歲的張文華的帳戶遭凍結, 45歲的張文華的「乾兒子」 are 45, uncertain); the age stays certain only where the sentence ends after 的 or one of 。，；：！？、）」』” or one of . , ; : ! ? ) follows it (該帳戶是45歲的張文華的。 is 45); a straight " or ＂ is not one, as it may open an owned noun (他說："該帳戶是45歲的張文華的"。 is 45, uncertain).
- Anonymised forms (a surname followed by 姓 and a noun, or a short mark) and masked forms are never full forms: they fit anyone of that surname.
- A value read through a two-character alias stays evidence with its row, and a near value read by it still blocks, but it never concludes; a Profile whose only form has two Chinese characters never concludes by this rule.
- The source-quality downgrade applies as to any validated rule; HIGH or UNIQUE support stops the check, MEDIUM or LOW support does not.

## Attribution and time

- A relative's age is not the subject's age; acts of family members, related companies or co-defendants are not attributed to the Profile's person.
- Age or capacity at a time point is inferred only when the source names the person and the time point explicitly; "family-controlled" or "signed by a family member" is limitation or background only.
- An indictment in a later year for a case that started earlier does not prove the person took part, or was an adult, in the start year.
- An undated spouse or family relationship is valid only as of the source's capture date; it is not projected backwards.
- When the source states an event date and role, the customer's age at the event is computed and only approved role constraints are tested.
- A hard conflict is never inferred from vague family or organisation wording.

## Hard conflict gate

The first stage of the decision. It is the one list of the rules that may close a pair as different persons before stage 3; at stage 3 only the [match weight](#no_match-by-the-weight) may ([outcomes](#outcomes)).

| Rule | Validation | Effect |
|---|---|---|
| impossible age at an explicitly attributed event | validated (Golden Case) | NO_MATCH |
| impossible role at an explicitly attributed event | pending | REVIEW |
| every Profile date of birth more than two years from the customer's, full dates on both sides, none fitting the [calendar pattern](#the-calendar-pattern) | validated (user, 2026-11-27) | NO_MATCH |
| the same at year or month precision | validated (user, 2026-11-27) | NO_MATCH |
| every birth date and dated age attached news or a received page states next to the name more than two years from the customer's date of birth, the Profile without a date of birth of its own ([two-year conflict on stated values](#two-year-conflict-on-stated-values)) | validated (user, 2026-11-27; a court judgment's alike by *briefing*, 2026-12-25) | NO_MATCH |
| the Profile's own gender field opposite to the customer's, on a Person record ([opposite genders](#opposite-genders)) | validated (user, 2026-11-28) | NO_MATCH |
| both sides a person with a Taiwan national ID; every number of that type a valid Taiwan national ID; every Profile number differing from the customer's in at least three of the ten positions; the customer's number written in none of the Profile's identification numbers and other identifiers | validated (user, 2026-12-01) | NO_MATCH |
| any other comparable identification conflict (same type and country, different real numbers) | pending: identifications are reissued | REVIEW |
| the Profile's latest possible death day more than two calendar years before the customer's earliest possible birth day, both sides a person | validated (user, 2026-12-01) | NO_MATCH |

- Only validated rules close a pair automatically; a pending rule still fires and records its reason, but holds the pair at REVIEW.
- A rule is validated by a Golden Case or by the user's decision, and moves to automatic NO_MATCH when the policy version is released.
- A confirmed hard conflict is never offset by weak supporting attributes.
- The gate checks in this order, the first rule that fires winning: death before birth, impossible age, the date-of-birth conflict, the stated-value conflict, opposite genders, the national-ID conflict, and last the pending impossible role, so a pending rule never hides a validated one.
- Opposite genders and the national-ID conflict need no date of birth; impossible age and impossible role need the customer's date of birth to the day.
- Neither the death rule nor the national-ID rule applies to an entity on either side.
- The death rule uses the calendar boundary of the [birth-date tolerance](#birth-date-tolerance): exactly two years does not suffice, and two year-only values need a gap of at least three years.
- Impossible role reads a controlled title list: directors and supervisors need full legal capacity (adulthood 20 before 2023-01-01, 18 since); the whole title must be on the list.
- A Taiwan national ID is valid only with its format and check digit and no mask; a number that fails is missing.
- A valid different national ID only one or two positions away is an identification conflict, REVIEW.
- A match on the customer's number anywhere on the Profile cancels the identification conflict, without making another identification type or another identifier UNIQUE support. The number is found when it is written inside any of the Profile's identification numbers or other identifiers, whatever stands beside it: a label (`ID:`, `身分證`), a note, a check character, a second number, another width or case, spaces or punctuation, but not a mask marker (`?`, `*`) among its ten characters, which is not the number written. A longer number that happens to contain its ten characters also counts. Cancelling the conflict is all it does: the written number is never identification support and never a direct match by itself, and the rest of the evidence decides the pair, which with other support can be above REVIEW (PROBABLE_MATCH), as when the number is written exactly. The conflicting identification is then uncertain and gives the match weight no term. The Profile's notes and names are not read for it (user, 2026-12-10).
- A Taiwan national ID without an issuing country is Taiwan's; a stated country other than Taiwan keeps the pair out of the national-ID rule.
- A person whose national ID was lawfully changed is not covered: an agreeing full date of birth keeps such a pair at REVIEW.
- A passport or other identification that differs stays a pending conflict: a passport is reissued with a new number.

### Source-quality downgrade

A validated rule is held at REVIEW, with the source-quality downgrade, when:

- the Profile has data the reader could not parse, except a gender or identification number explicitly identified as a non-value;
- the same pair has HIGH or UNIQUE support (for a date-of-birth conflict: an agreeing identification);
- for impossible age, for the stated-value conflict, and when no rule is named: the Profile has a dated role without its organisation, a role dated to the year only, or its own date of birth makes a role just as impossible, so the role date itself is suspect;
- for a date-of-birth conflict or death before birth: the Profile's dates of birth are scattered (three or more, or a span of more than two birth years);
- for death before birth: the Profile is marked not deceased despite holding the death date;
- for the national-ID conflict: the Profile holds two distinct valid Taiwan national IDs, or a valid national ID's gender digit contradicts its holder's stated gender on either side;
- for every rule: a Profile date is suspect: a date of death the Profile's own birth date makes impossible, or two or more real dates of death that differ, even when one is after the analysis date.

- Role-date concerns and scattered birth dates do not downgrade the national-ID conflict or opposite genders; an agreeing full date of birth does.
- When no hard conflict fires, contradictory national-ID data, a death date contradicted by the deceased flag, or a suspect date of death still holds a person pair at REVIEW, even with an agreeing identification or a date within tolerance.
- A date after the analysis date alone downgrades nothing; a second, differing date of death beside it does.

### Opposite genders

- When the customer's gender and the Profile's own gender field are both present and differ, on a Person record, the pair is NO_MATCH, as a Profile date of birth more than two years off is (user, 2026-11-28).
- A gender missing on either side is no conflict.
- HIGH or UNIQUE support for the same pair (an agreeing identification, an agreeing full date of birth), or an unparseable Profile value, holds it at REVIEW: the same number or full date with opposite genders is more likely a data error. Stage 3 is not reached, so an agreeing identification gives REVIEW, not PROBABLE_MATCH.
- Only the Profile's own field concludes; a gender a text states next to the name rules out rows 3 and 4 and never concludes.
- A record that is not a Person never reaches the rule.

## Review notes that conclude nothing

Each of these is recorded for the reviewer, never concludes NO_MATCH, and blocks every automatic MATCH.

### Implausible age at a dated document

- A customer under 14 (the age of criminal responsibility), or not yet born, at a dated fact of a Profile person without a date of birth of its own gives an advisory conflict: REVIEW on stage 3 row 1, never NO_MATCH (user, 2026-11-27).
- It becomes a concluding rule only on an error rate measured on real labelled Cases.
- The dated fact is the header date, to the day, of an attached item that names the person as the accused or a company officer, or the earliest event the Profile's own English notes date for the person (read only when no attached item grounds the hint).
- The customer's birth date must be known to the day, and for an item's header date the customer's oldest possible age that day decides.
- The role is read only at the person's own whole full-name mentions, directly after a suspect or officer word; never from an event the digest attributes, an anonymised alias or a model reading.
- The item is silent when it names the person as a victim, witness or official, holds a minor, child, guardian, limited-capacity, civil or inheritance context, a kinship word before the name, or a nominal or misused name; a mention in a sentence with a negation, mistaken-identity, misuse or harm cue does not qualify.
- The item must not state an age compatible with the customer's at that date, nor the customer's birth date.
- From the notes: the event must be the person's own (no relative, associate or company in the sentence, no other party before the act), dated in a date context, and the notes must state no age and no birth date within two years of the customer's.
- With an agreeing identification the pair is row 2 with the hint alongside.
- A pair a hard conflict decides carries no hint.
- Company officers take the same age of 14, not adulthood.
- One qualifying item is enough, whatever another item says.

### Death before account opening

- A Profile date of death before the customer's account opening is recorded as a note, not a hard conflict, and never gives NO_MATCH (user, 2026-11-27).
- It is recorded only when the screened subject is the customer with an account-opening date, the record is a person, every day the date of death can stand for precedes every day the opening date can stand for, no HIGH or UNIQUE support agrees (except as the last point here says), and no rule of the gate fires.
- A deceased flag without a date of death gives nothing.
- It rules out stage 3 rows 3 and 4.
- Beside an agreeing identification, and where the [direct name and birth match](#direct-name-and-birth-match) applies to the pair, it is read whatever the support (the support condition above does not apply there), blocks the automatic MATCH and is among the pair's reason codes, so the reviewer sees why no MATCH followed; which row follows depends on the support, as the [stage 3 table](#stage-3-table) says.

## Direct matches

Direct key evidence concludes first (user, 2026-11-28 and 2026-12-01). Each direct match runs after the hard conflict gate and is MATCH without a stage 3 row.

### Strong counter-evidence

These block every automatic MATCH of a person, whatever the identification's strength, and the pair keeps the decision it would have without the match:

- a Profile date of death before the account opening;
- a far birth date the Profile notes state, and notes these rules read but could not read whole;
- a stated birth date, gender or age that differs;
- a Profile date of birth fitting the calendar pattern;
- the native-script name conflict;
- any evidence group with a conflict;
- any hard conflict, validated or pending, and the source-quality downgrade;
- when no hard conflict fires, a suspect date of death, a death date contradicted by the deceased flag, or contradictory national-ID data: with any of these no pair reaches MATCH, by a direct rule or by the weight ([the direct identification match](#direct-identification-match), [source-quality downgrade](#source-quality-downgrade));
- a Profile that a model read.

Not counter-evidence: a romanization variant, several Profile dates of birth of which one agrees, several Profile identifications of which one agrees, an unparseable Profile field (it downgrades a gate rule that fired; where none fires it alone blocks no direct identification match, though the [direct identification and birth match](#direct-identification-and-birth-match) and the [weight](#match-by-the-weight) ask for more), a birth date within two years, and a stated age that cannot be compared.

### Direct identification match

- A natural-person subject and a Person record are MATCH when a list identification agrees with the customer's in number, type and issuing country, the type is one issued to one natural person, and both identifications are valid (user, 2026-12-01; every such identification type).
- The name prerequisite must hold: the names EXACT, or the same reading across romanizations.
- Nothing may stand against it: the [strong counter-evidence](#strong-counter-evidence).
- Date of birth, gender and nationality may be missing; agreeing values there are not required.
- A masked, mistyped, placeholder or otherwise invalid number gives neither support nor an identification conflict.
- Type and country must be stated on both sides (a Taiwan type implies Taiwan); a missing issuing country is never agreement.
- An entity subject is not eligible.
- When no hard conflict fires (a validated gate rule without a downgrade concludes NO_MATCH first, whatever the death data says), a suspect date of death or a death date contradicted by the deceased flag (a person subject) holds the pair at REVIEW before any direct match is tried; so does contradictory national-ID data while the identification does not already conflict ([source-quality downgrade](#source-quality-downgrade); user, 2026-12-09).
- With contradictory national-ID data and an identification already in conflict, the conflict itself prevents a direct MATCH, stage 3 row 1 gives REVIEW, and the suspect national IDs exclude a decision by the weight.
- Known limit, accepted with the ruling: a number reissued to another person, on a record carrying nothing else.

### Direct identification and birth match

The direct identification match with its name condition relaxed, when the full date of birth also agrees. A natural-person subject against a Person record is MATCH when all of these hold:

- **Identification**: one valid identification of the same number, type and issuing country on both sides, of a type issued to one natural person, as the direct identification match requires.
- **Full birth date**: the dates of birth as supplied are one full date on both sides, equal, with no birth-date finding on either side. A second Profile date (a sentinel or a date after the analysis date included), an unparseable customer date, a date to the year or month only, two dates within tolerance, a date fitting the calendar pattern, and a full date on 1 January ([the direct name and birth match](#direct-name-and-birth-match) says why) all decline.
- **The names relate**: EXACT, or PARTIAL in a shared script, whatever the similarity; a name missing on either side, or names in no shared script, decline.
- **Nothing against the pair**: everything that blocks the direct identification match, and beyond it the record must not be suspect at all (a suspect date of death, a sentinel or unparseable Profile value).
- **The direct identification match did not conclude**: it comes first; this rule concludes only names that are PARTIAL.
- A birth date that agrees to the month or year only, with the same identification and a PARTIAL name, stays PROBABLE_MATCH; a differing nationality stays as it was.

### Direct name and birth match

A natural person without an agreeing identification is identified by name and full birth date when the name is not common (user, 2026-12-02). A natural-person subject against a Person record is MATCH when all of these hold:

- **The rule is per country**: the customer's one nationality selects a country's name statistics, and the rule applies only when such statistics exist and the Profile's citizenship includes that country. Nothing in the rule names a country by constant. A customer of any other nationality, or with more than one, stays REVIEW on name and birth date.
- **Name**: a name the country's statistics describe, agreeing as written. For Taiwan: written in contiguous Han ideographs only, naming somebody, and the same characters in the same order after variant folding; a romanized agreement, a cross-script pair or any PARTIAL name does not count.
- **Birth date, as supplied**: the customer's to the day, and the Profile's dates as supplied exactly one distinct date, to the day, the same; two or more distinct Profile dates, a partial date on either side, or any birth-date finding on either side keeps the pair out.
- **Not a 1 January**: a full date on 1 January is most often the padded form of a year-only value, so agreeing on it says little more than the same year, and it concludes no MATCH on name and birth date (user, 2026-12-23; the numbers: [decisions](../decisions.md#identity-and-identification)). The pair keeps what the other rules give; the direct identification match concludes as it does with any date, and the NO_MATCH rules read a 1 January as the full date it is written as.
- **Gender**: present on both sides and the same.
- **Nationality**: for Taiwan, the customer's only nationality is Taiwan and the Profile's citizenship includes it; an ambiguous, unparseable or unmapped country value on either side keeps the pair out.
- **The name is not common**: the estimated number of namesakes of the gender does not exceed the country's limit, and the whole name, or any reading of it as surname and given name, is not among the country's published common full names. With several agreeing names the most common decides.
- **Nothing against it**: whatever blocks the direct identification match blocks this rule; an identification conflict or an uncertain identification also leaves the pair to the other rules.
- A name that cannot be estimated (no reading, or an unknown gender) is common.
- If every condition but the name's rarity holds, the pair keeps what the other rules give and records that a common name left it undecided.
- A country brings its statistics, how a name splits, and its two judgement numbers (the dependence factor and the namesake limit) as configuration; the values in force and who decided them: [direct name and birth match](../feature/identity-adjudication.md#direct-name-and-birth-match).

### Direct entity identifier match

A legal person's equal registration number concludes MATCH (user, 2026-12-08: 「法人統一編號完全相同就是MATCH」), and so does a vessel's equal IMO number (user, 2026-12-08: 「可以，他就是id」). A non-person subject against a non-person record is MATCH, before the hard conflict gate and every other rule, when all the conditions of its kind hold. An equal pair that fails any of them is PROBABLE_MATCH.

Registration number:

- **Comparable**: the same type, a known and equal jurisdiction, and a comparable number on both sides.
- **The tax field's jurisdiction**: Taiwan when the subject names Taiwan among its nationalities or names no real country: the field empty, or holding only values not read as a country (placeholder text, an ambiguous value, an unrecognised word, since [anything that names no one country unambiguously is ambiguous](#countries)). Such values are the field not filled in ([the ruling on such values](#missing-ambiguous-and-real-values)), and a legal person's uniform number decides directly (user, 2026-12-21: 「法人的統一編號是特例，它可以直接判定是它。」). Otherwise the one country it names, or none when it names several without Taiwan or names a country beside a value not read as one; no jurisdiction is presumed. The addresses play no part.
  - A subject naming a real country other than Taiwan has a filled-in nationality, and its tax number never compares with a Taiwan record: named alone, the number is that country's registry's; named among several without Taiwan, or beside a value not read as a country (in another cell or in the same one, `HK / Atlantis`, whether or not the reader noted it), the number has no jurisdiction and compares with no record (the Claude session's reading, 2026-12-21). Reason: every customer file writes the tax field under the same label (稅號/統一編號) whatever the company's country, so the label tells nothing, and the stated foreign nationality is the only sign that the number belongs to another registry; the user's rulings cover a field not filled in, not one that names another country. So a Hong Kong record compares only with a subject naming Hong Kong alone, and an equal Hong Kong number stays PROBABLE_MATCH (no format).
  - An identification's place of issue does not tell a legal person's nationality (user, 2026-12-21: 「證件核發地點，無法用來說明該法人的國籍」).
- **Exactly equal**: the comparable keys are equal (full-width digits and separators inside one number folded, letters upper-cased, leading zeros kept); nothing fuzzy. A placeholder, a mask, a run of one digit, one ascending or descending run, or a value without any digit has no key and never agrees.
- **Valid in its jurisdiction**: the number passes its country's format (for Taiwan, the uniform number's eight digits and check); a jurisdiction without a format does not conclude.
- **One number of the registry on each side**: neither side holds another comparable number of the same type and country beside the equal one (for the list Profile the user's ruling, 2026-12-08: 「保守」). A number of another registry does not count; the same number in another writing is not another number.
- **An organisation record**: a vessel, aircraft or other non-person record stays PROBABLE_MATCH.
- **An affirmative legal person**: the subject's party type is read in the legal-person vocabulary; a type neither vocabulary reads stays PROBABLE_MATCH, so a proprietor screened personally never matches a business record by its number.
- **Labelled a uniform number**: a Taiwan number concludes only when both sides label it Taiwan's uniform number (the customer's tax field, or an identification typed as the uniform number); a generic registration label compares but stays PROBABLE_MATCH, and so does a registration number without a label.
- **No name condition** (the user set none): names that differ are noted beside the MATCH and block nothing.
- **No address condition, and the nationality only through the jurisdiction** (user, 2026-12-21, the tax field's jurisdiction above): against a Taiwan record the conditions are an affirmative legal person, its tax field labelled a uniform number with a nationality naming Taiwan or no real country (or its identification typed as the uniform number, as above), an organisation record registered in Taiwan, the numbers exactly equal, valid in Taiwan's format, and one number of the registry on each side.

IMO number:

- **Comparable and equal**: an IMO number on both sides, compared whatever the flag (an IMO number has no jurisdiction).
- **Valid**: seven digits passing the IMO check digit; an equal number failing it, or of another length, stays PROBABLE_MATCH.
- **One IMO number on each side**: another IMO number on either side keeps the pair PROBABLE_MATCH.
- **A ship on both sides**: a vessel record and a subject whose party type says it is a ship; a company, aircraft or other record, or a legal person, holding the equal IMO number stays PROBABLE_MATCH.

Both kinds:

- An equal valid identifier of one kind beside comparable numbers of the other kind that differ on the two sides contradicts itself and stays PROBABLE_MATCH; a number of the other kind on one side only does not block.
- Only one kind can decide a pair: on an organisation record, both kinds equal and valid conclude on the registration number; on a vessel record, between two ships, on the IMO number, also beside an equal registration number that is not valid.
- Nothing else blocks it: the person rules' source-quality checks do not apply to an entity record.
- A different number under the same comparable key is a conflict, REVIEW, never NO_MATCH: a branch can hold its own number (the current rule, not ruled on by the user).
- Any other equal number, on any non-person record, is PROBABLE_MATCH.
- With no comparable identifier, the pair is REVIEW, its reason a senior manager of the same name, else an [organisation name](#organisation-names) agreement, else that the subject is not a person.

## Order of the decision

1. A record that is not a Person record: the [entity decision](#legal-persons-organisations-and-ships), before the gate.
2. The [hard conflict gate](#hard-conflict-gate): NO_MATCH when a validated rule fires without a downgrade; otherwise REVIEW. Where no rule fires, three record concerns hold the pair at REVIEW here: a suspect date of death, a death date contradicted by the deceased flag (a person subject), and contradictory national-ID data while the identification does not already conflict ([source-quality downgrade](#source-quality-downgrade)). An unparseable Profile field does not.
3. The [direct identification match](#direct-identification-match): MATCH.
4. The [direct name and birth match](#direct-name-and-birth-match): MATCH.
5. The [direct identification and birth match](#direct-identification-and-birth-match): MATCH.
6. The [stage 3 table](#stage-3-table): PROBABLE_MATCH or REVIEW by its rows.
7. At stage 3, for a person against a Person record, the [match weight](#match-weight) past a threshold under its guards: MATCH or NO_MATCH.
8. Insufficient or conflicting evidence: REVIEW.

## Support strength

The level of an agreement follows the chance that it occurs by accident: the rarer the agreement, the higher the level.

| Group | Comparison | Strength |
|---|---|---|
| IDENTITY_DOCUMENT | comparable, equal, a type issued to one natural person | UNIQUE |
| IDENTITY_DOCUMENT | comparable, equal, any other type | LOW |
| DATE_OF_BIRTH | to the day on both sides, equal | HIGH |
| DATE_OF_BIRTH | to the month, agrees | MEDIUM |
| DATE_OF_BIRTH | the year only agrees | LOW |
| DATE_OF_BIRTH | not equal, within two years | LOW |
| ADDRESS | same period, house-number level | MEDIUM |
| ADDRESS | same period, district level only | LOW |
| EMPLOYMENT, RELATIONSHIP | explicit, same period | MEDIUM |
| COMPANY_ASSOCIATION | explicit, same period | LOW (user, 2026-12-09) |
| OTHER_IDENTIFIER | equal, nature unconfirmed | LOW |
| NAME, NATIONALITY, GENDER | any | none: alert prerequisite |

- An age compatible with the customer's and a role plausible in time have no strength: they are not support.
- For a person the strengths are worded 唯一 (UNIQUE), 高 (HIGH), 中 (MEDIUM), 低 (LOW) and 無 (NONE: no strength, not support), the code beside the word (the words chosen by the Claude session, the user having left the choice to it, 2026-12-19).

## Stage 3 table

Applied when no hard conflict fired and no direct match concluded. The first matching row wins. The table must reproduce every validated Golden Case; a row that breaks one is wrong, not the case.

| # | Condition | Decision |
|---|---|---|
| 1 | a conflict in IDENTITY_DOCUMENT; or, without UNIQUE support, the advisory implausible age at a dated document, a stated age that differs, or a stated birth date in conflict | REVIEW |
| 2 | UNIQUE support | PROBABLE_MATCH |
| 3 | HIGH support plus at least one other non-prerequisite support, and no stated gender that differs and no native-script name conflict | PROBABLE_MATCH |
| 4 | every alert prerequisite EXACT (the name without a native-script name conflict; gender; nationality), DATE_OF_BIRTH support at the finest precision both sides allow, and no IDENTITY_DOCUMENT or EMPLOYMENT value in conflict or uncertain, other than not comparable or a possibly overlapping period | PROBABLE_MATCH |
| 5 | at least one non-prerequisite support | REVIEW |
| 6 | none | REVIEW |

- A date-of-birth conflict never reaches stage 3: it is the gate's rule.
- Row 4 uses the prerequisites as preconditions, not as support: they never raise a pair on their own.
- Address and other location differences never trigger row 1 and never block row 4.
- Employment is never a conflict, so it never triggers row 1; an uncertain employment blocks row 4, except a value not comparable or a possibly overlapping period.
- Opposite genders in the Profile's own field never reach stage 3; a gender a text states that differs rules out rows 3 and 4.
- The native-script name conflict and a death before account opening rule out rows 3 and 4; beside UNIQUE support the pair stays row 2.
- Review priority follows the row: 2, 3 and 4 first, then 5, then 1 and 6.
- After the row is found, the [match weight](#match-weight) may conclude; otherwise the row's decision stands.

## Match weight

- The match weight is a sum, over the pair's compared evidence groups, of one weight per level reached, each the log of how much likelier that level is for the same person than by chance, a stated agreement's never below zero ([safe bounds](#safe-bounds-of-the-parameter-set)). It is never a probability and is never shown or described as one.
- It is computed for every natural-person subject against a Person record, whatever decides the pair, and is part of the identity result; entity subjects and non-Person records carry none.
- It concludes only at stage 3: after the gate and the direct matches, which run first and are never overridden by it.
- One term a fact: a fact stated by more than one group (gender by the Profile and by a text; birth by the Profile's date, a stated date and a stated age) gives one term, the structured group first, so a fact never counts twice.
- Agreeing with any one of several Profile dates of birth is as many times as likely by chance as there are dates; that never makes an agreement weigh more than with one date.
- A far name never counts less against than a near one.
- Where a country's name statistics describe the pair's agreeing name, the chance of an accidental name agreement comes from those statistics, the commonest agreeing name deciding.
- Its weights and thresholds are a versioned, replaceable parameter set, named in each revision's lineage. The set in force and its values: [calibration weight](../feature/identity-adjudication.md#calibration-weight).
- A side concludes only where its threshold is set; without a threshold that side never concludes. The default set has a MATCH threshold and no NO_MATCH threshold.

### MATCH by the weight

A person against a Person record is MATCH by the weight, at stage 3 only, when all of these hold:

- a MATCH threshold is set and the weight reaches it;
- a discriminating group agrees at the set's MATCH strength, HIGH or UNIQUE; name, gender and nationality never count, so they alone never conclude, whatever their weight, and a value stated in a source never counts;
- nothing stands against the pair: the [strong counter-evidence](#strong-counter-evidence), an unsettled identification, any informative term against, a source-quality concern about the record or suspect national IDs, and an uncertain Profile date of birth;
- the [direct name and birth match](#direct-name-and-birth-match) did not apply to the pair, or applied and gave MATCH;
- the birth evidence is not a full date on 1 January agreeing on both sides, whether or not the direct name and birth match applied (user, 2026-12-23).

The weight never concludes MATCH on a pair the direct name and birth match applied to and refused, for any of its conditions:

| The direct name and birth match refuses because | The weight's MATCH |
|---|---|
| the name is common at the configured limit, or cannot be estimated | closed |
| a birth-date finding on either side | closed |
| the Profile supplies another date beside the agreeing one | closed |
| the agreeing date is a 1 January | closed |
| the genders do not both agree, one missing included | closed |
| no name statistics for the customer's one nationality, the Profile without it, an unreadable country value | closed |
| no agreeing name of the form the statistics describe | closed |
| counter-evidence that blocks the direct identification match, an unsettled identification | closed |

- The direct name and birth match applies to a pair when the customer supplies a full birth date that is kept, the Profile supplies that date among its own, and a name agrees.
- A pair the direct name and birth match does not apply to (no full birth date on one side, the full dates apart, no agreeing name) may be concluded by the weight under its own guards, except on an agreeing 1 January.
- The NO_MATCH side is not affected by this refusal.

### NO_MATCH by the weight

A person against a Person record is NO_MATCH by the weight, at stage 3 only, when all of these hold:

- a NO_MATCH threshold is set and the weight is at or below it;
- at least the set's minimum number of facts, never fewer than two, weigh informatively against the pair: the name alone never concludes, a zero-information term never counts, nor a term that restates another fact;
- no evidence group is support at MEDIUM or stronger;
- no source-quality concern (a suspect date of death, an unparseable Profile value) and no suspect national IDs;
- the Profile's date of birth is not uncertain (the calendar pattern, several or scattered dates);
- the informative facts against the pair beside the name do not all rest on one document (the one-document guard).

The one-document guard: one article about a namesake can state several facts, and one document is one piece of evidence.

| Informative facts against the pair beside the name, with their documents | NO_MATCH by the weight |
|---|---|
| a gender difference and a birth-date difference, both stated by one item only | closed |
| a gender difference stated by one item, a birth-date difference by another | open |
| a gender difference stated by two items, a birth-date difference by one of them only | closed: that item alone supplies both |
| one stated difference | closed |
| a structured difference (a nationality, or an identification where the set weighs it) beside one stated difference | open |
| a stated difference from an attached item and one from a received page | open |
| a text-read difference without its documents, or with a blank one | closed |

- The name is left out of the guard: it is what puts the article and the Profile side by side, and alone never concludes.
- A received page is one text, so the guard closes every NO_MATCH by the weight that rests on a page person's stated values.

- Where the guard closes the NO_MATCH, the stage 3 row decides.
- A NO_MATCH by the weight has no hard conflict; the stage 3 row is kept beside it.

### Evidence against without support

A person against a Person record that stage 3 leaves at REVIEW carries `EVIDENCE_AGAINST_WITHOUT_SUPPORT` when all of these hold (user, 2026-12-16):

- at least one fact beside the name weighs informatively against the pair, counted as the [NO_MATCH by the weight](#no_match-by-the-weight) counts them: a zero-information term never counts, nor a term that restates another fact;
- no evidence group is support, at any strength;
- no source-quality concern (a suspect date of death, an unparseable Profile value) and no suspect national IDs;
- the Profile's date of birth is not uncertain (the calendar pattern, several or scattered dates).

| The pair at REVIEW | The note |
|---|---|
| nothing comparable beside the name | none: a missing value is not a difference |
| one stated difference, no support | recorded |
| a difference beside any support, LOW included | none: the evidence points both ways |
| PROBABLE_MATCH | none |
| the NO_MATCH by the weight closed by the one-document guard, no support | recorded |

- It concludes nothing: the decision, the stage 3 row and the weight stay as they are. It needs no threshold and never reads the weight's sum.
- It is never the deciding reason, so never the first reason code.
- It stands beside the [review notes that conclude nothing](#review-notes-that-conclude-nothing): a death before account opening does not remove it.
- What a pair's result makes of it: [leaning of a REVIEW](screening-and-sources.md#leaning-of-a-review).

### Safe bounds of the parameter set

A parameter set may move a judgment within safe bounds only, since a wrong conclusion costs far more than a REVIEW; a set that does any of these is refused:

- a NO_MATCH threshold at zero or above, or a MATCH threshold at zero or below;
- a threshold set with no weighted level;
- a level that states an agreement weighing against a match, or one that states a difference weighing toward one; a partial agreement (a near or far name, a reading variant, a birth date within two years) may weigh either way (the requester's proposal, not a user ruling);
- a far name weighing more toward a match than a near name, a near name the set does not weigh counting as zero: a worse name agreement never supports more than a better one (the requester's proposal, not a user ruling);
- fewer than two informative facts against for a NO_MATCH;
- a MATCH on support weaker than HIGH;
- the name, gender, nationality or a stated value as a discriminating group;
- a supplied set under the default's version name or an earlier default's.

A level that states an agreement never weighs below zero, whatever u the analysis puts in place of the set's (the name's population share, or a birth date's u times the Profile's dates): such a term weighs zero, neither for nor against, and shows the m and u used (the requester's proposal, not a user ruling).

The structure (which levels exist, how evidence maps to a level, which groups restate which fact) and the guards that reuse the other identity rules are not parameters.

## Legal persons, organisations and ships

- A record that is not a Person record is decided, before the gate, by the identifiers: the [direct entity identifier match](#direct-entity-identifier-match), otherwise PROBABLE_MATCH on another equal number, otherwise REVIEW.
- No MATCH, PROBABLE_MATCH or NO_MATCH rests on a name, and no match weight is computed.
- A natural-person subject against a non-person record is REVIEW.

### Organisation names

- A legal person's names are compared with an organisation record's (a list vendor's, or a firm named on a received page) by the organisation name comparison; a vessel, aircraft or other record, a Person record and every pair with a natural-person subject keep the person-name comparison.
- The full names agree when they are the same as written; the stems agree when they are equal after dropping the legal form and a branch part; a stem of two or three characters is a short stem.
- A side without a name that can be compared is missing, never an agreement; names in no shared script are not compared, neither an agreement nor a difference.
- The names never change what the identifiers decide.
- Only where no identifier is comparable, and no senior manager of the same name agrees, does the name give the REVIEW its reason: a name agreement is REVIEW, a list record and a page firm alike (user, 2026-12-07: name-only agreement stays REVIEW until measured).
- Names that differ never conclude NO_MATCH: a company may be renamed or translated.
- A short stem is reviewed at the lowest priority.
- The name is an alert prerequisite of the pair, as a person's name is.

### Senior managers

- The people a legal person names are its senior managers; against an organisation record they are compared with the people that record names, by EXACT name only, whatever the post.
- A manager both sides name is support; it never outweighs the identifier: with a comparable identifier the identifier decides, without one the pair is REVIEW at NORMAL priority.
- A name alone can be a coincidence, so a senior manager's agreement is never PROBABLE_MATCH.

### A firm named on a received page

- A legal-person subject against a firm a received page's assessment names is decided by the entity decision like any organisation record.
- Nothing about a person is read from the page: no stated age, birth date, gender, identifier or dated event beside the firm's name.
- The page gives no identifier, so the pair is always REVIEW.
- A natural-person subject is never compared with a page firm.
