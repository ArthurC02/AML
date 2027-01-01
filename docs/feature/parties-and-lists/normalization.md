# Normalization

How a raw field value becomes a comparable name, date, age, country, identification or address, and which finding says that it did not. The code: `Core/SharedKernel/Normalization` and `Core/SharedKernel/Dates/PartialDate.cs`.
What an agreement or a missing value is worth is in the [identity rules](../../domain/identity-rules.md) and [comparison rules](../../domain/comparison-rules.md); character folding is [text cleaning](text-cleaning.md); which file a value comes from, [input files](input-files.md).

## Name normalization

`NameComparison` builds the comparison key and compares; `Romanization` reads spellings.

- The key is built per Unicode code point after NFKC: diacritics and case folded, spaces and punctuation removed, letters, digits and private-use (造字) characters kept.
- **A kana voicing mark is no diacritic**: ゴウダ and コウダ are different names, and ゴ written as コ + U+3099 is ゴ. The combining iota subscript (U+0345) is left out of every key, because its upper case is a letter.
- **An unknown character makes a name never EXACT, not even against itself.** Unknown are `?`, `*`, U+FFFD, the masks ○ 〇 ◯ ● ×, and O, o, X, x (alone or in a run) beside a CJK character with no Latin letter on the other side: 張O華, 陳XX, 林OO. Elsewhere they are letters: O'Connor, 王大明Oscar. A masked name is no romanisation variant either, and no full form for a stated age.
  - 〇 is a mask in a name only, never in a numeral or date. In the list search it is an ordinary character the key drops, so 臺北一〇一 is found.
  - The BM25 and n-gram keys and the document-number keys read none of them as masks.
- **`NameComparison.IsName` is the one validity check of a name field.** A value is no name when the whole value is a placeholder, is digits only, or has the form of an identification number (A123456789). Numbered romanisation (Ou1Yang2) and a placeholder word beside another part (Na Wen-Hua) are names. A non-name is missing, dropped with a finding, so a pair of them is never EXACT. A label before a name, and two names in one cell, are kept as written.
- **A de-identified name is one name however the mask is written** (`CjkText.MaskedForm`: 王ＯＯ and 王OO are 王○○), only where the name holds ideographs and masks and nothing else.
- **Variant folding** uses the one-to-one entries of the OpenCC table `hans-hant.txt` plus a controlled list, which wins (`CharacterVariants`). One-to-many entries are left out. Distinct surnames (涂/塗, 云/雲, 余/餘, 后/後) are never folded, nor pairs that are names or words of their own: 哲/喆, 梁/樑, 凌/淩, 岡/崗, 著/着, 妝/粧.
- **A complete Chinese form** (`NativeNameForms.IsCompleteNativeName`), for the native-script name conflict, holds Han characters only and is neither masked nor anonymised. A form with kana, hangul, Latin letters or a private-use character beside the ideographs is not complete, and its presence silences that check. `possibly-same-characters.txt` only silences the check; name equality does not use it.
- **Romanization** uses the Taiwan consular table (`romanization.txt`: Hanyu Pinyin, Wade-Giles passport form, Tongyong) plus four passport spellings; every syllable must share a Pinyin reading, recorded as `ROMANIZATION_VARIANT`. A word is split longest syllable first, so XIAN is one syllable and never XI'AN. A word of over 48 letters is not read as a romanized Chinese name.
- Each data file carries its source and licence in its header lines.

## Missing values

- `SourceValues.IsPlaceholder` holds the "no data" texts, matched on the whole value only: 「未提供（居住國臺灣）」 is a value, and so are 無錫市, 無業 and 無國籍. The sentinels `0`, `00000000`, `1900-01-01`, `0001-01-01` and `9999-12-31` are placeholders.
- The causes are kept apart, for the subject's identity fields (names, gender, birth date, nationality, identification number):

| Cause | Finding |
|---|---|
| field absent in the source | `FIELD_ABSENT:<field>` |
| present but blank | `FIELD_BLANK:<field>` |
| a dash | `PLACEHOLDER_DASH:<field>` |
| placeholder text | `PLACEHOLDER_TEXT:<field>` |
| there and not readable | `UNPARSEABLE:<field>` |

