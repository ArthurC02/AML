-- The one-day bound of transient pages (Extraction.ExpireTransientPages) runs with every submit and release: a partial index
-- over the transient pages alone, so it reads none of the kept rows (nor their long text columns). An index only; no stored
-- record changes shape (PRAGMA user_version stays).
CREATE INDEX ix_web_page_transient ON web_page (requested_at) WHERE transient = 1;
