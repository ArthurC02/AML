# Match weight rules

Decided here: what the match weight is, when it may conclude MATCH or NO_MATCH, and what a parameter set may change.
The code starts at `src/Aml.Core/IdentityAdjudication/MatchWeights/WeighedPair.cs`; the set in force and its values: [match weight](../feature/identity-adjudication/match-weight.md).
It runs last in the [order of the decision](identity-rules.md#order-of-the-decision).

## Match weight

- The weight is a sum, over the pair's compared evidence groups, of one term per level reached: the log of how much likelier that level is for the same person (m) than by chance (u). It is never a probability and is never shown or described as one.
- It is computed for every natural-person subject against a Person record, whatever decides the pair, and is part of the identity result. Entity subjects and non-Person records carry none.
- It concludes only at stage 3, after the gate and the direct matches, and never overrides them.
- One term a fact: a fact stated by more than one group (gender by the Profile and by a text; birth by the Profile's date, a stated date and a stated age) gives one term, the structured group first.
- Agreeing with any one of several Profile dates of birth is as many times as likely by chance as there are dates; that never makes an agreement weigh more than with one date.
- A far name never counts less against than a near one.
- Where a country's name statistics describe the agreeing name, the chance of an accidental agreement comes from them, the commonest agreeing name deciding.
- A level that states an agreement never weighs below zero, whatever u the analysis puts in place of the set's (the name's population share, a birth date's u times the Profile's dates): the term then weighs zero, neither for nor against, and shows the m and u used (not ruled on by the user).
- The weights and thresholds are a versioned, replaceable parameter set, named in each revision's lineage.
- A side concludes only where its threshold is set. The default set has a MATCH threshold and no NO_MATCH threshold.

## MATCH by the weight

At stage 3 a person against a Person record is MATCH when all of these hold:

- a MATCH threshold is set and the weight reaches it;
- a discriminating group agrees at the set's MATCH strength, HIGH or UNIQUE. Name, gender, nationality and a value stated in a source never count as one, so they never conclude, whatever their weight;
- nothing stands against the pair: no [strong counter-evidence](direct-matches.md#strong-counter-evidence), no unsettled identification, no informative term against, no source-quality concern about the record, no suspect national IDs, and no uncertain Profile date of birth;
- the [direct name and birth match](direct-matches.md#direct-name-and-birth-match) did not apply to the pair, or applied and gave MATCH;
- the birth evidence is not a full date on 1 January agreeing on both sides, whether or not that match applied (user ruling).

The direct name and birth match applies when the customer supplies a full birth date that is kept, the Profile supplies that date among its own, and a name agrees. Where it does not apply (no full birth date on one side, the full dates apart, no agreeing name) the weight may conclude under its own guards.

**Where it applied and refused, the weight's MATCH is closed, for any of its conditions:**

- the name is common at the configured limit, or cannot be estimated, or no agreeing name has the form the statistics describe;
- a birth-date finding on either side, another Profile date beside the agreeing one, or an agreeing 1 January;
- the genders do not both agree, one missing included;
- no name statistics for the customer's one nationality, the Profile without it, or an unreadable country value;
- counter-evidence that blocks the direct identification match, or an unsettled identification.

The refusal does not affect the NO_MATCH side.

## NO_MATCH by the weight

At stage 3 a person against a Person record is NO_MATCH when all of these hold:

- a NO_MATCH threshold is set and the weight is at or below it;
- at least the set's minimum number of facts, never fewer than two, weigh informatively against the pair. The name alone never concludes; a zero-information term and a term that restates another fact never count;
- no evidence group is support at MEDIUM or stronger;
- no source-quality concern (a suspect date of death, an unparseable Profile value) and no suspect national IDs;
- the Profile's date of birth is not uncertain (the calendar pattern, several or scattered dates);
- the informative facts against the pair beside the name do not all rest on one document (the one-document guard).

The one-document guard: one article about a namesake can state several facts, and one document is one piece of evidence.

| Informative facts against the pair beside the name | NO_MATCH by the weight |
|---|---|
| one stated difference; or several that one same item states all of, even when another item repeats one of them | closed |
| a stated difference without its documents, or with a blank one | closed |
| two stated differences no single document states together (two items, or an attached item and a received page) | open |
| a structured difference (a nationality, or an identification where the set weighs it) beside a stated one | open |

- The name is left out of the guard: it is what puts the article and the Profile side by side.
- A received page is one text, so the guard closes every NO_MATCH that rests on a page person's stated values alone.
- Where the guard closes the NO_MATCH, the stage 3 row decides. A NO_MATCH by the weight has no hard conflict, and the row is kept beside it.

## Evidence against without support

A person against a Person record that stage 3 leaves at REVIEW carries `EVIDENCE_AGAINST_WITHOUT_SUPPORT` when all of these hold (user ruling):

- at least one fact beside the name weighs informatively against the pair, counted as the NO_MATCH by the weight counts them;
- no evidence group is support, at any strength, LOW included: otherwise the evidence points both ways;
- no source-quality concern and no suspect national IDs;
- the Profile's date of birth is not uncertain.

What follows from it:

- A pair with nothing comparable beside the name carries no note: a missing value is not a difference. Nor does a PROBABLE_MATCH. A pair whose NO_MATCH the one-document guard closed carries it when nothing supports.
- It concludes nothing: the decision, the row and the weight stay. It needs no threshold, never reads the weight's sum, and is never the deciding reason, so never the first reason code.
- It stands beside the [review notes that conclude nothing](identity-rules.md#review-notes-that-conclude-nothing); a death before account opening does not remove it.
- What a pair's result makes of it: [leaning of a REVIEW](pair-result.md#leaning-of-a-review).

## Safe bounds of the parameter set

A parameter set may move a judgment within safe bounds only, since a wrong conclusion costs far more than a REVIEW. A set that does any of these is refused:

- a NO_MATCH threshold at zero or above, or a MATCH threshold at zero or below;
- a threshold set with no weighted level;
- a level that states an agreement weighing against a match, or one that states a difference weighing toward one. A partial agreement (a near or far name, a reading variant, a birth date within two years) may weigh either way (not ruled on by the user);
- a far name weighing more toward a match than a near name, a near name the set does not weigh counting as zero (not ruled on by the user);
- fewer than two informative facts against for a NO_MATCH;
- a MATCH on support weaker than HIGH;
- the name, gender, nationality or a stated value as a discriminating group;
- a supplied set under the default's version name or an earlier default's.

Not parameters: the structure (which levels exist, how evidence maps to a level, which groups restate which fact) and the guards that reuse the other identity rules.
