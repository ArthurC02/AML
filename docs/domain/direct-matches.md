# Direct matches

Decided here: which agreements conclude MATCH for a person without stage 3, and what holds them back. They are asked after the [hard conflict gate](identity-rules.md#hard-conflict-gate).
Code: `Core/IdentityAdjudication/DirectMatches/`; codes and engineering: [identity decision](../feature/identity-adjudication/identity-decision.md#direct-identification-match).

Direct key evidence concludes first (user ruling): each direct match runs after the gate and is MATCH without a stage 3 row. These three are for a natural-person subject against a Person record; an entity has the [entity identifier match](legal-persons.md#direct-entity-identifier-match).

## Strong counter-evidence

Any of these blocks every automatic MATCH of a person, by a direct match or by the weight, whatever the identification's strength; the pair keeps the decision it would have without the match:

- a Profile date of death before the account opening;
- a far birth date the Profile notes state, and notes these rules read but could not read whole;
- a stated birth date, gender or age that differs;
- a Profile date of birth fitting the calendar pattern;
- the native-script name conflict;
- any evidence group with a conflict;
- any hard conflict, validated or pending, and the source-quality downgrade;
- when no hard conflict fires, a [record concern](identity-rules.md#source-quality-downgrade);
- a Profile that a model read.

Not counter-evidence: a romanization variant; several Profile dates of birth or identifications of which one agrees; a birth date within two years; a stated age that cannot be compared; an unparseable Profile field (it downgrades a gate rule that fired and alone blocks no direct identification match, though the direct identification and birth match and the weight ask for more).

## Direct identification match

MATCH (user ruling) when:

- **Identification**: one on the list agrees with the customer's in number, type and issuing country, its type is one [issued to one natural person](comparison-rules.md#identifications), and both are valid. Type and country must be stated on both sides (a Taiwan type implies Taiwan); a missing issuing country is never agreement. A masked, mistyped, placeholder or otherwise invalid number gives neither support nor a conflict.
- **Name**: EXACT, or the same reading across romanizations.
- **Nothing against it**: no [strong counter-evidence](#strong-counter-evidence). Date of birth, gender and nationality may be missing.

Known limit, accepted with the ruling: a number reissued to another person, on a record carrying nothing else.

## Direct identification and birth match

The direct identification match with its name condition relaxed, because the full date of birth also agrees. That match comes first, so this one concludes only names that are PARTIAL. MATCH when:

- **Identification**: as the direct identification match requires.
- **Birth date, as supplied**: one full date on both sides, equal, with no birth-date finding on either side. A second Profile date (a sentinel or a date after the analysis date included), an unparseable customer date, a date to the year or month, dates only within tolerance, the calendar pattern and a full date on 1 January all decline.
- **The names relate**: EXACT, or PARTIAL in a shared script, whatever the similarity; a name missing on either side, or names in no shared script, decline.
- **Nothing against it**: no strong counter-evidence, and beyond it no suspect record at all (a suspect date of death, a sentinel or unparseable Profile value).

A birth date agreeing to the month or year only, with the same identification and a PARTIAL name, stays PROBABLE_MATCH; so does a pair whose nationality differs, a conflict that blocks the MATCH.

## Direct name and birth match

A person without an agreeing identification is identified by name and full birth date when the name is not common (user ruling). MATCH when:

- **A country with name statistics**: the customer's one nationality selects them, and the Profile's citizenship includes that country. No rule names a country by constant. Another nationality, more than one, or an ambiguous, unparseable or unmapped country value on either side keeps the pair out.
- **Name**: one the statistics describe, agreeing as written. For Taiwan: contiguous Han ideographs only, naming somebody, the same characters in the same order after variant folding; a romanized agreement, a cross-script pair or a PARTIAL name does not count.
- **Birth date, as supplied**: the customer's to the day, and the Profile's exactly one distinct date, to the day, the same; no birth-date finding on either side.
- **Not a 1 January** (user ruling): it is most often the padded form of a year-only value. The pair keeps what the other rules give; the direct identification match and the NO_MATCH rules read a 1 January as any date.
- **Gender**: present on both sides and the same.
- **The name is not common**: the estimated number of namesakes of the gender does not exceed the country's limit, and the whole name, or any reading of it as surname and given name, is not among the country's published common full names. With several agreeing names the most common decides. A name that cannot be estimated (no reading, an unknown gender) is common.
- **Nothing against it**: no strong counter-evidence, no identification conflict and no uncertain identification.

If only the name's rarity fails, the pair keeps what the other rules give and records that a common name left it undecided. A country brings its statistics, how a name splits, the dependence factor and the namesake limit as configuration: [identity decision](../feature/identity-adjudication/identity-decision.md).
