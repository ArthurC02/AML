# Stage models and stage rules: how a change is measured

How a change to a stage rule, the vote, the classifier or the language-model reader is judged, through `SourceConditions.Determine` with `tools/Aml.StageEval` (skills `measure-stage`, `prune-rules`, `gemma-stage`, `label-data`).
The vote itself: [legal stage](../domain/legal-stage.md); the readers in code: [stage readers](../feature/public-text-reading/stage-readers.md); data and jobs: [training](training.md).

## What is judged

The legal stage is advice to the reviewer. Two numbers per measured set decide, both taken through the system's own entry (an adverse-media Profile with the news attached):

- **precision of the automatic stage**: of the persons all three readers agree on, how many get the reference stage;
- **coverage**: how many persons get an automatic stage at all.

The rule:

- **A changed reader, rule or vote is adopted only if**, on each of the six development sets, precision is not below the current one, and coverage rises on the sets it is meant for. The held-back sets are then computed once, as a check.
- **A stage rule may go** when no set's precision falls. Coverage and the rules-alone count are reported and decide nothing.
- A rule a Golden Case needs stays whatever the measure says (`OrderUnderHeading`: AUG-02-22).
- Each reader's own count is a diagnostic.

User rulings, not to be reopened without the user: no hosted model joins the vote, no second open-weight language model is tried, and no further work goes into coverage, since the stage changes no Case result. An undecided stage is shown as the readers' answers with their quotes. A hosted model, if ever used, is to veto, not to add decisions.

## Measured sets and their boundaries

| Set (persons) | Kind | Use |
|---|---|---|
| dev (185), dev2 (126), v9 (390) | reports, press releases, judgments | development: may be looked at |
| accept (114), accept3 (172), accept4 (257) | court press releases | development: may be looked at |
| v11 (362), accept5 (148) | reports; court press releases | held back: aggregate counts once, at the end of a change; texts, answers and per-person rows never opened |

