---
name: news-models
description: Use when changing, retraining or measuring the news models (NER/EV), the two ONNX models OnnxNewsModel reads (NewsModels:Directory, AML_NEWS_MODELS).
---

# News models

Read first: [news models](../../../docs/models/news-models.md) (what is learned, the gate, the retained pair, what was tried and left out) and, before a training run, [from a diagnosis to a model change](../../../docs/models/training.md#from-a-diagnosis-to-a-model-change). Scripts: [tools/news-model](../../../tools/news-model/README.md).

## Rules

- Data first: fix confirmed label errors before training; stop a run as soon as an input or label error is found.
- Train only on Colab, on a T4, by the skill `colab-job`: tell the user before and after; no approval is needed.
- A pair is judged by [the gate](../../../docs/models/news-models.md#the-gate) alone; the other scores are reported beside it.
- The held-back sets (test split, `data-synth/heldout.jsonl`, `data-court/heldout.jsonl`) only at the end, once everything is fixed.
- The data holds real names. Nothing in the repo, logs, reports or commit messages holds a name, quote, document text or credential; print counts and anonymous ids only. CJK literals in code are generic words or made-up names.
- Set `AML_DATA`, `AML_TRAIN`, `AML_COLAB_HOME` and `AML_EVAL` ([what each holds](../../../docs/models/training.md#data)) and check them against the inputs in the README before running.

## Steps

1. `python -I -X utf8 tools/news-model/selfcheck.py` must print `selfcheck OK`.
2. Rows: copy the fixed `split.json` of the round you continue into `<out>`, then `prep.py --round <r> --out <out> > <out>/stats.txt`. Compare `stats.txt` and the file hashes with that round; explain every difference (a label edit) before going on.
3. Job: `build_job.py ev|ner <name> --start <native model dir> --rows <round dir>` (ev: `--parent <job dir>` keeps the dev rows comparable; `--add`/`--repeat` for extra rows). It must end with `ok job<name>`; read its counts (label edits against the parent, rows loaded, over 512).
4. Run it by `colab-job`; the files to require from the trainer are in the README ("Train, export, measure").
5. Export the downloaded weights and assemble the new pair as in the README. From the repository root run `bash tools/news-model/e2e.sh <tag> <pair>` (prefix with `rtk proxy` where the host has rtk) for the written-name and strict scores. The gate itself is the Profile-person score: `Aml.NewsEval ... profile` and `score_role_event.py --profile` (README, "The evaluator").
6. Decide against the retained pair on the same measure and label revision; update `docs/models/news-models.md` with the conclusion, not a run log.
