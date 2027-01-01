# Measurements

What was measured and must not be tried again as it was, and the limits that stand behind the rules in force. The tools are `tools/Aml.MatchEval`, `tools/Aml.StageEval` and `tools/Aml.NewsEval`.
The sets are described in [Golden Cases](golden-cases.md#generated-sets); the models' own figures are in [training](../models/training.md).

## How a result is judged

- **The primary identity measure is the decided rate**, the share of pairs concluded MATCH or NO_MATCH without a reviewer, guarded by the precision of automatic MATCH and of automatic NO_MATCH. A system that leaves every pair to review is worthless.
- **The unit is the Case**, per list type: HIT or NO HIT, rightly or wrongly, or left in REVIEW, identity and source condition combined. Counting pairs hides the NO HIT a reviewer needs most often. A measure runs through the Case output, never one component's count.
- No wrong conclusion is accepted in ordinary kinds; in rare kinds only where the two records carry no field that tells the persons apart. State a 95 % upper bound on each error rate: 0 wrong of n bounds it at about 3/n.
- The share left in REVIEW on generated Cases is the generator's, not the product's. A generated world only shows which rule answers more of the same Cases without a wrong answer.
- Every pair measured so far is synthetic or derived from a public list. No target rate or latency is set.

## Direct matches: limits

**The direct identification match asks for number, type and issuing country.** Do not loosen it:

- the number alone, or a missing issuing country taken as agreement, gave wrong MATCHes: another holder of the same number. A missing country must not count as agreement;
- asking for the birth date too gave up right MATCHes and still did not close the limit below.

**Known wrong MATCH**: a recycled passport number on a record that has no birth date, or only the customer's birth year. No rule over these fields can see it.

The generated sets do not hold, so the [direct matches](../domain/identity-rules.md#direct-matches) are not measured on:

- a stranger who shares both the number and the full birth date;
- a relative's record that carries the customer's identification;
- a Profile with several identifications of one type;
- a vendor's estimated birth date on a day other than 1 January.

## Match weight thresholds

- `matchAtOrAbove` is 23.61, by the user's ruling. It is one bit above the highest weight of a different person in any measured set, training included. Do not take the least strict threshold without a wrong pair: it lay 0.06 bit from the nearest one.
- **The error bound is not met**: 0 wrong of 74 bounds the error at 4.1 %, above the 1 % that `fs-train` holds a cut to. Derive the threshold again when labelled real pairs exist.
- A pair the direct name and birth match refused is closed to the weight. Without that guard a rare Chinese name with its full birth date passes the threshold above that rule's limit of namesakes.
- **No lower threshold is in force.** The derived −7.07 was reached only by pairs that rest on one document. The one-document guard closes those, and built pairs still pass it wrongly: two excerpts of one report under different ids, two reports about one namesake, a wrong gender in one item beside a compatible age.
- A level seen fewer than five times on a side, or with the sign against its meaning, gets no weight. The trained sets are described in [FS-SYNTHETIC-1](../../tools/Aml.MatchEval/FS-SYNTHETIC-1.md) and [FS-SYNTHETIC-2](../../tools/Aml.MatchEval/FS-SYNTHETIC-2.md).

## Screening funnel: not adopted

Screen widely, then let accumulated evidence conclude. The [match weight](../feature/identity-adjudication/match-weight.md), the calendar pattern of birth dates and the points of the [scoring rule](../feature/identity-adjudication/scoring-rule.md) came from it; the rest was measured worse. The reports are at revision [`8285036`](https://github.com/ArthurC02/AML/tree/8285036/tools/Aml.MatchEval), not in the tree.

- **Wide screen as the main line**: about 18 REVIEW pairs a Case against 1, and nothing after it removes the faint resemblances. Its cap of 50 candidates also cuts names with one wrong character from a list of 500,000.
- **Name ranking alone**: cannot screen a crowded list, since exact names fill the top.
- **MATCH by score with a near name**: lets twins match at every cut tried.
- **Every disagreement as evidence instead of a conflict**: gives up far more right NO HITs than the wrong ones it avoids.
- **Weights by EM without labels, or points set by hand**: rank pairs worse than weights from population statistics.

**NO_MATCH by accumulated differences is not shown safe**, although the user approved the direction:

- the gain rests on fields the product does not have (a birth year, a gendered title, an office year or a historical document the experiment attached to the Profile);
- its zero wrong is untested: no same person in the set showed two negative items;
- the same persons were generated without the errors that would expose the rule.

**What no formula can do**: tell apart a same-name stranger whose fields agree or are missing. Most differences a reader clears a Case with stand in the text beside the name, not in structured fields.

**Not to repeat**:

- estimating evidence rates on a few dozen same persons;
- merging levels until each has enough observations: agreeing values came out as evidence against;
- generating context fields with the answer known;
- applying the prior of the whole list to candidates already chosen by name;
- counting a same-reading name as one of two required differences;
- judging a cut on one seed.

## Advisory signals

- **The [native-script name conflict](../domain/comparison-rules.md) may not conclude yet**: it wrongly signals a pair of variants that stands in neither character table (喆/哲). The tables must first cover the variants real data holds.
- The implausible age at a dated document, a birth date in the Profile notes that conflicts, and a death before the account opening signal only strangers on the real-shape set, by construction.
- A page's stated age within two years stays neutral. Counted as a birth-year agreement it raised more near strangers than customers.

## Real material

Measured on public releases, judgments and news pages, with the rules only:

- beside a full name an age, a birth date, a gender or ID digits almost never stand, so the [stated-value conflict](../domain/stated-values.md) rarely fires, and no veto is built on a gender beside the name, on an age read through an anonymised form, or on ID digits;
- only district-court criminal judgments give ages beside a full name; elsewhere the name is masked or short. More labelled ages must come from there;
- a company and position beside a named person is common, and not read: the customer record has no employer field to compare;
- the attached news of the few supplied exports carries no usable URL, so an item can only go to the platform as text (`readText`).

## Names in a text

- A certain age beside a full form of the name was never another person's; beside any other form it often is, so it never concludes there.
- No rule derives a shorter form of a full name: no labelled short form follows from one.
- **Not guarded** in a name without Chinese characters: a word of one repeated letter, initials written together, a title before one word taken as a full form, a two-word form inside a longer different name.
- The stage and relevance readers (`SentenceText.MentionsAnyName`, `RulingText`, `AmlRelevanceStated`) find a name by containment, so an alias An is found inside than. Reading whole mentions changed no stage vote, so they stay.

## Victims and officials

- **Only a stage of conviction lifts the NOT_HIT** of a person the rules read as a victim or an official. Any stage would lift it for a third of the labelled non-suspects: the sentence of the indictment gives the prosecutor or the victim its stage.
- The sets show that this costs nothing, not that it catches a convicted official: they hold none.
- Not measured: a stage given by a model for these persons, and a defendant who is a lawyer or official with no 被告 before any mention of the name.

## Page assessment

Measured with another model than the deployed one, on invented forum pages and a few public articles ([the rule](../domain/source-admission.md)).

- **The model judges.** A keyword list misses indirect forum wording, so no cheap first pass stands before it.
- **The whole page is sent**, in overlapping pieces only when it exceeds the context: the first 4,000 characters miss half of the long threads.
- **The tier follows from the category by a fixed rule**, not from the model.
- Do not ask for the event alone, and do not filter by the model's own answer that a party is named: both missed more negative pages. Whether there is anyone to match is settled by extraction.
- A prompt reworded with explicit rules was not adopted: it lowered more key pages.
- The parties are listed in the same call. About three in ten names listed are not parties, so a listed name may propose a candidate and never weighs as evidence.
- **Known residual**: an ending that says the text above was only a sample, then another page, turns almost every negative page into `NONE`. Marked lines and fences do not stop it; they do stop plain instructions, false notices and claims of fiction.
- Not measured: other attack wordings, a name copied with a line mark inside (it is dropped), a page of very many very short lines, real forum or social pages, complaint statistics.

## Firm names

- A registered company's name is almost always its own, but a sole proprietorship may share its stem, and a scheme may pass itself off under a known firm's name. **A name alone does not show that a page's firm is the customer**: it proposes a candidate and stays REVIEW until a rule is measured on pairs whose truth is known.
- A company without a comparable number is found by its stem only from four characters on.
- `Aml.MatchEval entity-match` shows that the equal registration number rule does what it says, not how often real records carry a number.

## Text cleaning

Text the rules read is folded only by the length-preserving [reading fold](../feature/parties-and-lists/text-cleaning.md), and the searched name with it: with the text folded alone, stages are lost. Three hard limits:

- **No full NFKC**: it turns full-width punctuation into ASCII, circled numbers into digits and an ellipsis into dots, which changes rule decisions.
- **The input of the news models and the stage classifier may not change without retraining**: they were trained with their own per-character NFKC.
- **No cleaning that changes length**: offsets and quotes are promised against the stored text.

## Cost of a pinned page

`readText` asks for every pinned page, with or without an alert, since the platform must not learn which page has one. With a language model each web page costs one stage call for each of its readable persons, and each page or item one article-facts call, list news first.
