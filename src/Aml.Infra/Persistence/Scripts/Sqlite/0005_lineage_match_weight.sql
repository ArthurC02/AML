-- The match weight's parameter set version the identity decision ran with
-- (docs/feature/identity-adjudication.md#calibration-weight). An added column only, NULL on a revision stored before it;
-- no stored record changes shape (PRAGMA user_version stays).
ALTER TABLE analysis_lineage ADD COLUMN match_weight_parameters TEXT NULL;
