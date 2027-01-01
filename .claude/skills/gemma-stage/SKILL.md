---
name: gemma-stage
description: Use when changing the prompt of the language-model stage reader or re-measuring its answers on the labelled stage sets with Gemma 4, the measured baseline. The deployed reader is Gemini 3.5 Flash-Lite, which this job does not run.
---

# Gemma stage reader

## Rules

- This job measures Gemma 4 12B, whose answers are the baseline; it says nothing of the deployed Gemini. A paid Gemini call needs the user's word each time.
- Measure through `tools/Aml.StageEval` only, and adopt a change only by [what is judged](../../../docs/models/stage-models.md#what-is-judged).
- The prompt is the runtime prompt, `src/Aml.Infra/PublicTextReading/Llm/stage-prompt.txt`: change it there and measure again. Never keep a second copy.
- Colab runs (L4) follow the skill `colab-job`: tell the user before and after, confirm the session closed.
- The default job also answers the held-back v11 and accept5. Do not open or score those answers before the change is final.
- Data, downloads and models stay outside the repo; report counts only, no name, quote or document text anywhere.
- Set `AML_TRAIN` and `AML_COLAB_HOME`, and read the paths the tools print. If a location does not hold what is described, stop and ask.

## Steps

1. After any change to `tools/llm-stage`: `python -I -X utf8 tools/llm-stage/selfcheck.py`.
2. Build and validate the job: `python -I -X utf8 tools/llm-stage/build_job.py infer <name>` must print `ALL OK`.
3. `python -I tools/colab/colabjob.py package <AML_COLAB_HOME>/job<name> <name> --alive infer.py`, then `colabjob.py check <name>`: `ALL OK`.
4. Run `bash tools/colab/run_job.sh <name> L4 <download dir>` in the background.
5. Read the end: `VERIFIED and extracted`, then the final `colab sessions` with no session.
6. `dotnet run -c Release --project tools/Aml.StageEval -- <download dir>/out/<tag> out=<new folder>`; compare the counts with [the baseline](../../../docs/models/stage-models.md#decisions-in-force-and-their-evidence) (skill `measure-stage`).

Parts, parameters and the measured Ollama tag: [tools/llm-stage](../../../tools/llm-stage/README.md).
