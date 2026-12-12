# Model training: start here

The one place for how the models are trained, measured and accepted. Runtime behaviour belongs to the feature docs linked below; the tools are in `tools/` and the skills in `.claude/skills/`. This page states conclusions and the decisions in force. The run-by-run records (epoch histories, probes, replays and their receipts) are kept with the experiment artifacts outside the repository, under `AML_TRAIN/measurements/` and `AML_TRAIN/downloads/`.

## What the models are for

Two model families, both optional at run time and both readers only: what they read is an input that a fixed rule weighs, never a decision ([decisions: identity and identification](../decisions.md#identity-and-identification), [decisions: sources and list types](../decisions.md#sources-and-list-types)). No model result is ever the identity decision.

- **Stage readers** read the legal stage of a Profile person in attached news ([three readers](../feature/watchlist-and-adverse-information.md#three-readers)). The person-stage classifier is `bert-base-chinese` with a 7-way head, run as ONNX (`Infra/PublicTextReading/Models/OnnxStageClassifier.cs`, `StageModels:ClassifierDirectory`). The language model is Gemma 4 12B q4_K_M on Ollama (Ollama tag `gemma4:12b-it-q4_K_M`; `Infra/PublicTextReading/Models/OllamaStageReader.cs`, `StageModels:LlmUrl` and `LlmModel`, prompt `src/Aml.Infra/PublicTextReading/Models/stage-prompt.txt`). They vote with the rules (`StageVote`): only a stage all three read alike is given; with one model or none configured the rules' stage stands; a configured model whose answer is missing gives UNKNOWN with `STAGE_READER_NO_ANSWER`, which a batch job retries before writing.
- **News models** are the NER role tagger and the event classifier, both ONNX, read by `OnnxNewsModel` (`NewsModels:Directory`) through `NewsModelReading` ([news models](../feature/watchlist-and-adverse-information.md#news-models)). They feed the news digest of the explanation, and the persons read on a received page, marked `MODEL_READ` ([received URL](../feature/external-sources.md#received-url-source-2)). Identity, source-condition and disposition decisions do not consume the digest.

## Read this before training anything

What a model result can change in a Case is set out in [what evidence is worth reading](../feature/system-overview.md#what-evidence-is-worth-reading). Three outcomes change a Case result: an identity NO_MATCH, a condition that is NOT_HIT, and since handoff 060 an identity MATCH on direct document evidence, which with a HIT condition gives HIT. For every pair that is not a MATCH, the legal stage and the news digest change only review priority and the explanation (and, for a page person, whether a condition is HIT or UNKNOWN, which combine the same way). A model gain is worth pursuing only if it changes something a reviewer acts on.

The development material shows what real documents hold ([real material](poc-delivery-plan.md#real-material)). Agency releases and judgments mask most names: 41 % of labelled suspects have a full name at all, and none has an age or birth date beside it. On public media pages an age stands beside 1 of 52 full-name suspects that the rules read. Targets therefore measure what a KYC reviewer acts on: whether the person is involved, the outcome steps, and the steps at case level. Per-cell model capability is not a target. A wrong conclusion costs far more than a REVIEW.

## How a change is judged

Decisions of the owner (2026-11-28), stated here once:

- each news gate is passed only **strictly above 0.95**, checked on integer counts as `2TP > 19(FP + FN)`; a rounded 0.95 is not a pass;
- a news item is right only when its **person, role and event all match**;
- the news gate measures **what the reading says of the Case's person** (owner, 2026-12-12): each labelled suspect in turn is the Profile person, and the facts the reader gives that person are compared with the labels, the 0.95 bar unchanged. The strict score over every person of a document was the gate until then; it is reported beside it, since most of its misses are co-defendants of long documents a reviewer of one person does not read for;
- **Gemma may be used**: a training corpus that is not published does not rule a model out ([licences](#licences)).

How each family is judged:

- **Stage:** the unanimous vote's precision and coverage through `SourceConditions.Determine` with `tools/Aml.StageEval` (skill `measure-stage`), against the [baseline](#decisions-in-force-and-their-evidence), by [the rule](#what-is-judged). One reader's own score never decides.
- **News:** for ONE model pair, the Profile-person F1 (person, role and event of the Case's person) is above 0.95 on dev and on dev2, each on its own ([acceptance gates](#acceptance-has-three-gates)). The strict score over all persons, the NER score, the event classifier score and the KYC aggregate are reported separately, beside it.
- **Held-back sets** are aggregate counts only and never used to choose a model. For the stage models, v11 and accept5 are aggregated only after a change is accepted by precision and coverage on the six development sets. For the news models, the test split, `data-synth/heldout.jsonl` and `data-court/heldout.jsonl` are used once, for a final aggregate check, only after every development acceptance gate passes and the models, thresholds and reader rules are frozen. The current round evaluates dev and dev2 only.

### Goals in force

| Goal | In force | Measured now | Gap |
|---|---|---|---|
| **G1 stage** | Only a unanimous vote gives a stage; adopt a change by [the rule](#what-is-judged); cut rules as far as it allows | unanimous precision 0.967–1.000, coverage 52–79 % on the six development sets; every kept rule is needed | coverage, lowest on accept3 (52 %) and v9 (66 %), at no loss of precision. No coverage target is set |
| **G2 news** | Profile-person F1 strictly above 0.95 on dev and on dev2, each on its own, for one pair; then one final held-back check | NER20 / event43 on revision 09: Profile person 0.88910 dev and 0.90728 dev2; all-person strict 0.84417 and 0.84183; KYC aggregate 0.8827 and 0.8754 | Profile-person F1 short of 0.95 by 0.06090 and 0.04272 |
| **G3 Case value** | A model result matters only when it gives a deterministic rule a fact that can support MATCH, NO_MATCH or NOT_HIT and has a counterpart on the customer record | no rule weighs a model result (see below); no real labelled Case exists ([real material](poc-delivery-plan.md#real-material)) | every Case-level claim rests on synthetic sets; no model fact is measured where a rule could use it |
| **G4 handover** | Every figure is reproducible from the repository plus the data bundle ([data](#data)) | `Aml.StageEval` and `e2e.sh` run from the bundle; aml47's original recipe was recovered; the pre-adoption model suite runs locally | — |

For G3: the news models change no decision on the received-page set ([received URL](poc-delivery-plan.md#received-url-matched-against-the-customer)); which role reading may conclude NOT_HIT is under [can a model role safely clear a suspect?](#kyc-acceptance-on-the-two-development-sets).

The handover reproduction is done: on the restored original, twenty-three dev input/model files matched the bundle manifest and their working copies by SHA-256; the retained news pair reproduced 508/64/69 and 353/40/44 on the written-name measure at 0.40; the stage evaluator reproduced all six unanimous counts. No held-back evaluation was used. See [classifier evidence](#decisions-in-force-and-their-evidence) for aml47’s inputs and ONNX parity.

### Model-enabled tests before adoption

CI has no models, so these run on the machine holding the candidate artifacts before every adoption. Set the two model folders and run the suite from the checkout. For a classifier candidate, supply its own development rows and the final checkpoint's predictions in the same order. The baseline example uses aml47 and NER20/event43:

```powershell
$env:AML_STAGE_MODEL = "$env:AML_TRAIN/downloads/aml47/onnx"
$env:AML_NEWS_MODELS = "$env:AML_TRAIN/measurements/aml43-pair"
$env:AML_STAGE_PARITY_ROWS = "$env:AML_TRAIN/stage-clf/data/dev.jsonl"
$env:AML_STAGE_PARITY_PRED = "$env:AML_TRAIN/downloads/aml47/out/pred-dev-e4.jsonl"
rtk proxy dotnet test --solution Aml.slnx
```

Check the model-backed cases in `StageReaderCaseTests`, `NewsModelCaseTests`, `SyntheticPageCaseTests`
and `SyntheticPageTests` actually run and pass. The classifier parity test (`OnnxStageClassifierParityTests`) requires at least 99% agreement
with its saved predictions. For an adoption involving the live LLM vote, also set `AML_STAGE_LLM_URL`
and `AML_STAGE_LLM_MODEL` and run the model-backed `SyntheticSetTests`. Record the model identities,
test counts and any skipped checks with the candidate's evaluation.

## Data

Labels, texts, measured sets, rows, cached answers and models all live outside the repository. The tools find them through these environment variables (shared workspace defaults in `tools/aml_paths.py`):

| Variable | Points to |
|---|---|
| `AML_DATA` | labelled material: `labels/` (rounds), source texts `judgments/`, `press/`, `news/`, court releases `court/raw/` |
| `AML_TRAIN` | training workspace: data rounds `data-r*/`, `data-dev2/`, `data-synth/`, `data-court/`, measured sets `measurements/{report,court}/`, `models/bert-base-chinese/`, Colab `downloads/`, Python venv |
| `AML_STAGE_WORK` | classifier rows `data/` (default `AML_TRAIN/stage-clf`) |
| `AML_COLAB_HOME` | Colab job folders and packages, mounted at `/home/colab` in the `colab` container |
| `AML_EVAL` | the working folder of the news evaluator `tools/Aml.NewsEval`: its documents in, its rows out (`e2e.sh`, `score.py`) |
| `AML_STAGE_EVAL_OUT` | `tools/Aml.StageEval`'s `out=` folder, read by `gold.py verify` |
| `AML_PY` | the Python interpreter `e2e.sh` runs (by default the venv's interpreter under `AML_TRAIN/.venv`) |
| `AML_STAGE_MODEL`, `AML_NEWS_MODELS` | model folders for the opt-in model tests |

Set `AML_DATA`, `AML_TRAIN`, `AML_EVAL` and `AML_COLAB_HOME` before running any tool. If they are unset, the tools fall back to the previous owner's machine layout. For the Python environment, run `python -m venv` and then `pip install -r tools/stage-model/requirements.txt` (or `tools/news-model/requirements.txt`; the pins are the same), and point `AML_PY` at that environment's interpreter.

**In the repository**, solution folder `/training/` of `Aml.slnx`: the two measurement tools `tools/Aml.StageEval` and `tools/Aml.NewsEval` (built by CI with the solution), the `colab` container's `tools/colab/Dockerfile`, this document and the tool READMEs.

**In the data bundle** (`tools/data`; its password from the data owner): labels, texts, measured sets, rows, the bert-base-chinese tokenizer files, the recorded language-model answers that `Aml.StageEval` replays, the news evaluator's inputs (`aml-eval/`: `dev.jsonl`, `train.jsonl`, `evids-dev.jsonl` when present, `sg-<set>-r17.tsv`), the baseline stage classifier aml47 (`AML_TRAIN/downloads/aml47/onnx/`) and the retained NER / event pair (`AML_TRAIN/measurements/aml43-pair/ner/`, `ev/`; its evaluator caches are rebuilt once with `Aml.NewsEval ... tagcache`). The news evaluator's `dev.jsonl` exists only in the bundle ([what is not here](../../tools/news-model/README.md#what-is-not-here)), so a lost bundle loses G2's measure. The original alone holds the news-event labelling guideline, checker and prompts (`AML_DATA/labels/tools/`); the pseudonymised copy leaves them out. The models were trained on the real texts and are as sensitive as the data. Restore steps: [tools/data](../../tools/data/README.md#restore-on-another-host).

**What you must get yourself** (neither in the repository nor in the bundle):

- the base model's weights: Hugging Face `google-bert/bert-base-chinese` at the revision [tools/data](../../tools/data/README.md#base-model) names, `model.safetensors` into `AML_TRAIN/models/bert-base-chinese/` beside the bundled tokenizer files (no script downloads it there; a Colab job of `train_stage.py` fetches it by id);
- a Google sign-in of your own inside the `colab` container;
- Ollama with the model tag `gemma4:12b-it-q4_K_M`.

The data is **sensitive personal data**: real names of people in criminal proceedings. Any output, log, commit or report holds counts and hashes only; never copy a name or a quote. To move the data to another machine, use `tools/data` (skill `data-bundle`). It makes an encrypted original and a pseudonymised copy. The data owner is the person who types the 7-Zip password. The pseudonymised copy is **not** name-free and is still sensitive. The real→pseudonym map exists only inside the original, and no one opens or prints it.

**Labelling** uses `tools/labels` (skill `label-data`) for stage labels, with [`stage-brief.md`](../../tools/labels/stage-brief.md) as the brief of record. The news-event labels follow the guideline of record, `AML_DATA/labels/tools/guideline.md` (outside the repo, with its `check.py` and review prompts). Labels go through annotate → independent verify → sweep, each step by a different annotator; reports carry anonymous document/party IDs and counts only. Fix label errors before any training, and stop a run as soon as a label error turns up. Re-running a site's boilerplate filter changes old texts and breaks label offsets, so back up first.

Some decided news-event rules are easy for a newcomer to get wrong. They are guideline rule 45, which labels a step only when stated:

- an implied step is not labelled;
- another case's step is at most a `prior`;
- a group's step goes only to the members the sentence or its context ties to it, never to an unnamed member.

The court-release stage brief asks a different question: the highest stage the text states, another case's included.

## Where it runs

- **Colab** runs the small models (classifier, NER, event) on a T4 and Gemma 4 on an L4 (24 GB, bf16, about twice the T4's speed for the 12B model), through `tools/colab` (skill `colab-job`; [README](../../tools/colab/README.md): prerequisites, job contract, runner, exit codes):
  - The runner refuses to start when the session already exists, and it must confirm the stop.
  - After every job, check yourself that `colab sessions` lists no `aml` session. An idle VM burns compute units.
  - Every call runs under a timeout.
  - After the start, confirm that the job really runs on the VM: peek shows `alive=True` and `log.txt` advances, with `nvidia-smi` in the job's log. A start command that returned proves nothing. A local observation timeout is not evidence that training ended: recheck the same session and its advancing steps rather than starting a replacement job.
- **Jobs.** Classifier job folder: [tools/stage-model](../../tools/stage-model/README.md#train-and-export-on-colab); language model jobs: `tools/llm-stage/build_job.py`; news jobs: `tools/news-model/build_job.py`. Run with `colabjob.py package` / `check` and `run_job.sh <name> T4 <download dir>`. A job stages only the permitted inputs, uploads no test-split input and pins the tested environment in `run.sh`. The language-model job checks its inputs against the measured rows during the build. The classifier row builder checks that training and evaluation share no document. A new trainer's processes must be named in `--alive` and its results listed for download. The runner watches the job, fetches the results in parts, checks md5 per part and SHA-256 of the join before extracting, then stops the session; run no second watcher or launcher beside it. Derive a new job from an old one by deliberate, diffed edits, never by replacing numbers wholesale. Interrupted snapshots, interim backups and aborted jobs keep distinct receipts and never pass as completed results.
- **The Colab login belongs to each person.** The new owner signs in with their own Google account inside the container. The stored token is never printed, copied or committed.
- **Local inference** uses the quantised model on a modest GPU. The product reader and `infer.py` speak Ollama's `/api/chat`, so measure through Ollama. Another local server, such as LM Studio, is good for trying a model by hand only.

## Licences

Under the [licence decision](../decisions.md#licences), the code and the weights must be permissive, and no training corpus may be known to forbid commercial use. GPL weights and research-only corpora are out; CKIP was rejected for this reason. Gemma 4 has Apache-2.0 weights, as `bert-base-chinese` is permissive. The language model reader stays off unless it is configured; a deployment that does not configure it has two readers (the rules' stage stands and a differing classifier only orders review), and G1's baseline would have to be re-measured for that deployment. Commercial media may be measured but not trained on without the bank's licence. A licence review covers both replacement weights and their training corpora; metadata reviews under `AML_TRAIN/candidate-review/` are not approvals. Embedded third-party data is listed in `THIRD-PARTY-NOTICES.md`.

## Current state

- Stage baseline: classifier aml47 and the replayed answers of Gemma 4 12B q4_K_M ([where things live](#where-things-live)).
- News: the retained pair is NER20 / event43, below the 0.95 gates ([figures](#current-candidate-choice)).
- The repository ships no model files and sets no `NewsModels:Directory` (without it the digest is read by rules alone). CI configures no model, so the model tests skip (`AML_STAGE_MODEL`, `AML_NEWS_MODELS`).

## Stage readers

### What is judged

The legal stage is advisory to the reviewer. With both models configured, a stage requires agreement between the rules, the classifier and the language model (`StageVote.Decide`). A change is judged by two numbers per measured set, both taken through the system's own entry (`SourceConditions.Determine` on an adverse-media Profile with the news attached):

- **precision of the automatic stage**: of the persons the three readers agree on, how many get the reference stage;
- **coverage**: how many persons get an automatic stage at all (the rest go to a reviewer).

A change to a reader or to the vote is adopted only if, on each of the six development sets, the precision is not below the current one and coverage rises on the sets it is meant for; the held-back sets are then computed once as a check. Removing a stage rule follows the same measure: it may go when no set's precision falls. Each reader's own count is a diagnostic, not the criterion. Rules are kept only where they are needed for this and cheap to keep ([why the rules are few](../feature/watchlist-and-adverse-information.md#stage-from-attached-news)).

### Measured sets and their boundaries

| Set | Kind | Use |
|---|---|---|
| dev (185 persons), dev2 (126), v9 (390) | reports, press releases, judgments | development: may be looked at |
| accept (114), accept3 (172), accept4 (257) | court press releases | development: may be looked at |
| v11 (362), accept5 (148) | reports; court press releases | held back: aggregate counts only, once at the end of a change; texts and per-person rows never opened |
| v19 (957) | court press releases (225), press releases (144), judgments (588) | development: held back until the second look by facts was measured on it once; it may be looked at since |

Train data never shares a document id or a text with any of the first eight (each builder asserts it); v19 shares no document id with the classifier's train rows (checked once, no builder asserts it). Reference stages come from the annotated events (`gold.py`, the evaluator's derivation); court sets from two blind labelling passes, keeping the persons both give the same stage (`tools/labels/merge.py`, which refuses a pass with format errors; label rounds `v13` → accept, `v14` → accept3, `v15` → accept4, `v16` → accept5). A recheck of accept3's hardest 27 persons by two further blind passes confirmed 26 and split on 1, so the remaining misses there are the readers', not the labels'.

The aml47 launcher evaluated all eight sets after each epoch, including v11, accept5 and the 93-person revision of accept. The export used the final epoch. Held-back scores were observed during training and did not select the checkpoint.

Two label conventions are in use, and a set's reference must follow its document kind. Court releases follow the court brief (`tools/labels/stage-brief.md`: a detention ruling is INDICTED, steps of another case count). Reports, press releases and judgments follow the report convention of `gold.py` (earlier cases excluded, a step that is no stage is ALLEGED, a co-actor tried separately with no stated step is UNKNOWN). v19's court part keeps the persons two blind passes agree on under the court brief; its other part was labelled by two further blind passes under the report convention (732 of 764 persons agreed). Labelled with the court brief throughout, the unanimous vote on v19 reads 397 right of 499; with each kind under its own convention, 478 of 491. The second labelling was ordered on seeing the first figure, before any second-look answer on v19 existed.

### Where things live

The evaluator's built-in defaults (`tools/Aml.StageEval/Program.cs`) are one machine's, so on another host pass `sets=`, `onnx=` and `out=`.

| Responsibility | Location |
|---|---|
| System-level evaluator | `tools/Aml.StageEval` (`dotnet run -c Release --project tools/Aml.StageEval -- <report answers> [court answers] [--heldback] [onnx=<dir>] [out=<dir>] [sets=<dir>]`): runs the real ONNX classifier and replays the language model's answers through `SourceConditions.Determine`; prints per set RULES, CLASSIF, LLM, VOTE, SPLIT, DECIDED and RIGHT; per-person rows in `<out>/<set>.tsv` for development sets only. Measured sets: `AML_TRAIN/measurements/` (`report/`, `court/`) |
| Classifier rows, trainer, scorers, ONNX export | `tools/stage-model/` (`prep_stage.py`, `train_stage.py --save`, `export_onnx.py`, `score*.py`; `selfcheck.py` runs without data); outputs under `AML_STAGE_WORK` |
| Deployed classifier | `AML_TRAIN/downloads/aml47/onnx/` (`model.onnx`, `vocab.txt`, `labels.json`): `StageModels:ClassifierDirectory` and the evaluator's `onnx=` |
| Language model jobs | `tools/llm-stage/` (`build_job.py infer` builds and validates an inference job; `check` rechecks an existing job; the prompt is copied from `Infra/PublicTextReading/Models/stage-prompt.txt`; skill `gemma-stage`) |
| Replayed language model answers | `AML_TRAIN/downloads/answers-20261123/gemma4_12b-it-q4_K_M/` (one person per call, the runtime prompt; job aml49's answers, accept's from job56) |
| Rule pruning | `tools/stage-rules/prune.py`: switches off one rule at a time in a copy of the checkout, runs `Aml.StageEval` and prints per rule the DECIDED/RIGHT deltas and whether it may go (skill `prune-rules`) |
| Labelling procedure | `tools/labels/` (brief, `choose.py`, `merge.py`, `recheck.py`; skill `label-data`); labels in `AML_DATA/labels/` (court releases `v12`–`v17`, recheck `v14r`) |
| Moving the data | `tools/data/` (`bundle.py build\|verify\|remove`, `pseudonymise.py`; skill `data-bundle`): one root with the same layout and a `MANIFEST.json` (role train, dev or heldback, SHA-256, counts per set) |
| Colab jobs | `tools/colab/`; downloads in `AML_TRAIN/downloads/aml<N>/` |

### Decisions in force and their evidence

The counts below are what `tools/Aml.StageEval` prints with the deployed classifier (aml47), the replayed answers and the rules in force (`stage-glossary-6`). They are the baseline a change is measured against; a change that moves them updates this table in the same commit.

| Set | dev | dev2 | v9 | accept | accept3 | accept4 | v11 (held back) | accept5 (held back) |
|---|---|---|---|---|---|---|---|---|
| Unanimous: right / decided | 142/142 | 98/100 | 255/259 | 85/85 | 87/90 | 193/193 | 220/223 | 111/113 |
| Coverage (decided / persons) | 77 % | 79 % | 66 % | 75 % | 52 % | 75 % | 62 % | 76 % |

| Question | Decision | Evidence (through `SourceConditions.Determine`) |
|---|---|---|
| Which vote decides | All three readers must agree when both models are configured; disagreements go to review | unanimous precision 96.7%–100% on the six development sets; with exactly two matching readers the matching stage is right in 68.0%–97.5% (table below) |
| Stage rules | only those the vote needs; the report forms of `stage-glossary-6` | see the list under this table |
| The accept set | 114 persons in 40 releases | both blind passes agree on all 114 (a format error in one pass had first left 21 out of the merge); the deployed model's answers for all 114 are job56's |
| Which classifier | aml47 (bert-base-chinese, job47) | alternatives in [tried and not adopted](#what-was-tried-and-left-out) |
| Which language model and prompt | Gemma 4 12B q4_K_M, one Profile person per call, the measured prompt (`Infra/PublicTextReading/Models/stage-prompt.txt`) | alternatives in [tried and not adopted](#what-was-tried-and-left-out) |
| Runtime Profile names in the prompt | Keep the full Profile name list | adding its romanized form changed 0/42 Gemma answers and 0/42 votes on the real-shape synthetic Cases (see below) |
| Judgments behind court releases | not used for the stage | see [tried and not adopted](#what-was-tried-and-left-out) |

**Stage rules.** The report forms of `stage-glossary-6` are: a clause ending 宣判 read with the next; a clause opening 同案 that does not name the person is not theirs; 提起公訴 in a text that never names the person is theirs. `tools/stage-rules/prune.py` under the unanimous vote: removing any kept rule lowers a development set's precision, or (the subjectless step) keeps it only by deciding 73 fewer persons on v9; removing the wanted-notice rule lowered none and decided more (dev +1, v9 +4), so it was deleted. The fuller rule set was reduced under the earlier two-of-three vote: of 42 rule units 34 went while that vote stayed above 0.90 on every set (accept3 not below its own baseline). The `stage-glossary-6` report forms were found unread by the [synthetic set](poc-delivery-plan.md#synthetic-end-to-end-set) and move no person on the six development sets: kept for the invented texts they read, not for a measured gain; held-back sets not measured for them.

**Profile names.** With either name list Gemma was correct for 42/42 persons, and the unanimous vote was correct for 12/12 decisions with coverage 12/42 (28.6%). All 12 decisions were convictions. The classifier missed all 20 indictments, and the rules missed six of 18 convictions. None of the four UNKNOWN references received a unanimous stage. The paired measurement used 32 synthetic Cases, generator digest `8F2C3008CF9B0BB5`, aml47 and model digest `6114515d63c1…`. All 84 calls returned. This fixture measures addition of a romanized name to a written Chinese name.

**Per-reader diagnostics.** Each reader column counts persons whose stage matches the reference (aml47, the archived Gemma answers, the current rules). For **exactly two alike**, take the repeated stage among three present answers (basis `STAGE_VOTE_MAJORITY` in the evaluator's development rows); the printed `SPLIT` column counts three distinct stages. On accept3 one person has a missing LLM answer and is outside both agreement groups.

| Set | Persons | Rules correct | Classifier correct | Gemma correct | Exactly two alike, right / persons |
|---|---:|---:|---:|---:|---:|
| dev | 185 | 172 | 171 | 165 | 39/40 |
| dev2 | 126 | 118 | 106 | 110 | 17/25 |
| v9 | 390 | 335 | 300 | 355 | 97/121 |
| accept | 114 | 98 | 94 | 108 | 18/24 |
| accept3 | 172 | 127 | 116 | 152 | 58/69 |
| accept4 | 257 | 208 | 230 | 249 | 47/59 |

On accept3 the best individual reader is correct for 152/172 persons; its unanimous subset gives 87 correct stages for 90 decisions. The other 82 persons comprise 69 with exactly two matching stages, 12 with three different stages and one missing answer. Track each group when proposing a coverage change.

**The classifier's training data.** aml47 was trained on 2,586 person rows from 803 documents, with train-file SHA-256 `abaa7f864b1c9a8baa2ac61530c1348e56562fd3f5eb02de86620c349a0f6d06`. The launcher at `AML_COLAB_HOME/job47/run.sh` (SHA-256 `b92e291fae170967f8e162cebe5ff226e4b843bfd3302602aaadb19c54b70748`) ran `bert-base-chinese` for four epochs with seed 1, learning rate 3e-5, batch size 16, accumulation 1, maximum length 512 and unweighted cross-entropy. ONNX and PyTorch agreed on all 20 dev checks, with maximum absolute difference 3.34e-6. Source type and reference stage are strongly associated (Cramér’s V 0.625 across three source types and seven stages, or 0.651 with equal weight per document). Its 90 court-release rows from 40 documents contain 77 CONVICTED, 12 UNKNOWN and one WANTED, with zero ACQUITTED, INDICTED, ALLEGED or DISMISSED. Across all sources there are 30 ACQUITTED from 27 documents, 27 DISMISSED from 11 and 12 WANTED from nine. Reweighting cannot supply missing examples of how a court release expresses an acquittal. The tokenizer yields 2,539 distinct training inputs; all 39 repeated groups agree on their label. All six development sets have zero training document IDs or exact encoded inputs in common with train.

**Where the undecided persons are (handoff 143, stored answers only, the six development sets and v19, 2,201 persons).** The unanimous vote decides 1,363 and is right for 1,341 (98.4 %); 838 are undecided. No vote of two readers reaches that precision: rules with the language model 1,519 of 1,571 (96.7 %), classifier with the language model 1,610 of 1,672 (96.3 %), rules with the classifier 1,434 of 1,538 (93.2 %); on named stages alone 98.1 %, 97.4 % and 95.5 % against 99.3 %. On the non-suspect sets every combination holding the language model gives a wrong stage to 20 of 924, the rules with the classifier to 182. The 838 by pattern, with how often the two agreeing readers are right: the rules differ 309 (269 right), the classifier differs 208 (178), the language model differs 175 (93), three distinct stages 145, one missing answer 1. By reference stage: Convicted 311, Indicted 221, Unknown 144, Alleged 60, Acquitted 47, Dismissed 28, Wanted 27; by kind: judgments 358, court releases 277, press releases 199, news 4. The second look, asked only where the classifier and the language model agree against the rules, confirmed 109 of the 250 eligible in the archived runs, none wrong; with it 729 persons (33 %) stay undecided. So dropping a reader is not a way to more coverage; the next gain is a second look for the 208 where the rules and the language model agree, and nothing in hand decides the 320 where the language model differs or all three do.

**A stronger hosted model does not read the undecided persons (user's test, 2026-12-05).** Two hosted models of one vendor, a flagship and one a quarter of its price, were asked the product's own stage request (same prompt, cut and answer schema, default settings, no reasoning) for 930 persons: 728 of the 838 undecided (all but the 109 the second look once confirmed and the one missing answer), the 22 unanimous and wrong, 100 sampled of the 1,341 unanimous and right, and 80 non-suspects (the 20 given a stage and 60 sampled). Right of the 728: 577 and 573 (79% both), 71% to 76% in the two hardest patterns; right of the 22: 16 and 13; of the sampled 100: 97 and 96; a named stage for a non-suspect: 1 of 80 each; every quote but two in the text. In place of the classifier either decides about 189 more of the 728, 172 right and 17 wrong, leaves 5 of the 22 wrong and undoes 3 or 4 of the sampled 100. Each is wrong with the same stage as Gemma on 77 to 79 persons, more than any other pair but rules and classifier. Two models this far apart in price scoring alike says the undecided share comes from the texts and the reference, not from the reader's strength; reasoning effort was not tried. Decided by the user on this: no hosted model joins the vote, a second open-weight language model is not tried (its bar was 150 more decided with no set's precision lower), and no further work goes into the stage's coverage, since the stage changes no Case result; an undecided stage is shown as the readers' answers with their quotes. Kept as a note: both models were right where the vote was unanimous and wrong more often than not, so a hosted model's use, if any later, is to veto, not to add decisions.

**Where the classifier's gap is.** Count persons for whom two readers give the reference stage and the third does not. On accept3 the classifier alone missed 33 of the 58 such persons: it called 16 of the 17 acquitted persons CONVICTED across all five documents with acquittals (in each, an acquittal cue 無罪, 不受理 or 免訴 survived within 32 tokens of a subject marker; eight were cropped), and in aml47 training all five court-release rows passing the same proximity test were labelled CONVICTED. Twelve missed convictions labelled UNKNOWN came from one document. On v9 the classifier alone missed 60 of 97, including 31 INDICTED read as ALLEGED across 11 documents and 14 DISMISSED read as INDICTED across three. On accept4 the rules alone missed 32 of 47, including 27 CONVICTED read as UNKNOWN from only two documents. The next classifier experiment therefore seeks independent training documents with acquittals beside convictions and releases distinguishing allegations, indictments and dismissals, counting distinct documents as well as persons, measured through the unanimous vote on all six development sets.

#### Persons who are not suspects

The measured sets hold suspects only. On the three report development sets the labels also mark 924 persons as not suspects (officials, victims, witnesses, others); the right answer for them is no stage. Measured with the deployed readers (classifier aml47, which never saw a non-suspect in training; Gemma 4 12B with the deployed prompt):

- the rules alone give a stage to 358 (dev 137 of 515, dev2 89 of 105, v9 132 of 304);
- the classifier gives a stage to 670;
- rules and classifier give the same stage to 182; asked for those, the language model answers UNKNOWN for 160;
- all three agree on a wrong stage for 20 (dev 1, dev2 17, v9 2).

All 20 are ALLEGED, none INDICTED or later; by role Official 18, Other 2, Victim 0 of 175, Witness 0 of 20. Two blind label rechecks confirmed all 20 as non-suspects, mostly officials handling the case. So without models about 4 in 10 non-suspects get a stage; with the unanimous vote about 2 in 100, ALLEGED only. The court release sets carry no labels for persons other than defendants and are not measured.

Training the classifier on these persons was measured and not adopted: aml58 (one non-suspect row per suspect row, 5,172 train rows) and aml59 (1,500 officials, 6,717 rows), with the same replayed answers (held-back sets not run). Unanimous right/decided:

| Set | aml47 | aml58 | aml59 |
|---|---|---|---|
| dev | 142/142 | 146/146 | 146/146 |
| dev2 | 98/100 | 101/103 | 99/101 |
| v9 | 255/259 | 243/247 | 231/235 |
| accept | 85/85 | 84/84 | 82/82 |
| accept3 | 87/90 | 88/94 | 78/84 |
| accept4 | 193/193 | 193/194 | 193/194 |
| non-suspects (924): classifier gives a stage | 670 | 114 | 17 |
| non-suspects: unanimous wrong stage | 20 | 15 (lower bound: one agreement had no replayed answer) | 1 |

The rows remove the classifier's stages for non-suspects, but unanimous precision falls on v9, accept3 (wrong 3 → 6) and accept4 (0 → 1) for both, and aml59 also decides fewer persons (v9 −24, accept3 −6). A wrong ALLEGED for a non-suspect changes no condition status, matrix result or review priority (an adverse-media condition is HIT whatever its stage, [feature doc](../feature/watchlist-and-adverse-information.md#stage-from-attached-news)), while a wrong suspect stage is the output a reviewer reads, so the trade is not worth it and the same recipe is not to be retried. It would be worth measuring again only if a non-suspect's stage came to change a Case output.

To repeat: a measurement root in the set format (`report/<set>-stage.jsonl`) holding the non-suspect persons with gold no stage (UNKNOWN), the language model's answers for them, then `tools/Aml.StageEval` with `sets=<that root>` (a set without a file is skipped). A wrong automatic stage is DECIDED − RIGHT.

## News models

### The system learns answers to two different questions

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

`OnnxNewsModel` supplies model inference. `NewsModelReading` chooses questions, merges forms and applies the runtime's entity/event rules.

The approved base is `bert-base-chinese`. The NER label map has seven roles: `PER-Suspect`, `PER-Victim`, `PER-Official`, `PER-Other`, `ORG-Suspect`, `ORG-Victim` and `ORG-Other`, as BIO tags plus `O`. Canonical `PER-Witness` labels are merged into `PER-Other` by the training reader; the seven-role checkpoint has no witness output. NER reads overlapping token windows. The retained candidate also learns document-level role biases from predicted mentions of the same source form; a person's overall role does not determine who owns a particular event or whether it belongs to another case. The C# product reader uses BIO decoding with a same-form role vote. An eight-role witness candidate (B/I-PER-Witness after the existing 15 token labels) is packaged and its ONNX transport verified, but not trained.

Count distinct documents, not spans, when reviewing roles: across 1,646 eligible r13 training documents PER-Suspect has 30,491 spans in 818 documents, ORG-Suspect 516 in 66 and ORG-Victim 600 in 82, and one document contributes up to 1,568 PER-Suspect spans. A high overall NER score does not establish reliable rare roles: on fixed dev NER20 found zero of six ORG-Victim spans (five false positives); PER-Other (48 FP, 59 FN) and ORG-Other (43 FP, 50 FN) account for 200 of the 505 errors. Of 43 fixed-dev witness mentions, 40 already have the correct person span.

The event model is a multi-label classifier. Its columns encode event types, certainty variants and `prior`. The ordinary input is `[CLS] form [SEP] marked sentence [SEP]`: crop 460 characters around the form, mark every occurrence of that form with IDs 1 and 2, then keep at most 512 tokens. NER inputs lowercase ASCII with an explicit model flag; ordinary event inputs keep their cased normalization. The two input modes must not be conflated.

#### The question boundary controls what can be learned and found

Training preparation mirrors `NewsModelReading.Asked`: ask about a sentence containing an entity form; also carry one following sentence naming no person to the last-named person when that person is a suspect; and ask every suspect about each sentence that names no suspect (whole-case rows; in a judgment only the defendants listed before 主文). In documents with more than five suspects the label-free whole-case rows are sampled, about three per sentence, so they do not swamp training. The runtime also asks the unnamed suspects about a sentence naming one suspect for a group (等N人), and about any other sentence naming a suspect for investigation and referral only; `prep.py` mirrors both, with only Investigation and Referral active on the latter rows. A gold event outside these questions contributes no event-training row, and it can still be missed by the whole-document reader.

The runtime also merges forms, limits organisation events to applicable procedures and aggregates sentence probabilities per entity. A correct answer on an annotated row therefore does not guarantee a correct document reading: an extra NER entity can create extra questions and false events; a missed entity can prevent a correct event from being asked at all. Count independent positive documents alongside rows before rebalancing.

### Acceptance has three gates

The acceptance gate is the two Profile-person rows below, passed for the **same selected NER/event pair** on dev and on dev2, each on its own, by the rule in [how a change is judged](#how-a-change-is-judged). The strict rows over all persons, the primary NER and primary event scores are reported beside it, and so is the [KYC aggregate](#kyc-acceptance-on-the-two-development-sets); their Pass or Fail is against the same bar and decides nothing.

| Gate | Unit being compared with gold | What remains in the denominator |
|---|---|---|
| Primary NER | Exact span boundaries **and role**, using the acceptance scorer's greedy decoding | All 3,031 original gold spans in 161 dev documents |
| Primary event | Label decisions on prepared entity-form/sentence rows | All dev rows the current asking rules produce (8,050 rows, gold support depends on the dev revision below); unsupported gold labels count as FN |
| End-to-end extraction (the gate) | Exact (document, party ID, document role, typed event including certainty) from the product reader | One fact per annotated participant and distinct tuple; see below |

Under the primary NER definition, an Other prediction on a gold witness at the same boundaries counts as one false positive and one miss.

End to end, an event shared by several persons is scored per person, and case-level procedure steps are scored separately. A wrong owner or role adds a false positive and leaves a missed gold fact, and the 161-document dev and 29-document dev2 are reported separately. The strict score is computed with `tools/news-model/score_role_event.py` on the full product dump. `F1 = 2TP / (2TP + FP + FN)`. Boundary-only NER scores, BIO-constrained diagnostics, training fit and masked-language-model loss answer other questions and cannot replace these gates.

**Use written-name F1 to diagnose name matching.** Day-to-day comparisons score every annotated event of the dev documents and of the second dev set, at the runtime floor of 0.40. The reader's answer is per written name, so two rules decide who a read name is:

- a read name that is a fragment of exactly one annotated person's written form counts as that person;
- annotated persons whose written form is identical in the same document (two masked names written alike) are one name, and their gold events are the union. Nothing in the name tells them apart, and scoring them apart counts one unavoidable miss and one unavoidable false positive per event. Persons the text does tell apart, for example by a bracketed role after the same surname, stay separate.

These rules are part of the measure, not of the models: compare a number only with numbers scored the same way.

**Thresholds.** The primary event threshold is selected on dev over 0.05–0.95 in 0.025 increments. End-to-end calibration uses the runtime's effective 0.40 floor through 0.95 at the same increments; an outer threshold below the runtime floor cannot recover already-filtered outputs. Recount a probability dump first, then confirm its optimum through the actual .NET evaluator. On event43, leave-one-document-out calibration over 135 documents gives 0.79192 shared and 0.79444 per head (paired document-bootstrap 95% interval for the change −0.00851 to +0.01287). Keep 0.40 as the comparison point.

**Event43 development gold.** Compare candidates on the same gold revision. Both revisions have the same 8,050 rows, 25 heads and probabilities. Six gold cells differ across five rows in three documents. Revision B adds five positives and removes one. Every gold label has a head. Changing thresholds within either revision preserves its gold support.

| Dev rows (SHA-256 prefix) | Gold positives | TP / FP / FN at 0.40 | Micro F1 after maximizing each head's F1 separately over distinct dev scores | Maximum joint micro F1 with one threshold per head (TP / FP / FN) |
|---|---:|---|---:|---|
| A, aml43 run history (`1d720141f848dc7a`) | 1,194 | 963 / 259 / 231 | 0.822335 | 0.823832 (961 / 178 / 233) |
| B, ev-request-outcome (`37b73e56649118f0`) | 1,198 | 965 / 257 / 233 | 0.823132 | 0.824636 (964 / 176 / 234) |

Run `python -X utf8 replay.py` in `AML_TRAIN/measurements/event43-dev-gold-denominator/` to reproduce the counts and input digests. Each examined candidate and its control share a gold revision. Use the per-job mapping in the adjacent `RESULT.md` before comparing results across jobs. Run `python joint_micro_recount.py` there for the joint optimum over distinct scores. This independently reproduces the historical counts on B. The original scorer script has not been located.

**Revision B is the reference.** B is the fixed 8,050 rows under the current gold: every one of its rows carries the labels of the latest label build (`data-r13`, 2026-11-26), and A carries those of the build of 2026-11-18 (`data-r10`), 0 rows differing in each case. The six cells are the gold corrections of 2026-11-26, each read against its text under the guideline rulings of that day (checker 0 errors). A is therefore stale; jobs prepared on 2026-11-29 took it from an older job folder. A new job's dev rows hash to `37b73e56649118f0`. The jobs scored on A are recounted on B from their saved probabilities, no rerun (final epoch, 0.40; `lineage2.py` and `recount.py` in `AML_TRAIN/measurements/event43-dev-gold-reference/`):

| Job scored on A | TP / FP / FN on A | TP / FP / FN on B | Micro F1 on B |
|---|---|---|---:|
| ev-source01 | 962 / 238 / 232 | 964 / 236 / 234 | 0.8040 |
| ev-source01-mask | 959 / 246 / 235 | 962 / 243 / 236 | 0.8007 |
| ev-source01-rebalance | 947 / 244 / 247 | 949 / 242 / 249 | 0.7945 |
| fine-closing-control | 955 / 259 / 239 | 957 / 257 / 241 | 0.7935 |
| fine-closing-unknown | 963 / 269 / 231 | 966 / 266 / 232 | 0.7951 |
| ev-trigger-location | 933 / 247 / 261 | 935 / 245 / 263 | 0.7864 |
| ev-detention-scope | 956 / 258 / 238 | 958 / 256 / 240 | 0.7944 |

Against event43 at 0.40 on the same revision (0.7972 on A, 0.7975 on B) each of the seven stays on the side it was on, and so does fine-closing-unknown against its control.

**Splits.** Train is for optimization, dev for checkpoint and threshold selection, test for final validation. Keep split identities and held-out gold fixed. Add eligible new sources to train only, excluding duplicate and related held-out material. If train labels change, compare both candidates on the same evaluation revision. Earlier test results belong to their historical model/data revisions and do not validate the retained candidates.

#### KYC acceptance on the two development sets

The KYC aggregate is reported beside the gate, not as the gate. Score the same NER/event pair on each fixed set at a fixed probability threshold. A fact is counted once per document, owner, event type and certainty. The two case steps use the document as owner. Score the explicitly named subject's involvement separately from their steps; gold involvement means the annotated Suspect party (including organisations), and a predicted involvement is counted when the Profile-name reader returns Suspect. Each annotated subject is queried using all recorded forms of at least two characters; shared forms connect annotations within a document. This benchmark covers known subjects; unmatched entities on an open-ended page are covered by the written-name comparison.

| Scored fact | Types | Primary TP/FP/FN | Secondary TP/FP/FN |
|---|---|---:|---:|
| Subject involvement | Suspect | 178/9/14 | 132/12/20 |
| Personal outcome | Indictment, NonIndictment, Conviction, Acquittal, Confiscation, Fine, RegulatoryPenalty | 121/26/11 | 58/15/5 |
| Personal procedure | Search, Questioning, Arrest, Detention, Bail, AssetRestraint, Appeal, WantedNotice, Extradition | 186/47/37 | 170/18/32 |
| Case procedure | Investigation, Referral; deduplicate across all returned entities in the document | 61/7/2 | 29/0/0 |
| Prior case | PriorRecord for the named subject; an event annotated as prior contributes only here | 28/6/5 | 5/2/1 |
| **All facts, NER20/event43 at 0.40** | **KYC aggregate micro-F1** | **574/95/69 = 0.8750** | **394/47/58 = 0.8824** |

Stated, requested, negated and hedged are distinct answers. Event-only TP/FP/FN were 363/78/53 stated, 31/7/2 negated and 2/1/0 requested on primary dev; 244/30/37, 3/1/0 and 15/4/1 on secondary dev. Neither set had a hedged gold fact or prediction, so hedged recall is unmeasured. Use `Aml.NewsEval <pair> dev cached kyc=dev labels=<AML_DATA>/labels min=0.4 cache=<pair>/cache out=<AML_EVAL>` for primary dev; for secondary dev use `train cached kyc=dev2` and `cache=<pair>/cache-dev2` (the evaluator calls its second development document file `train.jsonl`). This baseline used the restored original bundle labels and the corresponding fixed dev documents.

The source audit found related releases, repeated passages and a byte-identical judgment under two IDs. The screened sensitivity split omits 14 primary documents and one secondary document with known exposure risk; at 0.40 the retained pair scores 538/90/67 (0.8727, 147 documents) and 372/40/57 (0.8847, 28 documents). Full-set counts above remain the official baseline (recount `kyc-counts=<file>` against `measurements/wi08-source-screened/sensitivity-splits`). At fixed gold and without regressions, reaching 0.95 on the KYC aggregate requires at least 97 primary and 58 secondary fact corrections; five documents account for 51.8% and 48.6% of errors respectively.

**Can a model role safely clear a suspect?** On annotated Profile subjects, victim precision is 47/49 on primary dev and 11/17 on secondary dev; official precision is 360/377 and 84/84. Returning either role would clear 2 of 192 and 5 of 152 annotated suspects if a rule trusted it unconditionally. Through `PageReadings.Read` for received-page candidates (no gold names given to the reader; unmatched or ambiguous candidates stay in the precision denominator), victim precision was 46/51 and 8/9, official precision 350/385 and 84/84, and trusting either role would wrongly clear 2/192 and 1/152 labelled suspects. These are development documents, not adjudicated bank Cases. Today only a victim's or an official's role word read by the rules concludes `NOT_HIT`; the models' party is not used, and weighing it is a separate change with its own measure, decided by the count of suspects it would clear.

### Current candidate choice

The retained development choice is **NER20 / event43**; its graphs are `AML_TRAIN/measurements/aml43-pair/` (see [where the artifacts live](#where-the-artifacts-and-entry-points-live)). A deployment supplies that directory as `NewsModels:Directory`; the model-gated tests read the one `AML_NEWS_MODELS` names.

| Measure | Selected candidate | TP / FP / FN | Dev F1 | Threshold | Gate |
|---|---|---|---|---|---|
| Primary NER | NER20 with ASCII input mode and document-role head, original witness gold | 2,777 / 279 / 254 | 0.912436 | — | Fail |
| Primary event | event43, ordinary CLS input/output | 963 / 259 / 231 | 0.797185 | 0.40 | Fail |
| Strict person/role/event, dev documents, WI-04 revision 05 | NER20 / event43 | 489 / 90 / 115 | 0.82671 | 0.40 | Fail |
| Strict person/role/event, second dev set, WI-04 revision 05 | NER20 / event43 | 347 / 57 / 71 | 0.84428 | 0.40 | Fail |
| Working end to end, dev documents | NER20 / event43 | 508 / 64 / 69 | 0.884247 | 0.40 | Fail |
| Working end to end, second dev set | NER20 / event43 | 353 / 40 / 44 | 0.893671 | 0.40 | Fail |
| Working end to end, 40 court releases | NER20 / event43 | 139 / 28 / 77 | 0.725849 | 0.40 | — |
| Profile person, dev documents (176 persons, revision 09) | NER20 / event43 | 477 / 51 / 68 | 0.889096 | 0.40 | Fail (gate) |
| Profile person, second dev set (125 persons, revision 09) | NER20 / event43 | 318 / 25 / 40 | 0.907275 | 0.40 | Fail (gate) |

The two Profile-person rows measure one known person per news item. Each labelled suspect in turn supplies all written forms as Profile names, people sharing a form are grouped, and the scorer counts only entities the reader marks as the Profile's. This is the gate since 2026-12-12. Profiles with zero reference events still enter the score. Victims and officials are outside this particular rotation. The legacy evaluator's embedded labels gave stage agreement for 161 of 176 and 122 of 125, any-step agreement for 170 and 125, and 41 and 16 Profiles with no reference event. Those diagnostics use the embedded labels. The legal stage used by the system comes from the reader vote ([stage readers](#stage-readers)).

Notes on the rows:

- The event rows are those of the current asking rules (8,050 dev rows), so they are not comparable with candidates measured on earlier row sets.
- The Profile-person rows are the gate (2026-12-12); the strict rows were until then. The working rows use the written-name measure, not the gate's form. The primary NER row and a replay of NER20 with greedy decoding on the same 161 fixed dev documents (2,791 / 265 / 240, F1 0.91704) are two different measurements; the cause of the difference has not been fully checked. The second dev set is 29 documents never used for training; the working rows are scored on the corrected gold (`review-current/fix`). Thresholds and reader rules were chosen looking at the dev sets, so neither is an untouched estimate; the test split is.
- In the working rows the reader counts one person written several ways as one entity: a mask written ○, Ｏ or O, an anonymised form (王嫌, 王某) beside the one named person of that surname and role, and a name tagged one character too long. An anonymised form beside another of its surname with no name written for it, and a surname-only form shared by two suspects, stay apart on purpose.
- The remaining dev errors sit mostly in sentences naming several suspects or one for a group (王○○等N人) and in two long documents (a judgment with twenty suspects, a group case with eight). On the 40 court releases (the set the three court-release readings of the feature doc were designed on) 79 of 92 misses sit in two releases, of 22 and 13 defendants: the first's are of ownership (one sentence naming many persons), the second is a table, one cell a line.
- **No display bar makes a stated fact almost never wrong (handoff 144, second model family, existing outputs only).** At 0.40 the KYC facts score 585 / 97 / 58 on the primary set, 402 / 47 / 50 on the second and 182 / 46 / 67 on the 32 court releases (true positives, false positives, false negatives). Raising the event threshold to 0.95 keeps 518 and 332 right facts with 56 and 23 wrong; facts both the rules' digest and the models' state reach precision 0.89, 0.95 and 0.94 while keeping 37 %, 54 % and 40 % of the right ones; a quote that names the person does not separate right from wrong (0.81 against 0.84 on the primary set). The only conditions at 0.98 on all three sets keep under 9 % of the right facts on the news sets. The rules' own digest adds little beside the models: 18, 14 and 19 right facts the models miss, among 349, 247 and 58 wrong ones. The 97 wrong facts of the primary set by the gold's evidence: 27 the same person and step in the quoted sentence that the gold marks as a prior record, 6 the same with another certainty, 20 a step the sentence gives another person, 17 another step of the person in that sentence, 9 a suspect the gold gives another role, and 35 the stored labels cannot settle (the reader inferred a step, or the gold lacks it). Of the 124 wrong events, 54 are a step the quoted span gives another person. So the errors are who a step belongs to and whether it is a prior record, not weak probabilities; a filter does not remove them, and the 35 open and 27 prior cases need a second adjudication before the true rate is known.
- **The wrong news facts are mostly real errors, not label errors (handoff 146).** Two sealed blind passes of different model families (one agent per batch, the brief and the texts only) read 555 items of the three sets: every false positive (190), every false negative (175) and as many true positives as controls (190), unmarked and shuffled. Where both passes agree: of the 190 false positives 89 are not stated as asserted (not stated at all 25, another role 19, another person 15, another step 11, a prior record or other case 11, another certainty 7, implied 1), 19 are stated, so label errors, and on 82 the passes differ; of the 175 false negatives 129 are stated, so real misses, 10 are not, and 36 are split; of the controls 159 are confirmed, 8 rejected and 23 split. With the agreed corrections alone the KYC facts would be 596 / 86 / 53, 400 / 49 / 45 and 184 / 44 / 67 (precision 0.874, 0.891, 0.807), within two points of the scored figures. The 27 facts the gold marks as a prior record are not settled by it: 6 stated, 4 prior, 16 split. The passes differ on a quarter of all items (141) and on one control in eight, so the guideline does not decide a quarter of these facts for a careful reader; no label or set was changed. What follows: correcting labels does not make the digest precise; the errors to remove are a role, a person and a step read wrongly, and the guideline needs its unclear cases settled (a search at premises another person used, a not-separately-acquitted passage, a member known only by a nickname were reported by the readers) before a rate near 0.98 can even be measured.
- **Court tables.** Eight of the 40 releases belong to the final held-out set. On the other 32 raw HTML pages the retained models score 121 TP / 28 FP / 74 FN at 0.40 (precision 0.812, recall 0.621, F1 0.703), against 119 / 28 / 76 (0.810, 0.610, 0.696) on the ordinary text alone: the reader adds a defendant's verbatim disposition row where the court table names the owner. Both recovered convictions come from one table; both general dev readings are unchanged. Rows naming several defendants with distinct dispositions do not establish individual ownership. The 40-release row above predates this change.
- Of 103/54 strict misses on dev/dev2, 8/3 have the right person and event but the wrong role, 26/16 lack a matched extracted entity, 19/5 have a matched entity but no prediction of that event type in the document, and 50/30 have a matched entity and that type predicted for others. The remaining errors are whose step and which case.

#### Commercial media pilot

Two reviewers and source adjudication established 16 named people, six organizations and 34 document–party–event triples on five articles from three publishers. NER20 / event43 at 0.40 produced the following counts. Every emitted triple enters precision, including predictions without an annotated party.

| Scope | Article body TP / FP / FN | F1 | Archived HTML through the product TP / FP / FN | F1 |
|---|---:|---:|---:|---:|
| People | 14 / 7 / 18 | 0.5283 | 14 / 9 / 18 | 0.5091 |
| Organizations | 0 / 1 / 2 | 0.0000 | 0 / 1 / 2 | 0.0000 |
| All parties, matching entity kind | 14 / 8 / 20 | 0.5000 | 14 / 10 / 20 | 0.4828 |

On archived HTML the reader found 15 of 16 people, matched 11 with the source role and recovered 14 of the 32 personal event triples. One article describing a four-person family operation accounts for 13 of the 18 missed person events: five belong to a person the tagger missed entirely (supplying the span recovered four; the reader still discarded an arrest score of 0.818 because the passage qualified only for whole-case investigation or referral, `CaseOnly`), and eight to two people tagged as Other (correcting both roles generated the questions, but neither had a named passage scoring at least 0.40, maxima 0.041 and 0.187). Training examples for this failure need separate alias groups, evidence for each participant's role, and relatives who appear only as background. The five articles are a developmental diagnostic; estimating performance across publishers or the 0.95 gate needs separate evidence. The bank has supplied no training licence for these articles. The evaluation-only reference, scorer and receipt are in `AML_TRAIN/measurements/wi10-commercial-media/`.

#### What the retained pair was trained on

event43 is event37 continued one epoch at the same settings on the `data-r8` event rows (173,941 rows, 15,683 of them with at least one label, 20,183 row labels; the rest are the label-free questions the reader asks at run time), with four later label edits in two training documents, plus 539 made-up court-report questions (`data-synth/train-a/b/c.jsonl`) repeated four times: 176,097 rows. job43 took the rows from `data-r11` without its 21,521 `caseonly` rows, which equals `data-r8` with those edits; `tools/news-model/build_job.py` rebuilds it that way and the README gives the hash to check. event37 is the job35 event model (the `data-r8` rows, two epochs from event32) continued one epoch at learning rate 1e-5 with the asked name masked in half the rows. Each job's trained weights are its last-epoch checkpoint, and its `job.json` records the hashes of its inputs. The made-up rows and the court press-release rows (`data-court/train.jsonl`; the eight releases of `heldout.jsonl` are a measure, never trained on) are kept beside the document rows, not merged into them. NER20 is the 2026-11-14 round's rows with the document-role head ([tools/news-model](../../tools/news-model/README.md)).

#### Reader rules

The reader's fixed rules ([news models](../feature/watchlist-and-adverse-information.md#news-models), `NewsModelReading`) were each kept for what it gained. F1 is on the dev documents unless another set is named. The pair and gold behind each figure were not recorded with it, and the baselines differ, so a figure compares only within its row.

| Rule | Measured |
|---|---|
| Event bar 0.40 (`EventThreshold`) | any bar from 0.35 to 0.50: 0.883 to 0.884 end to end; second dev set 0.888 to 0.894 |
| Sentence after a named suspect read for them (`CarryOver` 1) | sentences carried 0: 0.545, 1: 0.576, 2: 0.569, 3: 0.567 |
| Whole-case sentence only for a suspect with an event of their own or a listed defendant | 0.807 → 0.815; dropping the condition costs the second dev set 0.02 |
| More than five suspects: whole-case steps only (`ManySuspects`) | 0.785 → 0.794; second dev set 0.786 → 0.830 (0.773 without the restriction) |
| One suspect named for a group (`Group`) | 0.794 → 0.807; second dev set 0.830 → 0.844 |
| Organisation steps only | 0.763 → 0.772 |
| A bare role word is the one person of that party, else dropped | 0.579 → 0.601 (dropping it always: 0.588) |
| A judgment's order read by rule | 0.851 → 0.854 and 0.881 → 0.884 on the two dev sets, no event lost |
| An appeal filed and dismissed is one event | 12 wrong removed on the 40 court releases; on dev three wrong removed for one right lost |
| The ruling below gives no prior record (`RulingBelow`) | three wrong removed on the 40 court releases |
| A judgment's closing formula not asked (`ClosingFormula`) | eight wrong events removed on dev, none lost |

### Treat a candidate as a complete inference contract

A candidate consists of weights, feature configuration, label maps, tokenizer behavior, learned heads, runtime behavior and its evaluation revision. A weights filename alone does not identify the predictions.

| Boundary | Invariant |
|---|---|
| Preparation → training | Preserve row identities, labels, order and split provenance. Use every original primary row, including negatives and rows without auxiliary supervision |
| Feature mode → inference | Normalization, crop, markers and document-derived observations must agree in Python and .NET. An effective input change needs a compatibly trained checkpoint and measured parity; compare actual IDs rather than treating serialization-only JSON differences as a new tokenizer |
| Training → evaluation | Explicitly enable training/dropout for optimizer batches; preserve mode across dev evaluation. No dev augmentation. Check real finite gradients and parameter updates |
| Auxiliary supervision → primary task | Unknown/ambiguous trigger ownership supplies no auxiliary target; it does not turn a primary positive into a negative or remove its row (`unknown_heads` withholds only the unresolved heads from the loss) |
| Checkpoint → report | Record the selected epoch, epoch-zero baseline and actual final trained weights separately. Selection of epoch zero is not trained improvement |
| Native → ONNX → .NET | Compare real short/long inputs, padding and boundary cases, outputs and exact tokenizer IDs. Test the complete runtime path, not only a synthetic export |
| Model → cache | Bind caches to model/config/feature identity. Document-dependent event modes also require the source-document identity; a pair-only key cannot represent them |

The retained event model uses ordinary CLS pooling. Experimental contracts exist for document-context heads, literal caption observations and query-conditioned predicate-token pooling; the runtime support does not make them selected models. Native event inference goes through `event_pooling.event_logits`, which dispatches the saved pooling mode; loading ordinary `BertForSequenceClassification` weights and calling its default forward does not apply an AML-specific decoder. `export_one.py` uses the matching export wrapper; the generic .NET graph runner then executes the exported computation. The ONNX document-role exporter and C# Tag reader derive feature and bias widths from the configured BIO roles. A change to `NewsModelReading.EventThreshold` changes the inference contract and needs actual runtime evaluation.

### From a diagnosis to a reviewable model change

Start with the source and canonical label, then trace the exact runtime question and retained token IDs:

| Question | Evidence to inspect | Consequence for a correction |
|---|---|---|
| Is the gold statement correct for this person, event, certainty and case? | Canonical annotation and source-reviewed ownership/scope | Correct confirmed label errors before training; a structural checker alone cannot certify semantics |
| Does the reader ask the necessary question? | `Asked`/`prep.py` parity and entity matching | Missing questions or entities require preparation/runtime or NER work; an event-loss change cannot create them |
| Does the model receive the distinguishing information? | Actual cropped IDs, segments, markers, normalization and source context | Repair demonstrated information loss while preserving offsets and label alignment |
| Does available context belong to the queried person and case? | Clause ownership, quoted statements, current/other-case references and retained context | Event-word detection and a global suspect role are insufficient; verify the relation itself |
| Does the model fit train but fail on dev? | Full-train and dev counts on their recorded revisions; error groups and case coverage | Investigate generalization and supervision coverage before proposing more epochs or a loss weight |
| Does a new component actually affect served predictions? | Gradients, zero-effect compatibility, controlled interventions and native/ONNX/.NET parity | Establish implementation correctness separately from semantic improvement |

1. **Validate the source and proposed correction.** Annotate → independent verify → targeted sweep by different annotators; every label file passes `check.py`. Preserve source fingerprints and resolved disagreements. Apply confirmed train corrections before rebuilding.
2. **Freeze the comparison.** Record starting weights, exact train/dev inputs, label maps, split and code hashes, settings and the intended failure cases. Reproduce the parent's complete dev counts before optimizer creation. When a feature mode changes, measure its untrained initialization separately. Appending rows changes the seeded shuffle, so a single score difference measures the whole training run; a matched control isolates the added rows.
3. **Exercise the real path.** Check the actual tiny training entry, gradient paths, save/reload, row retention, unsupported-label misses and export/runtime parity. A real-GPU preflight proves finite updates, active training/dropout and unchanged parent/input files. Synthetic learning validates machinery, not task F1.
4. **Train and preserve artifacts.** Optimize on train and choose on fixed dev. Save per-epoch probabilities with gold/label order, selected and last-trained checkpoints, logs, sources and manifests.
5. **Decide on measured behavior.** Independently reload and score the selected model; compare identical gold arrays, recovered/lost TP and removed/added FP, with a paired document bootstrap. Export and evaluate the actual .NET reader with an isolated cache, then confirm the dev optimum. Revisit the motivating source errors. Accept a pair only when the end-to-end gate passes on dev and on dev2. Deployment is a separate action.

The next experiment follows from unresolved evidence. A low aggregate score or a stagnant sequence of runs does not, on its own, justify another epoch/learning-rate/loss trial; a proposed correction needs a source-verified failure mechanism and a test that tells repaired behaviour from merely changed confidence.

### Where the artifacts and entry points live

The pipeline that rebuilds the retained pair's data, jobs, ONNX export and scores is in `tools/news-model/` (skill `news-models`); its README says which script reproduces which step and what cannot be rebuilt from today's labels. The other locations are outside the repository. Directories named `models/ner` or `models/ev` are not sufficient evidence of which candidate was selected.

| Responsibility | Location |
|---|---|
| Reusable pipeline | `tools/news-model/` (`prep.py`, `build_job.py ev\|ner` (checks the bundle while building it), `export_one.py`, `measure_dev.py`, `gold_merge.py`, `e2e.sh`, `score_role_event.py`) |
| Source texts | `AML_DATA/judgments/`, `press/`, `news/` |
| Canonical labels | `AML_DATA/labels/v6/ver`, `v6/npa/fin`, `v7/ver`, `v8/ver`, `v9/ver`, `v11/ver` (train only from v7 on), dev corrections in `review-current/fix`; second dev set `v10/ver` |
| Annotation guideline/checker | `AML_DATA/labels/tools/guideline.md` (rule 45 in [data](#data)), `check.py` and review prompts |
| Fixed splits and derived model rows | `AML_TRAIN/data-r8/` (`split.json`, `ner-{train,dev,test}.jsonl`, `ev-{train,dev,test}.jsonl`), `data-r11/`, `data-r12/` (`prep.py` rounds); second dev set `data-dev2/` |
| Colab staging | `AML_COLAB_HOME`; immutable `job<N>/` bundles |
| Downloaded weights/logs and verification receipts | `AML_TRAIN/downloads/colab-20261114/` (jobs through 29), `downloads/aml<N>/` (later jobs) |
| Metrics, diagnostic arrays, isolated runtime pairs, run records | `AML_TRAIN/measurements/` |
| Immutable executed source snapshots | `AML_TRAIN/snapshots/` |
| Actual .NET evaluator | `tools/Aml.NewsEval` (built with the solution); its working folder `AML_EVAL` (or `out=`) |

The retained native NER is `downloads/colab-20261114/aml20/ner/extracted/models/ner`; it requires both its encoder and `document-roles.safetensors`. The retained native event model is `downloads/aml43/models/ev`. Their ONNX/config/vocab pair and isolated caches are under `measurements/aml43-pair/`. These paths are relative to `AML_TRAIN`. Older appliers and experiment launchers kept there may rebuild held-out files or read test automatically, so inspect their side effects and pinned inputs before running one.

| Task | Existing entry point and boundary |
|---|---|
| Rebuild derived inputs | `prep.py`; preserve fixed splits and use guarded train-only rebuilds for train label revisions |
| Score native dev models | `measure_dev.py <model> <checkpoint> <out>` (the experimental predicate, caption and document-context modes are not carried over and stop with an error) |
| Export a checkpoint | `export_one.py <checkpoint> <out>`; verify graphs, config and vocabulary together, including required learned heads |
| Evaluate the whole reader | Release `Aml.NewsEval.dll <pair> dev cached e2e min=<threshold> cache=<isolated-cache> idsref=<reference> dump=<file>` (modes in [tools/news-model](../../tools/news-model/README.md#the-evaluator-toolsamlnewseval)) |
| Working end-to-end measure on both dev sets | `bash tools/news-model/e2e.sh <tag> <pair>`: builds the evaluator, scores both dev sets at 0.40 and prints the fragment score and the default measure |
| Final per-model test | `measure_dev.py <model> <checkpoint> <out> --split test --dev-metrics <passing-record>`; use only after every development gate passes and the pair, thresholds and reader rules are frozen |

Here `<model>` is `ner` or `ev`. Run Python tools from `AML_TRAIN`; the .NET evaluator works in `AML_EVAL` and uses the `dev.jsonl` there, derived from the same fixed dev revision. New end-to-end probability dumps contain numeric fields, anonymous IDs and an empty quote column; unknown entity IDs are hashed per document. Working inference caches still contain private input text and stay outside the repository. Reuse a NER cache only under matching NER/input/role-head identities. Event changes start with a fresh isolated cache; document-dependent modes include the document in their key.

## Open items the new owner inherits

Sizes: **S** at most a day, **M** at most a week, **L** more. **OWNER** waits on the owner's or the bank's decision, data or account. Owner dependencies (state of 2026-11-27): bank-adjudicated Cases for WI-05/13/14/16 are outstanding, so independent development work continues; WI-11 is reserved for a frozen pair; neither WI-17's trigger (an adopted reader change) nor WI-19's (an approved risk-policy stage weight) is in force; WI-22 has no copy register. Closed items, and where their result lives: WI-01 to WI-03 and WI-20 ([goals](#goals-in-force), [tests](#model-enabled-tests-before-adoption)), WI-06 ([KYC acceptance](#kyc-acceptance-on-the-two-development-sets)), WI-08 ([tried](#what-was-tried-and-left-out)), WI-10 ([media pilot](#commercial-media-pilot)), WI-12 ([clearing a suspect](#kyc-acceptance-on-the-two-development-sets)), WI-15 ([Profile names](#decisions-in-force-and-their-evidence)), WI-21 ([licences](#licences)).

| ID | Work | Goal | Done when | Depends on | Size |
|---|---|---|---|---|---|
| WI-04 | Decide whether to extend the measured rule 45 sweep to training | G2 | measured sets checked and re-scored below, training scope decided | — | M |
| WI-05 | **OWNER:** real Cases with the bank's recorded decision and reason per candidate row, as a Case-level measurement set | G3 | the set is in the bundle with a `MANIFEST.json` role; a measurement prints decided rate, wrong conclusions and the counts per model-read fact | the bank's data | L |
| WI-07 | Reduce wrong ownership in sentences naming several suspects or a group: a run-time step-word finder, or an ownership rule over a fixed form | G2 | strict person/role/event F1 above 0.95 on dev and on dev2 for one pair, on one gold revision | WI-04 measured revision 05 (complete) | L |
| WI-09 | Court material: one record per defendant before reading; read the 40 releases through the product's text path | G2 | recall on the 40 releases rises with neither development set falling; the evaluator reads a PDF-sourced release as `WebPages.ReadAsync` does | — | M |
| WI-11 | One final measurement on the held-back sets, aggregate counts only | G2 | the three held-back figures are in [current candidate choice](#current-candidate-choice), each gate pass or fail | every development gate passed; pair, thresholds and reader rules frozen | S |
| WI-13 | Measure a model-read accused or company-officer role in place of the closed word lists of the advisory age hint | G3 | wrong and right hints per pair on the real-shape set and on WI-05's Cases are in [the hint's section](../feature/identity-adjudication.md#implausible-age-at-a-dated-document-advisory) | WI-05 | M |
| WI-14 | On real Cases, measure the rule reading of event dates in the vendor Profile's English notes, and a model-read subject and role in place of its word lists | G3 | on WI-05's Profiles: notes holding a dated event of the Profile person, hints right and wrong against the bank's decisions, and what each concluding variant (not yet born, under 14) would decide, in [the hint's section](../feature/identity-adjudication.md#implausible-age-at-a-dated-document-advisory) | WI-05 | M |
| WI-16 | Measure whether a combining rule (latest dated item, most advanced stage) beats UNKNOWN for a Profile whose news items read different stages | G1, G3 | a labelled multi-item set measured, result in [several news items](../feature/watchlist-and-adverse-information.md#several-news-items); code changes only if it is right more often | WI-05 | M |
| WI-17 | Re-run rule pruning after every adopted reader change | G1 | `prune.py` output recorded under [stage rules](#decisions-in-force-and-their-evidence); a rule that may go is deleted with its code, catalog entry, tests and docs | an adopted reader change | S |
| WI-18 | A stage set labelled independently of the classifier's labels; only then may a language-model fine-tune be tried again | G1 | the set is in the bundle with its labelling record (two blind passes, merged) | OWNER: labelling effort | L |
| WI-19 | Low priority: non-suspects given a stage by the vote | G1 | only when a non-suspect's stage changes a Case output; court sets would first need non-defendant labels | an approved stage weight | M |
| WI-22 | **OWNER:** every bundle copy encrypted and in the register; after a document is removed, retrain the models that learned it | G4 | the register lists every copy as encrypted; a removal is followed by a retrained model measured as in [goals](#goals-in-force) | the data owner | S |

**WI-04.** The measured rule 45 sweep covers 172 documents in 25 blind batches, plus 18 previously agreed negative dev documents. Of 986 existing events, 50 corrections were identified (5.07 per hundred). The frozen revision applies 35 additions and 10 removals across 14 documents (4.56 per hundred). Of these, 23 had three blind readings in agreement, 14 had both passes and a confirming reread, and 8 removals followed the counted-surname ruling. Five one-pass additions stay open. The 125 mapping artefacts are excluded from disagreements. Three releases contain compatibility ideograph variants. The two dated guideline notes under 44vv and 45e cover a counted surname and a nickname-only co-offender.

The same NER20 / event43 predictions at 0.40 scored 0.84112 and 0.86070 before correction. Only the strict gate rows above were re-scored. Dev lost six true positives to false positives (four counted-surname links, one arrest and one asset restraint). Four other counted-surname removals eliminated misses. The 17 additions were all missed, including nine prior steps and two bail steps attributed by elimination to people sharing a masked mention. Dev2 converted one false positive into a true positive on Search. The other 17 additions were missed. The observed F1 deltas per 100 applied corrections were −0.05337 on dev and −0.09119 on dev2.

The measured revision lives under `AML_DATA/labels/wi04-rule45-review/sweep281/revision-05`. Its `sweep.json` records the link decisions, hashes, exposure counts and attribution. SHA-256 of the two raw split digests in dev then dev2 order is `be7e526f306f547377c05714451447868dd35a11ed154c7336565a8dcc644b91`. Each split hashes its sorted UTF-8 document keys followed individually by NUL and the raw label digest. Use this directory as AML_DATA for strict replay. The split lists remain under AML_TRAIN.

Of 115 unresolved rows, 72 concern group steps, 22 counted clauses and 21 other rules. A separate sensitivity review covered all 172 assignments, including documents with zero events. Counting distinct party and step keys within each reading, counted clauses support 10 dev and 15 dev2 links and could add 15 and 39 respectively. Group steps support 12 dev and 9 dev2 links and could add 38 and 61. These alternatives overlap. The hypothetical gains in `sensitivity.json` combine absent unresolved keys with the full review and do not enter the scores. One duplicate training pair (17 differing secondary rows and one role difference) and one proposed dev evidence-span edit remain open. The 211 training batches await a separate decision. The 60 stage-held and eight reserved court sources are excluded.

**WI-05.** The case file's per-row decision is read today as an imported decision and never as evidence ([real Case shape](../feature/system-overview.md#what-evidence-is-worth-reading), point 5; [legacy review records](../feature/extraction-and-normalization.md#legacy-review-records)). It is the only source of truth for whether a reading changed a decision rightly; WI-13, WI-14 and WI-16 cannot be measured without it.

**WI-07** is the main G2 gap. Retraining, more documents of the same kind and thresholds move only low-margin cells; ownership was learnable only when the step word's position was given (jobs 38/39 in [tried](#what-was-tried-and-left-out)). Of five source-reviewed errors, all mapped uniquely to the retained input by document, query and sentence; at 0.40 event43 corrects the arrest false positive, still predicts the false indictment (0.986) and misses all three prior records (each below 0.001); four unresolved rows come from two judgments (`measurements/wi07-reviewed-actor-cases.json`). One-epoch candidates, each to be compared with the `ev-indictment-unknown` control (189,426 rows, same event43 start and fixed dev; native 0.80083 at 0.35): `ev-semicolon-rosters` (58 full-context queries from 16 documents, both participant lists visible; run completed), `ev-search-notification-six`, `ev-speaker-queue` (59 Questioning and one prior label in six documents), `ev-object-arrest`, `ev-confiscation-owner`, `ev-procedure-scope`, and `referral-next` (14 Referral-positive case-only questions, 189,440 rows; Referral support 19 rows in ten documents → 33 in fifteen). Their packages and receipts are under `AML_TRAIN/measurements/gemma-owner-pilot/` and `referral-next/`. Compare native dev at the control's operating point and strict person/role/event F1 on both dev sets with the control and with NER20/event43.

**WI-07 training decision.** At 0.40 on revision 05, NER20/event43 misses 115 and 71 strict links on dev and dev2. The role accounts for 8 and 3, a missing entity for 24 and 16, and an event type absent from predictions in the document for 22 and 5. In the remaining 61 and 47, the entity was found and that event type was reported for another party. In 59 and 47 at least one such prediction is strictly correct. These misses span 12 documents per split. The missing party's unrounded pipeline score is below 0.10 in 45 and 45, and in [0.25, 0.40) in only 3 and 2. Replay with the training venv and `AML_TRAIN/measurements/wi07-280/bands292.py` reproduced both prediction sets from cache. The scores include eligibility and aggregation. Another correct party in the same document need not share the same clause.

Before each run, review final results and justify the algorithm, hyperparameters, input features, loss, dimensionality and cross-validation design. Retain batch 16, masked BCE and 768-wide CLS for diagnosis. Trace whether each party and the relevant clause reached an eligible query, distinguishing missing context from low model scores and unresolved labels. Check training supervision separately. A proposed screen for resuming a queued experiment is that its specific form accounts for at least 10% of **all** strict misses in either split (12 or 8). Event type alone cannot establish this. The remaining runs stay paused.

The trace and independent wording review join exactly on all 108 links. Of the 64 under unresolved wording (38 counted clauses and 26 group or whole-case steps), 40 had all aligned queries blocked, 18 reached the model with a full evidence sentence and scored below 0.40, and six lacked a uniquely aligned query. Another 24 earlier-case links are from one development document and all scored below 0.40 with full evidence. In the remaining 20 current-case named or elimination links, ten were blocked, nine scored below 0.40, and one reached 0.40 at a raw head but was not emitted. For the wording pass, a blind recheck of 20 links agreed on 19 primary classes and all 20 settled-or-unresolved flags. Document clustering limits how broadly to generalize.

The third run, object of arrest, reached strict F1 0.81563/0.83538 on revision 05 against the retained 0.82671/0.84428. It recovered one traced link per split. Excluding the 12 affected documents per split gives 0.87356/0.87255 against 0.88091/0.87591. Replaying either broad bypass separately (whole-case anchor or many-suspect guard) increased dev2 false positives by 20 or 60 and lowered its strict F1. Keep the current model and the remaining runs paused. The training venv can reproduce these read-only counts with `trace294v6.py`, `ablation294.py` and `outside292.py` in `AML_TRAIN/measurements/wi07-280`.

**WI-07 measurement.** The original Profile figures 450/106/50 and 294/71/7 use embedded legacy labels. Scoring the same predictions on frozen revision 05 gives the gate rows above. The reader's typed output has no case scope, so the gate scores the union of current and prior typed keys and the prior marker. Historical diagnostic recall on revision 05 gives 32/56 and 6/6 prior-only typed links and 27/33 and 5/6 markers.

**The wording rules came with revision 07** (accepted 2026-12-12; superseded as the measured gold by revision 09, below; `AML_DATA/labels/wi04-rule45-review/sweep281/revision-07`, dev `5e08e3aa…6af42`, dev2 `e6aa3ddd…c949`; revisions 05 and 06 kept for reproduction, 06 never a baseline). It applies three wording rules, decided by the requester on the reviewer's test (would a KYC reviewer reading the sentence take the person to have the step), the owner having left the wording to it:

- **Counted clause.** The step belongs to each person of a set the text closes (every member named, or a roster whose size equals the count), in the step's sentence or elsewhere. A set the text does not close gives the step only to those named in the step's sentence. A count of premises gives no person a step.
- **Group wording.** A whole-case procedural step (referred, indicted) belongs to each named suspect or defendant of the case. An action said of a group without saying whom belongs only to members the text assigns it to. A step on an object or a place belongs to no person.
- **Three states.** A link the text does not support is removed. A link the text leaves open stays in the label marked undetermined and is, in the gate, strict and KYC rows, neither a hit, a miss nor a false positive, emitted or not.
- **Earlier-case steps** keep their marker and their scoring: the reader's typed step has no case scope, so a typed key is the union of both scopes and the marker its own key.

Against revision 05, 60 links are unsupported (36 emitted by the retained pair, 24 not), 21 undetermined (15 emitted, 6 not) and 2 added. With the predictions fixed at 0.40 the gate rows go from 493 / 63 / 77 (0.87567) to 469 / 82 / 68 (0.86213) on dev and from 337 / 28 / 50 (0.89628) to 316 / 39 / 40 (0.88889) on dev2; the strict rows from 0.82671 to 0.82042 and from 0.84428 to 0.82581. The fall is the 36 emitted links the text does not support: the reader gives a group's or an open count's step to a member. A blind reading of a tenth of the reread passages (66) agreed with the adjudication on the owner set in 43, and in 53 after alias and role resolution; of the 13 real differences 8 went to the blind reading, 4 to the adjudication, 1 undetermined, and whole-case steps were reread over both sets.

**Where the gate's errors are (revision 07, fixed predictions).** Misses 68 dev / 40 dev2: none lacks the Profile entity; 49 / 8 reach the model with full evidence and score under 0.40; 15 / 31 are withheld before the model (whole-case anchor 9 / 18, many-suspect limit 6 / 12, case-only rule 0 / 1); 3 / 1 have no uniquely aligned query; 1 / 0 scores 0.40 or more and is not emitted. False positives 82 / 39: the type is labelled for another party of the document in 35 / 19 and absent from the document's definite gold in 47 / 20. Reproduce with `review296/score_trial.py`, `review296/rev07_edits.py`, `review296/profile_errors.py` then `profile_trace296.py` in `AML_TRAIN/measurements/wi07-280`. Event training remains paused; the next step is the false positives and the withheld queries, by narrow rules replayed on cached scores.

**Narrow reading rules do not close the gap (297, 2026-12-12; replay on cached scores, zero cache misses, `AML_TRAIN/measurements/wi07-297`).** Four rules were replayed alone against the gate rows 469 / 82 / 68 and 316 / 39 / 40: a group's or count's step withheld from a party the clause does not name (465 / 76 / 72 and 313 / 38 / 43), the same for a sentence naming exactly one other suspect (468 / 78 / 69 and 313 / 39 / 43), a search counted by premises (469 / 80 / 68, dev2 unchanged), and releasing a query whose party is named in the step's sentence from the two withholding rules (no such query exists; unchanged). Each takes away about as many hits as false positives; none lowers the errors on both sets, so none is specified. The gate's 82 / 39 false positives by cause: the type is absent from the document's gold although its wording occurs 34 / 12, absent without the wording 6 / 7, the step of another party named in the same sentence 14 / 13, of another party in another sentence 1 / 0, a group or count 6 / 1, not attributable 21 / 6. A blind read of twenty (ten a set) agreed with these classes in 15, the 5 differences all inside "not attributable"; it found no item where the text plainly gives the step to the Profile person (the gold is not missing these), and 5 of the 10 dev items where the text leaves the owner open. So the false positives are the reader's: it answers to an event's wording where the step is another party's, nobody's (a hypothetical, a purpose, a witness) or left open.

**The measured gold is revision 09** (299, accepted 2026-12-12; `…/sweep281/revision-09`, 05 to 08 kept; outputs in `AML_TRAIN/measurements/wi07-299`). All 121 gate false positives of revision 07 were read twice blind and adjudicated. Against 07 it only adds: 10 links the text plainly gives the Profile person, and 34 `undetermined` marks (8 where the text leaves the owner open, 26 where the step is said of a group, an operation or an open count that may include the person: the open case of the wording rules). With the predictions fixed the gate rows go 469 / 82 / 68, 477 / 69 / 68 (revision 08, the links and the first 8 marks), 477 / 51 / 68 on dev and 316 / 39 / 40, 318 / 33 / 40, 318 / 25 / 40 on dev2: the rise is the gold's, the reader is the same. Agreement, as measured: the two blind passes gave the same class to 47 of 121, most of the difference on the one boundary between a group and an open owner, which the class list had left unsaid; a further blind read of the 31 group items on that one question agreed with the final split in 29.

**What remains (revision 09, fixed predictions).** False positives 51 / 25: another party's step in the same sentence 17 / 9, in another sentence 8 / 4, a group closed to others 2 / 3, wording that is nobody's step (a hypothetical, a purpose, a witness) 5 / 5, other 19 / 4 (a procedure of another type, a generic mention of an earlier judgment, a time reference). Misses 68 / 40 as under revision 07 above. So the reader's errors are attribution: whose step a wording is. The prepared training data (`data-r13`, 1,507 documents) is not short of such contrasts (the same wording once the person's step and once another's): for another party in the same sentence 9 to 171 documents an event type (Investigation 171, Arrest 138, Questioning 109, Search 87), in another sentence 32 to 120; only a group closed to others is nearly absent (Search 3, Bail 1, AssetRestraint 0), for 5 errors. The counts are a screen by wording, not proof of equivalence (`return09-summary.json`). So more examples of the same kind are not what is missing; a training proposal has to say what else changes. None is made here.

**The step's own clause does not say whose it is (301, 2026-12-12; offline on revision 09, `AML_TRAIN/measurements/wi07-301/diagnose.py`, report SHA-256 `89c50629…`, rerun by the requester with identical output).** A literal locator built from the training triggers alone (1,505 of 1,507 documents after the family check) finds a typed event word in the clause of 474 / 477 and 314 / 318 of the gate's hits, the product's stage vocabulary in 248 and 203: locating the word is not the problem. A cue that gives the step to the one party its clause names abstains on 382 of 477 and 262 of 318 hits, since the clause names none or several, and where it speaks it names another party for 24 and 33 hits against the Profile person for 71 and 23. On the errors it would correct 5 / 0 false positives and 3 / 1 misses under 0.40, and it abstains on 13 of 17 and 9 of 9 same-sentence errors. Net of corrected minus harmed −16 / −32 against the 30 / 17 fixed before the run: closed, no replay built. The owner of a step is mostly stated outside the clause that holds its word, so an input that marks the word, or any rule on the clause alone, cannot carry attribution; a proposal has to bring the earlier clauses' subject to the step.

**Whether the reader sees the person's nearest mention does not explain its errors (302, 2026-12-12; offline on revision 09, `AML_TRAIN/measurements/wi07-302/measure.py`, report SHA-256 `1248ee0f…`, rerun by the requester with identical output).** Every gate item has one row (477 / 51 / 68 and 318 / 25 / 40). Where the Profile person's mention nearest the event word lies inside the text the reader scored, the error rate is 12.8 % on dev and 2.8 % on dev2 (187 and 181 items); where it lies outside, 4.3 % and 6.4 % (208 and 125): no direction holds on both sets, so widening the scored text is not supported. Of dev's 49 misses under 0.40, 21 have the mention inside and 8 outside (20 unresolved): the reader misses steps of a person it sees. The 15 / 31 misses called withheld all have a cached score: they are scored and then kept from the output by the whole-case anchor and the many-suspect limit, whose release was measured and closed above. The false positives stay unread by this measure: for 47 / 19 the event word is ambiguous or not found in the evidence shown (no word of the emitted type at all for 14 / 5), and gold names one owner for only 16 / 5. So neither the scored window (302), nor the clause (301), nor a narrow rule (297), nor more contrasts of the same kind account for the gap; the errors are spread over causes none of which holds a quarter of them.

**The local language model does not attribute the step better (303, 2026-12-12; offline on revision 09, `AML_TRAIN/measurements/wi07-303/`, report SHA-256 `9baaf8fe…`, recomputed from the answer ledger to the same bytes).** The deployed stage reader's model (`gemma4:12b-it-q4_K_M`, local Ollama, temperature 0, one fixed prompt, one run) was asked of each gate item whether the shown evidence states the step of the named person: own, other or open. Of 928 items 922 were answered and 6 stayed missing before submission (638 own, 279 other, 5 open). Counted as a filter it would remove 21 false positives and recover 35 low-score misses on dev (8 and 3 on dev2) while taking away 138 correct hits (93 on dev2): net −82 on both sets against the required +30 and +17. The direction is closed; with 301 and 302 it leaves no measured way from 0.889 / 0.907 to the gate by re-reading who owns a step.

For a justified training experiment, isolate one change against a matched control at two seeds. Group training folds by case and document family, keep related copies together, and report paired changes by document and seed, including results outside the affected documents. Keep both fixed development sets for comparison. Stop unless strict F1 at 0.40 improves beyond control seed variation on both. Adoption also requires beating NER20/event43 on both. The held-back sets stay reserved.

**WI-09.** The court-row reading and its figures are under court tables in [current candidate choice](#current-candidate-choice); its real-model suite record (2,207 passed, one live-Ollama test skipped) is `measurements/wi09-court-row/verification.json`. The score for all 40 releases awaits the eight reserved for WI-11.

**WI-13.** The hint becomes a concluding rule only on a measured error rate on real Cases; the word lists are known to be incomplete (`Core/PublicTextReading/DocumentAgeWords.cs`; WI-14: `NotesEvents.cs`, `NotesEventWords.cs`). On the real-shape set it is given to 6 pairs, all strangers, which says what it reads, not how often it is wrong.

**WI-18.** The independently labelled, incident-screened corpus has 40 usable person-stage targets across 14 documents (17 convicted, 9 indicted, 9 unknown, 4 acquitted, 1 dismissed); three further releases had no eligible subject. Two subjects of the latest blind round were withheld (deferred prosecution; different dispositions on separate charges): neither has an unambiguous single-stage target under the brief. The earlier warrant disagreement was resolved by attributing it to the coded victim. Before training on it, the frozen aml47 classifier scored 18/23 on the first 23 subjects (single-label micro-F1 0.783; four of nine INDICTED recognised, three called ALLEGED, one DISMISSED, one CONVICTED; all nine UNKNOWN in one release) and 16/17 on the next 17 (one acquitted person read as convicted): 34/40 overall (micro-F1 0.850). The blind records and merged `train-with-outcomes.jsonl` are under `AML_DATA/labels/wi18-independent-stage`; inclusion in a delivered bundle still needs verification. This purposefully selected set is for training; it cannot estimate deployment precision.

**WI-19.** All 20 unanimous wrong stages for non-suspects are ALLEGED, and an adverse-media condition is HIT at any stage, so nothing the matrix or priority acts on changes ([non-suspects](#persons-who-are-not-suspects)).

**Order of work.** WI-05 as soon as the bank can supply Cases. Then WI-07 and WI-09 for G2, and WI-11 once they are frozen. WI-13, WI-14 and WI-16 only as far as WI-05's Cases show the fact changes decisions. Stage items as capacity allows, WI-17 after any adopted reader change. Enabling automatic MATCH would change the plan: the stage and the support evidence would then change decisions, which raises WI-12 to WI-16 above the news items.

## Tried and not adopted

Do not repeat any of these without a new observation that makes a materially different result possible. Each was measured on the candidate of its time (news: error counts over both dev sets on the working measure, or strict F1 dev/dev2, unless stated).

### What was tried and left out

| Experiment | Question | Result | Decision |
|---|---|---|---|
| Financial products read from a text, by a model (2026-12-11; 2,369 held documents plus 445 penalty cases and press releases of the FSC and its three bureaus, 150 sampled and labelled blind by two model families, `tools/labels/product_labels.py`) | Enough named products to train and gate a kind? | the passes agreed whole on 117 documents, 32 of them naming a product; every kind under 30 labelled documents (virtual assets 23, funds 9, debt 5, the rest under 5): these texts say who broke which rule, seldom which product | no model trained; not retried on these sources |
| The same by lookup in the official registers (18 datasets of the national open data platform under the Open Government Data License, 588,828 names and codes; `tools/news-model/product_registers.py`) | Do the registers cover what the texts name? | of 75 agreed mentions in the 98 train and development documents 5 found, with 1,445 false matches (two-character names and four-digit codes); 27 misses are in no register, 42 are of a kind with none (virtual assets, schemes) | not built: what adverse news names is mostly unregistered by its nature |
| The same by the language model without training (Gemma, one prompt fixed on the train documents; `tools/news-model/product_ollama.py`, `product_score.py`), on the labelled round and on 498 articles of 財報狗 fetched under the user's ruling ([licences](../decisions.md#licences); `tools/news-model/statementdog.py`) | Does a model that needs neither labels nor a register read products? | labelled round: 44 of 75 agreed products found exactly, 359 false; documents naming no product gave 496 false products a hundred on train and 194 on development; 16 answers cut at the output limit. 財報狗: the two blind passes agreed whole on 63 of 150, 108 of 112 agreed mentions `EQUITY`; 0 found exactly, 20 overlapping, 124 false | not adopted: it names products where there are none; the site adds equity and nothing of the four sparse kinds |
| Fine-tuning Gemma (E4B, 12B; QLoRA on the classifier's train rows) | Better language-model reader? | each alone improved, but its errors join the classifier's and unanimous precision fell (figures below) | not adopted; retry only after WI-18 |
| Classifier with non-suspect rows (aml58, aml59) | Fewer stages for non-suspects? | yes, but lower suspect precision and coverage ([non-suspects](#persons-who-are-not-suspects)) | not adopted |
| More court-release rows for the classifier (v17, 249 or 209 rows) | More of the same data? | accept3 alone 112 → 128 / 136, but accept4 230 → 216 / 218 and the vote fell | not adopted |
| Gemma 26B mixture of experts | Larger model? | accept3 alone 152, the same as the 12B | 12B kept |
| Prompt with the label brief's INDICTED and UNKNOWN definitions | Better prompt? | dev2 110 → 100, v9 355 → 341 | measured prompt kept |
| Judgment lookup behind court releases (Judicial Yuan API) | Stage from the judgment? | 56 of 110 releases found; 45 of those mask names, so 92 of 191 persons cannot be found; judgment-first precision 0.81–0.87 | not used |
| Majority of two readers instead of unanimity | Decide where two agree? | six development sets 1,136 right of 1,207 decided (94.1 %; per set 91.2–99.5 %) against 860 of 869 | unanimity kept |
| Classifier re-read on windows around each sentence naming the person (0–2 neighbours) | Fix its 512-token limit for the undecided? | 3–10 more decided of 1,244, all right; on decided persons the windows disagree or say Unknown for 590–626 of 869 | not adopted |
| Classifier re-read on a retrieved passage (EmbeddingGemma, keyword and semantic ranks fused) | Does choosing the passage help the classifier? | classifier alone right 1,017 → 896 (semantic only 933, keyword only 804); 25–27 more decided; the residual does not separate right from wrong (AUC 0.53) | not adopted; the classifier reads only its own input form |
| Gemma asked again on the full text, two candidate stages, verbatim quote | A second look for two-against-one votes? | it repeats its answer (145 of 147); 176 newly decided, 160 right | not adopted |
| Second look by facts: one yes/no question per disputed stage, semantic retrieval per question, Gemma reads only the passage with a quote, a re-query on "not stated", code maps facts to a stage; it decides WANTED and later stages only | Decide two-against-one votes at the vote's precision? | development: 170 newly decided, 163 right; combined 1,023 of 1,039, coverage 69.9 → 83.5 %. Held-back (once): 67 newly decided, 63 right; combined 394 of 403 (97.8 %) against 331 of 336 (98.5 %), coverage 65.9 → 79.0 % | not adopted as an automatic stage: newly decided persons are 94–96 % right. Retrieval was not the limit (3 of 63 diagnosed cases); the question for a person named as a co-actor without a stated step, and appeal outcomes, were |
| Second look by facts, with a verification call: each newly decided person is asked once more on the text around the quote (3 sentences each side) with a stricter question per fact; the stage stands only when the model confirms the person and that the step happened, with a verbatim quote | Does checking the quote in context reach the vote's precision? | development: 136 newly decided, 132 right (97.1 %); of 133 unanimous persons put through as a control, 124 kept their stage. v19, once, bar fixed beforehand (at least 60 newly decided, 98 % right, combined within 0.5 point of the vote): 93 newly decided, 87 right (93.5 %); combined 565 of 584 (96.7 %) against 478 of 491 (97.4 %), coverage 51.3 → 61.0 %. Court releases 12 of 12, press releases 25 of 25, judgments 50 of 56. A blind recheck of the 6 wrong among 12 decoys confirms 5 (after it 88 of 93, 94.6 %). By agreeing pair: classifier and language model 56 of 56, rules and language model 28 of 32, rules and classifier 3 of 5 | not adopted: the bar is not met. The errors are judgments' co-actors with no stated step and a later step missed. The classifier-and-language-model pair without an error is an observation after the fact (also 54 of 54 on development); it decides nothing until validated on fresh labels. The build specification, should it be built as a measurement, is the handoff [004](../../handoff/004-stage-second-look.md) while that is open |
| The second look as built (handoff 004), replayed on the six development sets: the product's code retrieves and asks, the recorded replies answer (`tools/Aml.StageEval second-look-replay`, 102 persons of the pattern) | Is the built code the validated method? | 183 of 184 questions asked on the recorded passage character for character; 102 of 102 proposed and 102 of 102 standing stages equal. The one differing passage is the measured code's own slip on supplementary characters (UTF-16 offsets used as code points); the product keeps the correct slice (user, 2026-12-01). An independent review then found a blank name form grounding any quote and an unreadable reply envelope read as not confirmed; both fixed before acceptance. Share of the whole fresh pool (1,548 persons in 348 documents, court press releases and judgments): the vote alone states a stage for 455 (29.4 %), with the second look 634 (41.0 %); leaving out the 245 persons for whom all three read no stage, 34.9 % to 48.7 %. Still open after it: 243 where rules and language model agree, 137 where rules and classifier agree, 156 where all three differ, 133 of this pattern not confirmed or not eligible | built as validated |
| The built second look against the live language model (handoff 056): the product's own requests to `gemma4:12b-it-q4_K_M` on a Colab L4, the 102 development persons of the pattern, compared with the measured run | Does the whole path, transport included, give the measured stages? | first run: 8 rows differing, 3 missing answers; it showed the verification request asked for a field `happened` where the measured one asks `status`, and one verification question with an added character (handoff 058 corrected both; the replay could not see either). Repeat: 0 missing, 5 of 102 rows differing (the proposal in 5, the standing stage in 2), against a bar of 2. The tokenizer package and the embedding model load on Linux | the path works; the bar is not met and the 5 are not explained (the supplementary-character passage accounts for at most 1; run-to-run variation of the model server was not measured). No further run planned: the next check is on the bank's endpoint with real Cases |
| The second look for the next split: rules and language model give one stage, the classifier another. Frozen method unchanged, plus two exclusions chosen on the development sets (a proposal of Acquitted is not adopted; a classifier stage of Unknown is not adopted: development 81 newly decided, 78 right, with them 58 of 58). Run once on the 243 persons of this pattern in the fresh pool, none asked before, bar fixed beforehand (at least 60 newly decided, 98 % right) | May this split be decided too? | first reading proposes 91 of 243, verification keeps 70 (Convicted 30, Acquitted 29, Indicted 8, Dismissed 3), the exclusions leave 28 (Convicted 19, Indicted 8, Dismissed 1): under the bar's 60, so not labelled. Two Colab L4 jobs (handoff 054): 465 and 91 questions, 1.60 compute units, balance 387.70 | not adopted: too few persons to judge. The fresh pool's persons of this pattern are spent |
| Plain majority of a two-against-one vote, no second look | Is the second look needed where classifier and language model agree? | development (six sets, 1,244 persons, looked at before): classifier and language model against the rules 92 of 102 right; rules and language model 133 of 147; rules and classifier 51 of 89. Every person the second look decided rightly had a right majority already (54 of 54 in the first pair); the 10 wrong majorities of that pair are all among the 48 it left undecided | not adopted: the majority alone is far under the vote's precision. The second look adds nothing to a majority but selects the ones that hold, so the pair cannot be taken up as a change to the vote; it needs the verification call. Taking it up again needs the readers unchanged, a pool of unlabelled persons large enough for about 100 of this pair (it is about 6 % of persons), and a bar fixed beforehand; only those persons and decoys are then labelled |
| Second look by facts with the verification call, only where the classifier and the language model agree against the rules | Does that pair hold on fresh documents, the readers and the method frozen? | a pool no label round, set or training row held: 544 documents (362 court releases, 177 press releases, 5 judgments), 1,548 suspects read by the news models, of them 312 of this pair. Bar fixed beforehand: at least 60 newly decided, at most 1 wrong, measured once. The method ran on 308 (4 left out for a name form holding a line break): first reading 227, after verification **179 newly decided** (Convicted 152, Indicted 25, Acquitted 2); of 30 unanimous controls 26 kept their stage. Labels: two blind passes of different model families (a Claude model; Codex's, on a re-keyed list, differing from the first on 1 of 358 persons), the 179 mixed with 179 unanimous persons. **178 of 179 right**; the one wrong is a third party to a confiscation read as convicted. The pool is spent | **adopted** for this pair by the user's ruling of 2026-12-01: where the second look confirms, the stage is the two models' stage. The other two pairs are not asked. Build specification: handoff [004](../../handoff/004-stage-second-look.md) while it is open |
| Directed acquittal cue replacing the classifier answer | Fix acquittals? | ACQUITTED F1 0.316 → 0.694, but unanimous precision 860/869 → 869/881 (accept3 87/90 → 96/100) | fails the gate |
| Frozen-encoder PCA pilot (768, 96, 32 dimensions) | Cheaper representation? | dev micro F1 0.578 / 0.664 / 0.594; no rare stage recovered | no end-to-end gain measured |
| Made-up rows of a missing text kind (可上訴, dated earlier steps) | Rows of a missing kind? | held-out made-up rows F1 0.761 → 0.864 at 0.30; dev errors 252 against 260 for the same epoch without them (job41) | **retained** in event43 |
| 40 court press releases as training rows (event44) | Court rows help? | held-out release rows F1 0.742 against 0.727; dev errors 251 against 252; stage agrees for three fewer Profile persons | not retained: errors are reading and ownership |
| Joining wrapped lines (`PdfText.Unwrap`) | Fix hard-wrapped text? | 40 releases 0.692 against 0.681, dev unchanged; 15 of 18 hard-wrapped judgments are tables | received PDF pages only (`WebPages.ReadAsync`) |
| Second marker pair on other persons (job36) | Mark the other persons? | 271 against 276 errors, within one run | not retained |
| `jhu-clsp/mmBERT-base` encoder | Stronger encoder? | 0.872 / 0.881 end to end; 173 errors shared with the CLS line | fails the [licence decision](../decisions.md#licences); no clean-licensed stronger encoder among about twenty surveyed |
| Whole-case steps in a large case at 0.9; a group sentence's steps for all suspects | Recover group misses? | 26 wrong events for none found; about forty wrong events on the second set | left out |
| Missing AssetRestraint labels in the training rows: the 1,128 rows whose sentence has a seizure word, a money-or-property word and the person named (164 labelled, 964 not), each read by two passes that saw no label | Does the event model miss asset seizures (fixed dev rows 11 right, 11 missed, 16 extra; 7 of the 51 natively missed triples, in 6 documents) because training leaves them unlabelled? | no: 950 of the 964 unlabelled rows are confirmed without the event, 9 rows in 9 documents would be added and 5 are split (gate: 60 rows in 20 documents). Of the 164 labelled rows both passes find the seizure in the sentence for 120, neither for 35 (15 documents) and one of the two for 9. The gold trigger sits inside the row's own sentence for 31 of the 35, so the evidence is not in another sentence. Read again with the whole document by two different models (34 rows; one pass left 1 out): both say the event is not this person's for 18 (5 documents: another case 8, another person 2, other 8), stated in the sentence after all for 4, true but shown only elsewhere in the document for 4, true in another sentence for 1, and they differ on 7; of 16 confirmed rows mixed in, both keep 11, both reject 2 and they differ on 3. The two passes are one model and gave the same answer on 1,113 rows, so they are one reading taken twice | no training run. The unlabelled rows are right; what remains is few positives (273 of 176,097 rows), about a tenth of the labelled rows reviewed (18 of 164, in 5 documents) doubtful as labels. 21 removals (the 18, 1 of the 9 rows the first reading split on and the 2 rejected among the confirmed) and 9 additions are candidates for the labels owner, kept with the review outside the repo; no label was changed |
| Trigger-word filter; adding a step wherever its word stands | Is the step written? | row F1 0.814 → 0.790; 3,520 wrong answers for 134 right | left out: errors are whose step and which case |
| Judgment order by rule beyond fine and confiscation; rule events or role words added to the model's; 前科 / 累犯 / 曾因 patterns | Rules beside the model? | worse or nothing more | only fine and confiscation by rule |
| Probability-weighted role vote | Better role vote? | one more role right in 443 | not worth the code |
| Threshold per label or per head | Better calibration? | fitted on dev (test unchanged); see the revision-specific event43 replay above | one bar, 0.40 |
| One certainty per type and sentence; events only for some roles or repeated entities | Filter events? | no change or within noise | left out |
| Carrying context two or more sentences, or via referring words | More context? | no gain, worse at eight sentences | one sentence carried |
| Whole-case steps for a Profile person without an own event | Recover case steps? | first dev up, second down | left out |
| 2,000 classifications per article | Larger budget? | no result changed | 1,200 |
| int8; ONNX BERT fusion; padded event batches; one encoder pass for both models | Faster? | 1.2× with fewer people found; no faster; slower; one pass 23 % faster but lower F1 | left out |
| Length-grouped training sampler | Less padding? | 76.4% → 45.6% padding in a CPU replay; no GPU run | default sampler until a matched run |
| NER witness override from character context | Learn witness role? | fixed dev: 0 recovered, 104 correct roles displaced (F1 0.90134) | disabled; needs a learned role |
| NER left-context role override; repeated-name recovery after anchors | Fix roles by context? | zero repaired, two/three roles lost; dev2 four correct for 13 incorrect | model decisions and baseline decoding kept |
| Same-form role vote on NER spans | Better NER? | fixed dev 0.92547 → 0.94398 with BIO; product rows and KYC counts unchanged | in the product reader; no product fact gained |
| Structural event heads (document context, trigger binding, caption, predicate decoder event29, clause rows) | Fix ownership by inputs? | probabilities change; the reviewed actor/case errors stay | ordinary CLS line kept |
| Ownership pilot, jobs 38/39 | Ownership learnable? | AUC 0.89 / 0.86 with gold step words marked; 0.82 / 0.75 with step type only | needs a step-word finder (WI-07) |
| Event model fit (event26) | Underfitting? | train F1 0.979608 (`prior` 412/415) while dev `prior` 26/83 | generalisation gap; no loss weighting |
| Retraining and thresholds | Do errors move? | 256 of event37's 276 errors are its parent's cells | only low-margin cells move |
| Identical-input contradictions | Is the gap label collisions? | bound 0.998549 (rows) and 0.99875 (heads); 316 of 8,050 dev rows repeat a training input | not the limit |
| Restated steps in the labels | Systematic label gap? | four changes among 227 rows | not systematic |
| Case questions for groups and referral (WI-08) | Mirror run-time questions in training? | see below | event43 kept; matched control pending |
| Masking unresolved indictment labels (`ev-indictment-unknown`) | Ownership by masking? | strict 0.82765/0.85357 against 0.84112/0.86070; native 0.80083 | event43 kept; control for later runs |
| Resolved petitions as Detention-Requested (`ev-request-outcome`) | Petition history? | native 0.79698 → 0.79473; strict 0.84103 → 0.84274 and 0.86245 → 0.85608; intervals include zero | Requested keeps its undecided meaning |
| Surname-procedure contrasts (`ev-surname-procedure`) | Same-surname owners? | native 0.79698; strict 0.84103/0.86245; −0.00010 against event43 | event43 kept |
| Mean of event43 and the one-epoch checkpoint | Ensemble? | 0.80439/0.85745 at 0.45; held-out threshold 0.79482 against 0.79688 | not adopted |
| Five archived checkpoints: average; oracle selection | Combine checkpoints? | best single 0.80812 (aml60 at 0.375), average 0.80572; oracle 0.85002, document-fold 0.84905 | not adopted; the oracle is a bound |
| Inverse-frequency document weighting | Balance documents? | arrest probe 0.70698 → 0.65487 | unweighted |
| Error concentration by document | Where do errors sit? | four documents hold 65.5% of 383 shared fixed-dev errors (45.5% of queries); event43 0.64916 on them, 0.87611 on the other 131 | choose examples by document as well as event |
| Training contrasts counted by document | Enough independent contrasts? | Arrest 369 pairs in 71 documents, Search 129 in 39, Detention 175 in 35, Bail 49 in 10; one-epoch resolves Search 34/39, Bail 5/10 | independent examples with different recipients and explicit dispositions first |
| Exact mention matching on multi-party occurrences | Every participant found? | of 988 training occurrences: all in 462, some in 169, none in 357 | owners scored per occurrence |
| Keeping an absent query name (`--mask-present-only`) | Fewer contradictory inputs? | contradictory cells 528 → 102 (sampled epoch), 559 → 105 (corrected common input); perfect absent-name rows cap fixed-dev F1 at 0.8950; several written forms miss 134/407 present-name positives (one form 24/202) | training separability, not F1; present-name misses tracked separately |
| Gold spans and roles substituted (oracle) | What could NER fixes gain? | strict 0.82765/0.85357 → 0.84490/0.89114 (one-epoch model) | upper bound only |
| Surname spans through parenthetical descriptors; age-slot extraction | Separate same-surname people? | span extension dev2 0.86386 → 0.88395, all from one document, which adds five false Search tuples | experiments, not in the reader |
| Enumerated prefix-sharing names kept apart (`listed-prefix`) | Two names, one a prefix of the other? | three facts recovered, one false Search | scope experiment kept offline |
| Search cropped to the premises phrase | Owner from the premises? | keeps 0 or 1 of 7 explicit owners | full sentence kept |
| Gemma 12B owner proposals and whole-document discovery | Gemma as owner or event reader? | owner links 0.84512/0.86527, intervals include zero, cap 0.85282/0.86634; discovery 0.83333/0.86098; event reader 0.672/0.719 | candidates for review only |
| Ownership rules: separate clauses, preceding sentence, caption roster, shared quote, peer-score transfer | Owner by position? | 0.84014/0.86177; 0.84362/0.85891; 0.83898/0.86070; peer row F1 0.79752 → 0.79572 | whole-quote reader kept |
| Bypassing the whole-case anchor | Admit high scores? | dev 0.84112 → 0.84557, dev2 0.86386 → 0.85340 (dev2 on that replay's own baseline) | anchor kept |
| Suppressing an unnamed suspect beside a higher-scored named one | Fewer wrong owners? | 505/62/72 against 508/64/69 | answers kept |
| Arrest input cut to the target clause; scope markers | Clause scope? | 0.79752 → 0.79017; markers 0.79669 | full sentence kept |
| Directional-distance arrest probe averaged in | Position feature? | subset 0.86829 → 0.85024 | archived readers kept |
| ASCII unknown tokens split into letters and digits | Fewer collisions? | 0.79369/0.79783 against 0.79752/0.80083 | trained tokenizer kept |
| Prior from another sentence (same party, ranked evidence, previous sentence) | Recover prior? | 0.79752 → 0.79282; previous sentence → 0.79424 | disabled; retrieval for proposals only |
| Overlapping 460-character views | Cropping? | 0.79752 → 0.79802, one document | deployed crop kept |
| Line continuation for petitions | Pending requests? | 0.79752 → 0.74758 | separate spans |
| Investigation threshold 0.27; confiscation-context rule; organisation-role vote across aliases | Targeted fixes? | three false dev2 facts for one each; no strict change; dev2 worse | 0.40 and original roles kept |
| Restoring an arrest roster heading | Roster context? | 0.79752 → 0.80198, all from one document | not adopted until validated on independent bulletins |
| Ages and birth dates beside names in releases and judgments | Worth building? | none beside a full name among 311 labelled suspects; 1 of 52 on media pages | not built |
| Gender as a veto, an age through an anonymised form, visible ID digits | Worth building? | gender about 2.3 per 100 suspects; the other two 0 | not built |
| Company and position beside a named person | Worth building? | frequent in financial-crime reports, but the customer record has no employer field | not built |

**Fine-tuning figures.** QLoRA on 2,795 of the classifier's train rows, measured as Q8_0; which input version that number refers to is still to be verified ([to confirm](#to-confirm)). E4B alone close to the 12B (dev 179, v9 358, accept3 150), but unanimous precision falls on dev2 (0.962), v9 (0.970), accept (0.958), accept4 (0.990). The fine-tuned 12B (job55) alone 180, 108, 360, 88, 146, 244; unanimous right/decided 158/158, 100/104, 250/254, 70/73, 88/91, 193/194: more coverage on dev, but precision falls on dev2 (0.962), accept (0.959) and accept4 (0.995) and v9 is just below (250/254 against 251/255 of the baseline it was measured against). Trained on the classifier's labels, the language model fails on the same persons as the classifier; the readers' independence is what makes unanimity precise.

**WI-08 figures.** Adding 20,480 case questions to the 169,029 reviewed rows (only Investigation and Referral supervised on them; 164 with an active positive label) gave native event F1 0.7893 (start 0.7975), written-name 502/72/75 and 354/43/43 (F1 0.8723/0.8917) and KYC 570/103/73 and 395/47/57 (F1 0.8663/0.8837), against 508/64/69, 353/40/44, 574/95/69 and 394/47/58 for NER20/event43. Investigation FP fell 46 to 23 while FN rose 12 to 24. The matched control is pending (its run stopped on a gold error), so these are changes from the starting model, not a treatment effect.

## Working rules for an agent doing this work

- A rule reads only a fixed formal form; free-text wording belongs to the models ([why the rules are few](../feature/watchlist-and-adverse-information.md#why-the-rules-are-few)).
- A missing model answer stays missing end to end: no fallback label, never imputed.
- Data first: fix labels before training, and stop on a found error.
- Measure through the system's own entry points (`Aml.StageEval`, `e2e.sh`). Update this document's conclusions in the same change, without a run log.
- Do not push without the owner's word.
- Stop background jobs, watchers and Colab sessions when the work ends, and check that none is left.

## To confirm

- **The input behind 2,795.** The Gemma QLoRA fine-tune is recorded as trained on 2,795 of the classifier's train rows; aml47's own training file has 2,586 rows. Which input version 2,795 refers to is still to be verified.
- **The cause of the NER difference.** The primary NER score 0.912436 (2,777 / 279 / 254) and the greedy-decoding replay 0.91704 (2,791 / 265 / 240) on the same 161 fixed dev documents are different measurements; why they differ has not been fully checked.
