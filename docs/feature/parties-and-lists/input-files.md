# Input files

How the bank's export files (`.txt`, or HTML pages of the same) become a customer, a related party, candidates, Profiles, news and notes. The code: `Infra/Cases/Txt/TxtCaseReader` (a Case's files), `Infra/PartiesAndLists/Txt/ProfileExportReader` (a list Profile, one reader a section beside it) and `Infra/SharedKernel/Html/HtmlExport` (pages).
How a value inside a field is read is in [normalization](normalization.md); what it may decide, in the [identity rules](../../domain/identity-rules.md). Pages, PDFs and judgments fetched from outside are [page reading](../public-text-reading/page-reading.md).

An extractor reports what the source states. It never decides identity or an outcome, never invents a value, and never attributes one person's value to another.

## Encoding

- Files are read as raw bytes, and every file's SHA-256 is taken on the bytes as uploaded (`CaseInput.SourceHashes`).
- One decoder, `Infra/SharedKernel/TextFiles.Decode`: UTF-16 where a byte order mark says so, else strict UTF-8, else CP950 (Big5) with an `ENCODING_FALLBACK:<file>` finding. A Profile import names the file in its answer instead.
- An HTML page's `<meta charset>` is not followed. A stored copy, or a file sent as JSON, is text re-encoded as UTF-8: a Big5 page saying `<meta charset=big5>` would be read as Big5 a second time and garbled.

## HTML processing

`HtmlExport` turns a page into the export's own layout in memory, which the `.txt` reader then reads. The page is never flattened to text before its tables and controls are interpreted.

- A cell keeps its text and control values in document order: a checkbox reads 是 or 否, a checked radio its label (else its value), a select its selected options. A checkbox's or radio's label text is not repeated.
- Colspan repeats the cell across, rowspan carries it down. A row with a visible table or description list in a cell lays out the page: its cells are read one after another.
- A label and value row is written in the layout of its export file, which the reader names, not the converter (`ProfileExportReader.ProfileDialect`, `CaseExport.DialectOf`).
- A blank field is written blank, never as `-`, so it is `FIELD_BLANK` and not `PLACEHOLDER_DASH`.
- Hidden content is not read: the `hidden` attribute, an inline `display:none` or `visibility:hidden`, scripts, styles, templates, buttons, hidden inputs. Hiding by a stylesheet class is not detected.
- A page is refused as `MALFORMED` when its parse takes over 5 s of the thread's processor time (`HtmlParse.ParseBudget`), it nests deeper than 256 levels (`NestingDepth`; a stack overflow cannot be caught), or its tables spread into over 200,000 cells or 20 million characters (`TableGrid`). The budget is processor time, never elapsed time, so a page reads the same on a busy machine. It is needed because deep nesting parses in quadratic time and the depth is checked only on the parsed tree.
- Limit: the pages are assumed to use the export's own labels; no real HTML sample has confirmed it.

## Input inventory

- Source case data is read-only.
- The file type is decided by content, not extension: a `.txt` may hold page source. Extensions match in any letter case.
- Two input files that read as the same export file (`名單資料_1.html` and `名單資料_1.txt`) are an input error.
- An attachment that cannot be read (image, Word, an unknown name, markup that is no export page) is `UNSUPPORTED_ATTACHMENT:<file>`. It is disclosed as unread, never treated as no data.
- In a related-party Case the subject is read from the related-party file only; the account holder's files are kept with the input and give the subject nothing. The role (帳戶持有人的法定代理人) comes from the case table.
- In a Case on the customer, the related-party file names the people the customer is tied to: each `姓名/名稱` block is one related person (relation 關聯人), a company when its 類型 is no natural person. Only the name and that kind are taken. The layout is assumed; no sample has such a Case.

## File layouts

