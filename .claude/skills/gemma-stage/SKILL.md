---
name: gemma-stage
description: Use when changing the prompt of the language-model stage reader or re-measuring its answers on the labelled stage sets with Gemma 4, the measured baseline. The deployed reader is Gemini 3.5 Flash-Lite, which this job does not run.
---

# Gemma stage reader

## Rules

- The deployment reads with Gemini 3.5 Flash-Lite through the Gemini API (`docs/decisions.md#licences`). This job measures Gemma 4 12B, whose answers are the baseline in the document; it says nothing of Gemini. A paid Gemini call needs the user's word each time.
- Colab runs (L4 for every Gemma 4 job) follow the rules of the skill `colab-job`: tell the user before and after, confirm the session closed.
- Measure through `tools/Aml.StageEval` only, and adopt a change only by the rule in `docs/plan/model-training.md#stage-readers`
  (unanimous-vote precision not below the current one on each development set, coverage up where intended; held-back
  sets once, at the end).
- The prompt is the runtime prompt: changing it means changing `src/Aml.Infra/PublicTextReading/Llm/stage-prompt.txt` and re-measuring. Never keep a second copy of the prompt.
- Privacy: data, downloads and models stay outside the repo; print counts only; no names, quotes or document text in
  logs, code, docs or commit messages; never print or move credentials.

## Locations

Locations differ per host; no machine paths are written here. Find them on this host first: the environment variables
(`AML_COLAB_HOME`, `AML_TRAIN`), the paths the tools print, and
`tools/llm-stage/README.md`. If a location is missing or does not hold what is described, stop and ask the user.

Prerequisites (`tools/llm-stage/README.md`, "Prerequisites"): the `colab` container signed in with the user's own
account; Python and Bash on the host; the measured Ollama tag is `gemma4:12b-it-q4_K_M` (pulled on the VM by `run.sh`; locally `ollama pull`).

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
