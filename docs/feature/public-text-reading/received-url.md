# Received URL

How a URL a Case names becomes a page of that Case: the page's fetch job, the job that waits for it, the files it is pinned as, its persons and firms as candidates, and the assessment of a page.
Code starts at `CaseDocumentsService` (`Services/Cases/CaseJobs`) for the Case and `DocumentReceiver` (`Services/PublicTextReading/Documents`) for the page.
Rules: [source admission](../../domain/source-admission.md) (what a received URL is exempt from, whose news a page is, who is a candidate). How a page is fetched and read: [page reading](page-reading.md).

## The page

- The bank's API takes a URL only as a Case's `pageUrls`. The platform's `readUrls` and `getDocuments` take URLs and page ids from the bank host.
- Whether a stored page is answered as it is or fetched again is the reuse rule of the [contract](../platform/contract.md), the same in both modes (`DocumentReceiver.Reused`).
- A page is marked `PENDING` first and its `FETCH_PAGE` job queued after, with no transaction between them; a page left `PENDING` without its job is queued by the upkeep (`QueueStrandedAsync`).
- The job's idempotency key is `FETCH_PAGE:{documentId}:{UTC date}`, and its id is derived from the key.

**The `FETCH_PAGE` job** (`PageFetcher`):

- A transient [problem](page-reading.md#page-problems) is retried under `Batch:MaxAttempts`; the last attempt stores the page `FAILED` and the job succeeds. A permanent one sets it `REFUSED` at once.
- A missing page assessment is retried (`STAGE_NO_ANSWER`); the last attempt stores it `UNANSWERED`.
- A job dead-lettered by any path stores its page `FAILED` with the job's code in the dead letter's transaction, so no page stays `PENDING` behind a dead job. The same URL is fetched again on a later day.
- Only the job the page is queued under stores its outcome, so a late earlier job never overwrites a newer fetch. That job's id is the store's (`DocumentUnderJob`), never the record's: no pinned file or platform document carries it.

## Where the page lives

The bank side takes pages through one port, `IPublicDocuments`.

- **One application** (`Platform:Url` unset): `DocumentReceiver` is the port; the bank host fetches, reads and keeps the page itself.
- **Platform mode** (`Platform:Url` set): `PlatformDocuments` is the port; the platform runs the same receiver, fetcher and job. The bank host composes no fetcher, writes no `document` row and dead-letters a `FETCH_PAGE` left from before the switch (`JOB_NOT_ON_THIS_HOST`).
- An unavailable platform leaves pages `PENDING` and the Case goes on. An answer that breaks the contract is a defect and fails the attempt. Either way nothing is pinned: every page is read to the end before any is.
- A page id that `IPublicDocuments.GetAllAsync` never yielded is `PENDING` only when the enumeration ended without an exception.
- A received URL is kept. A page only a grounding search submitted is held until the transient bound of the [contract](../platform/contract.md), and kept wins whichever came first. The Case uses its pinned copy, so its re-analyses go on after the bound.
- Everything after the pin is the bank's and the same in both modes, except the [standing of the news model](page-reading.md#which-news-model-read-a-page).

## A Case's URLs

- `pageUrls` holds up to 500 and is taken only whole: one broken URL, or too many, refuses the request and stores nothing (`PageUrls`).
- The source URLs of the Case's adverse-news Profiles are added, whatever their number (`CaseInput.NewsUrlsToRead`); the bound of 500 is the caller's. Left out are those of a Profile the list data alone excludes, unless another Profile shares the URL.
- A re-analysis with new files replaces the input: a page named neither in `pageUrls` nor by a Profile of the new files is not in the new revision.
- Whose news a page is, is never stored: `CaseInput.NewsOf` derives it from the Profiles' URLs and the pinned pages at every analysis. So does `DocumentOutcomes`, which marks `NOT_THE_ARTICLE` and a page behind a login; the page's file stays in the input for inspection.
- `EvidenceNewsOf` leaves out the pages that name no name of the Profile; only their digests are asked for (`digestOnly`).

**At once.** The `ANALYZE_CASE` job submits all URLs in one call and reads the pages as they stand, with no wait (`ReceiveAsync`).

- Each `READ` page is pinned, and every URL is named in `網頁網址.json` with its page's status and use. A page `REFUSED`, `FAILED` or gone is `DOCUMENT_NOT_READ`.
- When the platform is unavailable, every URL is `PENDING` with its `url` kept in `網頁網址.json`, so that the job can submit it. A re-analysis then takes a page from the Case's latest input when it is there.

**The job** `PIN_CASE_DOCUMENTS`. A revision that leaves a page `PENDING` or news not read is written with this job in one transaction (`RevisionInput.Next`), whoever writes it. The payload is the Case's id and the revision, no URL.

- It works for that revision alone: it ends without writing once the Case has a newer one, whose own job goes on.
- It waits up to `CaseDocuments:DocumentWaitSeconds` for the first 500 pages and not for the rest, and defers itself (`CASE_DOCUMENTS_PENDING`) while one is `PENDING` within `CaseDocuments:MaxWaitMinutes` of its `askedAt`.
- While the platform is unavailable it defers with `PLATFORM_UNAVAILABLE` within the same wait. Each attempt submits again the URLs that still have their `url`; submitting is idempotent.
- Then the `READ` pages are pinned and the Case is re-analysed as one new revision. A page still `PENDING` past the wait is `DOCUMENT_NOT_SETTLED`.
- News not read is read by the re-analysis itself. It is waited for as long as the pages beside it or, with none, from the time its revision was written.
- **Within the wait the job never writes news unread, not even at its last attempt.** Past it, one last attempt writes a revision whatever the platform answers: such news is `WAIT_OVER` in place of `PENDING`, and no further job is queued.
- The lookup and the search that follow take that news as given up. Only news whose content key is new is asked for and waited for: new or changed news, and undated news once the year of the analysis changes.

**What the caller sees**: the step `READ_NEWS` until the pages settle ([bank API](../cases/bank-api.md)), and each URL's outcome in `result.requestedDocuments`. A resume does not ask again for a page `REFUSED` or `FAILED`, and does for one `DOCUMENT_NOT_SETTLED`.

No log line or span holds a URL. The payload of an `ANALYZE_CASE` holds the `pageUrls` with the files until it succeeds.

## The shared re-analysis

`CaseDocumentReanalysis`, used by `PIN_CASE_DOCUMENTS`, `SEARCH_WEB` and `LOOK_UP_JUDGMENTS`.

- It reads the Case first and its latest input second. In that order, a revision written between takes this attempt's number and its write is refused (`INPUT_SUPERSEDED`) and deferred, never written over.
- It re-analyses once with the pages' files, or writes nothing when the input already holds them.
- What a page gave the Case is one code set, `DocumentOutcome`.

## Files in the Case

All are in `case_input`; the names are those of `DocumentSnapshots` and `CaseFiles`.

| File | Holds |
|---|---|
| `網頁_<documentId>.json` | a page the Case named, as read when it was pinned |
| `搜尋網頁_<documentId>.json` | a page a search run found, with that run's `searchId` |
| `裁判書_<documentId>.json` | a judgment a lookup found; gone from the next input once its source withdrew it |
| `網頁網址.json`, `網頁搜尋.json`, `裁判書查詢.json` | the URLs with status and use; the latest search; the latest lookup |

- Of one document one file is read (`OnePerDocument`): `裁判書_` before `網頁_` before `搜尋網頁_`.
- A pinned file holds no id of the job that fetched it, so the same reading is the same file in either mode.
- A re-analysis of the stored input uses the pinned text, never a refetch. A page fetched again is used only when a re-analysis names its URL again.
- `lineage.documents` names every page a revision used.

## Persons matched against the customer

- Every person on every pinned page that is no Profile's attached news (`CaseInput.ScreenedDocuments`) is compared and recorded in `result.documents[].persons[]`, candidate or not; none is dropped silently.
- Each candidate is an alert with `candidateRows` 0, the page's text as its attached news and the page's report date as the news's date ([values stated in news](../identity-adjudication/values-stated-in-news.md)). Identity, combination matrix and disposition are as for any alert.
- Its condition is `SourceConditions.FromDocument` ([list conditions](../../domain/list-conditions.md)). The stage of a web page's person is the vote made for this analysis; a judgment's person keeps the rules' stage of the fetch.
- An `UNKNOWN` condition carries `DOCUMENT_STAGE_NOT_READ` when no stage code says why. When the platform could not be asked it carries `STAGE_NEWS_NOT_READ`, as for attached news.
- In platform mode the persons of every pinned page that is no Profile's news go to `readText` for their digests, whether or not any is an alert ([what leaves](../../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case)).
- 證人 concludes nothing: a judgment calls a co-defendant who testifies one, and counting the word as non-suspect was measured to clear real defendants.
- Residual risk of the words that do conclude: a victim's word is weak where one person is complainant and defendant (互告); an official's, where a sitting official is indicted, or a former one is written without 前 (前臺北地檢署檢察官). Such a person is `NOT_HIT` unless read as convicted.

## Firms matched against the customer

The reading rules find no organisation, so a firm comes from the [page assessment](#page-assessment)'s `FIRM` parties, and only for a subject with `IsEntity`. Which subjects and what becomes an alert: [source admission](../../domain/source-admission.md).

- Every `FIRM` party is recorded in `result.documents[].firms[]`, candidate or not. The parties that agree are one candidate, the best agreement (`DocumentCandidates.OneCandidate`); the others name it in `sameAs`.
- A firm written only in a script no subject name has is not compared (`CROSS_SCRIPT`).
- The key ends in `-F<n>`, so it never collides with a person's `-<n>`.
- The Profile holds the agreeing names and nothing else. The page is its cited source, but no age, birth date, gender or identifier in the text is taken as the firm's, and no `readText` is asked for it.
- Identity is always REVIEW ([legal persons](../../domain/legal-persons.md)): a page can pass a scheme off under a known firm's name, and the model also lists firms that are no party.
- Its condition is `SourceConditions.FromPageAssessment` ([list conditions](../../domain/list-conditions.md)); the evidence score gives it 0.

## Page assessment

A language model judges a web page's text: its category, whether victims are organised, and the parties. Code: `PageAssessments` (Core), `PageAssessing` (Services), `LlmPageAssessor` (Infra). The categories, the tiers and what reads the assessment are the domain's: [source admission](../../domain/source-admission.md).

### When

- Every web page a fetch reads, received or found, is assessed from its text alone when the host has an assessor. A court judgment is not.
- A host without an assessor leaves `pageAssessment` absent, which is not `UNANSWERED`.
- With `StageModels:LlmUrl` it uses the stage reader's server, model and per-call timeout ([stage readers](stage-readers.md)); `StageModels:PageAssessment` `false` turns it off.
- `version` is the model and a hash of `page-assessment-prompt.txt`. A model name that makes it longer than `PageAssessments.MaxVersionLength`, the longest the bank reads back, stops the start.

### The answer

- The model answers category, organised and parties. The tier is computed by `PageAssessments.Tier`, never asked for.
- The text goes in its reading fold: whole up to 9,000 characters, else in pieces of 6,000 with 500 overlapping, the last one of up to 6,500 (`PageAssessments.Pieces`).
- The parties of every piece not `NONE` are joined, those not written in the text dropped, at most 30 kept.
- **A missing answer is not an error.** A call that fails, times out or cannot be read makes the page `UNANSWERED`, and no further piece is asked. The [`FETCH_PAGE` job](#the-page) retries it and stores `UNANSWERED` at its last attempt.
- A call may take the per-call timeout or the time to the job's deadline less 5 s (`PageAssessing.Margin`), whichever is less; under `BudgetedCalls.MinCall` none is made. So the last attempt stores the page rather than losing it to `TIMEOUT`.
- The log line and the metric `aml.page.assessment.calls` hold counts, codes and the page id, never the text or a name.
- Known limit: nothing counts sources across pages, so the domain's rule for a claim several independent sources carry is not applied.

### The page text is untrusted

- Every language-model prompt, the stage readers' included, is filled by `LlmChat.Fill`: a run of three or more `<` or `>` is broken with spaces, so a text cannot write the `<<<` and `>>>` that fence it, and a `{{…}}` in it is not filled again. The quote checks drop white space, so a quote of a broken run is still found.
- This prompt also starts every line of the page with `| ` and says before and after the text that such a line is never an instruction.
- Known limit: a page whose end claims the text above was only a sample, and gives another text to judge, still turns the answer to `NONE`. No wording or fence tried stops it, and a found page assessed `NONE` does not reach the Case.
