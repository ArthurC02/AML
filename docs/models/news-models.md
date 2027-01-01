# News models: what they learn and when a pair is accepted

The NER role tagger and the event classifier behind the news digest: how they are asked, measured and chosen. Read by `OnnxNewsModel` through `NewsModelReading`; pipeline in `tools/news-model/`, evaluator `tools/Aml.NewsEval` (skill `news-models`).
What the reader does with their answers: [news model reading](../feature/public-text-reading/news-model-reading.md); data, contract and diagnosis steps: [training](training.md).

## What each model answers

- **NER:** which spans name people or organisations, and the role of each mention: `PER-Suspect`, `PER-Victim`, `PER-Official`, `PER-Other`, `ORG-Suspect`, `ORG-Victim`, `ORG-Other`, as BIO tags plus `O`. A labelled witness is trained as `PER-Other`. The retained tagger adds a document-role head; a person's overall role does not say who owns an event or which case it belongs to.
- **Event:** which legal events one sentence states for the entity asked about: a multi-label classifier over event types, certainty variants and `prior`.
- Both start from `bert-base-chinese`. Finding an event word, finding a name and giving the event to the right person and case are separate tasks.
- The event input is `[CLS] form [SEP] marked sentence [SEP]`: 460 characters around the form, every occurrence of the form marked with IDs 1 and 2, at most 512 tokens. NER input is lowercased in ASCII by a flag of the model; event input keeps its case.
- Both are given the traditional reading of a text, whatever script it is written in.
- Rare roles are unreliable whatever the overall NER score (organisation victims above all). Count distinct documents, not spans: one training document can hold over a thousand suspect spans.

## What is asked limits what can be learned

- `prep.py` mirrors `EventQuestions.Asked`; a change to one is a change to both. An event outside these questions gives no training row.
- Asked are: a sentence containing a form of the entity; one following sentence naming no person, for the suspect named last; for every suspect, each sentence naming no suspect (in a judgment only the defendants listed before 主文); for the unnamed suspects, a sentence naming one suspect for a group (等N人), and any other sentence naming a suspect, there for Investigation and Referral only.
- A right answer on a row does not make a right document: an extra entity creates questions, a missed one prevents them, and the reader aggregates and filters afterwards.
- For attribution, score each person at one occurrence of a procedure, and count how often the whole set of people is right. Tell a missing trigger or an unresolved owner from a link lost when the digest is formed, by the reading trace of the [news digest](../feature/public-text-reading/news-digest.md).

## The gate

One selected NER/event pair passes when its **Profile-person F1 is strictly above 0.95 on dev (161 documents) and on dev2 (29 documents), each on its own**, at the runtime threshold 0.40, checked on whole counts: `2TP > 19(FP + FN)` (user ruling). A rounded 0.95 is no pass. A news item is right only when person, role and event all match.

| Measure | Compared with the labels | Use |
|---|---|---|
| Profile person | each labelled suspect in turn is the Profile person, with all written forms as names; people sharing a form are one group; every definite event of the person counts, victims and officials are outside the rotation | the gate |
| Strict end to end (`score_role_event.py`) | document, party, role and typed event with certainty, over every person | reported; most of its misses are co-defendants of long documents |
| Written name (`gold_merge.py`) | every annotated event at 0.40; a fragment of exactly one person's form counts as that person, persons written alike are one name | daily diagnosis |
| Primary NER | exact span and role, greedy decoding | reported |
| Primary event | label decisions on prepared rows | reported |
| KYC aggregate (`kyc=dev`) | one fact a document, owner, event type and certainty | reported |

- Compare a number only with numbers of the same measure and the same label revision. The gate is measured on **revision 09** (`AML_DATA/labels/wi04-rule45-review/sweep281/revision-09`, given as `AML_DATA`), event rows on revision B (dev rows SHA-256 prefix `37b73e56649118f0`).
- Train is for optimization, dev for checkpoints and thresholds, test for the final check.
- **The development sets are not independent of the training text:** 63 of 161 dev and 4 of 29 dev2 documents share a case family with it, and the thresholds and reader rules were chosen on them.
- They hold almost no Profiles at separate places in one event and almost no earlier procedure beside a current one: a gain in ownership cannot be shown on them.

### Wording rules of the labels

The test is whether a KYC reviewer reading the sentence would take the person to have the step.

