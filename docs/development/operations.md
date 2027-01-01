# Operations

How the bank host is run, what to do when a Case ends without an answer, and what audit, rebuild and restore rest on. Code: `src/Aml.Api/Program.cs`, `JobDispatcher` (`BatchOptions`), `src/Aml.Infra/Persistence`.
The images and infrastructure are in [deploy](../../deploy/README.md); jobs in [jobs](../feature/cases/jobs.md); the platform host in [platform operations](../feature/platform/operations.md).

## Service

- `Aml.Api` is one process: the REST API and the job worker.
- **No authentication is wired: run it only on a closed network.**
- The database is one SQLite file (`Database:ConnectionString`) in write-ahead-log mode. `<file>-wal` and `<file>-shm` beside it belong to it.
- The schema script runs at startup. A failed upgrade, a database of another format or an invalid SQL catalog stops the process.
- A received URL is fetched from the process itself when no `Platform:Url` is set: system DNS, no proxy, ports 80 and 443, public addresses only. Behind a proxy the URL guard must be extended first.
- `GET /health` answers `Healthy` when the database answers.
- **Several instances may share one SQLite file only on one host with a local disk.** WAL over a network share or a shared volume is unsafe. A write that waits for the lock longer than `busy_timeout` fails. More than one host needs a server database.

## Stopping

- The worker cancels running analyses and waits for each job to settle, up to `Batch:ShutdownTimeout`, which is above `Batch:Timeout`.
- **A container's grace period must be longer than `Batch:ShutdownTimeout`**, or the process is killed first. `deploy/compose.yaml` and `deploy/onprem/bank.yaml` set it: raise them with the setting. Cloud Run gives 10 s by default.
- A job interrupted by a stop goes back without spending an attempt, at most `Batch:MaxReleases` times. After that each interruption counts, and the job can dead-letter with `RELEASE_LIMIT`: find why it outlasts a stop, then resume the Case.

## Telemetry

Set `OTEL_EXPORTER_OTLP_ENDPOINT` to export. The instruments are in the `*Telemetry.cs` files of `src/Aml.Services`, the alerts in `deploy/observability/alerts.yaml`.

- `aml.job.attempts`: `DEAD_LETTER` counts every job that reaches it once, the store's own `LEASE_EXPIRED` and `RELEASE_LIMIT` included. `RECLAIMED` and `RELEASED` never count a job dead-lettered.
- `aml.job.attempts{outcome="RECLAIMED"}` above zero: a worker died or lost its lease.
- `aml.job.rounds.failed` rising: the worker starts no job, for example because the job table cannot be read. The log has the exception.
- `aml.job.wait` leaves out a retry's back-off. Rising: jobs come faster than they finish, or waiting jobs hold the slots (`Batch:MaxWorkers`).
- `aml.platform.unavailable` counts the outages an analysis or a waiting source passed over. A job attempt that failed by one is in `aml.job.attempts` instead.
- `aml.analyses{case_result="NotEvaluated"}`: the analysis was incomplete, for example a Profile file was missing. The Case keeps its earlier effective result until a complete re-analysis.
- Repeated log warnings that a job lost its lease or its outcome could not be recorded point to jobs outrunning `Batch:Lease` or to database errors.

## When a Case ended without an answer

1. `GET /api/v1/cases/changes` lists the finished Cases; one without a `result` never got an analysis. The Case's `progress.problem` is the code of the job that ended it, `progress.notChecked` what was not checked. The code table says what each code means.
2. The input is at fault (`INVALID_INPUT`, `INVALID_PAYLOAD`): a resume fails the same way. Send the fixed files as a re-analysis (`POST /api/v1/cases/{caseId}/analyses`).
3. Anything else (`TIMEOUT`, `EXCEPTION:<type>`, `LEASE_EXPIRED`): mend the cause, then `POST /api/v1/cases/{caseId}/resume`.

**A crash charges every running job an attempt**, the one that caused it and its neighbours alike. Repeated `Batch:MaxAttempts` times, it dead-letters them all; a resume of each Case brings the innocent ones back.

## Audit

- Every revision is kept in `case_analysis` with its result, explanation, lineage and data quality. Nothing is overwritten, and a late revision never replaces a newer effective one.
- Identification and reference numbers are masked in the explanation. **`case_input` and the payload of an unfinished or dead-lettered `ANALYZE_CASE` hold unmasked personal data**, so access to the database is restricted accordingly.
- Every Profile version is kept with the hash of its normalized export text (`list_profile`), so an HTML page and its `.txt` export are one version. A changed Profile changes no Case.
- A re-analysis after a grounding search runs on the stored decoded text, so an `ENCODING_FALLBACK` finding of the upload is not repeated in its revision.

## Rebuild, backup and restore

- When startup refuses the database as another format, delete the file with its `-wal` and `-shm` and start again ([persistence](../feature/cases/persistence.md)). Then import the Profiles and submit the Cases that are still needed.
- Back up online with `sqlite3 aml.db ".backup <file>"`, or copy the file together with its `-wal` and `-shm` while the service is stopped.
- Restore: stop, replace the file, remove any `-wal` and `-shm` left from the old one, start. A backup of an earlier format cannot be restored.
- After a restore, RUNNING jobs return when their lease expires. SUCCEEDED jobs are not repeated, and a repeated item returns the existing Case.
