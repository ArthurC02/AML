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

CREATE TABLE case_input (
    case_id    TEXT    NOT NULL,
    revision   INTEGER NOT NULL,
    files_json TEXT    NOT NULL,
    created_at TEXT    NOT NULL,
    CONSTRAINT pk_case_input PRIMARY KEY (case_id, revision),
    CONSTRAINT fk_input_case FOREIGN KEY (case_id) REFERENCES aml_case (case_id)
);

CREATE TABLE analysis_lineage (
    case_id                 TEXT    NOT NULL,
    revision                INTEGER NOT NULL,
    schema_version          INTEGER NOT NULL,
    source_policy_version   TEXT    NOT NULL,
    code_catalog_version    TEXT    NOT NULL,
    app_version             TEXT    NOT NULL,
    as_of                   TEXT    NOT NULL,
    input_files_json        TEXT    NOT NULL,
    profiles_json           TEXT    NOT NULL,
    news_model_version      TEXT    NULL,
    documents_json          TEXT    NULL,
    name_frequency_json     TEXT    NOT NULL,
    match_weight_parameters TEXT    NOT NULL,
    score_policy_version    TEXT    NOT NULL,
    CONSTRAINT pk_analysis_lineage PRIMARY KEY (case_id, revision),
    CONSTRAINT fk_lineage_analysis FOREIGN KEY (case_id, revision) REFERENCES case_analysis (case_id, revision)
);

CREATE TABLE analysis_quality (
    case_id          TEXT    NOT NULL,
    revision         INTEGER NOT NULL,
    alerts           INTEGER NOT NULL,
    comparison_cells INTEGER NOT NULL,
    missing_cells    INTEGER NOT NULL,
    uncertain_cells  INTEGER NOT NULL,
    conflict_cells   INTEGER NOT NULL,
    not_evaluated    INTEGER NOT NULL,
    findings_json    TEXT    NOT NULL,
    CONSTRAINT pk_analysis_quality PRIMARY KEY (case_id, revision),
    CONSTRAINT fk_quality_analysis FOREIGN KEY (case_id, revision) REFERENCES case_analysis (case_id, revision)
);

CREATE TABLE case_alert (
    case_id           TEXT    NOT NULL,
    revision          INTEGER NOT NULL,
    alert_number      INTEGER NOT NULL,
    profile_id        TEXT    NOT NULL,
    condition_types   TEXT    NOT NULL,
    legal_stage       TEXT    NOT NULL,
    identity_decision TEXT    NOT NULL,
    stage3_row        INTEGER NULL,
    hard_conflict     TEXT    NULL,
    pair_result       TEXT    NOT NULL,
    review_priority   TEXT    NULL,
    CONSTRAINT pk_case_alert PRIMARY KEY (case_id, revision, alert_number),
    CONSTRAINT fk_alert_analysis FOREIGN KEY (case_id, revision) REFERENCES case_analysis (case_id, revision)
);

CREATE TABLE alert_evidence (
    case_id           TEXT    NOT NULL,
    revision          INTEGER NOT NULL,
    alert_number      INTEGER NOT NULL,
    evidence_group    TEXT    NOT NULL,
    direction         TEXT    NOT NULL,
    comparison_status TEXT    NOT NULL,
    strength          TEXT    NOT NULL,
    detail_code       TEXT    NULL,
    CONSTRAINT pk_alert_evidence PRIMARY KEY (case_id, revision, alert_number, evidence_group),
    CONSTRAINT fk_evidence_alert FOREIGN KEY (case_id, revision, alert_number) REFERENCES case_alert (case_id, revision, alert_number)
);

CREATE TABLE alert_reason (
    case_id      TEXT    NOT NULL,
    revision     INTEGER NOT NULL,
    alert_number INTEGER NOT NULL,
    reason_kind  TEXT    NOT NULL,
    seq          INTEGER NOT NULL,
    reason_code  TEXT    NOT NULL,
    CONSTRAINT pk_alert_reason PRIMARY KEY (case_id, revision, alert_number, reason_kind, seq),
    CONSTRAINT fk_reason_alert FOREIGN KEY (case_id, revision, alert_number) REFERENCES case_alert (case_id, revision, alert_number)
);
CREATE INDEX ix_alert_reason_code ON alert_reason (reason_code);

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
    release_count     INTEGER NOT NULL DEFAULT 0,
    payload           TEXT    NULL
);
CREATE UNIQUE INDEX uq_job_idempotency ON job (idempotency_key);
CREATE INDEX ix_job_batch_status ON job (batch_id, status);
CREATE INDEX ix_job_batch_order ON job (batch_id, created_at, job_id);
CREATE INDEX ix_job_claim ON job (status, priority DESC, created_at, next_attempt_at);

CREATE TABLE list_profile (
    profile_id   TEXT    NOT NULL,
    version      INTEGER NOT NULL,
    content_hash TEXT    NOT NULL,
    source_text  TEXT    NOT NULL,
    captured_at  TEXT    NOT NULL,
    CONSTRAINT pk_list_profile PRIMARY KEY (profile_id, version)
);

CREATE TABLE document (
    document_id         TEXT    NOT NULL PRIMARY KEY,
    canonical_url       TEXT    NOT NULL,
    status              TEXT    NOT NULL,
    problem             TEXT    NULL,
    requested_at        TEXT    NOT NULL,
    job_id              TEXT    NULL,
    batch_id            TEXT    NULL,
    final_url           TEXT    NULL,
    media_type          TEXT    NULL,
    title               TEXT    NULL,
    fetched_at          TEXT    NULL,
    content_hash        TEXT    NULL,
    published_on        TEXT    NULL,
    published_on_source TEXT    NULL,
    transient           INTEGER NOT NULL DEFAULT 0,
    last_requested_at   TEXT    NULL,
    main_text           TEXT    NULL,
    reading_json        TEXT    NULL
);
CREATE INDEX ix_document_last_request ON document (last_requested_at) WHERE transient = 1;
CREATE INDEX ix_document_pending ON document (requested_at, job_id, document_id) WHERE status = 'PENDING';

CREATE TABLE search_run (
    search_id    TEXT NOT NULL PRIMARY KEY,
    case_id      TEXT NOT NULL,
    status       TEXT NOT NULL,
    problem      TEXT NULL,
    job_id       TEXT NOT NULL,
    requested_at TEXT NOT NULL,
    completed_at TEXT NULL,
    write_intent TEXT NULL,
    run_json     TEXT NOT NULL,
    CONSTRAINT fk_search_case FOREIGN KEY (case_id) REFERENCES aml_case (case_id)
);
CREATE INDEX ix_search_job ON search_run (job_id);
CREATE INDEX ix_search_case ON search_run (case_id, requested_at, search_id);

CREATE TABLE judgment_lookup_run (
    lookup_id    TEXT NOT NULL PRIMARY KEY,
    case_id      TEXT NOT NULL,
    status       TEXT NOT NULL,
    problem      TEXT NULL,
    job_id       TEXT NOT NULL,
    requested_at TEXT NOT NULL,
    completed_at TEXT NULL,
    run_json     TEXT NOT NULL,
    CONSTRAINT fk_judgment_lookup_case FOREIGN KEY (case_id) REFERENCES aml_case (case_id)
);
CREATE INDEX ix_judgment_lookup_job ON judgment_lookup_run (job_id);
CREATE INDEX ix_judgment_lookup_case ON judgment_lookup_run (case_id, requested_at, lookup_id);

PRAGMA user_version = 20;
