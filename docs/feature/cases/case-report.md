# Case report

How one revision is restated as the answers P01 to P42 of the bank's KYC PoC scoring workbook. The code starts at `CaseReport.Of` (`Core/Cases/Report/`), which knows no format; a sink (`ICaseReportSink`) writes it, today `Infra/Cases/Report/Xlsx/XlsxReportSink`.
It depends on [case and explanation](../../domain/case-and-explanation.md); the questions' words and layout are in `ReviewSheetWords`.

## What it holds

- The report restates the stored revision and adds nothing. A `CandidatePage` for each alert holds blocks A to E (A and D the nine fields, B a news item, C a source, E the pair's judgement); the overview holds block F, the same judgement for the whole Case.
- Block A's rows are the alert's `comparison` rows, nine in the same order.
- In block C a list source and the page read from the same address are one block that cites both.
- It holds names, dates of birth, masked document numbers, compared values and source titles, in one form only.
- **Not in it**, but in the full JSON of the revision: the codes, the evidence score, every news event and model reading, the changes from the previous revision, lineage and quality.

## Answers

- **None is empty**: what a source does not hold is said (名單未記載), and nothing is inferred to fill it. Codes are written in words.
- What a run did not check is said in P34, P39 and P42. P34 also says when only the news models read the page's person.
- **A value that could not be read** is not the same as one not recorded: P04, P05 and the comparison say 無法判讀 and treat it as not filled in.
- **The comparison (P23–P31)**: an age, birth date or gender the list lacks and the news states differently from the customer's is 不一致, named as the news' value.
- **Death and record status (P33)**: it says when the list records the person's death, with its date, and when the record's 狀態 is not Active. Both are shown for the reviewer; the status decides nothing.
- **Evidence against (P35, P40)** is the conflicting evidence, else the reason of a NO_MATCH, else what the news states otherwise (age, birth date, gender).
- **The gist (P12)** is short: the list person's events in fixed phrases, those whose person is not settled marked as such, and the one quoted sentence that holds most of them, without its dateline. The other sentences are in P14 and P19. Events to be checked are told together for each [passage](../public-text-reading/news-digest.md#passages-for-the-reviewer) they are read in, so that it is opened once. With more than one passage a line says where in the article each stands (原文第 1–60 字, counted from 1), and passages that tell the same share the line; events without a place are told together for each sentence, with it, and a sentence that stands more than once is told with the number of places.
- **Whose an event is (P12, P13)**, with the news models configured: an event the rules could give nobody stays to be checked and carries the model's suggestion when the model reads the same step for the list person in the same sentence. It is never told as the person's. The rule is [whose event](../public-text-reading/news-model-reading.md#whose-event).
- **Sums (P13)**: a sum the article ties to a gain (詐得, 騙取, 侵占, 犯罪所得 … with an amount in the same clause) is quoted beside the parties and assigned to nobody; one that was confiscated or seized is the event's own amount. An amount is read with its currency before or after it (新台幣800萬, 800萬人民幣) and whole (1億2千萬元).
- **Two states of one procedure (P13)**, with the news models configured: a line for each procedure (arrest, indictment, detention, bail, conviction) of the list person for which the model read more than one state, requested, stated or denied, each with its sentence (user ruling).
  - These sentences are listed in P19 and counted in P22, as every sentence the report quotes.
  - A request and its later approval can both be true, so nothing is called wrong, removed or decided by it. Persons the model keeps apart are never joined, and a person who is not the list's gets no line.
- **Reliability (P21)**: what is no advertisement, scam forum or similar junk counts as reliable, as the bank's own workbook notes it. Forums, social networks and blogs are known by a list of hosts, or by the medium's name where no address is given (`SourceAnswers`), and are called not reliable; the list is ours.
  - Whether a page is an advertisement is left to the reviewer, and a source with neither medium nor address is undetermined.
  - The answer weighs nothing: no rule or score reads it.
- **One event of several reports (P39)** ([rule](../../domain/case-and-explanation.md#the-news-digest)): named once, with why it is taken to be one, and every page and source `[S#]` that tells it, so that the reviewer does not weigh the same event twice (`explanation.sharedEvents`).
- **A source never checked** that the revision itself does not record (`CaseProgress.NotRecordedIn`) is said with its reason in P39, and in P42 as left to be checked by hand; in the report of the latest revision only.
- A revision other than the effective one, and a Case still `RUNNING`, say so beside the case number in 案件總覽.

## The xlsx sink

- It uses the standard library alone. 人工修正答案, 人工判分 and the manager's mark stay empty, for the reviewers to fill.
- The scores are formulas: each page keeps its subtotals in hidden columns and 案件總覽 adds them with a sum across the sheets, so a formula does not grow with the number of candidates. The candidate sheets must therefore stay next to each other.
- An answer is a text cell, never a formula. Characters XML cannot carry are dropped, text over 32,767 characters is cut with a note, and literal `_xHHHH_` text is then escaped.
- The same revision gives the same bytes on the same .NET runtime while the effective revision stays.
- Known limits: the file opens in Excel's Protected View; text that looks like a formula (`=`, `+`, `-`, `@` first) can run as one once saved as CSV and reopened; cells are inline strings, which a reader that supports only shared strings may fail on.

## How it is sent

- It is written in memory before the response starts, so that a failure while building it is a `500` problem, not a cut file, and because `ZipArchive` writes synchronously, which ASP.NET Core forbids on the response body. A Case large enough for the copy to matter would stream from a temporary file instead.
- A concurrency limit (`Api:ReportConcurrency`, `Api:ReportQueue`) answers `429` before the Case is read. It is per instance, not per user, and bounds the database reads and memory a burst takes.
- Each report issued is logged with its Case and revision, never its content, before the transfer, so the entry does not prove the file arrived.
- When a deployment adds compression, output caching or CORS: leave the report out of compression (compressing a response that holds secrets over HTTPS invites BREACH) and out of output caching, which ignores `no-store`; a browser client on another origin reads the file name only if CORS exposes `Content-Disposition`.
