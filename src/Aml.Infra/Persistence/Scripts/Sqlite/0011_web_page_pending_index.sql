-- The job worker's upkeep (Page.StrandedPages) runs every round: a partial index over the PENDING pages alone holding
-- every column it reads, so it reads no page row (nor a long text column). An index only; no stored record changes shape
-- (PRAGMA user_version stays).
CREATE INDEX ix_web_page_pending ON web_page (requested_at, job_id, page_id) WHERE status = 'PENDING';
