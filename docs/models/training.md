# Model training: what every model shares

What a model may change, how a candidate is accepted, where the data and the runs are. The rules of one family are beside it: [stage models](stage-models.md), [news models](news-models.md). Scripts and their arguments are in the READMEs under `tools/`, the steps in the skills under `.claude/skills/`.

## What a model may change

- Both families are optional at run time and only read. A fixed rule weighs what they read; no model result is the identity decision ([why](../decisions/identity.md)).
- **Stage models** give two of the three readings of a person's legal stage ([stage readers](../feature/public-text-reading/stage-readers.md)). **News models** feed the news digest and the persons read on a received page ([news model reading](../feature/public-text-reading/news-model-reading.md)); identity, source condition and disposition do not consume the digest.
- For a pair that is no MATCH, the stage and the digest change only review priority and the explanation. A gain is worth pursuing only where it changes what a reviewer acts on (whether the person is involved, the outcome steps, the steps of the case), or where it gives a fixed rule a fact with a counterpart on the customer record.
- Agency releases and judgments mask most names, and an age or a birth date almost never stands beside a full name: a model that reads identifiers there finds nothing to compare.
- The repository ships no model file and sets no `NewsModels:Directory`; CI configures no model.

## How a candidate is accepted

- **Stage:** by the precision and coverage of the unanimous vote, never by one reader's own score ([rule](stage-models.md#what-is-judged)).
- **News:** by the Profile-person F1 of one pair, strictly above 0.95 on dev and on dev2, each on its own ([gate](news-models.md#the-gate)).
- **Held-back sets give aggregate counts only and never choose a model.** Their texts, answers and per-person rows are never opened or written. Stage: v11 and accept5, once, after the change is accepted on the six development sets. News: the test split, `data-synth/heldout.jsonl` and `data-court/heldout.jsonl`, once, after every development gate passes and models, thresholds and reader rules are frozen.
- Compare candidates on the same revision of the labels: a corrected label moves the score as much as a better reader does.
- No real labelled Case exists, so every claim about a Case rests on synthetic sets ([measurements](../development/measurements.md)).

### Model-enabled tests before adoption

These tests skip where their variables are unset, so CI never runs them. Run them before every adoption on the machine that holds the artifacts, and check that the model-backed cases ran.

| Variables | Tests switched on |
|---|---|
| `AML_NEWS_MODELS=<dir with ner/ and ev/>` | `NewsModelCaseTests`, `SyntheticDocumentCaseTests`, `SyntheticDocumentTests` |
| the same with `AML_EVENT_EVIDENCE=<paired-evidence dir>` | `OnnxEventEvidenceParityTests` and the paired-evidence case of `NewsModelCaseTests`; `AML_EVENT_EVIDENCE_PARITY=<exported answers>` also compares each evidence model with its exported answers |
| `AML_STAGE_MODEL=<classifier onnx dir>` | `StageReaderCaseTests`; with `AML_STAGE_PARITY_ROWS` and `AML_STAGE_PARITY_PRED`, `OnnxStageClassifierParityTests` |
| `AML_EMBEDDING_DIRECTORY` (or `StageModels__EmbeddingDirectory`) with `AML_SECOND_LOOK_EMBED_PARITY=<rows>` | `SecondLookParityTests`, tokens and floats; its live part needs `AML_SECOND_LOOK_PARITY_ROWS`, `StageModels__LlmUrl` and `StageModels__LlmModel` |

- The baseline: `AML_STAGE_MODEL` is `AML_TRAIN/downloads/aml47/onnx`, `AML_NEWS_MODELS` is `AML_TRAIN/measurements/aml43-pair`, the parity rows are `AML_TRAIN/stage-clf/data/dev.jsonl` and the predictions `AML_TRAIN/downloads/aml47/out/pred-dev-e4.jsonl`.
- A classifier candidate brings its own development rows and the predictions of its exported checkpoint, in the same order.
- Run the baseline with the evidence variables unset; the paired evidence needs its own tagger, so test it in a separate shell ([paired evidence](news-models.md#paired-evidence)).
- Where `rtk` is installed, `rtk proxy dotnet test` shows the real result.

## Data

Labels, texts, measured sets, rows, cached answers and models are outside the repository, found through environment variables:

| Variable | Points to |
|---|---|
| `AML_DATA` | labelled material: `labels/` (rounds), source texts `judgments/`, `press/`, `news/`, court releases `court/raw/` |
| `AML_TRAIN` | training workspace: rows `data-r*/`, `data-dev2/`, `data-synth/`, `data-court/`, measured sets `measurements/{report,court}/`, `models/bert-base-chinese/`, Colab `downloads/`, the Python venv |
| `AML_STAGE_WORK` | classifier rows, `data/` below it (default `AML_TRAIN/stage-clf`) |
| `AML_COLAB_HOME` | Colab job folders and packages, mounted at `/home/colab` in the `colab` container |
| `AML_EVAL` | working folder of `tools/Aml.NewsEval`: its documents in, its rows out |
| `AML_STAGE_EVAL_OUT` | the `out=` folder of `tools/Aml.StageEval`, read by `gold.py verify` |
| `AML_PY` | the Python interpreter `tools/news-model/e2e.sh` runs (default: the venv under `AML_TRAIN`) |
| `AML_STAGE_MODEL`, `AML_NEWS_MODELS` | model folders for the tests above; the first is also the stage evaluator's default classifier |

- **An unset variable is not always an error.** The Python tools (`tools/aml_paths.py`) and `Aml.StageEval` fall back to the system's temporary folder; `Aml.NewsEval` and `tools/llm-stage/ProfileNames.cs` stop. Check that the folders a tool uses hold what you expect before believing its counts.
- **The data bundle** (`tools/data`, skill `data-bundle`) carries the labels, texts, sets, rows, recorded language-model answers, the news evaluator's inputs, the classifier aml47 and the retained news pair. The news evaluator's `dev.jsonl` cannot be rebuilt: a lost bundle loses the news gate's measure.
- **Not in the bundle:** the weights of `bert-base-chinese` (id, revision and hash in [tools/data](../../tools/data/README.md)), a Google sign-in inside the `colab` container, and Ollama with `gemma4:12b-it-q4_K_M`.
- **Sensitive personal data:** real names of people in criminal proceedings; a model trained on it is as sensitive. Every output, log, commit and report holds counts and hashes only. The pseudonymised copy is still personal data. The map from real name to pseudonym exists only inside the encrypted original; no one opens or prints it.

### Labels

- Labels go through annotate, independent verify, sweep, each by a different annotator, and are fixed before anything is trained on them.
- Stage labels follow [`stage-brief.md`](../../tools/labels/stage-brief.md) (skill `label-data`); news-event labels follow `AML_DATA/labels/tools/guideline.md`, with its `check.py`.
- **The two briefs ask different questions.** The news guideline (its rule 45) labels a step only when stated: an implied step is not labelled, another case's step is at most a `prior`, and a group's step goes only to the members the sentence or its context ties to it. The court brief asks for the highest stage the text states, another case's included.
- Running a site's boilerplate filter again changes stored texts and breaks the offsets of their labels. Back up first.
- Train, dev and test share no document. New sources go to train only, without duplicates of or material related to a measured set.

## Where it runs

- **Colab**, through `tools/colab` (skill `colab-job`): the small models (classifier, NER, event) on a T4, Gemma 4 on an L4.
- A job is built by `build_job.py` of `tools/news-model` or `tools/llm-stage`, or by the steps of [tools/stage-model](../../tools/stage-model/README.md). It stages only permitted inputs and no test-split input, and pins its environment in `run.sh`. Derive a job from an old one by deliberate, diffed edits. An interrupted job never passes as a completed result.
- **A local language model:** the product posts `chat/completions` below `StageModels:LlmUrl`; for Ollama that is `http://<host>:11434/v1`, with `OLLAMA_CONTEXT_LENGTH=24576` and `StageModels:LlmReasoningEffort=none`. `tools/llm-stage/infer.py` speaks Ollama's `/api/chat` instead, and the stage figures were taken through it: parity of the two endpoints is not shown.

## Licences

The rule is in [platform and licences](../decisions/platform-and-licences.md). For a model it means:

- The review covers the code, the weights and the corpora they were trained on. GPL weights and corpora for research only are out: CKIP and `mmBERT-base` are rejected.
- A training corpus that is not published does not rule a model out, so Gemma 4 (Apache-2.0 weights) may be used.
- Commercial media may be measured, but is not trained on without the bank's licence.
- Qwen is a reader for tests only and never a model of the running system (user ruling).

## A candidate is a complete inference contract

Weights, feature configuration, label maps, tokenizer behaviour, learned heads, runtime behaviour and the label revision it was measured on belong together; a file name does not identify the predictions.

| Boundary | Invariant |
|---|---|
| Preparation to training | Keep row identities, labels, order and split. Use every original row, negatives and rows without auxiliary supervision included |
| Features to inference | Normalization, crop, markers and document-derived observations agree in Python and .NET: compare actual token IDs. A changed input needs a checkpoint trained on it |
| Training to evaluation | Dropout only for optimizer batches, no dev augmentation; check finite gradients and that parameters move |
| Auxiliary supervision to the main task | An unknown trigger owner gives no auxiliary target; it neither turns a positive into a negative nor removes its row (`unknown_heads` withholds only the unresolved heads from the loss) |
| Checkpoint to report | Record the selected epoch, the epoch-zero baseline and the final weights apart. Selecting epoch zero is no trained improvement |
| Native to ONNX to .NET | Compare short and long inputs, padding, boundary cases and tokenizer IDs through the whole runtime path |
| Model to cache | Bind a cache to model, configuration and features; in a mode that depends on the document, also to the document |

## From a diagnosis to a model change

Start from the source text and its label, then trace the exact runtime question and the tokens kept. A low score or a stagnant row of runs justifies no further epoch, learning rate or loss trial: a correction needs a failure mechanism checked in the source, and a test that tells repaired behaviour from merely changed confidence.

| Question | Consequence |
|---|---|
| Is the label right for this person, event, certainty and case? | Correct confirmed label errors before training; a structural checker cannot certify meaning |
| Does the reader ask the necessary question? | A missing question or entity needs preparation, runtime or NER work; no change of the event loss creates it |
| Does the model receive what distinguishes the cases (crop, markers, context)? | Repair a demonstrated loss of information; keep offsets and labels aligned |
| Does the context belong to the person and case asked about? | A found event word and a global suspect role are not enough; verify the relation |
| Does the model fit train and fail on dev? | Look at generalization and coverage before more epochs or a loss weight |
| Does a new component change served predictions? | Show that it is implemented correctly apart from showing that it helps |

1. **Validate the correction** by the label procedure above; every label file passes `check.py`.
2. **Freeze the comparison:** starting weights, train and dev inputs, label maps, split and code hashes, settings, the failure cases meant, and an adoption rule with numbers. Reproduce the parent's dev counts first. Appended rows change the seeded shuffle, so a matched control (same base rows and number of updates, two seeds) isolates what they do.
3. **Exercise the real path:** a tiny training run, save and reload, row retention, export and runtime parity, then a GPU preflight. Synthetic learning validates the machinery, not the task.
4. **Keep the artifacts:** dev probabilities per epoch in the order of the labels, selected and last checkpoints, logs, sources, manifests.
5. **Decide on measured behaviour:** recovered and lost right answers, removed and added wrong ones, on identical labels, with a paired bootstrap by document or case family and with any one family left out; then the .NET reader with a fresh cache.
