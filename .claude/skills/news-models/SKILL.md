---
name: news-models
description: Use when changing, retraining or measuring the news models (NER/EV), the two ONNX models OnnxNewsModel reads (NewsModels:Directory, AML_NEWS_MODELS).
---

# News models

Pipeline: `tools/news-model/README.md`. What is learned, the gates and the current candidate:
`docs/plan/model-training.md#news-models`. Colab runner: `tools/colab/README.md`.

## Rules

- Data first: fix confirmed label errors before training; stop a run as soon as an input or label error is found.
- Tell the user before a training run starts and after it ends; it needs no approval (user, 2026-11-26, 2026-12-22; skill `colab-job`). No GPU here: train only on Colab, small models on T4.
- After every run, confirm yourself that `colab sessions` lists no `aml` session; stop any that remains and check again.
- The news gate is end-to-end Profile-person F1 on both development sets at 0.40, each strictly above 0.95
  for the same pair (`2TP > 19(FP+FN)`). The all-person strict score and historical recall are reported alongside.
  See the [scoring commands](../../../tools/news-model/README.md) and [news gate](../../../docs/plan/model-training.md#acceptance-has-three-gates).
- Held-back sets (test split, `data-synth/heldout.jsonl`, `data-court/heldout.jsonl`) only at the end, once fixed.
- Privacy: the data holds real names. Nothing in the repo, logs, reports or commit messages may hold names, quotes,
  document text, tokens or credentials; print counts and anonymous ids only. CJK literals in code are generic words or
  made-up names only.

## Locations

Set the paths for this host in the environment:

- `AML_DATA`: labelled material (`labels/` with the label round folders, `judgments/`, `press/`, `news/`).
- `AML_TRAIN`: training workspace (`data-r*/` rounds, `data-dev2/`, `data-synth/`, `models/bert-base-chinese/`,
  `downloads/`, `measurements/`, the Python venv).
- `AML_COLAB_HOME`: the folder mounted at `/home/colab` in the colab container (job folders, packages).
- `AML_EVAL`: the working folder of the .NET evaluator `tools/Aml.NewsEval` (which `e2e.sh` builds from the repo):
  its documents `dev.jsonl` / `train.jsonl` come from the data bundle.
- Arguments: `--out <dir>` (rows), `--rows <round dir>`, `--start <native model dir>`, `--parent <job dir>`, the
  download dir of `run_job.sh`, the pair folder of `e2e.sh`.

Check the configured directories against the inputs in the README.

## Steps

1. `python -I -X utf8 tools/news-model/selfcheck.py` (must print `selfcheck OK`).
2. Rows: copy the fixed `split.json` of the round you continue into `<out>`, then `prep.py --round <r> --out <out>
   > <out>/stats.txt`. Compare `stats.txt` and the file hashes with the round you continue; explain every difference
   (a label edit) before going on.
3. Job: `build_job.py ev|ner <name> --start ... --rows ...` (ev: `--parent` the previous job keeps dev rows
   comparable; `--add`/`--repeat` for extra rows). It must end with `ok job<name>`; read its counts (label edits vs
   parent, rows loaded, over 512).
4. Ask the user for the run. Then `colabjob.py package` + `check` (`ALL OK`), `run_job.sh <name> T4 <download dir>`,
   and confirm `colab sessions` shows no `aml` session.
5. Export the downloaded weights and assemble a new pair as in the README. From the repository root run
   `bash tools/news-model/e2e.sh <tag> <pair>` (prefix with `rtk proxy`).
6. Decide on the end-to-end counts against the retained pair (same measure, same dev revision); update
   `docs/plan/model-training.md#news-models` with conclusions, not a run log.
