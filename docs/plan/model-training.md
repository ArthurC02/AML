# Model training: start here

How the models are trained, measured and accepted, and what is still open. Runtime behaviour belongs to the feature docs linked below, commands to the READMEs in `tools/` and the skills in `.claude/skills/`. Run-by-run records (epoch histories, probes, replays, receipts) stay outside the repository, under `AML_TRAIN/measurements/` and `AML_TRAIN/downloads/`.

## What the models are for

Two model families, both optional at run time. Both only read: a fixed rule weighs what they read, and no model result is ever the identity decision ([identity and identification](../decisions.md#identity-and-identification), [sources and list types](../decisions.md#sources-and-list-types)).

- **Stage readers** read the legal stage of a Profile person in attached news ([three readers](../feature/watchlist-and-adverse-information.md#three-readers)): a `bert-base-chinese` classifier with a 7-way head in ONNX (`StageModels:ClassifierDirectory`) and Gemma 4 12B on Ollama (`gemma4:12b-it-q4_K_M`, `StageModels:LlmUrl` and `LlmModel`, prompt `src/Aml.Infra/PublicTextReading/Ollama/stage-prompt.txt`). They vote with the rules (`StageVote`).
- **News models** are the NER role tagger and the event classifier, both ONNX, read by `OnnxNewsModel` (`NewsModels:Directory`) through `NewsModelReading` ([news models](../feature/watchlist-and-adverse-information.md#news-models)). They feed the news digest and the persons read on a page received by URL. Identity, source-condition and disposition decisions do not consume the digest.

## Read this before training anything

What a model result can change in a Case is in [what evidence is worth reading](../feature/system-overview.md#what-evidence-is-worth-reading). For a pair that is not a MATCH, the stage and the digest change only review priority and the explanation. A model gain is worth pursuing only if it changes something a reviewer acts on: whether the person is involved, the outcome steps, and the steps at case level.

Agency releases and judgments mask most names: 41 % of labelled suspects have a full name at all, and none has an age or birth date beside it ([real material](poc-delivery-plan.md#real-material)). On public media pages an age stands beside 1 of 52 full-name suspects that the rules read.

## How a change is judged

Decisions of the owner (2026-11-28, the third 2026-12-12):

- each news gate is passed only **strictly above 0.95**, checked on integer counts as `2TP > 19(FP + FN)`; a rounded 0.95 is not a pass;
- a news item is right only when its **person, role and event all match**;
- the news gate measures **what the reading says of the Case's person**: each labelled suspect in turn is the Profile person, and the facts the reader gives that person are compared with the labels. The strict score over every person of a document is reported beside it, since most of its misses are co-defendants of long documents a reviewer of one person does not read for;
- **Gemma may be used**: a training corpus that is not published does not rule a model out ([licences](#licences)).

How each family is judged:

- **Stage:** the unanimous vote's precision and coverage through `SourceConditions.Determine` with `tools/Aml.StageEval` (skill `measure-stage`), against the [baseline](#decisions-in-force-and-their-evidence), by [the rule](#what-is-judged). One reader's own score never decides.
- **News:** for ONE model pair, the Profile-person F1 on dev and on dev2, each on its own ([acceptance gates](#acceptance-has-three-gates)).
- **Held-back sets** give aggregate counts only and never choose a model. Stage: v11 and accept5, after a change is accepted on the six development sets. News: the test split, `data-synth/heldout.jsonl` and `data-court/heldout.jsonl`, once, after every development gate passes and the models, thresholds and reader rules are frozen.

### Goals in force

| Goal | In force | Measured now | Gap |
|---|---|---|---|
| **G1 stage** | Only a unanimous vote gives a stage, apart from the [second look](../feature/watchlist-and-adverse-information.md#three-readers); cut rules as far as it allows | unanimous precision 0.967–1.000, coverage 52–79 % on the six development sets; every kept rule is needed | coverage, lowest on accept3 (52 %) and v9 (66 %). No coverage target is set, and no further work goes into it (user, 2026-12-05, [below](#decisions-in-force-and-their-evidence)) |
| **G2 news** | Profile-person F1 strictly above 0.95 on dev and on dev2 for one pair; then one final held-back check | NER20 / event43 on revision 09: 0.899719 dev, 0.917847 dev2 ([current candidate choice](#current-candidate-choice)) | not passed; keep the final sets closed |
| **G3 Case value** | A model result matters only when it gives a deterministic rule a fact that can support MATCH, NO_MATCH or NOT_HIT and has a counterpart on the customer record | no rule weighs a model result; the news models change no decision on the [received-page set](poc-delivery-plan.md#received-url-matched-against-the-customer) | no real labelled Case exists, so every Case-level claim rests on synthetic sets |
| **G4 handover** | Every figure is reproducible from the repository plus the data bundle ([data](#data)) | done: `Aml.StageEval` reproduced the six unanimous counts and `e2e.sh` 508/64/69 and 353/40/44 from the restored bundle | — |

### Model-enabled tests before adoption

CI has no models, so these run on the machine holding the candidate artifacts before every adoption. For a classifier candidate, supply its own development rows and the final checkpoint's predictions in the same order. The example uses aml47 and NER20/event43:

```powershell
$env:AML_STAGE_MODEL = "$env:AML_TRAIN/downloads/aml47/onnx"
$env:AML_NEWS_MODELS = "$env:AML_TRAIN/measurements/aml43-pair"
$env:AML_STAGE_PARITY_ROWS = "$env:AML_TRAIN/stage-clf/data/dev.jsonl"
$env:AML_STAGE_PARITY_PRED = "$env:AML_TRAIN/downloads/aml47/out/pred-dev-e4.jsonl"
rtk proxy dotnet test --solution Aml.slnx
```

Each variable switches on the tests named beside it; without it they skip:

| Variables | Tests |
|---|---|
| `AML_NEWS_MODELS=<dir with ner/ and ev/>` | the trained news models on a Case (`NewsModelCaseTests`, `SyntheticDocumentCaseTests`, `SyntheticDocumentTests`) |
| the same with `AML_EVENT_EVIDENCE=<paired-evidence dir>` | the paired evidence loaded beside the pair (`OnnxEventEvidenceParityTests`); `AML_EVENT_EVIDENCE_PARITY=<exported answers>` also compares each evidence model with its exported answers |
| `AML_STAGE_MODEL=<classifier onnx dir>` | the stage classifier (`StageReaderCaseTests`); with `AML_STAGE_PARITY_ROWS` / `_PRED`, `OnnxStageClassifierParityTests` (at least 99 % agreement) |
| `AML_EMBEDDING_DIRECTORY` (or `StageModels__EmbeddingDirectory`) and `AML_SECOND_LOOK_EMBED_PARITY=<rows>` | embedding tokens and floats (`SecondLookParityTests`); live parity needs `AML_SECOND_LOOK_PARITY_ROWS`, `StageModels__LlmUrl` and `StageModels__LlmModel` |
| `AML_STAGE_LLM_URL`, `AML_STAGE_LLM_MODEL` | the live language-model vote (`SyntheticSetTests`), for an adoption that involves it |

Check that the model-backed cases actually ran and passed. Record the model identities, test counts and skipped checks with the candidate's evaluation.

## Data

Labels, texts, measured sets, rows, cached answers and models live outside the repository. The tools find them through environment variables (defaults in `tools/aml_paths.py`, under the system's temporary folder; the C# tools stop when a variable is unset):

| Variable | Points to |
|---|---|
| `AML_DATA` | labelled material: `labels/` (rounds), source texts `judgments/`, `press/`, `news/`, court releases `court/raw/` |
| `AML_TRAIN` | training workspace: data rounds `data-r*/`, `data-dev2/`, `data-synth/`, `data-court/`, measured sets `measurements/{report,court}/`, `models/bert-base-chinese/`, Colab `downloads/`, Python venv |
| `AML_STAGE_WORK` | classifier rows `data/` (default `AML_TRAIN/stage-clf`) |
| `AML_COLAB_HOME` | Colab job folders and packages, mounted at `/home/colab` in the `colab` container |
| `AML_EVAL` | the working folder of `tools/Aml.NewsEval`: its documents in, its rows out |
| `AML_STAGE_EVAL_OUT` | `tools/Aml.StageEval`'s `out=` folder, read by `gold.py verify` |
| `AML_PY` | the Python interpreter `e2e.sh` runs (default: the venv under `AML_TRAIN/.venv`; packages from `tools/stage-model/requirements.txt`, whose pins equal `tools/news-model/requirements.txt`) |
| `AML_STAGE_MODEL`, `AML_NEWS_MODELS` | model folders for the opt-in model tests |

**The data bundle** (`tools/data`, skill `data-bundle`; its password from the data owner) holds the labels, texts, measured sets, rows, tokenizer files, the recorded language-model answers, the news evaluator's inputs, the baseline classifier aml47 and the retained NER / event pair ([restore steps](../../tools/data/README.md#restore-on-another-host)). The news evaluator's `dev.jsonl` exists only there ([what is not here](../../tools/news-model/README.md#what-is-not-here)), so a lost bundle loses G2's measure.

**What you must get yourself:** the base model's weights at the revision [tools/data](../../tools/data/README.md#base-model) names, into `AML_TRAIN/models/bert-base-chinese/`; a Google sign-in of your own inside the `colab` container; Ollama with `gemma4:12b-it-q4_K_M`.

The data is **sensitive personal data**: real names of people in criminal proceedings, and the models trained on it are as sensitive. Any output, log, commit or report holds counts and hashes only. The pseudonymised copy is **not** name-free and is still sensitive; the real→pseudonym map exists only inside the encrypted original, and no one opens or prints it.

**Labelling.** Stage labels use `tools/labels` (skill `label-data`) with [`stage-brief.md`](../../tools/labels/stage-brief.md). News-event labels follow `AML_DATA/labels/tools/guideline.md` (outside the repo, with its `check.py` and review prompts). Labels go through annotate → independent verify → sweep, each step by a different annotator. Re-running a site's boilerplate filter changes old texts and breaks label offsets, so back up first.

Rule 45 of the news-event guideline labels a step only when stated: an implied step is not labelled; another case's step is at most a `prior`; a group's step goes only to the members the sentence or its context ties to it. The court-release stage brief asks a different question: the highest stage the text states, another case's included.

## Where it runs

- **Colab** runs the small models (classifier, NER, event) on a T4 and Gemma 4 on an L4, through `tools/colab` (skill `colab-job`; [README](../../tools/colab/README.md): prerequisites, job contract, runner, confirmation, exit codes). Each person signs in with their own Google account.
- **Job builders:** [tools/stage-model](../../tools/stage-model/README.md#train-and-export-on-colab), `tools/llm-stage/build_job.py`, `tools/news-model/build_job.py`. A job stages only the permitted inputs, uploads no test-split input and pins the tested environment in `run.sh`. Derive a new job from an old one by deliberate, diffed edits. Interrupted or aborted jobs keep distinct receipts and never pass as completed results.
- **Local inference** uses the quantised model on a modest GPU. The product reader and `infer.py` speak Ollama's `/api/chat`, so measure through Ollama.

## Licences

Under the [licence decision](../decisions.md#licences) the code and the weights must be permissive, and no training corpus may be known to forbid commercial use; a review covers both the weights and their corpora. GPL weights and research-only corpora are out (CKIP, mmBERT-base). Gemma 4 has Apache-2.0 weights. Commercial media may be measured but not trained on without the bank's licence. Metadata reviews under `AML_TRAIN/candidate-review/` are not approvals. The training-text rights of the [paired evidence](#which-pair-loads-the-evidence-bundle) still need confirmation before deployment.

A deployment that does not configure the language model has two readers (the rules' stage stands and a differing classifier only orders review), and G1's baseline would have to be re-measured for it.

## Current state

- Stage baseline: classifier aml47 and the replayed answers of Gemma 4 12B q4_K_M ([where things live](#where-things-live)).
- News: the retained pair is NER20 / event43; the news gate is not passed ([figures](#current-candidate-choice)). The [paired evidence](#which-pair-loads-the-evidence-bundle) scores higher, is opt-in and does not pass either.
- The repository ships no model files and sets no `NewsModels:Directory` (without it the digest is read by rules alone). CI configures no model.

## Stage readers

### What is judged

The legal stage is advisory to the reviewer. A change is judged by two numbers per measured set, both taken through the system's own entry (`SourceConditions.Determine` on an adverse-media Profile with the news attached):

- **precision of the automatic stage**: of the persons the three readers agree on, how many get the reference stage;
- **coverage**: how many persons get an automatic stage at all (the rest go to a reviewer).

A change to a reader or to the vote is adopted only if, on each of the six development sets, the precision is not below the current one and coverage rises on the sets it is meant for; the held-back sets are then computed once as a check. A stage rule may go when no set's precision falls ([why the rules are few](../feature/watchlist-and-adverse-information.md#why-the-rules-are-few)). Each reader's own count is a diagnostic, not the criterion.

### Measured sets and their boundaries

| Set (persons) | Kind | Use |
|---|---|---|
| dev (185), dev2 (126), v9 (390) | reports, press releases, judgments | development: may be looked at |
| accept (114), accept3 (172), accept4 (257) | court press releases | development: may be looked at |
| v11 (362), accept5 (148) | reports; court press releases | held back: aggregate counts only, once at the end of a change; texts and per-person rows never opened |
| v19 (957) | court press releases (225), press releases (144), judgments (588) | development since its one held-back use (the second look by facts) |
| fresh pool (1,548 suspects in 544 documents) | court releases, press releases, judgments | spent: used once each for the two second looks below |

Train data never shares a document id or a text with any of the first eight (each builder asserts it); v19 shares no document id with the classifier's train rows (checked once, no builder asserts it). Reference stages come from the annotated events (`gold.py`); court sets from two blind labelling passes, keeping the persons both give the same stage (`tools/labels/merge.py`; rounds `v13` → accept, `v14` → accept3, `v15` → accept4, `v16` → accept5). A blind recheck of accept3's hardest 27 persons confirmed 26, so the remaining misses there are the readers', not the labels'.

The aml47 job evaluated all eight sets after each epoch, held-back ones included; the scores were seen during training and did not select the checkpoint (the export is the final epoch).

Two label conventions are in use, and a set's reference must follow its document kind. Court releases follow the court brief (a detention ruling is INDICTED, steps of another case count). Reports, press releases and judgments follow the report convention of `gold.py` (earlier cases excluded, a step that is no stage is ALLEGED, a co-actor tried separately with no stated step is UNKNOWN). The unanimous vote on v19 reads 478 right of 491 with each kind under its own convention, and 397 of 499 with the court brief throughout.

### Where things live

The evaluator's built-in defaults are one machine's, so on another host pass `sets=`, `onnx=` and `out=`.

| Responsibility | Location |
|---|---|
| System-level evaluator | `tools/Aml.StageEval` (arguments and output: skill `measure-stage`): runs the real ONNX classifier and replays the language model's answers. Measured sets: `AML_TRAIN/measurements/` (`report/`, `court/`) |
| Classifier rows, trainer, scorers, ONNX export | `tools/stage-model/`; outputs under `AML_STAGE_WORK` |
| Deployed classifier | `AML_TRAIN/downloads/aml47/onnx/` (`model.onnx`, `vocab.txt`, `labels.json`): `StageModels:ClassifierDirectory` and the evaluator's `onnx=` |
| Language model jobs | `tools/llm-stage/` (skill `gemma-stage`) |
| Replayed language model answers | `AML_TRAIN/downloads/answers-20261123/gemma4_12b-it-q4_K_M/` (one person per call, the runtime prompt; job aml49's answers, accept's from job56) |
| Rule pruning | `tools/stage-rules/prune.py` (skill `prune-rules`) |
| Labelling procedure | `tools/labels/` (skill `label-data`); labels in `AML_DATA/labels/` (court releases `v12`–`v17`, recheck `v14r`) |
| Moving the data | `tools/data/` (skill `data-bundle`) |
| Colab jobs | `tools/colab/`; downloads in `AML_TRAIN/downloads/aml<N>/` |

### Decisions in force and their evidence

What `tools/Aml.StageEval` prints with aml47, the replayed answers and the rules in force (labelled `stage-glossary-6` when measured; the code no longer carries a label). It is the baseline a change is measured against; a change that moves it updates this table in the same commit.

| Set | dev | dev2 | v9 | accept | accept3 | accept4 | v11 (held back) | accept5 (held back) |
|---|---|---|---|---|---|---|---|---|
| Unanimous: right / decided | 142/142 | 98/100 | 255/259 | 85/85 | 87/90 | 193/193 | 220/223 | 111/113 |
| Coverage (decided / persons) | 77 % | 79 % | 66 % | 75 % | 52 % | 75 % | 62 % | 76 % |

- **Vote:** all three readers must agree. With exactly two matching readers the matching stage is right in 68.0 %–97.5 % (table below), too often wrong to stand.
- **Second look:** where the classifier and the language model agree against the rules, a confirmed second look gives the two models' stage (user, 2026-12-01). Measured once on the fresh pool against a bar fixed beforehand (at least 60 newly decided, at most 1 wrong): of 312 persons of this pair 308 were asked, 179 newly decided, **178 of 179 right** (labels by two blind passes of different model families); 26 of 30 unanimous controls kept their stage. The stage was stated for 634 instead of 455 of the pool's 1,548 persons. The other two pairs are not asked ([tried](#what-was-tried-and-left-out)).
- **Readers:** aml47; Gemma 4 12B q4_K_M, one Profile person per call, the measured prompt, the full Profile name list (adding a romanized form changed 0 of 42 answers and 0 of 42 votes on 32 synthetic Cases).

**Stage rules.** Under the unanimous vote, removing any kept rule lowers a development set's precision, or (the subjectless step) keeps it only by deciding 73 fewer persons on v9. The report forms of `stage-glossary-6` (a clause ending 宣判 read with the next; a clause opening 同案 that does not name the person is not theirs; 提起公訴 in a text that never names the person is theirs) move no person on the six sets: they are kept for the texts of the [synthetic set](poc-delivery-plan.md#synthetic-end-to-end-set) they read, not for a measured gain, and are not measured on the held-back sets.

**Per-reader diagnostics.** Persons whose stage matches the reference:

| Set | Persons | Rules | Classifier | Gemma | Exactly two alike, right / persons |
|---|---:|---:|---:|---:|---:|
| dev | 185 | 172 | 171 | 165 | 39/40 |
| dev2 | 126 | 118 | 106 | 110 | 17/25 |
| v9 | 390 | 335 | 300 | 355 | 97/121 |
| accept | 114 | 98 | 94 | 108 | 18/24 |
| accept3 | 172 | 127 | 116 | 152 | 58/69 |
| accept4 | 257 | 208 | 230 | 249 | 47/59 |

**The undecided** (six development sets and v19, 2,201 persons: 1,363 decided, 1,341 right, 98.4 %). No vote of two readers reaches that precision: rules with the language model 96.7 % of 1,571, classifier with the language model 96.3 % of 1,672, rules with the classifier 93.2 % of 1,538. Of the 838 undecided the rules alone differ in 309, the classifier in 208, the language model in 175, all three in 145, and one answer is missing.

**A stronger hosted model does not read them** (user's test, 2026-12-05). Two hosted models of one vendor, a flagship and one a quarter of its price, were asked the product's own request for 728 of the 838: 577 and 573 right (79 %). In place of the classifier either decides about 189 more, 172 right and 17 wrong. Two models that far apart scoring alike says the undecided share comes from the texts and the reference, not the reader's strength; reasoning effort was not tried. Decided by the user on this: no hosted model joins the vote, no second open-weight language model is tried, and no further work goes into the stage's coverage, since the stage changes no Case result; an undecided stage is shown as the readers' answers with their quotes. If a hosted model is ever used, it is to veto (it was right on 16 and 13 of the 22 unanimous and wrong), not to add decisions.

**The classifier's training data.** 2,586 person rows from 803 documents (SHA-256 `abaa7f864b1c9a8baa2ac61530c1348e56562fd3f5eb02de86620c349a0f6d06`; launcher `AML_COLAB_HOME/job47/run.sh`): four epochs, seed 1, learning rate 3e-5, batch 16, maximum length 512, unweighted cross-entropy; ONNX equals PyTorch on 20 dev checks (difference at most 3.34e-6). Source type and stage are strongly associated (Cramér’s V 0.625): its 90 court-release rows hold 77 CONVICTED, 12 UNKNOWN and one WANTED, and no ACQUITTED, INDICTED, ALLEGED or DISMISSED. Across all sources there are 30 ACQUITTED from 27 documents, 27 DISMISSED from 11 and 12 WANTED from nine.

**Where the classifier's gap is.** On accept3 it alone missed 33 of the 58 persons two other readers got right: 16 of 17 acquitted read as CONVICTED (five documents). On v9 it alone missed 60 of 97: 31 INDICTED read as ALLEGED (11 documents), 14 DISMISSED as INDICTED (three). Reweighting cannot supply missing examples: a next classifier experiment needs independent training documents with acquittals beside convictions and releases distinguishing allegations, indictments and dismissals, counted by document as well as by person.

#### Persons who are not suspects

The measured sets hold suspects only. On dev, dev2 and v9 the labels also mark 924 persons as not suspects (officials, victims, witnesses, others); the right answer for them is no stage. The rules alone give a stage to 358, the classifier (which never saw a non-suspect in training) to 670; all three agree on a wrong stage for 20 (dev 1, dev2 17, v9 2), all ALLEGED, 18 of them officials. So without models about 4 in 10 non-suspects get a stage, with the unanimous vote about 2 in 100. The court sets carry no labels for persons other than defendants and are not measured.

Training the classifier on such rows (aml58: 5,172 rows, one non-suspect per suspect; aml59: 6,717 rows with 1,500 officials) removes the classifier's stages for them (670 → 114 and 17; unanimous wrong 20 → at least 15, and 1), but unanimous precision falls on v9, accept3 (87/90 → 88/94 and 78/84) and accept4 (193/193 → 193/194), and aml59 decides 24 fewer on v9. A wrong ALLEGED changes no condition status, matrix result or review priority ([stage from attached news](../feature/watchlist-and-adverse-information.md#stage-from-attached-news)), while a wrong suspect stage is what a reviewer reads: not to be retried unless a non-suspect's stage comes to change a Case output. How to repeat the measurement: skill `measure-stage`.

## News models

### What each model answers

The NER model asks **which text spans name people or organisations, and what role each mention has**. The event model asks **which legal events a particular sentence states for the queried entity**. Recognising an event word, finding a name and assigning that event to the right person and case are separate tasks.

```mermaid
flowchart LR
    T[Source document] --> N[NER spans and roles]
    N --> R[Merge forms and choose entity/sentence questions]
    T --> R
    R --> E[Event probabilities for each question]
    E --> A[Aggregate and filter events per entity]
    N --> A
    A --> D[Model reading in the news digest]
```

`NewsModelReading` runs the reading: `TaggedEntities` merges the tagger's spans into entities, `EventQuestions` chooses the questions, `CourtOrder` reads a judgment's defendants and `CourtOrderSteps` its order, and `EventAnswers` weighs the answers into listed events.

Both models start from `bert-base-chinese`. NER has seven roles, `PER-Suspect`, `PER-Victim`, `PER-Official`, `PER-Other`, `ORG-Suspect`, `ORG-Victim` and `ORG-Other`, as BIO tags plus `O`; labelled witnesses are trained as `PER-Other`. The retained tagger also learns document-level role biases from predicted mentions of the same source form; a person's overall role does not determine who owns an event or which case it belongs to. An eight-role witness candidate is packaged and its ONNX transport verified, but not trained.

Rare roles are not reliable whatever the overall NER score: on dev NER20 found zero of six ORG-Victim spans, and PER-Other and ORG-Other account for 200 of its 505 errors. Count distinct documents, not spans, when reviewing roles: one training document contributes up to 1,568 PER-Suspect spans.

The event model is a multi-label classifier over event types, certainty variants and `prior`. Its input is `[CLS] form [SEP] marked sentence [SEP]`: crop 460 characters around the form, mark every occurrence of that form with IDs 1 and 2, keep at most 512 tokens. NER inputs lowercase ASCII with an explicit model flag; event inputs keep their cased normalization.

#### What is asked limits what can be learned

`prep.py` mirrors `EventQuestions.Asked`. It asks about a sentence containing an entity form; about one following sentence naming no person, for the last-named person when that person is a suspect; and asks every suspect about each sentence that names no suspect (whole-case rows; in a judgment only the defendants listed before 主文), sampled to about three per sentence in documents with more than five suspects. It also asks the unnamed suspects about a sentence naming one suspect for a group (等N人), and about any other sentence naming a suspect, there for Investigation and Referral only. A gold event outside these questions gives no training row.

A correct answer on an annotated row does not guarantee a correct document reading: an extra NER entity creates extra questions, a missed entity prevents a question, and the reader aggregates and filters afterwards. Count independent positive documents alongside rows before rebalancing.

### Acceptance has three gates

The acceptance gate is the Profile-person score below, passed for the **same selected NER/event pair** on dev (161 documents) and on dev2 (29 documents), each on its own, by the rule in [how a change is judged](#how-a-change-is-judged). The strict score over all persons, the primary NER and event scores and the [KYC aggregate](#kyc-acceptance-on-the-two-development-sets) are reported beside it and decide nothing.

| Measure | Unit being compared with gold | What remains in the denominator |
|---|---|---|
| Profile person (the gate) | the typed events the reader gives entities it marks as the Profile's, each labelled suspect in turn supplying all written forms as Profile names (people sharing a form are grouped) | every definite gold key of the person, Profiles without a reference event included; victims and officials are outside the rotation |
| Strict end to end | (document, party ID, document role, typed event including certainty) from the product reader (`score_role_event.py`) | one fact per annotated participant and distinct tuple |
| Primary NER | exact span boundaries **and role**, greedy decoding | all 3,031 gold spans of dev; an Other prediction on a gold witness counts as one false positive and one miss |
| Primary event | label decisions on prepared form/sentence rows | all 8,050 dev rows; unsupported gold labels count as FN |

`F1 = 2TP / (2TP + FP + FN)`. Boundary-only NER scores, training fit and masked-language-model loss answer other questions.

**Written-name ("working") F1** is for day-to-day diagnosis: every annotated event of both sets at 0.40, where a read name that is a fragment of exactly one annotated person's form counts as that person, and annotated persons written identically in a document are one name. Compare a number only with numbers scored the same way.

**Thresholds.** The runtime floor is 0.40 and stays the comparison point: over 135 documents, calibrated leaving one out, a threshold per head instead of a shared one changes F1 by −0.00851 to +0.01287 (paired bootstrap 95 %).

**Gold revisions.** Compare candidates on the same revision.

- *Event rows:* the reference is revision B, dev rows SHA-256 prefix `37b73e56649118f0` (1,198 positives; event43 965 / 257 / 233 at 0.40, F1 0.7975; best reachable with one threshold per head 0.824636). Jobs scored on the stale revision A (`1d720141f848dc7a`, 0.7972) are recounted from saved probabilities (`AML_TRAIN/measurements/event43-dev-gold-reference/`).
- *Profile and strict:* the measured gold is revision 09 (accepted 2026-12-12, `AML_DATA/labels/wi04-rule45-review/sweep281/revision-09`, used as `AML_DATA` for a replay); 05 to 08 are kept for reproduction. Revision 05 carries the rule 45 sweep, 07 the wording rules below, 09 ten added links and 34 `undetermined` marks after two blind readings of all 121 false positives. With the predictions fixed, the gate went from 469 / 82 / 68 to 477 / 51 / 68 on dev and from 316 / 39 / 40 to 318 / 25 / 40 on dev2 between 07 and 09: that rise is the gold's, not the reader's.

**Wording rules of the gold** (decided on the test whether a KYC reviewer reading the sentence would take the person to have the step):

- *Counted clause.* The step belongs to each person of a set the text closes (every member named, or a roster whose size equals the count). A set the text does not close gives the step only to those named in the step's sentence. A count of premises gives no person a step.
- *Group wording.* A whole-case procedural step (referred, indicted) belongs to each named suspect or defendant of the case. An action said of a group belongs only to members the text assigns it to. A step on an object or a place belongs to no person.
- *Three states.* A link the text does not support is removed. A link the text leaves open is marked undetermined and is neither a hit, a miss nor a false positive.
- *Earlier-case steps* keep their marker: the reader's typed step has no case scope, so a typed key is the union of both scopes and the marker its own key.

**Splits.** Train is for optimization, dev for checkpoint and threshold selection, test for final validation. New sources go to train only, excluding duplicate and related held-out material.

#### KYC acceptance on the two development sets

Each annotated subject is queried by all recorded forms of at least two characters. A fact counts once per document, owner, event type and certainty; the two case steps have the document as owner. NER20/event43 at 0.40, TP/FP/FN:

| Scored fact | Types | dev | dev2 |
|---|---|---:|---:|
| Subject involvement | Suspect (organisations included) | 178/9/14 | 132/12/20 |
| Personal outcome | Indictment, NonIndictment, Conviction, Acquittal, Confiscation, Fine, RegulatoryPenalty | 121/26/11 | 58/15/5 |
| Personal procedure | Search, Questioning, Arrest, Detention, Bail, AssetRestraint, Appeal, WantedNotice, Extradition | 186/47/37 | 170/18/32 |
| Case procedure | Investigation, Referral | 61/7/2 | 29/0/0 |
| Prior case | PriorRecord for the named subject | 28/6/5 | 5/2/1 |
| **All facts** | **KYC aggregate micro-F1** | **574/95/69 = 0.8750** | **394/47/58 = 0.8824** |

Neither set has a hedged gold fact, so hedged recall is unmeasured. Commands: `Aml.NewsEval <pair> dev cached kyc=dev ...` and `train cached kyc=dev2 ...` ([modes](../../tools/news-model/README.md#the-evaluator-toolsamlnewseval)). Without the 14 dev and one dev2 documents with known exposure risk the pair scores 0.8727 and 0.8847.

**Are the wrong facts label errors?** Mostly not. Two sealed blind passes of different model families read 555 items: where both agree, 89 of 190 false positives are not stated as asserted and 19 are stated; 129 of 175 false negatives are stated and 10 are not. Correcting the agreed ones moves the scores by under two points. The passes differ on a quarter of all items and one control in eight, so the guideline needs its unclear cases settled before a rate near 0.98 can be measured (a search at premises another person used, a not-separately-acquitted passage, a member known only by a nickname).

**No display bar makes a stated fact almost never wrong.** Raising the event threshold to 0.95 keeps 518 and 332 right facts with 56 and 23 wrong; facts both the rules' digest and the models state reach precision 0.89 and 0.95 while keeping 37 % and 54 % of the right ones. The errors are whose step it is and whether it is a prior record, not weak probabilities.

**Can a model role safely clear a suspect?** Not today. Through `DocumentReadings.Read`, victim precision is 46/51 on dev and 8/9 on dev2, official precision 350/385 and 84/84, and trusting either role would wrongly clear 2 of 192 and 1 of 152 labelled suspects (2 and 5 on annotated Profile subjects). Only a victim's or an official's role word read by the rules concludes `NOT_HIT`; weighing the models' party is a separate change, decided by the count of suspects it would clear.

### Current candidate choice

The retained development choice is **NER20 / event43**, in `AML_TRAIN/measurements/aml43-pair/` ([where the artifacts live](#where-the-artifacts-and-entry-points-live)). A deployment supplies that directory as `NewsModels:Directory`. All at 0.40:

| Measure | Set | TP / FP / FN | F1 | Gate |
|---|---|---|---|---|
| **Profile person**, revision 09 | dev (176 persons) | 480 / 42 / 65 | 0.899719 | Fail |
| **Profile person**, revision 09 | dev2 (125 persons) | 324 / 24 / 34 | 0.917847 | Fail |
| Strict, revision 05 | dev | 489 / 90 / 115 | 0.82671 | reported |
| Strict, revision 05 | dev2 | 347 / 57 / 71 | 0.84428 | reported |
| Written-name | dev | 508 / 64 / 69 | 0.884247 | reported |
| Written-name | dev2 | 353 / 40 / 44 | 0.893671 | reported |
| Written-name | 40 court releases | 139 / 28 / 77 | 0.725849 | — |
| Primary NER, original witness gold | dev | 2,777 / 279 / 254 | 0.912436 | reported |
| Primary event, revision B | dev rows | 965 / 257 / 233 | 0.7975 | reported |

- The dev sets chose the thresholds and reader rules, so none of these is an untouched estimate; the test split is.
- **Court releases.** Eight of the 40 are reserved for the final check. On the other 32 raw HTML pages the pair scores 121 / 28 / 74 (F1 0.703): the reader adds a defendant's verbatim disposition row where the court table names the owner. A row naming several defendants with distinct dispositions does not establish individual ownership. The 40-release row predates this change; 79 of its 92 misses sit in two releases.
- **Commercial media** (five articles, three publishers, a diagnostic only, no training licence): 14 / 8 / 20 on the article body (F1 0.50) and 14 / 10 / 20 on archived HTML; 13 of the 18 missed person events sit in one article about a family operation. Reference and scorer: `AML_TRAIN/measurements/wi10-commercial-media/`.

#### What the retained pair was trained on

event43 is event37 continued one epoch at the same settings on the `data-r8` event rows (173,941 rows of 1,489 documents, 15,683 with at least one label), with four later label edits, plus 539 made-up court-report questions (`data-synth/train-a/b/c.jsonl`) repeated four times: 176,097 rows ([rebuild](../../tools/news-model/README.md#rebuild-what-the-retained-pair-was-trained-on)). event37 is the job35 event model continued one epoch at learning rate 1e-5 with the asked name masked in half the rows. The eight court releases of `data-court/heldout.jsonl` are a measure, never trained on. NER20 is the 2026-11-14 round's rows with the document-role head.

#### Reader rules

The checks after the model are stated in [news models](../feature/watchlist-and-adverse-information.md#news-models). Against the reader without the sentence-evidence and ownership checks (477/51/68 and 318/25/40), no true key is removed and no false key added on revision 09; the paired F1 difference over case families is 0.0052 to 0.0171 on dev and 0.0 to 0.0264 on dev2 ([`wi07 families`](../../tools/news-model/README.md#case-families-and-paired-f1)). Rules that vetoed or added on a listed word alone, and constructions fitted to single documents, reached 0.950698 and 0.953456 on these same parts and were removed: reviews found each removing true events or giving an event to the wrong person. No further reader rule is proposed on these parts, since the rules' authors have read all of them; generalization to unseen text is unmeasured.

What each fixed rule gained (F1 on dev unless another set is named; a figure compares only within its row):

| Rule | Measured |
|---|---|
| Event bar 0.40 (`EventAnswers.EventThreshold`) | any bar from 0.35 to 0.50: 0.883 to 0.884 end to end; dev2 0.888 to 0.894 |
| Sentence after a named suspect read for them (`CarryOver` 1) | sentences carried 0: 0.545, 1: 0.576, 2: 0.569, 3: 0.567 |
| Whole-case sentence only for a suspect with an event of their own or a listed defendant | 0.807 → 0.815; dropping the condition costs dev2 0.02 |
| More than five suspects: whole-case steps only (`ManySuspects`) | 0.785 → 0.794; dev2 0.786 → 0.830 |
| One suspect named for a group (`Group`) | 0.794 → 0.807; dev2 0.830 → 0.844 |
| Organisation steps only | 0.763 → 0.772 |
| A bare role word is the one person of that party, else dropped | 0.579 → 0.601 (dropping it always: 0.588) |
| A judgment's order read by rule | 0.851 → 0.854 and 0.881 → 0.884 on the two dev sets, no event lost |
| An appeal filed and dismissed is one event | 12 wrong removed on the 40 court releases; on dev three wrong removed for one right lost |
| The ruling below gives no prior record (`RulingBelow`) | three wrong removed on the 40 court releases |
| A judgment's closing formula not asked (`ClosingFormula`) | eight wrong events removed on dev, none lost |

`ManySuspects` counts suspects over the whole document, so a neutral later sentence that raises the count from five to six can remove links given for an earlier one. Taking the count at the sentence instead gives 478/51/67 and 322/27/36 against 477/51/68 and 318/25/40: it removes the dependence but does not move the gate, and is not adopted.

#### Why the gate is not passed

The errors are attribution: **whose step a wording is**. Everything here is in-sample on dev and dev2.

- **Misses** (65 and 34). In 35 and 4 the person is named in the asked sentence and the event answer is low (under 0.10 in 31 of the 39); 25 of dev's 35 are one document, and 27 of the 39 are an event the reference flags as earlier. 12 and 17 are answered at 0.40 or above on a whole-case question and withheld by the reader; another suspect is named in each of those sentences, and another entity scores high on the same step.
- **False positives** (51 and 25 before the present checks). Another party's step in the same sentence 17 / 9, in another sentence 8 / 4, a group closed to others 2 / 3, nobody's step (a hypothetical, a purpose, a witness) 5 / 5, other 19 / 4. 45 of the 76 have a question naming the person at the floor: they are what the event head says, not a slip of aggregation.
- **The score does not say who took part.** With the asked name replaced by a name absent from the text, all 29 high-scoring misses still score high. Spelling of a name seldom matters either: at least one head changes on 19 and 7 of 468 and 281 positions.

Bounds, computed with the reference on the reader before or after the present checks, never a performance figure:

| If only this were repaired perfectly | dev / dev2 F1 |
|---|---|
| every answer the model already gives at 0.40 admitted, no false key added | 0.9109 / 0.9491 |
| the best one-to-one reassignment or dropping of owners | 0.946 / 0.946 |
| every false positive deleted | 0.933 / 0.941 |
| every missed key of the seven step types recovered, false keys kept | 0.943 / 0.958 |
| the 39 named and 29 high-scoring misses recovered | 0.946140 / 0.949106 |
| the seven step types repaired, one act allowed to belong to several people | 0.962 / 0.968 |
| every reachable miss given the person's earlier mention (8 keys of 99) | 0.9049 / 0.9209 |

So no threshold, calibration, reranking or added answer passes; a candidate must also withdraw wrong answers and give one act to several people. On dev the remainder after perfect occurrence assignment is chiefly prior records, 20 of the 21 prior-only misses in one case family.

**What the development sets cannot show.**

- They are not independent of the training text: one dev2 document is an exact copy of a training text, and closed over case families 63 of 161 dev and 4 of 29 dev2 documents overlap it. Without them the gate reads 0.9165 and 0.9104 (pooled 0.9130), so the verdict stands and its figures are not a measure of independent performance.
- Separate ownership is nearly absent: 78 groups have one event shared by several Profiles, only 6 (5 families) have Profiles at separate places. For telling an earlier procedure from a current one, testable contrasts exist in two or three families.
- Of 475 located keys 186 have no form of the person in the sentence; cutting sentences differently would reach 18 of them. Per event type and place of the name, 12 of 54 cells still offer three folds with a spelling of their own once any one family is left out.
- 94 keys in 34 documents await a source review: 40 confirmed ones lack only which occurrence of the trigger is meant, 54 were left unknown by a recorded decision and are reconsidered only on new evidence or a rule decision. Whether an event of an earlier matter belongs among the current labels is a question for the labels' owner and the user.
- In the training rows the contrast is as scarce: 1,012 family-screened documents hold one group where two suspects each have a step of Investigation, Referral or Indictment the other lacks (12 over seven types), and event43's rows hold nine candidate groups (eight documents) of one person's earlier act beside another's current one of the same type.

**What a link needs** (a measurement rule for readings, 2026-12-13). The unit is one occurrence of a supplied procedure of the seven types (Investigation, Referral, Indictment, Questioning, Arrest, Detention, Bail): its type and the position of its trigger. Two questions are answered apart, each with its own unknown:

- *Case*, once per occurrence: current, another case, or unresolved. Both of the first need a cited cue that governs this occurrence; no cue, a cue that could govern either of two occurrences, or conflicting cues give unresolved. Early timing alone does not make another case, and another case alone is not a prior record.
- *Person*, once per Profile: linked, explicitly excluded, or unresolved. Linked cites the text that makes the person the one who undergoes the step; one who performs, orders or reports it is neither linked nor excluded by that. A group act cites the group expression and the text listing its members. Excluded cites a closed roster that leaves the person out or an explicit denial. Silence, an event of the same type elsewhere, list order and proximity license neither.

Agreement is taken on each axis over the units at least one reader answered other than unresolved; units both left unresolved are reported beside it and never credited. An absent label is no exclusion.

**How real cases are to be sampled** (a design, 2026-12-12). A prevalence sample taken by date without a cue is the only one that gives a population figure, of its own source and period; a challenge sample chosen by cue and the reread of training families are never pooled with it, and none gives an F1. Count case families, not rows. Validation is one frozen set, split by case before reading. Provisional: a step type stops at 30 adjudicated families or at fewer than 5 in 200 screened documents of its best source; nothing expands while blind agreement on scope is under 0.8.

**Readings so far** never reached 0.8 on new documents, and none is a label, a training example or a score:

| Reading | Result |
|---|---|
| Two local readers (Gemma 4 E4B, Qwen3-4B), 148 / 86 supplied acts of dev / dev2 | agreement 161 of 392 (0.41) and 166 of 311 (0.53); one agreed exclusion; stopped at the 0.8 fixed beforehand. Choosing perfectly between them recovers at most 197 of 257 and 237 of 285 current owners |
| The same two, 28 packets (3 new documents, 22 training rereads) | same act 2/13 and 24/250; scope 2/22 and 7/397 |
| Two readers of one model family, cue-only sequences of the first sample | scope 15/16 on new documents of one family, 313/389 (0.805) on the reread, after the instructions changed; not attributable |
| Two agent sessions, 33 de-identified releases (6, 21 and 6) chosen by wording | in the 27 read for it, no contrast that needs a link across sentences; an earlier matter told apart among several persons has 3 joint leads of 21, none confirmed. A masked span may hide the link |

Prerequisite before a model reads real texts for ownership: on invented texts both local readers say for every marked request whether it was granted, denied or is pending, under each assignment of the answer letters. Five presentations were tried and it stays failed (best: one reader 18 of 18, the other 13); brackets round the asked key did not help. On other invented texts, four marks a prompt, a reader cites the right line 24 times of 24 and has verb and roster both right in at most 15: a well-formed citation does not tell whose act it is. Qwen is a test reader only and never a model of the running system (user, 2026-12-13); whether the prerequisite should rest on it is not decided. Passing it would still leave ownership unshown.

**Samples of public releases gathered for reading** (outside the repository; no label, score, split or training use; texts carry real names):

| Sample | Kept | Status |
|---|---|---|
| Judicial Yuan, Taipei District Prosecutors Office, Criminal Investigation Bureau | 44 of 79 after the overlap screen, 3 with a step worth a blind read | allowed by the user for this measurement only, with attribution and no training (confirmed 2026-12-13); any other source is the user's decision. Paused |
| One agency, 11 releases | 10 unflagged in 8 groups | frozen |
| Three prosecutors' offices and the Coast Guard, 22 releases | 16 in 8 groups | not read |
| Police and prosecutors, a pool of 88 | 66 in 59 groups; a queue of 40 drawn | not read |
| Judicial Yuan and Police Broadcasting Service, 86 court texts and 34 police pages | 50 in 35 groups | on hold: its queue was chosen by a model session that had read the texts, so it is exposed and not blind; approved for use: none |
| Seven later samples, by listing titles or by web searches restricted to government sites | 29, 14, 10, 11, 11, 14 and 1 documents | on hold; the last network is exhausted for these probes |

The texts are mostly under the Open Government Data License 1.0, the rest under a site's own open-use terms; onward use and personal data are not cleared. **Open for the user:** each sample after the first rests on the user's word as the tools' owner recorded it, not confirmed here; who reads them, and whether they may be used at all. Titles and wording searches do not find the missing contrasts: do not gather more that way.

### Which pair loads the evidence bundle

The optional [paired evidence](../feature/watchlist-and-adverse-information.md#paired-evidence-opt-in) is off by default ([decision](../decisions.md#sources-and-list-types)). Its readers consume people and roles from the tagger, so the measured bundle pins **NER568 and event43** together; keep the loader's hash check. A different tagger needs its own evaluation. Measured on revision 09, all 491 readings (301 Profile, 190 automatic) equal to the external reference:

| Set | TP/FP/FN | F1 |
|---|---|---:|
| Profile dev | 497/46/48 | 0.913603 |
| Profile dev2 | 341/27/17 | 0.939394 |
| Automatic strict dev | 496/79/74 | 0.866376 |
| Automatic strict dev2 | 347/70/36 | 0.867500 |

Neither development set passes 0.95. Small numeric differences from the experiment (int8 vectors, owner scores by at most 3.6e-7, cast-reader scores by at most 1.65e-4) changed no decision. The largest of the 491 readings holds 23,628 tokens, 33,000 occurrence rows, 510 shared-event questions, 178 inputs in one bag and 750 earlier-context questions; the [bounds](../feature/watchlist-and-adverse-information.md#paired-evidence-opt-in) stand above each. Time, one process on six cores: 36 s a document at the median and 182 s the slowest of the first 10, the eleventh stopped past nine minutes; the whole run averages 31 s a reading.

Run the [baseline suite](#model-enabled-tests-before-adoption) with the evidence variables unset (its synthetic page test measures NER20). For the paired tests use a separate shell after the Debug build:

```powershell
$env:AML_NEWS_MODELS = "$env:AML_TRAIN/measurements/wi07-joint568/ner568-event43"
$env:AML_EVENT_EVIDENCE = "$env:AML_TRAIN/measurements/wi07-live536/evidence"
$env:AML_EVENT_EVIDENCE_PARITY = "<the exported answers' directory on this host>"
rtk proxy tests/Aml.Tests/bin/Debug/net10.0/Aml.Tests.exe -method "Aml.Tests.Integration.PublicTextReading.OnnxEventEvidenceParityTests.*" -method "Aml.Tests.Integration.Cases.NewsModelCaseTests.The_paired_evidence_bundle_reads_a_case_and_leaves_it_as_it_is"
```

To rebuild the bundle from existing exports, work under `AML_TRAIN/measurements`. The pair uses `wi07-joint568/pair/ner` and `aml43-pair/ev`, with the role head, configs and vocabularies. In an empty sibling of `wi07-live536`, copy its `provenance.json`, `embedding.onnx`, `participant.onnx` and `downstack/out/model.json` with their relative paths, and run `rtk proxy python -I ../wi07-live536/bundle.py` there with the other export directories in place. It verifies the pinned provenance and writes eight files and `evidence.json` under `evidence/` (manifest SHA-256 `c50727a75fbf006df6ab42b5fa0e0f52416e926c697be259e0334aca38abdab2`). The parity answers are separate exports.

### Treat a candidate as a complete inference contract

A candidate is weights, feature configuration, label maps, tokenizer behaviour, learned heads, runtime behaviour and its evaluation revision. A weights filename alone does not identify the predictions.

| Boundary | Invariant |
|---|---|
| Preparation → training | Preserve row identities, labels, order and split provenance. Use every original primary row, including negatives and rows without auxiliary supervision |
| Feature mode → inference | Normalization, crop, markers and document-derived observations must agree in Python and .NET; compare actual token IDs. A changed input needs a compatibly trained checkpoint and measured parity |
| Training → evaluation | Enable training/dropout explicitly for optimizer batches; no dev augmentation; check finite gradients and parameter updates |
| Auxiliary supervision → primary task | Unknown trigger ownership supplies no auxiliary target; it does not turn a primary positive into a negative or remove its row (`unknown_heads` withholds only the unresolved heads from the loss) |
| Checkpoint → report | Record the selected epoch, the epoch-zero baseline and the final weights separately. Selecting epoch zero is not trained improvement |
| Native → ONNX → .NET | Compare short and long inputs, padding, boundary cases and exact tokenizer IDs through the complete runtime path |
| Model → cache | Bind caches to model, config and feature identity; document-dependent event modes also need the source-document identity |

The retained event model uses ordinary CLS pooling. The runtime also supports document-context heads, caption observations and predicate-token pooling; none is in a selected model. Native event inference goes through `event_pooling.event_logits`, which dispatches the saved pooling mode; loading ordinary `BertForSequenceClassification` weights does not. A change to `EventAnswers.EventThreshold` changes the contract and needs runtime evaluation.

### From a diagnosis to a reviewable model change

Start with the source and the label, then trace the exact runtime question and retained token IDs:

| Question | Consequence for a correction |
|---|---|
| Is the gold statement correct for this person, event, certainty and case? | Correct confirmed label errors before training; a structural checker alone cannot certify semantics |
| Does the reader ask the necessary question (`Asked`/`prep.py` parity, entity matching)? | Missing questions or entities need preparation, runtime or NER work; an event-loss change cannot create them |
| Does the model receive the distinguishing information (cropped IDs, markers, context)? | Repair demonstrated information loss while preserving offsets and label alignment |
| Does the available context belong to the queried person and case? | Event-word detection and a global suspect role are insufficient; verify the relation itself |
| Does the model fit train but fail on dev? | Investigate generalization and supervision coverage before more epochs or a loss weight |
| Does a new component actually affect served predictions? | Establish implementation correctness separately from semantic improvement |

1. **Validate the correction.** Annotate → independent verify → sweep; every label file passes `check.py`.
2. **Freeze the comparison.** Record starting weights, exact train/dev inputs, label maps, split and code hashes, settings, the intended failure cases and an adoption rule with numbers. Reproduce the parent's dev counts first. Appending rows changes the seeded shuffle, so a matched control (same base rows, case-only policy and number of updates, at two seeds) isolates the added rows.
3. **Exercise the real path.** A tiny training run, save/reload, row retention, export and runtime parity, then a GPU preflight. Synthetic learning validates machinery, not task F1.
4. **Train and preserve artifacts.** Per-epoch dev probabilities with gold order, selected and last checkpoints, logs, sources and manifests.
5. **Decide on measured behaviour.** Compare identical gold arrays, recovered/lost TP and removed/added FP, with a paired bootstrap by document or case family and with any one family left out; then the actual .NET reader with an isolated cache. Stop unless the gate score at 0.40 improves beyond control seed variation on both development sets and beats NER20/event43 on both.

A low aggregate score or a stagnant sequence of runs does not justify another epoch, learning-rate or loss trial; a proposed correction needs a source-verified failure mechanism and a test that tells repaired behaviour from merely changed confidence.

### Where the artifacts and entry points live

The pipeline is `tools/news-model/` (skill `news-models`; its [README](../../tools/news-model/README.md) says which script reproduces which step, and what cannot be rebuilt from today's labels). The rest is outside the repository; a directory named `models/ner` or `models/ev` does not say which candidate was selected.

| Responsibility | Location |
|---|---|
| Canonical labels | `AML_DATA/labels/v6/ver`, `v6/npa/fin`, `v7/ver`, `v8/ver`, `v9/ver`, `v11/ver` (train only from v7 on), dev corrections in `review-current/fix`; dev2 `v10/ver`; the measured revision above |
| Annotation guideline and checker | `AML_DATA/labels/tools/guideline.md`, `check.py` and review prompts |
| Fixed splits and derived rows | `AML_TRAIN/data-r8/` (`split.json`, `ner-*` and `ev-*` rows), later `prep.py` rounds `data-r11/` to `data-r13/`; dev2 `data-dev2/` |
| Retained native weights | NER `downloads/colab-20261114/aml20/ner/extracted/models/ner` (needs `document-roles.safetensors`), event `downloads/aml43/models/ev`, under `AML_TRAIN`; the ONNX pair and its caches in `measurements/aml43-pair/` |
| Colab staging, downloads | `AML_COLAB_HOME` (immutable `job<N>/`); `AML_TRAIN/downloads/colab-20261114/` (jobs through 29), `downloads/aml<N>/` |
| Metrics, diagnostic arrays, run records; executed source snapshots | `AML_TRAIN/measurements/`; `AML_TRAIN/snapshots/` |

| Task | Entry point and boundary |
|---|---|
| Rebuild derived inputs | `prep.py`; preserve fixed splits, train-only rebuilds for train label revisions |
| Score native dev models | `measure_dev.py ner\|ev <checkpoint> <out>` (stops with an error on the experimental pooling modes) |
| Export a checkpoint | `export_one.py <checkpoint> <out>`; verify graphs, config, vocabulary and learned heads together |
| Evaluate the whole reader | `tools/Aml.NewsEval` ([modes](../../tools/news-model/README.md#the-evaluator-toolsamlnewseval)); `wi07 …` modes for the gate and its diagnostics |
| Written-name and strict measure on both dev sets | `bash tools/news-model/e2e.sh <tag> <pair>` |
| Final per-model test | `measure_dev.py ... --split test --dev-metrics <passing-record>`, only after every development gate passes and the pair, thresholds and reader rules are frozen |

Run Python tools from `AML_TRAIN`. Inference caches contain private input text and stay outside the repository; reuse a NER cache only under matching NER, input and role-head identities, and start event changes with a fresh one. Older launchers kept in `AML_TRAIN` may rebuild held-out files or read test on their own: inspect them before running one.

## Open items the new owner inherits

**OWNER** waits on the owner's or the bank's decision, data or account.

| ID | Work | Goal | Done when | Depends on |
|---|---|---|---|---|
| WI-04 | Decide whether to extend the rule 45 sweep from the measured sets to the training gold | G2 | training scope decided | — |
| WI-05 | **OWNER:** real Cases with the bank's recorded decision and reason per candidate row, as a Case-level measurement set | G3 | the set is in the bundle with a `MANIFEST.json` role; a measurement prints decided rate, wrong conclusions and the counts per model-read fact | the bank's data |
| WI-07 | Reduce wrong ownership: whose step a sentence states | G2 | the gate passes for one pair on revision 09 | independent case material |
| WI-09 | Court material: one record per defendant before reading; read the 40 releases through the product's text path | G2 | recall rises with neither development set falling; the evaluator reads a PDF-sourced release as `WebPages.ReadAsync` does | the score for all 40 awaits WI-11 |
| WI-11 | One final measurement on the held-back sets, aggregate counts only | G2 | the three held-back figures are in [current candidate choice](#current-candidate-choice) | every development gate passed; pair, thresholds and rules frozen |
| WI-13 | Measure a model-read accused or company-officer role in place of the closed word lists of the advisory age hint (`ImplausibleAgeWords.cs`) | G3 | wrong and right hints per pair on the real-shape set and on WI-05's Cases are in [the hint's section](../feature/identity-adjudication.md#implausible-age-at-a-dated-document-advisory) | WI-05 |
| WI-14 | On real Cases, measure the rule reading of event dates in the vendor Profile's English notes (`NotesEvents.cs`, `NotesEventWords.cs`), and a model-read subject and role in its place | G3 | on WI-05's Profiles: notes holding a dated event of the Profile person, hints right and wrong against the bank's decisions, and what each concluding variant (not yet born, under 14) would decide, in the same section | WI-05 |
| WI-16 | Measure whether a combining rule (latest dated item, most advanced stage) beats UNKNOWN for a Profile whose news items read different stages | G1, G3 | a labelled multi-item set measured, result in [several news items](../feature/watchlist-and-adverse-information.md#several-news-items); code changes only if it is right more often | WI-05 |
| WI-17 | Re-run rule pruning after every adopted reader change | G1 | output recorded under [stage rules](#decisions-in-force-and-their-evidence); a rule that may go is deleted with its code, catalog entry, tests and docs | an adopted reader change |
| WI-18 | A stage set labelled independently of the classifier's labels; only then may a language-model fine-tune be tried again | G1 | the set is in the bundle with its labelling record (two blind passes, merged) | OWNER: labelling effort |
| WI-19 | Low priority: non-suspects given a stage by the vote | G1 | only when a non-suspect's stage changes a Case output; court sets would first need non-defendant labels | an approved stage weight |
| WI-22 | **OWNER:** every bundle copy encrypted and in the register (no register was kept as of 2026-11-27); after a document is removed, retrain the models that learned it | G4 | the register lists every copy as encrypted; a removal is followed by a retrained model measured as in [goals](#goals-in-force) | the data owner |

**WI-04.** The sweep of 172 measured documents corrected 4.56 of 100 events (35 additions, 10 removals); 34 of the 35 added links are misses of the retained pair. Five one-pass additions, one duplicate training pair and one dev evidence-span edit stay open. The 211 training batches await the decision; the 60 stage-held and eight reserved court sources are excluded.

**WI-05.** The case file's per-row decision is read today as an imported decision and never as evidence ([legacy review records](../feature/extraction-and-normalization.md#legacy-review-records)). It is the only source of truth for whether a reading changed a decision rightly.

**WI-07.** Training is paused, and nothing measured so far justifies a run ([why the gate is not passed](#why-the-gate-is-not-passed), [tried](#what-was-tried-and-left-out)). What a new proposal needs:

- material: independent case families with the person-to-step scope labelled, shared steps and explicitly excluded persons of the same event included; missing links adjudicated before they count as negatives; the earlier-flagged keys settled first;
- input: what tells a member from a non-member must be in the model's input, and it must first show that it finds the event and its state;
- a specific failure form that accounts for at least 10 % of all misses of a split (proposed screen), and an adoption rule written before the run;
- the invented member/outsider pairs as a control that is passed before any full run, and kept out of the training rows.

Packaged one-epoch candidates, paused (packages in `AML_TRAIN/measurements/gemma-owner-pilot/` and `referral-next/`; control `ev-indictment-unknown`, 189,426 rows, native 0.80083 at 0.35): `ev-semicolon-rosters` (run completed), `ev-search-notification-six`, `ev-speaker-queue`, `ev-confiscation-owner`, `ev-procedure-scope`, `referral-next`; `ev-object-arrest` was run and rejected. Five source-reviewed errors for them are in `measurements/wi07-reviewed-actor-cases.json`; at 0.40 event43 corrects one.

**Open for the user.** The token vectors of 278 bank documents (233 MB, no text, no token numbers) were uploaded to Colab for the whole-text design; such vectors can be turned back into approximate text, and whether that was within what the user allowed is the user's to say.

**WI-13.** The hint becomes a concluding rule only on a measured error rate on real Cases. On the real-shape set it is given to 6 pairs, all strangers, which says what it reads, not how often it is wrong.

**WI-18.** 40 usable person-stage targets across 14 documents exist (17 convicted, 9 indicted, 9 unknown, 4 acquitted, 1 dismissed; `AML_DATA/labels/wi18-independent-stage`); aml47 scored 34 of 40 on them. The set is purposefully selected, for training only: it cannot estimate deployment precision. Its inclusion in a delivered bundle still needs verification.

**Order of work.** WI-05 as soon as the bank can supply Cases. Then WI-07 and WI-09 for G2, and WI-11 once they are frozen. WI-13, WI-14 and WI-16 only as far as WI-05's Cases show the fact changes decisions.

## Tried and not adopted

Do not repeat any of these without a new observation that makes a materially different result possible.

### What was tried and left out

How to read the news rows. Pairs are dev / dev2, counts TP/FP/FN. **A** = the reader before the present ownership checks, 477/51/68 and 318/25/40 (pooled F1 0.8963); **B** = the present reader, 480/42/65 and 324/24/34 (0.9069), both Profile person on revision 09; **G** = an unadopted stack of local readings over A, 492/51/53 and 341/32/17 (0.9159). *Strict* and *working* are the measures above, *native* the event rows of dev, each against its own baseline at the time. All were chosen on the sets they were measured on.

| What | Result | Do not repeat because |
|---|---|---|
| **Stage** | | |
| Fine-tuned Gemma (E4B, 12B; QLoRA on the classifier's train rows) | each alone improved (12B: accept3 146, dev 180), but unanimous precision fell: 12B dev2 100/104, accept 70/73, accept4 193/194 | trained on the classifier's labels it fails on the same persons; only after WI-18 |
| Gemma 26B mixture of experts | accept3 alone 152, the same as the 12B | no gain from size |
| Prompt with the brief's INDICTED and UNKNOWN definitions | dev2 110 → 100, v9 355 → 341 | worse |
| More court-release rows for the classifier (249 or 209) | accept3 alone 112 → 128 / 136, accept4 230 → 216 / 218, the vote fell | more of the same data |
| Non-suspect rows for the classifier (aml58, aml59) | [above](#persons-who-are-not-suspects) | precision on suspects falls |
| Directed acquittal cue in place of the classifier's answer | ACQUITTED F1 0.316 → 0.694, unanimous 860/869 → 869/881 | precision falls (accept3 96/100) |
| Frozen-encoder PCA (768, 96, 32 dimensions) | dev micro F1 0.578 / 0.664 / 0.594 | no rare stage recovered |
| Classifier re-read on windows or on a retrieved passage | windows: 3–10 more decided of 1,244, but they disagree on 590–626 of 869 decided; retrieved: right 1,017 → 896 | the classifier reads only its own input form |
| Majority of two readers | 1,136 of 1,207 right (94.1 %) against 860 of 869; classifier with language model 92 of 102 | below the vote; the majority needs the second look's verification |
| Gemma asked again on the full text | repeats its answer in 145 of 147; 176 newly decided, 160 right | no second opinion |
| Second look by facts without a verification call | held-back, once: 67 newly decided, 63 right | 94 % right |
| The same with verification, for every two-against-one pair | v19, once: 93 newly decided, 87 right against a bar of 98 % | only the classifier-and-language-model pair held (then validated and adopted) |
| Second look where rules and language model agree | fresh pool, once: 28 of 243 left after the exclusions, bar 60; not labelled | too few to judge; the pool's persons of this pair are spent |
| The built second look against the live language model (Colab L4, 102 persons) | 5 of 102 rows differ, bar 2; not explained, the server's run-to-run variation is unmeasured | the path works; the next check is on the bank's endpoint with real Cases |
| Judgment lookup behind court releases for the stage | 56 of 110 releases found, 45 of them mask names; precision 0.81–0.87 | most persons cannot be found |
| **Financial products** | | |
| A trained model (2,814 texts, 150 labelled blind) | 32 of 117 agreed documents name a product; every kind under 30 documents | these texts seldom name one |
| Lookup in 18 official registers (588,828 names and codes) | 5 of 75 agreed mentions found, 1,445 false matches | what adverse news names is mostly unregistered |
| Gemma without training | 44 of 75 found exactly, 359 false; on 498 財報狗 articles 0 exact, 124 false | it names products where there are none |
| **Data and labels for the event model** | | |
| Missing AssetRestraint labels in training (1,128 rows read twice) | 950 of 964 unlabelled rows confirmed without the event, 9 to add (gate 60) | the labels are right, positives are few; 21 removals and 9 additions wait for the labels' owner |
| Restated steps; identical-input contradictions | 4 changes in 227 rows; bound 0.998549 | not a label gap, not collisions |
| Case questions for groups and referral (20,480 rows) | native 0.7975 → 0.7893; written-name 0.8723 / 0.8917 against 0.884 / 0.894; Investigation FP 46 → 23, FN 12 → 24 | no gain over the start; the matched control stopped on a gold error, so no treatment effect is measured |
| 40 court press releases as rows (event44) | held-out release rows 0.742 against 0.727; dev errors 251 against 252 | errors are reading and ownership |
| Made-up rows of a missing kind | held-out made-up rows 0.761 → 0.864; retained in event43 | the gain on dev is not attributable: job41 and job43 also differ in 21,521 case-only rows |
| Masking unresolved indictment labels; petitions as Detention-Requested; same-surname contrasts; object of arrest | strict 0.828 / 0.854; 0.843 / 0.856; 0.841 / 0.862 (baseline 0.84112 / 0.86070); arrest 0.81563 / 0.83538 against 0.82671 / 0.84428 | none rises on both sets |
| Seven one-epoch jobs (source rows, masked, rebalanced; closing fines ×2; trigger location; detention scope) | native on revision B 0.8040, 0.8007, 0.7945, 0.7935, 0.7951, 0.7864, 0.7944 against 0.7975 | scored on native rows only; no end-to-end gain is recorded |
| Inverse-frequency document weights; loss weighting; more epochs | arrest probe 0.70698 → 0.65487; train F1 0.9796 while dev `prior` 26/83; 256 of 276 errors are the parent's | a generalisation gap; retraining moves only low-margin cells |
| Checkpoint averages and ensembles | five averaged 0.80572 against the best single 0.80812; oracle 0.85002 | nothing to combine |
| **Model inputs and structure** | | |
| `mmBERT-base` encoder | 0.872 / 0.881; 173 errors shared | fails the licence decision; no clean-licensed stronger encoder among about twenty |
| Structural heads (document context, trigger binding, caption, predicate decoder, clause rows); second marker pair | reviewed ownership errors stay; 271 against 276 errors | no gain |
| Ownership pilot with the step word marked (jobs 38/39) | AUC 0.89 / 0.86 with gold step words, 0.82 / 0.75 with the type only | marking the word is not enough: a clause-only cue corrects 5 / 0 false positives and harms 24 and 33 hits |
| Input cut to the clause; scope markers; overlapping views; line continuation; letters split from unknown tokens | native 0.79752 → 0.79017; 0.79669; 0.79802 (one document); 0.74758; 0.79369 | the owner is mostly stated outside the step's clause |
| Search cropped to the premises; two or more carried sentences; an arrest roster heading restored | keeps 0 or 1 of 7 explicit owners; no gain, worse at eight; native 0.79752 → 0.80198 | the heading's gain is one document: only after validation on independent bulletins |
| Keeping an absent query name in the input | contradictory cells 528 → 102, dev F1 capped at 0.8950 | training separability, not F1 |
| An earlier passage of the person appended to the input | direct use: 454/87/91 and 318/31/40 against B; ceiling 8 of 99 misses | 512 ambiguous training pairs do not explain the misses |
| Whole-text retrieval readers (three forms) | best 377/295/168 and 269/173/89 | F1 0.62 / 0.67; loses with any family removed |
| Whole-text neural design (frozen BERT, 246,058 new parameters, one T4 run, one seed) | 281/93/264 and 215/74/143; owner sets exact in 6 of 114 and 2 of 47 | rejected alone and as a union (0.855 / 0.860); a further attempt first shows that it finds the event |
| Dropping the marker brackets, or marking one occurrence at a time | pooled over G 0.9159 → 0.9169 to 0.9189, dev2 falls | not shown to come from pointing at the occurrence |
| **NER and entities** | | |
| Witness override; left-context role override; name recovery after anchors; weighted role vote | 0 recovered and 104 correct displaced; roles lost; 4 correct for 13 wrong; one role in 443 | rules on context lose roles; a witness needs a learned role |
| Gold spans and roles substituted | strict 0.828 / 0.854 → 0.845 / 0.891 | upper bound of any NER fix |
| Surnames through parentheses; prefix-sharing names kept apart; organisation-role vote | +0.02 on dev2 from one document with five false Search; three facts for one false; dev2 worse | single documents |
| **Admitting or withdrawing answers in the reader** | | |
| Threshold per label or head; other floors (0.30, 0.10); type cut-offs fitted to the answer | pooled 0.9069 → 0.8999 at 0.30; best fitted cuts over G 0.919 / 0.938 | missed earlier procedures score below 0.20; no cut passes |
| Dropping the own-event requirement, the suspect limit or the whole-case rule (B) | 483/43/62, 331/29/27; 485/42/60, 329/42/29; 481/51/64, 325/28/33 | gains turn with one family; false detentions |
| A group sentence's answer on its score alone (B) | 489/42/56, 330/28/28 | on invented pairs member and outsider pass alike |
| The event sentence asked again with the sentence naming the person (B) | 488/42/57, 331/24/27 | passes for the excluded person in 5 of 12 invented pairs |
| Membership from an equal count, semicolons, a group cue or a roster by two language models | each gain in one document or family; over 120 invented pairs the cue admits both in 80; the roster has 5 of 20 pairs right and admits 2 outsiders | the event sentence is the same string for member and outsider |
| Another person's strong answer prompting a second asking; pooling spans; copying peers' steps | 490/42/55, 331/28/27; pooling opens 190 / 62 keys outside the reference; copying to all 0.795 / 0.860 | another's answer finds a place to read, not an owner |
| A high score (0.90) or a suspect cue admitting whole-case steps (A) | 485/51/60, 331/26/27; with the cue 0.891 / 0.920 | three or four documents; strict dev2 gains ten false |
| One more span by score, similarity or fusion, read with a naming sentence (A) | fusion 481/52/64, 332/30/26; best 489/54/56, 332/29/26 | bootstrap interval holds zero; order-sensitive; peers on one span are not told apart |
| Local clause readings, longer windows, withdrawal on two negative orders (over the above) | G; windows add 2 right and 45 false; withdrawal loses 22 right for 16 false | 48 and 12 corrections short of the gate |
| Spelling rotations; prior marker cues; asset-restraint wordings and floors (over G) | pooled 0.915; 0.9168; 0.9169, at best 0.9191 with occurrence marking | four asset misses in three documents and one family of prior records carry nothing |
| Narrow rules on groups, counts, premises (revision 07) | each removes about as many hits as false positives | no rule lowers errors on both sets |
| Occurrence patterns and hand-built resolvers | no unsupported link on their own set, 36 on new wording; 0 / 1 current owner on real caches | written patterns do not transfer |
| Gemma 12B as owner filter, owner proposer or event reader | filter net −82 on both sets; owner links 0.845 / 0.865; event reader 0.672 / 0.719 | no better at whose step it is |
| Procedural additions at 0.92 or 0.80, and withdrawals (565, 569) | no true positive on any panel; 14 and 6, then 24 and 4 false positives | support elsewhere does not establish a link; a missing score or a stronger rival is no exclusion |
| Withdrawing a person's procedure when only some of the linked units were scored (572) | 184 of 960 person and procedure pairs on 190 development articles had no scored unit, 319 only some; one correct questioning lost, kept once all units must be covered | withdraw only when every linked unit is covered and each excludes the person; the product is unchanged |
| Dropping a detention request because a grant or refusal also stands | no co-occurrence on dev or dev2 | a later request may be pending; settle the labels first |
| Probability filters: one certainty per type, trigger-word filter, a step wherever its word stands, role or entity limits, rule events beside the model's, 前科 / 累犯 / 曾因 patterns, `prior` from another sentence, thresholds for single types | trigger filter 0.814 → 0.790; 3,520 wrong for 134 right; prior 0.79752 → 0.79282 | errors are whose step and which case |
| Position rules (clause, preceding sentence, caption roster, shared quote), whole-case anchor bypassed | strict 0.839–0.844 / 0.859–0.862; anchor 0.84557 / 0.85340 | none rises on both sets |
| An unnamed suspect suppressed beside a higher-scored named one | working 505/62/72 against 508/64/69 | loses more than it removes |
| **Rule digest** | | |
| Eight more offence words; the person inside 除…外 | five words occur nowhere in 190 articles, no Article 22 ② result changes; none of 6 除…外 sentences holds an event | rare on these sets, which says nothing of others |
| Binding a grant or refusal to its own object in the clause (570) | the present certainty is right for 14 of 14 and 7 of 9 triggers; the repair corrected none and lost three | needs a confirmed wrong statement it corrects |
| **Cost** | | |
| int8, ONNX BERT fusion, padded batches, one encoder pass; 2,000 classifications an article | int8 1.2× with fewer people found; one pass 23 % faster, lower F1; no result changed by the budget | `EventQuestions` keeps 1,200 |
| Length-grouped training sampler | padding 76.4 % → 45.6 % in a CPU replay | no GPU run; default sampler until a matched one |
| Joining wrapped lines outside received PDFs (`PdfText.Unwrap`) | 0.692 against 0.681 on 40 releases, dev unchanged | kept for received PDF pages only |
| **Other facts on a page** | | |
| Ages, birth dates, gender, ID digits, company and position beside a name | age 0 of 311 and 1 of 52; gender 2.3 per 100 suspects; an employer has no customer field | almost never there, or nothing to compare with |

## To confirm

- **The input behind 2,795.** The Gemma QLoRA fine-tune is recorded as trained on 2,795 of the classifier's train rows; aml47's own training file has 2,586. Which input version 2,795 refers to is still to be verified.
- **The cause of the NER difference.** The primary NER score 0.912436 (2,777 / 279 / 254) and a greedy-decoding replay 0.91704 (2,791 / 265 / 240) on the same 161 dev documents are different measurements; why they differ has not been fully checked.
