# colab

One generic runner for Colab jobs (training and inference). A job is a folder with a `run.sh`; `colabjob.py` packages
it, `run_job.sh` uploads, starts, watches, downloads and stops it. Data and results stay outside the repo.

Prerequisites:

- Host: `bash` (Git Bash on Windows), `docker`, `timeout`, `tar`, `split`, `md5sum`, `sha256sum`, Python 3 (standard
  library only for `colabjob.py`).
- A running Docker container named exactly `colab` with Google's Colab command-line tool (`google-colab-cli`) on its
  path as `colab`, and `AML_COLAB_HOME` (default `colab/home` under the OS temporary directory) mounted at `/home/colab`; the runner calls
  `docker exec -w /home/colab colab sh -c "colab ..."`. The image is `tools/colab/Dockerfile` (Python slim,
  `google-colab-cli`, a file keyring under `HOME=/home/colab`); build it and keep the container running with:

  ```bash
  docker build -t colab tools/colab
  docker run -d --name colab -v <AML_COLAB_HOME>:/home/colab --entrypoint sleep colab infinity
  ```

  The keyring file lands in the mounted
  `<AML_COLAB_HOME>`, so that folder holds the login token: never copy, bundle or commit it.
- Signed in inside the container **with your own Google account** (the Colab login and its compute units belong to the
  person running the jobs). The credentials live only in the container's keyring: never print, copy, move or commit
  them, and never put them in a job folder.

## Check changes to the runner

Run these checks from the repository root before relying on a changed runner.
Both use temporary directories and simulated sessions. Neither needs a login or a GPU.

- After changing allocation, start retries or cleanup, run `bash tools/colab/test_start_retry.sh`.
  It checks how many times each operation runs and whether the final listing follows cleanup.
- After changing downloads, archive verification or shutdown, run `bash tools/colab/test_completed_backup.sh`.
  It checks that a finished session stays open when recovery is incomplete.

## 1. Make a job folder

`run.sh` runs on the VM as `bash /content/job<name>/run.sh` with that folder as working directory, detached; its
stdout/stderr go to `run.log`. It must

- define `log`/`fail` first, then `cd /content/job<name> || fail ...` (the folder name is fixed by the package name; a
  failing `cd` or settings file is a failure like any other);
- append progress lines to `log.txt`, at least one every few minutes (the runner stops a job whose last `log.txt` line
  has not changed for the stall limit, default 45 min). Lines with `step N/M` are shown as progress; lines matching the
  milestone regex (`DONE|FAIL |ONNX_|epoch |saved |versions ` unless `--milestones` says otherwise) are printed by peek;
- on any failure write the reason to `fail.txt` (and a `FAIL ...` line to `log.txt`) and exit non-zero;
- on success write `done.txt` last;
- put results in `out/`; everything else (model weights, base models) stays on the VM unless listed with `--extra`;
- never write document text, names or quotes to `log.txt` or any `*.log`: peek prints milestone lines and, for a job
  that is neither alive nor done, the tails of `log.txt` and every `*.log`, and the runner echoes them.

Keep it LF-only. Example:

```bash
log() { echo "$(date +%H:%M:%S) $*" >> log.txt; }
fail() { log "FAIL $1"; echo "$1" > fail.txt; exit 1; }
cd /content/job61 || fail "cd /content/job61 failed"
nvidia-smi > gpu.log 2>&1 || fail "nvidia-smi failed"
python3 -I train.py > train.log 2>&1 || fail "train.py exited $?"
log "JOB_DONE"; echo DONE > done.txt
```

## 2. Package and check

```bash
python -I tools/colab/colabjob.py package <job dir> <name> [--extra onnx,lora] [--alive 'train.py|infer.py'] [--milestones REGEX]
python -I tools/colab/colabjob.py check <name>      # must end with ALL OK
```

`package` writes `job<name>.tgz`, `j<name>.part.NN` (40 MiB) and `start<name>.py`, `peek<name>.py`, `pack<name>.py`
(from the `*.py.tmpl` here; the archive sha is embedded in start) into `AML_COLAB_HOME`. `--alive` adds process
patterns that count as alive besides `run.sh`; `--extra` adds files or folders to the download.

## 3. Run

```bash
bash tools/colab/run_job.sh <name> <T4|L4> <download dir> [stall seconds] [max seconds] [--reuse] [--require-file=<path>]   # defaults 2700, 43200
bash tools/colab/run_job.sh <name> L4 <scratch dir> --dry-run   # prints every docker command, simulated answers, no Colab
AML_DRY_SIM=existing bash tools/colab/run_job.sh <name> L4 <scratch dir> --dry-run   # session already open: exit 5
AML_DRY_SIM=nolist bash tools/colab/run_job.sh <name> L4 <scratch dir> --dry-run     # stop not confirmed: exit 7
```

See [run_job_sim.sh](run_job_sim.sh) for the `AML_DRY_SIM` cases.

Session `aml<name>` is opened; if it is already open the runner refuses (exit 5) and leaves it alone, since an old
`done.txt` or `out/` there could pass as new results (`--reuse` uses it anyway). Sessions are matched by their exact
`[aml<name>]` field, so `aml1` never matches `aml10`. When allocation returns `Service Unavailable` and a normal listing
confirms the session is absent, the runner retries up to three allocation attempts, 120 seconds apart.

A completed archive needs `done.txt` and a nonempty `log.txt`. Repeat `--require-file=<path>` for each checkpoint and log. Each must be a nonempty regular file in the archive. A failed completed backup (exit 4) or interruption during that backup (130) leaves the VM open for recovery. An unconfirmed stop (7) overrides other codes.

- `Exit codes`: `0` done, `1` no parts / no session listing / no session / upload failed, `2` start failed or job died, `3` `fail.txt`, `4` fetch failed, `5` session already open, `6` peeks failed, `7` session stop not confirmed (replaces any other code), `8` time limit, `9` stall, `64` usage, `130` interrupted.

A hard kill of the runner (SIGKILL, `kill -9`, Task Manager ending the process tree, the machine going down) skips the EXIT
trap. Check the exact session and recover any outstanding artifacts before stopping it.

## 4. Confirm

After the start, confirm that the job really runs on the VM, not only that the start printed `STARTED`: the next
peeks show `PEEK ... alive=True`, a `LAST` line count that grows, and the job's GPU line (a `run.sh` that runs
`nvidia-smi` into its log). A job that is not alive and not done is stopped by the runner with the log tails printed.

If the runner reports an unverified backup, use the matching `pack<name>.py` on the retained VM to obtain the part
names, MD5 values and joined SHA-256. Download the parts with `colab download -s aml<name>`, verify them, join them
in numeric order, verify the archive and extract the results and logs. After recovery, stop that exact session
(`colab stop -s aml<name>` in the container) and verify its absence with `colab sessions`. For a normal completion,
verify that the runner's final listing omits the session. Leave other owners' sessions alone.
