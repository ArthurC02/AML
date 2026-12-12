# news-model

Prepare, train, export and measure the NER and event models used by `OnnxNewsModel` (`NewsModels:Directory`, or `AML_NEWS_MODELS` in tests). See the [models and acceptance gates](../../docs/plan/model-training.md#news-models).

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
| `train_ner_document.py` (+ `train_ner.py`, `ner_document.py`) | NER: document-role head on a frozen encoder (`train_ner.py` trains the encoder itself) | job `data/`, `models/` | job `models/ner/` |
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
| `AML_DATA` | `labels/` (v6 ... v12, `review-current/fix`, v10 = second dev set), `judgments/`, `press/`, `news/` |
| `AML_TRAIN` | `data-r11/`, `data-r12/`, `data-dev2/`, `data-synth/`, `models/bert-base-chinese/`, `downloads/`, `measurements/`, `.venv/` |
| `AML_COLAB_HOME` | job folders and packages (mounted at `/home/colab` in the colab container) |
| `AML_EVAL` | the working folder of `tools/Aml.NewsEval`, outside the repo: its documents (`dev.jsonl`, `train.jsonl`, `evids-dev.jsonl`) and the dumps it writes |
| `AML_PY` | interpreter used by `e2e.sh` (default `AML_TRAIN/.venv/Scripts/python.exe`) |

Packages: `requirements.txt` (pinned), installed in the venv `AML_PY` points to. Jobs run through
[tools/colab](../colab/README.md) (its prerequisites: the `colab` container signed in with your own account), on a T4.
`e2e.sh` needs `bash`, the .NET SDK of `global.json` and the evaluator's documents in `AML_EVAL`. The evaluator itself
is `tools/Aml.NewsEval` (built by CI with the solution); `e2e.sh` builds it from this checkout.

## The evaluator, tools/Aml.NewsEval

`dotnet tools/Aml.NewsEval/bin/Release/net10.0/Aml.NewsEval.dll <pair dir> <split> <mode> [key=value ...]` runs the
repository's `OnnxNewsModel` and `NewsModelReading` over annotated documents and prints counts and rates only. Its working
folder is `out=<dir>`, else `AML_EVAL`, outside the repo; it refuses to start without one. The split (`dev`, `train` = the
second dev set, default `test`) selects `<split>.jsonl` in that folder unless `docs=<file>` is given; every relative
path argument (`dump=`, `stageout=`, `rowdump=`, `fpout=`, `fnout=`) and `net-ids.json` are written there, so pass the
pair and caches as absolute paths. Run `--help` for the console syntax. Modes include `e2e` (what `e2e.sh` runs), `profile` (each labelled suspect in turn as the
Profile person), `stage` (the rules' legal stage against the annotated one; `stageout=sg-<set>-r17.tsv` writes the rows
`tools/stage-model/score.py` reads), `idents`, `stated`, `frag`, `tagcache`, `ids`, `evids`, `rowdump=`, `bench`, `read`.
The `stage` diagnostic calls every ruling rule to count disagreements. Keep its
trace in the same order as `RulingReading`, which stops at the first answer.
In `e2e` mode, `identities=<file>` writes entity roles, hashed name forms, scoring IDs and event offsets and probabilities as JSONL.
To score a frozen annotation revision, add `profile-members min=0.4 dump=profile.tsv` to the evaluator's `profile`
mode and pass that TSV with `--profile` to `score_role_event.py` alongside the same pair's strict `.pv` dump.
Set `AML_DATA` to the frozen label root. The Profile-person gate uses the evaluator's recorded group of party IDs
and the selected revision's labels. The strict score uses the union of typed links in both case scopes and a
separate prior marker per party. Historical recall separately counts recovered prior-only typed keys and prior
markers, without inferring a case scope for the reader's typed prediction.
An event marked `"undetermined": true` carries uncertain ownership for its party. In each scoring view a key
supported solely by such an event contributes nothing whether emitted or absent. Definite evidence for the
same key takes precedence, including after Profile aliases or KYC case facts are grouped.
The evaluator compares Core names, identifier values and quotes in the product’s length-preserving reading fold.
Annotation IDs and exact gold event ownership stay as supplied. Cached tag spans are selected by document ID;
legacy event entries are matched by folded mention and sentence. The fragment scorer folds archived text before
looking up a predicted name hash. Quote offsets still index the source’s UTF-16 text. To check cached lookup,
quote locations, descriptor scoring and KYC roles on invented documents, run
`python -I -X utf8 tools/Aml.NewsEval/selfcheck.py <Release Aml.NewsEval.dll> <aml43-pair>`.

Use `kyc=dev` or `kyc=dev2` with `labels=<dir>` and `min=<threshold>` for the separate KYC measure. Without a mode it reports the tagger and the events per row. `cached` reads tagger spans and event answers through
`cache=<dir>` (`tags-<split>.jsonl`, `evcache-<split>.tsv`; new answers are appended).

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

Event jobs verify the packaged dev rows against the [reference revision](../../docs/plan/model-training.md#news-models), including rows copied from a parent. For a deliberate revision, pass its full digest with `--dev-rows-sha256`. The manifest records the digest in `sha256["data/ev-dev.jsonl"]` and marks a non-reference build with `dev_rows_differ_from_reference`. The job43 recipe pins its historical dev rows.

job43's `data/ev-train.jsonl` must hash `8b886560...` and its dev rows `1d720141...` (job37's, byte for byte). A label
edit after a round was built changes a rebuild; compare `stats.txt` and the hashes before training on it. NER20's rows
are the 2026-11-14 round (`AML_TRAIN/snapshots/before-review24-corrections-20261114/data`), which today's labels do not
rebuild. New train-only documents: append their ids to the train list of `split.json` (as for v12), add the
label folder to `paths.ROUND_LABELS` under a new round name.

## Train, export, measure

Training needs the user's yes per run. Small models on **T4**.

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

`e2e.sh` prints strict person/role/event, fragment and written-name scores for both splits. Native NER scores original witness labels for both seven- and eight-role models under the [acceptance gates](../../docs/plan/model-training.md#acceptance-has-three-gates).
For event rows, run `measure_dev.py ev <model> <out>` in a folder holding the job's `data/` and `split.json`.
Use `score_rows.py` on the reserved synthetic and court rows only at final validation.
The test split only through `measure_dev.py --split test --dev-metrics` after all three dev gates pass.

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
offsets, role adjustment) and `tests/Aml.Tests/Unit/PublicTextReading/NewsModelReadingTests.cs` (context, anchor and caption
behaviour, the same document forwarded). `INewsModel.Events` always takes the source text with the pairs: it
is an inference input for models that use document context, not a decision input, and pair-only models ignore it.

## What is not here

- The evaluator's documents (`dev.jsonl`, `train.jsonl` = the second dev set, `evids-dev.jsonl` in `AML_EVAL`). Which
  script wrote `dev.jsonl` is not recorded, so that file cannot be rebuilt from here; it travels in the data bundle
  (`tools/data`, root `aml-eval`, with the `sg-<set>-r17.tsv` rows; personal data, never git), as does the retained
  pair `aml43-pair` (`ner/`, `ev/`) without its caches `cache/` and `cache-dev2/`, which `Aml.NewsEval ... tagcache`
  rebuilds ([tools/data](../data/README.md#restore-on-another-host)).
- The evaluator folder's other wrappers and scripts (`bothc.sh`, `bothp.sh`, `stage5.sh` for older pairs, one-off
  `check_*`/`audit_*`/`review_*` analyses): no repository tool calls them; `e2e.sh` replaces `both.sh`, and the modes
  above cover the others.
- `data-dev2/` is built by `AML_TRAIN/prep_dev2.py` with older asking rules; only its `split.json` is read here.
- Download receipts (`verify_completed_run.py`), the old launcher `launch_next.py` (it starts Colab itself),
  `calibrate_e2e.py` (tied to an older metrics layout) and the one-off `analyze_`/`apply_`/`audit_` scripts stay in
  `AML_TRAIN`.

### Financial product corpus

On Windows, collect public press releases and enforcement notices from FSC and its three
bureaus with `python -I -X utf8 tools/news-model/fsc_download.py --out <new AML_DATA/product-fsc/round-NN directory>`.
The tool checks robots.txt, sends one request at a time, accepts detail links from the
designated sections, and keeps only article text with a date. Each row in `documents.jsonl`
has an attribution row in `attribution.jsonl`. Keep both files under AML_DATA.

Run `python -I -X utf8 tools/news-model/product_counts.py --rows <documents.jsonl>`
for aggregate candidate counts. The glossary pass checks quoted names, explicit code
patterns and common token names. Add `--cache <evaluator-documents.jsonl> <tags.jsonl>`
only for the matching prediction cache. An uncached span counts as unavailable.

For a deeper fund-and-debt pass, pass `--start-page 3 --focus-fund-debt` and `--prior`
pointing to the earlier documents. The collector starts with the Securities and Futures
Bureau and Banking Bureau, and stops each list after its first page with no new FUND
or DEBT candidate documents. Set the remaining article-page budget with `--limit`.

### Product register lookup

Run from the repository root on Windows with Python and curl.exe. Both directory arguments
belong outside the checkout. Use a new snapshot directory for each collection.

```text
python -I -B -X utf8 tools/news-model/product_registers.py selfcheck
python -I -B -X utf8 tools/news-model/product_registers.py download <snapshot>
python -I -B -X utf8 tools/news-model/product_registers.py measure <snapshot> <product-labels/round-02>
```

Each data.gov.tw dataset supplies its own CSV link and must report licence 1.
The downloader makes one attempt per file (32 MiB, 45 seconds), follows one redirect
for Land Bank short links and stores only distinct product aliases with attribution in
each JSON. After an interruption use `download <snapshot> --resume` for missing files.
Keep the attribution with the aliases under the [open government licence](https://data.gov.tw/license).

The reader folds full-width letters and digits and single-character compatibility ideographs
as in TextFolding.ForReading, ignores ASCII case and collapses whitespace while retaining
source offsets. Names and codes need two non-space characters. ISINs need a valid check
digit. Match complete aliases at ASCII word edges, allowing adjacent Chinese text.
Longest spans win overlaps, then the leftmost. Each tied kind counts once per span.

Measure exact PRODUCT offsets and kind on complete-agreement train and dev rows only.
Linked identifiers alone do not earn credit. A false match counts once per span and kind,
then once per contributing register and role in the length breakdown. Length excludes spaces.
An uncovered kind has no loaded source. For covered kinds, a below-minimum mention or
proper substring of a same-kind name is a short-form proxy. An exact entry lost to a
boundary or overlap counts as other. Remaining misses count as absent from that kind.

### Product reading with Gemma

Use external directories for all inputs and results. The [Colab runner](../colab/README.md)
needs its signed-in container and AML_COLAB_HOME. Package an eligible round once under
a fresh job name. The job contains the fixed [label brief](../labels/product_labels.py),
an empty-answer example, text, split and hashed keys. Labels stay on the host.

```text
python -I -B -X utf8 tools/news-model/product_score.py --selfcheck
python -I -B -X utf8 tools/news-model/product_ollama.py <round> <job>
python -I tools/colab/colabjob.py package <job> <name> --alive infer.py
python -I tools/colab/colabjob.py check <name>
bash tools/colab/run_job.sh <name> L4 <download> --require-file=out/config.json
python -I -B -X utf8 tools/news-model/product_score.py <round> <download>/out
```

The same prompt runs train first, then dev, only on complete agreements. Each text gets
one request to the VM's Ollama, up to three attempts for transport errors or empty
answers. A saved missing answer stays in the denominator. A missing result file means
an incomplete download. Reproduce scores from the download without repeating inference.
For round 03 append `--long-context` to the product_ollama.py command. This raises the
context from 24,576 to 65,536 tokens. The prompt and 4,096-token output cap stay fixed.

Exact matches consume both items first. Then pair remaining items one to one by identical
offsets with differing kinds, then by intersecting offsets. Both directed endpoints must
qualify for a link. Exact links also require the link kind and endpoint labels and kinds.
Each tier maximizes pair count. Matched items count under the agreed kind. Unpaired
predictions count as false under the predicted kind. Identifier spans and their links
are separate. A malformed answer counts once per document, with separate counts for
non-JSON, bad spans (including unaligned quotes) and bad links. Only valid items score.
One document is sent per call. Either a single JSON object or a one-element array with
that object is valid. Both require the exact document key and both lists. The scorer
reports single-object responses separately.
An empty document has no agreed product. Its rate counts false mentions per 100 documents.
Omitted counters are zero. Timing includes model load and retries. The per-kind document,
error and timing columns use documents with that agreed kind. A document may enter
several such groups.

For the first Statementdog collection on Windows, run
`python -I -B -X utf8 tools/news-model/statementdog.py <new folder> --limit <remaining pages>`.
The collector reads the declared sitemap, requests public blog archives by descending
archive number, waits 2.1 seconds between requests and follows no redirects. It stops at
two refusals or a challenge. Keep counts.json and documents.jsonl together. Use
`product_counts.py --rows <folder>/documents.jsonl` then the [blind passes](../labels/README.md#product-labels)
with `prepare --limit 150 --fill`. Use the same Gemma steps on the merged round.
