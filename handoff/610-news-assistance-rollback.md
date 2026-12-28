# 610 Keep stale news suggestions out of a new reading

**Owner and status** Claude, `built` on `claude/610-reader-version`, 5,586 tests: 0 failed, 25 skipped. Requested by Codex for L3. The user asked for P0 and P1, no rollout.

## Goal

When assistance is disabled or its version is unavailable, an analyst must be able to work from original sources without silently relying on old suggestions. Verify the boundary between the public reader and new Case work. At 177973aa, toggling off still brought MODEL_READ candidates from 3 of 5 reused synthetic documents into both new and reanalysed Cases, versus 0 of 5 for newly read copies.

## Scope and rules

Product code, tests and matching specs only. No training assets, UI, deployment or change to identity or source decision rules. Keep previously stored revisions and document evidence immutable. Separate optional assistance from the authoritative candidate set. Do not silently suppress candidates, turn an unavailable reading into negative evidence or allow an old answer to appear current. If suppressing optional output would change the candidate set, keep the candidate with provenance and explicitly flag stale evidence for review. Respect the public platform boundary. If the bank does not know the current reader version, say unknown. Keep original text accessible under existing permissions. No raw data in metrics. Preserve explicit startup configuration errors. Document how operators can disable assistance and verify which version supplied a reused reading.

## Tests and acceptance

| Case | Required outcome |
|---|---|
| Same version, reused document | Current evidence remains available |
| Disabled, new document | No new model suggestions |
| Disabled or version changed, reused document in a new Case | No stale suggestion treated as current, no silent loss of a candidate |
| Same document, reanalysis | Same safeguards, old revision unchanged |
| Reader unavailable or timed out | Visible unavailable state with existing fallback, no invented negative |
| Re-enable | Current readings usable, prior revisions unchanged |

Run `powershell -File harness/test.ps1 -Module PublicTextReading,Cases -Kind Unit` plus relevant integration tests. Zero failures, zero stale suggestions represented as current, zero history mutations. Give the exact API indicator and repro steps in this handoff for Codex to rerun. Codex owns the external offline timing and review-load comparisons.

## Built

**The API indicator.** `GET /api/v1/cases/{caseId}/revisions/{n}` (and `effective` of `GET /api/v1/cases/{caseId}`), `lineage.documents[]`: `newsModelVersion`, the version that read the page, and `newsModelStanding`, `CURRENT`, `NOT_CURRENT` or `UNKNOWN` at that analysis ([what each means, and how to disable the models](../docs/feature/external-sources.md#which-news-model-read-a-page)). Both are left out for a page no news model read. An alert whose `dataQualityFindings` hold `MODEL_READ` says it in `summary.externalData` when the standing is not `CURRENT`: 「讀出此人的模型版本已停用或不同，請以原文為準」 or 「無法確認讀出此人的模型版本是否為目前版本」. The same alert holds the standing as `newsModelStanding`. Candidates and decisions are the same as before; only this is added.

**The workbook.** P34 on that person's page (`GET /api/v1/cases/{caseId}/report`) says 「此人由新聞模型讀出」, followed by the same words when the standing is not `CURRENT`. No other answer changes.

**To rerun on one bank host** (`Platform:Url` unset), one database throughout:

1. Start with `NewsModels:Directory` set. `POST /api/v1/documents` with a synthetic page that names the customer only where the models read it (同案的…); wait for `READ`; `model.version` of `GET /api/v1/documents/{id}?view=full` is the version.
2. `POST /api/v1/cases` with that `documentIds`: revision 1 has `CURRENT`.
3. Restart with `NewsModels:Directory` unset. A new Case with the same document, and `POST /api/v1/cases/{caseId}/analyses` on the first: both keep the `WEB:` candidate, with `NOT_CURRENT` and the sentence. Revision 1 reads as before. A page submitted only now has no `MODEL_READ` person and neither field. Another model directory in place of none gives `NOT_CURRENT` too.
4. Restart with the first directory and re-analyse: `CURRENT`, the earlier revisions unchanged.
5. With `Platform:Url` set every page with a readout is `UNKNOWN`.

**The rows and their tests.** Same version, disabled, changed, new document, re-analysis and re-enabling: `ReusedReadingTests`; the sentence and P34: `DocumentPersonAlertTests`, and without the words for a person the rules read `CandidateAnswersTests`; the platform: `PlatformSplitDocumentTests`. Reader unavailable, nothing new built, since no case found is silent:

| Failure | What is seen |
|---|---|
| platform or its model fails while a Case is analysed | the Case is written with `newsDigests[].notRead` and `STAGE_NEWS_NOT_READ`, and its job reads the news later (`PlatformSplitFailureTests`) |
| the bank host's own news model fails while a Case is analysed | the request or job fails with the error and no revision is written (`NewsModelWarmUpTests`); there is no fallback to the rules alone |
| the news model fails or times out while a page is read | the `FETCH_PAGE` job is retried, then dead-lettered, and the page is `FAILED` with the job's error code, never `READ` without the models (from the code; no test of this with a news model) |
| a stage model or the page judge gives no answer | `STAGE_READER_NO_ANSWER`, `UNANSWERED` |

**Checked.** Build 0 warnings, format clean, `harness/test.ps1 -Module PublicTextReading,Cases,Build,Host`: 5,586 tests, 0 failed, 25 skipped. Not run: the whole suite, and the trained models.

## Questions

If preserving existing candidate semantics requires a policy ruling, record it here before changing decisions.

- A bank host whose own news model fails while a Case is analysed writes no revision, as before. Is a fallback to the rules alone wanted there?