- *Counted clause.* The step belongs to each person of a set the text closes: every member named, or a roster whose size equals the count. A set left open gives the step only to those named in the step's sentence. A count of premises gives no person a step.
- *Group wording.* A step of the whole case (referred, indicted) belongs to each named suspect or defendant of the case. An action said of a group belongs only to members the text assigns it to. A step on an object or a place belongs to no person.
- *Three states.* A link the text does not support is removed. A link it leaves open is marked undetermined and is no hit, no miss and no false positive.
- *Earlier-case steps* keep their marker. The reader's typed step has no case scope, so a typed key is the union of both scopes and the marker is a key of its own.

### What a link needs

For blind readings of who owns a step. The unit is one occurrence of a procedure (type and position of its trigger); two questions are answered apart, each with its own "unresolved":

- *Case*, once an occurrence: current or another. Both need a cited cue that governs this occurrence; no cue, an ambiguous one or conflicting ones leave it unresolved. Early timing alone makes no other case, and another case alone is no prior record.
- *Person*, once a Profile: linked cites the text that makes the person the one who undergoes the step; who performs, orders or reports it is neither linked nor excluded by that. Excluded cites a closed roster that leaves the person out, or an explicit denial. Silence, the same event type elsewhere, list order and nearness license neither.
- Agreement is taken over the units at least one reader resolved; units both left open are reported beside it, never credited. An absent label is no exclusion.
- Real texts read for this are outside the repository, are no label, score or training example, and come only from sources the user allowed.

## Retained pair

**NER20 / event43**, in `AML_TRAIN/measurements/aml43-pair/` (`ner/`, `ev/`). It is the comparison point for every candidate and **does not pass the gate**. At 0.40:

| Measure | dev TP / FP / FN | dev2 TP / FP / FN |
|---|---|---|
| Profile person, revision 09 | 480 / 42 / 65 (0.900) | 324 / 24 / 34 (0.918) |
| Written name | 508 / 64 / 69 | 353 / 40 / 44 |
| Strict, revision 05 | 489 / 90 / 115 | 347 / 57 / 71 |
| Primary event, revision B | 965 / 257 / 233 | |

- A candidate is adopted only if its gate score rises on both sets by more than two control seeds differ from each other.
- Native weights, from which a new model continues: event `AML_TRAIN/downloads/aml43/models/ev`; the NER needs its `document-roles.safetensors` beside it.
- What the pair was trained on and what can be rebuilt: [tools/news-model](../../tools/news-model/README.md).
- The retained event model uses CLS pooling. Native inference goes through `event_pooling.event_logits`, which reads the saved mode; loading plain `BertForSequenceClassification` weights does not. The runtime refuses an event model with document-context or caption inputs (`NewsModelDirectory`).

### What a Case gets from each model

