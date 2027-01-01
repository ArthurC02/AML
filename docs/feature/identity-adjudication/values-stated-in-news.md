# Values stated in news

Decided here: how an age, a birth date or a gender written next to the Profile person's name is compared with the customer, and when it can conclude.
Code: `StatedAgeCheck`, `NewsStatedCheck` and `TemporalConsistency` in `src/Aml.Core/IdentityAdjudication/PairEvidence/`; the reading is `NewsStated.Read` in `src/Aml.Core/PublicTextReading/`.
Rules: [stated values](../../domain/stated-values.md). They hold alike for attached news of a list Profile, a received page (`WEB:` key) and a court judgment (`JY:` key).

## What is read

- The values are read by fixed rules, never by the news models, which feed no decision.
- Every reader folds full-width digits and simplified characters first, in the text and in the names (`WrittenText`). Digits of another script are no digits, and a run of ASCII digits touching one (3٥) is no age.
- **Complete reads.** A bound stops a read: the first 100 names of a Profile for ages (`StatedAges.SearchesEveryName`), and the limits of `NewsIdentifiers` for the rest. `NewsStated.ReadsCompletely` is false when a bound stopped an item, or when an age marker beside the name was left unread. The value then blocks like any other but never concludes; one such item is enough.
- **Whole mentions.** `WholeMentions` judges whether a mention stands as a whole name on its open side. Format characters and variation selectors are skipped; the character beyond them decides.
- `SafePreceders` and `SafeFollowers` are short on purpose. Characters that are also surnames (和, 向, 但) or end a given name (為 in 王有為) are left out: an incomplete list costs a REVIEW, a wrong entry can cost a conclusion.
- A birth date told right after the name (张文华生于1956年8月) counts only for a given name of two characters, since 歐陽華生於… can speak of a 歐陽華生, and not after a name in a list (李小明、張文華生於…).
- A received page's person shows an age only when the text states exactly one distinct certain age for the name.
- The values have no row of their own in the comparison table: note and code sit on the 出生日期 and 性別 rows, which keep the status of the Profile's own field. A conflict is therefore named in the summary's 不一致 list (報導年齡, 新聞所載出生日期, 新聞所載性別).

## Age stated in a source

