-- The transient bound counts from a page's latest request (docs/feature/platform-contract.md#transient-bound), which a second
-- search of a page already read changes and requested_at, the request its fetch belongs to, does not. The partial index of 0010
-- gives way to one over it. Kept pages leave it null. An added column only; no stored record changes shape (PRAGMA
-- user_version stays).
ALTER TABLE web_page ADD COLUMN last_requested_at TEXT NULL;
UPDATE web_page SET last_requested_at = requested_at WHERE transient = 1;
DROP INDEX ix_web_page_transient;
CREATE INDEX ix_web_page_last_request ON web_page (last_requested_at) WHERE transient = 1;
