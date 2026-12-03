-- The name statistics and the configured numbers the direct name and birth match ran with
-- (docs/feature/identity-adjudication.md#direct-name-and-birth-match). An added column only, NULL on a revision stored
-- before it; no stored record changes shape (PRAGMA user_version stays).
ALTER TABLE analysis_lineage ADD COLUMN name_frequency_json TEXT NULL; -- one entry per country: country, source, factor, limit
