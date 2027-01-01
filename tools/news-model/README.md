# Train and export news readers
Prepare, train, export and measure the NER and event models used by `OnnxNewsModel` (`NewsModels:Directory`, or `AML_NEWS_MODELS` in tests). See the [models and acceptance gates](../../docs/models/news-models.md).
Use [Aml.NewsEval](../Aml.NewsEval/README.md) to evaluate a pair and [product reading](products.md) to measure financial product mentions.

Run `prep.py` from the repository layout so it can import the [shared label text helpers](../label_text.py). The packaged Colab trainers consume the resulting rows.

The data holds real names. It stays outside the repo; the scripts print counts and hashes only. Run Python isolated
(`python -I -X utf8 ...`).

## Scripts

| Script | Does | Reads | Writes |
|---|---|---|---|
| `prep.py [--round r12\|r11] [--out DIR] [--train-only]` | labels to rows, mirroring `EventQuestions.Asked`; the split is fixed (`DIR/split.json` must exist) | label dirs of the round, source texts | `DIR/{ner,ev}-{train,dev,test}.jsonl`, `split.json`; stdout = `stats.txt` |
| `build_job.py ev\|ner <name> ...` | a job folder for `tools/colab`, checked (label set, parent rows, every row through the job's reader) | a round dir, start model, `--parent` job, `--add` rows | `AML_COLAB_HOME/job<name>/` |
| `event_balance.py <job>` | counts row and document support and computes pairwise correlations | prepared event job | aggregate JSON on stdout |
| `train_ev_reviewed.py` (+ `train_ev.py`, `event_pooling.py`, `gpu_smoke_reviewed.py`) | EV: continue a CLS checkpoint, asked name masked in half the rows; per-epoch dev arrays, last epoch kept | job `data/`, `models/` | job `models/ev/` |
| `train_ner_document.py` (+ `train_ner.py`, `ner_document.py`, `ner_optimization.py`) | NER: document-role head on a frozen encoder (`train_ner.py` trains the encoder itself) | job `data/`, `models/` | job `models/ner/` |
| `export_one.py <model dir> <out> [aml_input]` | ONNX opset 17 (+ `document-roles.onnx` for NER), config, vocab; checks ORT against torch | native checkpoint | `<out>/` |
| `measure_dev.py ner\|ev <model dir> <out> [--split test --dev-metrics F]` | primary NER / event gate on native weights; test only behind a passing dev record | `data/`, `models/bert-base-chinese` of the cwd | `<out>/<model>-<split>-metrics.json` |
| `score_rows.py <model dir> <rows.jsonl> [thr]` | row-level F1 of an event model on a rows file (made-up or held-out rows) | | stdout |
| `e2e.sh <tag> [pair]` | the strict and working end-to-end measures on both dev sets at 0.40 (builds and runs `tools/Aml.NewsEval`) | documents in `AML_EVAL`, the pair | dumps in `AML_EVAL`, stdout |
| `gold_merge.py dev\|dev2 <dump> [thr] [fixdir]` | scores an evaluator dump against every labelled event (strict, fragment, written-name measure) | labels, split | stdout |
| `score_role_event.py dev\|dev2 <dump.pv> [--profile <dump.tsv>]` | Profile-person gate, strict person/role/event F1 and historical recall at 0.40; omit `--profile` for the strict score alone | evaluator dumps and gold | stdout |
| `selfcheck.py` | asserts on `prep`, `build_job`, `paths` helpers with made-up inputs; no data, no GPU | | `selfcheck OK` |

`build_job.py ev --include-case-only` appends unnamed case-only train rows with loss on case-step heads. For partial supervision, list unresolved, active, nonpositive heads in the train row's `unknown_heads`; the builder validates the mask and the reviewed trainer excludes those cells from loss.

Job templates in `jobs/{ev,ner}/` supply `run.sh` and `job.json` with the training settings and file hashes. Run trainers and scorers from the job folder or `AML_TRAIN` so they find `data/` and `models/bert-base-chinese`. Native evaluation also needs `data/split.json` and rejects experimental predicate, caption and document-context modes.

## Environment

| Variable | Holds |
|---|---|
| `AML_DATA` | `labels/` with the folders selected by `paths.ROUND_LABELS` |
| `AML_TRAIN` | `data-r11/`, `data-r12/`, `data-dev2/`, `data-synth/`, `models/bert-base-chinese/`, `downloads/`, `measurements/`, `.venv/` |
| `AML_COLAB_HOME` | job folders and packages (mounted at `/home/colab` in the colab container) |
| `AML_EVAL` | the working folder of `tools/Aml.NewsEval`, outside the repo: its documents (`dev.jsonl`, `train.jsonl`, `evids-dev.jsonl`) and the dumps it writes |
| `AML_PY` | interpreter used by `e2e.sh` (default `AML_TRAIN/.venv/Scripts/python.exe`) |

Packages: `requirements.txt` (pinned), installed in the venv `AML_PY` points to. Jobs run through
[tools/colab](../colab/README.md) (its prerequisites: the `colab` container signed in with your own account), on a T4.
`e2e.sh` needs `bash`, the .NET SDK of `global.json` and the evaluator's documents in `AML_EVAL`. The evaluator itself
is `tools/Aml.NewsEval` (built by CI with the solution); `e2e.sh` builds it from this checkout.

## Rebuild what the retained pair was trained on

The retained pair is NER20 / event43 (`AML_TRAIN/measurements/aml43-pair`).

```bash
python -I -X utf8 tools/news-model/selfcheck.py
mkdir -p $OUT && cp $AML_TRAIN/data-r11/split.json $OUT/          # the split is fixed
python -I -X utf8 tools/news-model/prep.py --round r11 --out $OUT > $OUT/stats.txt   # event43's round (r12: + v12)
python -I -X utf8 tools/news-model/build_job.py ev 43 --start $AML_TRAIN/downloads/aml37/models/ev --rows $AML_TRAIN/data-r11 \
  --dev-rows-sha256 1d720141f848dc7adce13cc2e227f47b0da1f9d2dcd53f23ab4cf50b6679ec0d \
  --parent $AML_COLAB_HOME/job37 --add $AML_TRAIN/data-synth/train-{a,b,c}.jsonl --repeat 4      # job43: 1 epoch, lr 1e-5
python -I -X utf8 tools/news-model/build_job.py ner 20 --start <NER19 encoder> --rows <round dir> --parent-counts 2738 395 293
```

Event jobs verify the packaged dev rows against the [reference revision](../../docs/models/news-models.md), including rows copied from a parent. For a deliberate revision, pass its full digest with `--dev-rows-sha256`. The manifest records the digest in `sha256["data/ev-dev.jsonl"]` and marks a non-reference build with `dev_rows_differ_from_reference`. The job43 recipe pins its historical dev rows.

job43's `data/ev-train.jsonl` must hash `8b886560...` and its dev rows `1d720141...` (job37's, byte for byte). A label
edit after a round was built changes a rebuild; compare `stats.txt` and the hashes before training on it. NER20's rows
are the fixed snapshot (`AML_TRAIN/snapshots/before-review24-corrections-20261114/data`), which today's labels do not
rebuild. New train-only documents: append their ids to the train list of `split.json` (as for v12), add the
label folder to `paths.ROUND_LABELS` under a new round name.

