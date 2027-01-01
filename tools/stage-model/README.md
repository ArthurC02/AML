# stage-model

The person-stage classifier pipeline: build the rows, train bert-base-chinese on Colab, export ONNX, score against the
rules and the LLM runs. Why and how it is judged: [stage models](../../docs/models/stage-models.md).

The data holds real names. It stays outside the repo; the scripts print counts only. Run Python isolated
(`python -I -X utf8 ...`).

## Scripts

| Script | Does | Reads | Writes |
|---|---|---|---|
| `prep_stage.py [--out DIR]` | one row per (document, suspect): name, evidence with the person's forms marked, reference stage; drops train docs whose text matches an eval doc (leak), then adds court sets asserted disjoint from train | `data-r12/`, label dirs, `measurements/report`, `measurements/court`, tokenizer | `DIR/data/<set>.jsonl`, `stats.txt`, `stats-court.txt` |
| `train_stage.py [--heldback]` | fine-tune, predictions per epoch on the development sets (`--sets`, default `dev,dev2,v9`); standalone (runs on Colab from a folder holding it and `data/`). The held-back v11 is never in `--sets`: `--heldback` evaluates it once after the last epoch, aggregate counts only, no file | `data/` | `out/pred-<set>-e<k>.jsonl` (development sets only), `--save DIR` weights |
| `export_onnx.py <saved> <out> [<data> <set>]` | export and check against PyTorch, ending in `ONNX_OK` | saved model | ONNX, tokenizer and labels under `<out>` |
| `gold.py verify [court] [out=<dir>]` | agreement of the reference port with `tools/Aml.StageEval`'s reference column (`ReferenceStage.Of`, the same derivation), every suspect and every row; the held-back v11 and accept5 are skipped. Run the current evaluator first (its header ends in the `judgment` column; rows from an older evaluator fail the header check on purpose, so re-run it); `out=` is its `out=` folder | development sets, `<out>/<set>.tsv` | stdout |
| `score.py <pred> <sg.tsv>` | classifier against the rules on the same persons | | stdout |
| `score_one.py <out dir> [--heldback]` | one-person LLM answers against the reference and earlier all-person runs, development sets only; `--heldback` adds the held-back v11 (and accept5), aggregate counts only, once the design is fixed | downloaded Colab output | stdout |
| `selfcheck.py` | asserts on `label_text` and `gold` with made-up inputs; no data, no GPU | | `selfcheck OK` |

`paths.py` holds every location (also imported by `tools/labels`) and [label_text.py](../label_text.py) holds the label-text helpers used by both the stage and news pipelines.

## Environment

| Variable | Default | Holds |
|---|---|---|
| `AML_DATA` | `<system temp>/aml-data` | `labels/`, `court/raw/` |
| `AML_TRAIN` | `<system temp>/aml-train` | `data-r12/`, `measurements/{report,court}/`, `models/bert-base-chinese`, `downloads/` |
| `AML_EVAL` | `<system temp>/aml-eval-r4` | `tools/Aml.NewsEval`'s working folder: its `sg-<set>-r17.tsv` rows (`stage stageout=`; `score.py`) |
| `AML_STAGE_EVAL_OUT` | `<system temp>/eval-sys/out` | `tools/Aml.StageEval`'s `out=` folder (`gold.py verify` without `out=`) |
| `AML_STAGE_WORK` | `AML_TRAIN/stage-clf` | output root when `--out` is not given |

Packages: `requirements.txt` (pinned; Colab keeps its own torch). `prep_stage.py` needs `transformers` for the
tokenizer in `AML_TRAIN/models/bert-base-chinese` (the data bundle holds its tokenizer files, not its weights: id and
revision in [tools/data](../data/README.md#base-model); the baseline classifier aml47's ONNX folder is in the bundle);
`gold.py`, `score*.py` and `selfcheck.py` need the standard library only.

## Rebuild the data

```bash
python -I -X utf8 tools/stage-model/selfcheck.py
python -I -X utf8 tools/stage-model/prep_stage.py --out <work>      # data/ (aml47 rows)
```

## Train and export on Colab

From the job folder, train on the train split, evaluate on the six development sets and export the final weights.

```bash
python3 -I train_stage.py --sets dev,dev2,v9,accept,accept3,accept4 --save hf
python3 -I export_onnx.py hf onnx data dev
```

Include the trainer, exporter, train and development rows in the [Colab job](../colab/README.md#1-make-a-job-folder).
Install the ONNX dependencies from `requirements.txt`, write `done.txt` only after `ONNX_OK`, and package with
`--extra onnx --alive train_stage.py`. Run on a T4 and measure the downloaded export with `Aml.StageEval onnx=<dir>`.
See aml47's inputs and export parity in [classifier evidence](../../docs/models/stage-models.md#decisions-in-force-and-their-evidence).
