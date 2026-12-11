---
name: gemma-stage
description: Use when running or changing the language-model stage reader (Gemma 4 via Ollama) or its prompt, and when re-measuring its answers on the stage sets.
---

# Gemma stage reader

## Rules

- Gemma 4 tests (inference jobs) may open Colab without asking.
- GPU: L4 for every Gemma 4 job.
- After every run, read the final `colab sessions` yourself: no `aml` session may be listed. If one is, stop it and check again.
- Measure through `tools/Aml.StageEval` only, and adopt a change only by the rule in `docs/plan/model-training.md#stage-readers`
  (unanimous-vote precision not below the current one on each development set, coverage up where intended; held-back
  sets once, at the end).
- The prompt is the runtime prompt: changing it means changing `src/Aml.Infra/PublicTextReading/Models/stage-prompt.txt` and re-measuring. Never keep a second copy of the prompt.
- Privacy: data, downloads and models stay outside the repo; print counts only; no names, quotes or document text in
  logs, code, docs or commit messages; never print or move credentials.

## Locations

Locations differ per host; no machine paths are written here. Find them on this host first: the environment variables
(`AML_COLAB_HOME`, `AML_TRAIN`), the paths the tools print, and
`tools/llm-stage/README.md`. If a location is missing or does not hold what is described, stop and ask the user.

Prerequisites (`tools/llm-stage/README.md`, "Prerequisites"): the `colab` container signed in with the user's own
account; Python and Bash on the host; the deployed Ollama tag is `gemma4:12b-it-q4_K_M` (pulled on the VM by `run.sh`; locally `ollama pull`).

## Steps

1. `python -I -X utf8 tools/llm-stage/selfcheck.py` (after any change to `tools/llm-stage`).
2. Build and validate the job with `python -I -X utf8 tools/llm-stage/build_job.py infer <name>`. Check for `ALL OK`.
3. `python -I tools/colab/colabjob.py package <AML_COLAB_HOME>/job<name> <name>` with `--alive infer.py`; then `colabjob.py check <name>`: `ALL OK`.
4. Run `bash tools/colab/run_job.sh <name> L4 <download dir>` in the background.
5. Read the end: `VERIFIED and extracted`, then the final `colab sessions` with no session.
6. `dotnet run -c Release --project tools/Aml.StageEval -- <dl>/out/<tag>`; report the counts against the current ones in the doc.

## References

- `tools/llm-stage/README.md`: parts, parameters, end-to-end commands.
- `tools/colab/README.md`: job contract, runner, exit codes.
- `docs/plan/model-training.md#stage-readers`: decisions in force and how a change is judged.
