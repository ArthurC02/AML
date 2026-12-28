# External Sources

How the three external sources a customer is matched against, besides the Sanction / PEP list Profiles, are fetched, read and turned into candidates. Which sources may enter a Case, and by which rules, has its home in [screening and sources](../domain/screening-and-sources.md#sources-that-may-enter-a-case); where each part runs, in the [target architecture](system-overview.md#deployment).

| Flow | Source | Starts from | Keeps | State |
|---|---|---|---|---|
| A | [court judgments](#court-judgments-source-1) from the Judicial Yuan's open data | a schedule; a Case's [lookup](#the-judgment-lookup-of-a-case) by name | the judgments | built; has asked its source nothing, for want of an account |
| B | [news by URL](#received-url-source-2) | a URL received | the page | built |
| C | [grounding search](#grounding-search-source-3) | the customer's name forms with keyword lists | nothing; the pages found until the [transient bound](platform-contract.md#transient-bound) | built with its Gemini provider; not run against the live service |

What is marked *proposed* is a proposal, not approved; *briefing* marks a choice of the session that briefed the change, not a user ruling.

## Common path

```text
fetch ─► text ─► persons (attributes, events, stage; with location) ─► source document + source Profiles (namespace)
      ─► candidates for a Case ─► identity score ─► condition score ─► pair result ─► explanation [S#]
```

`Infra/PublicTextReading/Web` fetches pages and PDFs and keeps their readable text. A page received by URL and a page a search found are fetched and read alike, by the `FETCH_PAGE` job; a Case that names a page reads its stored text and never fetches it. A court judgment comes from its own source and joins at the reading of its text. The same code gathers training and evaluation text ([sources whose text may be used](#sources-whose-text-may-be-used)).

### Fetching

`PoliteFetcher` fetches as a well-behaved crawler.

- **URL guard** (`Infra/Net/UrlGuard`). A URL the system fetches is untrusted input, and a request made on someone's behalf must never reach the bank's own network (SSRF). It runs before every request, each `robots.txt` request and every redirect hop included, and before each redirect link of the search provider:
  - the URL is absolute `http` or `https`, holds no user name or password, uses port 80 or 443, names a host a name can hold and has at most 2,048 characters, as written and in its canonical form (`PageUrl.Broken`);
  - every address the host resolves to is public, not just one: no loopback (127/8, `::1`), private (10/8, 172.16/12, 192.168/16), link-local (169.254/16, `fe80::/10`, `fec0::/10`), unique-local (`fc00::/7`), carrier-grade NAT (100.64/10), this-network (0/8), multicast, reserved (240/4) or unspecified (`::`) address, nor 192.0.0/24 or 198.18/15. An IPv4 address inside IPv6 (mapped `::ffff:`, NAT64 `64:ff9b::/96`, 6to4 `2002::/16`) is judged as that IPv4 address; Teredo (`2001::/32`), SIIT (`::ffff:0:0/96`), local-use NAT64 (`64:ff9b:1::/48`), the discard prefix (`100::/64`) and the IPv6 documentation prefixes (`2001:db8::/32`, `3fff::/20`) are refused. The IPv4 documentation ranges count as public: they route nowhere, and the tests' stub site uses one. A host written as a number (`2130706433`, `0x7f000001`, `0177.0.0.1`, `127.1`, `[::ffff:a00:1]`) is the address it denotes;
  - the production handler resolves the host again when it connects and connects only to checked addresses, so a name that changes its answer between check and connect (DNS rebinding) is refused too. It uses no proxy, so the check sees the real destination, and keeps no cookies.

  A refusal is the page problem `URL_NOT_ALLOWED`; a name that resolves to nothing, or whose lookup fails, is `UNREACHABLE`. Host names resolve through a function the caller gives, so no test touches the network. Not built: the bank's own public ranges as non-public addresses (`UrlGuard.IsPublic`), and the rules an egress proxy would need.
- **robots.txt** (RFC 9309), read once per site and used for 24 hours (`PoliteFetcher.RobotsMaxAge`); at most 512 KiB of it (a rule cut by that limit is read as cut), its first 10,000 lines and 1,000 rules a group:
  - The groups naming the crawler's product token (`AmlPoC-research`) are followed, else the `*` groups. A byte order mark is dropped; lines such as `Sitemap` neither belong to a group nor end one.
  - The longest matching `Allow` or `Disallow` wins, and `Allow` wins a tie. `*` matches any characters and a final `$` ends the path. Rules are compared with the path as sent, percent-encoded, so one written in Chinese matches.
  - A missing `robots.txt` (4xx other than 429), or a sixth redirect of one, allows everything.
  - A failing one (5xx, 429, unreachable, timed out) means the site is not crawled for now. The failure is not remembered, so the next request asks again.
- **Delay.** Between requests to one site it waits the configured delay (1 s) or the site's `Crawl-delay` (at most a minute; a negative value or no number is ignored) if longer, from the `robots.txt` request on.
- **Redirects.** It follows them itself, at most 5, each hop a new request to its own site under that site's `robots.txt` and delay.
- **Time limit.** Each request, each hop included, has 30 s (`PoliteFetcher.RequestTimeout`) from sending it to the end of its body, the site's delay not counted. Past it: `UNREACHABLE` for a page, `ROBOTS_UNAVAILABLE` for a `robots.txt`. So a site that drips its body holds that site's other fetches for at most the limit.
- **Replies.** Only HTML and PDF (`application/x-pdf` counts as PDF), read up to 10 MB (`PoliteFetcher.MaxBytes`, also when no `Content-Length` says so).
- **Text.** A main text longer than the platform's `readText` reads (5,242,880 characters, `ReadTextItem.MaxTextLength`) is `TEXT_TOO_LONG` in both modes.
- **Agent.** Every request carries a generic agent name and no contact details.
- **Result.** Never a bare failure or a silent null: the page, or the [page problem](#page-problems) that stopped it, marked transient when asking again later may help.

Politeness is per site: the URL's host and port whatever the scheme. One fetcher serves the host.

- It sends one request at a time to a site, read to its end before that site's next starts. Different sites do not wait on each other, so fetches at once are bounded only by the job workers (`Batch:MaxWorkers`); a fetch holds one site at a time, so fetches redirecting across each other cannot block each other.
- Concurrent first requests to a site fetch its `robots.txt` once. A wait ends when the job is cancelled.
- Each site's rules and next request time are kept in memory. Past `PoliteFetcher.MaxHosts` (1,024) sites, the ones no fetch is using and whose delay has passed are dropped.
- This state is the process's own. Where several instances fetch, they also take turns, below; without a bucket (`GoogleCloud:Bucket` unset) one process fetches.

The canonical URL is the page's key (`PageUrl.Canonical`): lower-case scheme and host (an international name as punycode, no trailing dot), no default port, no fragment, no `utm_*` parameter, no empty query part (`?&id=7&&x=1` is `?id=7&x=1`). It is itself a URL whose canonical URL it is, of at most 2,048 characters: a URL whose text would not be (a full-width space or slash in the host) breaks the rule "a host that is no host name".

- The fetcher takes its gates in one order: a site's robots gate, then one site's request gate, held only around one request and its reply, then the gate over the site table, which is taken last and never held while waiting for another.
- The 30 s of a request are the fetcher's own timer and `HttpClient.Timeout` is infinite, because `HttpClient`'s limit would end at the headers and leave a dripping body unbounded.

#### Among instances

With a bucket, a request that has waited out the process's own delay takes the site's turn (`ISiteTurns`; `BucketSiteTurns` on Cloud Storage), each `robots.txt` request and each hop included. A site is one object, `sites/<SHA-256 of its host and port>`, holding the last turn: the latest its request may be sent, the gap the next must keep from it, and a random id. The hash is unsalted, so who can list the bucket can check a guess; no log line names the site.

- **Reserving.** Read the object, take the later of now and the last turn's end plus the gap, write that turn under the generation read, then wait for it. The write that lands sets the order: nothing is locked, and an instance that stops costs only its reserved turn. The random id tells two instances that computed the same turn apart: the bucket takes equal bytes for one write sent twice.
- **The gap** is the larger of what the last turn asked for and what this request asks for. A `robots.txt` request does not know the site's `Crawl-delay` yet, so it hands on the one it finds; a request that knows the rules replaces it. Before any instance has read a site's `robots.txt`, two may ask for it at the plain delay.
- **A turn is half a second long** (`BucketSiteTurns.Slack`): the write itself takes time, so a request may be sent up to that late, and the next turn counts from the turn's end. A turn that has passed before it could be used is given up and another taken.
- **A turn more than 90 s away** (`BucketSiteTurns.MaxWait`: a `Crawl-delay` of 60 s and half as much again) is refused before anything is written. A turn lost to another's write, or given up, is tried for 10 times (`Tries`); a fetch that loses each is transient.
- **A long `Crawl-delay`.** A fetch takes one turn for `robots.txt` (once a day in each instance) and one a hop, bounded together only by `Batch:Timeout` (2 minutes). At 60 s one page fits an attempt when nobody else asks the site, so many pages of such a site submitted together end partly `FAILED` (`TIMEOUT`, `UNREACHABLE` or `ROBOTS_UNAVAILABLE`).
- **An object no instance can have written** (unreadable, a gap over 90 s, or a turn more than 3 minutes ahead, `Impossible`) counts as no last turn and is written over.
- **No turn, no request.** The fetch ends as `ROBOTS_UNAVAILABLE` or `UNREACHABLE`, both transient. So does an unavailable bucket: the process's own delay in its place would let each instance ask at the site's full rate. A refusal such as 403 is an error instead, since a missing right does not come back by waiting.
- **What is weaker than in one process.** The gap runs from the start of one request to the start of the next, so a slow site can be answering one instance when another asks, and a request that first has to connect can arrive closer to the next. Clocks are the instances' own: requests can be closer by as much as the clocks differ, and a clock ahead makes the others wait until its turns are over 3 minutes ahead of theirs.
- **Cost.** One read and one write of the object a request, at the list price of 2026-12 about 5.4 USD a million requests (to be measured); a throttled write is tried again after 0.2 s and 1 s, then the fetch is transient.

### Main text of a web page

`MainText` keeps an HTML page's title and main text, one line per block, and drops its menus, headers, footers, share buttons and link lists, after Readability (Mozilla) and boilerpipe (Kohlschütter et al. 2010). Persons are read from the main text only (not the title), and every offset is into the stored main text.

1. Hidden content is removed: script, style, `template`, `noscript`, buttons, and an element with `hidden` or an inline `display:none` or `visibility:hidden` (`HiddenContent`, shared with the [HTML exports](extraction-and-normalization.md#html-processing)). The body is read however it is styled, `aria-hidden` text is kept, and hiding by a stylesheet class is not seen. Then boilerplate is removed:
   - elements that never hold content: nav, header, footer, aside, iframe, form controls and the like;
   - elements with a class or id token naming boilerplate: nav, menu, footer, header, sidebar, breadcrumb, share, social, related, comment, pager, copyright, print … Whole tokens count, split at spaces, `-` and `_`, so `shareholder-info` is not `share`.

   A header inside an `article` or `main` is the article's own: its text paragraphs (`<p>`, not mostly links) stay, the rest of it goes.

   An element holding half the page's text or more may be a wrapper around the page (one named `no-sidebar` or `print-area`), so it stays, except one that stands beside the article and would replace it (`LargeBoilerplate`): text paragraphs stand outside it, it holds no `main` or `h1`, and it is an element that never holds content or a block named `comment`, `comments` or `related`. These go first. Known limit: a large block named otherwise (`sidebar`) beside a shorter article still replaces it.
2. The container whose paragraphs hold the most text, and the least of it in links, is the main text. Text in a `div` with `<br>` counts, not only `<p>`.
3. Inside it, any block whose text is more than half link text is dropped (上一則／下一則, 相關新聞).
4. The text has one line per block element and per `<br>`, with spaces collapsed; a line break in the source is a space, except in `<pre>`; inline elements stay in their line; the cells of a table row are one line, separated by spaces.
5. The title is the first `h1` of the main text, else the first `h1` outside a header or nav, else the page title.

**Court tables.** For a court table whose first column is 被告 and whose headers include 宣告罪名 and 宣告刑, the HTML reader also records the character range of each physical row and the names in its defendant cell. Several names may share one disposition; a row with several names and several lines of outcomes stays unassigned, as do column spans that combine fields and missing or ambiguous headers. The news event classifier can read the original row for a uniquely recognised suspect, up to 200 characters, within its query limit; the stronger of the ordinary reading and the row reading supplies the score, and the quote is copied from the text at that range.

All readers receive the text through the reading fold ([text cleaning](extraction-and-normalization.md#text-cleaning)), which keeps length: the stored text and its hash are the extracted text, and every range and offset points at the same characters of it.

**Decoding and bounds.** A fetched page is decoded by its byte order mark, else as UTF-8 where its bytes are valid UTF-8, else by the charset of the HTTP `Content-Type` header, else by its meta charset. The header is passed over when it names no known encoding, when it is a single-byte one (`iso-8859-1`, `windows-1252`: any bytes decode by it) and the page names its own, or when most of what is not ASCII does not decode by it. A text of which more than 5% of the characters are U+FFFD did not decode and is refused (`NO_MAIN_TEXT`; the 5% is judgement, none of 312 stored pages held one). A body beginning with `%PDF-` is read as a PDF whatever its media type says. A page uploaded as a Case file is decoded otherwise ([encoding](extraction-and-normalization.md#encoding)).

A page with no main text or nested deeper than 256 levels is `NO_MAIN_TEXT`; one whose parse, HTML or PDF, takes more than 5 s of the parsing thread's processor time (never elapsed time, so a page reads the same on a busy machine) is `PARSE_OVER_BUDGET`.

### PDF text

`PdfText` reads a PDF's text in content order (PdfPig), then `PdfText.Unwrap` joins its wrapped lines. The prosecutors' offices publish their press releases only as PDF.

- A page number standing as a page's first or last line is dropped: `- 1 -`, `1`, `第 2 頁，共 3 頁`, `3/3`, `Page 1 of 2`. A number inside the text is kept.
- In a document of two or more pages, any line found on at least half the pages (and at least two), digits ignored, is dropped as letterhead or footer. A site's letterhead on a one-page document, or on a web page, is not stripped: each is read alone, and stripping needs the site's other documents.
- A PDF of more than 200 pages or 2,000,000 characters, or an unreadable or encrypted one, is `PDF_REFUSED`. PdfPig cannot be stopped inside a page, so the 5 s of the parse budget are checked before each page: one page may run past them, and only the fetcher's 10 MB cap bounds that page.
- A PDF whose fonts carry no character map yields no usable text.
- Columns are not told apart: a page set in two columns can be read across them, so a sentence is broken and a name can stand beside another person's step.
- `PdfText.Unwrap` runs after running lines are removed. A line runs on into the next only when it is full (at least 80% of the text's usual line width, a Chinese character counting two), it does not end a sentence, and the next line does not open a list item. Chinese joins without a space, and so does a number split across lines (新臺幣1 / 00萬元); a Latin word joins the next word or number with a space. A text with fewer than three lines at least 10 wide, or of which 70% already end a sentence, is left as it is.

### Publication date

`Infra/PublicTextReading/Web/Html/PublishedDates` sets `publishedOn` and `publishedOnSource` on the page record. A date is read only where a page reliably states it, in this order:

1. **Structured metadata**, read before boilerplate is removed: JSON-LD `datePublished`; `<meta>` `article:published_time`, `og:published_time` or `itemprop="datePublished"`; an element with `itemprop="datePublished"`; a `<time datetime>` outside a paragraph (one in a sentence dates what the sentence tells) and not another article's (below).
2. **A publication label** with its date in one short element outside the main text that holds nothing else, read before boilerplate is removed: `發布日期：`│`2026/9/8 下午 02:15:54`; labels 發布, 發佈, 發稿, 上版, 刊登 or 出刊 with 日期 or 時間.
3. **The head of the main text**, the only place a PDF's date is read: a full date on a line of its own (`2026-11-20 10:30`, `2026年11月20日`, `民國115年11月20日`, `115年11月20日`, `發布日期：…`) or inside a dateline's bracket (`〔2026/11/20 記者／臺北報導〕`) among the first three lines, or such a label ending one of its first five lines (`…Press Release發稿日期：115年9月29日`; `新聞稿（115.9.10）`).

After a label a 民國 year may also be written with dashes, slashes or dots, and a 12-hour time may follow. A date in a sentence is not read.

Not read as a label: one preceded by a CJK character (`預定發布日期`, `原發布日期`, `附件發布日期`: another label); a label line longer than 200 characters; one inside a link, `template` or `noscript`; one under any other boilerplate name (`Boilerplate.Named`), the body, an element holding the page's own `h1` and the article's own header excepted; and another article's.

**Another article's date** (`OtherArticles`), for a label and for a `<time datetime>` without `itemprop` alike, is one in a list item, `aside`, `nav` or `footer`, or under an element whose class or id names comments or related articles; or one on another article's card: its nearest block holding a heading holds only headings that are links. A linked `h1` that is the page's only one is its own title.

Parsing and agreement:

- Dates are parsed by `PartialDate.Parse` as written (an ISO time's own local date), at their precision. A year after 民國 or of three digits is a 民國 year, four digits Western; a bare two-digit year (`26年`) is not read.
- Every date found must agree at its precision. The most precise is kept, `publishedOnSource` `METADATA` or `TEXT` by where it came from.
- The page is untrusted: each line and metadata value is cut to 200 characters (a JSON-LD block to 64K) before matching, and no pattern nests a repetition, so every match is linear and has no timeout.
- A matched date that is no day (month 13, 30 February) makes the date `MISSING`, never a coarser date. So does a line or element holding both a publication and an update label.

**Update date in its place** ([decisions: sources and list types](../decisions.md#sources-and-list-types)). Only when the page states no publication date at all (not when two disagree or one did not parse) does its update date stand in: a label (`更新日期`, `更新時間`, `最後更新` with a colon) read in the same places, forms and skips, or `<meta>` `article:modified_time`, `og:updated_time` or `dateModified`. The update dates must agree; it is kept as `UPDATE_DATE`, shown, and never a report date: a stated age on such a page is not compared ([identity](#identity-condition-score)).

The report date (`METADATA` or `TEXT`) is also the date against which the page's events resolve their relative dates (昨日, 去年 …, [news digest](watchlist-and-adverse-information.md#news-digest)); without one they stay null. A written year more than one after the report year is taken as misread; without a report date the bound is the fetch year in the stored page record and the analysis year in the Case's digest, so on such a page the two can differ.

**`MISSING`** (`publishedOn` null): none is found, or two disagree; a value is present but does not parse (the text is then not asked instead); the date is after the fetch (later than the latest calendar date anywhere at that instant, UTC+14) or before 1990, taken as misread since it would shift every stated age. The fetch time only bounds the date, never stands in for it. A page not read has neither field.

**Measured** on 190 real labelled development documents (128 stored HTML pages of six templates, 33 prosecutors' PDF releases, 29 judgments):

- a publication date on 55 (HTML 22, every page with a publication label; PDF 33 of 33), an update date on 103 (one template), `MISSING` on 32 (3 pages whose update label is not reached, and the 29 judgments);
- where a page states both (22), the update date is the publication day on 20, 1 to 30 days later on 1, 31 days to a year later on 1: why it is no report date;
- Dublin Core `DC.Date`, on 125 of the 128 HTML pages, is more than two years before the publication date on 13 of the 22 that state one: why it is not read;
- against a looser independent pattern, not a person's reading, no date disagrees on the 190 nor on a stratified sample of 40 HTML pages (95% interval 0 to 8.8%).

### Persons

`Core/PublicTextReading/Documents/DocumentReadings` reads every person the text names, by the rules of the [news digest](watchlist-and-adverse-information.md#news-digest) given no Profile names:

- a name after a role, a name opening a clause (including the lead's first clause after a dateline's closing bracket 〔…報導〕), a dotted or pseudonymous name, a lettered party, the anonymised forms linked as the digest links them;
- when the news models are configured, each person they find whose mentions touch none of the rules' persons is a person too, marked `MODEL_READ` (the rules' own `RULE_READ`), with the forms where written, the model's party and no role word; a mention inside a byline (記者…／…報導, 中央社記者…日電) is none, so a reporter named nowhere else is no person of the page and no model is asked about them;
- a name in a place no rule reads (after 同案的, in a list without a role) is found only by the models; without them it is not read, never guessed.

For every person: the forms written, each mention's offset and length, the roles and party; the identifiers next to a name with their offsets, an ID number masked; the stated age (`StatedAgeCheck`), birth dates and gender; the person's events (those whose actor the digest names as them; the rest are the page's `otherEvents`) with the offset of the sentence each was read from; and the legal stage by the person's forms, read by the rules alone. No stage model is asked at the fetch: the models vote on a web page's persons when a Case is analysed with it ([matched against the customer](#matched-against-the-customer)), so a page no Case takes, and a page that turns out to be a Profile's own news, costs no such call.

The news models also add their whole reading (`model`), kept apart. Who found a person (`readBy`) is shown in the explanation and decides nothing here.

- A page identifier's offset is the occurrence of its text nearest a mention among the first 1,000 occurrences in the page, not the place it was read at, so for a short value (男) in a long text it can be another occurrence.

#### Which news model read a page

A kept page is [never read again](../decisions.md#sources-and-list-types), so a page the news models read stays with their readout after they are disabled or changed. The candidate and every decision stay; each analysis says what it knows of the version (`ModelInUse.StandingOf`, kind `NEWS_MODEL_STANDING`), for every page with a readout:

| Standing | When |
|---|---|
| `CURRENT` | this host reads pages itself and its news model has the version that read the page |
| `NOT_CURRENT` | this host reads pages itself and has no news model, or one of another version |
| `UNKNOWN` | pages come from the platform (`Platform:Url`), whose version in use the bank host does not know |

It is stored in the revision's lineage (`lineage.documents[].newsModelVersion` and `newsModelStanding`, both left out for a page read without the models), and on the alert of a `MODEL_READ` person (`newsModelStanding`), whose external-data line and P34 of the [workbook](pipeline-api-and-batch.md#case-report) say that a model read the person, and the standing when it is not `CURRENT`. A stored revision is never changed: a re-analysis finds the standing anew, so the same version enabled again gives `CURRENT`.

**For operators.** To disable the news models, unset `NewsModels:Directory` (and `NewsModels:EvidenceDirectory`, which fails the start alone) on the host that reads pages, the platform's in platform mode, and restart it: pages read from then on have no `MODEL_READ` person. To see which version read a kept page, read `model.version` of `GET /api/v1/documents/{documentId}?view=full`, or the two lineage fields of a revision that used it; without `model` no news model read it.

### Source document and source Profiles

A document is one record (`DocumentRecord`): canonical URL, final URL, media type, title, fetch time, SHA-256 of the body, main text, publication date with its source, and the reading; a court judgment is the same record with its `judgmentId`.

In a Case, each person is a `SourceProfile` made when the Case is analysed (`DocumentCandidates.Profile`), not stored: its unmasked written names, the full name first, and the finding `MODEL_READ` when only the models found it. Nothing else, since a page has no field beside the name.

A source Profile's key names the namespace (`SharedKernel/Ids/ProfileKey`):

| Namespace | Key | From |
|---|---|---|
| `DJ:` | the list vendor's Profile ID | list exports (a bare id is read as `DJ:`) |
| `WEB:` | the page id (SHA-256 of the canonical URL, 64 lower-case hex digits), `-`, person number in the document | a received URL or a search result |
| `JY:` | the judgment's id on the open-data platform, `-`, person number in the document | a [judgment lookup](#the-judgment-lookup-of-a-case) |

A new version of the same page is a new version of its persons; the version a Case revision used is pinned with the Case.

*Proposed:* publisher (the host's allowlist entry) and, of a web page, whether it is a press release or news.

### Candidates

When a page person is a candidate, and what of a page of many persons reaches the Case: [page persons as candidates](../domain/screening-and-sources.md#page-persons-as-candidates). The comparison is the identity pipeline's own (`NameComparison.CompareNames`, [name comparison](identity-adjudication.md#name-comparison)). Retrieval mode: `SOURCE_PAGE` (a received URL), `SOURCE_SEARCH` (a page the grounding search found), `SOURCE_JUDGMENT` (a judgment, however it came into the Case).

*Proposed:* an anonymised form linked to no full name (王男, 王姓男子) a candidate as `PROFILE_SURNAME`, NAME `PARTIAL`, with the finding `SURNAME_ONLY`.

### Identity, condition, score

`IdentityDecisionPolicy` compares the subject with the page person's Profile. The page's text is given as its attached news, with the page's publication date as its report date (`DocumentCandidates.News`; null when `MISSING` or `UPDATE_DATE`, never the fetch date), so the age, birth dates and gender written next to the name are stated values compared as attached news's are (`StatedAgeCheck`, `NewsStatedCheck`).

- A stated age is compared at the publication date (±2 years, `AGE_COMPATIBLE_AT_REPORT` or `AGE_DIFFERENCE_AT_REPORT`); without one it is recorded and not compared (`AGE_NOT_COMPARABLE`). An update date later than publication would make a stated age look too young, toward `STATED_DOB_CONFLICT` for the same person.
- What a page's stated values conclude, and how a page differs there from attached news: [two-year conflict on stated values](identity-adjudication.md#two-year-conflict-on-stated-values).
- The report date also serves the age at a dated role, the digest's dates, and the advisory [implausible age at a dated document](identity-adjudication.md#implausible-age-at-a-dated-document-advisory).
- The condition is ADVERSE_MEDIA with the stage read for the person at the analysis ([matched against the customer](#matched-against-the-customer)).
- The [scoring rule](scoring-rule.md) counts a page's person, and as built a judgment's too, at the news factor, though its table gives a court judgment more.

*Proposed:* risk categories from the offences.

### Explanation

The page is `[S#]` with its URL, the host as publisher, the publication date when the page states one and the fetch date as retrieval time. A page dated only by its update date says so with the date (`網頁未載發布日期，只載更新日期 … (UPDATE_DATE)，不作報導日期，所載年齡不比對`). The news digest of the page is given for the matched person; every item cites its sentence.

### Redacted names

Published judgments mask names and addresses (王○明, ○○路, A男, 甲). A masked form is not compared ([the rule](../domain/screening-and-sources.md#page-persons-as-candidates)): the name key would drop the mark and read 王○明 as 王明. *Proposed* with judgments: a masked name matching by its visible characters at the same positions and the same length, NAME `PARTIAL` with `REDACTED_NAME`, never EXACT; a fully masked name (A男, 甲) no candidate; a masked ID number or address shown and not compared.

### Licence and use

- For screening, a page is read and its text kept as the Case's evidence; quotes in the explanation are the cited sentences. What limits training text (below) does not limit what a Case may read.
- The open-data platform asks that a judgment it removes be deleted: [withdrawn](#court-judgments-source-1).

#### Sources whose text may be used

Only text that may be used to train and evaluate models is gathered ([decisions: licences](../decisions.md#licences)); a page is training text only when its source is in this table:

| Source | Why it may be used |
|---|---|
| Government press releases (法務部, 地方檢察署, 金管會) | 著作權法 第 9 條: a 公文, including a 新聞稿 drafted by a public servant in office, is not protected by copyright |
| Court judgments (司法院資料開放平臺; 裁判書查詢 judgment.judicial.gov.tw) | 著作權法 第 9 條. The platform needs an account; the public search site needs none, its plain GET pages fetched slowly (3 s apart) |
| News the bank has licensed | only when the contract allows text and data mining and model training |

Ordinary press articles are not gathered: only a report of pure fact (著作權法 第 9 條 第 1 項 第 4 款) is outside copyright, and most articles are more than that.

Gathered text is kept outside the repository and never committed. Press releases and judgments name people, so the text is personal data under the 個人資料保護法 ([security and privacy](system-overview.md#security-and-privacy)).

### What is stored, for how long

What the platform keeps of each request has its home in [contexts and boundaries](../domain/contexts-and-boundaries.md#what-the-platform-keeps); how long a kept record stays is [open](../plan/open-questions.md#external-sources).

| Record | Holds | Where, how long |
|---|---|---|
| `document` | the document record above with its status, problem and queued job; nothing of a Case | the host that reads pages ([where the page lives](#where-the-page-lives)); one row per page, overwritten by each fetch; a page only a search submitted until the [transient bound](platform-contract.md#transient-bound) |
| `網頁_<documentId>.json`, `搜尋網頁_<documentId>.json`, `裁判書_<documentId>.json` in `case_input` | the record as read when it was pinned: a page the Case named, a page a search run found (with the `searchId` of the run that wrote it), a judgment a lookup found; without the ids of the job that fetched it, so the same reading is the same file in either mode | the bank, with the Case; a judgment until its source has [withdrawn](#the-judgment-lookup-of-a-case) it |
| `網頁網址.json`, `網頁搜尋.json`, `裁判書查詢.json` in `case_input` | the URLs the Case gave with each page's status and use; the latest search run and how many pages it did not read; the latest lookup's result | the bank, with the Case |
| `search_run`, `judgment_lookup_run` | the queries with their results and use; what a lookup came to, without name or birth year | the bank, with the Case |

A revision's lineage names every page it used with its URL, fetch time, body hash and text hash (`lineage.documents`), and [which news model read it](#which-news-model-read-a-page); a re-analysis of the stored input uses the pinned text, never a refetch.

## Received URL (source 2)

Flow B: news by URL, read on demand and kept. Fetching is slow (a site's `Crawl-delay` is up to a minute), so it is a job; screening against a page already read is synchronous. What a received URL is exempt from: [attached URLs](../domain/screening-and-sources.md#attached-urls).

```text
POST /api/v1/documents                      submitDocuments     tag Sources
GET  /api/v1/documents/{documentId}?view=summary|full          getStoredDocument
POST /api/v1/cases                      + documentIds, pageUrls        createCase
POST /api/v1/cases/{caseId}/analyses    + documentIds                  reanalyzeCase
POST /api/v1/batches                    items + documentIds, pageUrls  submitBatch
```

**`POST /api/v1/documents`**, body `{ "urls": ["…"] }`, 1 to 500 URLs (`DocumentRequest.MaxUrls`), answers `200` `{ documents }`, one entry per URL in the request's order:

- `{ receipt }` with `{ documentId, url, status, requestedAt, problem, fetchedAt }`, never the text or persons; or `{ rule }` for a URL that breaks a rule, naming the rule, never the URL, nothing queued for it.
- Whether a stored page is answered as it is or fetched again is the [reuse rule](platform-contract.md#operations), the same in both modes. A page to fetch is marked `PENDING` first, then its `FETCH_PAGE` job is queued (payload `{ documentId, url }`; idempotency key `FETCH_PAGE:{documentId}:{UTC date}`, from which the job's and batch's ids are derived), with no transaction between them ([the page store's writes](pipeline-api-and-batch.md#the-page-stores-writes)).
- `documentId` is the canonical URL's whole SHA-256 ([document keys](platform-contract.md#document-keys)). An id of any other shape names no page and is never looked up: `404`, or `DOCUMENT_UNUSABLE` with `NOT_FOUND` when a Case names it.

**`GET /api/v1/documents/{documentId}`** answers the page. Status is `PENDING`, `READ`, `REFUSED` or `FAILED` (both with `problem`). `view=summary` (default) leaves out the text, the identifiers, the stated values, the events and the models' reading; it keeps the names, `readBy`, `publishedOn` with its source, and the [page judgment](#page-judgment). `jobId` and `batchId` (the `FETCH_PAGE` job, for a rerun) are in both views and left out in platform mode. *Proposed:* `kind` and `publisher`.

**The `FETCH_PAGE` job.**

- A transient problem (HTTP 408, 429 or 5xx, `ROBOTS_UNAVAILABLE`, `UNREACHABLE`) is retried under `Batch:MaxAttempts` with the problem as error code; the last attempt stores the page `FAILED` with it and the job succeeds. A permanent problem sets the page `REFUSED` at once.
- A missing [page judgment](#page-judgment) is retried (`STAGE_NO_ANSWER`); the last attempt stores it `UNANSWERED`.
- A job dead-lettered by any path stores its page `FAILED` with the job's error code and the dead letter's time, nothing of an earlier fetch kept, in the dead letter's transaction (`Document.FailDeadLettered`, run by the page store as the job store's [owner](pipeline-api-and-batch.md#sql-catalog)), so no page is left `PENDING` behind a dead job. The same URL submitted again that day is answered with that page; a later day fetches it again; a rerun stores its own outcome.
- Only the job the page is queued under stores its outcome, so a late earlier job never overwrites a newer fetch; once it has stored the page `READ` or `REFUSED`, a retry or rerun keeps that ([checkpoint](pipeline-api-and-batch.md#controls)). The job of a page is the store's (`DocumentUnderJob`), never the page record's: no pinned file or platform document carries it.

**A Case's URLs** (`pageUrls`; the ruling: [decisions: sources and list types](../decisions.md#sources-and-list-types)). `POST /api/v1/cases` and each batch item take up to 500 (`Core/Cases/PageUrls`), taken only whole: one that breaks a rule, or too many, refuses the request (`400 INVALID_REQUEST`, `errors[]` `{ parameter: "pageUrls", index, rule }` or `problem: COUNT`), nothing submitted. `POST …/analyses` replaces the Case's input and takes no `pageUrls`: a page not named again in `documentIds`, nor by a Profile of the new files, is not in the new revision.

The [source URLs of the Case's adverse-news Profiles](../domain/screening-and-sources.md#attached-urls) are added to them at all three, canonical and once each (`CaseInput.NewsUrlsToRead`), whatever their number: the bound of 500 is the caller's. Left out are those of a Profile [the list data alone excludes](../domain/screening-and-sources.md#order-of-the-sources), unless another Profile shares the URL; the report says 「名單資料已可判定非同一人，未讀取此新聞」 beside such a source. Whose news a page is, is never stored: `CaseInput.NewsOf` derives it from the Profiles' URLs and the pinned pages at every analysis, so a re-analysis and a stored input give the same. So does `CaseInput.DocumentOutcomes`, which says over `網頁網址.json` what the pinned page itself decides: `NOT_THE_ARTICLE`, by the page's `url` and `finalUrl` (`PageUrl.SameArticle`), and `DOCUMENT_NOT_READ` behind a login; the page's file stays in the input for inspection. `EvidenceNewsOf` leaves out the pages that do not name the Profile; their digests are asked for as a `digestOnly` item of their own. `CaseDocumentsService` then:

1. **Submits and reads at once.** Every other check comes first (references, files, named `documentIds`, list search). Then all URLs of the request, of every batch item, are submitted in one `IPublicDocuments.SubmitAsync`, and the pages read as they stand, with no wait. Each page `READ` is pinned as a `documentIds` page is, and every URL is named in `網頁網址.json` (`CaseFiles.RequestedDocuments`: each page's id, status and use; the revision's `requestedDocuments`). A page `REFUSED`, `FAILED` or gone is `DOCUMENT_NOT_READ`. The Case is analysed at once on what is read. When the platform is unavailable, every URL is `PENDING` with its `url` kept in `網頁網址.json`, so that the job can submit it, and so is, by its id alone, every `documentIds` page; a re-analysis pins such a page from `網頁_<id>.json` of the Case's latest input when it is there (`CaseDocumentsService.ReceiveAsync`). URLs can be submitted and kept without a Case using them: when a batch item's files prove unusable as its job runs, or when a repeated `POST /api/v1/cases` finds the Case existing.
2. **The job.** A revision that leaves a page `PENDING` or [news not read](../domain/screening-and-sources.md#news-not-read-yet) is written with its `PIN_CASE_DOCUMENTS` in one transaction (`RevisionInput.Next`; payload: the Case's id and the pending page ids; no URL), whoever writes it, so no such revision stands without a job. One job a Case holds the key: a job still `PENDING` serves the new revision too, since it reads the Case's latest input when it runs; one `RUNNING` may have read it already, so it gives up its key to a new job (`Job.GiveUpKey`) and ends on its own. Each attempt reads the pages pending in the Case's latest input, never one that input no longer asks for, waiting up to `CaseDocuments:DocumentWaitSeconds` for the first 500 and not for the rest, and defers itself (`CASE_DOCUMENTS_PENDING`) while one is `PENDING` within `CaseDocuments:MaxWaitMinutes` of the time that page was asked for (`askedAt` in `網頁網址.json`) ([settings](pipeline-api-and-batch.md#controls)). Then the pages `READ` are pinned into the Case's latest input, `網頁網址.json` is updated in place, and the Case is re-analysed as one new revision; a page still `PENDING` past the wait is `DOCUMENT_NOT_SETTLED`. While the platform is unavailable the job defers itself with `PLATFORM_UNAVAILABLE` within the same wait. Each attempt submits again the URLs that still have their `url` (`readUrls` is idempotent). News not read is read by the re-analysis itself, and waited for as long as the pages pending beside it, or, with none, from the time its revision was written. Past the wait one last attempt writes a revision whatever the platform answers: news still not read is then `WAIT_OVER` (`UNREAD_NEWS`) in place of `PENDING`, and queues no further job. Within the wait the job never writes news unread, not even at its last attempt.
3. **What the caller sees.** `POST /api/v1/cases` and `POST …/analyses` count the pages by what they gave the revision written (`pageUrls`: `pinned`, `pending`, `notRead`); both views of the Case give `documentPinning`, the job as its row stands, with the `batchId` a rerun takes; each URL's outcome is `result.requestedDocuments`. What a page not read does to the Case's status: [Case states](../domain/case-and-explanation.md#case-states). No log line, span or job payload holds a URL.

**The shared routine** (`Services/Cases/CaseJobs/CaseDocumentReanalysis`), called by `PIN_CASE_DOCUMENTS`, `SEARCH_WEB` and `LOOK_UP_JUDGMENTS`: read the Case, then its latest input, in that order, so that a revision written between takes this attempt's number and its write is refused (`INPUT_SUPERSEDED`) rather than written over; read the pages as they settle (`GetAllAsync`); re-analyse once with the pages' files, or write nothing when the input already holds them. What a page gave the Case is one code set (`DocumentOutcome`, kind `DOCUMENT_OUTCOME`).

- A URL that starts with `/` is refused before it is parsed, because on Unix a path such as `/a/b` parses as an absolute file URI and the broken rule named would differ by platform.

### Where the page lives

The bank side takes pages through one port, `Core/PublicTextReading/Documents/IPublicDocuments` (submit URLs, `IDocumentSubmission`; get a page, or many by id).

- **One-application mode** (`Platform:Url` unset, the default): `DocumentReceiver` (`Services/PublicTextReading/Documents`) is the port; the bank host fetches, reads and keeps the page in its own `document` table by its own `FETCH_PAGE` jobs (`PageFetcher`, which has the text read and judged by `DocumentReader`).
- **Platform mode** (`Platform:Url` set): `Infra/PublicTextReading/Platform/PlatformDocuments` is the port, a client of the platform's `readUrls`, `getDocument` and `getDocuments` ([its bounds and checks](platform-contract.md#operations)); the platform runs the same receiver, fetcher and job and keeps the page in its own store. The bank host composes no fetcher, writes no `document` row and dead-letters a `FETCH_PAGE` left from before the switch (`JOB_NOT_ON_THIS_HOST`). The endpoints keep their contract, except that a page has no `jobId` or `batchId`. The platform unavailable is `503 PLATFORM_UNAVAILABLE` on both page endpoints; a Case or batch naming pages goes on with them `PENDING` (an id that is no page id is still refused). An answer that is not the contract's is a defect (`500`). Either way nothing is pinned: `DocumentPinning.PinAsync` reads every page to the end of the read before it pins any. The analysis then sends the persons of every pinned page that is no Profile's news to `readText` for their digests, whether or not any is an alert ([list data that leaves with a Case](../domain/contexts-and-boundaries.md#list-data-that-leaves-with-a-case)).
- **Kept and transient pages** ([decisions: sources and list types](../decisions.md#sources-and-list-types)). A received URL is kept; a page only a grounding search submitted (`GroundingSearch`, through a `transient` `DocumentReceiver`) is held until the [transient bound](platform-contract.md#transient-bound), and kept wins whichever came first. The copy a Case uses is the pinned snapshot, so after the bound a found page's id names no stored page (`404`; `DOCUMENT_UNUSABLE` with `NOT_FOUND` in `documentIds`) while the Case's re-analyses go on.

Everything after the pin is the bank's and the same in both modes; for the same page reading the stored analysis is identical, except the [standing of the news model](#which-news-model-read-a-page) that read it.

Errors are listed in [errors](pipeline-api-and-batch.md#errors). `INVALID_REQUEST` here means an unknown `view`, or no URL, not absolute, not http(s), user info, a port other than 80 / 443, a host that is no host name, over 2,048 characters; or no `urls` or more than 500 (`MISSING`, `COUNT`). A page that is unusable is said before one that is not ready.

- A page id that `IPublicDocuments.GetAllAsync` never yielded is `PENDING` only when the enumeration ended without an exception.

#### Page problems

Kind `DOCUMENT_PROBLEM` in the code catalog: `URL_NOT_ALLOWED`, `ROBOTS_DISALLOWED`, `ROBOTS_UNAVAILABLE` (transient), `UNSUPPORTED_MEDIA_TYPE`, `TOO_LARGE`, `TOO_MANY_REDIRECTS`, `HTTP_STATUS:<n>` (transient for 408, 429 and 5xx), `NO_MAIN_TEXT`, `PARSE_OVER_BUDGET`, `PDF_REFUSED`, `TEXT_TOO_LONG`, `UNREACHABLE` (no address, connection failed or timed out; transient). A host on a non-public address is not refused by `POST`: the guard resolves names when it fetches, so the page is `REFUSED`. A page whose job was dead-lettered holds the job's error code instead (kind `JOB_ERROR`).

### Matched against the customer

A Case names pages by `documentIds` on `POST /api/v1/cases`, `POST …/analyses` and each batch item, or gives their URLs by `pageUrls`; files stay required (`INPUT_INCOMPLETE`).

1. **Pinning.** `DocumentPinning.PinAsync` looks up each page id through `IPublicDocuments`: a `READ` page becomes the input file `網頁_<documentId>.json`, merged with the uploaded files and stored in `case_input`; the page record gains nothing of the Case. A batch pins its items' pages when it is submitted, and a page problem refuses the whole batch. `TxtCaseReader` reads the snapshot into `CaseInput.Documents`. A page fetched again is used only when an analysis names it again.
2. **Screening.** Every person on every pinned page that is no Profile's [attached news](../domain/screening-and-sources.md#attached-urls) (`CaseInput.ScreenedDocuments`) is compared by name and recorded in the revision (`result.documents[].persons[]`: key, name, `readBy`, name status and detail, mode, `candidate`), candidate or not; none is dropped silently.
3. **Alert.** Each candidate is an alert with `candidateRows` 0, its Profile from the page and the page's text as its attached news; identity, combination matrix and disposition as for any alert.
4. **Condition** (`SourceConditions.FromDocument`, basis `DOCUMENT_READING`): [a received page's person](../domain/screening-and-sources.md#a-received-pages-person). The stage of a web page's person is the [vote](watchlist-and-adverse-information.md#three-readers) made for this analysis, asked for every readable person of the page ([`readText`](platform-contract.md#readtext)); a judgment's person keeps the rules' stage of the fetch. When the platform could not be asked, a web page's person is `UNKNOWN` with `STAGE_NEWS_NOT_READ`, as attached news is ([news not read yet](../domain/screening-and-sources.md#news-not-read-yet)). An `UNKNOWN` condition carries `DOCUMENT_STAGE_NOT_READ` when no stage code says why; a missing stage-model answer is retried as an attached text's ([missing stage answer](pipeline-api-and-batch.md#durable-batch-execution)).
5. **Explanation.** The alert's external-data line names the page person, says the page carries no birth date, citizenship or gender field beside what is written next to the name, and that the news models read the person when `MODEL_READ`, with [their version's standing](#which-news-model-read-a-page) when it is not `CURRENT`.

**Why 證人 concludes nothing, and the residual risk of a role word** (real labelled development news, 2026-11-27): with 證人 counted as non-suspect, 9 of 311 labelled suspects or defendants (2.9%) were marked non-suspect, all by 證人, in 3 judgments where a co-defendant testifies; none by a victim's or an official's word, nor in 1,645 labelled suspects of the development sets. A victim's word is weak in the same way where one person is the complainant in one count and a defendant in another (互告), and an official's on a sitting lawyer, officer or judge himself indicted, or a former one written without 前 right before the title (前臺北地檢署檢察官, 退休法官): such a person is `NOT_HIT` unless read as convicted. Why only a conviction lifts it is [measured](../plan/poc-delivery-plan.md#a-stage-read-for-a-victim-or-an-official-measured); the matching itself on synthetic pages is in the [PoC delivery plan](../plan/poc-delivery-plan.md#received-url-matched-against-the-customer).

### Page judgment

Every web page a fetch reads is also judged, from its text alone, when the host has a judge, for received URLs and found pages alike. A court judgment is not: a natural person's Case takes it whatever a page judgment would say, and a legal person's Case looks none up. What the judgment answers, its categories, tier, parties and who reads it: [screening and sources: page judgment](../domain/screening-and-sources.md#page-judgment). How it is built:

- **What is asked.** One language-model call (`Infra/PublicTextReading/Llm/LlmPageJudge`, the measured prompt `page-judgment-prompt.txt`, temperature 0, a JSON schema) reads the page text and answers a category, whether victims are organised, and the parties. The tier is computed by `PageJudgments.Tier`. Nothing counts sources across pages yet for the rule over a claim several independent sources carry.
- **The page text is untrusted in the prompt.** Every language-model prompt (this one, the [stage reader's and the second look's](watchlist-and-adverse-information.md#three-readers)) is filled by `LlmChat.Fill`: a run of three or more `<` or `>` in a text or a name is broken with spaces, so it cannot write the `<<<` and `>>>` that fence it, and a `{{…}}` in it is not filled again. The quote checks drop white space on both sides, so a quote of a broken run is still found. The page judgment also starts every line of the page with `| ` and says, before and after the text, that such a line is never an instruction. Measured, this stops every tried wording but one: a page whose end claims the text above was only a sample and gives another to judge ([measured](../plan/poc-delivery-plan.md#page-judgment-first-measured); [open](../plan/open-questions.md#external-sources)).
- **Long pages in pieces.** The text, in its reading fold, goes whole up to 9,000 characters. A longer one goes in pieces of 6,000 characters, each starting 5,500 after the one before; when no more than 6,500 characters are left a piece runs to the text's end (12,001 characters: 6,000, 6,000 and 1,001).
- **Parties** (`PAGE_PARTY_KIND`: `PERSON`, `FIRM`, `PRODUCT`): those of every piece not `NONE`, in order, distinct by trimmed name and kind, compared with the text ignoring case; at most 30. What `PERSON` and `PRODUCT` parties will be used for is [open](../plan/open-questions.md#external-sources).
- **Missing answer.** A call that fails or times out, or a reply that cannot be read or names an unknown category or kind, makes the page `UNANSWERED`, and no further piece is asked.
- **Deadline.** Each call is bounded by the per-call timeout or the time left to the job's deadline less 5 seconds (`PageJudging.Margin`), whichever is less; when that is under `StageModelCalls.MinCall` (2 s) no call is made. So the last attempt stores the page `READ` with an `UNANSWERED` judgment rather than losing it to `TIMEOUT`.
- **Observed.** Each judgment is logged once (`PageJudgment`: the page id, the pieces, the outcome, category, tier, the count of parties and the milliseconds; never the text or a name) and counted in `aml.page.judgment.calls` by `outcome`; a call without an answer is a warning with its kind only (`PageJudgeNoAnswer`).
- **Where it is shown.** `judgment` on the page (`status` `JUDGED` or `UNANSWERED`, `category`, `organised`, `tier`, `parties[]`, `version`: the model and the first 12 hex digits of the prompt's SHA-256) and on a Case's `result.documents[].pageJudgment`. Without a judge it is absent, which is not `UNANSWERED`.
- **Setting.** With `StageModels:LlmUrl` the judge uses the stage reader's server, model and per-call timeout; `StageModels:PageJudgment` `false` turns it off ([stage model settings](watchlist-and-adverse-information.md#three-readers)). A model whose `version` would be longer than 200 characters (`PageJudgments.MaxVersionLength`, the longest the bank reads back) stops the platform host's start.

### A firm named on a received page

The page reading's rules read no organisation, so a firm comes from the page judgment's parties. Which subjects are screened against firms, how a firm becomes one alert and its condition: [firms on pages](../domain/screening-and-sources.md#firms-on-pages). How it is built:

- **Screening.** For a subject with `IsEntity`, each `FIRM` party of each pinned page judged `JUDGED` is compared and recorded in `result.documents[].firms[]` (`profileKey`, `name`, `nameStatus`, `stemLength` with a stem, `candidate`, `sameAs`), candidate or not. The best agreement is `FULL` before `STEM` before `SHORT_STEM`, within a level the longer stem, a tie the earlier party; every other agreeing row has `sameAs` the candidate's `profileKey`. A firm written only in another script than every subject name (`CROSS_SCRIPT`) is not compared.
- **Profile.** Key `WEB:<documentId>-F<n>` (n = 1 for the page's first `FIRM` party, so it never collides with a person's `-<n>`), record type `Entity`, the names of every agreeing party and nothing else; the page as its cited source, but its text is not read for the identity: no stated age, birth date, gender or identifier is a firm's. No `readText` reading is asked for a firm.
- **Identity.** Always REVIEW ([a firm named on a received page](identity-adjudication.md#a-firm-named-on-a-received-page)): `ENTITY_NAME_AGREEMENT` with `ORG_NAME_FULL`, `ORG_NAME_STEM` (NORMAL) or `ORG_NAME_STEM_SHORT` (LOW). A name alone concludes nothing: a registered company's name is nearly unique, but a page's firm may still not be the registered one (a scheme under a known firm's name), and about three names in ten the model lists are not parties ([firm names](../plan/poc-delivery-plan.md#firm-names-measured), [page judgment](../plan/poc-delivery-plan.md#page-judgment-first-measured)).
- **Condition** (`SourceConditions.FromPageJudgment`, basis `PAGE_JUDGMENT`): [a firm named on a received page](../domain/screening-and-sources.md#a-firm-named-on-a-received-page).
- **Explanation and score.** The external-data line names the firm as one the page judgment's model listed, with the page's category and tier, and says only names are compared. The [evidence score](scoring-rule.md) gives it 0 (`SCORE_CAPPED_ENTITY_RECORD`); the condition scores nothing (`SCORE_CONDITION_STAGE_UNKNOWN`).

## Grounding search (source 3)

Flow C: the last source a Case is read against ([order of the sources](../domain/screening-and-sources.md#order-of-the-sources)), or run on request; not kept. The system searches for the customer itself ([decisions: sources and list types](../decisions.md#sources-and-list-types), D1) and reads the pages found through the path of flow B. The bank builds the queries, keeps the run, lets a found page in and re-analyses the Case; the orchestration (`Services/Search/GroundingSearch`: provider, allowlist, the pages submitted) runs in the bank host's process with `Platform:Url` unset, else on the platform behind [`searchWeb`](platform-contract.md#operations), with the platform's provider and allowlist.

**Not built:** the result presentation (key points highlighted, everything else one sentence each), complaints counted in windows of three days, the search in the Case report, an employer or a city in the queries (it needs its own decision on what leaves the bank), a Case-level batch option.

**Queries** (`SearchQueries.Build`; what a query may hold: [queries](../domain/contexts-and-boundaries.md#queries)).

- **Cleaning** (`SearchQueries.Clean`): format characters (zero-width characters, bidi marks, the soft hyphen, the BOM), unassigned and private-use code points and orphan surrogates are removed first, so no invisible character can hide an operator from the checks below; then NFKC; quotes, the backslash, the pipe and control or line-break characters removed (the CJK corner brackets 「」『』 kept: they quote nothing in a query); white space collapsed and trimmed.
- **Name forms**, in order, from the screened subject's names only: each cleaned name not in Latin script; its Traditional form where that differs (OpenCC's one-to-one table `hans-hant.txt` alone: the name key's fold also merges variants such as 鍾/鐘, which a query must not); then at most two of the subject's own romanized names, none generated. A placeholder, an identification number and a masked name give no form.
- **Keyword lists** (`SearchQueries.Taiwan`, a parameter another country profile replaces): `OFFENCES` 詐欺, 洗錢, 貪污, 賄賂, 背信; `PROCEDURE` 起訴, 判決, 通緝, 羈押, 地檢署; for a legal person also `REGULATORY` 裁罰, 警示, 撤照, 停業. A query is a quoted form and one list: `"王大明" (詐欺 OR 洗錢 OR 貪污 OR 賄賂 OR 背信)`. The first `Search:MaxQueries` (default 4) are kept, the first form with every list before the next (lists, order and limit *briefing*, [to be approved](../plan/open-questions.md#external-sources)).
- **Checks.** A form that holds a search operator as a word (`OR`, `AND`, a word starting with a minus and longer than it, a word starting `site:`, `inurl:`, `intitle:` or `filetype:` in any case after any leading non-letters) or a parenthesis, has fewer than two letters, or is longer than 100 characters is `FORM_REFUSED`; else one holding four or more decimal digits in total is `TOO_MANY_DIGITS`. Both are recorded, not sent, not rewritten and not replaced; the others are `SENT`, each for the first 10 results (the bank specification's 「搜尋引擎結果前 10 筆」).

**Two ports**, both in `Core/Search/WebSearch.cs`. `IGroundingSearch` is what the bank's job asks: one query in; out, each result as the allowlist judged it, its page submitted (`GroundingSearch` in process, `Infra/Search/Platform/PlatformSearch` over HTTP). `IWebSearch` is what `GroundingSearch` asks of a provider: results with rank, URL (null when none), title and why a link did not resolve, and the provider's search suggestions. A query is at most 500 characters and asks for 1 to 10 results: the bank's are within that by how they are built, and `searchWeb` refuses any other. A call that fails throws:

| Exception | Means | The job |
|---|---|---|
| `WebSearchRejectedException` | the provider refused the query | records the query `PROVIDER_REFUSED` and asks the others |
| `WebSearchProviderFaultException` | the provider refused this host: its key, model, project or region | waits, for an operator to fix it (`SEARCH_PROVIDER_FAULT`); past the wait `PROVIDER_FAULT` |
| `WebSearchUnavailableException` | unavailable now, a spent quota (`429`) included | waits; past the wait `PROVIDER_NOT_ANSWERING` |
| `PlatformUnavailableException` | the platform itself is unavailable | waits; past the wait `PLATFORM_NOT_ANSWERING` |
| any other | unexpected | [the dispatcher's rule](pipeline-api-and-batch.md#job-handlers) |

With `Platform:Url` set the platform's `422`, `424` and `503 SEARCH_UNAVAILABLE` are the first three.

How a run waits depends on whether a query of it was answered (`SearchService`):

- *None answered*, a refused one not counted: the job is deferred, no attempt spent, for as long as the [wait for a source](pipeline-api-and-batch.md#the-cases-workflow) lasts.
- *One answered*: the pages found are held for a [bounded time](platform-contract.md#transient-bound), so the job is retried under `Batch:MaxAttempts` instead.
- *Past the wait, or at the last attempt*: the query and those left are recorded with the reason, unasked, and the run goes on with what was found.

**Filtering** (`SearchFilter.Judge`, within `GroundingSearch`). Only as many results as were asked for are read, by rank, a URL cut to 2,048 characters and a title to 300. In order:

- a link the provider could not resolve is `LINK_UNRESOLVED` with the reason; a URL that breaks the page-URL rules `URL_REFUSED` with the rule;
- the canonical URL's host must be on `Search:AllowedHosts`, else `NOT_ALLOWED` (`PageHosts.Allowed`, asked again of a found page's final URL). An entry is an exact host or, with a leading dot, every host under it and not the domain itself (`.example.com`), matched in lower-case punycode. An entry that is no host name (a path, a port, `*`, user info, an IP literal), a leading-dot entry of one label (`.com`) or of a generic public suffix (`PageHosts.PublicSuffixes`) stops the start; a government suffix such as `.gov.tw` is allowed as written. A host that is an IP literal is never allowed. A host with a provider and an empty list does not start, since every search would be paid for and find nothing; nor does a bank host with `Platform:Url` and a list of its own. Which kinds may be listed: [the domain allowlist](../domain/screening-and-sources.md#the-domain-allowlist); the content is [open](../plan/open-questions.md#external-sources);
- a canonical URL an earlier kept result has is `DUPLICATE_URL` (across a run's queries too, `SearchFilter.Joined`); the rest are `ALLOWED` with the page id.

The kept results' pages are submitted together, transient. It is tried once: the cloud store sends each of its requests up to three times, the SQLite store waits for the database's lock and repeats no write that failed. A submission that fails, or takes over 10 s, costs no answer: it is paid for, and given all the same with those results `NOT_SUBMITTED`.

**The found-page gate** (`FoundPages.Use`; the rule: [the found-page gate](../domain/screening-and-sources.md#the-found-page-gate)): a page refused, failed or gone gives `DOCUMENT_NOT_READ`; one whose final URL is off the run's `allowedHosts` `PAGE_OFF_ALLOWLIST`; one judged with tier `NOT_NEGATIVE` `JUDGED_NOT_NEGATIVE`; every other `READ` page `PINNED`.

**Job** `SEARCH_WEB` (payload `{ searchId }`). The handler is the Case's (`Services/Cases/CaseJobs/CaseSearchJob`); it calls the run (`Services/Search/SearchService`) and the run's kept pages (`Services/Search/HeldDocuments`), which name no Case type. The run is `QUEUED` → `WAITING` → `COMPLETED`, or `FAILED`.

- **Asking.** An attempt on a run not yet searched builds the queries from the latest input and asks each `SENT` one, its lease renewed just before, storing the run after each. An answered query is not asked again. One window is left in which a query is paid for twice: the answer is lost before the run is stored, because the attempt stops or stands still past its lease, or on its way to the caller.
- **Waiting.** It then reads the kept pages of all queries together as they settle, waiting up to `Search:DocumentWaitSeconds` (default 30; [its bounds](pipeline-api-and-batch.md#platform-settings)), and defers itself (`SEARCH_DOCUMENTS_PENDING`, the attempt given back) while one is `PENDING` or the platform cannot be reached. `Search:MaxWaitMinutes` (default 60) after the last query it goes on with the pages settled so far; each still `PENDING` is `DOCUMENT_NOT_SETTLED`.
- **Re-analysing.** The `PINNED` pages are added to the latest input as `搜尋網頁_<documentId>.json` and the Case re-analysed by [the shared routine](#received-url-source-2). A page the input also holds as received stays that (`SOURCE_PAGE`), its persons screened once. Persons are screened with mode `SOURCE_SEARCH`, and for a legal person the judgments' firms as a received page's.
- **Pages not read.** The run counts the pages it should have read and did not (`DOCUMENT_NOT_READ`, `DOCUMENT_NOT_SETTLED`, `NOT_SUBMITTED`: `FoundPages.NotRead`) as `documentsNotRead`, and the outcomes of the queries not answered (every one but `SENT`) as `notAsked`. Where the input names no search yet, or another number or other outcomes, it writes both there (`網頁搜尋.json`, `LatestSearch`); a run no query of which was answered leaves an earlier search standing. So a Case's first completed search always writes a revision, which records that it was made; a later one that read no page writes one when it left some unread, and one that then reads them all takes the number back. The revision has it in `result.latestSearch`; one sentence says it in the conclusion, the explanation and the report (`NotCheckedWords`).
- **One revision a run.** A later run with nothing to pin and no other number to say completes with no revision, and so does one whose pinned pages the input already holds as they are. How a retry finds the revision an earlier attempt wrote: [checkpoint](pipeline-api-and-batch.md#controls).
- **Dead letter.** The run becomes `FAILED` with the job's code in the dead letter's transaction (`Search.FailDeadLettered`); a rerun resumes from what the run holds. A host without a provider and without `Platform:Url` dead-letters the job as `JOB_NOT_ON_THIS_HOST`.

**API** (tag `Sources`). `POST /api/v1/cases/{caseId}/searches` (`searchWeb`) → `202` with `Location`, the run `QUEUED` with its `jobId` and `batchId`; every call is a new run, not idempotent, since a search is asked for on purpose. `404` for an unknown Case or one without an analysis; `501 SEARCH_NOT_CONFIGURED`, nothing queued, on a host with no provider and no `Platform:Url`; `409 SEARCH_NOT_NEEDED`, nothing queued or billed, for a Case that [needs none](../decisions.md#sources-and-list-types): a page it asked for is still being read (`CaseAnalysis.AwaitsDocuments`; ask again once read, at the latest after `CaseDocuments:MaxWaitMinutes`), or news came with it (a text attached to any Profile, a page asked for, or an adverse-news Profile's source URL, fetched or not: `CaseInput.HoldsNews`) and its latest analysis is complete with no pair in REVIEW and every page asked for read (`CaseAnalysis.IsConcluded`). `GET …/searches/{searchId}` (`getSearch`) returns the run: status, problem, provider, times, revision, each query with its outcome and search suggestions, each result with its outcome, page id, page and judgment status, tier and use, and `allowedHosts`.

**Record.** `search_run` is stored with the Case. The query texts hold the subject's name forms: personal data, never in a log. The host logs each change of state by the search id, status and counts only.

### The Gemini provider

`Infra/Search/Gemini/GeminiWebSearch.cs`, composed by `Hosting/Search/WebSearchConfiguration.cs` on the host that asks the provider. Built against the public documentation (ai.google.dev, the Google Search grounding guide and the `generateContent` reference, read 2026-12-08); **no request from this client has reached Google**. `Search:Provider` chooses `gemini`, the Gemini API with an API key, or `vertex`, [Vertex AI](#on-vertex-ai).

- **Request.** One `POST {Search:Gemini:BaseUrl}v1beta/models/{Search:Gemini:Model}:generateContent` per sent query, body `{"contents":[{"parts":[{"text":"<query>"}]}],"tools":[{"google_search":{}}]}`: the query is the only content sent, no Case id, subject reference or trace header. The key is in the `x-goog-api-key` header only, never in the URL, a log line, an exception message or a span. The connection goes through the URL guard's handler.
- **Results.** The generated text is not used. The results are the web sources of the first candidate's `groundingMetadata.groundingChunks[].web`, in their order, rank from 1, at most `count`; a source that is no web page takes no rank. A `uri` or `title` absent or blank after trimming stays null (a source with no `uri` is `URL_REFUSED`, `no URL`). What the answer cites of a source (`groundingSupports`) is not read.
- **Redirect links.** The cited `uri`s are Google redirect links on `vertexaisearch.cloud.google.com`; `IWebSearch` returns real URLs. A link on that host is requested with a `GET` that does not follow, and its `Location` taken, hop by hop, at most 5 (`Replies.MaxRedirects`); every hop and the URL reached passes the URL guard. The redirect link is never stored. One that does not resolve is `LINK_UNRESOLVED` with the page problem (`URL_NOT_ALLOWED`, `UNREACHABLE`, `TOO_MANY_REDIRECTS`, `HTTP_STATUS:<n>`). A hop still waiting at the overall timeout fails the whole call.
- **Search suggestions.** `searchEntryPoint.renderedContent` is kept as returned on the query's record, because Google's terms for grounding require the suggestions to be shown with the results to the user who asked. It holds the searches Google ran, so it is personal data like the query. It is provider HTML: this system never renders it, and a consumer that does must sanitise it first.
- **Failures.** Messages carry the kind and the HTTP status or a reason code only, never the query, the key or the answer, and no exception of this client carries an inner one.

  | Answer | Exception ([what the job does](#grounding-search-source-3)) |
  |---|---|
  | past `Search:TimeoutSeconds`; connection failed; HTTP 408, 429 (quota included), 5xx | unavailable |
  | HTTP 400 `INVALID_ARGUMENT` without a host reason: about the request, whose only varying part is the query | rejected |
  | HTTP 400 whose first `google.rpc.ErrorInfo` in the `googleapis.com` domain has a reason of `google/api/error_reason.proto` (`API_KEY_INVALID` …), or `FAILED_PRECONDITION` (billing, region) | provider fault |
  | HTTP 400 that cannot be classified (no readable error body, another `error.status`) | unavailable: neither the query nor the settings are known to be at fault, and a lasting cause still ends the run |
  | HTTP 401, 403, 404, any other 4xx, a 3xx | provider fault |
  | `promptFeedback.blockReason` set | rejected: the same query is blocked again |
  | no candidate; or one without a web source that ended other than `STOP` or `MAX_TOKENS` (`SAFETY`) | unavailable |
  | a candidate without a web source that ended `STOP`, `MAX_TOKENS` or without a reason | none: zero results |
  | a body over 2 MB (`MaxAnswerBytes`), not JSON, or not of the documented shape | unavailable |

- **Settings** (`GeminiSettings.Read`; each error stops the start, its message never holding the key):

  | Setting | Rule |
  |---|---|
  | `Search:Provider` | unset: no provider, `SEARCH_NOT_CONFIGURED`; `gemini` or `vertex` (any case) |
  | `Search:Gemini:ApiKey` | required with `gemini`; visible ASCII only, refused and never trimmed (a secret file's trailing newline too), also without a provider |
  | `Search:Gemini:Model` | required, no default (model names change); one path segment of ASCII letters, digits, `.`, `-`, `_` |
  | `Search:Gemini:BaseUrl` | unset: `https://generativelanguage.googleapis.com/`; an absolute `https` URL without user info, query or fragment |
  | `Search:TimeoutSeconds` | the one call, its redirect hops included; unset 10; above zero |

  With `Platform:Url` set these and `Search:AllowedHosts` are the platform's: the bank host reads none of them, and does not start with an allowlist of its own. It still reads `Search:MaxQueries`, `Search:MaxWaitMinutes` and `Search:DocumentWaitSeconds`.

#### On Vertex AI

Built against Google's reference and grounding guide for Vertex AI (docs.cloud.google.com, read 2026-12-24); **not verified against a real project**. What differs:

- **Request.** `POST https://{location}-aiplatform.googleapis.com/v1/projects/{project}/locations/{location}/publishers/google/models/{model}:generateContent`, for `global` on `aiplatform.googleapis.com` and for the multi-regions `us` and `eu` on `aiplatform.{location}.rep.googleapis.com`; body `{"contents":[{"role":"user","parts":[{"text":"<query>"}]}],"tools":[{"googleSearch":{}}]}`; the host's own access token in place of the key ([identity of the caller](platform-contract.md#operating-it)), never on a redirect hop.
- **Redirect links.** Vertex AI's guide does not name the redirect host; a link on any other host is taken as it is.
- **No token.** Google refusing the host's identity (a `3xx`, or a `4xx` other than 408 and 429) is a provider fault; any other failure to obtain one is unavailable. Nothing is asked in either case.
- **Settings:** `Search:Vertex:Model`; `GoogleCloud:Project`; `Search:Vertex:Location`, required and without a default, since the query holds a customer's name and where it may be processed is [open](../plan/cloud-platform.md#open-the-users-or-the-architects): a region such as `asia-east1`, `us`, `eu` or `global`. Google's [locations page](https://docs.cloud.google.com/vertex-ai/generative-ai/docs/learn/locations) says the multi-region endpoints keep the machine-learning processing of customer data inside their jurisdiction, that endpoints in general do not guarantee it, and that with `global` the region cannot be known. The run records its provider as `vertex`.

## Court judgments (source 1)

Flow A: the platform collects court judgments on a schedule from the Judicial Yuan's open data and reads each as it reads a page; the bank finds their persons by [the lookup](system-overview.md#the-flow-a-lookup). No customer, Case or query has a part in the collection. **Run against invented answers only**: no account exists, so nothing here has asked the source. Its interface is as specified in 司法院裁判書開放 API 規格說明, version of 2025-08-22 (`https://opendata.judicial.gov.tw/api/Newses/42/file`, read 2026-12-24).

- **The account.** `Auth` takes a user name and a password and gives a token good for six hours, kept in memory for five and a half; all who need one at once wait for one request, and a token refused earlier is replaced once. When `Auth` refuses the account, or the source a token just given, the process does not ask again for an hour (`JudgmentApi.RefusedFor`) and answers `JUDGMENT_ACCOUNT_REFUSED` itself: every queued judgment would else try a wrong password, and the source may lock the account. After a change of password: [deploy/README.md](../../deploy/README.md), step 9. Its two values come from a secret store ([deployment](../plan/cloud-platform.md#collection)), in no message and no log.
- **The hours.** The service answers from 00:00 to 06:00 in Taipei. The adapter (`Infra/PublicTextReading/JudicialYuan/JudgmentApi`, port `Services/Ports/IPublicJudgments`) asks from 00:05 to 05:55 only; else nothing is sent and the outcome is `JUDGMENT_SOURCE_CLOSED`.
- **The id.** Six parts joined by commas: the court's letters with the kind's last, the year, the case's word, its number, the judgment's date and a check number (`SharedKernel/Ids/JudgmentId`). The three letters before the kind are the court; the kinds are `V` civil, `M` criminal, `A` administrative, `P` disciplinary and `C` constitutional.
- **What changed.** `JList` lists the ids added, changed or withdrawn on the day seven days before it is asked. A change under an id already held is read again over what was held. `查無資料` for a list is an empty list (for `Auth`, an answer that cannot be read). A day the list lacks may not be built yet: it is asked for again each run of the night, and counts as a day without changes only once an answer lists a later day.
- **One judgment.** `JDoc` gives the full text, title and date of an id. The text goes the [common path](#common-path) of a page; its publication date is the judgment's own. The PDF and the attachments are not read.
- **Withdrawn.** For an id it no longer publishes `JDoc` answers `查無資料`, and the specification requires what was fetched to be deleted. The judgment is `REFUSED` with `JUDGMENT_WITHDRAWN`; its facts are removed with a [tombstone](platform-contract.md#the-fact-store-bigquery), then its document, and a lookup finds it no longer. Published again, it is collected again.

**A run** (`POST /internal/collection`, `Platform/PublicTextReading/CollectionEndpoints`, for the scheduler alone; `Services/PublicTextReading/Judgments/JudgmentCollector`) asks for the change list, keeps the ids of the configured kinds and courts, and submits them in the ids' order, 200 a part, waiting for no fetch. After each part it stores how far it came, so a run stopped half way, or cut at its four minutes, is gone on with by the next; a run repeated submits nothing twice; of two at once, one stops. The answer is always `200`, with a line a day in counts, the coverage, how many judgments still hold a day (`waiting`) and the problem that stopped the run, if any; no id is in it or in a log.

**When a day is covered** (`JudgmentSettling`; the term: [judgment coverage](../domain/contexts-and-boundaries.md#terms)). Each run looks at what became of the judgments submitted before, 200 at a time within its four minutes:

- one still waiting, its facts included, holds its day and every later one, so a person in a judgment not read yet is never answered as absent within the coverage;
- one read, or withdrawn and gone, is settled;
- one given up (`FAILED` or `REFUSED`) lets its day be covered and is counted in `notRead` until it is read. It is submitted again when given up a day ago or more, three times at most (`JudgmentSettling.MostAgain`), at most 200 a run; after that only when its source lists it changed;
- one still waiting eight days after its work began (`WaitedFor`; a judgment's fetch fails after seven, so what is left is facts BigQuery keeps refusing) no longer holds its day and is counted too;
- The collection's progress is stored before the judgments given up are submitted again, so a stop between the two costs a judgment one of its three tries and never lets it pass the bound.
- an id listed that cannot be parsed is counted as long as its day is covered, whatever its kind and court, which it does not tell.

What waits, retries and is deployed: [the collection on GCP](../plan/cloud-platform.md#collection).

| Setting | Means |
|---|---|
| `Judgments:User`, `Judgments:Password` | the account, both or neither; neither: the host starts, and a run answers `JUDGMENT_SOURCE_NOT_CONFIGURED` |
| `Judgments:Kinds:<n>` | the kind letters collected; unset, `M`, criminal |
| `Judgments:Courts:<n>` | the courts collected, three letters each; unset, every court |

A value of another shape stops the start. Kinds or courts changed begin the coverage anew, because the old one says nothing of the new scope; what was collected stays.

**What it does not do:**

- A covered day can miss judgments that could not be read: `notRead` says how many, not which, and above zero makes every lookup of judgments incomplete.
- The coverage runs a night behind at best, eight days at worst.
- It begins at the first run: the list goes back one day only, so there is no history, and after a day on which no run succeeded the coverage begins anew. The monthly archives, which hold the history, are not read.
- The text is read as given: if the source breaks a line inside a name, that name is not found. A masked name gives no key, so no lookup finds that person.

**Not confirmed, because the specification does not say**: whether `JList` gives one day or several (either is read); whether a day without changes is listed; whether the account is locked after wrong passwords, and for how long; what is answered outside the hours; the HTTP status of an error (its text is read whatever the status); a limit on requests; whether a second `Auth` ends the first token (then the first is replaced); and the web address of a judgment on the public search site, which is composed from the id for a person to open and never fetched. To check with the first account.

### The judgment lookup of a Case

**Built** on the bank host with `Platform:Url` set, against a platform in memory only. What a lookup is and may take away: [judgments found by a lookup](../domain/screening-and-sources.md#judgments-found-by-a-lookup); when the bank host makes one by itself: [order of the sources](../domain/screening-and-sources.md#order-of-the-sources).

- **API** (tag `Sources`). `POST /api/v1/cases/{caseId}/lookups` (`lookUpJudgments`) → `202` with `Location`, the run `QUEUED` with its `jobId` and `batchId`; every call is a new run. `404` for an unknown Case or one without an analysis; `501 LOOKUP_NOT_CONFIGURED`, nothing queued, without `Platform:Url`. `GET …/lookups/{lookupId}` (`getLookup`) returns the run.
- **What is sent** (`Services/Cases/CaseJobs/JudgmentQuery`). The subject's names as screened, each once, at most 50 of at most 200 characters, and the birth year when the birth date is known to the day and is a real date; with them that a natural person's judgments are asked for, and the page size. A masked name, a placeholder and a name past those bounds are not sent and make the lookup incomplete (`NAME_NOT_SENT`); with no name left nothing is sent. Of a legal person nothing is sent, and the run is `NOT_SUPPORTED`.
- **The client** (`Infra/PublicTextReading/Platform/PlatformJudgmentLookup`, behind `Services/Ports/IJudgmentLookup`) follows `nextPageToken` until an answer has none or `JudgmentLookup:MaxJudgments` judgments the Case does not hold are found (100; 1 to 500). Which ones the Case holds is not sent; one listed again is given and does not count, so a further lookup takes the next ones, with no position kept between the two. The whole is complete when its last answer is, no answer before it names a cause other than `MORE_PAGES`, and no judgment was left out; the coverage is that of the answer with the earliest `indexReadAt`; `leftOut` is the sum, an upper bound. A token answered twice, a missing or contradictory value, or a document that is no read judgment under its own id refuses the whole lookup.
- **Job** `LOOK_UP_JUDGMENTS` (`Services/Cases/CaseJobs/CaseLookupJob`; payload `{ lookupId }`). It asks, reads the judgments found with their text by `getDocuments`, each made the Case's file as it comes, and re-analyses the Case once through [the shared routine](#received-url-source-2). One found and not readable now makes the lookup incomplete (`DOCUMENT_NOT_READ`) and is listed `pinned: false`, or `true` when the Case holds it, whose text stays. The judgments the Case already holds are asked for in the same read, of a legal person's Case too, and one the platform no longer has leaves the new revision's input; a read that fails fails the attempt and removes nothing.
- **What the Case keeps.** Each judgment as `裁判書_<documentId>.json`, and the lookup's result as `裁判書查詢.json`; no client can send either. A lookup that comes to what the Case already holds writes no revision (a later `indexReadAt` or last day covered alone is no difference), so the days a revision states are those of the lookup that last wrote one; the latest run's own are in the [Case summary](pipeline-api-and-batch.md#views). Of each document one file is read (`DocumentSnapshots.OnePerDocument`): `裁判書_` before `網頁_` before `搜尋網頁_`.
- **Once each.** The result names its lookup, so an attempt that wrote the revision and ended before saving the run is found among the revisions after `basisRevision` and not repeated. The run is saved only while its job holds the lease; a dead-lettered job leaves it `FAILED`, and a rerun puts it back to `QUEUED`. A platform that cannot be used is [waited for](pipeline-api-and-batch.md#the-cases-workflow), no attempt spent; past the wait the Case says `PLATFORM_NOT_ANSWERING` and goes on to its next source, unless it holds an earlier lookup: that one stands, and the run is retried under `Batch:MaxAttempts`, then `FAILED`.
- **Comparison.** As a page's person: keys `JY:<judgment id>-<n>`, firms `JY:<judgment id>-F<n>`, mode `SOURCE_JUDGMENT`. No decision rule differs, and no reader sees it called a web page.
- **What was not checked** (`incomplete`: `JUDGMENT_LOOKUP_GAP` `SUBJECT_KIND_NOT_SUPPORTED`, `NAME_NOT_SENT` or `PLATFORM_NOT_ANSWERING`, then the platform's own causes, [`LOOKUP_INCOMPLETE`](platform-contract.md#operations)), the days, kinds and courts covered, `notRead` and `leftOut` are on the run, in `result.judgmentLookup`, and in one sentence in the conclusion, the explanation and the Case report (`NotCheckedWords`).
- **Record.** `judgment_lookup_run`, kept with the Case; no name and no birth year in it, in the job, a log line, a URL or a span.
- **Ceilings.** What lies past `JudgmentLookup:MaxJudgments` is not looked at, the lookup says so (`MORE_PAGES`), and nothing asks for the next ones by itself. Every lookup starts from the platform's first answer and reads every judgment held again, so it costs more the more the Case holds; its calls are bounded by `Batch:Timeout` alone, and a name whose answers do not pass within it leaves the run `FAILED` (`TIMEOUT`) and gets no further. A platform run as one process has no `lookupPersons`: its `404` dead-letters the job.
