# Court judgments

How the platform collects court judgments from the Judicial Yuan's open data, when a day counts as covered, and how a Case looks its customer up in them.
Code starts at `JudgmentCollector` and `JudgmentSettling` (`Services/PublicTextReading/Judgments`), `JudgmentApi` (`Infra/PublicTextReading/JudicialYuan`) and `CaseLookupJob` (`Services/Cases/CaseJobs`).
Rules: [source admission](../../domain/source-admission.md) (what a lookup may add and take away) and [judgment coverage](../../domain/contexts-and-boundaries.md#terms). Schedule, queue and secrets: [the platform on GCP](../platform/on-gcp.md).

## The source

The interface is 司法院裁判書開放 API 規格說明 (`https://opendata.judicial.gov.tw/api/Newses/42/file`). No account exists, so the adapter has never asked it.

- **Hours.** The service answers from 00:00 to 06:00 in Taipei. The adapter asks from 00:05 to 05:55 only; else nothing is sent and the outcome is `JUDGMENT_SOURCE_CLOSED`.
- **Account.** A token is good for six hours and kept for five and a half; all who need one wait for one request, and a refused token is replaced once.
- `Judgments:User` and `Judgments:Password` come from a secret store and appear in no message, log or span. Which service account reads which secret is held by `deploy/cloud/tests/access.sh`.
- When `Auth` refuses the account, or the source a token just given, the process does not ask again for an hour (`JudgmentApi.RefusedFor`): every queued judgment would else try a wrong password, and the source may lock the account. After a change of password: [deploy/README.md](../../../deploy/README.md).
- **Id** (`JudgmentId`): six comma parts, the first being the court's three letters and the kind's letter (`V` civil, `M` criminal, `A` administrative, `P` disciplinary, `C` constitutional).
- **Changes.** `JList` lists the ids added, changed or withdrawn on the day seven days before it is asked. A changed judgment is read again over what was held.
- A day the list lacks may not be built yet: it is asked for again each run of the night, and counts as a day without changes only once an answer lists a later day.
- **One judgment.** `JDoc` gives the text, title and date. The text is read into [persons](page-reading.md#persons) as a page's, dated by the judgment's own date. The PDF and attachments are not read, and no language model is asked.
- **Withdrawn.** For an id no longer published `JDoc` answers `查無資料`, and the specification requires what was fetched to be deleted. The judgment is `REFUSED` with `JUDGMENT_WITHDRAWN`; its facts are removed first ([fact store](../platform/fact-store.md)), then its document. Published again, it is collected again.
- The web address of a judgment is composed from its id for a person to open, and never fetched.

What the specification does not say, to check with the first account:

- whether `JList` gives one day or several (either is read), and whether it lists a day without changes;
- whether wrong passwords lock the account, and for how long;
- what is answered outside the hours, and the HTTP status of an error (the text is read whatever the status);
- whether requests are limited, and whether a second `Auth` ends the first token.

## Collection

`POST /internal/collection`, for the scheduler alone. No customer, Case or query has a part in it.

- A run submits the day's ids of the configured kinds and courts, in the ids' order, 200 a part, waiting for no fetch, and stores after each part how far it came. A run cut off is gone on with by the next, one repeated submits nothing twice, and of two at once one stops.
- It ends after 4 minutes (`JudgmentCollector.Budget`). The answer is always `200`, with counts and the problem that stopped it; no id is in it or in a log.
- `Judgments:Kinds` defaults to criminal, `Judgments:Courts` to every court. Changing either begins the coverage anew, because the old one says nothing of the new scope; what was collected stays.
- Without `Judgments:User` and `Judgments:Password` the host starts and a run answers `JUDGMENT_SOURCE_NOT_CONFIGURED`. One without the other, or a value of another shape, stops the start.

### When a day is covered

`JudgmentSettling` looks at each judgment submitted and not yet settled:

- One still waiting, its facts included, holds its day and every later one, so a person in a judgment not read yet is never answered as absent within the coverage.
- One read, or withdrawn and gone, is settled.
- One given up (`FAILED` or `REFUSED`) lets its day be covered and is counted in `notRead` until it is read. It is submitted again a day later, at most three times (`MostAgain`) and at most 200 a run; after that only when its source lists it changed.
- One still waiting after eight days (`WaitedFor`) no longer holds its day and is counted too: a judgment's fetch fails after seven, so what is left is facts BigQuery keeps refusing.
- An id that cannot be parsed is counted as long as its day is covered, whatever its kind and court, which it does not tell.
- The progress is stored before judgments are submitted again, so a stop between the two costs one of the three tries and never passes the bound.

### What the collection does not do

- A covered day can miss judgments: `notRead` says how many, not which, and above zero makes every lookup incomplete.
- Coverage runs a night behind at best, eight days at worst.
- It begins at the first run. The list goes back one day only, so there is no history, and after a day on which no run succeeded the coverage begins anew. The monthly archives are not read.
- The text is read as given: a name the source broke across a line is not found. A masked name gives no key, so no lookup finds that person.

## The judgment lookup of a Case

The job `LOOK_UP_JUDGMENTS` (`CaseLookupJob`), on a bank host with `Platform:Url`. Only the Case's workflow starts one ([jobs](../cases/jobs.md)); `getLookup` returns the run.

**What is sent** (`JudgmentQuery`):

- The subject's names as screened, and the birth year only when the birth date is a real date known to the day.
- A masked name, or one past the bounds of `LookupPersonsRequest`, is not sent and makes the lookup incomplete (`NAME_NOT_SENT`); with no name left nothing is sent.
- Of a legal person nothing is sent, and the run is `NOT_SUPPORTED`.

**Following the answers** (`PlatformJudgmentLookup`):

- It follows `nextPageToken` until an answer has none, or `JudgmentLookup:MaxJudgments` judgments the Case does not hold are found. Which ones the Case holds is not sent; one listed again does not count, so a further lookup takes the next ones with no position kept between the two.
- The whole is complete when the last answer is, no answer names a cause other than `MORE_PAGES`, and no judgment was left out by the bound.
- The coverage is that of the answer with the earliest `indexReadAt`; `leftOut` is the sum, an upper bound.
- A token answered twice, a missing or contradictory value, or a document that is no read judgment under its own id refuses the whole lookup.

**Into the Case**, through [the shared re-analysis](received-url.md#the-shared-re-analysis):

- Each judgment found is read by `getDocuments` and kept as `裁判書_<documentId>.json`, the result as `裁判書查詢.json`; no client can send either.
- One found and not readable now makes the lookup incomplete (`DOCUMENT_NOT_READ`). It is listed `pinned: false`, or `true` when the Case holds it, whose text stays.
- The judgments the Case already holds are asked for in the same read, of a legal person's Case too. One the platform no longer has leaves the new revision's input; a read that fails fails the attempt and removes nothing.
- A lookup that comes to what the Case already holds writes no revision, a later `indexReadAt` or last day covered being no difference. So the days a revision states are those of the lookup that last wrote one; the latest run's own are in the Case summary.
- A judgment's persons and firms are compared as a page's, with keys `JY:…` and mode `SOURCE_JUDGMENT`. No decision rule differs, and no reader sees it called a web page.
- What was not checked, the days, kinds and courts covered, `notRead` and `leftOut` are in `result.judgmentLookup` and in one sentence of the conclusion, the explanation and the report (`NotCheckedWords`).

**Retries:**

- The result names its lookup, so an attempt that wrote the revision and ended before saving the run is found among the later revisions and not repeated. The run is saved only while its job holds the lease.
- A platform that cannot be used is waited for, no attempt spent. Past the wait the Case says `PLATFORM_NOT_ANSWERING` and goes on, unless it holds an earlier lookup: that one stands, and the run is retried under `Batch:MaxAttempts`, then `FAILED`.
- A dead-lettered job leaves the run `FAILED`; a resume starts a new one.
- A platform run as one process has no `lookupPersons`: its `404` dead-letters the job.

**Limits:**

- Nothing asks for the judgments past `JudgmentLookup:MaxJudgments` by itself; the lookup says `MORE_PAGES`.
- Every lookup starts from the platform's first answer and reads every judgment held again, bounded by `Batch:Timeout` alone. A name whose answers do not pass within it leaves the run `FAILED` (`TIMEOUT`) and gets no further.
- `judgment_lookup_run` holds no name and no birth year; neither does the job, a log line, a URL or a span.