The rule: [age stated in a source](../../domain/stated-values.md#age-stated-in-a-source).

- STATED_AGE is `AGE_DIFFERENCE_AT_REPORT` (conflict) when any age read is far, else `AGE_COMPATIBLE_AT_REPORT` (neutral) when one is compatible, else `AGE_NOT_COMPARABLE`. The note lists every distinct reading. Whether it can conclude is `StatedAgeCheck.Concludes`.
- The comparison is on the births the age allows, not on the age, so it is a two-year age test except by a day at 29 February.
- `AGE_NOT_COMPARABLE` is given without a full customer birth date, without a full report date, and for an age as of the event (時年).
- **A page dated only by its update date has no report date.** An update can lie up to a year after publication, which makes the stated age look too young, toward a wrong conflict.

## Birth date and gender stated in a source

The rules and their tables: [birth date](../../domain/stated-values.md#birth-date-stated-in-a-source) and [gender](../../domain/stated-values.md#gender-stated-in-a-source).

| Stated | Code |
|---|---|
| birth date agrees | `NEWS_BIRTH_DATE_AGREES` |
| agrees with one of scattered dates | `NEWS_BIRTH_DATE_AMBIGUOUS` |
| none agrees, within two years | `STATED_BIRTH_DATE_WITHIN_TOLERANCE` |
| none agrees, further | `NEWS_BIRTH_DATE_DIFFERENCE` |
| customer without a birth date | no code; the date is shown |
| same or different gender | `NEWS_GENDER_AGREES`, `NEWS_GENDER_DIFFERENCE` |

- Within two years is neutral and not support, because agreement there would lift same-name strangers and no customer.
- "Within two years" means every stated date in attached news, but any one stated date on a page or a judgment (`ProfileKey.IsOfDocument`).
- **Text against the Profile's own field**: where the Profile's own field agrees with the customer and the text does not, the pair carries `ATTACHED_NEWS_DISAGREES_WITH_PROFILE`, and the summary says the attached news may be another person's.

### Documents the evidence rests on

`Evidence.Sources` names the documents that state the value the outcome rests on, by the ids of `NewsItem.SourceId`. The [one-document guard](match-weight.md#no_match-by-the-weight) reads it.

- A stated birth date: the items stating an agreeing date when it agrees, the items stating a date that does not agree when it differs, every item stating one when it is ambiguous or the customer has none.
- A stated age: the items with an age of the outcome that stands (far, compatible, or not comparable).
- A stated gender: every item stating it.
- The implausible age: the one item, or the notes.

## Two-year conflict on stated values

The rule: [two-year conflict on stated values](../../domain/stated-values.md#two-year-conflict-on-stated-values). `HardConflictGate.StatedConflict` gives `STATED_DOB_CONFLICT`. The evidence keeps its own difference codes.

- It is checked only for a Profile without a birth date of its own. That is the usual case for it: there the stated value is the only date, so it decides.
- A full name form decides (`SearchedNameForms.IsFullForm`); a value read by any other form still blocks.
- A pending impossible-role conflict beside it does not hold the pair, by the gate's order.

Accepted risks of closing the same person, not measured on real labelled text:

1. an age as of a past event, written without 時年 in a later report (a retrospective, a reprint, an updated article);
2. an age counted the traditional way (虛歲, up to two years over), which sits on the boundary;
3. a wrong or late report date;
4. a typo in a stated age or birth date;
5. MEDIUM support for the same person (an agreeing employer) does not stop the conclusion.

## Implausible age at a dated document

The rule: [implausible age](../../domain/stated-values.md#implausible-age-at-a-dated-document). `AGE_IMPLAUSIBLE_AT_DOCUMENT` is an advisory conflict of TEMPORAL_ROLE on [stage 3](identity-decision.md#stage-3) row 1. The age is `IdentityParameters.MinimumRoleAge`, the constant the impossible-age rule uses.

**From an attached item** (`ImplausibleAgeAtDatedDocument`, word lists in `ImplausibleAgeWords.cs`):

- The header date is the article's date line, a court release's 公告日 or a page's publication date; never a date in the body, a relative date, the vendor's review date or an update date.
- The role is a suspect or officer word standing directly before a whole mention of a full name form. Do not take it from an event the news digest attributes: its actor falls back to the last name earlier in the sentence, so 檢察官張文華今天起訴一名詐欺嫌犯 would read as the person indicted.
- A word inside another word does not qualify (原被告, 準被告, 代位被告), nor one after 非.
- Minor, guardian, civil, inheritance and misused-name contexts silence the whole item on purpose: a juvenile defendant or a minor heir may be the young customer.
- The hint's sentence also ends at a line end and at the half-width `!`, `?` and `;` (`TextCharacters.SentenceOrLineEnds`), unlike the stated-age reading's (`CjkText.Sentences`). The two are not unified.
- Over 1,000 mentions of the names in one item, the item is silent.

**From the English notes** (`TemporalConsistency.ImplausibleAgeInNotes`, word lists in `NotesEventWords.cs`), read only when no attached item grounds the hint. An event dated to the year suffices: the oldest possible age over every day it can stand for is taken. Notes over 100 date mentions or over `ProfileNotes.MaxCharacters` give no hint.

**Known limit:** with an IDENTITY_DOCUMENT conflict that conflict's code comes first: note and explanation line still appear, but `AGE_IMPLAUSIBLE_AT_DOCUMENT` is not among the pair's reason codes. Row 1 is LOW priority (HIGH with a raised Sanction condition), so the hint can move a pair down.

It stays advisory because its error rate is not measured on real Cases. Ways it can be wrong:

1. a vendor Profile merges namesakes, one of them the customer;
2. a compatible stated age in another item does not cancel it;
3. a wrong header date (a load date, a reprint);
4. a customer birth date entered wrongly at the bank;
5. a minor used as a nominal officer, or whose name was used, when the item says nothing of it;
6. a sentence form the word lists do not know;
7. from the notes, an unlisted co-accused lends its date to the person ("Chen and Lin were charged in 2005");
8. from the notes, a wrong year, or a hearing's or an appeal's year in a sentence with an act word, is read as the event.