- **The tagger** finds people the rules miss on a received page: 35 of 35 against 4 of 35 on 14 synthetic articles, and the customer was found and sent to review in 14 of them against 4. It wrongly called 18 of the 35 people victims; the report prints no such role.
- **The event model** changes no decision. It suggests [whose a rule-read event is](../feature/public-text-reading/news-model-reading.md#whose-event). An event the rules do not read is told only when the rules read no event in the whole article, and that happened in none of the 91 development articles with a Profile (one of 30 synthetic ones). The prompt to check two states of one step never fired.
- On 48 event43 Profile replays, all 201 links and Case decisions held. Seven suggestions shared five passages. Of 26 reports comparable in reading order, two on one article each saved one return to a passage. The refusal warning kept both quotes and ownership open. Human time was not measured.
- **Checking the report.** On 24 repeated Profile excerpts the only changes from the rules baseline were pending lines in P12 (10 reports, 16 suggestions) and P13 (5 reports). Statements outside those lines, stored digests and decisions were unchanged. Two cross-sentence controls still suggested the wrong person when the procedure named a job held by someone in the preceding sentence. Both remained pending.
- On 28 excerpts with two masked readings, distinguishing anonymous forms fixed one bail error. Linking sentences and fines raised Profile rule hits from 10 to 21 of 38. With fallback, diagnostic hits rose from 6 to 14/25 and held hits from 5 to 8/13. The model alone covered 29/38. No losses or changed decisions. Pending links fell from 128 to 117 and text from 6,560 to 6,205 UTF-16 units. Passages rose from 35 to 36.
- Ten new excerpts from seven sites showed no gain. Both versions covered 1/3 agreed Traditional Chinese labels and 2/4 Simplified, with no errors on six other-only controls. The model alone covered 6/7. All 13 passages and 40 pending links remained. Neither check estimates production errors or reviewer time.
- **Each reader alone and joined**, for the events of each Profile person on the development sets (864 labels; the pair was chosen on these sets, so its side is flattered):

| | right | wrong | of the labels found |
|---|---:|---:|---:|
| rules | 189 | 23 | 22 % |
| model | 771 | 60 | 89 % |
| rules, with the person [suggested by the model](../feature/public-text-reading/news-model-reading.md#whose-event) | 347 | 34 | 40 % |

- The rules read the step somewhere in the article, whoever's, for 698 of the 864. Left out of the join: the same sentence in another state (45 right, 16 wrong), and steps only the model reads (113 right, 20 wrong), and sentences of another case or naming another person (169 right, 9 wrong: kept out because such an error names the wrong person, and neither a joint list of names nor words such as 「兩人」 kept every one of them out).
- Time a received page, on synthetic articles: rules 24 ms, with the tagger 218 ms, with both 849 ms.

## Reader rules

Each rule after the model is kept because the end-to-end score was worse without it. A change to one is measured like a model.

| Rule | Without it |
|---|---|
| Event bar 0.40 (`EventAnswers.EventThreshold`) | flat from 0.35 to 0.50; a change alters the inference contract |
| One sentence carried after a named suspect (`EventQuestions.CarryOver`) | none, two or three are worse |
| A whole-case sentence only for a suspect with an event of their own, or a listed defendant | worse on both sets |
| Above `ManySuspects`, whole-case sentences give whole-case steps only | worse on both sets |
| One suspect named for a group is read for the others (`NamesGroup`) | worse on both sets |
| Organisations get organisation steps only (`OrganisationSteps`) | worse on dev |
| A bare role word is the one person of that party, else dropped | worse on dev; dropping it always is worse too |
| A judgment's order read by rule (`CourtOrderSteps`) | worse on both sets |
| A judgment's closing formula not asked (`ClosingFormula`); a ruling below gives no prior record (`RulingBelow`); an appeal filed and dismissed is one event | wrong events on court texts |

- **`ManySuspects` counts suspects over the whole document**, so a neutral later sentence that raises the count above the limit can remove links given for an earlier one. Counting at the sentence removes the dependence and does not improve the score.
- `EventQuestions.MaxClassifications` bounds the cost; raising it changed no result.
- No further reader rule is to be proposed on these development sets: their authors have read all of them. Rules on a listed word alone, or fitted to single documents, passed 0.95 here and were removed, since each removed true events or gave an event to the wrong person.

## Limits

- **The errors are attribution: whose step a wording is.** With the asked name replaced by one absent from the text, high-scoring misses still score high: the score does not say who took part.
- **No display bar makes a stated fact almost never wrong:** at 0.95 wrong facts remain and right ones are lost.
- **A model's role cannot clear a suspect.** Trusting its victim or official role would wrongly clear labelled suspects. Only a victim's or an official's role word read by the rules concludes `NOT_HIT`.
- Court releases and commercial media score well below the development sets: most misses there sit in a few documents with many defendants. A row naming several defendants with different dispositions does not establish who has which.
- The simplified-script check used converted Taiwanese texts and says nothing of mainland wording.
- A new training run needs new material first: independent case families with the person-to-step scope labelled, shared steps and explicitly excluded persons of one event included. What tells a member from an outsider must be in the model's input, and invented member and outsider pairs are passed as a control and kept out of the training rows.

## Where things live

Deploying an accepted pair: a new folder named for its version, never a changed one ([apply](../../deploy/README.md)). Pages already kept keep the reading they have ([which news model read a page](../feature/public-text-reading/page-reading.md#which-news-model-read-a-page)), and so do stored news readings of a Case.

| Responsibility | Location |
|---|---|
| Labels | `AML_DATA/labels/`: `v6/ver`, `v6/npa/fin`, `v7/ver`, `v8/ver`, `v9/ver`, `v11/ver` (train only from v7 on), dev corrections `review-current/fix`, dev2 `v10/ver` |
| Guideline and checker | `AML_DATA/labels/tools/guideline.md`, `check.py` |
| Split and rows | `AML_TRAIN/data-r*/` (`split.json` is fixed; `ner-*`, `ev-*`), dev2 `data-dev2/` |
| Evaluator documents | `AML_EVAL`: `dev.jsonl`, `train.jsonl` (the second development set) |
| Records, executed sources | `AML_TRAIN/measurements/`, `AML_TRAIN/snapshots/` |

| Task | Entry point |
|---|---|
| Rebuild rows | `prep.py`, with the fixed split |
| Score a native model on dev | `measure_dev.py ner\|ev <checkpoint> <out>` |
| Export | `export_one.py <checkpoint> <out>`; check graphs, configuration, vocabulary and learned heads together |
| Gate and its diagnostics | `tools/Aml.NewsEval`, modes `wi07` |
| Written name and strict, both sets | `bash tools/news-model/e2e.sh <tag> <pair>` |
| Final test | `measure_dev.py ... --split test --dev-metrics <passing record>` |

- Run the Python tools from `AML_TRAIN`. A folder named `models/ner` or `models/ev` does not say which candidate it holds.
- Caches hold private text. Reuse a tag cache only for the same NER, input and role head; start an event change with a fresh one.
- Old launchers in `AML_TRAIN` may rebuild held-out files or read test: inspect one before running it.

## Tried and not adopted

Do not repeat one of these without a new observation that makes a different result possible.

**Labels and training**

- Case questions for groups and referral, press releases or made-up rows added, labels masked or rebalanced, same-surname contrasts, one-epoch jobs: none rises on both sets.
- Searching the labels for missing or contradictory steps: they are right, the positives are few.
- Document weights, loss weighting, more epochs, checkpoint averages, ensembles: a generalization gap; only low-margin answers move.
- `mmBERT-base`: fails the licence decision, and shares most errors.
- Length-grouped sampler: never run on a GPU; keep the default until a matched run.

**Inputs and structure**

- Heads for document context, trigger binding, captions or predicates, clause rows, a second marker pair, a marked step word, input cut to the clause, scope markers, overlapping views: the owner is mostly stated outside the step's clause.
- An absent name kept in the input, marker brackets dropped, one occurrence marked at a time: no gain on both sets.
- An earlier passage of the person, more carried sentences, a restored roster heading: the missing passage does not explain the misses.
- Whole-text readers (retrieval, or a design on a frozen encoder): far below; a new attempt first shows that it finds the event.

**NER and entities**

- Context rules for roles (witness override, name recovery, weighted vote, surnames in parentheses, shared prefixes): right roles lost for each gain. A witness needs a learned role.
- Perfect spans and roles would lift the strict score by a few points only.

**Admitting or withdrawing answers**

- Thresholds a label or a head, other floors, trigger-word filters: no cut passes; missed earlier procedures score below 0.20.
- Looser limits, or a high score, a suspect cue or a rival's answer admitting a step: false detentions; a member and an outsider pass alike.
- Membership from an equal count, a group cue or a roster read by language models: the event sentence is the same string for both.
- Local clause readings, longer windows, spelling rotations, position rules, occurrence patterns, hand-built resolvers: peers in one span are not told apart, and written patterns do not transfer.
- Procedures added at a high bar: no true one found. Support elsewhere establishes no link, and a missing score or a stronger rival is no exclusion.
- Withdrawing a person's procedure on partly scored units: only when every linked unit is covered and each excludes the person.
- Dropping a detention request because a grant or refusal also stands: a later request may be pending.
- Suppressing an unnamed suspect beside a higher-scored named one: it loses more than it removes.
- Gemma 12B as owner filter, owner proposer or event reader: no better at whose step it is.
- Paired evidence: a second reading in which seven further models (token embedding, earlier context, subject and cast readers, current and earlier participants, owner) and an addition scorer settled whose each event is. With a tagger of its own it scored 497 / 46 / 48 on dev and 341 / 27 / 17 on dev2, against the retained pair's 480 / 42 / 65 and 324 / 24 / 34: not past the gate, and its rules were chosen on these same sets. It took tens of seconds a reading, and the rights to its training text are open. Last present in revision `f57b3cc4`. Reconsider it only with the rights cleared, both gates passed and evidence from independent texts.

**Rule digest**

- BM25 in place of the text rules, or added to the model: no group replaced, no gain. It finds where a quote is, not what it says: the whole article is always read.
- Wider owner forms than the closed accepted ones: a blank costs less than a wrong person.
- Binding a grant or refusal to its own object in the clause: it corrected nothing and lost right ones.
- More offence words, and the person inside 除…外: rare on these sets, which says nothing of others.

**Cost**

- int8, ONNX fusion, padded batches, one encoder pass: fewer people found or a lower score for a small gain.
- Joining wrapped lines outside received PDFs (`PdfText.Unwrap`): no gain on the development sets.

**Other facts on a page**

- Ages, birth dates, gender, ID digits, company or position read beside a name by a model: almost never there, or nothing on the customer record to compare with.
- Financial products by a trained model, by official registers or by an untrained Gemma: the texts seldom name one, and both lookups name products where there are none.