- The validity check of each kind: a name `NameComparison.IsName`, a date `PartialDate.IsRealDate`, an age `StatedAgeForms.Plausible`, an organisation `SourceValues.HasValue`, a gender `SourceValues.Gender` (any other non-placeholder is `UNPARSEABLE:性別`).
- In a Profile's name row a placeholder part is no part of the name (`1 Yu-lan N/A` reads Yu-lan), except NA, Null and None, which beside another part are name words (`1 Wen-Hua Na` reads Na Wen-Hua).
- A Profile role whose organisation is a placeholder is a role without its organisation: it still counts for the role-date check and names no employer.
- A fact missing from the extracted list does not mean the source lacks it. A check made outside the system that found nothing is a verification, not a missing value.

## Date precision

`PartialDate` keeps the precision written (YEAR, MONTH, DAY): `1991` is never `1991-01-01`. `Parse` reads one date, `ParseAll` every date in a cell; `PartialDateTests` holds the accepted forms. The rules behind them:

- **A year is never guessed.** A two- or three-digit year without 民國 (`62/6/12`, `105/05/20`) is `UNPARSEABLE`, as is a numeric date that does not begin with its year (`03/02/1955`). One exception: a three-digit year with a leading zero in three parts with `/` (`069/05/20`) is a 民國 year.
- 民國 needs its 年, a month its 月, a day its 日: `民國69` and `1980年5月20` are `UNPARSEABLE`.
- `00` as month or day lowers the precision only in the numeric form with `-` or `/` and three parts (`1990-07-00` is MONTH); in any other form it is `UNPARSEABLE`.
- A time after the date is dropped. Any other remainder (`(est.)`, `?`) or a label before the date makes the cell `UNPARSEABLE`.
- Placeholder dates are no dates: 1900-01-01 and 1899-12-30 or -31 at any precision they are written in, `0001-01-01`, `9999-12-31`, and a year outside 1800 to 9998. `1970-01-01` is a real date.
- Two different dates in one cell are two values: two birth dates of a Profile (`PROFILE_MULTIPLE_DOB`) or two dates of death. For a single-valued field the cell is `UNPARSEABLE`. The same date twice is one date.
- Several dates of death that agree give one; differing real ones give none, with `AMBIGUOUS:Date of Death`, a suspect death date, also when one is after the analysis date.
- The parser never reads the clock. A date after today reads as written, and `IsRealDate(asOf)` bounds it by the analysis date.
- A publication date before 1990 (`EarliestPublication`) is none, on a page and in a news file alike.
- Multi-valued and time-varying fields keep every value with its time point and source.

## Ages in source text

What is read as an age is a rule of [stated values](../../domain/stated-values.md); the reading is `Core/PublicTextReading/Ages/`. Its shape, to keep when changing it:

- `StatedAgeWording` holds every word, mark and character set: the language part, which another country replaces. Reading folds no punctuation, so each mark stands there with its full-width twin.
- `NumberChains.Classify` gives each number of a sentence and each gap between two exactly one kind, once. Every exception of the linking rule lives there and nowhere else, as narrow as it can be. An age in a chain of two or more linked numbers, or inside a longer number, is not read as certain.
- `UnreadAges`: an age marker that no closed form read leaves the item not read completely, only in a sentence that names a searched form.
- An occurrence of a name that is no mention (`SearchedNameForms.Mentions`) silences nothing and gives no value; every reader asks that one set.
- The cost is bounded by the name forms searched (100) and the reach of the walks; `StatedAgesWallClockTests` holds it.
- A name with cased letters goes to the case-insensitive search even when an ordinal search misses it, since it may match under case equivalences.

## Country roles

Citizenship, residence, allegation country, document-issuing country and address country are kept apart and never stand in for one another. `Countries` reads a raw cell; `CountryCode` holds an ISO 3166-1 alpha-2 code and nothing else.

- **An alpha-2 code counts in upper case only**: `jp`, `in`, `is` and `my` are words. Alpha-3 codes and names ignore case, width and spaces.
- **Bare `NA` is a placeholder, not Namibia; bare `NO` is ambiguous, not Norway.** Their names or bracketed codes tell them apart.
- A bracketed code followed by another country's name (`[TW] Japan`) is ambiguous.
- **A country a deciding rule rests on is read strictly**: an identifier's issuing country, the subject's nationality and the Profile's Citizenship. Then a bracketed code followed by text that names no country (`[TW] Japanese registry`) is ambiguous too. Address, residence and allegation countries are not read strictly.
- An unresolved value is `AMBIGUOUS:<field>` and enters no comparison. A cell may name several countries; an issuing country needs exactly one.
- An issuing country read as ambiguous is marked `issuingCountryAmbiguous`, and then a `TW_` type does not imply Taiwan.
- On a typed record an exact upper-case code is that country: there `NO` is Norway and `NA` Namibia (`Countries.TypedCountries`).
- 韓國 and Korea are left out of the known names on purpose: they do not say which Korea. There is no fuzzy country match, since a wrong country is worse than none.

