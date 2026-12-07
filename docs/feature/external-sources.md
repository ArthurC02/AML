# External Sources

> Modules: Extraction and Data Quality, Candidate and Identity Adjudication. The three sources and their build order are decided ([decisions: sources and list types](../decisions.md#sources-and-list-types)). The received URL path is built; what is marked *proposed* below, and the grounding search and judgments, are proposals, not approved (status per source: [PoC delivery plan](../plan/poc-delivery-plan.md#state)). This page describes the PoC's one-application design; where the parts run later is the [target architecture](system-overview.md#deployment). Which facts on a page are worth reading at all: [what evidence is worth reading](system-overview.md#what-evidence-is-worth-reading).

Besides the Sanction / PEP list Profiles, the customer is matched against three external sources:

| # | Source | Starts from | Half ([operating architecture](system-overview.md#operating-architecture)) | Build order |
|---|---|---|---|---|
| 2 | a news page whose URL is received | the URL | Data Processing (the page); the Case links it | first |
| 3 | grounding search | the customer's name and keyword lists | Runtime Query (the query holds the customer's name) | second, on the page path of 2 |
| 1 | court judgments from the Judicial Yuan open data | a periodic fetch | Data Processing | last |

Each ends as source Profiles matched like a list Profile, so identity, source condition, [scoring rule](scoring-rule.md) and explanation do not change per source.

## Common path

```text
fetch ─► text ─► persons (attributes, events, stage; with location) ─► source document + source Profiles (namespace)
      ─► candidates for a Case ─► identity score ─► condition score ─► pair result ─► explanation [S#]
```

1. **Fetch**: [fetching](#fetching).
2. **Text**: [main text](#main-text-of-a-web-page), [PDF text](#pdf-text), [publication date](#publication-date).
3. **Persons**: [persons](#persons).
4. **Source document and source Profiles**: [source document](#source-document-and-source-profiles).
5. **Candidates**: [candidates](#candidates).
6. **Identity, condition, score**: [identity, condition, score](#identity-condition-score).
7. **Explanation**: [explanation](#explanation).

`Infra/Web` fetches pages and PDFs and keeps their readable text. A received URL is fetched and read by `WebPages.ReadAsync` in the `FETCH_PAGE` job; a Case that names the page reads its stored text and never fetches it ([matched against the customer](#matched-against-the-customer)). The same code gathers training and evaluation text for the news models ([sources whose text may be used](#sources-whose-text-may-be-used)); the grounding search and judgments will read pages through it too.

### Fetching

`PoliteFetcher` fetches as a well-behaved crawler.

- **URL guard.** Every request, each `robots.txt` request and every redirect hop included, first passes `UrlGuard` (`Infra/Web/UrlGuard`, a trust boundary: the URL is someone else's input). It checks the URL and every address its host resolves to; its rules are in [external lookups](system-overview.md#external-lookups). Host names resolve through a function the caller gives (the system DNS in the API, a table in tests), so no test touches the network.
- **robots.txt** (RFC 9309), read once per site and at most 512 KiB of it:
  - The groups naming the crawler's product token (`AmlPoC-research` in its agent string) are followed, else the `*` groups. Lines such as `Sitemap` neither belong to a group nor end one.
  - The longest matching `Allow` or `Disallow` wins, and `Allow` wins a tie. `*` matches any characters and a final `$` ends the path.
  - Rules are compared with the path as sent, percent-encoded. A rule written in Chinese (`Disallow: /政策/`) matches.
  - A missing `robots.txt` (4xx other than 429) allows everything.
  - A failing one (5xx, 429, unreachable, timed out) means the site is not crawled for now. The failure is not remembered, so the next request asks again.
- **Delay.** Between requests to one site it waits the configured delay (1 s in the API) or the site's `Crawl-delay` (at most a minute) if longer. The `Crawl-delay` holds from the `robots.txt` request on. Times come from the injected `TimeProvider`.
- **Redirects.** It follows them itself, at most 5. Each hop is a new request to its own site, under that site's `robots.txt` and delay.
- **Time limit.** Each request, `robots.txt` and each hop included, has 30 s (`PoliteFetcher.RequestTimeout`, on the injected `TimeProvider`) from sending it to the end of its body; the site's delay before it does not count. A request past it is a connection that timed out: `UNREACHABLE` for a page, `ROBOTS_UNAVAILABLE` for a `robots.txt`. So a site that drips its body holds that site's other fetches for at most the limit.
- **Replies.** Only HTML and PDF (media type case-insensitive; `application/x-pdf` counts as PDF). It stops reading past 10 MB.
- **Agent.** Every request carries a generic agent name and no contact details.
- **Result.** Never a bare failure or a silent null: the page, or the [page problem](#received-url-source-2) that stopped it (`ROBOTS_DISALLOWED`, `ROBOTS_UNAVAILABLE`, `URL_NOT_ALLOWED`, `UNSUPPORTED_MEDIA_TYPE`, `TOO_LARGE`, `TOO_MANY_REDIRECTS`, `HTTP_STATUS:<n>`, `UNREACHABLE`), marked transient when asking again later may help.

Politeness is per site. A site is the URL's host and port whatever the scheme, so http and https of one host are one site. One fetcher serves the host.

- It sends one request at a time to a site, read to its end before that site's next request starts and spaced by the site's delay.
- Different sites do not wait on each other, so the number of fetches at once is bounded only by the job workers (`Batch:MaxWorkers`).
- A fetch holds one site at a time, so fetches redirecting across each other cannot block each other.
- Concurrent first requests to a site fetch its `robots.txt` once.
- A wait for a site or its delay ends when the job is cancelled.
- Each site's `robots.txt` rules and next request time are kept in memory. Past `PoliteFetcher.MaxHosts` (1,024) sites, the ones no fetch is using and whose delay has passed are dropped; a dropped site's `robots.txt` is fetched again and its delay still holds.
- Ceiling: the state is per process. Several API instances each keep their own, so a site can get one request at a time from each.

The canonical URL is the page's key: lower-case scheme and host (an international name as punycode), no default port, no fragment, no `utm_*` parameter (`PageUrl.Canonical`).

### Main text of a web page

HTML is read by `MainText` (title, main text, one line per block). A page with no main text is refused (`NO_MAIN_TEXT`; also a page nested too deep or not parsed in time). Persons are read from the main text only (not the title), and every offset is into the stored main text.

`MainText` keeps a page's main text and drops its menus, headers, footers, share buttons and link lists. The method follows Readability (Mozilla) and boilerpipe (Kohlschütter et al. 2010):

1. Boilerplate is removed, but only while the element holds less than half the page's text. So a WebForms `<form>` or a wrapper named `no-sidebar` around the whole page stays. Two kinds of element are removed:
   - Elements that never hold content: script, style, nav, header, footer, aside, iframe, form controls and the like.
   - Elements with a class or id token naming boilerplate: nav, menu, footer, header, sidebar, breadcrumb, share, social, related, comment, pager, copyright, print … Whole tokens count, split at spaces, `-` and `_`, so `shareholder-info` is not `share`.
2. Each paragraph-like element with at least 20 characters of its own text gives its parent a score: 1, plus its commas (，、。；,), plus its length in hundreds (at most 3). Its grandparent gets half that score, unless that is above the body (a paragraph right under `<body>`). Text written in a `div` with `<br>` counts, not only `<p>`.
3. The main text is the container with the best score times one minus its share of link text. All links count, so a long link list scores as links.
4. Inside it, any block whose text is more than half link text is dropped (上一則／下一則, 相關新聞).
5. The text has one line per block element and per `<br>`, with spaces collapsed:
   - A line break in the source is a space, except in `<pre>`.
   - Inline elements (a, span, del, ruby …) stay in their line.
   - Table cells of a row are one line, separated by spaces.
6. The title is the first `h1` of the main text. Failing that, it is the first `h1` outside a header or nav, then the page title.

**Court tables.** For a court table whose first column is 被告 and whose headers include 宣告罪名 and 宣告刑, the HTML reader also records the character range of each physical row and the names in its defendant cell.

- Several names may share a single disposition.
- A row with several names and several lines of outcomes stays unassigned. Column spans that combine fields and missing or ambiguous headers also skip assignment.
- The news event classifier can read the original row for a uniquely recognised suspect, up to 200 characters, within its existing query limit. The stronger of the ordinary event reading and the row reading supplies the score. The quote is copied from the read text at that range.
- The rules, legal-stage readers and page evidence all receive the extracted text through the reading fold ([text cleaning](extraction-and-normalization.md#text-cleaning)), which keeps length: the stored text and its hash are the extracted text, and every range and offset points at the same characters of it.

**Decoding and bounds.** A fetched page's bytes are decoded by AngleSharp: a byte order mark, else its meta charset (UTF-8, Big5); a charset given only in the HTTP header is not used. A page uploaded as a Case file is decoded otherwise, without its meta charset ([encoding](extraction-and-normalization.md#encoding)); a page pinned into a Case is its stored text and is not decoded again. Parsing has the time budget of the HTML reader ([extraction](extraction-and-normalization.md)), and a page nesting deeper than 256 levels is refused. Every element's text, link and comma counts are summed once, bottom up, so the rest of the work is linear in the page.

### PDF text

`PdfText` reads a PDF's text in content order (PdfPig), then `PdfText.Unwrap` joins its wrapped lines. The prosecutors' offices publish their press releases only as PDF. An unreadable PDF is refused as `PDF_REFUSED`.

- A page number standing as a page's first or last line is dropped: `- 1 -`, `1`, `第 2 頁，共 3 頁`, `3/3`, `Page 1 of 2`. A number inside the text, such as an amount on its own line, is kept.
- In a document of two or more pages, any line found on at least half the pages (and at least two) is dropped as letterhead or footer. Digits are ignored when lines are compared.
- A PDF of more than 200 pages or 2,000,000 characters is refused. So is an unreadable or encrypted one. Every refusal is a `FormatException`.
- PdfPig has no time or decompression budget of its own; the fetcher's 10 MB cap is the only bound.
- A PDF whose fonts carry no character map yields no usable text.
- `PdfText.Unwrap` joins the lines a PDF wraps inside a paragraph, so a sentence or a name is not split across lines. A received PDF page is unwrapped (`WebPages.ReadAsync`); the external news-model evaluator calls it too. Run it after a PDF's running lines are removed, because those are compared line by line. A line runs on into the next only when all of these hold:
  - it is full: at least 80% of the text's usual line width (the 80th percentile of lines at least 10 wide). A Chinese character, a full-width sign or a symbol a Chinese font sets full-width (○ ※ — “”) counts two; digits, Latin and Greek letters and half-width forms count one.
  - it does not end a sentence: 。！？；：.!?:… optionally followed by closing quotes or brackets (」』”’）)》), or a line ending in 」 or 』.
  - the next line does not open a list item: 一、, （一） or (1), 1、 1. 1．, ①.

  Chinese joins without a space, and so does a number split across lines (新臺幣1 / 00萬元). A Latin word joins the next word or number with a space. A text left as it is: one with fewer than three lines at least 10 wide, or one where 70% of those lines already end a sentence, as a web page's do.

### Site templates

A site prints the same lines on every document: the office's letterhead and English heading, the spokesperson and telephone block, fixed notices. Most press releases are one page, so a PDF's own pages do not show them. Nothing strips them today: no source built reads a site's documents together. A crawler that does would take them together and drop any line found in at least 3 of them and in a fifth of them, ignoring digits as `RepeatedLines.Strip` does for a PDF's pages; two documents sharing a line are not a template.

A received page is not stripped of its site's letterhead: it is read alone, and stripping needs the site's other documents.

### Publication date

`Infra/Web/PublishedDates` sets `publishedOn` and `publishedOnSource` on the page record. A date is read only where a page reliably states it, in this order:

1. **Structured metadata**, read before boilerplate is removed: JSON-LD `datePublished`; `<meta>` `article:published_time`, `og:published_time` or `itemprop="datePublished"`; an element with `itemprop="datePublished"`; a `<time datetime>` outside a paragraph, list item, `aside`, `nav` or `footer` (one in a sentence dates what the sentence tells, one in a list or sidebar another article).
2. **A publication label** with its date in one short element of the page that holds nothing else, outside the main text, read after the depth check and before boilerplate is removed: a template's row `發布日期：`│`2026/9/8 下午 02:15:54`; labels 發布, 發佈, 發稿, 上版, 刊登 or 出刊 with 日期 or 時間.
3. **The head of the main text**, the only place a PDF's date is read: a full date on a line of its own (`2026-11-20 10:30`, `2026年11月20日`, `民國115年11月20日`, `115年11月20日`, `發布日期：…`) or inside a dateline's bracket (`〔2026/11/20 記者／臺北報導〕`) among the first three lines, or such a label ending one of its first five lines (a PDF's letterhead runs into it: `…Press Release發稿日期：115年9月29日`; `新聞稿（115.9.10）`).

After a label a 民國 year may also be written with dashes, slashes or dots (`115-11-20`, `115/11/20`, `115.9.10`), and a 12-hour time (`下午 02:15`) may follow. A date in a sentence is not read.

Not read as a label:

- one preceded by a CJK character, which makes it another label (`預定發布日期`, `原發布日期`, `附件發布日期`; on the measured pages and PDFs every real label starts its line or follows a space or Latin text);
- a label line longer than 200 characters;
- a label in a list, `aside`, `nav`, `footer`, `template` or `noscript`, or under an element whose class or id names boilerplate (`MainText`'s token rule: related, comment, footer …), or inside a link;
- a label on another article's card, however named: one whose nearest block holding a heading holds only headings that are links (`<h3><a href>…</a></h3>`), since it dates another article (a card's date would otherwise become a report date).

The labels skipped do not count toward the 20 looked at. A page whose only publication labels are skipped states none, so its update date may stand in.

Parsing and agreement:

- Dates are parsed by `PartialDate.Parse` as written (an ISO time's own local date), at their precision. A year after 民國 or of three digits is a 民國 year, four digits Western; a bare two-digit year (`26年`) is not read.
- Every date found must agree at its precision. The most precise is kept, `publishedOnSource` `METADATA` or `TEXT` by where it came from.
- A matched date that is no day (day or month 0, month 13, 30 February) makes the date `MISSING`, never a coarser date. So does a line or element holding both a publication and an update label (which date is which is not guessed).

**Update date in its place** ([decisions: sources and list types](../decisions.md#sources-and-list-types)). Only when the page states no publication date at all (every reader above found none; not when they disagree, when a value did not parse, or when a date was no day) does its update date stand in:

- an update label (`更新日期`, `更新時間`, `最後更新` with a colon), read in the same places, forms and skips as a publication label, or `<meta>` `article:modified_time`, `og:updated_time` or `dateModified`;
- the update dates must agree among themselves;
- it is kept with `publishedOnSource` `UPDATE_DATE` and the same bounds (after the fetch or before 1990: `MISSING`);
- it is shown, never a report date: a stated age on such a page is not compared ([identity](#identity-condition-score)).

The report date (`METADATA` or `TEXT`, never an update date) is also the publication date against which the page's events resolve their relative dates (昨日, 去年 …, [news digest](watchlist-and-adverse-information.md#news-digest)), in the stored page record as in the digest of a Case that reads it; without one they stay null. A written year more than one after the report year is taken as misread; without a report date the bound is the fetch date's year in the stored page record and the analysis date's year in the Case's digest, so on such a page the two can differ ([news digest](watchlist-and-adverse-information.md#news-digest), slots).

Dublin Core `DC.Date` is not read at all.

**`MISSING`.** `publishedOn` is null and `publishedOnSource` `MISSING` when:

- none is found, or two disagree;
- a value is present but does not parse (another format, a year after this one); the text is then not asked instead;
- the date is after the fetch or before 1990 (`PageReadings.Published`: after = later than the latest calendar date anywhere at the fetch instant, UTC+14; before 1990 is taken as misread, since it would shift every stated age).

The page is untrusted: each of the first lines and each metadata value is cut to 200 characters (a JSON-LD block to 64K) before matching, and every pattern has a match timeout whose expiry is `MISSING`, never a failed page. The fetch time only bounds the date; it never stands in for it. A page not read has neither.

**Measured** on the real labelled development documents (190: 128 stored HTML pages from six site templates, 33 prosecutors' PDF releases, 29 judgments; counts only):

- a publication date on 55 (`TEXT`: HTML 22 of 128, every page with a publication label; PDF 33 of 33), an update date on 103 (`UPDATE_DATE`: one template that writes no publication label; on each the article's 更新日期, the first in page order, not the site footer's), `MISSING` on 32 (a template of 3 pages whose update label the reader does not reach, and the 29 judgments, whose date stands at their end and is the ruling's);
- where a page states both (22), the labelled update date is the publication date's day on 20, 1 to 30 days later on 1, 31 days to a year later on 1, never earlier;
- `DC.Date` is on 125 of the 128 HTML pages: on the 103 that state only an update date it equals the article's 更新日期 on all 103; on the 22 that state a publication date it is the publication day on 9 and more than two years before it on 13 (every page of one template);
- the card rule changes no date read;
- the check is mechanical, not a person reading each page: a looser independent pattern (any date after a publication or update label anywhere in the page or text) and masked page shapes (labels and digit patterns, no words). Against it no date read disagrees, on the 190 and on a sample of 40 HTML pages stratified by template (17 publication dates, 20 update dates, 3 `MISSING`; 0 disagreeing, 95% interval 0 to 8.8%); "0 wrong" means no disagreement with that check;
- the 3 `MISSING` pages show an unlabelled date beside their title, not read.

### Persons

`Core/Pages/PageReadings` reads every person the text names, not only one, by the rules of the [news digest](watchlist-and-adverse-information.md#news-digest) given no Profile names:

- a name after a role, a name opening a clause (including the lead's first clause after a dateline's closing bracket 〔…報導〕), a dotted or pseudonymous name, a lettered party, the anonymised forms linked as the digest links them;
- when the news models are configured, each person they find whose mentions touch none of the rules' persons is a person too, marked `MODEL_READ` (the rules' own `RULE_READ`), with the forms where written, the model's party and no role word, its events left in the models' reading;
- a name in a place no rule reads (after 同案的, in a list without a role) is found only by the models; without them it is not read, never guessed.

For every person, whoever found it:

- the forms written, each mention's offset and length, the roles and party;
- the identifiers next to a name, each with the offset of its text nearest a mention; an ID number masked;
- the stated age (`StatedAgeCheck`), the stated birth dates and gender (the digest's identifiers, parsed as `NewsStatedCheck` parses them);
- the person's events (those whose actor the digest names as them; the rest are the page's `otherEvents`) with the offset of the sentence the digest read each from (not found by searching the quote, so two sentences that read alike, once folded or as written, keep their own offsets);
- the legal stage by the person's forms through `LegalStageReading`, voted by `StageVote` with the stage models when configured, exactly as an attached text's ([three readers](watchlist-and-adverse-information.md#three-readers)).

The news models, when configured, also add their whole reading (`model`), kept apart. A person's `readBy` says who found them; nothing decides on it here. In a Case it is the Profile finding `MODEL_READ` and the line in the explanation; nothing is decided on it there either ([below](#matched-against-the-customer)).

### Source document and source Profiles

The page is one source document, `web_page`: canonical URL, final URL, media type, title, fetch time, SHA-256 of the body, the main text, the publication date with its source and the reading. Each person read has the key `WEB:<pageId>-<n>`.

In a Case, each person is a `SourceProfile` made when the Case is analysed (`PageCandidates.Profile`), not stored: its unmasked written names, the full name first, and the finding `MODEL_READ` when only the models found it. Nothing else, since a page has no field beside the name (what is written next to it is stated, [identity](#identity-condition-score)).

*Proposed:* publisher (the host's allowlist entry), kind (`JUDGMENT`, `PRESS_RELEASE`, `NEWS`), and a stored source Profile with citizenship, roles and the events as notes.

A source Profile's key names the namespace (`ProfileKeys`: `IdOf` strips either built namespace, `IsWeb` tells a page person):

| Namespace | Key | From |
|---|---|---|
| `DJ:` | the list vendor's Profile ID | list exports (built; a bare id is read as `DJ:`) |
| `WEB:` | the page id (SHA-256 of the canonical URL, 64 lower-case hex digits), `-`, person number in the document | a received URL (built) or a search result |
| `JY:` | the judgment's id on the open-data platform, `-`, person number | a judgment |

A new version of the same page (another text hash) is a new version of its persons; the version a Case revision used is pinned with the Case ([below](#matched-against-the-customer)).

### Candidates

A page person is a candidate for a Case when one of its unmasked written forms is EXACT against one of the screened subject's names by the identity pipeline's own name comparison (`NameComparison.CompareNames`, [name comparison](identity-adjudication.md#name-comparison)). A PARTIAL name or the reading key alone is no candidate, as a PARTIAL name is never a hit elsewhere. Retrieval mode: `SOURCE_PAGE` (a received URL).

*Proposed:* `SOURCE_SEARCH` (search) and `INDEX_SEARCH` over the judgment index; an anonymised form linked to no full name (王男, 王姓男子) a candidate as `PROFILE_SURNAME`, NAME `PARTIAL`, with the finding `SURNAME_ONLY`.

### Identity, condition, score

`IdentityDecisionPolicy` compares the subject with the page person's Profile. The page's text is given as its attached news, with the page's publication date as its report date (`PageCandidates.News`; null when `MISSING` or `UPDATE_DATE`, never the fetch date). So the age, birth dates and gender written next to the name are stated values compared as attached news's are (`StatedAgeCheck`, `NewsStatedCheck`).

- A stated age is compared at the publication date (±2 years, `AGE_COMPATIBLE_AT_REPORT` or `AGE_DIFFERENCE_AT_REPORT`); on a page without one it is recorded and not compared (`AGE_NOT_COMPARABLE`).
- An update date standing in (`UPDATE_DATE`) is no report date, so the age is not compared and can conclude nothing. An update date later than publication (measured up to a year, [publication date](#publication-date)) makes a stated age look too young, toward `STATED_DOB_CONFLICT` for the same person, and on the 103 pages dated only by an update date the gap cannot be measured.
- What a page's stated values conclude, and how a page differs there from attached news: [two-year conflict on stated values](identity-adjudication.md#two-year-conflict-on-stated-values).
- The report date also serves the age at a dated role and the digest's dates, as for attached news, and the advisory [implausible age at a dated document](identity-adjudication.md#implausible-age-at-a-dated-document-advisory): a customer under 14 on the publication date of a page that names the person as an accused or a company officer is hinted (`AGE_IMPLAUSIBLE_AT_DOCUMENT`, REVIEW), never concluded; an update date never counts.
- The condition is ADVERSE_MEDIA with the stage the page reading voted; a person the rules read with a role word that is no suspect's raises none (`NOT_HIT`, [below](#matched-against-the-customer)).
- The [scoring rule](scoring-rule.md) takes the source kind of the record's and the text's values: a received page's person counts at the news factor in the explanation's evidence score, which decides nothing.

*Proposed:* risk categories from the offences.

### Explanation

The page is `[S#]` with its URL, the host as publisher, the publication date when the page states one and the fetch date as retrieval time. A page dated only by its update date has no publication date there, and the external-data line says so with the date (`網頁未載發布日期，只載更新日期 … (UPDATE_DATE)，不作報導日期，所載年齡不比對`). The news digest of the page is given for the matched person; every item cites its sentence. *Proposed:* kind.

### One page, many persons

A page naming several people gives one source Profile per person. Only those whose names match the subject become hits of that Case; the others stay on the document (they may be another customer's hit) and are never assigned the matched person's events: an event belongs to the persons the sentence makes its actor or object, as in the news digest. Two mentions merge into one person only by the digest's rules (an anonymised form linked to exactly one full name); otherwise they stay apart.

### Same event

Reports of the same party, event time and charge are one event, whether they come from two pages, a page and a judgment, or a page and a list Profile's attached news. The event keeps every source; identity facts and the condition stated about it count once, at the most reliable source ([scoring rule](scoring-rule.md#identity-score)). Hits on different namespaces for the same person stay separate hits, linked by the shared event (`SAME_EVENT_AS`), so the Case hit count stays a count of Profiles.

### Redacted names

Published judgments mask names and addresses (王○明, ○○路, A男, 甲). For a received page: a written form with a masking character (○ ◯) is not compared, since the name key would drop the mark (王○明 read as 王明); a person with only masked forms is screened `PROFILE_MISSING` with `REDACTED_NAME` and is no candidate. *Proposed* with judgments: a masked name matching by its visible characters at the same positions and the same length, NAME `PARTIAL` with `REDACTED_NAME`, never EXACT. A fully masked name (A男, 甲) is no candidate. A masked ID number or address is shown and not compared.

### Licence and use

- For screening, a page is read and its text kept as the Case's evidence; quotes in the explanation are the cited sentences. What limits training text ([below](#sources-whose-text-may-be-used)) does not limit what a Case may read.
- The open-data platform asks that a judgment it removes be deleted: a removed judgment's text and source Profiles are deleted from the source store, and later revisions do not use it.

#### Sources whose text may be used

Only text that may be used to train and evaluate models is gathered ([decisions: licences](../decisions.md#licences)); a page is training text only when its source is in this table:

| Source | Why it may be used |
|---|---|
| Government press releases (法務部, 地方檢察署, 金管會) | 著作權法 第 9 條: a 公文, including a 新聞稿 drafted by a public servant in office, is not protected by copyright |
| Court judgments (司法院資料開放平臺; 裁判書查詢 judgment.judicial.gov.tw) | 著作權法 第 9 條; access below the table |
| News the bank has licensed | only when the contract allows text and data mining and model training |

The platform's API and monthly archives require an account, and a judgment removed from it is deleted ([above](#licence-and-use)). The public search site needs none: its result lists and judgment pages are plain GET pages, fetched slowly (3 s apart).

Ordinary press articles are not gathered. Only a report of pure fact (著作權法 第 9 條 第 1 項 第 4 款) is outside copyright, and most articles are more than that.

Gathered text is kept outside the repository and never committed. Press releases and judgments name people, so the text is personal data under the 個人資料保護法 ([security and privacy](system-overview.md#security-and-privacy)).

### What is stored, for how long

| Record | Holds | Half | Kept |
|---|---|---|---|
| `web_page` (a received URL's source document) | canonical URL, status and problem, the queued job, final URL, media type, title, fetch time, body hash, main text, publication date and its source, the reading; nothing of a Case | Data Processing: the bank host's database in the one-application mode, the platform's own database with `Platform:Url` set ([where the page lives](#where-the-page-lives)) | one row per page, overwritten by each fetch; per retention ([open question](../plan/open-questions.md#external-sources)) |
| page snapshot `網頁_<pageId>.json` in `case_input` | the page record as read when a Case named it, without the ids of the job that fetched it, so the same reading is the same file in either mode | Runtime Query, with the Case | as the Case input |
| `source_document` (*proposed*, the other sources) | URL, kind, hashes, fetch outcome, text | Data Processing | while used by a Case revision, then per retention |
| `source_profile` (*proposed*) | versions of each source Profile with SHA-256 | Data Processing | as `list_profile` |
| `search_run` (*proposed*) | the queries, the results with their allowlist outcome, the pages fetched | Runtime Query, with the Case | as the Case |

A Case revision's lineage names every page it used with its URL, fetch time, body hash and text hash (`lineage.pages`); a re-analysis of the stored input uses the pinned text, never a refetch. The page record keeps only its latest fetch; the version a Case used lives in the Case's input.

## Received URL (source 2)

Fetching is slow (robots.txt, a site's `Crawl-delay` up to a minute), so it is a job; screening against a page already read is synchronous, as `POST /api/cases` is today. A received URL counts as attached: it is exempt from the domain allowlist ([external lookups](system-overview.md#external-lookups)), not from the URL guard ([fetching](#fetching)).

```text
POST /api/pages                      fetchPage      tag Sources
GET  /api/pages/{pageId}?view=summary|full          getPage
POST /api/cases                      + pageIds      createCase (existing)
POST /api/cases/{caseId}/analyses    + pageIds      reanalyzeCase
POST /api/batches                    items + pageIds submitBatch
```

- `POST /api/pages` body `{ "url": "…" }`. A page whose stored outcome (`READ`, `REFUSED` or `FAILED`) was fetched within a day (`PageService.MaxAge`, a constant) returns `200` with its summary view. Otherwise `202`, `Location: /api/pages/{pageId}`, body `{ pageId, url, status: PENDING, jobId, batchId }`, and a `FETCH_PAGE` job, queued in the same transaction as the page (payload `{ pageId, url }`, no customer data; idempotency key `FETCH_PAGE:{pageId}:{UTC date}`, so a page is fetched at most once a day: a page already queued that day answers `202` with that job while it is `PENDING`, and `200` with the page as that job left it once the job has stored its outcome). `pageId` is the canonical URL's whole SHA-256, 64 lower-case hex digits ([document keys](platform-contract.md#document-keys)); `url` is the canonical URL. In either mode an id of any other shape names no page and is never looked up: `GET /api/pages/{pageId}` is `404`, and a Case or batch naming it is `PAGE_UNUSABLE` with `NOT_FOUND`.
- `GET /api/pages/{pageId}` returns `{ pageId, url, status, requestedAt, jobId, batchId, problem, finalUrl, mediaType, title, fetchedAt, contentHash, text, persons[], otherEvents[], model, publishedOn, publishedOnSource }`; `publishedOn` is a partial date at its precision, `publishedOnSource` `METADATA`, `TEXT`, `UPDATE_DATE` (the update date in place of an unstated publication date) or `MISSING` (both absent until the page is read), kept in the summary view; status `PENDING`, `READ`, `REFUSED` or `FAILED` (both with `problem`). Each person has `profileKey` (`WEB:<pageId>-<n>`), `name` and `forms`, `roles`, `party`, `mentions` (offset, length), `identifiers` (ID numbers masked, each with its offset), `statedAge`, `statedBirthDates`, `statedGender`, `stage` with `stageBasis`, `stageReaders` (when models vote) and `stageReasonCodes`, `events` (each with its sentence's offset), and `readBy` (`RULE_READ` or `MODEL_READ`, kept in the summary view). `view=summary` (default) leaves out the text, the identifiers, the stated values, the events, the readers (their quotes) and the models' reading, as the other summaries leave out all but names; `view=full` returns everything. `kind` and `publisher` are *proposed* with the source document.
- Job: `FETCH_PAGE` retries a transient problem (HTTP 408, 429 or 5xx, `ROBOTS_UNAVAILABLE`, `UNREACHABLE`) under `Batch:MaxAttempts`, the problem code as the job's error code; the last attempt stores the page `FAILED` with it and the job succeeds. A permanent problem sets the page `REFUSED` at once and succeeds the job. A configured stage model's missing answer retries as an analysis does (`STAGE_NO_ANSWER`); the last attempt stores the reading with `STAGE_READER_NO_ANSWER`. A job dead-lettered on its last attempt by a timeout or an exception stores the page `FAILED` with the job's error code as the problem (`TIMEOUT`, `EXCEPTION:<type>`), so a page is not left `PENDING`; a job dead-lettered by the job store or before the page is known (`LEASE_EXPIRED`, a crashed host; `RELEASE_LIMIT`, a job that keeps a stopping host waiting; `INVALID_PAYLOAD`) leaves the page `PENDING` until it is submitted again on a later day or re-run. One combination follows from this: when a job's lease expires on its last attempt, the store dead-letters it (`LEASE_EXPIRED`); if its worker is still running, its renewal before the write fails, that attempt ends in `EXCEPTION:InvalidOperationException`, the job's failure is not recorded (the lease is gone), and the page is still stored `FAILED` with that problem, so the job reads `DEAD_LETTER` / `LEASE_EXPIRED` while the page reads `FAILED` / `EXCEPTION:InvalidOperationException`. Only the job the page is queued under stores its outcome, so a late earlier job never overwrites a newer fetch. The job completes with no Case or revision.
- Screening: `pageIds` (JSON array, or a repeated multipart field) sits beside `files`; see [matched against the customer](#matched-against-the-customer).

### Where the page lives

The bank side takes received pages through one port, `Core/Pages/IReceivedPages` (submit a canonical URL, get a page by id); `PagesEndpoints` and the pinning of a Case's pages use only it.

- **One-application mode** (`Platform:Url` unset, the default): `Services/PageService` is the port. The bank host fetches, reads and keeps the page in its own `web_page` table by its own `FETCH_PAGE` jobs, as described above.
- **Platform mode** (`Platform:Url` set): `Infra/Platform/PlatformDocuments` is the port, a client of the platform's `readUrl` and `getDocument` ([platform contract](platform-contract.md#operations)). The platform runs the same `PageService` and `FETCH_PAGE` job (same retries, deadline, dead letter and shutdown) and keeps the page in its own database; the bank host composes no fetcher, writes no `web_page` row and runs no `FETCH_PAGE` job: one left in its job table from before the switch is dead-lettered as `JOB_NOT_ON_THIS_HOST`, its page left `PENDING` in a table nothing reads. `POST /api/pages` and `GET /api/pages/{pageId}` keep their contract; `jobId` and `batchId` are `null`, since the job ran on the platform and its ids mean nothing to the bank's job table. A page id that is not 64 lower-case hex digits is not sent: it is no page (`404`, or `PAGE_UNUSABLE` with `NOT_FOUND` when a Case names it). The platform unreachable, past `Platform:TimeoutSeconds`, answering 5xx, 408 or 429, or a 200 that is not JSON is `503 PLATFORM_UNAVAILABLE` on both page endpoints and on a Case or batch naming pages (the whole batch, nothing queued); an answer that is not the contract's, a page whose persons, events or stage readings its text does not bear out included ([checked before use](platform-contract.md#operations)), is a defect (`500`) and nothing is pinned. The persons' `WEB:` keys are the bank's own, numbered in the page's order. A Case's analysis then sends every pinned page's persons to `readText` for their digests, whether or not any is a hit ([personal data boundary](system-overview.md#personal-data-boundary)).

Everything after the pin is the bank's and the same in both modes: the snapshot file, the lineage's page entries, `result.pages[]`, the page hits and the explanation; for the same page reading the stored analysis is identical.

Errors, RFC 9457 as elsewhere ([errors](pipeline-api-and-batch.md#errors)):

| Code | Status | When |
|---|---|---|
| `INVALID_REQUEST` | 400 | no URL, not absolute, not http(s), user info, a port other than 80 / 443, over 2,048 characters; `errors[]` gives `{ parameter: "url", rule }`; an unknown `view` |
| `NOT_FOUND` | 404 | an unknown page |
| `PAGE_NOT_READY` | 409 | `pageIds` names a page still `PENDING`; `errors[]` gives `{ parameter: "pageIds", pageId, status }`; fix: wait for `READ` |
| `PAGE_UNUSABLE` | 400 | `pageIds` names a page unknown (`status: NOT_FOUND`), `REFUSED` or `FAILED`; `errors[]` gives each page, its status and problem; checked before `PAGE_NOT_READY` |
| `PLATFORM_UNAVAILABLE` | 503 | with `Platform:Url` set, the platform did not answer for the page ([where the page lives](#where-the-page-lives)) |

### Matched against the customer

A Case names pages by `pageIds` on `POST /api/cases`, `POST /api/cases/{caseId}/analyses` and each item of `POST /api/batches`; files stay required as without pages (`INPUT_INCOMPLETE`).

1. **Pinning.** `PagePinning.PinAsync` looks up each page id through `IReceivedPages` ([where the page lives](#where-the-page-lives)): a `READ` page becomes the input file `網頁_<pageId>.json` (the page record as read, without the job's ids), merged with the uploaded files and stored with them in `case_input`, so it is the Case's input, in the Runtime Query half; the page record gains nothing of the Case. A batch pins its items' pages when it is submitted, and a page problem refuses the whole batch. `TxtCaseReader` reads the snapshot into `CaseInput.Pages` and its hash into the input hashes; the lineage lists each page with its text hash. A re-analysis of the stored input (as a changed list Profile queues) reads the pinned version; a page fetched again is used only when an analysis names it again.
2. **Screening.** Every person on every pinned page is compared by name ([candidates](#candidates)) and recorded in the revision (`result.pages[].persons[]`: key, name, `readBy`, name status and detail, mode `SOURCE_PAGE`, `candidate`), candidate or not; none is dropped silently. A page with no candidate adds no hit.
3. **Hit.** Each candidate is a hit with `candidateRows` 0, its Profile from the page ([source Profiles](#source-document-and-source-profiles)), the page's text as its attached news, identity by `IdentityDecisionPolicy`, the pair through the combination matrix and the disposition as for any hit.
4. **Condition** (`SourceConditions.FromPage`, basis `PAGE_READING`): ADVERSE_MEDIA with the stage the page reading gave the person, voted then, not read again. `NOT_HIT` with `PAGE_PERSON_NOT_SUSPECT` when the rules read a victim's or an official's role word next to the name (被害人, 告訴人, 檢察官, 法官 …) and no suspect's (a suspect's word on any mention wins); the news models' party is not used for this, since a model's role is not measured. 證人 concludes nothing: a judgment cites a co-defendant's or an accomplice's testimony as 證人, so a witness is treated as any person with no role word. Otherwise `HIT` with the stage, or `UNKNOWN` when the stage is `UNKNOWN` (with `PAGE_STAGE_NOT_READ` when no stage code says why).
   Measured (real labelled development news, counts only, 2026-11-27): with 證人 counted as non-suspect, 9 of 311 labelled suspects or defendants (2.9%) were marked non-suspect, all exact-name matches, all by 證人, clustered in 3 judgments where a co-defendant testifies; none by a victim's or an official's word. Residual risk: a victim's word is weak in the same way where one person is the complainant in one count and a defendant in another (cross-complaints, 互告) and no suspect's word stands directly before any mention of the name; such a person is concluded `NOT_HIT`. The same holds for an official's word on a defendant written with that title (a former prosecutor or lawyer). Neither was observed in the 311; both are kept until measured otherwise. A witness's word ranks above an official's across a person's mentions, so a person written once as 證人 and once with an official's title is treated as a witness and is not concluded `NOT_HIT`. A page's missing stage-model answer (`STAGE_READER_NO_ANSWER`) stays on the condition and does not retry the Case: the page job already retried it.
5. **Explanation.** The hit's external-data line names the page person and says the page carries no birth date, citizenship or gender field beside what is written next to the name, and that the person was read by the news models when `MODEL_READ`.

Measured on the synthetic pages ([PoC delivery plan](../plan/poc-delivery-plan.md#received-url-matched-against-the-customer)).

A host that resolves to a non-public address is not refused by `POST`: the guard resolves names when it fetches, so it is the page problem `URL_NOT_ALLOWED` (the page `REFUSED`), for the URL received and for every redirect hop alike.

Page problems (`problem`, kind `PAGE_PROBLEM` in the code catalog): `URL_NOT_ALLOWED`, `ROBOTS_DISALLOWED`, `ROBOTS_UNAVAILABLE` (transient), `UNSUPPORTED_MEDIA_TYPE`, `TOO_LARGE`, `TOO_MANY_REDIRECTS`, `HTTP_STATUS:<n>` (transient for 408, 429 and 5xx), `NO_MAIN_TEXT`, `PDF_REFUSED` (unreadable, encrypted or over the limits), `UNREACHABLE` (no address, connection failed or timed out; transient). A page whose job is dead-lettered on its last attempt by a timeout or an exception holds the job's error code instead: `TIMEOUT` or `EXCEPTION:<type>`.

## Grounding search (source 3)

The system searches for the customer itself ([decisions: sources and list types](../decisions.md#sources-and-list-types), D1) and reads the pages found through the path of source 2.

- **Queries.** From the subject's names only: the name as written, its Traditional form, its romanizations (`Romanization`, at most two spellings), each quoted, combined with one fixed keyword list per query (for example offences: 詐欺, 洗錢, 貪污, 賄賂, 背信; procedure: 起訴, 判決, 通緝, 羈押, 地檢署). At most `Search:MaxQueries` (proposal 4) queries per subject and the first 10 results each, the bank specification's 「搜尋引擎結果前 10 筆」. Nothing else from the customer side goes into a query ([personal data boundary](system-overview.md#personal-data-boundary)); a query that would hold a digit run of four or more is refused and recorded, not rewritten ([external lookups](system-overview.md#external-lookups)).
- **To be supplemented later.** Adding an employer, a city or another attribute to the queries, to narrow a common name, is a planned extension ([decisions: sources and list types](../decisions.md#sources-and-list-types)): not built, and it needs its own decision on what leaves the bank.
- **Port.** `IWebSearch` in Core (`SearchAsync(query) → results[]` with rank, URL, title, snippet); one Infra implementation per provider, chosen by configuration, none built. The provider is [open](../plan/open-questions.md#external-sources): Google's Custom Search JSON API is closed to new customers and ends on 2027-01-01; Google points to Vertex AI Search (at most 50 named sites) or to a request form for full web search. Only the result list is used, never a generated answer.
- **Filtering.** Each result URL is canonicalised and kept only when its host is on the maintainer-managed allowlist (decided, not built; its rules: [external lookups](system-overview.md#external-lookups)); results are de-duplicated by canonical URL, and a page already read within `PageService.MaxAge` (a day) is reused. Each kept result becomes a `FETCH_PAGE`; the snippet is never evidence.
- **API.** `POST /api/cases/{caseId}/searches` → `202` with a `SEARCH_WEB` job, which runs the queries, fetches the kept pages and then re-analyses the Case with them (`SOURCE_SEARCH`), a new revision; `GET /api/cases/{caseId}/searches/{searchId}` returns the queries, each result with its allowlist outcome and page status. A Case-level batch option follows the same job.
- **Record.** The `search_run` is stored with the Case: query texts, provider, time, results. General logs carry the search id only.
- **Where it runs later.** The reuse of a page read within a day and the `FETCH_PAGE` / `web_page` record above are the PoC's one-application design. In the [target architecture](system-overview.md#three-data-flows) (flow C) the bank sends the name forms and keyword lists to the cloud platform, which runs the search and reads the pages found; it returns them without writing them to its stores or reusing them, the snapshot a Case uses is pinned in the Case inside the bank, and the `search_run` stays with the Case there.

## Court judgments (source 1, outline)

- **Fetch.** From the 司法院資料開放平臺 API and monthly archives, under an account ([sources whose text may be used](#sources-whose-text-may-be-used)); a `SYNC_JUDGMENTS` job runs on a schedule (a scheduler only enqueues into the job table, [decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).
- **Incremental sync.** A cursor per court and kind (the last period or change list read) is stored; each run reads what is new or changed since, and deletes what the platform has removed.
- **Store and index.** Each judgment is a source document of kind `JUDGMENT` with `JY:` source Profiles from its party lines (被告, with the age, birth date and residence the court states, masked as published) and its holding; the source Profiles enter the list index, so `INDEX_SEARCH` finds them by name inside the bank. In the [target architecture](system-overview.md#three-data-flows) (flow A) the collected data stays on the cloud platform and the bank's system looks it up there with the name forms and the birth year ([the lookup](system-overview.md#the-flow-a-lookup)).
- **Open.** Re-screening existing customers when a new judgment arrives needs a customer-name index in the Runtime Query half; the account, schedule and scope are [open](../plan/open-questions.md#external-sources).
