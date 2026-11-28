# Web Text

`Infra/Web` fetches web pages and PDFs and keeps their readable text. A received URL (`POST /api/pages`, [external sources](external-sources.md#received-url-source-2)) is fetched and read through it by `WebPages.ReadAsync` in the `FETCH_PAGE` job; a Case that names the page reads its stored text, never fetching it ([matched against the customer](external-sources.md#matched-against-the-customer)). It also gathers training and evaluation text for the news models. Grounding search and judgments will read pages through it too; the table below limits training text, not what a Case may read.

## Fetching

`PoliteFetcher` fetches as a well-behaved crawler:

- **robots.txt** (RFC 9309), read once per site and at most 512 KiB of it:
  - The groups naming the crawler's product token (`AmlPoC-research` in its agent string) are followed, else the `*` groups. Lines such as `Sitemap` neither belong to a group nor end one.
  - The longest matching `Allow` or `Disallow` wins, and `Allow` wins a tie. `*` matches any characters and a final `$` ends the path.
  - Rules are compared with the path as sent, percent-encoded. A rule written in Chinese (`Disallow: /政策/`) matches.
  - A missing `robots.txt` (4xx other than 429) allows everything.
  - A failing one (5xx, 429, unreachable, timed out) means the site is not crawled for now. The failure is not remembered, so the next request asks again.
- **Delay**: it waits between requests to one site, the configured delay (1 s in the API) or the site's `Crawl-delay` (at most a minute) if longer. The `Crawl-delay` holds from the `robots.txt` request on. Times come from the injected `TimeProvider`.
- **Redirects**: it follows them itself, at most 5. Each hop is a new request, checked against its own site's `robots.txt` and delay.
- **URL guard**: every request, `robots.txt` and each redirect hop included, first passes `UrlGuard` (its rules: [security and privacy](security-and-privacy.md#external-lookups)). Host names resolve through a function the caller gives (the system DNS in the API, a table in tests), so no test touches the network.
- It sends one request at a time to a site (host and port); requests to different sites run side by side. Every request carries a generic agent name and no contact details.
- It takes only HTML and PDF replies (media type case-insensitive; `application/x-pdf` counts as PDF). It stops reading past 10 MB.
- It never returns a bare failure: the result is the page or the problem code that stopped it (`ROBOTS_DISALLOWED`, `ROBOTS_UNAVAILABLE`, `URL_NOT_ALLOWED`, `UNSUPPORTED_MEDIA_TYPE`, `TOO_LARGE`, `TOO_MANY_REDIRECTS`, `HTTP_STATUS:<n>`, `UNREACHABLE`), marked transient when asking again later may help.

## Main text of a web page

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

The publication date is read from the metadata and from a publication label in the page template (`發布日期：` with its date in one short element, not under a boilerplate-named container) after the depth check and before boilerplate is removed, and from the head of the main text after; the update date (`更新日期：`, `article:modified_time`) is read the same way and stands in, marked `UPDATE_DATE`, only when no publication date is stated (`PublishedDates`; the forms and the `MISSING` rules are in [external sources](external-sources.md#common-path)). A PDF's date is read from the head of its text only.

A fetched page's bytes are decoded by AngleSharp: a byte order mark, else its meta charset (UTF-8, Big5); a charset given only in the HTTP header is not used. A page uploaded as a Case file is decoded otherwise, without its meta charset ([encoding](extraction-and-normalization.md#encoding)); a page pinned into a Case is its stored text and is not decoded again. Parsing has the time budget of the HTML reader ([extraction](extraction-and-normalization.md)), and a page nesting deeper than 256 levels is refused. Every element's text, link and comma counts are summed once, bottom up, so the rest of the work is linear in the page.

## PDF text

`PdfText` reads a PDF's text in content order (PdfPig). The prosecutors' offices publish their press releases only as PDF.

- A page number standing as a page's first or last line is dropped: `- 1 -`, `1`, `第 2 頁，共 3 頁`, `3/3`, `Page 1 of 2`. A number inside the text, such as an amount on its own line, is kept.
- In a document of two or more pages, any line found on at least half the pages (and at least two) is dropped as letterhead or footer. Digits are ignored when lines are compared.
- A PDF of more than 200 pages or 2,000,000 characters is refused. So is an unreadable or encrypted one. Every refusal is a `FormatException`.
- PdfPig has no time or decompression budget of its own; the fetcher's 10 MB cap is the only bound.
- A PDF whose fonts carry no character map yields no usable text.
- `PdfText.Unwrap` joins the lines a PDF wraps inside a paragraph, so a sentence or a name is not split across lines. A received PDF page is unwrapped (`WebPages.ReadAsync`); the external news-model evaluator calls it too. Run it after site templates are removed, because those are compared line by line. A line runs on into the next only when all of these hold:
  - it is full: at least 80% of the text's usual line width (the 80th percentile of lines at least 10 wide). A Chinese character, a full-width sign or a symbol a Chinese font sets full-width (○ ※ — “”) counts two; digits, Latin and Greek letters and half-width forms count one.
  - it does not end a sentence: 。！？；：.!?:… optionally followed by closing quotes or brackets (」』”’）)》), or a line ending in 」 or 』.
  - the next line does not open a list item: 一、, （一） or (1), 1、 1. 1．, ①.

  Chinese joins without a space, and so does a number split across lines (新臺幣1 / 00萬元). A Latin word joins the next word or number with a space. A text left as it is: one with fewer than three lines at least 10 wide, or one where 70% of those lines already end a sentence, as a web page's do.

## Site templates

A site prints the same lines on every document: the office's letterhead and English heading, the spokesperson and telephone block, fixed notices. Most press releases are one page, so a PDF's own pages do not show them. `RepeatedLines.WithoutSiteTemplate` takes a site's documents together and drops any line found in at least 3 of them and in a fifth of them. Digits are ignored when lines are compared. Two documents sharing a line are not a template.

## Sources whose text may be used

Only text that may be used to train and evaluate models is gathered ([ADR-0015](../adr/0015-licences.md)):

| Source | Why it may be used |
|---|---|
| Government press releases (法務部, 地方檢察署, 金管會) | 著作權法 第 9 條: a 公文, including a 新聞稿 drafted by a public servant in office, is not protected by copyright |
| Court judgments (司法院資料開放平臺; 裁判書查詢 judgment.judicial.gov.tw) | 著作權法 第 9 條. The platform's API and monthly archives require an account, and the platform asks that a judgment removed from it be deleted. The public search site needs none: its result lists and judgment pages are plain GET pages, fetched slowly (3 s apart) |
| News the bank has licensed | only when the contract allows text and data mining and model training |

Ordinary press articles are not gathered. Only a report of pure fact (著作權法 第 9 條 第 1 項 第 4 款) is outside copyright, and most articles are more than that.

Gathered text is kept outside the repository and never committed. Press releases and judgments name people, so the text is personal data under the 個人資料保護法 ([security and privacy](security-and-privacy.md)).
