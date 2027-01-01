---
name: colab-job
description: Use when running anything on Colab for this project (training or inference), including Gemma 4 tests and stage-classifier training.
---

# Colab job

Job folder contract, runner behaviour, exit codes and the prerequisites (the `colab` container, signed in with the operator's own account) are in [tools/colab](../../../tools/colab/README.md). If the container is missing or not signed in, stop and ask the user; never sign in for them.

## Rules

- Tell the user before a run starts; it needs no approval (user ruling). After it ends, tell them again, with the session confirmed closed and the remaining compute units (`colab usage`).
- GPU: small models (BERT size) on T4; Gemma 4 on L4.
- Never print, copy or move credentials or tokens; they stay in the container's keyring.
- After every run, personally confirm that `colab sessions` shows no session. If yours remains, stop it and check again. Exit 4 or 130 can leave a finished VM open on purpose: recover its results first (README, "Confirm").
- A hung or failed start is stopped by the runner; rerun the same command.
- Held-back sets are measured only at the end, once the design is fixed.
- Job folders, data, logs and results stay outside the repository, and logs hold no name or quote.

## Steps

1. Make a job folder with `run.sh` (LF line ends): progress lines in `log.txt`, `fail.txt` on failure, `done.txt` last on success, results in `out/`.
2. `python -I tools/colab/colabjob.py package <job dir> <name> [--extra ...] [--alive ...]`
3. `python -I tools/colab/colabjob.py check <name>` must end with `ALL OK`.
4. Optionally `bash tools/colab/run_job.sh <name> <T4|L4> <download dir> --dry-run` to see the command sequence.
5. `bash tools/colab/run_job.sh <name> <T4|L4> <download dir> [stall s] [max s]` in the background; wait for it. For training, name the expected checkpoint files with `--require-file=`.
6. Right after the start, confirm that the job runs on the VM: peeks show `alive=True` and a growing `LAST` line count, and its log the GPU line. A returned start command proves nothing.
7. Read the end of the output: `VERIFIED and extracted`, then the final `colab sessions` with no session listed.
8. Score the download by the skill of its model (`measure-stage`, `gemma-stage`, `news-models`) and report counts only.

What to train, and how a result is judged: [training](../../../docs/models/training.md).
