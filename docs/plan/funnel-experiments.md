# Screening funnel: design under experiment

A proposed way to decide identity: screen widely first, then let accumulated evidence conclude. It is **not in the
product**; nothing here changes a Case. This document holds the design being tested, what the experiments have
established, and what is still open. The rules in force are in
[identity adjudication](../feature/identity-adjudication.md); the points measured so far in
[scoring rule](../feature/scoring-rule.md). The tool is `tools/Aml.MatchEval`
([README](../../tools/Aml.MatchEval/README.md)). The match-weight training rounds ([FS-SYNTHETIC-1](../../tools/Aml.MatchEval/FS-SYNTHETIC-1.md),
[FS-SYNTHETIC-2](../../tools/Aml.MatchEval/FS-SYNTHETIC-2.md)) reproduce with today's commands named there; the
earlier experiments, whose reports are linked at Git revision `8285036`, reproduce only at that revision, as the
README says.

## The unit is the Case

The question the product answers is about one Case: is this customer a Sanction, a PEP or an adverse-news hit
(user, 2026-12-02). It is not a scan of everyone on a list. The experiments below counted pairs of records, most of
them strangers a wide search had brought in, and left the source condition out; their pair counts and "REVIEW pairs a
Case" are diagnostics of the parts, not the measure of the design. The measure is by the Case and list type: answered
HIT or NO HIT, rightly or wrongly, or left in REVIEW, identity and source condition combined; a weak candidate needs
no verdict of its own. The experiments are being restated that way before anything is concluded from them.

## Why

Measured with the tool on the product as it is:

