# Extraction, Normalization and Data Quality

> Module: Extraction and Data Quality.

## Extraction principle

Extractors report what the source states. They do not decide identity or screening outcomes. Which facts are worth extracting, and the fields a real Case carries on each side: [what evidence is worth reading](system-overview.md#what-evidence-is-worth-reading).

Source acquisition sits behind replaceable adapters ([decisions: sources and list types](../decisions.md#sources-and-list-types)). The PoC reads the bank's `.txt` exports and HTML pages of the same files with `Infra/PartiesAndLists/Txt/ProfileExportReader` (a list Profile, a reader for each section: `ProfileSections` the file's scalars, tables and notes, `ProfileTables` the tables as read, `ProfileNameReader` the names, `ProfileDateReader` the dates of birth and death and the 已故? flag, `ProfileRoleReader` the positions and related Profiles, `ProfileDocumentReader` the documents and other identifiers, `ProfileCountryReader` the countries by kind, `ProfileAddressReader` the addresses, `ProfileListingReader` the official list entry, categories and sources, `ProfileNotesReader` the notes; `ProfileNewsReader` an attached news file; `ExportCells` and `ExportValues` the cells and the country, gender and document values every file of the layout shares), `Infra/Cases/Txt/TxtCaseReader` (the Case's files, a reader for each: `CaseTable` the case table, `CustomerBackgroundReader` and `ContactAddressReader` the customer's files, `RelatedPartyReader` the related-party file, `SubjectFields` the values the subject files share, `CandidateFiles` each Profile and its news through the former) and `Infra/SharedKernel/Html/HtmlExport` (AngleSharp; the parse under its budget `HtmlParse`, the depth check `NestingDepth`, then a walk over the page, `ExportWalk`, with what is worked out once per page `PageSurvey`, an element's visible text and control values `VisibleText`, what is not read `HiddenContent`, a table's grid `TableGrid` and the lines in the file's layout `ExportLines`); normalization rules live in Core (`Aml.Core.SharedKernel.Normalization`: `NameComparison`, `Romanization`, `SourceValues`, `TaiwanAddresses`, `ChineseNumerals`).

## Sources and refresh

Steps 1 to 3 of the [operating architecture](system-overview.md#operating-architecture) process list and public data only, never customer data:

| Source | Examples | Format |
|---|---|---|
| official lists | Sanction, PEP, RCA | PDF, HTML, API |
| public news and court rulings | adverse media, indictments, judgments | PDF, HTML |
| other public sources | registries, government sites | HTML, API |

- Each source gets its own adapter. The PoC has the `.txt` export reader and the HTML conversion below; PDF and API adapters follow when a source needs them.
- PDF text is read only from the text layer; scanned PDFs need OCR, which is out of scope ([system overview](system-overview.md#excluded-for-phase-1)).
- Structured parsing extracts person, event, role and legal status, with evidence locations.
- List data refreshes on a schedule or on an event (a source update). Each refresh keeps the previous snapshot; a changed Profile changes no Case, the bank raises a new Case for the event ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)). Schedule and triggers are [open](../plan/open-questions.md#technology-governance).

## Encoding

Input files are read as raw bytes, so the reader decides the encoding:

- an export `.txt` is decoded as UTF-16 when a UTF-16 byte order mark says so, else as strict UTF-8 (a BOM is dropped); bytes that are not valid UTF-8 are decoded as CP950 (Big5) and an `ENCODING_FALLBACK:<file>` finding is recorded (one decoder, `Infra/SharedKernel/Html/TextFiles.Decode`, for the Case's files, an uploaded page and a Profile import; the Case reader records the finding);
- an HTML page is decoded by the same rules before it is parsed; its `<meta charset>` is not followed. The upload keeps the bytes but a stored copy, or a file sent as JSON, is text re-encoded as UTF-8, and both must read the same: a Big5 page saying `<meta charset=big5>` would otherwise be read as Big5 a second time and garbled;
- every input file's SHA-256 is taken on the bytes as uploaded, before any decoding or conversion, and kept as `CaseInput.SourceHashes`.

## HTML processing

An HTML source is processed in this order:

1. preserve raw source and content hash;
2. identify page type and source template version;
3. parse DOM, tables, rowspan/colspan and nested structures;
4. read actual selected values for select/radio/checkbox controls;
5. map source labels to canonical fields;
6. normalize by field type;
7. emit data-quality findings;
8. return typed snapshots and evidence locations.

Do not flatten the entire HTML to text before interpreting table and control relationships. Checkbox states, dropdown selections, input values, links and merged headers are all read.

In the PoC, `Infra/SharedKernel/Html/HtmlExport` covers steps 3 and 4 by converting each page (`.html`/`.htm` in any letter case, or a `.txt` holding page source, under the export file names) into the export layout in memory, which the `.txt` reader then maps and normalizes (steps 5 to 8):

- a cell keeps its text and its control values in document order: a checkbox reads 是 or 否, a checked radio its label (else its value), a select its selected options, an input or textarea its value; the label text of a checkbox or radio is not repeated;
- `<br>` and block elements (`p`, `div`, `li`, table cells …) break lines;
- colspan repeats the cell across, rowspan carries it down;
- a two-cell label/value row is written in the layout of its export file, which the reader names, not the converter: a Profile writes `label:<tab>value` and each headed table as a section without the heading line (`PartiesAndLists/Txt/ProfileExportReader.ProfileDialect`), the related-party file writes `label ：` then the value, and the case table, customer and news files write label and value on two lines (`Cases/Txt/CaseExport.DialectOf`, by file name);
- a page is refused as `MALFORMED` when its parse takes more than 5 s of processor time (`HtmlParse.ParseBudget`), nests elements deeper than 256 levels (the read recurses per level, and a stack overflow cannot be caught), or its tables spread into more than 200,000 cells or 20 million characters across the page. The parse budget is the parsing thread's own processor time, never the elapsed time, so a page reads the same on a busy machine as on an idle one, and pages parsed side by side do not share it. It stops what no counted limit bounds: deep nesting parses in time quadratic in its depth (40,000 levels took 6 s, 200,000 minutes), the parser counts no work a limit could be set on, and the depth limit is checked on the parsed tree. The 5 s are about four times the 1.3 s a 5 MB table page takes on one core, for a slower processor. The parse asks for its thread's time at most every 10 ms, so it stops within the budget and a few milliseconds more. Reading the parsed page costs linear time: which label names a control and which elements hold a table or heading are worked out once per page;
- hidden content is not read: the `hidden` attribute, an inline `display:none` or `visibility:hidden` style, `script`, `style`, `template`, `noscript`, buttons and hidden inputs; hiding by stylesheet class is not detected;
- a blank field is written blank, never as `-`, so it is recorded as `FIELD_BLANK`, not `PLACEHOLDER_DASH` ([missing values](#missing-values)).

No HTML sample exists yet, so the pages are assumed to use the export's own labels; a label map per template version is added when samples arrive.

## Text cleaning

Character-level cleaning of text (width, Unicode normalization, white space, and the character sets that mark masks, line ends, sentence ends and name separators) has one home, `Core/SharedKernel`: `TextCharacters` holds the character classes, `TextFolding` the width and Unicode-form operations, `TextSpacing` the white-space operations. Code elsewhere calls them; the build (`AML0011`, [build checks](../plan/poc-delivery-plan.md#build-checks)) fails when production code outside them normalizes Unicode itself, does full-width arithmetic, or writes a mask, white-space, line-end, sentence-end, name-dot or full-width character as a char literal (two literals of 〇 read as the numeral zero are allowed). Domain readings that are more than character cleaning (name keys, address normalization, ROC years, Chinese numerals, placeholders, country lookup) stay with their domain and call the module for their character steps.

The operations:

| Operation | What it changes | Keeps length | Used by |
|---|---|---|---|
| `TextFolding.ForReading` (the reading fold) | Ａ..Ｚ ａ..ｚ ０..９ to ASCII, and each CJK compatibility ideograph U+F900..U+FAFF whose NFKC is one BMP character to that character (U+F967 to 不); one whose NFKC is a supplementary character (7) or itself (12) stays; full-width punctuation, U+3000 and circled numbers stay | yes | attached news and received page text as the rules read it; at the entry of every reader that searches names in it, its text and its names (the stage rules, ruling forms, vote and second look, the news digest and model reading, news identifiers, stated ages, the age hint, AML relevance); a full name form; the quote checks of the vote and the second look |
| `TextFolding.HalfWidthDigits` | ０..９ to 0..9 | yes | `CjkText.HalfWidth`: addresses, address comparison, a stated birth date (`NewsBirthDates`), Profile keys and file names, row numbers, dates in web pages, `DocumentNumbers.Key` |
| `TextFolding.HalfWidthAscii` | U+FF01..U+FF5E to U+0021..U+007E | yes | `DocumentNumbers.ComparableKey` |
| `TextFolding.HalfWidthAsciiAndSpace` | the same, and U+3000 to a space | yes | `PartialDate` |
| `TextFolding.Nfkc` | NFKC (skipped when the text is ASCII and U+4E00..U+9FFF only, which no form changes) | no | name keys and tokens, romanisation, placeholders, gender, countries, party types |
| `TextFolding.NfkcKeepingLength` | NFKC per character where the result has the same length, else the character as written; optionally a single capital A..Z lowered | yes | the input of the news models and the stage classifier |
| `TextFolding.Nfd`, `Nfc` | canonical decomposition and composition | no | the name key's diacritic folding |
| `TextSpacing.RemoveWhiteSpace` | every `char.IsWhiteSpace` character removed | no | ruling-form lines, the vote's quote check, a judgment's 主文, the clause before a name in news, a court table's header |
| `TextSpacing.RemoveWhiteSpaceAndInformationSeparators` (and `…WithOffsets`) | the same and U+001C..U+001F, with the index of each kept character | no | the second look's quote grounding and context |
| `TextSpacing.CollapseWhiteSpace` | runs of `char.IsWhiteSpace` to one space, ends trimmed | no | cells and lines of a supplied HTML page, short labels of a fetched page, countries |
| `TextSpacing.CollapseLineSpaces` | U+00A0 read as a space, runs of space, tab, CR, FF, VT to one space, ends trimmed; LF and U+3000 inside stay | no | each line and the title of a fetched page |
| `TextSpacing.CompactNotes` | format characters (Cf) deleted, runs of white space or control characters to one space, or one LF when the run holds a line separator, ends trimmed ([Profile notes](#profile-notes)) | no | Profile notes |
| `TextSpacing.Blank` | a span replaced by as many U+3000 | yes | the news digest (quoted speech, a prosecutor's request, innocent compounds) |

On text it does not change, `ForReading` is a vectorised search (the exact set of full-width letters and digits, then the compatibility block, passing over an ideograph that maps to itself) that allocates nothing and returns the same string, so each reader may fold again; `HalfWidthDigits` likewise returns the same string when there is no full-width digit.

A lone surrogate or a noncharacter (U+FDD0..U+FDEF and the last two code points of every plane, `TextCharacters.IsNoncharacter`) never fails an operation. `string.Normalize` refuses a lone surrogate and U+FFFE (the other noncharacters it leaves as they are); `Nfkc`, `Nfd`, `Nfc` and `NfkcKeepingLength` keep every lone surrogate and noncharacter as written and normalize the text on either side of it (`Nfkc` of ﬁ U+FFFF ﬁ is fi U+FFFF fi), `CompactNotes` keeps a lone surrogate as written, and the other operations change neither.

Which input gets which today:

| Input | Cleaning at the reader (stored) | Cleaning at use |
|---|---|---|
| export fields (customer, related party, case table, Profile) | none: values are stored as written; full-width digits are folded only to parse a row number or match a Profile key | each comparison folds its own: names by NFKC and the name key, dates by `HalfWidthAsciiAndSpace`, document numbers by `HalfWidthAscii` (or `HalfWidthDigits` for the loose key), countries, placeholders and gender by NFKC, addresses by `HalfWidthDigits` |
| supplied HTML page | `CollapseWhiteSpace` on each cell and line, then read as the export | as the export |
| Profile notes | `CompactNotes`: the notes field holds the compacted text | sentence ends of `NotesEvents` |
| attached news | the files are stored as written; the item's text the rules read is its reading fold (`ForReading`, in the news reader `ProfileNewsReader`; a leading byte order mark is dropped when the file is decoded) | each reader that searches names folds its own text and names again (`ForReading`, nothing to change on folded text); then `HalfWidthDigits` for a stated birth date; `RemoveWhiteSpace` for ruling forms; `NfkcKeepingLength` for the news models and the stage classifier, whose input the fold does not change; nothing more for the language-model stage reader, the second-look prompts and the embedding passages, which receive the folded text and names |
| fetched page (received URL) | `CollapseLineSpaces` per line; no width or Unicode-form cleaning: `PageRecord.Text`, its hash and snapshot hold this text | the reading fold when the text is handed to the readers (`PageReadings.Read`, and `PageCandidates.News` for a Case), then as attached news |
| name forms searched in news or page text (Profile names, a page person's forms) | none | the reading fold at the search, with the text (the readers listed for `ForReading`), so a name and the text meet in one form whichever side was written full-width or with a compatibility ideograph; name comparison (keys, NFKC) is a separate step and unchanged |

Two folds, two purposes. Each reader that searches names in news or page text folds its own text and names at its entry, so a direct caller with unfolded text (a test, a measuring tool, any later caller) reads exactly what the Case reads, and a folded name never meets unfolded text. The boundary fold (the news reader, `PageReadings.Read`, `PageCandidates.News`) is what shown text and offsets rest on: every reader, digest and quote of one item sees the same folded characters at the same places. On text already folded the readers' folds find nothing to change and allocate nothing.

Named sets that differ today. Where two readers use different characters for one notion, each set is its own member and none is unified; the differences are current behaviour, kept until they are measured ([phases](../plan/poc-delivery-plan.md#text-cleaning-phases)):

- sentence ends: 。！？； (`CjkSentenceEnds`, the notes' Chinese ends); 。！？； and LF (`CjkSentenceOrLineEnds`: `CjkText.Sentences`, the stage rules, news identifiers); 。！？； and `!?;` (`IsSentenceEnd`: the stage classifier, the second look's sentences with every line break); 。！？；, `!?;` and LF (`SentenceOrLineEnds`: news models' reading, the second look's context, age words in documents). The PDF reader's line end (`PdfText`) also holds ：, `.`, … and closing brackets: it tells a wrapped line, not a sentence;
- line ends: CR LF VT FF NEL LS PS (`IsLineBreak`, the second look) and the same without CR (`IsNotesLineSeparator`, the notes, whose lines are split before);
- white space: `char.IsWhiteSpace` (the set of regex `\s`) everywhere, except U+001C..U+001F added for the second look, white space or control characters for the notes, space, tab, CR, FF, VT and U+00A0 within a fetched page's line, and space, U+3000 and tab (`InlineSpaces`) after a name in news;
- masks: ○ 〇 ◯ ● × (`IsMaskSymbol`: the name key); these and Ｏ O (`IsMaskedFormMask`: the masked form); these and ＊ * Ｘ X (`IsHiddenNameMask`: a name that hides who it is); O o X x beside an ideograph (`IsLetterMask`); ? * U+FFFD (`IsUnrenderable`); ○ ◯ (`PageNameMasks`: a redacted page name); * ＊ ○ Ｏ O in an ID number after its first letter, ○ Ｏ O 〇 in an address (news identifiers; O because the reading fold writes Ｏ so); ○ in a ruling's name list (`StageNameMasks`);
- ideographs: U+3400..U+9FFF (`IsCjk`); U+4E00..U+9FFF (`IsCjkUnified`, the NFKC shortcut and regex `\p{IsCJKUnifiedIdeographs}`); Han ideographs with the compatibility block and the supplementary planes, without the hexagrams (`IsHanIdeograph`); `IsCjk` and the supplementary planes (`IsCjkOrSupplementaryIdeograph`, beside a letter mask); U+3400..U+9FFF, U+E000..U+FAFF and U+20000..U+323AF (`IsNameTermIdeograph`, retrieval). The news models' tokenizer keeps BERT's own ranges (`BertWordPiece`), as it was trained;
- digits: `char.IsAsciiDigit` (in read text every digit of ０..９ is already ASCII), `char.IsDigit` (a name of digits only), any decimal digit rune (`IsDecimalDigit`, a mixed number beside an age);
- name dots: · ‧ ・ ･ (`IsNameSeparator`, name words) and · ． ・ ‧ • (`NewsNameDots`, a transliterated name in news); retrieval splits words at space - , . · (`NameTermSeparators`).

Digits in a pattern. A pattern whose digits `int.Parse` reads (a year, a date, an age) writes `[0-9]`, never `\d`: `\d` matches every Unicode decimal digit, full-width and other scripts' digits too, and `int.Parse` refuses those with an exception.

Current limits:

- The reading fold is the only width and Unicode-form cleaning of news and page text, and it keeps length; anything that changes length (full NFKC, white space) is still done by each reader on its own.
- The notes field holds compacted text, not the text as written.
- Offsets (evidence locations, a page person's mentions and identifiers, news model spans) are against the stored text: the reading fold keeps length, so an offset into the folded text is the same offset into the stored one. A cleaning that changes length would move them.

Shown text. A quotation, a digest value or a model quote taken from the read text keeps the source characters, except that full-width letters and digits and compatibility ideographs appear in their folded form (a full-width Ａ as A, U+F967 as 不); a page person's forms are written so. A model's quote may hold either form: the vote's quote check and the second look's grounding compare quote and text both through the reading fold, and the quote is kept as the model wrote it.

Measured on 3,553 documents (11.1 M characters) of the project's text sets: full-width letters and digits occur in 285 documents, compatibility ideographs in 621 (8,581 occurrences, the compatibility form of 不 alone 749 in 204 documents, which hid 不起訴 and read INDICTED); folding the text and the searched names the same way reads 30 more legal stages and loses none. The input of the news models and the stage classifier (through `NfkcKeepingLength`) is the same on every document; the language-model stage reader, the second-look prompts and the embedding passages now receive the folded text and names, and that change of their input is not measured ([measurements](../plan/poc-delivery-plan.md#text-cleaning-phases)).

## Input inventory

- Source case data is read-only.
- Every attachment is inventoried. File type is decided by content, not extension: a `.txt` may be page source, an extracted table or hand-copied text.
- File extensions are matched in any letter case (`案件資訊.TXT`, `名單資料_1.HTML`). Two input files that read as the same export file (`名單資料_1.html` and `名單資料_1.txt`) are an input error; the upload is rejected.
- An attachment the extractor cannot read (image, Word, unknown format, or a `.txt` holding markup that is not an export page) produces an `UNSUPPORTED_ATTACHMENT:<file>` finding. It is disclosed as unread, never treated as "no data"; opening an image does not mean its text was read.
- An archive over the file-count or extracted-size limit stops the whole batch; it is never truncated or partially accepted.

Customer, related party and Profile data are kept per person; one person's values are never attributed to another. Related parties arrive in their own file (e.g. `客戶-關聯人背景資料.txt`, `key ：` lines) with their role (e.g. 帳戶持有人的法定代理人) taken from the case table. The account holder's files are still read for a related-party hit and stored as case context, linked to the account holder, not to the related party. The other way round, a Case on the customer itself that carries the related-party file names the people the customer is tied to (a legal person's senior managers): each `姓名/名稱` block becomes one related person of the customer, a company when its 類型 is not a natural person, with the relation 關聯人 since the file states none. Only the name is taken; the layout (one block per `姓名/名稱`) is assumed, as no sample has such a Case.

## File layouts

- Per-Profile file names (`名單資料_<id>`, `新聞資訊_<id>`, `新聞資訊<n>_<id>`; `.txt`, `.html` or `.htm`) are read one way everywhere (`Core/PartiesAndLists/Retrieval/ProfileFileNames`: the case reader, the export's known files, the list search's guard and the services' `ProfileFiles.IdOf`). Full-width digits are read as half-width, so `名單資料_１２３.txt` is Profile 123 and `新聞資訊１_１２３.txt` its news item 1; a half-width and a full-width copy of one file are a duplicate. A name with digits of another script (or a news number past six digits) is no per-Profile file: it is kept as an attachment and reported `UNSUPPORTED_ATTACHMENT:<file>`, never read.

- Customer files (`客戶-背景資料`, `客戶-聯絡資料`): a label line followed by its value line. A value line that is itself one of the known labels means the value was blank (`FIELD_BLANK`; in the contact file an address followed directly by its block's 國家 label is no address, `FIELD_BLANK:<role>` such as `FIELD_BLANK:永久地址`). 客戶別名 is one more name form of the customer, compared like 客戶名稱 and 本地名稱 (kept once when it repeats one); 職位, else 職稱, is the customer's title and 出生地點 the birth place, both shown and never compared. 開戶日期 is the account-opening date, read as a partial date like 出生日期 (an unparseable value is `UNPARSEABLE:開戶日期`) and used only against the Profile's date of death ([death before account opening](identity-adjudication.md#death-before-account-opening)). A dash or blank in any of them is missing.
- Related-party file: `key ：` or `key :` lines (full- or half-width colon), the value on the following line or lines, joined with a space when it spans several; a key followed directly by the next key has an empty value. The file can list several parties. For a related-party Case the subject's block is chosen before any field is read, and only its fields are read: a `參考號碼` key opens a block, and the subject's block is the one whose 參考號碼 equals the case table's 關聯方參考號碼 (full-width letters and digits folded). The binding key is required on both sides: with no such block (a stale or another party's file, a block without 參考號碼, a file without any, or a case-table row without 關聯方參考號碼) no field is read and the subject carries `RELATED_PARTY_NOT_FOUND` beside the `FIELD_ABSENT` findings; the case table's reference, if any, stays the subject's. A file that cannot be bound is never read on trust, even when it names one party, because a wrong MATCH on another party's identity costs more than a REVIEW. No field is read either, with `AMBIGUOUS:參考號碼`, when the subject's reference has two blocks that differ (one repeated unchanged is read once), when any key repeats inside its block (every key is read once; a second address is its own key, `永久地址 2`), or when a line starting with 參考號碼 in any other spelling (a suffix such as `參考號碼2 ：`, or the value on the same line, `參考號碼：R1`) appears inside it: such lines are another party's whose boundary was lost, and reading on would fill the subject's missing fields with theirs. Another party's lines that share no key with the subject's block and carry no 參考號碼 line cannot be told apart and are still read. A Profile file is one record: a second `Profile_ID` in it that differs, empty included, makes the file unreadable (`MALFORMED`), so another record's tables never join the Profile its name gives.
- Profile file (`名單資料_<id>`): `key:\tvalue` lines, or `key:` followed by a tab-separated table whose numbered rows are read. Row numbers may be full-width. A row with fewer cells than its table needs is left out with an `UNPARSEABLE:<table>` finding (e.g. `UNPARSEABLE:職位`); the rest of the Profile is still read. The 國家資料 row `Resident of` is the Profile's residence country (not nationality, [country roles](#country-roles)); `已故?:` is read as a flag (True/False and the [flag words](#source-flags)), an unreadable value giving `AMBIGUOUS:已故?`. Neither is compared. The vendor's notes are read as [Profile notes](#profile-notes).
- News files: every `新聞資訊_<id>`, `新聞資訊1_<id>`, `新聞資訊2_<id>` … of a Profile is read, the unnumbered one first, then by number (at most six digits). Each is one news item; how several are combined is in [identity adjudication](identity-adjudication.md#several-news-items) and [watchlist](watchlist-and-adverse-information.md#several-news-items). A news file has one of two shapes:
  - Media article: id line, section, headline (third line), author, word count, the publication date (searched in the first eight lines only, the header block: the date is the sixth line, with two spare for a wrapped headline or section; a body line that is just a date is never the header date; a news file whose header date cannot be read is kept whole, header lines included, with the finding `UNPARSEABLE:<file>:header` on the Case) as a line such as `2026 年 9 月 6 日` or `2026年9月6日` (full-width digits too), read by the date parser so an impossible date such as 13月 or 2月30日 leaves the date out; the publisher the line after it; then optional header lines in this order: a source code such as `SMPL` (known by its place: only when a language line follows it, so an acronym opening the body stays body), a language such as `中文(繁體)`, a copyright line; the body; the trailer. The trailer is the last `文件 <id>` line (the document ID) when only blank lines and the `UI <version>` line follow it; any other line of that shape is body. When the version line follows and the line before `文件` is a short line (60 characters or fewer) without a CJK character after a Chinese body, that line is the provider and is trailer too; otherwise it is body (an English body's last line cannot be told from a company name, so it is kept). A file cut after its date line has a date and no body.
  - Court press release, tried only when the file has no media date line (so a `公告日：` line in an article's body does not change its shape), and known by a dated `公告日：` label in the leading header block (spaces allowed inside the labels, as in `公 告 日`): the date is dotted, `106.05.09`, read as 民國 at DAY precision only after this label (a four-digit year is AD; text after the date, such as share links, is ignored); `發布單位：` is the publisher, `標 題：` the title, `檔案下載：` and the file name on its own line are header. The header is the leading block only: a label after the first body line is body. The body follows. A release without a date in its header is read as plain text without a date. `PartialDate.Parse` itself still refuses a bare ROC year.
  - The text the readers see is the title and the body: no author, word count, source code, language, copyright, provider, document line or version line. The identity and stage rules read that text only, never the header and trailer lines.

## Profile notes

The vendor's free text on a Profile, `Watchlist ProfileNotes: …` on one line or `ProfileNotes:` followed by wrapped lines, is kept as `notes` on the Profile: the text compacted as below (not as written), its location (`名單資料_<id>.txt:<line>`) and its parts. The text runs until a line with one of the Profile's own keys (Profile_ID, 記錄類型, 性別, 已故?, 狀態, 關鍵字 and the table sections 主要名稱, 國家資料, 類別, 日期, 職位, 地址, 來源 …) or any section key followed by a tab-separated row (a table is not notes text); any other key line (`Keywords:`, `Charges: …`, `https://…`, `備註：…`) continues it. An unknown scalar key after the notes is therefore kept in them: the lesser harm, since nothing is lost. A second notes heading in the same Profile continues the same notes rather than replacing them. Wrapped lines are joined with a space and split at the vendor's labels (Last Reviewed Date, Record Status, Comments, Keywords, People mentioned, Companies mentioned, Associated Entity Details, Profile); text before the first label is a part without a label.

- Without wasted whitespace: before the bound, a character that occupies no space (Unicode category Cf, in any plane, so a tag character too: zero-width space, zero-width joiner and non-joiner, word joiner, byte order mark, soft hyphen, bidi marks) is deleted, so the token it sits in stays whole (a word joiner inside 1950 still leaves 1950); every run of whitespace and control characters (spaces, tabs, ideographic and no-break spaces) becomes one space, or one line break (`\n`, never `\r`) when the run holds a line separator (LF, CR, VT, FF, NEL, U+2028, U+2029); the ends are trimmed (`TextSpacing.CompactNotes`, [text cleaning](#text-cleaning)). Combining marks and variation selectors are text and stay; the stored notes and the parts hold this text, and every reading of the notes, events and births alike, reads it. One line break is kept because it is the only sign that a new statement may start. The location still names the notes' first line in the file.
- Bounded: over 32,767 characters of the compacted text (Excel's limit per cell; blank lines, indentation and padding do not count) the text is cut there with `FIELD_TRUNCATED:ProfileNotes`; the kept part is read as any notes, and where the [notes rules](identity-adjudication.md#birth-date-stated-in-the-profile-notes) read the notes the cut blocks every automatic MATCH (the unread tail may state a birth date). The bound is also what limits the cost of reading the notes for events, whose patterns run without a match timeout: 447 ms of processor time at the bound on the slowest invented shape, in a Release build.
- Stored in the Case input and cited in the explanation's source list as `<Profile key>#notes` (Watchlist ProfileNotes, a Profile record).
- Read for two things only (`NotesEvents`, word lists in `IdentityAdjudication/PairEvidence/Notes/NotesEventWords.cs`): dated events of the Profile person, for the advisory [implausible age](identity-adjudication.md#implausible-age-at-a-dated-document-advisory), and the person's own birth date, for the review note `NOTES_BIRTH_DATE_CONFLICT`, which concludes nothing and blocks every automatic MATCH ([birth date stated in the Profile notes](identity-adjudication.md#birth-date-stated-in-the-profile-notes)). No other field, evidence, stage or condition is read from the notes.

What is read. Only the narrative parts: the text before the first label, `Profile` and `Comments`; never `Keywords`, `People mentioned`, `Companies mentioned`, `Associated Entity Details`, `Last Reviewed Date` or `Record Status`. Each part is cut into sentences at `;`, or `.` `!` `?` followed by whitespace and a capital, a quote or a bracket; for events a line break is a space (wrapped lines are one text, also in a typed part). A sentence gives events when all hold:

- it refers to the Profile person: a whole Latin name form (any case), a token of one of at least three letters written capitalised, or he / she. A two-letter token (An, Li, Ma) alone never identifies the person;
- it names, anywhere, no relative, associate, company or namesake that may be its subject: father, mother, wife, husband, son, daughter, brother, sister, uncle, aunt, cousin, nephew, niece, grand- and step- forms, in-law, family, associate, partner, accomplice, co-defendant, employee, colleague, employer, aide, secretary, driver …; company, firm, Ltd, Inc, Corp, LLC, PLC, Co., founded, established, incorporated, registered, the group, the bank …; namesake, another, same name, unrelated, confused, mistaken (so "Chen's company Sample Ltd was fined in 2003" is skipped, whatever he / she or name it holds);
- no other party stands before its act word, where it may be the subject: victim, witness, investor, informant, complainant, prosecutor, police (singular and plural). After the act word it is the act's object and the sentence is read ("Chen defrauded investors in 2004"); "A victim said he was defrauded in 2004" is skipped;
- it is no review, update or listing date (reviewed, review, updated, added to, listed, as of, record status …), no birth (born, birth, DOB), no negation or denial (not, never, no, neither, nor, denied), and no hypothesis or future (if, could, might, would, will, may be, planned to, expected to, scheduled to, wanted to …). An alleged act counts: allegedly does not block;
- it names no law or event by its year (the 2001 Securities and Exchange Act, the Act of 2016, the 2008 Olympics, the 2004 election): the sentence is skipped whole;
- it holds an act word: charged, indicted, arrested, detained, convicted, sentenced, prosecuted, pleaded / pled / found guilty, jailed, imprisoned, fined, wanted, sanctioned, extradited, defrauded, embezzled, laundered, bribed, misappropriated, smuggled, trafficked, forged.

A number is a year only in a date context, and every such date in the sentence is then an event at the precision written: a full date (`12 March 2005`, `12-Mar-2005`, `March 12, 2005`, `2005-03-12`), a month and year (`March 2005`), a span (both years of `between 2003 and 2006`, `from 2003 to 2006`), or a year 1900 to 2099 right after in, since, during, by, until, till, before, after, around (optionally "the year"), or early / mid / late. A bare number is never a year (`fined USD 2000`, `NT$2000`, `Docket 2005/123`, `Case 2005-123`, `Article 2005`, `2,005,000`), and a context year is dropped when a separator and a digit (`in 2005-123`), a currency or a unit (`in 2000 shares`, USD, NTD, dollars, people, kg …) follows it. The date parser checks the calendar; a date that starts after the analysis date (`PartialDate.IsRealDate(asOf)`, no clock read) is no event and no birth date. Each event keeps its sentence's place, `名單資料_<id>.txt:<line> <label> 第 N 句`.

The guards are read over the whole notes, every part and subject, since they can only silence the hint: a stated age (aged 45, age 45, Age: 45, 45-year-old, 45 years old), and the birth dates of any sentence with born, birth, Date of Birth or DOB (there a bare year counts, `DOB: 1980`). In a narrative part, a birth sentence also gives the person's own birth date when it passes the same subject, review, negation and hypothesis tests, begins with a whole Latin name form of two tokens or more (after an optional Mr, Mrs, Ms, Miss, Dr or Prof only), and the birth word follows the name (joined only by 's, a comma, a bracket, a colon, a dash, (who) was / is or date of); the date is the first one right after the word (after on, in, is, was, a colon or a dash only), with its sentence's place. Since birth sentences only block an automatic MATCH, each line break may be a space (a wrapped line) or a sentence end (a new line): they are read with every break a space, with every break a sentence end, and from each line start the first sentence of the rest of the part and of the text up to each of the next four line breaks, breaks as spaces (a statement that opens a line, wraps over at most four lines and may end at a break without a full stop). Each line-start text is at most 300 characters of the compacted notes, cut back to the last space so no partial token (a date's year alone) is read, so the work stays linear; a part or a line start whose text (that window) holds no birth word is skipped, which changes nothing but the cost. The findings are united. The line breaks are taken from the raw notes, since the stored parts hold the lines joined, each part located after its label; the date count takes the first reading only, and a sentence's place is that of the first reading's sentence it starts in. For births, 。！？； also end a sentence (English notes written with CJK punctuation); events keep `;` `.` `!` `?` only. A tab, ideographic or no-break space inside a name is one space by the compaction above. The accepted cost: a new line may split an appositive from its subject (`His father,` / `Chang Wen-hua, was born in 1950.`), and the father's date then holds the pair from MATCH. Any other word before the name, he / she, or a label alone (`DOB: 1950`) gives none: the parts are the wrapped lines joined, so such a sentence may follow a relative's name. Every four-digit number of the raw notes is also kept, for that conflict's near-year guard. A dot after Mr, Mrs, Ms, Dr, Prof, Jr, Sr or St ends no sentence, for events and births alike. A day may carry any ordinal suffix (`12th`, and leniently `12st`: still 12 March), for events and births alike. Over 100 date mentions (birth sentences and events counted together) the notes give no event, while the birth dates are still read; notes over `ProfileNotes.MaxCharacters` (the cap above, checked again by `NotesEvents.Read` rather than trusted to the reader) are not read, with `UNPARSEABLE:ProfileNotes`, which blocks every automatic MATCH where the notes rules read them ([fail closed](identity-adjudication.md#birth-date-stated-in-the-profile-notes)). The patterns have no match timeout, so the reading never depends on machine load: they are NonBacktracking, linear in the text, every loop is linear in the text (a sentence's place is found by binary search), and the size guard bounds the cost (under half a second of processor time per reading at the cap on the slowest invented shape; [measured](../plan/poc-delivery-plan.md#implementation-notes)).

Known limits. The lists are closed and English only, and known to be incomplete. The subject test is sentence-level and word-based, not grammatical: a sentence naming the person and a relative or a company is skipped whole, even when the act is the person's ("Chen, chairman of Sample Co., was indicted in 2010" is a miss); a sentence naming the person and an unlisted other person ("Chen and Lin were charged in 2005") is read as the person's. "he" refers to whoever the vendor meant. A vendor narrative may mix persons (merged namesakes): the reader cannot tell. Abbreviations such as "Co. Ltd" or "Mr. Chen" may split a sentence, which can only drop its person reference. A date in a context the rule does not know ("in the year of 2005", "05/2005", a date written day/month/year) is not read; a context year of another kind in a sentence with an act word (a hearing, an appeal) is read as the event. A birth statement written in Chinese (`張文華出生於1950年。`), a year split across lines (`19` / `50`) and a statement that opens a line and is wrapped over more than four lines (one word a line) without a full stop are not read.

## Known reader limits

Readings of the export layout that can be wrong, kept because the layout gives no better signal (the notes by `ProfileSections`, the news by `ProfileNewsReader`):

- a notes line starting with one of the Profile's known keys ends the notes, even when it was meant as notes text;
- a notes line that is a key with an empty value followed by a tab-separated row ends the notes, as a table section would, so a table after the notes (an erratum, a list of related persons) is not notes text, and the notes are not marked cut; the notes' birth date concludes nothing, so this can only leave its review note and its block on the direct document match in place;
- in a CJK media article, a short Latin last body line (60 characters or fewer) standing directly before the document line, with the version line after it, is taken as the provider line and left out of the text;
- a blank line between the provider line and the document line leaves the provider in the text.

## Candidate table

The 疑似符合的名單資料 section of 案件資訊 lists the candidate rows. A case table without this section is an input error.

- Columns are found by header label, not by position. The required columns are 編號, 姓名/名稱, 名單資料編號, 理由 and `Is RCA?`; a missing one is an input error. A full-width 名單資料編號 is read as half-width digits, so it still finds its Profile file.
- The header may span two rows. When the second row holds sub-labels only (the `.txt` export), each parent label with sub-labels is expanded in order: 是否符合名單？ → 全不符合, 全符合 and Name Property → PEP, 黑名單, 負面新聞. When the second row is as wide as the first and holds every required label (an HTML header with rowspan carried down), it is used as is. The second line is a header only by one of these two whole shapes; one cell that holds a label does not make it one. The expansion is an unconfirmed assumption: the samples show the header but no flag values ([open questions](../plan/open-questions.md#data-and-source)).
- The expected sub-labels in another order, or a carried-down row with other sub-labels, produce `UNPARSEABLE:candidate_header`, and every row's PEP, 黑名單 and 負面新聞 flags are `UNPARSEABLE`. Under a header with parent labels, any other second line that is no numbered row (other words, or a parent repeated in the first row) leaves the columns unknown, so every row is unread (below).
- The section ends at the first later line that starts with 客戶檢核處理紀錄 and holds nothing in another cell. A line after it that has the shape of a candidate row (a number under 編號 and enough cells) is an unread row too: the heading may stand before the candidates.
- Blank lines are skipped. A row with too few cells, or whose 編號 is not a number (full-width digits are read), is left out with `UNPARSEABLE:candidate_row:<line>` (1-based line in 案件資訊), and its line is listed in `CaseInput.UnreadCandidateRows`, which makes the analysis [incomplete](../domain/case-and-explanation.md#revisions). A row with more cells than the header is kept with the same finding, and its three flags and `Is RCA?` are `UNPARSEABLE` because they cannot be placed.
- `Is RCA?` is kept as a flag value (YES, NO, MISSING or UNPARSEABLE), so a NO is told apart from a blank; it is not one of the three list flags.

## Source flags

PEP, blacklist and adverse-news flags and `Is RCA?` are read per candidate row:

| Source text | Value |
|---|---|
| 是、✓、✔、☑、V、Y、Yes、TRUE、1、checked、on, or a ticked checkbox | `YES` |
| 否、不是、X、✗、×、☐、N、No、FALSE、0、unchecked、off | `NO` |
| blank, -, –, —, －, N/A, NA | `MISSING` |
| anything else, or a flag the [candidate table](#candidate-table) cannot place | `UNPARSEABLE`: re-read the source; if still unreadable the case cannot be published |

Words are matched in any letter case. `NO` is an explicit value, not unknown.

## Legacy review records

Earlier manual results in the input, such as "是否符合名單", "理由" and the 客戶檢核處理紀錄 section with its table, are extracted as ImportedDecision ([case management](pipeline-api-and-batch.md#decision-records)) and excluded from every evidence path. In the candidate table they are read per row: the bank's 是否符合名單 cells (全不符合 and 全符合, joined with ` | ` when both hold a value) and 理由, each with the row's Profile ID; a dash is no decision. The exclusion ends where that table ends; if the heading has no table, or text after the table looks like a continuation, a `LEGACY_RECORD_BOUNDARY_UNCLEAR` finding asks the reviewer to confirm. Source flags are not decisions and stay usable.

## Name normalization

Preserve original name, language/script when known, components, source alias type and generated comparison variants.

Processing includes:

- Unicode NFKC;
- case, full-width/half-width and whitespace normalization;
- controlled Traditional/Simplified Chinese comparison variants;
- Vietnamese diacritic-preserving and diacritic-free forms;
- controlled given/family-name order variants;
- romanization variants of Chinese names for retrieval and comparison: Hanyu Pinyin, Wade-Giles, Tongyong, Taiwanese passport spellings (e.g. JENN, JEN, REN for 仁; JONG, JHONG, CHUNG, ZHONG for 鍾/鐘); every syllable must share a Pinyin reading from a controlled table (`Romanization`), and a match is recorded as `ROMANIZATION_VARIANT` ([what it is worth](../domain/identity-rules.md#names));
- variant characters with the same reading (鍾/鐘) as comparison variants;
- hyphen and punctuation variants.

In the PoC (`NameComparison`, `Romanization`):

- The comparison key is built per Unicode code point, so characters outside the Basic Multilingual Plane count as one character. After NFKC, diacritics and case are folded and spaces and punctuation removed; letters, digits and private-use (造字) characters are kept. A kana voicing mark (゛ U+3099, ゜ U+309A) is no diacritic: it makes another sound, so ゴウダ and コウダ are different names (and みすゞ and みすゝ: the voiced iteration marks ゞ ヾ keep theirs), and ゴ written as コ + U+3099 is ゴ. A character the source could not render or chose to hide is an unknown character, and a name holding one is never EXACT, not even against itself: `?`, `*` (and ？ ＊), U+FFFD, the masks ○ 〇 ◯ ● × (`TextCharacters.IsMaskSymbol`; the other mask sets are listed in [text cleaning](#text-cleaning); 〇 U+3007 is also the numeral zero, read as a mask in a name only, never in a numeral or date), and O, o, X or x (Ｏ ｏ Ｘ ｘ after NFKC), alone or in a run, standing next to a CJK character on one side with no Latin letter on the other (張O華, 張o華, 張XX華, 陳XX, 林OO, 張文華X, X文華); elsewhere they are letters (Oscar Xu, O'Connor, and a Latin word written beside the characters: 王大明Oscar, 張文華Xu, Max王大明). Repeated identical characters (張張張) are read as written. The equality test reads all of them so, and so do the test for a masked name (`NameComparison.HasMask`: a masked name is never a romanisation variant, nor a full form for [stated ages](identity-adjudication.md#age-stated-in-a-source)) and the list search's exact-alias and reading tiers, which are built on its keys (a masked name has no key there, [retrieval](identity-adjudication.md#the-list-search-of-a-case)), except 〇: there it stays a character the key drops, as it was before it became a mask, so a name holding it (臺北一〇一) is still found by the exact tier. The other retrieval keys (BM25 tokens, n-grams) and the document-number keys read none of them as masks.
- `NameComparison.IsName` is the one validity check of a name field, used by the readers and by every name comparison: a value is not a name when the whole value is a placeholder ([missing values](#missing-values)), digits only (00000000, 1980/05/20) or has the form of a document number (one token, hyphens aside, of one or two ASCII letters, six or more digits, then at most one check letter or a bracketed check character: A123456789, P00123456, S1234567A, A123456(A)). Numbered romanisation (Ou1Yang2Wen2Hua2Ming2) and a placeholder word beside another name part (Na Wen-Hua, Hans Null) are names. Such a value is missing: the readers drop it with a finding, and the comparison ignores it, so a pair of them is `SUBJECT_MISSING` or `PROFILE_MISSING`, never EXACT. A label before a name (姓名：張文華) and two names in one cell (張文華 / 林美玲) are kept as written.
- A masked name, as published judgments and press releases write a de-identified person (王○○, 王○明), is one name however the mask is written: in a name holding an ideograph and nothing else but the masks ○, 〇, ◯, ●, × or Ｏ or O, each of those is written ○ (`CjkText.MaskedForm`: 王ＯＯ and 王OO give 王○○, 王〇明, 王●明 and 王×明 give 王○明; 王大明, JOHN O, ○○ and 王O明A are unchanged). The news models' reading uses it to keep one person one entity ([news models](watchlist-and-adverse-information.md#news-models)).
- Name words come from NFKC and a split on any whitespace (including U+3000) and the middle dots · ‧ ・ ･; the order variants move the surname to either end.
- Simplified/Traditional folding uses the one-to-one entries of the OpenCC character table (`Data/hans-hant.txt`; one-to-many entries are left out) plus a controlled list, which wins; a table entry that reaches a character of the controlled list goes on to its target (为 → 為, 麺 → 麵). The controlled list joins, besides 鍾/鐘/钟, the variant forms 傑/杰, 啟/啓/启, 眾/衆/众, 涂/凃, 真/眞, 衛/衞, 青/靑, 清/淸, 為/爲, 高/髙, 寶/寳, 柏/栢, 妍/姸, 嫻/嫺, 敘/敍, 珍/珎, 裏/裡, 麵/麪, 匯/滙, 產/産, 教/敎, 線/綫, 妙/玅, 柳/栁, 勳/勛, 坤/堃, 廣/广, 萬/万, 黨/党 and 須/须. Characters that are distinct surnames (涂/塗, 云/雲, 余/餘, 后/後) are never folded, nor are pairs that are also names or words of their own: 哲/喆, 梁/樑, 凌/淩, 岡/崗, 著/着, 妝/粧.
- A native-script (Han) form, for the [native-script name conflict](identity-adjudication.md#native-script-name-conflict), is any name form holding a Chinese character (U+3400 to U+9FFF, or the supplementary ideograph planes U+20000 to U+3FFFF): on the customer side 客戶名稱, 本地名稱 or 客戶別名, on the Profile side any primary name or alias. It is complete when its comparison key holds Han characters only and it is neither masked nor anonymised; a form with kana, hangul or Latin letters beside the characters, an unknown character or a private-use (造字) character is not complete, and its presence silences the check. A form in kana or hangul alone is not a Han form. Characters that may be the same there (fold equal, or joined by the project's hand-curated `Data/possibly-same-characters.txt`, which is not a third-party table) only silence the check; name equality does not use them.
- Romanization uses the Taiwan consular romanization table (`Data/romanization.txt`: Hanyu Pinyin, Wade-Giles passport form, Tongyong) plus a controlled list of passport spellings (LEE, JENN, JONG, SOONG); Chinese characters are read through the Unihan Mandarin readings (`Data/hanzi-pinyin.txt`) to give Pinyin retrieval keys across scripts. Each data file carries its attribution, source and license in its header lines ([third-party data](../plan/poc-delivery-plan.md#third-party-data)).

Source aliases and generated search variants remain distinguishable.

Names keep their source characters and script; the rules for it have their home in [identity rules: names](../domain/identity-rules.md#names).

## Missing values

What a missing, ambiguous or unreal value means for a comparison has its home in [identity rules: missing, ambiguous and real values](../domain/identity-rules.md#missing-ambiguous-and-real-values); this section says how values are read. An ambiguous value is, for example, a single letter in a tax-ID field (`AMBIGUOUS`).

The "no data" texts (`SourceValues.IsPlaceholder`, whole value only): 未提供、未記載、不詳、無、N/A、NA、n.a.、none、null、unknown, not available, the dashes -、--、–、—、－, and the sentinel values `0`, `00000000`, `1900-01-01`, `0001-01-01` and `9999-12-31`. Text with extra content, such as 「未提供（居住國臺灣）」, is a value. 無錫市, 無業 and 無國籍 are real values.

The validity check of each field kind:

- a name: `NameComparison.IsName` ([name normalization](#name-normalization)). A Profile name row whose parts are all placeholders is dropped with `PLACEHOLDER_DASH:<table>` (dashes only) or `PLACEHOLDER_TEXT:<table>`; otherwise a placeholder part is no part of the name (`1 Yu-lan N/A` reads Yu-lan), except NA, Null and None, which beside another part are name words (`1 Wen-Hua Na` reads Na Wen-Hua) and alone no name; any other non-name is dropped with `UNPARSEABLE:<table>` (主要名稱, 拼寫變化). A customer or related-party name field (本地名稱, 客戶名稱, 客戶別名, 姓名/名稱) holding a non-name is dropped with `UNPARSEABLE:<field>`; a placeholder has its placeholder finding;
- an organisation: `SourceValues.IsOrganization`, not a placeholder. A Profile role (職位) whose organisation is a placeholder is read with no organisation; it is a role without its organisation in the [role-date check](identity-adjudication.md#hard-conflict-gate) and no employer in the employment comparison;
- a date: `PartialDate.IsRealDate` ([date precision](#date-precision));
- an age: 1 to 120 with its unit ([ages in source text](#ages-in-source-text));
- gender: 男, 男性, M and MALE read as male; 女, 女性, F and FEMALE read as female, ignoring letter case and width. A non-placeholder that is not one of these is missing with `UNPARSEABLE:性別`.

"No data" has these distinct causes, kept apart:

| Cause | Recorded as |
|---|---|
| field absent in the source | `MISSING`, finding `FIELD_ABSENT:<field>` |
| field present but blank | `MISSING`, finding `FIELD_BLANK:<field>` |
| field holding a dash (`-`, `–`, `—` or full-width `－`) | `MISSING`, finding `PLACEHOLDER_DASH:<field>` |
| field holding placeholder text (未提供, 不詳 …) | `MISSING`, finding `PLACEHOLDER_TEXT:<field>` |
| format not supported | `UNSUPPORTED_ATTACHMENT` finding; not MISSING |
| parsing failed | `UNPARSEABLE` |
| lookup not completed (network/system) | verification `UNAVAILABLE` |
| lookup completed, nothing found | verification `NOT_FOUND`; not proof of a different person |

The first four findings are recorded for the subject's identity fields (names, gender, DOB, nationality, document number) and shown in the explanation. Only the last two causes belong to [verification records](../domain/screening-and-sources.md#verification-records). A fact missing from the extracted list does not mean the source lacks it.

## Date precision

```text
YEAR | MONTH | DAY | UNKNOWN
```

That precision is kept, several dates are kept and a date is never guessed has its home in [identity rules: dates](../domain/identity-rules.md#dates): `1991` is never `1991-01-01`. An unparseable date is `UNPARSEABLE:<field>` (customer and related-party 出生日期, Profile Date of Birth and Date of Death; a Profile date row without its date cell too, while a blank, dash or placeholder-text cell is missing with its [missing-value finding](#missing-values) and a sentinel date below stays unparseable); an unparseable role start or end date is left empty with `UNPARSEABLE:職位`.

Dates are read by `PartialDate.Parse` (one date) and `PartialDate.ParseAll` (every date in a cell):

- accepted forms: `1973`, `1972/4`, `1990-07`, `1992/4/10`, `1980.05.20`, `19800520`, `1980年5月20日`, `12 March 1950`, `March 12, 1950`, `04 Mar 1980`, `Sept. 4, 1980` (an English month in any case: its full name, or its first three letters or Sept with or without a full stop; no other shortening), and `民國62年6月12日`, `民國62年6月`, `民國62年` or `民國 62 年 6 月 12 日` (an explicit 民國 year is converted by adding 1911; 民國 needs 年, a month needs 月 and a day 日, so `民國69`, `民國69年5` and `民國69年5月20` are `UNPARSEABLE`, as is `1980年5月20`); a three-digit year with a leading zero written as three parts with `/` (`069/05/20`) is a ROC year, and no other form of it (`069-05`, `010.05`, `069/05`) is read; full-width digits and separators (`１９７３／６／１２`) read as half-width;
- a time after the date (`2026/9/10 下午 01:00:15`, `…T10:00:00+08:00`) is dropped; any other remainder (`(est.)`, `?`, a loose number after `民國69年`) or a label before the date (`DOB: …`) makes the cell `UNPARSEABLE`;
- a cell with two different dates holds two values: a Profile Date of Birth cell gives two birth dates (`PROFILE_MULTIPLE_DOB`), a Date of Death cell counts as two dates of death; for a single-valued field (customer 出生日期, 開戶日期, role start or end) the cell is `UNPARSEABLE`. The same date written twice in one cell, or in two Date of Birth rows, is one date (no `PROFILE_MULTIPLE_DOB`);
- a month or day of `00` lowers the precision only in the numeric form with `-` or `/` and three parts (`1990/00/00` is YEAR, `1990-07-00` is MONTH); a day with a `00` month is unparseable. A 0 month or day in any other form (`1980.05.00`, `19800500`, `0 March 1950`, `1980年5月0日`, `民國69年0月0日`) is `UNPARSEABLE`;
- not a date, and so `UNPARSEABLE`: a placeholder (`1900-01-01`, also written `1900-00-00`, `1900-01-00`, `1900-01` or `1900`; `1899-12-30`, `1899-12-31`, also written `1899-12`, `1899-12-00`, `1899-00-00` or `1899`; `0001-01-01`, `9999-12-31`), a year outside 1800–9998, ROC year 0 (`民國0年1月1日`, `民國00年00月00日`), a month outside 1–12 or a day that does not exist in its month. `1970-01-01` and every other 1970 date are real dates;
- a bare two- or three-digit year without a leading zero, such as a ROC year without 民國 (`62/6/12`, `69/05/20`, `105/05/20`), is never guessed and is `UNPARSEABLE`;
- the wall clock is never read: a date after today reads as written, and the analysis date bounds it in identity adjudication ([real dates](identity-adjudication.md#real-dates)).

A `PartialDate` cannot be built with a year outside 1–9999, a month outside 1–12, a day that does not exist or a day without a month. `PartialDate.IsRealDate(asOf)` is the one validity check of a date: no placeholder, a year in 1800–9998, and, given the analysis date, its earliest day not after it. A publication date must also not be before `PartialDate.EarliestPublication` (1990), on a page and in a news file alike (`IsRealPublicationDate`); otherwise the news item has no publication date.

Several eligible Date of Death values that agree give one date; differing real dates give none, with `AMBIGUOUS:Date of Death`, a suspect death date ([hard conflict gate](identity-adjudication.md#hard-conflict-gate)), also when one of them is after the analysis date. Only a placeholder beside a real date is no second date.

Multi-valued and time-varying fields (several birth years, past offices, old and new addresses) keep every value with its time point and source.

## Ages in source text

What is read as an age, the closed forms, and what an unread expression gives have their home in [identity rules: age stated in a source](../domain/identity-rules.md#age-stated-in-a-source); this section says how the reading is built (`Core/PublicTextReading/Ages/`).

- Wording apart from the rules: every word, mark and character set of the reading is one constant of `StatedAgeWording`, the language part (another country's wording replaces that type); `StatedAgeForms` composes the closed forms' patterns and the age-marker pattern from it, `ChineseNumerals.Parse` reads a number and `StatedAgeValue` keeps 1 to 120. Reading folds no punctuation, so every mark stands with its fullwidth twin (link marks － ～ ／ ＆ ，, the decimal point ．, the plus ＋); the English closed forms end at a comma or closing bracket of either width (`EnglishEnds`), a semicolon or a full stop; 。 and ； end the sentence itself.
- A sentence at a time (`CjkText.Sentences` of the folded text, `StatedAges`): a sentence with no age marker is skipped; `SentenceAges` tries each searched name form's two closed forms (after the name; before it where `SentenceAges.StartsClause` finds a clause start, the English word before N-year-old looked at over its last 16 letters at most) and returns what it read with the count of numbers no age was read from. The first 100 name forms are searched (`SentenceAges.MaxNames`). The full forms' pass over the same sentence reuses what the first pass read of a name; a closed form counts only where its name is a mention (`NumberChains.IsMention`), its age uncertain where `WholeMentions` finds the side away from the age not whole (only the text's edge, white space, `WholeMentions.Boundaries` or, beside Chinese characters, the role words and safe preceders and followers bound a name, quotation marks included, `WholeMentions.QuotationMarks`, an apostrophe-like mark never; `StatedAgeWording.QuotePairs` lets every closed form read around the name, and `NewsIdentifiers` reads its values beyond an opening mark before the name and a closing one after it, and beyond a straight mark (" ＂ ' ＇), which has no direction, on either side) or `SentenceAges.Possessed` a 的 not followed by the sentence's end or one of `StatedAgeWording.ClosesAfterPossessive`, and a number is read once: the forms are compared once each whatever their case (`AgeSearch.Of`), and only the mention set is read (`SearchedNameForms.Mentions`, which `NewsIdentifiers`, `ImplausibleAgeAtDatedDocument` and the digest's people ask too, the full-form passes over all the Profile's names; an occurrence that is no mention silences nothing, and a reader keeps a value only where a mention has exactly the span its form matched; `SearchedNameForms.IsFullForm` takes a form without CJK characters only with two words of two different letters or more).
- Numbers and chains (`NumberChains`), once per sentence with an age marker: `NumberChains.Classify` turns the sentence into numbers and what stands between each two, each with one kind (`NumberKind`: Number, Year, Duration, Link, Other); every exception of the [linking rule](../domain/identity-rules.md#age-stated-in-a-source) lives there and nowhere else, each as narrow as it can be: a four-digit group 1900–2100 touching no other digit is a Year by itself (a dotted run holding one is split into its groups, the dots Other), a number before a month, week or day unit after white space or one of `Hyphens` (`DurationUnit`) a Duration, a single `Weekdays` numeral directly after one of `WeekWords` or `FirstNumeral` directly after `PartWord` no number (`IsOrdinal`), unless that word lies in a mention or an age unit follows (`AgeUnitAfter`), a number inside a mention of any searched form no number (a Latin form touching a Latin letter on its Latin side, or a single word written entirely in lower case, is no mention, an occurrence that is no mention silences nothing, and of overlapping mentions the longer is one, two as long both: `SearchedNameForms.Mentions`; a Chinese character beside it leaves it one; the closed forms count the name their regex matched, the `name` group of `StatedAgeForms`, only where it is one of these mentions (`NumberChains.IsMention`), so 60歲的John Smith gives a full-form age), a gap of link material alone (`LinkMaterial`) a Link, whatever mentions it holds, any other gap Other. The chain rule reads the kinds only: Numbers joined by Links. A closed form's number in a chain of two or more, or inside a longer number, is not read (`NumberChains.IsLinked`), so its marker stays unread. A digit run touching another script's digit is a number that is no age.
- Unread (`UnreadAges`), only in a sentence that names a searched form: each marker no closed form read leaves the item not read completely (`NewsStated.ReadsCompletely`). CJK: the expression's own numbers are those the walk from the unit leftwards passes, over digits, Chinese numerals, white space, range and choice marks, 、 . ．, 足周週 and the vague words, at most 16 characters, never into a mention (李四60歲 is 60) nor past a Year (`NumberChains.IsYearAt`), and never ending inside a number, which it then takes whole (`NumberChains.StartOf`), crossing another 歲 or 岁 only where a range or choice mark follows it (30歲至40歲, not 44歲、25歲). English: every Number on the marker's side starting within 24 characters and short of a mention (after age or aged; before the other markers; `NumberChains.Within`); a Year or a Duration there gives none, and a Duration nearest the marker, years aside, gives no age at all (aged 3 months, faced 5 counts). Each gives every age of its numbers' chains, each chain once a sentence, when the expression, measured from its chain's nearest number, is within reach of a mention (a gap under 12 characters; 24 for English). A widened span is cut at 120.
- Cost: bounded by the name forms searched, the reaches above and the sentence's length (`StatedAgesWallClockTests`).
- The stated age is preserved unchanged; names keep their source spelling.

Comparison rules are in [identity adjudication](identity-adjudication.md#age-stated-in-a-source).

## Country roles

Which country roles are kept apart, where nationality comes from and when a country a rule rests on is read strictly have their home in [identity rules: countries](../domain/identity-rules.md#countries); this section says how countries are read. The roles:

```text
citizenship
residence
allegationCountry
documentIssuingCountry
addressCountry
```

A value that does not map unambiguously to a country or code is `AMBIGUOUS`.

`SourceValues.CountryValues` reads a raw cell, as the text readers get it. It identifies ISO 3166-1 alpha-2 codes in upper case only (after width folding: `ＴＷ` is TW, but `jp`, `in`, `id`, `it`, `is`, `at`, `my` and `mr` are words, not countries), alpha-3 codes, ISO English short names, and controlled English and Chinese names (including 台灣, 臺灣, 中華民國, ROC, Republic of China and Chinese Taipei); codes of three letters and names ignore case, width and extra whitespace. Brackets must hold a known ISO code (in any case: `[na] Namibia`); a bracketed code followed by a different country's name (`[TW] Japan`) is ambiguous. A country a deciding rule rests on is read strictly (`strict: true`): an identifier's issuing country (發照地 on both sides, and a raw country on a document supplied as JSON, `SourceValues.IdentifierCountry`), the subject's nationality (國籍 1, 國籍 2, a related party's 國籍: the tax field's jurisdiction, the name and birth match's country) and the Profile's Citizenship. Read strictly, a bracketed code followed by text that names no country (`[TW] Japanese registry`) is ambiguous too; otherwise the code is trusted, as it still is for address countries, residence and allegation countries, which no direct rule concludes on. In a raw cell bare `NA` is a placeholder, not Namibia, and bare `NO` is ambiguous, not Norway; their names or explicit bracketed codes disambiguate them. The whole cell is looked up first (`Korea, Republic of`); then it is split on `;`, `/`, `、` and `，`, and a piece is split on `,` only when every resulting part is a country or a placeholder and one is a country (`Taiwan, Japan`; `Taiwan, N/A` is Taiwan); a multi-valued cell gives one value for each named country, and an issuing country needs one. Unresolved values such as `Korea` or `[XX]` produce `AMBIGUOUS:<field>` and do not enter comparison.

The readers store the resolved ISO alpha-2 code, or nothing; an issuing country read as ambiguous is marked `issuingCountryAmbiguous` (kept through JSON), and then a `TW_` document type does not imply Taiwan. On a typed record (a document's issuing country, a nationality, a citizenship, as a reader stores it, as built directly, or after a JSON round trip) an exact upper-case ISO alpha-2 code is that country: `NO` is Norway, `NA` Namibia (`SourceValues.TypedCountries`); any other value is read as a raw cell.

## Documents

When a document is comparable, which types identify one person and what a number that is not real means have their home in [identity rules: documents](../domain/identity-rules.md#documents); this section says how documents are read. The key:

```text
documentType + issuingCountry/authority + documentNumber
```

Reference numbers and other non-document labels go to `OTHER_IDENTIFIER` with their original label; on the Profile side they come from the `其他識別碼` table (layout assumed: 編號, 類型, 號碼). Profile documents come from a `身分證明` table (layout assumed: 編號, 類型, 號碼, 國家); no sample carries either table yet ([open questions](../plan/open-questions.md#identity-policy)).

For comparison, a number is one token of at least four ASCII letters or digits after width conversion and removal of separators, with an optional check character, a letter or a digit, in brackets (`A123456(A)`, `A123456(0)`). Not document numbers: a date written with separators (`1980-05-20`, `1980/05/20`, `1980.05.20`, `1980-05`, `069/05/20`; eight bare digits such as `19850615` are a number), a label (anything followed by `:` or `：`; the word `ID`, `NO`, `NO.`, `PASSPORT`, `DOC`, `DOCUMENT`, `NUMBER`, `DOB`, `證號` or `號碼` followed by white space: `ID A123456789`; `PASSPORT`, `DOC`, `DOCUMENT`, `NUMBER` or `DOB` followed by `-` or `.`: `PASSPORT-P00123456`; `NO.` followed by a digit: `NO.1234567`; `AB 1234567`, `HK 123456`, `NO-1234567` and `ID-1234567` are numbers), two numbers, a letter with a diacritic, a single repeated character, masking marks, a run of three or more of the same `X` or `O` in either case or width (`XXX`, `ooo`; a mixed run such as `AXOX12345` is a number), and a placeholder written as a number: one digit repeated after an optional letter prefix (`P0000000`, `AB1111111`; a single digit is no repetition, so `ABCD1` is a number), or digits only forming one plain ascending or descending run over the whole number (`1234567`, `0123456`, `7654321`). Not caught as placeholders: a run after a letter (`P1234567`), a run that wraps (`8901234`), digits before a letter (`0000000A`), and any number with a valid Taiwan national ID check digit (`F222222222`, `J111111111`, `S222222222`, `V111111111` and `X111111111` pass it). `TW_NATIONAL_ID` also requires the Taiwan format and check digit, and `REGISTRATION_NUMBER` at least one digit (`UNREGISTERED`, `Pending` are status words, not numbers: no key, so they neither agree, conflict nor give a merge or search key). The reader records an invalid number with `UNPARSEABLE:證件號碼`; the number is missing for comparison even when its written form is retained. Compare trimmed, case-insensitive types and resolved issuing countries.

**Which document types the readers produce.** The customer and related-party files map 證件種類 身分證統一編號, 居留證 and 護照 to `TW_NATIONAL_ID`, `TW_RESIDENT_CERTIFICATE` and `PASSPORT`. For a related party whose 類型 reads affirmatively as a legal person (`ScreenedSubject.IsLegalPersonType`, [an affirmative legal person](identity-adjudication.md#direct-entity-identifier-match)), a registration label is `REGISTRATION_NUMBER`; the reader hands the 類型 and the label as read to Core, which answers the whole question (`ScreenedSubject.IsRegistrationNumber`): the uniform-number labels 統一編號, 營利事業統一編號, 公司統一編號 (and 稅號/統一編號, the customer's tax field), and the generic labels 公司登記, 商業登記, Registration Number, Company Registration, Company Registration Number, Company Identification Number, compared with width folded (NFKC), white space dropped and in any case (`DocumentNumbers.IsRegistrationLabel`, one list, also read for the type column of a Profile's `身分證明` table, whatever its record type). The label is kept as written on the document (`typeAsWritten`): only a uniform-number label lets a Taiwan number conclude. This vocabulary is the briefing session's, unconfirmed against the bank's and the list vendor's exports (no sample shows a legal person's 證件種類 or a Profile document table); extend it when they state their values ([open questions](../plan/open-questions.md#identity-policy)). Its issuing country is the one 發照地 names, read strictly ([country roles](#country-roles)), never presumed: a blank, placeholder, unrecognised or self-contradicting 發照地 (`[TW] Japanese registry`) leaves it without a country, so it compares with nothing (unlike the customer's tax field, whose jurisdiction the [entity decision](identity-adjudication.md#direct-entity-identifier-match) infers). For a natural person, a related party without 類型, or one whose 類型 neither vocabulary reads (Natural Person (sole proprietor), 工作室), the same label stays a type kept as written (a sole proprietor's business number never identifies a person), as does any other wording (Tax ID, 營業登記證 …). The customer's own 證件種類 is not read through this vocabulary.

**Which types identify one person** (`DocumentType.IsPersonUnique`, beside the type constants; `DocumentType.Of` reads a written type trimmed and upper-cased, none for a blank or a placeholder): `TW_NATIONAL_ID`, `PASSPORT` and `TW_RESIDENT_CERTIFICATE`, the three the readers produce for a person's own document (身分證統一編號, 護照, 居留證; the list's `National ID` / `Resident Certificate` of TW and `Passport`). Not: the entity types `REGISTRATION_NUMBER` and `IMO_NUMBER`, and any other type the readers keep as written (a household card, a membership number, a foreign `NATIONAL ID` kept as free text). For a person, the same number under such a type is `SAME_IDENTIFIER_NATURE_UNCONFIRMED`, as an other identifier ([what it is worth](../domain/identity-rules.md#documents)).

The width conversion here is the whole full-width ASCII block (`TextFolding.HalfWidthAscii`). Two other places compare numbers by a looser key that applies none of these checks (`DocumentNumbers.Key`: full-width digits folded, then the [name comparison key](#name-normalization): letters, digits and private-use characters kept upper-cased, spaces and punctuation dropped, a mask marker `?` or `*` kept as `?`, so a marker among the ten characters is not the number written): the equality of an other identifier (`OTHER_IDENTIFIER`, LOW support), and the customer's national ID found written inside any of the Profile's document numbers or other identifiers (`TaiwanNationalId.IsWrittenIn`: its key contained in the loose key), which cancels the national ID conflict.

A non-value on either side is marked `SUBJECT_MISSING` or `PROFILE_MISSING` on the comparison, with the input finding in the explanation. Two valid documents of different types or issuing countries are `NOT_COMPARABLE`.

## Taiwan address normalization

Parse when available:

```text
postalCode, city, district, village, neighborhood,
road, section, lane, alley, houseNumber, floor, unit
```

Handle `台/臺`, full-width digits, Chinese numerals before 段/巷/弄/號/樓/鄰 (turned into digits), duplicated address lines and postal codes embedded in the address.

An address line holding only a postal code is `AMBIGUOUS` (`POSTAL_CODE_ONLY`); identical address lines are kept once with a `DUPLICATED_ADDRESS_LINE` finding.

Administrative names from before the 2010 and 2014 county mergers are mapped to current ones (e.g. 台北縣新莊市 → 新北市新莊區, and the townships whose own name holds 市, 鄉 or 鎮: 桃園縣平鎮市 → 桃園市平鎮區, 臺南縣新市鄉 → 臺南市新市區, 臺南縣左鎮鄉 → 臺南市左鎮區) with the versioned table `tw-admin-2014-12-25`; the raw value is kept and a `HISTORICAL_ADMIN_DIVISION` finding is recorded.

An address's country comes from its own block's country field (永久地址(國家), 通訊位址(國家)), else from a Taiwan city or county in the text; otherwise it is unknown. A country-field/address-text inconsistency produces `FIELD_CONFLICT:<address role>`, preserving both source facts. It is a data-quality finding, never identity evidence.

## Quality findings

- missing field;
- malformed date, a placeholder date or a day that does not exist (`UNPARSEABLE:<field>`);
- date after the analysis date (`DATE_AFTER_ANALYSIS_DATE:<field>`, recorded in identity adjudication);
- Profile dates of death that differ (`AMBIGUOUS:Date of Death`);
- unknown code, or a country that maps to no country unambiguously (`AMBIGUOUS:<field>`);
- a related party's block that cannot be bound to the case table's reference: none (`RELATED_PARTY_NOT_FOUND`) or more than one (`AMBIGUOUS:參考號碼`) ([file layouts](#file-layouts));
- file not in UTF-8, read as CP950 (`ENCODING_FALLBACK:<file>`);
- unreadable candidate row or header (`UNPARSEABLE:candidate_row:<line>`, `UNPARSEABLE:candidate_header`);
- Profile table row too short to read (`UNPARSEABLE:<table>`);
- duplicated address line;
- country/address conflict;
- unsupported source-template version;
- ambiguous selected value;
- source Profile with multiple conflicting attributes;
- unsupported attachment;
- unreadable flag;
- unclear legacy-record boundary;
- historical administrative division;
- Profile notes cut at their cap (`FIELD_TRUNCATED:ProfileNotes`);
- Profile with several DOB values (`PROFILE_MULTIPLE_DOB`).

Quality findings must remain visible to adjudication and explanations.

## Source text preservation

Pre-filled source text, career history, multiple birth years, relationships and notes are preserved even when not mapped to a field. "No related-party information" is shown only after confirming the source has none, never because parsing failed. Explanations may summarise, but names, compared values and quotations keep the source characters.
