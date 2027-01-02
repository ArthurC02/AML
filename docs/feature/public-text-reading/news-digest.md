# News digest

Decided here: which people the rules read in a news text, what is read about each, and how the digest is summarised, cut into passages and stored.
Code: `Core/PublicTextReading/Digest/NewsDigest.cs` (`NewsDigests.ReadDigest`), with `NamedPersons/` and `Identifiers/`.
Beside it: what a digest is, and that it decides nothing, is [the news digest](../../domain/case-and-explanation.md#the-news-digest); its events are [news events](news-events.md), its model part [news model reading](news-model-reading.md).

## Two parts

- An alert's explanation holds one digest for each news item, in item order (`newsDigests`).
- **What is read** (`NewsDigestReading`): people, events, the news models' readout and the article facts, from the text, the Profile's names, the publication date and the analysis date. With `Platform:Url` it comes from the platform in the same [`readText`](../platform/contract.md) line as the stage.
- **What the Case adds** (`NewsDigestReading.Cite`): the citation `S#`, the summary, which also uses the item's title and publisher, and the passages. Always made on the bank host.
- The limits on names, mentions, people, events and text length are constants beside their use (`NewsDigests`, `Mention`, `EventTriggers`, `EventSlots`). The reading is linear in the text: a pattern that holds an open run (dates, amounts, penalties, quoted speech) must stay non-backtracking.

## Who is a person

These mentions are read (`NewsNames`, `NameCandidates`, `AnonymisedForms`):

- the Profile's own names of two or more characters;
- a name right after a role word (被告王大明, 前立委林大同), or after one of the titles that court papers write with white space (`HeadingTitles`: 法　官　王大明);
- a name of a common surname that opens a clause before 遭, 被, 獲, 涉嫌, 坦承 and the like, or stands where a decision names its person (裁定陳小華以十萬元交保);
- a dotted name (約翰·史密斯), a name marked 化名, a lettered party (少年A, 證人甲) and an anonymised form (王姓男子, 王男, 王嫌, 王某, with an ordinal written after it: 王某甲, 王某1).

Then:

- A name that runs on into the next word (被告王明涉嫌) is cut a character earlier. A word that only starts like a name (許多, 林務), or an organisation's word inside or right after it (王品集團, 林口分局), is none; asset words opening a clause (金融帳戶) are kept out by a list.
- Every other occurrence of a found name is a mention, except a two-character name running into a longer one (王明 in 王明華). Two characters end a name only at a mark, before a character or a title that follows names, or before the words of a step (王明羈押, 王明執行逮捕, `EndsBefore`).
- An anonymised form is the person named in full with that surname only when the news names exactly one; with two or more it stays a person of its own.
- Forms of one surname that tell people apart (王男 and 王女, 王某甲 and 王某乙, 王某1 and 王某2) are different people. Then a form is the person named in full, or searched for, only when that name carries the same mark; the others stay apart, for the surname alone does not say which of them the name means. A mark is the gender (男 and 翁, 女 and 婦) or the ordinal after 某; 王嫌 and a plain 王某 carry none and tell nobody apart. A form with an ordinal is never a name without it, even alone.
- `match` is `PROFILE_NAME` for a Profile name and for an anonymised form linked to one, `PROFILE_SURNAME` for an unlinked anonymised form with the person's surname, which is left to the reviewer, else `OTHER_PERSON`.

## Role and party

- The role is the word written just before the name, and `party` follows from it (`NewsRoles`). Without such a word the party is null.
- Only the five titles of `HeadingTitles` are read across white space. Any other word stands right against the name, 律師 above all, which across a space belongs to the name before it (李四律師　張三).
- 告訴代理人 and 訴訟代理人 are no role words: no measured judgment writes one before a name.
- 前 before an official's title (前法官) keeps the role and gives no `OFFICIAL`; before a suspect's, a victim's or a witness's word it changes nothing. 日前檢察官張三 reads the same way and costs that mention its `OFFICIAL` only.
- A page person's `WITNESS` concludes nothing on [their condition](../../domain/list-conditions.md#a-received-pages-person).

## Identifiers

What the news writes about a person right next to one of their forms (`NewsIdentifiers`), shown for everybody so that the reviewer can set it against the customer.

- Only the Profile person's birth date and gender are compared with the customer's ([values stated in news](../identity-adjudication/values-stated-in-news.md)). The stated age has its own reading there; nationality, residence, occupation and employer are only shown.
- Each keeps the text as read. An ID number stands in `number`, masked, and an item holding one is read only as one, so the number never reaches `text`.
- An age is shown as written and never compared. An approximate age or a threshold (約40歲, 未滿18歲) is not read, nor the second end of a range, nor a number of more than three digits run into 歲.

**Where they are read:**

- in a bracket right after the name, every item to its end or the sentence's;
- after a comma or a space right after the name, the items that are identifiers by themselves, up to the first that is not, is an occupation or employer, or opens a bracket: a bare job word after a comma may open the next clause;
- in a judgment's party lines, right after the name's own line, while each opens with an ID number or with 住, 居, 設籍 or 戶籍. A bare place on its own line is a heading;
- in the words right before the name, peeled off one by one (臺中市45歲男子王大明);
- right after the name an age, an occupation word or the place of a home (王大明位於臺中市…之住處), and later in the clause an occupation after 從事, 擔任, 任職 and the like. Conduct (從事虛擬貨幣買賣), roles in the offence (車手) and a relative's job (之妻擔任教師) are no occupations;
- in an anonymised form, its gender (王男, 甲女).

A name inside a reporter's byline gives none: the job there is the reporter's. Beside an ethnic group (汉族) a two-digit year without 民國 is not read, since 80年 is 1980 on the mainland.

### A birth date

It can conclude an identity, so it is read only in a closed form where it is the name's own (`BirthDateAfterName`):

- In a bracket every item before it is a gender, age, ID number, residence, bare occupation or nationality; anything else may name another person (張文华（受害人李小明，1956年8月生）).
- Outside a bracket no other name stands before the name, joined to it or as a clause of its own. A bracket belongs to the name it follows, in a list too.
- What follows the date is the end of the sentence or bracket, or after a comma a whole item of the same life (an identifier, an origin, schooling, an office, joining a party or work, 下稱…). Everything else leaves it blank, so a doubt (左右, 或) needs no list there.
- No 或 or 還是 on either side, no date of the same name left open anywhere in the text, and the sentence does not come back to the date, an age, an identity or the data after it.
- 生于56年8月 is not read, since a mainland text means 1956 by it.
- Known limit: after a closing bracket the sentence may go on with anything, so there the doubts are a list (`Doubt`), and one worded otherwise is not seen.
- Known limit: a doubt told in a later sentence, or without naming the date, the identity or the data, is not seen.

## Known limits of people and identifiers

They are kept on the side of reading less.

- A rarer surname, or a name not beside a role word, clause opening, dot or 化名, is not found. A dotted name's first part is cut at the first transliteration character of a seed set.
- A name ending in a character that usually follows a name (林志和, 陳建一) is cut a character short.
- A place before a title is read as the person's (高雄市長 gives 高雄).
- An employer is read only inside a bracket or after 任職 and the like, not before the name.
- A name that begins a longer one (王明 in 王明華) is given identifiers at the longer one's places too.
- Published judgments are de-identified, so ID numbers and birth dates are untested on real judgment text.

## Trap: the order of word lists

- In a word list matched at the end of the text before a keyword or a name the first word that fits is taken, so a longer word stands before one it ends with or begins with: `NewsRoles.Roles` (共同被告 before 被告), `ImplausibleAgeWords.Qualifying` (實際負責人 before 負責人), `SentenceWords.PassiveWords` (遭到 before 遭).

## Summary

- `NewsSummaryWords` holds every phrase: the report, the people with their roles, a line per person with their events, the events that name nobody (本句未指明對象), and the unresolved ones each with its quote (對象待核，請看原文).
- A person's line has an event once per type, certainty, state and release word, in date order only when every one is dated, else as reported.
- A request reads 聲請…（僅聲請，非裁定）: the outcome is an event of its own where the report tells one.
- **Custody.** A detention or arrest reads by its [state](news-events.md#the-state-of-custody): 羈押（報導載明准許，非執行）, 羈押（報導載明已執行）, 未羈押（報導載明駁回或不准）, and 羈押（是否已執行，請核對原文） where the sentence states none. An earlier step stays beside a later one. A requested, denied or uncertain one keeps its own words. The report's answers carry the same words; its list of shared events, which joins several reports, keeps the prompt for a stated one.
- **A release** reads 交保或釋放, with the report's word where its whole sentence has only one and that is no bail: 交保或釋放（報導用語：限制出境） (`ReleaseWord`). Two words may be of two persons, and a quote cut short may hide one, so none is named there.
- **A sentence overturned.** A conviction reads 判決有罪（三年；報導載明其後改判無罪）, and its fine likewise, where the article tells an acquittal of the same person in words of a reversal (改判, 逆轉 or 撤銷 of the ruling below, `OverturnedSentence`). It says so only where nothing is open: the convictions of the person told before it, and those told after it as of the ruling below (一審, 原審 …), are all one sentence by their details; none is final, passed after a remand or followed by another indictment before the acquittal; the acquittal names no offence, or every one of theirs; and no sentence speaks of a part, another case or an earlier record (`Part`). Else both are told without a word between them. Neither event is removed or changed in the digest: it is the wording of the summary and of the report (P12, P13, P16), made when they are written, and no decision reads it. An appeal, a request, another person, another case or a part of the charges overturns nothing. An acquittal or a decision not to prosecute (`IsCleared`) whose person is open is told among the events to be checked, also beside the person's own sentence, in P12 and P13. Known limits: a reversal in a sentence of its own that names nobody is one of those; so is one after the 200th character of its sentence.
- **A refusal beside an arrest or detention.** Where a person has one told without its execution and the same one refused, a line of its own gives both with their sentences, to be checked first (`RefusalToCheck`); the pairs are decided once, from the whole text, and stored as `refusalsToCheck`, which the report's gist (P12) tells too. It says neither which came first nor which holds. None where the two carry different dates (each keeps its own in the person's line), where the article tells an execution that may be the same one (its date is the same, or one has none), nor where a sentence, or the text between the two, speaks of another case (`EventWords.OtherCaseWords`). A refusal whose person the rules left open is shown too, marked 對象待核, where its clause names the person and a mark or one of a fixed list of words follows the name there (`RefusalToCheck.AfterName`); it stays `UNRESOLVED`. Known limit: so is one whose clause names others too, or a longer name that goes on with a listed character (王大 in 王大為), which the sentence beside it shows; one whose name is followed by any other word stays among the events to be checked. Known limit: another case told without such words is not seen.
- Unresolved events of one sentence share its quote only where its words stand exactly once in the text (`UnresolvedQuote`); an empty, cut or repeated quote is shown for each event. A final 「…」 counts as a cut even when the original sentence ends so. Sharing a quote says nothing of a shared person.

## Passages for the reviewer

- `unresolvedPassages` (`ReviewPassage`) shows the unresolved events in context, stored with the revision, each from its own article alone. Empty means the article has none; absent, that it was not read.
- Every unresolved event is in exactly one passage, also those past the quotes the summary shows. A passage shows 30 characters on either side of its quotes, which span at most 420 (`ReviewPassage.MaxSpan`); quotes at most 90 apart share one, so that no two passages stand within 30 characters unless they would be too long; one without a single place in the text stands alone after them.
- A passage links its quotes to `events` by place from 0, and to the article as written by UTF-16 units, end exclusive.
- Sharing a passage says nothing of a shared person or state.