- **Screening loses people.** On a published list (US OFAC SDN, 7,573 individuals) a customer whose name is written
  otherwise than the list writes it is a Case candidate in 16 to 31 % of the trials; the fused search finds 98 to
  100 % ([measurement](../feature/identity-adjudication.md#measured-recall-of-the-index-search)).
- **Deciding leaves most pairs open.** In the synthetic world a same person whose two records agree in every field is
  MATCH in 46 of 1,350 pairs: without a document only the
  [name and birth rule](../feature/identity-adjudication.md#direct-name-and-birth-match) concludes, and it added 10
  MATCHes in 10,026 pairs.
- **The evidence is there.** Ranking pairs by a score separates same from different persons far better than the three
  decision levels do (on the OFAC list, area under the ROC curve 0.988 against 0.752).

## The funnel

Each layer has a purpose, what it may and may not do, and a gate it is measured against (per scenario kind and
overall). A layer that misses its gate is a finding, not something to tune away.

| Layer | Purpose | May | May not | Gate |
|---|---|---|---|---|
| L1 wide screen | nobody on the list who could be the customer is lost | drop a Profile sharing no key with the customer | conclude | 99.5 % of the same persons a search could find; 95th percentile at most 50 candidates a Case; under 20 ms a Case |
| L2 name comparison | exact work only on plausible names | grade the name pair on a fixed ladder and drop "unrelated" unless a document key agrees | conclude | loses at most 0.2 % of the same persons kept; removes at least 80 % of the different persons |
| L3 direct evidence | conclude where one fact settles it | MATCH on a direct document match, NO_MATCH on a validated hard conflict | use a conflict whose known error is clerical | each rule's wrong conclusions 0, with a 95 % upper bound stated |
| L4 accumulated score | conclude the rest by weight of evidence | MATCH above an upper cut, NO_MATCH below a lower cut, REVIEW between | let a missing field count for or against | wrong conclusions within the criterion below, the cuts fixed on one seed and held on other worlds and on an official list |
| L5 text evidence | explain; later settle part of the REVIEW middle | add reasons | change a conclusion | not measured |

L1 is the union of several passes, each surviving a different error: a document key; the exact and reading name keys;
the full birth date with a shared name token; name similarity restricted to a compatible birth date and gender; the
surname's reading with the birth year. Records sharing no name evidence and no document (a former name only, unrelated
aliases, the name in another column, a wrongly decoded name, a placeholder word as a name) are "not findable by the
given data": counted as missed end to end, not against L1.

**Criterion for L4** (replacing "no wrong conclusion anywhere", which the test world makes impossible: it holds, by
design, two different persons equal in every field the records carry): no wrong conclusion in the ordinary kinds on
any world or on the official list; in the rare kinds, wrong only where the two records carry no field that
distinguishes the truth, counted and listed; a 95 % upper bound on each error rate; more same persons concluded and
fewer REVIEW pairs a Case than the product today. The user accepted that limit with the name and birth rule (two records equal in name, full birth date, gender and
nationality may be two persons; confirmed 2026-12-02); what remains the user's choice is the acceptable chance of such
a coincidence, read from the measured table of cuts ([open questions](open-questions.md#identity-policy)). The direct
document match has the same limit ([adversarial set](poc-delivery-plan.md#adversarial-synthetic-set)).

## Scoring formulas compared

All take the fields the product's evidence compares and give one number a pair.

| | Formula | Parameters come from |
|---|---|---|
| A | the points of `ScoringPolicy.Proposed` | set by hand |
| B | Fellegi-Sunter: the sum over fields of log2(m/u), m and u the probability of the agreement level among same and among different persons; u for an exact agreement is the value's frequency | population statistics (u), stated error rates (m) |
| C | B with m and u estimated by EM on unlabelled pairs | the data, no truth |
| D | expected coincidences: the number of other people in the population who would agree this well by chance, as -log10 | population statistics |
| E | logistic regression on the same levels | truth (a reference, not a candidate) |

D is the general form of the name and birth rule in force, which is D on four fields with one cut; in D a missing
field is a factor left out, not a rule that does not apply.

## What the experiments established

**The proposed points do not make a funnel** (`funnel`). At the cuts with no wrong conclusion they conclude 154 pairs
of the world, and the next cut either way is wrong (a duplicated national ID; renewed documents).

**A cardinality limit on the name alone cannot screen a crowded list.** In the world's list of 50,000 today's routes
find 83.3 % of the same persons, the fused Top 10 86.2 %, Top 50 90.4 %, an n-gram floor of 0.5 95.4 % at 470
candidates a Case: the exact tier fills the top of the ranking and a name written wrongly stays below it. On the OFAC
list Top 10 finds 1,108 of 1,114 against 584 today.

**The five-pass union finds what can be found, at a cost the test world exaggerates** (`layers`,
[results](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/LAYERS-RESULTS.md)). Uncapped it keeps 99.70 % of the findable same persons;
capped at 50 candidates 83.78 %; the name grade then removes 7.4 % of the different persons. On the OFAC list the
capped union keeps 99.73 % with a 95th percentile of 36. In the world a customer meets about 30 Profiles of its own
name; on the OFAC list 0.5. With 23.4 million people and a list of 50,000, a name held by N people would have about
N x 0.002 namesakes on the list, so the world's crowd is an artefact of how its background Profiles were
drawn (the second experiment, below, draws the list from a population).

**Formulas with sourced parameters rank best; the first experiment's calibration figures prove nothing.**

| Formula | World: AUC | OFAC: AUC | OFAC: pairs concluded at the 0.1 % cut, wrong |
|---|---|---|---|
| A | 0.72 | 0.986 | 71 %, 0 |
| B | 0.92 | 0.992 | 58 %, 0 |
| C | 0.77 | 0.893 | 50 %, 29 |
| D | 0.92 | 0.998 | 77 %, 0 |

B and D, whose parameters come from population statistics, rank the pairs best in the world and on the official list;
the weights estimated by EM (C) and the points (A) do not. In the crowded world no formula concludes much without
error (D: 1.6 % of the pairs at the zero-error cut). The independent verification of this experiment withdrew three
readings the first report made, and they are not relied on: D's low calibration error on the official list (0.022) was
a coincidence of a collapsed prior and of labels that exist only for the designated targets, nine in ten of them same
persons; the supervised reference (E) had not converged, so nothing follows from it about training on labels; and EM
put the share of same persons among the candidate pairs at 100 % where 0.96 % was observed, so no posterior of this
experiment is usable. The verification also found that the worlds with doubled and halved errors had their name
weights reversed against the frequency table that scores them (rare names made common), which accounts for most of
B's and D's wrong MATCHes there; that the generated addresses are never read as addresses, so no formula saw an
address; and that name frequencies outside the statistics were counted from a pool that includes the pair itself.

**Where the wrong conclusions are.** At the zero-error cut of the regression seed, on a fresh seed and on worlds with
the error rates doubled and halved, formulas B and D are wrong in four kinds only: a Profile a vendor merged from two
persons (concluded NO_MATCH by today's rules before any score), two namesakes with the same birth date, gender and
nationality, competing Profiles, and one changed nationality. Of these only the changed nationality on a sparse record leaves
nothing to tell by; the namesakes and the merged Profile differ in address, employer or a second name, which the
formulas did not read.

**Two faults of the product found on the way**, independent of the funnel: a birth date whose ROC year was converted
wrongly is concluded NO_MATCH as a full birth date conflict (87 of 90 same persons in the world); a merged Profile is
concluded NO_MATCH (12 of 13) where no answer is right. Both are carried in the second experiment (the conflict as
evidence, not a conclusion) and corrected in the product with its outcome.

## The second experiment: a list as dense as a population gives it

The list is a sample of a virtual population of 23.4 million with the name frequencies of the official statistics
(`second`, [results](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/SECOND-RESULTS.md)). A customer then meets 1.2 Profiles of its own name
in a list of 50,000 (0.4 on the OFAC list, 26 in the first world), which confirms the first world's crowd as an
artefact.

**Screening holds up to a list of 50,000 and not at 500,000.**

| Background Profiles | Findable same persons kept (cap 50) | Name grade removes of the different persons | Time a Case |
|---|---|---|---|
| 7,500 | 99.75 % | 79 % | 1.2 ms |
| 50,000 | 99.51 % | 56 % | 3.1 ms |
| 500,000 | 93.38 % | 18 % | 24 ms |

Uncapped the union keeps 99.75 % at every size; the loss at 500,000 is the cap of 50 cutting pairs the n-gram pass
found (one wrong, added or dropped character: 49 to 67 % kept). The name grade's removal gate (80 %) is met only on
the smallest list.

**Deciding: formula D concludes several times more same persons than today with no wrong conclusion in the ordinary
kinds, and no cut is free of error on the rare kinds.** MATCH when the expected number of coincidental persons E is
under the cut, on the pairs today's direct rules leave open (regression seed, 50,000):

| Cut on E | MATCH | Wrong | Wrong in |
|---|---|---|---|
| under 1 | 1,329 | 46 | ordinary kinds 4 (a moved address, a birth digit, a dropped character, a same-name stranger); rare kinds 42 |
| under 0.1 | 910 | 26 | twins with near-identical names 12, competing Profiles 8, namesakes born the same day 6 |
| under 0.01 | 247 | 11 | twins 4, competing Profiles 3, namesakes born the same day 4 |
| under 0.001 | 79 | 1 | namesakes born the same day 1 |

Today's product concludes about 200 same persons MATCH of the 5,474 in this world (3.8 % of those found). The rare
kinds are 5 % of the world by decision, far above their rate in a population (which is what E estimates), so their
counts say where the formula is blind, not how often it would be wrong. Two of them are not blind spots of the data:
twins differ by one character of the name (the weight of a near-name agreement is too high), and competing Profiles
differ in address (two candidates of one customer are scored without regard to each other). NO_MATCH from
disagreement alone: at a floor of 0.01 it concludes 1,418 pairs, wrong on 12 merged Profiles; at 0.1 it is wrong on
386 same persons (renewed documents 155, wrongly converted ROC years 90, changed nationality 75).

**The cost that decides against it as measured: review load.** The wide screen brings candidates nobody concludes:
18.1 REVIEW pairs a Case against 1.1 today at 50,000 (6.7 against 0.8 at 7,500; 39 against 4.9 at 500,000). The
experiment's lower cut read only disagreements; a pair with nothing but a faint name resemblance has none, so it
stays open. A lower cut on the total evidence is the third experiment.

Under the criterion fixed in advance (no wrong conclusion on the regression seed, rare kinds included) formula D
abstains on both sides and the funnel concludes fewer same persons than the product does (2.6 % against 3.8 %); B
keeps one upper cut and is wrong once on a fresh seed and once on the halved-error world, both competing Profiles. So
this configuration is not adopted either.

The `NATIONAL_ID_CONFLICT` conclusions counted wrong in the first experiment were all merged Profiles: the numbers do
differ; what is wrong is settling the identity of a record that describes two persons.

**What the verification of the second experiment changes.** The counts above reproduce to the byte and no truth
leaks into a score, but the population world is not the population it claims: surname and given name were paired
within five bands of character order, which gives probability zero to 155 of the 200 most common full names and too
much to others; every ordinary Case and background Profile is a Taiwanese Han name (no foreign, Latin or compound
names); names outside the tables hold about 90 persons each where the scorer assumes the tables' last row (4,094 or
8,002), so the scorer is 44 to 93 times more cautious than the world it scores; rare-kind Cases keep every field and
share one hard-coded name a kind; about 17 % of the customers have their name scored from the generated list. D's
calibration error of 0.027 is one bin holding 99.7 % of the pairs, not calibration. So the second and third
experiments show direction, not magnitude: that reading a disagreement as evidence removes the wrong NO_MATCHes, that
D concludes several times more same persons, and that the wide screen multiplies the review load are each visible on
the official list as well; the counts themselves wait for a corrected world and a real list of Chinese names.

## The third experiment: disagreements as evidence, the lower cut, the ceiling

Method corrected after the first verification (addresses and titles read as evidence, error-rate worlds keeping the
population's name frequencies, a separate world with shifted frequencies, frequencies estimated without the pair
itself, calibration only where every pair has a label); `third`,
[results](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/THIRD-RESULTS.md). Not independently verified, and run on the population world whose
faults are listed above.

Today's direct rules stay, except that a full birth date conflict and a differing identity number are evidence with
their own levels (a ROC-year offset, a swapped day and month, one digit, a renewal) instead of conclusions; then
formula D. Regression seed, list of 50,000, 10,000 Cases:

| | Product today | Funnel, E under 0.1 | Funnel, E under 0.01 |
|---|---|---|---|
| Same persons MATCH (of those found) | 172 of 4,564 (3.8 %) | 1,241 of 5,213 (23.8 %) | 838 of 5,213 (16.1 %) |
| Wrong MATCH | 1 | 15 | 13 |
| Wrong NO_MATCH | 95 | 0 | 0 |
| REVIEW pairs a Case | 1.1 | 17.9 | 17.9 |

- **Seven times the MATCHes, none wrong in the ordinary kinds on the regression seed.** The wrong MATCHes are twins
  whose names differ by one similar-sounding character (12, at every cut and in every world) and namesakes born the
  same day (1 to 3). Across the other worlds at E under 0.01 the ordinary kinds are wrong once (a dropped character,
  list of 500,000); at E under 0.1 up to 3 times, and 8 times in the world whose name frequencies are shifted against
  the table (the formula trusts the table).
- **No same person is concluded NO_MATCH** where today's rules conclude 95 (wrongly converted ROC years, renewed
  documents, changed nationality): reading a disagreement as evidence removes that error. A lower floor of 0.01 on the
  posterior is wrong on the smallest list (12, a Profile naming two people) and on the OFAC list (4); floors from
  0.001 down conclude almost nothing more.
- **The review load is not solved**: 17.9 REVIEW pairs a Case against 1.1, and no floor moves it. The pairs are
  candidates the wide screen found by shared name fragments; nothing after it removes them.
- **The ceiling**: of the 5,213 same persons found, the fields their records carry allow at most 1,800 under E 0.1
  (1,286 under 0.01); the funnel reaches 1,247 (839). Above the cut the records lack a birth date to the day (3,147),
  a nationality (2,387), a gender (1,792), or the name is common (2,187), in overlapping groups. More cannot be
  concluded from these fields by any formula.
- Deciding one customer's candidates together and weighting a near name by all names within that distance changed
  almost nothing (the twins stay wrong).
- On the OFAC list (labels for the designated targets only): 343 of 939 same persons MATCH against 83 of 584 today, no
  wrong MATCH, 0.53 REVIEW pairs a Case against 0.39.

## The fourth experiment: the name layer and the review load of a list search

On the same population world, with its faults, and by pairs (`fourth`,
[results](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/REVIEW-LOAD.md)); not verified independently. A name layer that keeps only the
customer's name written with one error, or a weaker resemblance with the same birth date, keeps 5,226 of the 5,256
findable same persons and removes 57 % of the different persons a list search brings; the review load of that search
stays at 18.0 pairs a Case. Requiring the same name for a MATCH by score (a near name can only reach REVIEW) ends the
twins' wrong MATCHes: 691 same persons MATCH at E under 0.01 with one wrong MATCH and no wrong NO_MATCH on the
regression seed. Since a Case arrives with its own material, the load of a list search is no longer on the main
line; what carries over is the name rule for a MATCH.

## The fifth experiment: by the Case, as the bank supplies it

Handoffs 087 and 086 (reproduced by the requester, **not yet verified independently**): 10,000 generated Cases on the
corrected population world, each one customer with the Profiles a bank would attach (92 % hold one to three), answered
per list type by folding the product's own assessments: `HIT` when a candidate's assessment is a hit, `NO HIT` when
every candidate is concluded not the person or not meeting the condition, otherwise `REVIEW`. Reproduction and every
table: [Case measurements](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/CASE-MEASUREMENT.md).

| Configuration | Wrong NO HIT | Wrong HIT | Right NO HIT | Right HIT | REVIEW | Cases answered |
|---|---:|---:|---:|---:|---:|---:|
| The product today | 80 | 10 | 1,850 | 104 | 7,942 | 20.6 % |
| Every disagreement read as evidence | 23 | 10 | 416 | 104 | 9,440 | 5.6 % |
| That plus formula D, E < 0.1 | 23 | 101 | 416 | 577 | 8,842 | 11.6 % |
| That plus formula D, E < 0.01 | 23 | 49 | 416 | 399 | 9,088 | 9.1 % |

What it says:

- **By the Case the funnel as tried is worse than the product today.** It answers about half as many Cases. Reading
  every disagreement as evidence removed 57 wrong `NO HIT` at the price of 1,434 right ones: most Cases are truly no
  hit, and the answer a KYC reader needs most often is a `NO HIT`, which the funnel has no way to give. The pair
  counts of the earlier experiments hid this, because they credited each same person found and never the stranger
  cleared.
- **Formula D's probability is not one on attached candidates**: of the pairs it scores above 0.9, 54 % are the same
  person. A candidate the bank attached already shares the name, so the name is counted as evidence twice. No cut on
  E is read from these tables.
- Wrong `NO HIT` on Sanction Cases: 18 today, 1 with disagreements as evidence. The faults behind them (a date in the
  other calendar, a merged Profile) are real and narrow; the cure tried was wide.
- Almost every `REVIEW` Case is left by the identity question, not the source condition (23 Cases by the condition
  alone), and its reader has one candidate to read (median 1, 95th percentile 3). Why identity stays open in them is
  not yet broken down.
- The list search added to a Case found no hit the supplied candidates missed and moved 200 answered Cases to
  `REVIEW`; it stays a side feature.
- On the official lists (1,302 OFAC and 725 Central Election Commission trials) no configuration gave a wrong answer;
  85 to 100 % of those Cases stay `REVIEW`.

The stated criteria are not met; nothing is applied to the product.

### Independent verification of the fifth experiment

Handoff 089 (`aml-antigravity`) reproduced every cell and found no truth read by a decision or a score. It found
these faults in how the Cases are built, which qualify the readings above:

- The 54 % in formula D's top bin came from a prior taken for the whole list and applied to each pair (confirmed;
  corrected in the sixth experiment).
- Most wrong `NO HIT` left after disagreements are read as evidence (20 of 23) come from one role date stamped on
  every PEP Profile, which makes young customers impossible office holders: an artefact of the generator.
- The wrong `HIT` counts are almost all the generator's source-condition label differing from the rule in force (a
  former PEP, an acquittal on a list Profile), not a wrong identity: 0 identity errors at E < 0.01, 4 at E < 0.1.
- Candidates were attached by the generator's ownership, not by name: "the list search gained no hit" was true by
  construction and is withdrawn; 7,919 exact-name collisions a bank would attach were left out.
- 39 % of the Cases are truly a hit (a bank's alerts: a few per cent), which is the main source of the 79 % left in
  `REVIEW`; field presence on each list was found believable.
- The tail of two-character given names is too thin (half of the female tail names have one or two holders).

Handoff 092 corrects the Cases and reruns the fifth to seventh experiments on them.

## The sixth experiment: why a Case stays REVIEW

Handoff 088 (reproduced by the requester, not yet verified independently; tables in
[answers on attached Cases](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/CASE-ANSWERS.md)). No arm answered one Case more than the
product today on any world: the clerical patterns touched no conclusion (the generated calendar error is eleven
years, outside a 1911 or 1912 exception; the 18 wrong `NO HIT` on Sanction remain), and no lower cut concluded.
What it does give:

| Why the product leaves the Case in `REVIEW` | Truly hit | Truly no hit | Cannot be told |
|---|---:|---:|---:|
| Several candidates left open | 802 | 1,120 | 208 |
| Nothing comparable beyond the name | 409 | 576 | 484 |
| Birth date comparable only in part | 749 | 243 | 123 |
| Comparable fields agree, no rule concludes | 862 | 511 | 116 |
| A disagreement that is not a conflict | 748 | 613 | 110 |
| Source condition unknown, other | 176 | 57 | 35 |

- **The ceiling**: the fields present could answer about 39 % of the Cases (3,933 at E < 0.1) against 20.6 % today.
- **The world is not a bank's mix**: nearly half of its open Cases are truly a hit, where a bank's Cases are
  overwhelmingly not; and its Profiles carry no context (country, role, period) of the kind a reader clears a Case
  with. A `NO_MATCH` by evidence cannot be measured on it.
- **Formula D corrected for a candidate chosen by its name** is close to its probability: above 0.9 it predicts
  98.0 % and 98.9 % are the same person (54 % before). The different persons the old form scored high were
  same-name strangers (2,569), family or household (522) and near names (399).
- All 80 wrong `NO HIT` are identity errors (55 of them the calendar conversion); all 10 wrong `HIT` are
  source-condition errors.

The user ruled on 2026-12-02 that a `NO_MATCH` may be concluded on accumulated evidence without one fatal conflict.
Handoff 090 gives the world a bank's share of hits and the context a reader uses, and measures both ends.

## The seventh experiment: a bank's mix of Cases, a NO_MATCH on accumulated evidence

Handoff 090 (reproduced by the requester, not yet verified independently; tables in
[bank-mix Case results](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/BANK-MIX.md)). The share of Cases that are truly a hit is a
parameter (1 %, 5 %, 20 %), the Profiles carry the context a reader uses (country, role and period, title), and a
`NO_MATCH` may be concluded on accumulated evidence (the user's ruling of 2026-12-02). At 5 %, 2,115 Cases:

| Configuration | REVIEW | Right NO HIT | Right HIT | Wrong NO HIT (Sanction / other) | Wrong HIT |
|---|---:|---:|---:|---:|---:|
| The product today | 1,070 | 1,036 | 5 | 0 / 4 | 0 |
| NO_MATCH below 1 %, MATCH above 99 % | 960 | 1,141 | 10 | 0 / 4 | 0 |

- In a bank's mix the product today already answers 49 % of the Cases; the arm adds five points and no wrong
  answer, on every world. Not the clear gain the criteria ask for; the cut stays open.
- Of the 960 Cases still in `REVIEW`, 867 are truly not a hit: 319 with a disagreement present, 193 with a birth
  date comparable only in part, 193 whose comparable fields agree, 104 with several candidates open, 58 with the
  name alone.
- The evidence is there and was under-used: a title of the other gender in 49 % of strangers, a role the
  customer's age makes unlikely in 25 %, against 0 of 19 and 1 of 40 same persons. Rates estimated on a few dozen
  same persons and then smoothed give weak ratios. Handoff 091 estimates them on samples that can carry them.
- The prior alone would have answered no Case; a same-name candidate with nothing else comparable stays `REVIEW`.
- One lower cut erred to the unsafe side in the crowded world at a 20 % share (1 of 235 against 0.05 % predicted).

## The eighth experiment: evidence rates that can carry a cut

Handoff 091 (reproduced by the requester, not yet verified independently; tables in
[sharp evidence](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/SHARP-EVIDENCE.md)). The rate of each evidence level is estimated on
large samples of same persons and of strangers, apart from the share of hits; a birth year exactly 11 off with the
same month and day (a Republic-era year read as a Western one) is evidence, not a conflict. 2,115 Cases:

| Share of true hits | Configuration | REVIEW | Wrong NO HIT (Sanction / other) | Wrong HIT |
|---|---|---:|---:|---:|
| 1 % | The product today | 1,038 | 0 / 2 | 0 |
| 1 % | Calendar pattern + NO_MATCH below 1 % | 785 | 0 / 0 | 0 |
| 5 % | The product today | 1,070 | 0 / 4 | 0 |
| 5 % | Calendar pattern + NO_MATCH below 1 % | 873 | 0 / 1 | 0 |
| 20 % | The product today | 1,216 | 1 / 11 | 0 |
| 20 % | Calendar pattern + NO_MATCH below 1 % | 1,191 | 0 / 5 | 0 |

- **The calendar pattern alone** removes every wrong `NO HIT` of that kind on every world and share and gives up
  no right one. The merged-Profile pattern touched nothing.
- **A NO_MATCH below 1 %** answers about a fifth of the Cases the product leaves open at a bank's share of hits
  (a quarter at 1 %), with fewer wrong `NO HIT` than today and none on a Sanction Case. At a 20 % share it gains
  little. The same holds on the other seven worlds.
- **Not yet supported**: on the fresh seed 2 of 242 candidates just under the cut were the same person against
  0.42 % predicted, which fails the stated safe-side test; whether that is sampling noise is for verification.
- **No MATCH by score**: no candidate reached 99 %. The fields present on a list Profile seldom single a person
  out; a MATCH still comes from a document or from an uncommon name with a full birth date.
- **What is left**: of the 772 truly not-hit Cases still open at 5 %, most are a same-name stranger whose
  comparable fields agree or whose birth date is partial or absent. Nothing on the two records tells them apart;
  they need a reader or a list that carries a birth date.

### The Cases corrected (handoff 092)

The faults verification 089 found are corrected (reproduced by the requester; tables in
[corrected Case world](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/CASE-WORLD-CORRECTIONS.md)): candidates are attached by name under
a stated screening rule, the customer's own Profile like a stranger's; a role's dates follow its holder's birth
date; the truth of a source condition is the rule in force; the tail of given names is repaired. On the corrected
Cases every earlier count moves, and none of the earlier magnitudes stands:

- 10,000 customers give 9,677 Cases with a candidate; for 1,353 customers with a true hit the name screening
  reached none of it (a miss of the bank's screening, counted apart from the decision).
- The product today answers 8 % of those Cases (784; 772 with the calendar pattern in force) and leaves 8,893 in
  `REVIEW`; in the held-out cohort at a 5 % share of hits it leaves 2,428 of about 3,270.
- The wrong `HIT` by the source condition vanish (they were the generator's labels, not the product's reading);
  the wrong `NO HIT` by an impossible age vanish (the stamped role date); the calendar conversion remains the
  main wrong `NO HIT` (12 of 18 before the product change of 2026-12-03).
- A list search added to a Case gains true hits the supplied candidates missed (15 Cases with the product today)
  and moves some 480 answered Cases to `REVIEW`.

The share of Cases left in `REVIEW` moves between a half and nine tenths with how the Cases are generated. No
generated world fixes that number; what the experiments can show is which rule answers more of the same Cases
without wrong answers, not how many Cases a bank will see answered.

### Independent verification of the seventh and eighth experiments

Handoff 093 (`aml-antigravity`) reproduced every table and found the gain above **not established**:

- The requester's rule that no ratio rest on fewer than 200 observations made the scorer merge levels until it
  did, which folded agreeing values into disagreeing ones: an agreeing role-and-age scored as strongly against as
  a birth year fifty years off, an agreeing gender scored against, an agreeing document scored nothing. Most wrong
  `NO HIT` on fresh seeds carried these.
- The context fields were generated knowing the answer: a stranger without a gender field got a title by a coin
  toss (47 % of the other gender, against 15 % on real gender fields), a birth year from a wider range than any
  customer's, and documents at an eighth of a same person's rate.
- Pooled over six fresh seeds the 1 % cut errs to the unsafe side at a 1 % share of hits (3 of 1,024 against
  0.055 % predicted); the single-seed failure reported above was within chance.
- The calendar pattern holds, on theory more than on counts: one stranger in 20,000 shows it (about 7 in 100,000
  full-date pairs), so it reopens almost nothing.
- Of the Cases still open, a core of same-name strangers with only agreeing or missing fields cannot be told
  apart; others carry a usable disagreement the faulty scorer wasted.

Handoff 095 corrects the scorer and the generator, then measures the same evidence as items of the
[scoring rule](../feature/scoring-rule.md).

## The ninth experiment: the corrected evidence model, and points beside it

Handoff 095 (reproduced by the requester, **not yet verified independently**; tables in
[score items](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/SCORE-ITEMS.md), generator assumptions in
[score context](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/SCORE-CONTEXT.md)). The faults of verification 093 are corrected: every
evidence level keeps its own rate, an agreeing value never counts against, each Profile describes its own person,
and the safe-side test is an exact test pooled over six seeds. On the corrected Cases, held-out cohort at a 5 %
share of hits, 3,267 Cases, the product with the calendar pattern in force:

| Configuration | REVIEW | Wrong NO HIT | Wrong HIT |
|---|---:|---:|---:|
| The product today | 2,432 | 0 | 0 |
| Evidence model, NO_MATCH below 1 % | 1,780 | 0 | 0 |
| Evidence model, NO_MATCH below 0.1 % | 2,045 | 0 | 0 |
| Points beside it (band −25, two items or one of −40) | 2,296 | 5 | 0 |
| Points, each item combination held to its own error bound | 2,432 | 0 | 0 |

- The evidence model clears about a quarter of the open Cases on every world (a fifth to a third), and its lower
  tail errs to the safe side (1 same person observed against 4 to 9 expected, pooled).
- The points as tried do worse than the model they came from, for reasons that are choices: the document conflict
  kept its proposed −40 where a different number of the same type measures −5 (documents are reissued), only
  twelve levels were items, and points were rounded to fives. Holding each of 47 item combinations to its own
  error bound admits none: no cohort holds enough Cases for each.
- Handoff 098 writes the model itself as a scorecard (every level an item, the band the cut) and tests confidence
  for the band and for each item, pooled.

## The tenth experiment: the model written as a scorecard

Handoff 098 (reproduced by the requester's verification of the build only, **not verified independently**; tables
in [scorecard](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/SCORECARD.md)). Every evidence level of the model becomes an item whose
points are its log ratio on the scale that gives a full birth date +25, and the band is the cut. Written so, the
card answers what the model answers: at a 1 % cut it leaves 1,803 of 3,267 Cases in `REVIEW` against the model's
1,780 and the product's 2,432 (23 Cases lost to rounding), with no wrong `NO HIT` on that cohort. Measured points
against the proposed ones: a different document number of the same type −5 (proposed −40), an agreeing document
+34 (+40), native-script names differing −37 (−15), a near name −9, a title of the other gender −10, an office
held under 18 −34.

It is not yet a card to approve: 134 items (a row per year of distance between birth dates), bands that differ by
list and name grade, and conclusions from things the [scoring rule](../feature/scoring-rule.md) gives no weight
(another address or employer, a birth year two apart). Holding each item to its own pooled error bound leaves
2,117 in `REVIEW` and holds the whole Sanction band (0 wrong of 236, bound 1.26 % against 1 %). Handoff 100 makes
the card short and honours the rule's zeros, and measures what that costs.

## The eleventh experiment: a card short enough to approve

Handoff 100 (build verified by the requester, **not verified independently**; tables in
[approval card](https://github.com/ArthurC02/AML/blob/8285036/tools/Aml.MatchEval/APPROVAL-CARD.md)). Eleven items in fives, one band (−10; −20 for a
Sanction Case), at least two independent differences, no conclusion beside MEDIUM or stronger support; an address,
employer or location difference and a birth date within two years score 0 as the scoring rule says. Six fresh
seeds at a 5 % share of hits, 19,751 Cases:

| Method | REVIEW left | Wrong NO HIT (Sanction / other) | Wrong HIT |
|---|---:|---:|---:|
| The product today | 14,810 | 0 / 0 | 0 |
| The evidence model (095) | 10,929 | 0 / 1 | 0 |
| The full card (098) | 11,073 | 0 / 1 | 0 |
| The short card | 12,694 | 0 / 0 | 0 |

- Negative items: a name one edit apart −10; native-script names differing under the same romanisation −35; a
  title of the other gender with no gender field −10; an office or event before the customer was 18, −35; a
  birth year more than two years apart on a comparison the product leaves open −30; a different number on a
  comparable document −5.
- What concludes: a near name with a far birth year (1,298 Cases), with a title of the other gender (201), with
  an office before 18 (181), with a different document number (161); no wrong answer in any combination on these
  seeds. On the stress worlds 10 world-and-share runs had a wrong verdict, at most 3 in one.
- Honouring the rule's zeros costs 1,397 conclusions against the full card (another address 779, a birth year
  within tolerance 533, another employer 180).
- **The largest item rests on a field the product does not have**: the far birth year comes from the
  experiment's context (2,765 appearances against 1 from a structured field). Where the product does read such a
  year in text it already acts on it (a birth date stated in attached news with no Profile date concludes; one in
  the Profile notes holds the pair at `REVIEW`). Without that item the card concludes a few hundred Cases in
  14,810.

So the generated Cases say: the differences a reader uses do conclude without wrong answers, and most of them are
facts found in text beside the name, not in the structured fields. What they are worth in a bank's Cases depends
on how often the text states them.

## Independent verification of the ninth to eleventh experiments

Handoff 099 (`aml-antigravity`, read-only; the tables of 095, 098 and 100 reproduce identically, and the faults of
verification 093 are corrected). What it found changes what the three experiments show:

- **The gain rests on fields the product does not have.** Of the short card's 2,116 newly concluded Cases, 2,114
  need one of four observations the experiment attaches to a Profile (a birth year, a gendered title, an office
  year, a historical document); without them it concludes 2. Over half of the model's 652 and of the full card's
  gain rest on them too.
- **The card's "0 wrong" is not a tested zero.** None of the 1,119 open same persons (regression and six seeds)
  showed two of the card's negative items, so no same person was ever exposed to any concluding combination. The
  model's zero on the regression cohort tests 161 exposed hits (bound 1.84 %), 3 of them eligible for the cut.
- **The rates are still made easy.** A same person never holds an office before 18 (drawn without error); the
  near-name strangers are attached by the intake rule (a third of attached strangers, in 94 % of the card's
  conclusions; an intake of exact names would supply none); gendered titles appear on 10 to 40 % of Profiles
  without a gender; a same person never shows a native-script conflict.
- The model and the full card count a same-reading name, which carries no information, as one of the two required
  differences; that is their one wrong `NO HIT`. The short card does not.
- No Case was concluded with every comparable field agreeing or on the name alone.

So the generated Cases do not show that accumulated differences conclude safely: they show that the arithmetic is
consistent and that such evidence, where a list or its text carries it, would decide many Cases. Whether a real
same person shows two such differences is not measured and cannot be on these worlds. The synthetic experiments
end here (user, 2026-12-03).

## The Fellegi-Sunter weight in the product, and its first trained set

The user ruled on 2026-12-03 that parameters trained on generated Cases may be applied in the product and tuned
over time ([decisions](../decisions.md#identity-and-identification)). The mechanism is in the product
([calibration weight](../feature/identity-adjudication.md#calibration-weight)): the weight is part of every
person pair's identity result, and a parameter set with thresholds concludes `NO_MATCH` or `MATCH` at stage 3
under guards. The default set is the second trained set below with thresholds set on 2026-12-06
([match weight thresholds](poc-delivery-plan.md#match-weight-thresholds)).

The first trained set (handoff 109, reproduced by the requester;
[results](../../tools/Aml.MatchEval/FS-SYNTHETIC-1.md), command `fs-train`) takes its observations from the
product's own identity result on the corrected Case world, three seeds each for training, calibration and test:

- 7 of 46 levels get a weight (an exact name, a near name, gender agreeing and differing, a birth date to the
  day and to the year, a different document number). The others were seen fewer than five times on a side or
  came out with the sign against their meaning (nationality, a birth date within tolerance).
- **Both thresholds stay unset.** No same person reached the `NO_MATCH` guard on calibration or test (two
  informative negative facts), and one and four strangers reached the `MATCH` guard; a zero over that exposure
  bounds nothing (299 exposed pairs are needed for 1 %).
- So the trained set concludes nothing: on 9,246 held-out Cases at a 5 % share of hits, 7,434 stay in `REVIEW`
  with it and without it.
- The generated world carries almost none of the text the product reads beside the fields (a gender or an age
  stated in news, a birth date in Profile notes): the trainer injected none. That is why the guards are not
  reached; the next set is trained on a world that carries such text at stated rates.

### The second trained set, on a world that carries the text the product reads

Handoff 110, built by an Opus writer in place of `aml-codex` and reproduced by the requester
([results](../../tools/Aml.MatchEval/FS-SYNTHETIC-2.md), `fs-train ... version=2 text=fs-text-world.json`). The
generated Cases now carry a gender, an age or a birth date stated in attached news and birth years and dated acts
in Profile notes, written for the Profile's own person at stated rates, with three settings of the error rate
(0.5 %, 2 %, 5 %); over 99 % of the news sentences and 94 % of the notes birth years are read back by the product.
The notes read-back is counted by the review note's reason code (`NOTES_BIRTH_DATE_CONFLICT` among the pair's
codes) and reproduces with the same command; the trained parameter set is unchanged by that count.

- 12 of 46 levels get a weight; the five new ones are the stated levels (an age agreeing +3.6 bits, differing
  −3.7; a birth date differing −3.3; a gender agreeing +0.6, differing −2.3).
- **Both thresholds stay unset at every setting.** At the 5 % error rate 5 same persons reach the `NO_MATCH`
  guard on other lists and none on Sanction (299 and 598 are needed); 1 and 4 strangers reach the `MATCH` guard.
  About sixty times as many Cases would be needed. The set decides nothing, on this world or on the first.
- With the text, the product's existing rules decide more: `REVIEW` falls from 7,434 to 5,639 of 9,246 Cases at
  a 5 % share of hits. At the 5 % error rate 4 of the newly decided are wrong `NO HIT` by `STATED_DOB_CONFLICT`
  (an attached item about a namesake, or a year off by ten): the cost of that rule under this assumption, 15 at a
  20 % share.

So generated Cases at honest rates cannot bound a threshold for the weight to these limits. The user chose on
2026-12-03 to make this second set the product's default, its numbers and policy lists parameters, and ruled on
2026-12-06 that undecided policy numbers are decided from the statistics of the existing data; the thresholds set
by that ruling, and why the bound is still not met, are in [match weight thresholds](poc-delivery-plan.md#match-weight-thresholds)
([decisions](../decisions.md#identity-and-identification),
[calibration weight](../feature/identity-adjudication.md#calibration-weight)).

The wrong `NO HIT` of the product itself in these cohorts (2 and 3 Cases at 5 % and 20 %) are the constructed
case of a person whose registered gender was amended, closed by `GENDER_CONFLICT`: the accepted cost of that rule.

## Open

- A `NO_MATCH` from accumulated differences the product already records (a near name with another independent
  difference; the card's points): approved by the user on 2026-12-03 before verification 099 showed its zero
  untested; it is the user's to confirm or withhold with that known.
- The calendar pattern is in force in the product (user, 2026-12-03): a full birth date exactly 11 years off with
  month and day equal is no conflict, `DOB_CALENDAR_YEAR_PATTERN`
  ([birth-date tolerance](../feature/identity-adjudication.md#birth-date-tolerance)).
- Real labelled Cases: every number here is from generated Cases or from a published list whose customer side is
  derived from the list itself.

## Sources

- Fellegi and Sunter (1969), A Theory for Record Linkage. Winkler, [Using the EM Algorithm for Weight Computation in the Fellegi-Sunter Model](https://www.census.gov/content/dam/Census/library/working-papers/2000/adrm/rr2000-05.pdf).
- [Splink: term-frequency adjustments](https://moj-analytical-services.github.io/splink/topic_guides/comparisons/term-frequency.html).
- Papadakis et al., [Blocking and Filtering Techniques for Entity Resolution](https://arxiv.org/abs/1905.06167); [Benchmarking Filtering Techniques for Entity Resolution](https://arxiv.org/pdf/2202.12521).
- Belin and Rubin (1995) on calibrating false-match rates, as discussed in a [Census working paper](https://www.census.gov/content/dam/Census/library/working-papers/2007/adrm/rrs2007-05.pdf).
- Allen and Hatfield (2025), [Can LLMs Improve Sanctions Screening in the Financial System?](https://www.federalreserve.gov/econres/feds/files/2025092pap.pdf) (a cascade with a lower and an upper bound).
- [Oracle Customer Screening matching guide](https://docs.oracle.com/en/industries/financial-services/ofs-analytical-applications/customer-screening/8.1.2.9.0/csomg/matching.html); Wolfsberg Group, Guidance on Sanctions Screening (2019).
- Collender et al. (2020), [Machine-learning classifiers for logographic name matching](https://arxiv.org/abs/2001.01895).