## Train, export, measure

For each Colab run, follow [colab-job](../../.claude/skills/colab-job/SKILL.md).

```bash
python -I tools/colab/colabjob.py package $AML_COLAB_HOME/job<name> <name>
python -I tools/colab/colabjob.py check <name>                          # ALL OK
```

Set `name` to the packaged job name and `model` to `ev` or `ner`. Require the outputs of that trainer before releasing its VM:

```bash
required=(out/job.json "out/logs-$model.txt" "out/$model/config.json" "out/$model/model.safetensors" "out/$model/tokenizer.json")
case "$model" in
  ev)
    epochs=$(python -I -c 'import json,sys; print(json.load(open(sys.argv[1]))["epochs"])' "$AML_COLAB_HOME/job$name/job.json") || exit 1
    required+=(out/gpu-smoke.log)
    for ((i=0; i<=epochs; i++)); do
      prefix=$(printf 'out/ev/diagnostics/epoch-%02d' "$i")
      required+=("$prefix.npz" "$prefix.json")
    done ;;
  ner) required+=(out/ner/document-roles.safetensors) ;;
  *) echo "model must be ev or ner" >&2; exit 1 ;;
esac
bash tools/colab/run_job.sh "$name" T4 "$AML_TRAIN/downloads/aml$name" "${required[@]/#/--require-file=}"
```

