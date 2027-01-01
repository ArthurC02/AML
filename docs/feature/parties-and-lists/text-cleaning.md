# Text cleaning

How characters are folded before a text is compared, searched or given to a model, and how traditional and simplified characters are read alike. The code: `Core/SharedKernel/TextCleaning` (`TextCharacters`, `TextFolding`, `TextSpacing`) and `Core/PublicTextReading/Sentences` (`WrittenText`, `SearchedText`).
Name keys, addresses, 民國 years, numerals and placeholders are [normalization](normalization.md); they call this module for their character steps.

## One home

- Character classes are in `TextCharacters`, width and Unicode forms in `TextFolding`, white space in `TextSpacing`. Call them; the build fails where production code outside them does this itself (`AML0011`, [build checks](../../development/build-checks.md)).
- Cleaning runs on hot paths: `ForReading`, `Nfkc` and `HalfWidthDigits` return the same string when there is nothing to change. Measure the cost of a cleaning call before adding one there.
- A lone surrogate or a noncharacter never fails an operation; it is kept as written. `string.Normalize` throws on some of them, so never call it directly.
- A pattern whose digits `int.Parse` reads writes `[0-9]`, never `\d`: `\d` matches every script's digits, and `int.Parse` refuses those with an exception.

## Named character sets

Readers use different sets for one notion (sentence ends, line ends, masks, ideographs, digits, name dots), each a member of `TextCharacters` named for its use. The differences are deliberate: each reader was measured or reviewed on its own set, so never swap or unify one without a measurement behind it. When a new reader needs a set, choose by the member's name and its callers, not by the characters that look nearest.

## What is stored and what is folded

- **Export fields** (customer, related party, case table, Profile) are stored as written; each comparison folds its own.
- **Profile notes** are stored compacted ([Profile notes](input-files.md#profile-notes)).
- **A fetched page** is stored with collapsed line spaces only, no width or Unicode folding: `DocumentRecord.Text`, its hash and its snapshot hold that text.
- **Attached news** is kept as written beside its reading fold (`NewsItem.ForReading`), which the rules read.
- **The reading fold** (`TextFolding.ForReading`) turns full-width letters and digits and compatibility ideographs into their plain forms and leaves full-width punctuation. It keeps the text's length, so an offset into the folded text is the same offset into the stored one.
- It is applied at the boundary (the news reader, `DocumentReadings.Read`, `DocumentCandidates.News`), so every reader, digest and quote of one item sees the same characters at the same places. A reader folds again for a direct caller, a test or a measuring tool.
- **A cleaning that changes the length moves the offsets**, so each reader does it on its own copy and never hands that copy on.
- Rules, the news models and the stage classifier read traditional characters (`WrittenText`). The language-model reader, the page assessor, the second look and the embedding receive text and names as written in the reading fold.
- **Shown text** (a quote, a digest value, a page person's forms) keeps the source's characters, except that full-width letters and digits and compatibility ideographs appear folded. A model's quote is compared with the text through the reading fold on both sides and kept as the model wrote it.

## Simplified and mixed texts

A public text may be in traditional or simplified characters or both (user ruling). The rules' words are written once, in traditional characters, and there is no language switch.

- **`WrittenText` holds a text twice**, character for character at the same places: `Written` (its reading fold) and `Read` (each simplified character replaced by its traditional one). Rules look in `Read`; whatever they show is cut from `Written` at the place it was read. `Read` is never stored or shown.
- **The table** is `hans-hant.txt` with the differences of `hans-hant-reading.txt`, which only this reading uses: the Taiwanese form where OpenCC gives another, and one traditional form for a simplified character that has several, the one the rules' words need (发 to 發, 复 to 複, 后 to 後). Name comparison and identity do not use those differences.
- **Names follow the name comparison, not this table** (`SearchedText`; call it before a reader searches a name). 王志杰 is found for 王志傑; 後文華 is never 后文華, though both read as 後文華.
- **Two writings in one text.** Where the text holds the searched name itself, a place that only reads alike is somebody else: with 鐘大明 in the text, 鍾大明 is no mention of 鐘大明. Where it holds only the other writing, that is the mention. Each searched name counts for itself, so a Profile that lists both is found at both.
- **Without a searched name**, names that read the same are one person (張文華, 张文华) and others are two (王志傑, 王志杰). An anonymised form belongs to the full name whose surname reads the same.
- **Left as written**, because traditional texts use them as words, surnames or given names: 台, 里, 周, 余, 于, 云, 杰, 只, 干 and others (absent from the reading table on purpose; do not add them).

Known limits:

- Not read in simplified characters: 上周 for 上週, 并科罚金, 受雇于 before an employer, 总干事, 老板, 合伙人 and 美发师 as occupations, 云林 as a place, a two-character name followed by 于, a court release without a 主文 heading that opens with 台湾.
- Of the mainland legal terms that are other words, the frequent ones are read (获刑, 刑事拘留, 取保候审, the penalties, the courts, procuratorates and police); 监视居住, 留置 (which also answers an offence of office that is no crime) and 审查、提起公诉 are not.
- A name character above U+FFFF is found only as it is written.
- In a traditional text a few characters of the table are also words of their own (后, 征, 庄, 炮, 几): the news models and the stage classifier are given 皇后 as 皇後, and 槍炮 reads as 槍砲.
