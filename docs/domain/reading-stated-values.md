# Reading stated values

Decided here: which age, birth date and gender in a text belong to a named person, and which of them are certain enough to conclude.
The code starts at `StatedAges` (`src/Aml.Core/PublicTextReading/Ages/`), `NewsIdentifiers` (`Identifiers/`) and `WholeMentions`, `SearchedNameForms` (`NamedPersons/`); the words and symbols of every form are in `StatedAgeWording`. The tables of cases are the tests in `tests/Aml.Tests/Unit/PublicTextReading`.
What a read value is worth: [stated values](stated-values.md).

Fixed rules read the values, not a model. They err one way: **an uncertain value holds a MATCH back and never concludes**, so when in doubt a value is uncertain. The closed lists are short on purpose; what they lack costs a REVIEW. Widening one can create a wrong NO_MATCH.

## Mentions

- Every reader of a stated value (ages, identifiers, the child role, the digest's people) asks one mention set over all the Profile's names, in any letter case. An occurrence that is no mention silences nothing and bounds nothing.
- A Latin name form touching a Latin letter on its Latin side is no mention (An in than); beside a Chinese character it is one (被告John Smith年約60歲). A single word written wholly in lower case is none (in, he, so), since names are capitalised.
- Of overlapping mentions only the longest is kept, and two equally long both. A value belongs only to the mention with exactly the span of the form that read it: a value read by the alias Chang inside a longer name is never a full-form value.
- One stated number is one age, however many forms or letter cases of the name it stands beside; two numbers of equal value stay two.
- A place in a text, in either script, is a searched name exactly when the [name comparison](comparison-rules.md#names) calls the two the same name and the text does not also hold the searched name itself in other characters: 张文华 is 張文華, 後文華 is not 后文華, and 鍾大明 beside 鐘大明 is somebody else (user ruling).
- Limits: a capitalised word that equals an alias is a mention (45 TO 60 beside a Profile named To), and a single-word name the text writes in lower case is missed.

## Full name forms

Only a value read next to a full name form can conclude; one read next to any other form is evidence and may block.

- A full form is a Chinese-character form of three characters or more that names somebody, or a form without Chinese characters of at least two words parted by white space that each hold two different letters or more.
- One word (Smith, Wen-hua), an initial or a letter mask (J. Smith, Chen X, John XXX) and a two-character Chinese form are aliases. Anonymised forms (a surname with 姓 and a noun, or a short mark) and masked forms are never full: they fit anyone of that surname.
- Not guarded: a title before a surname (Mr. Smith) counts as a full form, and a two-word form inside a longer name parted by white space is read as the form (Michael Smith in John Michael Smith), as a three-character name inside a four-character one is.

## Whole mentions

A full-form value concludes only when its mention stands whole. Wholeness is a list of what may bound a name; when unsure, a side is not whole.

- These bound a name: the text's edge, white space, a comma, full stop, semicolon, colon, exclamation or question mark, a bracket, their Chinese forms and 、, a quotation mark (`QuotationMarks`), and beside Chinese characters the role words, the safe preceders and the safe followers.
- Anything else touching the name leaves that side not whole: an apostrophe-like mark, whatever stands beyond it (O'Connor for Connor; 'John Smith' in single quotation marks is read but never concludes), a hyphen, a name separator, a combining mark, any other symbol.
- A quotation mark never joins inside a name, so 「張文華」 reads as the bare name. What stands beyond the mark is not looked at.
- **An age** needs the side away from the age whole (60歲的Chang Wen-hua, 被告Chang Wen-hua（45歲）).
- **An age before the name** also needs no possessive after it: 45-year-old John Smith's brother and 45歲的張文華的兒子 are uncertain. After 的 the age stays certain only where the sentence ends or a closing mark (`ClosesAfterPossessive`) follows; a straight " or ＂ is not one, as it may open an owned noun. Accepted cost: 45歲的張文華的帳戶遭凍結 is uncertain.
- **A birth date** beside a form without Chinese characters, deliberately stricter, needs a whole word: no letter of any script, digit, hyphen, apostrophe-like mark or combining mark beside it. 被告「John Smith」（1980年1月1日生） concludes, 被告John Smith（1980年1月1日生） does not.

## Certain and uncertain

- Only an age explicitly stated for a named person counts, read beside the name in the same sentence. The age belongs to the person the sentence refers to, never by default to the Profile's person; a list of names and ages (分別) pairs nobody with an age.
- An age needs its unit and lies from 1 to 120. A number without its unit, a range or a statistic is no stated age.
- An age is certain when a closed form reads it beside a mention whole on its open side and its number is in no chain. Every other age read is uncertain, an approximation or a threshold of one number included.

### Closed forms of an age

- **After a Chinese name**: an optional opening bracket or comma; an optional gender item; an optional 今年 or 現年; the number (Arabic or Chinese numerals) and its unit (歲 or 岁; 足歲, 周歲 and 週歲 mean 歲); then a bracket, a clause mark, or the end of the sentence or line. 張文華（45歲）, 張文華（男，44歲）, 張文華 男 45歲(住臺北市).
  - The gender item is 男 or 女 with a comma or 、 after it, or without one where white space or an opener stands before it. 張文華男45歲 is no closed form: 歐陽勝男今年45歲 would read another person's age.
  - 的 after the unit is no end, whatever follows: 張文華，30歲的李四 is another's age. Not guarded: 的 after the bracket that follows the age (張文華，30歲（無業）的共犯).
- **Before a Chinese name**: the number and its unit starting a clause, an optional 的, then the name (45歲的張文華). A clause starts, white space skipped, only at the sentence's start, clause punctuation, an opening bracket, or a role word or safe preceder of a whole name that joins no numbers. So a number after any other symbol, a numeral, a unit, a range or choice word, 、 or a decimal point is no closed form (30歲及40歲的, 2.5歲的, ＞30歲的, 約45歲的).
- **English**: Name, aged N or Name, N years old, then a comma, semicolon, full stop, closing bracket or the end (a decimal point is no end); Name (aged N); N-year-old Name, where N starts a clause as above and the word before it is no range or approximation word (`RangeOrApproximation`).

### Ages the closed forms leave unread

- An age marker (歲, 岁, age, aged, year-old, years old, y/o, months, weeks or days old, a decade such as 40s) that no closed form read, in a sentence naming the Profile person, keeps the item from being read completely: no stated value then concludes.
- Within reach of a mention, measured from the nearest number of its chain, each number of the expression is an uncertain age of its own. Numbers never join, since a join could make a far age compatible while a separate number can only block: 30至40歲 is 30 and 40, so a customer strictly inside a written range differs from both ends and ends at REVIEW.
- A number that does not parse or is no age (五六十歲, 150歲) drops only itself. A decimal's fraction is dropped (2.5歲 is 2).
- 多, 餘, 余, 幾 and 數 directly after the number, or a plus between it and the unit, reach nine further, never past 120: 40多歲 is 40 to 49. Nothing before a number widens it (最多38歲 is 38, 數十歲 is 10). In his 40s is 40 to 49.
- An event age (時年 before a number, 時 after its unit) drops only its own number. An age in months, weeks or days gives none.

### Which numbers belong together

One rule for every form, side, script and marker (`NumberChains`):

- **A number** is a run of digits with a decimal fraction if one follows, or a run of Chinese numerals; when in doubt it is a number. A single numeral is none only as a weekday (上週三, 星期五) or as 一 directly after 之 (主嫌之一); never when that word lies inside a name mention, and never when an age unit follows. The numerals inside a mention of the Profile's name are no numbers (張正一，45歲 is 45, certain).
- **Two neighbouring numbers are linked** when nothing stands between them but link material, in any amount: white space, commas, 、, dashes, tildes, slashes, ampersands, to, or, and, through, thru, 至到和或及與跟. Linking is transitive and forms a chain. A plus is no link.
- **Every number of a chain of two or more is uncertain**, whichever marker, script or side reads it, and the item is not read completely. A number that is no age gives nothing but still links (aged 45, 150 and 60 is 45 and 60).
- **Only two things link nothing.** A four-digit year from 1900 to 2100, the four digits alone: it gives no age and ends a chain, while the other parts of a date are numbers. And a duration, a number directly followed by white space or one unspaced hyphen and a month, week or day unit: it gives no age and makes no neighbour uncertain (aged 60, to 6 months in prison is 60, certain).
- An unread English marker reads the numbers on its side within its reach and the whole of their chains, years and durations aside. When the number nearest it, years aside, is a duration, it states an age in months, weeks or days and gives none; so a duration between the marker and an age in years hides that age.
- **Accepted cost**: any other number joined to an age by link material alone makes it uncertain: a count (aged 45, to 10 years in prison), a date part (5/20，45歲), a clock time, a sub-article (第339條之4，45歲), an amount's digits, a numeral clause (排名第十，四十五歲). A word between keeps the age certain (判刑10年，45歲的張文華).
- **Limit**: a neighbour across any other word, a bracket or a sentence end is not linked, so a closed form reads the nearer age alone as certain. Where no closed form reads it, an unread English marker reads both, uncertain (aged 45 or so, 60). An age pushed out of reach of the mention by a year or other numbers is not read.