After a successful download, confirm that `colab sessions` no longer lists this job’s `aml$name`.

The download holds `out/ev` (last-epoch weights, `diagnostics/epoch-NN.npz` per-epoch dev probabilities) or `out/ner`,
with `logs-*.txt` and `job.json`. From the repository root, set `pair` to the new pair directory and `download` to the downloaded job directory:

```bash
exporter="$PWD/tools/news-model/export_one.py"
(cd "$AML_TRAIN" && python -I -X utf8 "$exporter" "$download/out/ev" "$pair/ev")
cp -r "$AML_TRAIN/measurements/aml43-pair/ner" "$pair/ner"     # or export a new NER the same way
bash tools/news-model/e2e.sh "$tag" "$pair"
```

`e2e.sh` prints strict person/role/event, fragment and written-name scores for both splits. Native NER scores original witness labels for both seven- and eight-role models under the [acceptance gates](../../docs/models/news-models.md#the-gate).
Before measuring a checkpoint, run `python -I -X utf8 tools/news-model/measure_dev.py --self-test`
from the repository root in the training environment. This checks the F1 boundary and BIO decoding without loading weights.
For event rows, run `measure_dev.py ev <model> <out>` in a folder holding the job's `data/` and `split.json`.
Use `score_rows.py` on the reserved synthetic and court rows only at final validation.
The test split only through `measure_dev.py <ner|ev> <directory> <output> --split test --dev-metrics <passing-dev-record>` after all three dev gates pass.

## Guards

Older appliers, experiment launchers in `AML_TRAIN` and generic preparation can rebuild held-out files or read the
test split on their own: inspect their side effects and pinned inputs before running one. The retained pair is
NER20 / event43; its frozen inputs (paths relative to `AML_TRAIN`) hash:

| Input | SHA-256 |
|---|---|
| `data-r8/ev-train.jsonl` | `ae2af2841d3e737afdf6144cd4bb2bb4a94b692ee22ccb8a1469fca51f93175f` |
| `data-r8/ev-dev.jsonl` | `909ba30ba48996a39c4559ec43da19dd2f29fcc3f306fc4c7d37ebf98c6664b4` |
| `data-r8/split.json` | `ca5d73ccda03f0b18149aeee76c62f04581fbefcbaeb8a2250b0348d522230a9` |
| job43 `data/ev-train.jsonl` (176,097 rows) | `8b88656042d194a305a4fa2f33356ddf7be9830ddb16b6f0e9ab843d988bff94` |
| `data-synth/heldout.jsonl` | `735067244d73e7b1b30dc968ec144acaa752aa81bd8cf79488a607eb6d53ccc8` |
| `data-court/heldout.jsonl` | `9a578359ec7caeb119b2b3f37fc96f43ee4d90d4f1a8bb05615be52d044de44e` |
| `downloads/aml37/models/ev/model.safetensors` (job43's start) | `1b5fb6d8a094c011edb6992e3ce369d53831bf75204b12927963dc5b4c9dee44` |
| `downloads/aml43/models/ev/model.safetensors` | `d14c8be982e1e48877de5ede558cd1010d9b93fbe7c972953d2fbec5d3584304` |
| `measurements/aml43-pair/ev/model.onnx` | `2a21be0c03a3db7a4b7e0cb9953299b369817a1630d997bad2bcd4697c5bd422` |
| `measurements/aml43-pair/ner/model.onnx` | `5fe102bb56cb0a5025c334888f178c0f5ab0940dff7134088affb491d90d9df1` |

The runtime side of the contract is guarded by `tests/Aml.Tests/Integration/PublicTextReading/NewsModelTokensTests.cs` (tokens,
offsets), `tests/Aml.Tests/Unit/PublicTextReading/DocumentRolesTests.cs` (role adjustment) and
`tests/Aml.Tests/Integration/PublicTextReading/EventEvidenceFilesTests.cs` (a checkpoint that reads more than the sentence is refused).

## External inputs
Keep the bundled `dev.jsonl` because its writer is unknown. The external `prep_dev2.py` builds `data-dev2`. Do not reconstruct either development split from current labels.
