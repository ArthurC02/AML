# Page reading

How a web page or PDF is fetched, cut to its main text, dated and read into persons. A page received by URL and a page a search found are read alike, by the `FETCH_PAGE` job.
Code starts at `PageFetcher` (`Services/PublicTextReading/Documents`), which calls `WebPages` (`Infra/PublicTextReading/Web`) and `DocumentReader`.
Neighbours: [received URL](received-url.md) (the job, and what a Case does with the page), [court judgments](court-judgments.md) (their own source, read into persons by the same code), [grounding search](../search/grounding-search.md).

## Fetching

### URL guard

`Infra/Net/UrlGuard`. A URL is untrusted input, and a fetch must never reach the bank's own network (SSRF).

- It runs before every request: each `robots.txt` request, each redirect hop, and each redirect link of the search provider.
- The URL must pass `PageUrl.Broken` (scheme, port, user info, host name, length).
- Every address the host resolves to must be public (`UrlGuard.IsPublic`), not just one. An IPv4 address inside IPv6 is judged as that IPv4 address; a host written as a number (`0x7f000001`, `127.1`) is the address it denotes.
- The IPv4 documentation ranges count as public on purpose: they route nowhere, and the tests' stub site uses one.
- The handler resolves again when it connects and connects only to checked addresses, so a name that changes its answer (DNS rebinding) is refused too.
- It uses no proxy, so the check sees the real destination, and keeps no cookies.
- A refusal is `URL_NOT_ALLOWED`; a name that resolves to nothing is `UNREACHABLE`.
- Known limit: the bank's own public ranges count as public, and there are no rules for an egress proxy.

### Canonical URL

`PageUrl.Canonical` is the page's key; `DocumentId` is its whole SHA-256 ([contract](../platform/contract.md)).

- It lower-cases scheme and host (punycode, no trailing dot) and drops the default port, the fragment, `utm_*` parameters and empty query parts.
- A canonical URL must be its own canonical URL; one that is not (a full-width slash in the host) is refused as holding no host name.
- A URL that starts with `/` is refused before it is parsed: on Unix `/a/b` parses as an absolute file URI, so the rule named would differ by platform.

### Crawling manners

