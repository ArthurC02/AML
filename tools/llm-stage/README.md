# llm-stage

The job bundles `inference_log.py` alongside `infer.py`. It checks the first three documents, records aggregate status, and recovers completed documents after an interrupted write. The runner discards malformed JSON lines before appending new results.

Gemma reads one suspect per call through Ollama using the [runtime prompt](../../src/Aml.Infra/PublicTextReading/Llm/stage-prompt.txt). Run inference on [Colab](../colab/README.md) and measure answers with [Aml.StageEval](../Aml.StageEval/). See the [stage-reader plan](../../docs/plan/model-training.md#stage-readers).

The data holds real names. It stays outside the repo; the scripts print counts and hashes only, and the VM side writes
counts, timings and server status to `log.txt`, never text. Run Python in isolated mode (`python -I -X utf8`).

The job keeps the exported input bytes for hash verification. At inference it applies the product’s reading fold
to the article and the listed name forms before rendering the prompt. It stores the returned quote verbatim and
checks its folded spelling against the folded article when setting `quote_ok`.

## Fresh documents without reference stages

Build the suspect set with the retained news models, supplying the expected SHA-256 of the manifest. The manifest
lists each main-text file's path, id and SHA-256. All inputs are checked before the models run. The output directory
receives `fresh1.jsonl` and `no_person.txt`. Use a new output path for a rerun.

Before creating a fresh set, check both commands on invented documents with NER20/event43 and aml47.

```powershell
dotnet build -c Release tools/Aml.StageEval
python -I -X utf8 tools/Aml.StageEval/selfcheck.py tools/Aml.StageEval/bin/Release/net10.0/Aml.StageEval.dll $newsModels $stageModel
dotnet run -c Release --project tools/Aml.StageEval -- fresh-set $manifest $manifestHash $newsModels $pool
python -I -X utf8 tools/llm-stage/build_job.py infer $job --sets fresh1
```

For this job, `$pool` is `AML_TRAIN/measurements/fresh1`. Package and run on L4 as for other inference jobs. Supply
the downloaded model answer JSONL directly to the evaluator. It emits one TSV row per suspect and writes a missing
answer as `MISSING`. The fresh set is opt-in and is excluded from the default measured sets.

```powershell
dotnet run -c Release --project tools/Aml.StageEval -- fresh-readers "$pool/fresh1.jsonl" $answers $stageModel $newTsv
```

## Profile names on synthetic Cases

From the repo root, choose a fresh external output directory. Run `prepare` first.
It checks the plain and dated-role cohorts pinned by `RealShapeSetTests` (32 Cases,
42 news items) without loading a model. For the original inputs before the identity
fixtures changed, use the script and generator together at `f0216bc3^`.
The second command needs aml47 (`AML_STAGE_MODEL` or `AML_TRAIN`) and local Ollama serving `gemma4:12b-it-q4_K_M`.

```bash
dotnet run --file tools/llm-stage/ProfileNames.cs -- prepare <out>
dotnet run --file tools/llm-stage/ProfileNames.cs -- http://127.0.0.1:11434 <out>
```

`results.json` holds paired reader outputs, gold stages and vote outcomes (both arms give the rules and classifier the actual Profile names; dated-role articles share an indictment headline so their gold follows the person's role in the body). An incomplete call appends its item, arm, model digest and error type to `missing.jsonl`. See the [measured result](../../docs/plan/model-training.md#decisions-in-force-and-their-evidence).

## Prerequisites

Set `AML_TRAIN` to the training workspace and `AML_COLAB_HOME` to the Colab runner's shared job directory. The host uses Python's standard library and Bash. On the L4 VM the job installs Ollama, pulls the listed tags and uses its local server.

## Run the measured Gemma 12B q4_K_M configuration

Deployment uses Gemini 3.5 Flash-Lite.

```bash
python -I -X utf8 tools/llm-stage/selfcheck.py
python -I -X utf8 tools/llm-stage/build_job.py infer <name>            # --models a,b for other Ollama tags; --sets a,b for some sets
python -I tools/colab/colabjob.py package $AML_COLAB_HOME/job<name> <name> --alive infer.py --milestones 'DONE|FAIL |MODEL_START| sanity | think: | pulled | tps '
python -I tools/colab/colabjob.py check <name>                         # ALL OK
bash tools/colab/run_job.sh <name> L4 $AML_TRAIN/downloads/aml<name>          # --dry-run first to see the steps
dotnet run -c Release --project tools/Aml.StageEval -- <dl>/out/gemma4_12b-it-q4_K_M <dl>/out/gemma4_12b-it-q4_K_M
```

One call per suspect: 1,754 over the eight sets at the last build (`check` prints the count; the runner's default limit
is 12 h). The builder checks the completed job against its sources before packaging. Run `build_job.py check <name>` to check it again after a transfer. The default job answers the held-back v11 and accept5 too, so the evaluator has their cached answers; their
outputs (`out/<model tag>/v11.jsonl`, `accept5.jsonl`) are not opened or scored before the end (no StageEval
`--heldback`, no `score_one.py --heldback`). `--sets` takes known names only (kept in the set order); a held-back set
goes in only when listed, and the builder then prints a WARNING line. `--sets accept` alone is 40 documents, 114 calls.
