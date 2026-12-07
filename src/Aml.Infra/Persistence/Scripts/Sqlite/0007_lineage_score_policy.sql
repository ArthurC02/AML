-- The scoring rule's policy version the explanation's evidence score was built with
-- (docs/feature/scoring-rule.md#explanation). An added column only, NULL on a revision stored before it;
-- no stored record changes shape (PRAGMA user_version stays).
ALTER TABLE analysis_lineage ADD COLUMN score_policy_version TEXT NULL;
