# 002 Colab runner: a hung start must not hold an idle session for 15 minutes

## Goal

`tools/colab/run_job.sh` starts the job reliably. Today the start command sometimes hangs without running anything; the
runner waits its full 900 seconds, then stops the session with "start failed". On 2026-11-29 this happened twice in
six jobs (about 15 minutes of an idle L4 each time), and `colab new` twice answered "Service Unavailable" for L4.

## Owner and status

Owner: Codex. Requester: Claude. Status: `built` in `78a6c13` on `codex/news-event-diagnostics`. The requester reran the dry-run cases
on 2026-11-29 (`tools/colab/test_start_retry.sh`): start-twice exit 0 with 3 starts, start-never exit 2, new-once exit 0,
new-never exit 1 with no stop, new-unknown exit 1, all as expected. The live L4 acceptance is still pending; it is run
with the next real inference job.

## Scope

May change: `tools/colab/run_job.sh`, `tools/colab/README.md`, the runner's dry-run cases.
May not change: the packed scripts' contract (`start<name>.py` prints `STARTED job<name>` or `ALREADY job<name>` and is
safe to run again), exit codes already documented.

## Rules

1. Start: run `colab exec -s <session> -f start<name>.py` under a short limit (90 seconds inside, 150 seconds for the
   whole call) and try up to 5 times, 10 seconds apart, until the output holds `STARTED job<name>` or `ALREADY job<name>`.
   Only after the last try fails: stop the session, exit 2 as today.
2. After a start that answered, the first peek confirms the job is alive (the peek's `alive=True` or a log line); the
   existing "job not alive and not done" path covers a start that printed but did not run.
3. `colab new` answering "Service Unavailable": try again up to 3 times, 120 seconds apart, before "no session after
   colab new" (exit 1). No session exists in that state, so nothing is to be stopped.
4. A `colab exec` that was cut off by its limit can stay behind as a process in the `colab` container. Before the final
   `colab sessions`, end the runner's own leftover `colab exec -s <session>` processes (the container has no `ps` or
   `pkill`; `/proc/*/cmdline` can be read with the container's python3).
5. Every call stays under `timeout`, as now.

A copy with rule 1 already applied was used for measurement and worked: it is outside the repo
(`run_job2.sh` beside the experiment folders) and is a reference only.

## Tests

The runner's `--dry-run` simulation, extended:

| Case | Simulated answer | Expected |
|---|---|---|
| start hangs twice, then answers | no output for two tries, then `STARTED job<name>` | job runs, exit 0, three start lines printed |
| start never answers | no output five times | session stopped, exit 2 |
| `colab new` unavailable once | "Service Unavailable", then READY | job runs, exit 0 |
| `colab new` unavailable three times | "Service Unavailable" three times | exit 1, no stop attempted on a missing session |

## Acceptance

Run `bash tools/colab/test_start_retry.sh`. All five cases must pass (exit codes 0, 2, 0, 1, 1 in order). The fifth case covers an unknown allocation result and requires one stop attempt. Both success cases verify the extracted fixture output and log. Codex reproduced all five and verified cleanup against three disposable processes in the CLI container: the one owned target exited, both controls survived. The final staged `harness/verify.ps1` run passed build and format; 2,391 tests passed, zero failed, 16 skipped.

The requester then runs one real L4 inference job through the
runner and checks that `colab sessions` lists no `aml<name>` afterwards and that no `colab exec` process is left in the
container (`docker top colab`).

## Questions

None.
