-- Portable DDL (see docs/feature/pipeline-api-and-batch.md#persistence): app-supplied text ids, UTC ISO-8601 text timestamps, enums as text.
CREATE TABLE aml_case (
    case_id            TEXT    NOT NULL PRIMARY KEY,
    subject_ref        TEXT    NOT NULL,
    trigger_event_id   TEXT    NOT NULL,
    case_status        TEXT    NOT NULL,
    current_revision   INTEGER NOT NULL,
    effective_revision INTEGER NULL,
    created_at         TEXT    NOT NULL,
    updated_at         TEXT    NOT NULL,
    CONSTRAINT uq_case_trigger UNIQUE (trigger_event_id, subject_ref)
);
CREATE INDEX ix_case_subject ON aml_case (subject_ref);

-- One analysis revision: the full result and explanation as JSON (read back into their types).
CREATE TABLE case_analysis (
    case_id          TEXT    NOT NULL,
    revision         INTEGER NOT NULL,
    case_result      TEXT    NOT NULL,
    result_json      TEXT    NOT NULL,
    explanation_json TEXT    NULL,
    created_at       TEXT    NOT NULL,
    CONSTRAINT pk_case_analysis PRIMARY KEY (case_id, revision),
    CONSTRAINT fk_analysis_case FOREIGN KEY (case_id) REFERENCES aml_case (case_id)
);

-- The input files of each revision: the latest is what a search job re-analyzes and what the Case's candidates are read from.
CREATE TABLE case_input (
    case_id    TEXT    NOT NULL,
    revision   INTEGER NOT NULL,
    files_json TEXT    NOT NULL,
    created_at TEXT    NOT NULL,
    CONSTRAINT pk_case_input PRIMARY KEY (case_id, revision),
    CONSTRAINT fk_input_case FOREIGN KEY (case_id) REFERENCES aml_case (case_id)
);

-- What a revision was computed from: input file hashes, Profile versions, rule-set versions and the numbers in force.
CREATE TABLE analysis_lineage (
    case_id                 TEXT    NOT NULL,
    revision                INTEGER NOT NULL,
    schema_version          INTEGER NOT NULL,
    source_policy_version   TEXT    NOT NULL,
    code_catalog_version    TEXT    NOT NULL,
    app_version             TEXT    NOT NULL,
    as_of                   TEXT    NOT NULL, -- analysis date (the bank's local day in Analysis:TimeZone, yyyy-MM-dd) the time-dependent rules ran on
    input_files_json        TEXT    NOT NULL,
    profiles_json           TEXT    NOT NULL,
    news_model_version      TEXT    NULL,     -- the news models that read an attached article; NULL when none ran
    pages_json              TEXT    NULL,     -- the received pages used, each with its text hash; NULL when none (the text is in case_input)
    name_frequency_json     TEXT    NOT NULL, -- the direct name and birth match's name statistics, one entry per country: country, source, factor, limit
    match_weight_parameters TEXT    NOT NULL, -- the match weight's parameter set version
    score_policy_version    TEXT    NOT NULL, -- the scoring rule's policy version
    CONSTRAINT pk_analysis_lineage PRIMARY KEY (case_id, revision),
    CONSTRAINT fk_lineage_analysis FOREIGN KEY (case_id, revision) REFERENCES case_analysis (case_id, revision)
);

-- Data quality of a revision; rates are the cell counts over comparison_cells.
CREATE TABLE analysis_quality (
    case_id          TEXT    NOT NULL,
    revision         INTEGER NOT NULL,
    hits             INTEGER NOT NULL,
    comparison_cells INTEGER NOT NULL,
    missing_cells    INTEGER NOT NULL,
    uncertain_cells  INTEGER NOT NULL,
    conflict_cells   INTEGER NOT NULL,
    not_evaluated    INTEGER NOT NULL,
    findings_json    TEXT    NOT NULL,
    CONSTRAINT pk_analysis_quality PRIMARY KEY (case_id, revision),
    CONSTRAINT fk_quality_analysis FOREIGN KEY (case_id, revision) REFERENCES case_analysis (case_id, revision)
);

-- Queryable facts of each hit, written with the JSON in one transaction. The JSON stays the full record.
CREATE TABLE case_hit (
    case_id           TEXT    NOT NULL,
    revision          INTEGER NOT NULL,
    hit_number        INTEGER NOT NULL,
    profile_id        TEXT    NOT NULL,
    condition_types   TEXT    NOT NULL,
    legal_stage       TEXT    NOT NULL,
    identity_decision TEXT    NOT NULL,
    stage3_row        INTEGER NULL,
    hard_conflict     TEXT    NULL,
    pair_result       TEXT    NOT NULL,
    review_priority   TEXT    NULL,
    CONSTRAINT pk_case_hit PRIMARY KEY (case_id, revision, hit_number),
    CONSTRAINT fk_hit_analysis FOREIGN KEY (case_id, revision) REFERENCES case_analysis (case_id, revision)
);

CREATE TABLE hit_evidence (
    case_id           TEXT    NOT NULL,
    revision          INTEGER NOT NULL,
    hit_number        INTEGER NOT NULL,
    evidence_group    TEXT    NOT NULL,
    direction         TEXT    NOT NULL,
    comparison_status TEXT    NOT NULL,
    strength          TEXT    NOT NULL,
    detail_code       TEXT    NULL,
    CONSTRAINT pk_hit_evidence PRIMARY KEY (case_id, revision, hit_number, evidence_group),
    CONSTRAINT fk_evidence_hit FOREIGN KEY (case_id, revision, hit_number) REFERENCES case_hit (case_id, revision, hit_number)
);

-- reason_kind: IDENTITY, PAIR or DISPOSITION; seq keeps the emitted order.
CREATE TABLE hit_reason (
    case_id     TEXT    NOT NULL,
    revision    INTEGER NOT NULL,
    hit_number  INTEGER NOT NULL,
    reason_kind TEXT    NOT NULL,
    seq         INTEGER NOT NULL,
    reason_code TEXT    NOT NULL,
    CONSTRAINT pk_hit_reason PRIMARY KEY (case_id, revision, hit_number, reason_kind, seq),
    CONSTRAINT fk_reason_hit FOREIGN KEY (case_id, revision, hit_number) REFERENCES case_hit (case_id, revision, hit_number)
);
CREATE INDEX ix_hit_reason_code ON hit_reason (reason_code);

-- Batch items: grouping, idempotency and the durable input of each job.
CREATE TABLE job (
    job_id            TEXT    NOT NULL PRIMARY KEY,
    job_type          TEXT    NOT NULL,
    batch_id          TEXT    NULL,
    idempotency_key   TEXT    NULL,
    case_id           TEXT    NULL,
    analysis_revision INTEGER NULL,
    status            TEXT    NOT NULL,
    priority          INTEGER NOT NULL,
    attempt_count     INTEGER NOT NULL,
    next_attempt_at   TEXT    NOT NULL,
    lease_owner       TEXT    NULL,
    lease_expiry      TEXT    NULL,
    created_at        TEXT    NOT NULL,
    completed_at      TEXT    NULL,
    error_code        TEXT    NULL,
    -- Times the host stopped during the job and gave its attempt back; past Batch:MaxReleases the attempt counts.
    release_count     INTEGER NOT NULL DEFAULT 0,
    -- Last: it holds the case files, and SQLite reads a row's columns in order, so the claim and status queries never
    -- read past it.
    payload           TEXT    NULL
);
CREATE UNIQUE INDEX uq_job_idempotency ON job (idempotency_key);
CREATE INDEX ix_job_batch_status ON job (batch_id, status);
-- A batch's items in page order, so a page (Job.ListItems) reads its rows from the index instead of sorting the whole batch.
CREATE INDEX ix_job_batch_order ON job (batch_id, created_at, job_id);
-- Claiming walks PENDING jobs in claim order and stops at the limit: no sort of the whole queue, and a job still waiting
-- out a retry delay is skipped inside the index.
CREATE INDEX ix_job_claim ON job (status, priority DESC, created_at, next_attempt_at);

-- List database: every captured Profile version with its content hash; the previous snapshot stays.
CREATE TABLE list_profile (
    profile_id   TEXT    NOT NULL,
    version      INTEGER NOT NULL,
    content_hash TEXT    NOT NULL,
    source_text  TEXT    NOT NULL,
    captured_at  TEXT    NOT NULL,
    CONSTRAINT pk_list_profile PRIMARY KEY (profile_id, version)
);

-- Pages received by URL (docs/feature/external-sources.md#received-url-source-2): one row per canonical URL, its latest fetch.
CREATE TABLE web_page (
    page_id             TEXT    NOT NULL PRIMARY KEY, -- SHA-256 of canonical_url, 64 lower-case hex
    canonical_url       TEXT    NOT NULL,
    status              TEXT    NOT NULL,             -- PENDING, READ, REFUSED, FAILED
    problem             TEXT    NULL,                 -- a PAGE_PROBLEM code when REFUSED or FAILED
    requested_at        TEXT    NOT NULL,             -- the request its fetch belongs to
    job_id              TEXT    NULL,                 -- the FETCH_PAGE job the page is queued under; an outcome of any other job is not stored
    batch_id            TEXT    NULL,
    final_url           TEXT    NULL,
    media_type          TEXT    NULL,
    title               TEXT    NULL,
    fetched_at          TEXT    NULL,
    content_hash        TEXT    NULL,                 -- SHA-256 of the body as received
    published_on        TEXT    NULL,                 -- ISO at its precision (YYYY, YYYY-MM, YYYY-MM-DD); NULL when MISSING
    published_on_source TEXT    NULL,                 -- METADATA, TEXT, UPDATE_DATE or MISSING for a READ page
    transient           INTEGER NOT NULL DEFAULT 0,   -- 1: held only until the bank has taken it (platform-contract.md#transient-bound); 0: kept
    last_requested_at   TEXT    NULL,                 -- a transient page's latest request, from which its bound counts; NULL on a kept page
    -- Last, as in job: the long columns.
    main_text           TEXT    NULL,
    reading_json        TEXT    NULL
);
-- The transient bound (Page.ExpiredTransientPages) runs with every submit: over the transient pages alone, it reads no kept row.
CREATE INDEX ix_web_page_last_request ON web_page (last_requested_at) WHERE transient = 1;
-- The job worker's upkeep (Page.StrandedPages) runs every round: over the PENDING pages alone and holding every column it
-- reads, so it reads no page row.
CREATE INDEX ix_web_page_pending ON web_page (requested_at, job_id, page_id) WHERE status = 'PENDING';

-- The grounding search's runs, stored with the Case (docs/feature/external-sources.md#grounding-search-source-3): the queries
-- (the subject's name forms) and results as JSON. status, problem and completed_at are columns too, so the job store fails a
-- run whose SEARCH_WEB job dead-letters in the same transaction.
CREATE TABLE search_run (
    search_id    TEXT NOT NULL PRIMARY KEY,
    case_id      TEXT NOT NULL,
    status       TEXT NOT NULL,             -- QUEUED, WAITING, COMPLETED, FAILED
    problem      TEXT NULL,                 -- the dead job's error code when FAILED
    job_id       TEXT NOT NULL,
    requested_at TEXT NOT NULL,
    completed_at TEXT NULL,
    write_intent TEXT NULL,                 -- what its job set out to write before it wrote a Case revision, as JSON (pipeline-api-and-batch.md#controls, checkpoint); NULL when it never wrote
    run_json     TEXT NOT NULL,
    CONSTRAINT fk_search_case FOREIGN KEY (case_id) REFERENCES aml_case (case_id)
);
CREATE INDEX ix_search_job ON search_run (job_id);
-- A Case summary reads the Case's latest search and judgment lookup (docs/feature/pipeline-api-and-batch.md#views).
CREATE INDEX ix_search_case ON search_run (case_id, requested_at, search_id);

-- A Case's judgment lookups, stored with it (docs/feature/external-sources.md#the-judgment-lookup-of-a-case): what each checked and
-- could not check, as JSON, never a name or a birth year; the columns as in search_run, for its LOOK_UP_JUDGMENTS job.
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
CREATE INDEX ix_judgment_lookup_case ON judgment_lookup_run (case_id, requested_at, lookup_id);

-- The format of this file; must equal StoredFormat.Version (checked at startup and by SqliteDatabaseTests).
PRAGMA user_version = 18;