- **Names of Profile files** (`名單資料_<id>`, `新聞資訊_<id>`, `新聞資訊<n>_<id>`) are read in one place, `ProfileFileNames`. Full-width digits read as half-width, so a half-width and a full-width copy are a duplicate. Digits of another script, or a news number past six digits, make it no Profile file: an unsupported attachment.
- **Customer files** (`客戶-背景資料`, `客戶-聯絡資料`): a label line, then its value line. A value line that is itself a known label means the value was blank (`FIELD_BLANK`), so a new label must join `CustomerBackgroundReader.CustomerLabels`.
  - 客戶別名 is one more name form of the customer. 職位, else 職稱, is shown and never compared. 出生地點 is a known label whose value is not read.
  - 開戶日期 is used only against the Profile's date of death.
- **Related-party file**: `key ：` or `key :` lines, the value on the following lines. A file that cannot be bound to the subject is never read on trust, even when it names one party: a wrong MATCH on another party's identity costs more than a REVIEW.
  - A `參考號碼` key opens a block. The subject's block is the one whose number equals the case table's 關聯方參考號碼, width folded. With none, on either side, no field is read and the subject carries `RELATED_PARTY_NOT_FOUND`.
  - No field is read either, with `AMBIGUOUS:參考號碼`, when two differing blocks carry the number, a key repeats inside the block, or another spelling of the key (`參考號碼2 ：`, `參考號碼：R1`) appears inside it: another party's lines whose boundary was lost would fill the subject's missing fields. A second address has its own key (`永久地址 2`).
  - Limit: another party's lines that share no key and carry no 參考號碼 line cannot be told apart and are read.
- **Profile file**: `key:\tvalue` lines, or `key:` followed by a table whose numbered rows are read.
  - A row with too few cells is left out with `UNPARSEABLE:<table>`; the rest of the Profile is read.
  - A second, different `Profile_ID` makes the file `MALFORMED`: another record's tables must not join this Profile.
  - `Resident of` is the residence country, not nationality.
  - An unreadable `已故?` is `AMBIGUOUS`, not `UNPARSEABLE`: an unparseable Profile value downgrades a hard conflict, and this flag must not.
- **News files**: the unnumbered one first, then by number, each one news item. The text the rules read is the title and body only, never a header or trailer line. `ProfileNewsReader` knows two shapes:
  - *Media article*: headline on the third line, the publication date within the first eight lines, the publisher after it, optional source code, language and copyright lines, the body, then a trailer from the last `文件 <id>` line. A source code counts only when a language line follows it, so an acronym opening the body stays body. Without a readable header date the file is kept whole, header included, with `UNPARSEABLE:<file>:header`.
  - *Court press release*, tried only without a media date, so a `公告日：` in an article's body does not change its shape: a leading block of `公告日：`, `發布單位：`, `標題：` and `檔案下載：` lines. Its dotted date (`106.05.09`) reads as 民國 only after that label.
  - A publication date before 1990 or impossible leaves the item without one.

## Known reader limits

Kept because the layout gives no better signal:

- in a Chinese media article a short Latin last body line (60 characters or fewer) directly before the document line, with the version line after it, is taken as the provider and left out; a blank line between provider and document line leaves the provider in the text;
- a notes line that starts with a known Profile key, or a key with an empty value followed by a tab-separated row, ends the notes, and they are not marked cut. The notes' birth date concludes nothing, so this only loses a review note and its block on MATCH.

## Profile notes

The vendor's free text on a Profile (`ProfileNotes:`), read by `ProfileNotesReader`:

- It runs until one of the Profile's own keys or a table; any other key line (`Charges: …`, `https://…`) continues it, and a second heading continues the same notes. Losing nothing is preferred to ending early.
- The notes are kept compacted (`TextSpacing.CompactNotes`), not as written, and every reading reads that text: characters that occupy no space go, so a token stays whole; a run of white space is one space, or one line break when it holds a line separator, the only sign that a new statement may start. The location names the first line in the file.
- They are split at the vendor's labels (Comments, Keywords, People mentioned …) and cited as `<Profile key>#notes`.
- Over `ProfileNotes.MaxCharacters` compacted characters the text is cut with `FIELD_TRUNCATED:ProfileNotes`. The bound also limits the reading's cost, since its patterns run without a match timeout so that the result never depends on machine load. Where the notes rules read the notes, a cut or an unread text (`UNPARSEABLE:ProfileNotes`) blocks every automatic MATCH.

