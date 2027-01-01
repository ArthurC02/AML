# The Fact Store

How the facts of kept pages are written to and removed from BigQuery, and what a reader of the tables may rely on.
Code: `Infra/PublicTextReading/GoogleCloud/Facts` behind `Services/Ports/IFactStore`; the caller is `DocumentWork` ([the task](page-store.md#the-task)).
As one process the platform has no fact store: its pages stay in its own SQLite file.

## Tables

`document` (a fetched version), `extraction` (a reading of one), `person`, `event`, `name_key` and `tombstone` (a removed document, when its withdrawal was fetched and why). `FactTables` states each column with the value it takes, `deploy/cloud/facts.tf` its type and mode; `FactTableSchemaTests` holds the two equal. What neither says:

- **Public data only**, and nothing of a request. **Nothing written is changed**: a new reading is new rows under a new `extraction_id`, and only a removal deletes.
- **A reading is complete exactly when its `extraction` row exists.** A reader joins `person` and `event` to `extraction` by `extraction_id` and never reads them alone. No view says which extraction of a document is current.
- An enum is a `STRING` holding its code. A date known only to its precision is a `STRING` in ISO form at that precision, never a `DATE`, which would invent a month or a day.
- `REQUIRED` only for keys, the row's own time and a value the code never leaves out. Nothing has a default: a value not read stays null. A `REPEATED` column cannot be null, so a list not read and an empty list are both empty.
- A query of a partitioned table must name the days it reads (`require_partition_filter`), so none scans a whole table by accident.
- `extraction_id` is `<document_key>@<read_at>`, the instant in UTC to the microsecond. `schema_version` is the shape of these rows; the wire has no such field.
- A column exists only for a value the code holds, and comes with that value.
- A page `REFUSED` or `FAILED` is a `document` row only; a `PENDING` one is refused.
- **Names of people in public documents are personal data**: only the processing services' identities reach the tables. The columns a policy tag would restrict further are `person`'s `name`, `forms`, `stated_age`, `stated_birth_dates`, `stated_gender`, `identifiers`, `residence` and `occupation`, and `name_key.name_key`.
- **`name_key` is derived**, in the reading's own transaction, and is what the [index](person-lookup.md#the-index) loads. It finds the page and holds nothing of its persons, so no row goes on leaving somebody out after a rule, a reader or the page has changed. `PersonKeys.Of` makes the keys of a page's names and of a lookup's, so that two names share one exactly where the bank compares them as EXACT: **a change to that comparison needs the table written anew.**

## Writing a reading

`BigQueryFactStore` starts one query job under an id it chooses, holding one multi-statement transaction: an `INSERT … SELECT` a table, its rows a JSON array in a query parameter. It then polls the job until it ends.

- **Whole or not there.** An error before the commit rolls every table back. Rows over 4 MB of JSON go in several jobs, one after another (a request may be 10 MB, and escaping can double them), the extraction's row in the last.
- **A repeat adds nothing.** Each insert skips a row whose number or key the partition already holds for that document; a `name_key` row, whose table has no partition, is skipped when the document has that key from any reading; a fetched version read again adds no second `document` row.
- **One job at a time, and every delivery a real attempt.** BigQuery refuses an id used before and keeps the job for six months, so a part has a series of ids, `facts-<hash>-1`, `-2` and on. A delivery walks it from 1: failed, look at the next; none, start it; running, follow it; done, nothing to do. So two deliveries at once share a job.
- **A job done counts as written for as long as BigQuery keeps it**, whatever became of its rows: after a removal the same reading appended again would not be written again; a document read anew has another id, and is.
- **Still possible**: rows written twice, where two versions of the code side by side split them otherwise and run in the same moment, or where a job has left the history while another runs, six months on.
- **A failure** is a `GoogleApiException` that quotes nothing: a job with an `errorResult` (its `errors` alone can be warnings), an answer that cannot be read, a job not ended in 10 minutes (`jobTimeoutMs` is best effort; one that runs on is followed by the next delivery). `DocumentWork` treats every one alike: try again. That holds for a transaction conflict too: a transaction that deletes locks the whole table, and BigQuery cancels a conflicting one instead of queueing it.
- The reading's instant is a constant in the SQL and not a parameter, because only then does BigQuery read one partition. No other value of a row is in the SQL.
- A lone surrogate is written as U+FFFD.

## A removal

Only a judgment its source withdrew is removed; a takedown of a page is not built. One transaction deletes the document's rows of the other five tables and writes a tombstone; then the document's object goes. A lookup's index leaves out what has a tombstone.

- **Of readings and removals the one made last holds, in whatever order they reach the store.** A reading adds nothing over a tombstone whose `removed_at` is at or after its `read_at`; a removal does nothing once the document has a later fetch. So a worker that stood still cannot bring a withdrawn judgment back, and a judgment published again comes back by its next reading, which deletes the tombstone in its own transaction.
- **The instants** are the ends of fetches by the clock of the instance that made them; each is kept at least a microsecond after the page's fetch before it, so clocks that differ do not reorder them.
- **Two transactions at the same moment do not see each other**, and to BigQuery an `INSERT` and a `DELETE` do not conflict: a late reading's rows can stay beside the tombstone, found by no lookup but not deleted, or a new reading be hidden by a late removal until the next one.
- A tombstone is deleted only inside an `IF EXISTS`, because a `DELETE` that removes nothing still conflicts with another document's transaction.
- **Known limit:** a job keeps its query parameters in BigQuery's job history for six months, and a removal does not reach it. It is public data and no customer's.

## Why an insert in a transaction

| Rejected | Because |
|---|---|
| `tabledata.insertAll`, or the Storage Write API over REST | a repeat is caught for a minute at best effort, each table lands apart, and rows cannot be changed for 30 minutes, so a removal soon after fails |
| `jobs.query` | its `requestId` holds for 15 minutes, and what a repeat of a failed request gets is not said |
| a load job a table | each table lands apart; 1,500 jobs a day a table, so 1,500 readings |
| Storage Write API over gRPC | each table lands apart; needs a client library or a gRPC stack, which is not added |

The chosen way reads its own tables at every write, the unpartitioned `name_key` whole, so its cost grows with that table; and it is limited to 25 statements in 10 s a table.