- Train shares no document id and no text with any of the eight; the builders assert it. Never move a document between train and evaluation.
- Reference stages of the report sets come from the annotated events (`gold.py`); those of the court sets from two blind passes, keeping the persons both give the same stage (`tools/labels/merge.py`).
- **Two label conventions are in use, and a set's reference must follow its kind of document.** Court releases follow the court brief: a detention ruling is INDICTED, steps of another case count. Reports, press releases and judgments follow `gold.py`: earlier cases are excluded, a step that is no stage is ALLEGED, a co-actor tried separately with no stated step is UNKNOWN. Under the wrong one a right vote counts as wrong.
- The sets hold suspects only ([others](#persons-who-are-not-suspects)).
- The documents that validated the second look are spent: a new second-look rule needs fresh ones.

## Where things live

| Responsibility | Location |
|---|---|
| Evaluator | `tools/Aml.StageEval`: runs the real ONNX classifier and replays the language model's answers. `sets=` defaults to `AML_TRAIN/measurements` (`report/`, `court/`), `onnx=` to `AML_STAGE_MODEL`, else aml47 below `AML_TRAIN`, `out=` to `AML_STAGE_EVAL_OUT`; without the variables it uses the temporary folder |
| Rows, trainer, scorers, ONNX export | `tools/stage-model/`; outputs under `AML_STAGE_WORK` |
| Classifier in force, aml47 | `AML_TRAIN/downloads/aml47/onnx/` (`model.onnx`, `vocab.txt`, `labels.json`), a `bert-base-chinese` with a 7-way head; a deployment names it in `StageModels:ClassifierDirectory` |
| Language-model jobs | `tools/llm-stage/` |
| Replayed answers | `AML_TRAIN/downloads/answers-20261123/gemma4_12b-it-q4_K_M/`: one person a call, the runtime prompt |
| Prompt | `src/Aml.Infra/PublicTextReading/Llm/stage-prompt.txt`; there is no second copy |
| Rule pruning | `tools/stage-rules/prune.py` |
| Labelling | `tools/labels/`; labels in `AML_DATA/labels/` |

## Decisions in force and their evidence

The baseline a change is measured against: what `tools/Aml.StageEval` prints with aml47, the replayed answers of Gemma 4 12B q4_K_M and the rules in force. A change that moves it updates this table in the same commit.

| Set | dev | dev2 | v9 | accept | accept3 | accept4 | v11 (held back) | accept5 (held back) |
|---|---|---|---|---|---|---|---|---|
| Unanimous: right / decided | 142/142 | 98/100 | 255/259 | 85/85 | 87/90 | 193/193 | 220/223 | 111/113 |
| Coverage (decided / persons) | 77 % | 79 % | 66 % | 75 % | 52 % | 75 % | 62 % | 76 % |

- **Vote:** all three readers must agree. Where exactly two do, their stage is right for 68 % to 98 % of the persons, by set: too often wrong to stand.
- **Second look:** where the classifier and the language model agree against the rules, a confirmed second look gives their stage (user ruling; 178 of 179 right on fresh documents). The other two pairs are not asked.
- **Language model:** one Profile person a call, the runtime prompt, the full list of the Profile's names.
- **Kept rules:** removing any one lowers a development set's precision; removing the subjectless step keeps it only by deciding 73 fewer persons on v9.
- **Three report forms move no person on the six sets and are not dead:** a clause ending 宣判 is read with the next; a clause opening 同案 that does not name the person is not theirs; 提起公訴 in a text that never names the person is theirs. Texts of the [synthetic set](../development/measurements.md) need them.
- Rerun the pruning after every adopted reader change. A rule that may go is deleted with its code, catalog entry, tests and documents.

### Persons who are not suspects

- The right answer for an official, a victim or a witness is no stage, and no measured set holds them. Of the 924 that the labels of dev, dev2 and v9 mark, the rules alone give a stage to about 4 in 10; all three readers agree on a wrong stage for 20 (dev 1, dev2 17, v9 2), all ALLEGED, mostly officials.
- This is accepted: a wrong ALLEGED changes no condition status, matrix result or review priority, while a wrong suspect stage is what a reviewer reads.
- To measure it, give the evaluator a root of its own as `sets=` (skill `measure-stage`). The court sets carry no labels for persons other than defendants.

## Limits

- **The figures are Gemma's.** The deployment reads with Gemini 3.5 Flash-Lite ([decision](../decisions/platform-and-licences.md)), which was never run on these sets.
- A deployment without the language model has two readers: the rules' stage stands and a differing classifier only orders review. The baseline does not describe it.
- The held-back sets were scored after each epoch of aml47's training. They chose nothing (the export is the last epoch), but they were seen.
- The classifier has few training examples of the rare stages (30 ACQUITTED, 27 DISMISSED, 12 WANTED), and its court releases hold no ACQUITTED, INDICTED, ALLEGED or DISMISSED. It tends to read an acquittal beside convictions as CONVICTED, an indictment as ALLEGED and a dismissal as INDICTED. Reweighting supplies no missing example: a next experiment needs independent documents that tell these apart, counted by document as well as by person.
- The undecided share comes from the texts and the reference, not from the readers' strength: two hosted models, one at a quarter of the other's price, scored alike on it.

## Tried and not adopted

Do not repeat one of these without a new observation that makes a different result possible.

- **Fine-tuned Gemma (E4B, 12B)** on the classifier's rows: better alone, but the vote's precision fell, since it fails on the persons the classifier fails on. Only after a stage set labelled independently of the classifier's labels.
- **Gemma 26B mixture of experts:** no better than the 12B.
- **A prompt with the brief's definitions of INDICTED and UNKNOWN:** worse on dev2 and v9.
- **More court-release rows for the classifier:** better on accept3 alone, worse on accept4, and the vote fell.
- **Rows of non-suspects for the classifier:** they remove its stages for non-suspects and lower the vote's precision on suspects. Not again unless a non-suspect's stage comes to change a Case output.
- **A directed acquittal cue in place of the classifier's answer:** more acquittals found, lower precision of the vote.
- **PCA on a frozen encoder:** recovers no rare stage.
- **The classifier read again on windows or on a retrieved passage:** it reads only its own form of input and contradicts its right answers.
- **A majority of two readers:** well below the vote's precision; it needs the second look's verification.
- **The language model asked again on the full text:** it repeats its answer; no second opinion.
- **The second look without a verification call, or with one for every two-against-one pair:** below the bar. Only the pair of classifier and language model held; the pair of rules and language model left too few persons to judge.
- **Judgment lookup behind court releases for the stage:** most persons are not found, and precision is worse.
