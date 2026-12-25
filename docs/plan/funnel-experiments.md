# Screening funnel: what the experiments concluded

Screen widely, then let accumulated evidence conclude: a design tried on generated Cases in eleven experiments, and **not adopted**. What reached the product from it is the [match weight](../feature/identity-adjudication.md#calibration-weight) with its trained parameter set, the [calendar pattern](../feature/identity-adjudication.md#birth-date-tolerance) and the measured points behind the [scoring rule](../feature/scoring-rule.md). The user ended the synthetic experiments on 2026-12-03. The reports and tables are in `tools/Aml.MatchEval` at Git revision [`8285036`](https://github.com/ArthurC02/AML/tree/8285036/tools/Aml.MatchEval) and reproduce there; the training rounds reproduce with today's commands ([README](../../tools/Aml.MatchEval/README.md)).

Every number here is from generated Cases, or from a published list whose customer side is derived from the list itself. They show direction, not a rate a bank would see.

## How to measure

- **The unit is the Case**, per list type: answered HIT or NO HIT, rightly or wrongly, or left in REVIEW, identity and source condition combined (user, 2026-12-02). Counting pairs hides the answer a KYC reader needs most often, the `NO HIT`.
- **The criterion**: no wrong conclusion in the ordinary kinds on any world or on an official list; in the rare kinds, wrong only where the two records carry no field that tells the persons apart; a 95 % upper bound on each error rate. Two records equal in name, full birth date, gender and nationality may still be two persons, a limit the user accepted with the name and birth rule (2026-12-02); the acceptable chance of it is [open](open-questions.md#identity-policy).
- **The share left in REVIEW is the generator's, not the product's**: between a half and nine tenths, by how the Cases are made. A generated world shows which rule answers more of the same Cases without wrong answers, nothing else.

## What the experiments established

| Subject | Conclusion | Measured |
|---|---|---|
| Wide screen (union of five passes, at most 50 candidates) | holds up to a list of 50,000, not at 500,000: the cap cuts names with one wrong character | findable same persons kept 99.51 % at 50,000, 93.38 % at 500,000; US OFAC SDN list 99.73 % |
| Limit on the name ranking alone | cannot screen a crowded list: exact names fill the top | Top 10 of the fused search 86.2 %, Top 50 90.4 % (list of 50,000) |
| Review load of a wide screen | decides against it as the main line: nothing after it removes the faint resemblances, and a Case arrives with its own material | 17.9 REVIEW pairs a Case against 1.1 |
| Which formula ranks pairs best | those whose parameters come from population statistics (Fellegi-Sunter, expected coincidences), not weights by EM without labels, nor hand-set points in a crowded world | AUC on the OFAC list 0.992 and 0.998 against 0.893 (EM); points 0.986 there, 0.72 in the world |
| MATCH by score | needs an equal name: a near name lets twins match. By the Case it added wrong answers, and at evidence rates estimated on large samples no candidate reached 99 % | 12 twins wrong at every cut tried |
| Every disagreement read as evidence instead of a conflict | worse by the Case: it gives up right `NO HIT`s | 57 wrong `NO HIT` fewer, 1,434 right ones fewer, of 10,000 Cases |
| A Western year misread from a Republic-era one (exactly 11 off, same month and day) | no conflict; in force (user, 2026-12-03) | removed every wrong `NO HIT` of that kind and no right one; about 7 in 100,000 stranger pairs show it |
| NO_MATCH on accumulated differences (user's ruling, 2026-12-02) | clears about a quarter of the open Cases, but its safety is **not shown** | see below |

**Why the NO_MATCH by accumulation is not shown safe** (independent verification of the last three experiments):

- the gain rests on fields the product does not have: of the 2,116 Cases the short card of eleven items newly concluded, 2,114 needed a birth year, a gendered title, an office year or a historical document the experiment attached to the Profile;
- its 0 wrong is an untested zero: none of the 1,119 open same persons showed two negative items, so none was exposed to a concluding combination;
- a same person was generated without the errors that would expose the rule (never an office before 18, never a native-script conflict).

What remains true: a same-name stranger whose fields agree or are missing cannot be told apart by any formula on the two records; most differences a reader clears a Case with are facts in the text beside the name, not structured fields.

**Not to repeat**: estimating evidence rates on a few dozen same persons; merging levels until each has enough observations (agreeing values came out as evidence against); generating context fields with the answer known; applying a prior for the whole list to candidates already chosen by name (54 % same persons above a predicted 0.9; 98.9 % once corrected); counting a same-reading name as one of two required differences; judging a cut on one seed.

## The trained parameter sets

The user ruled on 2026-12-03 that parameters trained on generated Cases may be applied in the product and tuned over time, and on 2026-12-06 that undecided policy numbers are decided from the statistics of the existing data ([decisions](../decisions.md#identity-and-identification)).

| Set | World | Levels with a weight | Guard exposure (needed for a 1 % bound: 299; Sanction 598) |
|---|---|---|---|
| [FS-SYNTHETIC-1](../../tools/Aml.MatchEval/FS-SYNTHETIC-1.md) | corrected Cases, no text | 7 of 46 | no same person reached the `NO_MATCH` guard; 1 and 4 strangers the `MATCH` guard |
| [FS-SYNTHETIC-2](../../tools/Aml.MatchEval/FS-SYNTHETIC-2.md), the default | the same with an age, gender or birth date stated in news and notes | 12 of 46 | at most 5 same persons (none on Sanction); 1 and 4 strangers |

A level seen fewer than five times on a side, or with the sign against its meaning, gets no weight. Training set no threshold: generated Cases at honest rates cannot bound one (about sixty times as many would be needed). The thresholds in force and why their bound is still not met are in [match weight thresholds](poc-delivery-plan.md#match-weight-thresholds).

With the text in the world the product's own rules decide more (REVIEW 7,434 to 5,639 of 9,246 Cases at a 5 % share of hits); the cost at a 5 % error rate in that text is 4 wrong `NO HIT` by `STATED_DOB_CONFLICT`, 15 at a 20 % share. The other wrong `NO HIT`s there (2 and 3) are persons whose registered gender was amended, the accepted cost of `GENDER_CONFLICT`.

## Open

- A `NO_MATCH` from accumulated differences the product already records (a near name with another independent difference): the user approved it on 2026-12-03, before the verification showed its zero untested; it is the user's to confirm or withhold with that known.
- Real labelled Cases: none exist yet.