`NotesEvents` reads them for two things only, and no other field, evidence, stage or condition comes from them:

- **dated events of the Profile person**, for the advisory implausible age. A sentence counts when it refers to the person, names no relative, associate, company or namesake, has no other party before its act word, and is no review date, birth, negation or hypothesis. A number is a year only in a date context. Over 100 dates in the notes give no event.
- **the person's own birth date**, for the review note `NOTES_BIRTH_DATE_CONFLICT`, which concludes nothing and blocks every automatic MATCH. It must follow the person's whole Latin name and a birth word; a label alone (`DOB: 1950`) gives none, since it may follow a relative's name. Each line break is read both as a space and as a sentence end, because these sentences can only block.
- Only the text before the first label, `Profile` and `Comments` are read; the guards (a stated age, any birth date) are read over the whole notes, since they can only silence the hint.

Known limits:

- The word lists (`NotesEventWords`) are closed, English only and incomplete. A word added makes the age hint rarer, except an act word, a pronoun or a label of the parts read: those make it more frequent and need their own check.
- The subject test is by words, not grammar. "Chen, chairman of Sample Co., was indicted in 2010" is a miss; "Chen and Lin were charged in 2005" is read as the person's. A narrative that mixes merged namesakes cannot be told.
- Not read: a birth statement in Chinese, a year split across lines, a statement wrapped over more than four lines without a full stop, and dates such as `05/2005`. A context year of another kind in a sentence with an act word (a hearing, an appeal) is read as the event.
- A new line may split an appositive from its subject (`His father,` / `Chang Wen-hua, was born in 1950.`); the father's date then holds the pair from MATCH.

## Candidate table

The 疑似符合的名單資料 section of 案件資訊, read by `CaseTable`. A case table without it, or without one of the required columns (編號, 姓名/名稱, 名單資料編號, 理由, `Is RCA?`), is an input error.

- Columns are found by header label, never by position.
- The header may span two rows: sub-labels only (the `.txt` export; each parent label is expanded in order: 是否符合名單？ to 全不符合 and 全符合, Name Property to PEP, 黑名單 and 負面新聞), or a full row carried down by rowspan. One cell that holds a label does not make a header. The expansion is an unconfirmed assumption: the samples show no flag values.
- Sub-labels in another order make every row's three flags `UNPARSEABLE`, with `UNPARSEABLE:candidate_header`. Any other second line that is no numbered row leaves the columns unknown, so every row is unread.
- A row that cannot be read is left out with `UNPARSEABLE:candidate_row:<line>` and listed in `CaseInput.UnreadCandidateRows`, which makes the analysis incomplete. A row with more cells than the header is kept with that finding, and its flags and `Is RCA?` are `UNPARSEABLE`.
- The section ends at the 客戶檢核處理紀錄 line. A line after it that has the shape of a candidate row is an unread row too, since the heading may stand before the candidates.

## Source flags

PEP, blacklist, adverse news and `Is RCA?`, per candidate row, by `SourceValues.Flag` (which holds the accepted words):

- `YES`, `NO`, `MISSING` (blank, a dash, N/A) or `UNPARSEABLE` (anything else, or a flag the table cannot place).
- `NO` is an explicit value, not unknown. For `Is RCA?` too, a NO is told apart from a blank.

## Legacy review records

- Earlier manual results in the input (是否符合名單, 理由, and the 客戶檢核處理紀錄 table) are extracted as `ImportedDecision` and excluded from every evidence path. Source flags are no decisions and stay usable.
- The exclusion ends where that table ends. A heading without a table, or text after it, is `LEGACY_RECORD_BOUNDARY_UNCLEAR`, which asks the reviewer to confirm.