## Identifications

The key is type + issuing country + number; two valid identifications of different types or countries are `NOT_COMPARABLE`. `PartyIdentification` answers whether two compare.

- **`IdentificationNumbers.ComparableKey` decides whether a text is a number**: one token of at least four ASCII letters or digits, separators removed, with an optional bracketed check character. A date, a label (`ID A123456789`), two numbers, a mask or a placeholder number (one digit repeated, or one plain run over the whole number such as `1234567`) is none. An invalid number is kept as written, recorded as `UNPARSEABLE:證件號碼`, and missing for comparison.
  - Not caught as placeholders: a run after a letter (`P1234567`), a wrapped run (`8901234`), and any number with a valid national ID check digit (`F222222222`).
  - A number that happens to be written like a date with an English month (`MAR-1980`) is lost.
- A national ID and a resident certificate also need their Taiwan format and check digit, a registration number at least one digit (`Pending` is a status word).
- **The label decides the type** (`IdentificationLabels`): national ID and resident certificate only where the issuing country is Taiwan. In the customer and related-party files a blank country passes for that; a Profile's `身分證明` table must say Taiwan.
  - A related party's registration label counts only when its 類型 reads affirmatively as a legal person (`ScreenedSubject.IsRegistrationNumber`); otherwise it stays a type as written, since a sole proprietor's business number never identifies a person. The customer's own 證件種類 is not read as a registration label.
  - The registration label is kept as written (`typeAsWritten`): only a uniform-number label lets a Taiwan number conclude.
  - A registration number's issuing country is never presumed: a blank or self-contradicting 發照地 leaves it without one, so it compares with nothing.
  - This vocabulary is not confirmed against the bank's and the vendor's exports. Neither are the layouts of the `身分證明` (編號, 類型, 號碼, 國家) and `其他識別碼` (編號, 類型, 號碼) tables; no sample carries them.
- **Three types identify one person** (`IdentificationType.IsPersonUnique`): national ID, passport, resident certificate. The same number under any other type is `SAME_IDENTIFIER_NATURE_UNCONFIRMED` for a person.
- Reference numbers and other labels go to `OTHER_IDENTIFIER` with their label.
- **Two places compare by a looser key** (`NameComparison.NameKey`), which applies none of the number checks: the equality of an other identifier (LOW support), and the customer's national ID found inside any of the Profile's numbers (`TaiwanNationalId.IsWrittenIn`), which cancels the national-ID conflict. Do not use it to conclude.

## Taiwan address normalization

`TaiwanAddresses.Normalize` and `.Key`:

- The compared key holds city, district, road, section, lane, alley, number and floor; postal code, 村, 里 and 鄰 are read over and dropped. An address without a road and a number has no key.
- 台 and 臺 are one in the key, full-width digits are folded, and Chinese numerals before 段, 巷, 弄, 號, 樓 and 鄰 become digits.
- The five counties merged in 2010 and 2014 (臺北縣, 臺中縣, 臺南縣, 高雄縣, 桃園縣; `MergedCounties`) are read as the present cities, 台北縣新莊市 as 新北市新莊區. 平鎮, 新市 and 左鎮 are listed because their own names hold 市, 鄉 or 鎮. The raw value is kept and `HISTORICAL_ADMIN_DIVISION` recorded.
- A line holding only a postal code is `POSTAL_CODE_ONLY`; an identical line is kept once, with `DUPLICATED_ADDRESS_LINE`.
- The country comes from the address block's own country field, else from a Taiwan city or county in the text, else it is unknown. A field that contradicts the text is `FIELD_CONFLICT:<address role>`: a data-quality finding, never identity evidence.

## Quality findings

- A finding is a `DATA_QUALITY` code of the code catalog, written `<code>:<field, table or file>` or the code alone. `Finding` owns that form and asks a field together with its numbered ones (國籍 covers 國籍 1 and 國籍 2), so never compare the text.
- `UNPARSEABLE` is a value that is there and cannot be read, `AMBIGUOUS` one that names no single thing, `UNSUPPORTED_ATTACHMENT` a file not read, `MALFORMED` a file refused. `FIELD_CONFLICT` also marks a date of death before the birth date.
- Findings stay visible to the decision and the explanation. "No related-party information" is shown only when the source has none, never because parsing failed.