- `robots.txt` follows RFC 9309 (`Robots`) for the token `AmlPoC-research`, and is used for 24 hours. A hostile file is bounded in bytes, lines and rules a group, and a rule cut by the bound counts as cut.
- A missing one (4xx other than 429, or a sixth redirect) allows everything. A failing one (5xx, 429, unreachable) means the site is not crawled now; the failure is not remembered.
- Between two requests to one site it waits 1 s, or the site's `Crawl-delay` if longer, taken as at most 60 s.
- It follows redirects itself, at most 5, each hop under the guard, `robots.txt` and delay of its own site.
- Every request carries a generic agent name and no contact details.
- Each request has 30 s from sending to the end of its body, the site's delay not counted. The timer is the fetcher's own and `HttpClient.Timeout` is infinite, because `HttpClient`'s limit ends at the headers and would leave a dripping body unbounded.
- Only HTML and PDF are read, up to `PoliteFetcher.MaxBytes`. The text of the `TOO_LARGE` problem in `ReadingCodes` names the number, and `ReadTextRequest.MaxBytes` of the platform's contract is a limit of its own. A main text longer than `ReadTextItem.MaxTextLength` is `TEXT_TOO_LONG` in both modes.
- The answer is never a silent null: the page, or the [problem](#page-problems) that stopped it.

### One process

- Politeness is per site: host and port, whatever the scheme. One fetcher serves the host and sends one request at a time to a site, read to its end before the next.
- A fetch holds one site at a time, so fetches that redirect across each other cannot block each other.
- Gates are taken in one order: the site's robots gate, the site's request gate (held only around one request and its reply), then the gate over the site table, never held while waiting for another.
- Past `PoliteFetcher.MaxHosts` sites, those no fetch uses and whose delay has passed are dropped.
- The state is the process's own. Without a bucket (`GoogleCloud:Bucket` unset), only one process may fetch.

### Among instances

With a bucket, a request that has waited out its process's delay also takes the site's turn (`ISiteTurns`, `BucketSiteTurns`), `robots.txt` requests and hops included.

- A site is one object, `sites/<SHA-256 of host and port>`, holding the last turn, the gap the next must keep, and a random id. The hash is unsalted, so who can list the bucket can check a guess; no log line names the site.
- A turn is reserved by writing under the generation read, then waited for. Nothing is locked; an instance that stops costs only its turn. The random id is needed because the bucket takes equal bytes for one write sent twice.
- The gap is the larger of what the last turn and this request ask for. A `robots.txt` request does not know the `Crawl-delay` yet, so it hands on the gap it finds.
- A turn is half a second long (`Slack`), since the write itself takes time; the next turn counts from its end. A turn that passed unused is given up and another taken.
- A turn more than 90 s away (`MaxWait`) is refused before anything is written. A lost or given-up turn is tried for 10 times (`Tries`).
- An object no instance can have written (unreadable, a gap over 90 s, a turn over 3 minutes ahead) is written over.
- **No turn, no request.** The fetch ends transient (`ROBOTS_UNAVAILABLE` or `UNREACHABLE`), also when the bucket is unavailable: falling back to the process's own delay would let every instance ask at the site's full rate. A 403 from the bucket is an error instead, since a missing right does not come back by waiting.
- Known limits: the gap runs from start to start, so a slow site may be answering one instance when another asks; clocks are the instances' own, so requests can be closer by as much as they differ.
- Known limit: at a `Crawl-delay` of 60 s one page fits an attempt (`Batch:Timeout`), so many pages of such a site submitted together end partly `FAILED`.
- Cost: one read and one write of the object a request.

### Page problems

Kind `DOCUMENT_PROBLEM`; the constants are `DocumentProblems`.

- Transient, asked again: `ROBOTS_UNAVAILABLE`, `UNREACHABLE`, and `HTTP_STATUS:<n>` for 408, 429 and 5xx. Every other one is permanent.
- A page whose job was dead-lettered holds the job's error code instead (kind `JOB_ERROR`).
- A host on a non-public address is not refused when the URL is received: the guard resolves names at the fetch, so the page is `REFUSED` then.

## Main text of a web page

`MainText` keeps the title and the main text, one line per block, after Readability and boilerpipe. Persons are read from the main text only, not the title, and every offset is into the stored main text.

- Hidden content goes first (`HiddenContent`, shared with the [HTML exports](../parties-and-lists/input-files.md)). Known limit: hiding by a stylesheet class is not seen.
- Then boilerplate goes (`Boilerplate`): elements that never hold content, and elements whose class or id holds a listed name as a whole token, so `shareholder-info` is not `share`.
- A header inside an `article` or `main` is the article's own: its text paragraphs stay.
- An element holding half the page's text or more may wrap the page (`no-sidebar`, `print-area`), so it stays, except comments, related articles and content-less elements that stand beside the article (`LargeBoilerplate`). Known limit: a large block named otherwise (`sidebar`) beside a shorter article still replaces it.
- The main text is the container whose paragraphs hold the most text and the least of it in links. Text in a `div` with `<br>` counts; a block more than half link text is dropped.
- A table row is one line; a line break in the source is a space, except in `<pre>`.
- **Court tables** (`CourtTables`): a table whose first column is 被告, with 宣告罪名 and 宣告刑, keeps each row's range and defendants for the event classifier ([news model reading](news-model-reading.md)). A row of several names and several outcomes, or with spanned columns, stays unassigned.
- All readers get the text through the reading fold ([text cleaning](../parties-and-lists/text-cleaning.md)), which keeps length, so ranges point at the same characters of the stored text.

### Decoding and bounds

- Order: byte order mark, UTF-8 where the bytes are valid UTF-8, the `Content-Type` charset, the meta charset.
- The header's charset is passed over when it is unknown, when it is a single-byte one and the page names its own (any bytes decode by `iso-8859-1`), or when most non-ASCII text does not decode by it.
- A text with more than 5% U+FFFD did not decode and is `NO_MAIN_TEXT`; so is a page nested deeper than 256 levels.
- A body beginning with `%PDF-` is a PDF whatever its media type says.
- A parse has 5 s of the thread's processor time, never elapsed time, so a page reads the same on a busy machine (`PARSE_OVER_BUDGET`).
- A page uploaded as a Case file is decoded otherwise ([input files](../parties-and-lists/input-files.md)).

## PDF text

`PdfText` reads the text in content order (PdfPig); the prosecutors' offices publish their releases only as PDF.

- A page number at a page's first or last line goes, and so does any line found on at least half the pages of a document of two or more. The letterhead of a one-page document stays.
- `Unwrap` then joins wrapped lines: only a full line that does not end a sentence, and never into a list item. Chinese and a number split across lines (新臺幣1 / 00萬元) join without a space.
- A PDF over 200 pages or 2,000,000 characters, unreadable or encrypted, is `PDF_REFUSED`.
- Known limits: PdfPig cannot be stopped inside a page, so the parse budget is checked before each page and only the 10 MB cap bounds one page; fonts without a character map yield no usable text; columns are not told apart, so a name can stand beside another person's step.

## Publication date

`PublishedDates` sets `publishedOn` and `publishedOnSource`. The forms, labels and skips are its patterns and `OtherArticles`.

- A date is read only where a page reliably states it: structured metadata, a publication label (`發布日期：`) in a short element of its own, or the head of the main text (the only place for a PDF). A date in a sentence is not read.
- Another article's date (a list item, a related article's card) and another label (`預定發布日期`) are not read.
- Every date found must agree at its precision; the most precise is kept.
- `MISSING`: none is found; two disagree; one found does not parse, never read as a coarser date; one element holds both a publication and an update label; or the date is after the fetch or before 1990. The fetch time only bounds the date and never stands in for it.
- The page is untrusted: each value is cut before matching, and no pattern nests a repetition.
- `DC.Date` is not read: it is often years before the publication date.

