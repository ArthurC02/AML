-- A Case's judgment lookups, stored with it (docs/feature/external-sources.md#the-judgment-lookup-of-a-case): what each checked and
-- could not check, as JSON, never a name or a birth year. status, problem and completed_at are columns too, so the job store fails a
-- run whose LOOK_UP_JUDGMENTS job dead-letters in the same transaction. A new table only (PRAGMA user_version stays).
CREATE TABLE judgment_lookup_run (
    lookup_id    TEXT NOT NULL PRIMARY KEY,
    case_id      TEXT NOT NULL,
    status       TEXT NOT NULL,             -- QUEUED, COMPLETED, NOT_SUPPORTED, FAILED
    problem      TEXT NULL,                 -- the dead job's error code when FAILED
    job_id       TEXT NOT NULL,
    requested_at TEXT NOT NULL,
    completed_at TEXT NULL,
    run_json     TEXT NOT NULL,
    CONSTRAINT fk_judgment_lookup_case FOREIGN KEY (case_id) REFERENCES aml_case (case_id)
);
CREATE INDEX ix_judgment_lookup_job ON judgment_lookup_run (job_id);
