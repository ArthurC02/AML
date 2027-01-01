# Designed or allowed, not built

No code holds these. Do not build one without the user's word, and do not write a document as if it existed. What waits on an answer is in [questions](questions.md), the work on models in [model work](model-work.md), the architecture's gaps in [architecture](architecture.md).

## Reading and identity

- Field values cleaned with length-changing operations, kept as raw and normalised pairs; one definition of a sentence end and of a line end. Both change decisions, so a measurement comes first.
- "A value that cannot inform its field is the field not filled in" is ruled for every field and built only for the nationality that gives the tax field's jurisdiction.
- Three reliabilities of the scoring rule, because the product records none of the facts: a press release 0.8, a court judgment 1.0 (it counts as news, 0.6), a value a model read 0. Points for an address in the same period wait for an address that carries one.
- An anonymised form (王姓男子) as a candidate with NAME `PARTIAL`; a masked judgment name matched by its visible characters at the same positions and length.
- Persons that a page's assessment lists and the rules did not read, as candidates: about three names in ten are not parties.

## Pages and search

- The publisher and kind of a page (`publisher`, `kind`), `masked`, an event's court and case number, a fact's `quote` beside its place.
- `contentHash` of the main text after the reading fold, so that one article under two URLs is one.
- Risk categories of a page's person from the offences read; counting independent sources of one claim across pages.
- Highlights of a search as a few key points and one sentence for the rest; complaints counted in windows of three days; both in the Case report (user's request).
- Following a list Profile's names, aliases and source URLs to the web (allowed).
- Removing a kept page and its facts on request; a check of quotes against the original apart from the extraction.

## Platform

- What replaces the in-memory person index past about 2,000,000 `name_key` rows. Candidate: Firestore keyed by an HMAC of the name key, the secret in Secret Manager; how its writes stay whole with the fact store's transaction is open.
- "Current" views over the fact tables; a policy tag on the columns with persons' data; a retention for the BigQuery facts.
- A second database. Chinese and Vietnamese names need `nvarchar` on SQL Server, ids stay text, the tests under `tests/Aml.Tests/Integration/` pass on it, and the optimistic job claim may need `UPDLOCK, READPAST` or `FOR UPDATE SKIP LOCKED`.
- A pinned version of the hosted language model in the lineage; tamper-evident audit events; a test that a re-score of stored revisions is identical.

## Assumed until measured

- `StageModels:LlmConcurrency` against the hosted account's rate limit; the truncation floor of `LlmChat` against the real token ratio; every size and threshold under `deploy/`; the 30 s mount limit against the models' size.
- The stage reader's input and the news models' asking rules on labelled news not used to choose them; the combination of several news items.
- How often the lookup's narrowing by birth year is wrong; how often ordinary media states an age in a closed form.
- First deployment: which token header Cloud Run hands on (before a second caller), whether the load balancer lets a quiet stream last 300 s, whether `roles/bigquery.jobUser` may read its own jobs, who sees query parameters in BigQuery's job history.