**Update date.** Only when the page states no publication date at all does its update date stand in, as `UPDATE_DATE`.

- It is shown and is never a report date (`DocumentRecord.ReportedOn`), since it can be long after publication and would make a stated age look too young. A stated age on such a page is not compared ([stated values](../../domain/stated-values.md)).
- The explanation says so beside the page.

**Report date.** The page's relative dates (昨日, 去年) resolve against it; without one they stay null.

- A written year more than one after the report year is taken as misread. Without a report date the bound is the fetch year in the stored record and the analysis year in the Case's digest, so on such a page the two can differ.

## Persons

`DocumentReadings` (`Core/PublicTextReading/Documents/DocumentReading.cs`) reads every person the text names, by the rules of the [news digest](news-digest.md) given no Profile names. The shape is `DocumentPerson`.

- A person only the news models find, whose mentions touch none of the rules' persons, is a person too, marked `MODEL_READ`. A mention inside a byline (中央社記者…日電) makes no person.
- A name in a place no rule reads (after 同案的, in a list without a role) is found only by the models; without them it is not read, never guessed.
- Who found a person (`readBy`) is shown and decides nothing.
- The stage kept with the page is the rules' alone. No stage model is asked at the fetch: the readers vote when a Case is analysed with the page, so a page no Case takes costs no such call.
- An ID number beside a name is stored masked.
- Known limit: an identifier's offset is the occurrence nearest a mention among the first 1,000 in the page, not necessarily the place read, so a short value (男) can point at another occurrence.
- A masked name (王○明) is never compared: the name key would drop the mark and read it as 王明 ([source admission](../../domain/source-admission.md)).

### Which news model read a page

A kept page is never read again, so it stays with its readout after the models are disabled or changed. Each analysis says what it knows of that version: kind `NEWS_MODEL_STANDING` (`ModelInUse.StandingOf`).

- It is in the revision's lineage and beside a `MODEL_READ` person. In platform mode it is `UNKNOWN`, since the bank host does not know the platform's version.
- A re-analysis finds the standing anew; a stored revision never changes.
- To disable the news models, unset `NewsModels:Directory` and `NewsModels:EvidenceDirectory` (the second alone fails the start) on the host that reads pages, and restart it. Pages read before keep their `MODEL_READ` persons.
- To see which version read a page, read `lineage.documents[].newsModelVersion` of a revision that used it; without the field no news model read it.

## Document and keys

A document is one `DocumentRecord`, a court judgment too. A person's `SourceProfile` is made at the analysis (`DocumentCandidates.Profile`), not stored: its unmasked names, the finding `MODEL_READ` when only the models found it, and nothing else, since a page has no field beside the name.

`ProfileKey` names the namespace:

| Namespace | Key |
|---|---|
| `DJ:` | the list vendor's Profile ID; a bare id is read as `DJ:` |
| `WEB:` | page id, `-`, person number; a firm `-F<n>` |
| `JY:` | the judgment's id, `-`, person number; a firm `-F<n>` |

A page fetched again is a new version of its persons; the version a revision used is pinned with the Case.

## Text gathered for training

The same code gathers training and evaluation text. This limits what trains a model, not what a Case may read.

- Allowed: government press releases and court judgments (公文, outside copyright by 著作權法 第 9 條), and news the bank has licensed when the contract allows text and data mining and model training.
- Which sites were allowed for measurement only, and which need the user's word: [decisions](../../decisions/platform-and-licences.md).
- Ordinary press articles are not gathered. The public judgment search site is fetched 3 s apart.
- Gathered text names people: it stays outside the repository and is never committed. Model licences: [decisions](../../decisions/platform-and-licences.md).
