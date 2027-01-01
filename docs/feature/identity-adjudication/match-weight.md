# Match weight

Decided here: how the evidence of a person pair is summed as a Fellegi-Sunter weight, which parameters it uses, and when it concludes at stage 3.
Code: `FellegiSunter.Weigh`, `WeighedPair` and `FellegiSunterParameters` in `src/Aml.Core/IdentityAdjudication/MatchWeights/`.
Rules: [match weight](../../domain/match-weight-rules.md), with its guards and safe bounds; why it may conclude: [decisions](../../decisions/identity.md).

## Terms

- Each compared group gives one level (`GROUP:LEVEL`, all in `FellegiSunter.Senses`), weighing log₂(m/u): m is the share of same persons at that level, u the share of different persons at it by chance. The sum is never a probability.
- Which evidence gives which level is code (`LevelOf`); every number is in the parameter set. A group that is missing, uncertain or not comparable gives no term. A birth-date conflict, the calendar pattern and an agreement with scattered dates give none either.
- A level the set does not give weighs 0 and is listed with m and u null, never guessed.
- **One exception, the far name.** Where the set gives `NAME:PARTIAL_FAR` nothing and `NAME:PARTIAL_NEAR` weighs against, a far name takes the near name's parameters and says so in `parametersFrom`. The trained default needs it: no same person in training had a far name, so the level was not retained ([training notes](../../../tools/Aml.MatchEval/FS-SYNTHETIC-2.md)). At 0 a worse name would count less against a pair than a better one.
- **One term a fact.** `FellegiSunter.RestatementFamilies` says which groups restate gender and which birth. The first group that gives a level stands for the fact, whether or not the set weighs it; the others are listed at 0 with `restates`.

### u from the pair

- With k Profile birth dates, a birth level's u is k times the set's, capped below 1: agreeing with any one of several is that many times as likely by chance.
- Where the [direct name and birth match](identity-decision.md#direct-name-and-birth-match)'s statistics apply, `NAME:EXACT` takes as u the largest namesake estimate among the agreeing names over the population (source `NAME_STATISTICS:<country>`).
- Here a name in the full-name table does not count as the most common, unlike in that match. Each choice is the cautious one for its use: the exact-name term must never be larger than the commonest agreeing name allows.
- An agreement whose u passes its m weighs 0, not below.

## Parameter set

`FellegiSunterParameters` is the one home of every number and list the weight and its two rules read. The default, `fs-synthetic-2-t1`, is the trained set `tools/Aml.MatchEval/fs-synthetic-2.json` with the upper threshold added and nothing else changed; a test keeps them equal.

- **`matchAtOrAbove` is 23.61**, one bit beyond the worst wrong pair in any measured set. It is in force by user ruling, although the measured sets bound the error rate only at 4.1 %, above the 1 % the training holds a cut to.
- **`noMatchAtOrBelow` is null, so the weight concludes no NO_MATCH by default.** The derived −7.07 is withheld: every measured pair that reached it rested on one document, and a document id is no origin, so two reports about one namesake would pass the one-document guard. Setting it needs an origin for a news item (copies grouped) and stated values attributed to the Profile's person rather than a namesake. A supplied set may set it at the bank's own risk.
- Both thresholds are to be derived again when labelled real pairs exist.
- The remaining fields and what is refused are in `FellegiSunterParameters.Validated`; which bounds are rules: [safe bounds](../../domain/match-weight-rules.md#safe-bounds-of-the-parameter-set).

### A supplied file

`Identity:FellegiSunterParameters` is a path, read at the start by `MatchWeightConfiguration`.

- A field left out takes the default's value, but a given `levels` object replaces the whole table: a trained table is one whole and is never merged.
- **A file that leaves a threshold out inherits the default's.** To keep the weight from concluding, set both thresholds to `null`.
- The version may not be the default's nor an earlier default's, so the lineage tells them apart. A new default set adds its predecessor to `EarlierDefaultVersions`.
- Strengths and groups are written as one exact code each (`MEDIUM`, `DATE_OF_BIRTH`). An unreadable file, an unknown field or a refused value stops the start.
- The start logs the version in force and each threshold or "not set"; the revision's lineage names the version.

## NO_MATCH by the weight

`WeighedPair.NoMatchHolds` gives `FS_WEIGHT_NO_MATCH`, the stage 3 row kept; the conditions: [NO_MATCH by the weight](../../domain/match-weight-rules.md#no_match-by-the-weight).

- The one-document guard is `NegativesRestOnOneDocument`. A fact counts as read from a text when its group is a `STATED_*` one or its evidence [names its sources](values-stated-in-news.md#documents-the-evidence-rests-on), so a new reader of text must fill `Evidence.Sources` or its value passes as structured.
- Where the guard changed the outcome, `FS_WEIGHT_NEGATIVES_ONE_DOCUMENT` follows the row's codes.
- `AgainstWithoutSupport` counts the same facts but needs no threshold, so it works under the default set.

## MATCH by the weight

`WeighedPair.MatchHolds` gives `FS_WEIGHT_MATCH`, without a row; the conditions: [MATCH by the weight](../../domain/match-weight-rules.md#match-by-the-weight).

- What stands against the pair is `ComparedPair.BlocksMatch`, the same question the [direct identification match](identity-decision.md#direct-identification-match) asks, and any term at or below `informativeNegativeWeight`.
- **A pair the direct name and birth match applied to and refused is closed** (`DirectNameBirthMatch.Read` is not null). Without this the weight would reach the threshold at about 149 namesakes, above that rule's limit of 100. A common name says `COMMON_NAME_NO_DIRECT_MATCH`; any other refusal says `DIRECT_NAME_BIRTH_NOT_MET`, only where it changed the outcome.
- `DirectNameBirthMatch.RestsOnFirstOfJanuary` closes an agreeing 1 January also where that match did not apply. Under the default set such a pair never reaches the threshold; a supplied set may.

## Limits of the default set

- Its m and u are the assumptions of the generator that made the training Cases, not bank data. That is why both rules carry guards.
- Its MATCH side concludes almost nothing: without the name statistics' u its levels sum to about 8.6 at most, so 23.61 needs a rare exact name with a HIGH support other than a shared full birth date.
- The product only weighs. A set is estimated outside it by `tools/Aml.MatchEval` (`fs-train`); its results: [measurements](../../development/measurements.md).
