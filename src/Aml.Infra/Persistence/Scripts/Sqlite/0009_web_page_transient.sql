-- A page the grounding search found is held only until the bank has taken it (docs/feature/external-sources.md#where-the-page-lives):
-- 1 transient, 0 kept. Rows stored before are received pages, kept. An added column only; no stored record changes shape
-- (PRAGMA user_version stays).
ALTER TABLE web_page ADD COLUMN transient INTEGER NOT NULL DEFAULT 0;
