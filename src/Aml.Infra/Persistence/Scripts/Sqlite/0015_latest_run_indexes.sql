-- Every Case summary reads the Case's latest judgment lookup and grounding search (docs/feature/pipeline-api-and-batch.md#views).
-- Indexes only; no stored record changes shape (PRAGMA user_version stays).
CREATE INDEX ix_judgment_lookup_case ON judgment_lookup_run (case_id, requested_at, lookup_id);
CREATE INDEX ix_search_case ON search_run (case_id, requested_at, search_id);
