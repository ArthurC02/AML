-- A batch's items in page order (Batch.ListItems: WHERE batch_id, ORDER BY created_at, job_id), so a page reads its rows
-- from the index instead of sorting the whole batch. An index only; no stored record changes shape (PRAGMA user_version stays).
CREATE INDEX ix_job_batch_order ON job (batch_id, created_at, job_id);
