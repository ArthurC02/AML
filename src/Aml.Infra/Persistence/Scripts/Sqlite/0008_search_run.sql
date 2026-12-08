-- The grounding search's runs, stored with the Case (docs/feature/external-sources.md#grounding-search-source-3): the queries
-- (the subject's name forms) and results as JSON. status, problem and completed_at are columns too, so the job store fails a
-- run whose SEARCH_WEB job dead-letters in the same transaction. A new table only (PRAGMA user_version stays).
CREATE TABLE search_run (
    search_id    TEXT NOT NULL PRIMARY KEY,
    case_id      TEXT NOT NULL,
    status       TEXT NOT NULL,             -- QUEUED, WAITING, COMPLETED, FAILED
    problem      TEXT NULL,                 -- the dead job's error code when FAILED
    job_id       TEXT NOT NULL,
    requested_at TEXT NOT NULL,
    completed_at TEXT NULL,
    run_json     TEXT NOT NULL,
    CONSTRAINT fk_search_case FOREIGN KEY (case_id) REFERENCES aml_case (case_id)
);
CREATE INDEX ix_search_job ON search_run (job_id);
