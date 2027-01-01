# Stated values

Decided here: what an age, birth date or gender that a text states beside a person's name is worth against the customer's own, and when it concludes NO_MATCH.
The code starts at `StatedAgeCheck` and `NewsStatedCheck` in `src/Aml.Core/IdentityAdjudication/PairEvidence/`; the conclusion is `HardConflictGate.StatedConflict`.
How a value is read from the text: [reading stated values](reading-stated-values.md). Where the result enters the decision: [identity rules](identity-rules.md).

## Values stated in a source

- An age, birth date or gender written next to a person's name in attached news, a received page or a court judgment is evidence, but it is the person's only by standing next to the name, so it weighs less than a Profile field. Every kind of public document is compared alike, but the user rulings on the two-year conflict cover attached news and received pages: a court judgment's values concluding as a received page's do is a rule in force (not ruled on by the user).
- Its agreement is at most MEDIUM, scaled by the source's reliability, and it is never a direct identifier. It does not count twice when the Profile's own field says the same.
- A difference is a soft conflict that never takes a pair below REVIEW, save the [two-year conflict on stated values](#two-year-conflict-on-stated-values).
- A stated birth date, gender or age that differs from the customer's blocks every automatic MATCH, by a direct match or by the weight. A birth date within two years is neutral and blocks nothing (user ruling): in attached news when every stated date is that near, on a received page or a judgment when one is.
- An agreeing identification outranks what a text states: with UNIQUE support a stated birth date or age that differs gives neither stage 3 row 1 nor the hard conflict; the pair is row 2, the difference recorded alongside.
- A stated value concludes only from a complete read: a reader that stopped at one of its bounds may have left a compatible value unread, so its values then block like any but never conclude.
- A nationality or residence written next to the name is shown and never compared.

## Age stated in a source

- Ages are compared at the same time point: the one the source states, else the report date. Today's age is never compared with an old report.
- The comparison needs a customer date of birth and a report date, both to the day; otherwise the age is not comparable. The report date of attached news is its published date; of a received page, the publication date the page states. A page without one, or dated only by its update date, has none.
- An age stated as the age when the reported event happened (時年 before it, 時 after its unit) is never compared with the report date and is not comparable.
- An age N at the report date stands for the births it allows: compatible when those births are within two years of the customer's date of birth, as for birth dates, different when they are more than two years from it. A compatible age is not support.
- An age is certain only in a closed form beside a whole mention; every other age read is [uncertain](reading-stated-values.md#certain-and-uncertain).
- Every age read in every item, certain or uncertain, next to any of the Profile's name forms, counts; the outcome depends neither on their order in the text nor on the order of the name forms.
- One far age, certain or uncertain, blocks every automatic MATCH.
- The stated-value conflict needs at least one certain far age read next to a full name form, and no compatible age of any kind anywhere. An uncertain far age alone, or a far age beside a compatible one, ends at REVIEW (PROBABLE_MATCH beside an agreeing identification), never MATCH, never NO_MATCH.
- It never concludes on a text that holds an age marker the closed forms left unread in a sentence naming the Profile person, wherever it stands and whatever its number.

## Birth date stated in a source

| What the text states against the customer | The Profile's own date of birth | Evidence |
|---|---|---|
| a stated date agrees | not support | support one level below a Profile field: MEDIUM for a full date on both sides, else LOW |
| a stated date agrees | support | neutral: the same fact told twice is one piece of evidence |
| a stated date agrees, but the stated dates are scattered (three or more, or over two years apart) | any | neutral: several people written the same way |
| no stated date agrees; in attached news every one, on a received page or a judgment at least one, is within two years | any | neutral: no support and no difference |
| no stated date agrees, otherwise | not support | conflict, stage 3 row 1, REVIEW; every one more than two years off and no Profile date of birth: the [two-year conflict](#two-year-conflict-on-stated-values) |
| no stated date agrees, otherwise | support | neutral, uncertain: two sources disagree with each other, not with the customer |
| the customer has no birth date | any | neutral, the customer's side missing |

- A stated birth date agrees only when equal at its precision, which is kept as written. A coarser stated date that a more precise one covers is dropped.
- A Profile date of birth within two years of the customer's counts here as support: the Profile's date agrees.
- A year under 1000 is a 民國 year, with or without 民國; 民國 year 0 is no year.
- It never satisfies stage 3 row 4, which needs the Profile's own date of birth, and its MEDIUM is below the HIGH row 3 needs.
- One read next to a mention that is not whole on its open side is uncertain: it counts like any, but never grounds the stated-value conflict.

## Gender stated in a source

Compared only when the customer has a gender and exactly one gender stands next to the names.

| What the text states against the customer | The Profile's own gender | Evidence |
|---|---|---|
| same | any | neutral; shown, never support |
| different | missing | conflict: rules out stage 3 rows 3 and 4; never concludes |
| different | different | conflict, as above; the gate's [opposite genders](identity-rules.md#opposite-genders) on the Profile's field decides the pair |
| different | same as the customer | neutral, uncertain: two sources disagree |

## When the sources disagree

- Where the Profile's own birth date or gender agrees with the customer and the text says otherwise, the decision stands on the Profile's fields, and the pair is marked as carrying attached news that disagrees with the Profile, whatever its result.
- Such a PROBABLE_MATCH is reviewed at NORMAL priority instead of HIGH; a raised Sanction condition keeps HIGH.

## Several items

- Every attached item is read, each age at its own item's report date. All ages are one reading, and so are all stated birth dates and genders, as if written in one item; two different genders across items give no gender reading.
- The two-year conflict keeps its meaning across items: at least one value compared, and every compared value, in every item, more than two years off. One near item beside one far item never concludes; an item whose value is not compared neither blocks nor concludes.
- One qualifying item gives the [implausible-age hint](#implausible-age-at-a-dated-document), whatever the others say.

## Two-year conflict on stated values

What attached news or a received page states next to the name concludes on the different-person side only (user ruling):

| What the text states | Decision |
|---|---|
| every comparable value (each stated birth date; the age at the report date) more than two years off, the Profile with no date of birth of its own, and no HIGH or UNIQUE support for the pair | hard conflict: NO_MATCH |
| the same, but the Profile has a date of birth (which, reaching the check, agrees or is within two years) | stage 3, the values by their own rules: the text may be about someone else |
| the same, but HIGH or UNIQUE support | stage 3 row 2, the difference recorded alongside |
| a birth date not equal but within two years; an equal birth date; a compatible age | stage 3; any of them blocks the conflict |
| an age not comparable, or no customer date of birth | nothing changes: a value not compared does not block |

- A near birth date blocks the conflict; in attached news beside a date further off it leaves the evidence the birth-date table gives, row 1.
- A stated birth date is compared as a Profile date of birth is, at its precision. With either date coarser than a day the age is not compared, so it never concludes.
- Only a value read next to a [full name form](reading-stated-values.md#full-name-forms) concludes. A value read through an alias stays evidence with its row, and a near one still blocks. So a Profile without a full form, one whose only form has two Chinese characters included, never concludes from a stated value.
- The [source-quality downgrade](identity-rules.md#source-quality-downgrade) applies as to any validated rule. HIGH or UNIQUE support stops the check; MEDIUM or LOW does not.

## Attribution and time

- A relative's age is not the subject's age; acts of family members, related companies or co-defendants are not attributed to the Profile's person.
- Age or capacity at a time point is inferred only when the source names the person and the time point explicitly; "family-controlled" or "signed by a family member" is limitation or background only, and vague family or organisation wording never gives a hard conflict.
- An indictment in a later year for a case that started earlier does not prove the person took part, or was an adult, in the start year.
- An undated spouse or family relationship is valid only as of the source's capture date; it is not projected backwards.
- When the source states an event date and role, the customer's age at the event is computed and only approved role constraints are tested.

## Implausible age at a dated document

- A customer under 14 (the age of criminal responsibility; company officers take the same age, not adulthood), or not yet born, at a dated fact of a Profile person without a date of birth of its own is an advisory conflict: REVIEW on stage 3 row 1, never NO_MATCH, and no automatic MATCH (user ruling). It becomes a concluding rule only on an error rate measured on real labelled Cases.
- With an agreeing identification the pair is row 2 with the hint alongside. A pair a hard conflict decides carries no hint.
- The dated fact is the header date, to the day, of an attached item that names the person as the accused or a company officer; or, only when no attached item grounds the hint, the earliest event the Profile's own English notes date for the person.
- The customer's birth date must be known to the day; for a header date the customer's oldest possible age that day decides.
- The role is read only at the person's own whole full-name mentions, directly after a suspect or officer word (`ImplausibleAgeWords`); never from an event the digest attributes, an anonymised alias or a model reading.
- The item is silent when it names the person as a victim, witness or official, holds a minor, child, guardian, limited-capacity, civil or inheritance context, a kinship word before the name, or a nominal or misused name. A mention in a sentence with a negation, mistaken-identity, misuse or harm cue does not qualify.
- The item must not state an age compatible with the customer's at that date, nor the customer's birth date.
- From the notes: the event must be the person's own (no relative, associate or company in the sentence, no other party before the act), dated in a date context, and the notes must state no age and no birth date within two years of the customer's.
