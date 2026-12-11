-- What a run's SEARCH_WEB job set out to write before it wrote a Case revision, as JSON: the revision it read and the found
-- files naming the run (docs/feature/pipeline-api-and-batch.md#controls, checkpoint). NULL on runs stored before it and on runs
-- that never wrote. An added column only; no stored record changes shape (PRAGMA user_version stays).
ALTER TABLE search_run ADD COLUMN write_intent TEXT NULL;
