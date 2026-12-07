# Candidate Retrieval and Identity Adjudication

> Module: Candidate and Identity Adjudication.

## Separate concerns

- Retrieval score: ranking for which Profiles to inspect.
- Identity evidence: facts supporting or opposing same-person identity.
- Identity decision: policy result.

BM25 and displayed similarity values are not identity probabilities ([decisions: identity and identification](../decisions.md#identity-and-identification)).

## Retrieval modes

| Mode | Candidates come from | Use |
|---|---|---|
| CONTROLLED_SET | the bank's case table | input of `POST /api/cases`; the PoC default |
| DIRECT_REFERENCE | a known Profile ID | a named Profile |
| INDEX_SEARCH | a name query over the list database; for a Case, the subject's document and names (`searchList`) | large source sets; the system finding a Case's candidates itself, beside the bank's table |
| PREVIOUS_LINK | the Profiles used by the Case's latest input | re-analysis after a source update |
| SOURCE_PAGE | the persons of a received page the Case names (`pageIds`) | scenario 2; a person whose written name is EXACT against the subject's by the name comparison below is a candidate, every other person is recorded as not one ([external sources](external-sources.md#matched-against-the-customer)) |

A page person's Profile holds its names only, and the page's text is its attached news, the publication date the page states its report date ([external sources](external-sources.md#common-path); none when it states none or its sources disagree, or when only its update date stands in, never the fetch date): the age, birth dates and gender written next to the name are stated values (`StatedAgeCheck`, `NewsStatedCheck`), and when every comparable one is more than two years from the customer's DOB the pair is NO_MATCH (`STATED_DOB_CONFLICT`), a page's birth date within two years neutral ([two-year conflict on stated values](#two-year-conflict-on-stated-values)); an age on a page without a publication date is `AGE_NOT_COMPARABLE` and concludes nothing.

They are served by `GET /api/profiles/search` (INDEX_SEARCH), `GET /api/profiles/{profileId}` (DIRECT_REFERENCE) and `GET /api/cases/{caseId}/candidates?source=table|previous|search` (CONTROLLED_SET, PREVIOUS_LINK, and a Case's own list search) ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities)). INDEX_SEARCH (steps 3 and 5 of the [operating architecture](system-overview.md#operating-architecture)) runs `Core/Retrieval/ProfileIndex` over the structured Profiles of the list database:

- `EXACT_ALIAS` tier: the query and an alias share a key under which the [name comparison](#name-comparison) finds them EXACT (`NameComparison.ExactKeys`: controlled variants folded, diacritics stripped, in source order or with the surname moved to either end, the same keys on both sides). These Profiles are listed first, ordered by alias text, and never cut by Top N. A name holding a mask or unknown character (○, ?, *, 張O華 …) has no such key, on either side, as the comparison never rates it EXACT. The one exception is 〇, also the numeral zero: the tier reads it as a character the key drops (臺北一〇一 keeps its key), so no candidate is lost by it, while the comparison still never rates the pair EXACT. Masks are read on the characters as written, so an accented letter beside an ideograph (陳Ô) is a letter, as the comparison reads it.
- `READING` tier: a Profile outside the exact tier with an alias sharing a whole-name Hanyu Pinyin reading key (`Romanization.ReadingKeys`) with the query: a Chinese name by its characters' readings, a romanized name by its syllables in each word order, polyphones expanded to at most 64 keys per word order (every word order kept; three syllables of four readings each fit whole; a name with more combinations keeps the first 64 of each order and may miss a match); a name with an unread character, an unsegmentable word or a mask has none. The whole name reads the same, across scripts (Chinese characters and their romanizations) and across romanization systems, which a shared word or n-gram does not show; so these Profiles come next, one row a Profile (its smallest matching alias), ordered by alias text, score 1, never cut by Top N. It is a retrieval tier only, never an exact match.
- The other Profiles are ranked by two routes, each on its own scale, and fused by reciprocal rank (k 60):
  - `BM25` over words (k1 1.2, b 0.3); Chinese aliases count characters and Latin aliases count words, so each script has its own average alias length.
  - `NGRAM`: Dice coefficient over character n-grams of the key padded with boundary marks (CJK bigrams, plus single characters for names of up to three characters; Latin trigrams), counted per code point. Floor by query script: 0.3 for Chinese, 0.46 (Jaccard 0.3) for Latin.
- Several forms of one name (`Search(names, top)`): the two tiers are the union over the forms, a Profile once and exact before reading; the fused rest is ranked per form and merged by each Profile's best fused score. A form with an empty key is ignored.
- `DOCUMENT` route (`ByDocument`): every Profile holding a document with the given document's comparable key, type, issuing country and number exactly as the [direct document match](#direct-document-match) compares them (`DocumentKeys.ComparableDocumentKey`, the key `SHARED_DOCUMENT_KEY` merges on), so a `TW_NATIONAL_ID` without an issuing country is Taiwan's. Ordered by Profile key, named by the Profile's first name, score 1. A document that gives no comparable number finds nothing.
- Ties break on alias text, then Profile key, so the order is deterministic. A name whose key is empty (punctuation or 「-」 only), or a value that is no name (a placeholder such as N/A, digits only, a document number; `NameComparison.IsName`), is neither indexed nor searched, and a query with none returns nothing. A Profile key given twice keeps its last Profile, with that Profile's aliases and documents only.
- The index is built once and never changed, so searches share it without locks. It keeps postings by alias key, word, n-gram, reading key and document key. The fused routes score only the aliases that share at least one of the query's words or n-grams, since both score the others 0, so a search never scans the whole list. A very common term (a frequent surname) still reaches a large share of it.

A name query returns both tiers whole and fills the rest up to Top N with fused Profiles, counted after deduplication; when more Profiles matched than are returned, or the tiers alone exceed Top N, every result carries `truncated`. The constants are literature defaults pending tuning on Recall@K (the share of labelled name queries whose Profile is among the first K results). Candidate data is then fetched for the named or retrieved Profiles.

### The list search of a Case

A Case asking for it (`searchList`, [request](pipeline-api-and-batch.md#rest-resources)) has its candidates found in the list database as well as in the bank's table ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities)). Without it nothing is searched.

- **Which Profiles are candidates** (`ProfileIndex.Candidates`): those holding one of the subject's document keys (`DOCUMENT`: its document, and for a legal person its 統一編號 read as `REGISTRATION_NUMBER`, TW, as the entity decision reads it), then the exact alias tier, then the reading tier, over all of the subject's names; one row a Profile, the first route winning, each route ordered by matched name then Profile key, no Top N. Every Profile name the name comparison rates EXACT, or PARTIAL with `ROMANIZATION_VARIANT`, against one of the subject's names is a candidate (up to the reading-key cap above), and the name tiers agree with the comparison except for Han homophones: a reading-tier pair is a candidate when (a) the comparison rates it EXACT or `ROMANIZATION_VARIANT`, (b) it is across scripts, which the comparison does not compare, or (c) both names are Chinese characters with the same whole-name reading (章文華 for 張文華, a homophone written for the right character, kept for recall: a candidate costs at most a REVIEW). A romanized pair the comparison rejects (a single syllable such as LEE and LI, four words in another rotation) is no candidate. The fused BM25 and NGRAM results are not candidates: measured, they find 7 to 29 % of names with one character wrong ([measured recall](#measured-recall-of-the-index-search)) and would add up to ten pairs a Case that no rule can decide. A name written wrongly becomes a candidate only through its document. A natural person found through an entity document (a registration or IMO number) stays REVIEW: the direct document match does not compare entity documents for a person.
- **What the request may send.** With `searchList`, a `名單資料_<id>` or `新聞資訊_<id>` file the request sends must be for a row of the candidate table; one for any other Profile is refused (`INPUT_UNREADABLE`, problem `NOT_IN_CASE_TABLE`, naming the file), on `POST /api/cases` (multipart and JSON), a batch item and `POST …/analyses`. So the text of a Profile only the search found always comes from the list database. For every Case, searched or not, a `名單資料_<id>` file whose body declares another `Profile_ID` is refused (`PROFILE_ID_MISMATCH`). The stored input a later re-analysis reads is not a request and is not checked again.
- **Pinned at request time.** The search runs on the current list database when the request is read, after the subject: the input gains `名單搜尋.json` (each candidate's profileId, profileKey, matched name and route, and the list database version searched) and, for each evaluated candidate whose `名單資料_<id>` file the caller did not send, `名單資料_<id>.txt` with that version's stored text: a table row's file the bank sent wins, and a table row whose file was not sent is filled from the list database (lineage `LIST_DATABASE`). The version stamped, the index searched and every text pinned are of one list version: the version is read before and after the Profiles, and a capture in between reads them again; a list still changing after three reads (an import in progress) fails the request with 503 `LIST_CHANGING` and `Retry-After` rather than pin a mixed snapshot; the same request can be sent again unchanged. A caller's `.json` file is refused, as for a page snapshot. A re-analysis of the stored input, the one a Profile import queues included, screens the same candidates; a Profile that enters the list later is not added ([open question](../plan/open-questions.md#technology-governance)).
- **In the analysis** every candidate is a hit: one the table also holds is that table hit (its rows, RCA and flags); any other has no rows (`candidateRows` 0), is not RCA, has no list flags, and has no attached news (its files are refused, above), so its source conditions come from the Profile's own categories. Its identity is decided by the same rules as a table candidate's, the [direct document match](#direct-document-match) and the [direct name and birth match](#direct-name-and-birth-match) under the configured name-frequency numbers included. The same pair can therefore conclude differently than through the bank's table with news attached (a news item's stated age can block either direct match there); news is supplementary explanation, by the user's standing principle. A candidate without its Profile file is listed in `notEvaluatedProfiles` (the revision incomplete, its Case result NOT_EVALUATED), never dropped. The revision lists the candidates under `retrieved` (profile key, matched name, route, mode `INDEX_SEARCH`), so each hit shows why it is there.
- **Limit**: 100 candidates a Case (`ListSearch.MaxCandidates`, a judgement call pending real list volumes). The first 100 in the order above are evaluated; the rest are listed in `notEvaluatedProfiles` unless the table holds them.
- The search runs in process over the local list database; no customer or related-party field leaves ([personal data boundary](system-overview.md#personal-data-boundary)).


### Measured recall of the index search

Measured on two invented lists of 20,000 Profiles (heavy and light same-name crowding), 400 target persons,
`Search(name, 10)`; share of targets in the returned list:

| Query against the list | Found |
|---|---|
| Same name; other width, case, spacing, hyphenation; name order; simplified or traditional; an alias only; an extra English given name | 100 % |
| Chinese query, list holding only a romanised name (Wade-Giles, Hanyu, Tongyong); a romanised query, list holding only a Chinese name; one romanisation system against another | 100 % (reading tier) |
| Married-name prefix | 84 to 100 % |
| One Latin letter wrong, dropped or swapped | 59 to 83 % |
| One Chinese character wrong | 7 to 29 % |
| One given-name character or syllable missing | 2 to 24 % |

Every same-person pair of the synthetic set is found by any one of the customer's names (296 of 296). A search takes
about 1 ms; the longest returned list was 27 Profiles. The rows below 100 % are found only by the fused routes, which
rank and cut: a name written wrongly is found reliably only through the document route, when the list holds the
number.

**On a real published list** (`tools/Aml.MatchEval`, `opendata source=ofac`: the US OFAC SDN list of 2026-11-23, 7,573
individuals, 100 target Profiles, truth by construction, the download removed after the run). Share of same-person
customers whose Profile is found, by the routes that feed a Case today against `Search` Top 10 by name alone:

| Customer's name against the list | A Case's candidates | `Search` Top 10 |
|---|---|---|
| Same name; other width, case, spacing; an alias on the list | 100 % | 100 % |
| Latin name parts reversed | 31 % | 100 % |
| An alias the list does not hold | 28 % | 51 of 57 |
| Married-name prefix; one name part missing; one letter dropped, replaced or swapped | 16 % (those found by the passport) | 98 to 100 % |

No same person is concluded NO_MATCH and no constructed different person MATCH (same: 83 MATCH, 1,031 REVIEW, 0
NO_MATCH; different: 0 MATCH, 107 REVIEW, 93 NO_MATCH). Area under the ROC curve over these pairs: 0.988 ranked by the
proposed score, 0.752 by the three decision levels (0.970 among the pairs found). The customer side is derived from
the list's own entries, so this measures name forms and retrieval on real names, not a bank's customers. What it
shows: a customer whose name is written otherwise than the list writes it is mostly not a candidate today, while the
fused search would find it; on the synthetic sets the fused results up to Top 5, 10 and 20 add 1,153 to 6,353
different persons a set and no same person, because those sets hold no such name
([open question](../plan/open-questions.md#identity-policy)).

## Profile-level deduplication

All hits with the same `profileKey` (`DJ:` + `profileId`) become one CandidateProfile. Top K is counted by Profile, not alias rows.

Merging different Profiles that describe the same person (across Profile IDs or sources) happens when the list database is built, not per Case. A merge needs a shared direct identifier or a recorded source link; name similarity alone never merges. Merged Profiles keep their own IDs and sources so every value stays traceable. Implemented by `ProfileMerge`, served by `GET /api/profiles/merges`:

- `SHARED_DOCUMENT_KEY`: the same document type, issuing country and number, compared as the [direct document match](#direct-document-match) compares them (type in any case, the country as its code, a `TW_` type without a country is Taiwan's, an IMO number without a country). A number that comparison refuses (blank, a placeholder, shorter than four characters, one repeated character, a Taiwan ID failing its check digit …), or a document with an unknown type or country, gives no key; so a passport whose issuing jurisdiction is not a recognised country (an unmapped raw string) does not merge.
- `RECORDED_SOURCE_LINK`: a relationship the source labels as the same person (Same As, Duplicate, Duplicate Of, Alias Profile, 同一人).
- Groups are built by union-find (iterative, union by size). A merge that would put two Profiles with opposite genders (`GENDER_CONFLICT`) or with no agreeing DOB (`DOB_CONFLICT`) in one group, checked against every member of both groups, is refused and listed under `rejected` with the conflicting pair.
- Every accepted merge is kept as an edge with its own basis and document key, so each link in a group stays explainable.
- A group of more than ten Profiles carries `OVERSIZED_GROUP` for inspection; the group-size and document-length limits are judgement calls pending real list volumes.

The hit count of a Case is the number of distinct Profiles, including hits on related parties; it is never the number of candidate rows or news articles. A Profile listed in the source but missing from the candidate table still counts.

## Screened subject

Each pair compares one screened subject (the customer or one related party) with one Profile. Every comparison, nationality test and age calculation uses that subject's own data; a related-party hit never borrows the customer's DOB, name or occupation. When the hit is on a related party, the account holder's data is still kept as case context (shown to the reviewer, usable in verification records and disposition notes) but never becomes Evidence for the pair.

## Evidence groups

```text
NAME
DATE_OF_BIRTH
GENDER
NATIONALITY
DOCUMENT
ADDRESS
RELATIONSHIP
EMPLOYMENT
COMPANY_ASSOCIATION
STATED_AGE
STATED_BIRTH_DATE
STATED_GENDER
TEMPORAL_ROLE
OTHER_IDENTIFIER
ENTITY_IDENTIFIER
```

Jaro-Winkler, Levenshtein and exact comparison of the same name are correlated features inside one NAME group. Both measures compare at most the first 256 characters, far past any name: their cost is the product of the two lengths. Stated ages and the news legal stage look for the first 100 names of a Profile only, since each name is searched for in every sentence. Aliases, former names, maiden names and other transliterations are compared inside NAME, not as extra groups.

`OTHER_IDENTIFIER` holds reference numbers and other labelled identifiers that are not identity documents; they keep their source label and never become DOCUMENT evidence, however much they look like one, even when a reference number passes the national-ID checksum (GC-12).

Photos are not evidence: appearance is never used to support or oppose identity or to estimate age, nationality, gender or name. This is the bank's current specification, not an industry rule; adding photo comparison needs a business-rule change, source and quality conditions and human review ([decisions: identity and identification](../decisions.md#identity-and-identification)).

These groups describe natural persons. A customer or related party is a natural person when its 客戶類型 (類型 for a related party) is missing or blank, or is written in a closed vocabulary (`ScreenedSubject.IsNaturalPersonType`). After NFKC (full width to half width) and lower case, the value is split only at whitespace and `( ) （ ） [ ] 【 】 , ， 、 / ／ : ： . -`; it must hold a natural-person word and nothing else but the allowed words around it. This is the complete list:
- CJK natural-person words: 個人, 个人, 自然人. Allowed with them: 本國, 本国, 外國, 外国, 境內, 境内, 境外, 國內, 国内, 國外, 国外, 居民, 非居民 (one word; 非 alone is not allowed), 外籍, 本籍, 本行, 居住, 高資產, 一般, 戶, 户, 客戶, 客户, 帳戶, 账户 (本國個人, 境內个人, 外國自然人, 個人戶, 自然人客戶, 非居民個人, 外籍自然人, 本行個人戶).
- Latin natural-person words, whole words: person, individual. Allowed with them: natural, private, personal, retail, domestic, foreign, local, resident, customer, client, account, sole, kyc, a, an, the, and non only when resident follows it (Natural Person, NATURAL PERSON (INDIVIDUAL), Individual Customer, Foreign Individual, Non-resident Individual, Individual (non-resident), Natural Person (KYC)).

Any other value, a value with any other word, character, symbol or digit included (非自然人, 非個人, 法人（非屬自然人）, 個人工作室, 個體戶, Non-individual, Non Person, Sole Trader, Single Person Corporation, Person X, ¬Individual, ≠ 個人), makes it a legal person or group. No list of legal-person words can be complete, and a legal person read as a natural one is the costly error; an unrecognised natural person costs a REVIEW.

Organization, vessel and other Profiles use `ENTITY_IDENTIFIER` instead (registration number with a known, equal jurisdiction; IMO number for vessels, whatever the flag): agreement is `ENTITY_IDENTIFIER_AGREEMENT` (PROBABLE_MATCH, external REVIEW), a different number under the same key is `ENTITY_IDENTIFIER_CONFLICT` (REVIEW); otherwise, and always for a natural-person subject, `NON_PERSON_SUBJECT_REVIEW`.

The people a legal person names are its senior managers (the ninth comparison field of the bank's specification). Against an organization record they are compared with the people that record names, by EXACT name only: the bank and the list word the post differently (負責人, Director), so the relation label is not compared. A manager both sides name is RELATIONSHIP support with detail `SAME_NAMED_SENIOR_MANAGER`. It never outweighs the identifier: with a comparable identifier the identifier decides; without one the pair is `ENTITY_SENIOR_MANAGER_AGREEMENT`, REVIEW on row 5, so review priority NORMAL instead of LOW. A name alone can be a coincidence, which is why this is never PROBABLE_MATCH. The managers come from the related-party file of the customer's own Case ([extraction](extraction-and-normalization.md)); a manager who is screened is also a Case of their own, as a related party.

Entity rules are pending an entity Golden Case; until one is supplied they are checked on made-up companies only.

## Hit prerequisites and direct identifiers

NAME, NATIONALITY and GENDER are hit prerequisites: they are what made the pair a candidate. They are compared in full and shown, with direction `PREREQUISITE`, but never count as support towards MATCH or PROBABLE_MATCH. At least one other group must support.

Direct identifiers are a full date of birth (DAY precision) and a comparable document key. A direct identifier is usable only when the same one is present on both sides; otherwise the pair records `NO_BILATERAL_DIRECT_IDENTIFIER`. Present on both sides means comparable, not equal.

## Comparison rules

- Values from different periods are compared at the same time point. Different values from different or unknown periods are `UNCERTAIN` with direction NEUTRAL.
- Employment and address count as same-period support only when both sides have an explicit attribution and validity period. Without them, they stay `UNCERTAIN` with direction NEUTRAL and the limitation is recorded.
- Different residence, registration or incident locations are weak evidence and can never alone, or as the main reason, push towards NO_MATCH.
- An event location is not a residential address; a report date or account-opening date is not an employment or residence period.
- Two values from different records or sources are not independent unless their source relationship is known; otherwise the explanation states "source relationship unknown". Several reports of the same event are one piece of evidence.
- Precision is never lowered: a full DOB is not rewritten as a year, and a year match is never a full-date match.
- A coarser Profile DOB that a more precise one already covers (1970 next to 1970-05-01) is dropped before comparison.
- When the Profile lists several DOB values, the best agreeing value is used at its own precision; the other values are source ambiguity, not a conflict. A conflict needs every Profile value to be more than two years from the customer's ([birth-date tolerance](#birth-date-tolerance)).
- Agreeing with one of many or scattered Profile DOBs (three or more values, or a span over two years; placeholder cut-off pending calibration) is no rare coincidence: it is recorded as `PROFILE_MULTIPLE_DOB`, neutral and never support.

### Real dates

A date that is not a real date is missing, with a finding: it never agrees, conflicts, supports or blocks. `IdentityDecisionPolicy.Decide(subject, profile, news, asOf)` checks every date first (`RealDates.Keep`), with the one validity check `PartialDate.IsRealDate(asOf)` ([date precision](extraction-and-normalization.md#date-precision)); the case analysis passes its analysis date as `asOf`, and without it no date is after the analysis date. The dates checked are the customer's DOB, account opening and employment dates, the Profile's DOBs, date of death and role dates, and the news publication date (`IsRealPublicationDate`). Dates read from the Profile notes are checked the same way.

- A placeholder date, a year outside 1800–9998 or a publication date before 1990 is left out with `UNPARSEABLE:<field>` (`dateOfBirth`, `accountOpenedOn`, `employments`, `datesOfBirth`, `dateOfDeath`, `roles`, `publishedOn`), recorded on its own side's findings.
- A date after the analysis date (its first possible day later than `asOf`) is left out with `DATE_AFTER_ANALYSIS_DATE:<field>`, including a future end of a role or an employment.
- What attached news states next to the Profile person's name is checked too (`NewsStatedCheck`, `StatedAgeCheck`): a stated birth date that cannot be read is left out with `UNPARSEABLE:statedBirthDate`, one after the analysis date with `DATE_AFTER_ANALYSIS_DATE:statedBirthDate`, and a stated age that cannot be read or lies outside 1 to 120 with `UNPARSEABLE:statedAge`. Each item's text is read once, from the text and the Profile's names alone, into its stated reading (`NewsStated`: what is written and the ages read next to any name form and next to full forms, whether the read was complete, the role a child cannot hold); the rules compare that reading with the customer, judging there whether a stated birth date is a real date, and no identity rule reads the text itself.
- The pair's identity result and explanation carry these findings. A `DATE_AFTER_ANALYSIS_DATE` finding is not a [source-quality concern](#hard-conflict-gate).

### Birth-date tolerance

The customer's DOB against the Profile's own DOB field (list data), by `EvidenceBuilder.DateOfBirthEvidence`, with one policy value, `EvidenceBuilder.DobToleranceYears` = 2. It reads the user's decisions of 2026-11-27: 「生日兩年內都可以接受」 and 「兩年以內可以判定符合」, so a difference of more than two years concludes "different person" and one of two years or less is a birth-date agreement.

| Customer against the Profile's DOBs (best value first) | Evidence | Code | Decision |
|---|---|---|---|
| a value agrees at the precision both sides have | support at that level (HIGH day, MEDIUM month, LOW year) | none, or `BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE` | stage 3 by its level |
| none agrees, a value is two years or less away | support, PARTIAL, LOW: the weakest DOB agreement, as a birth year agreeing | `DOB_AGREES_WITHIN_TOLERANCE`; the note says how far apart (相差 N 天 for two full dates, else 出生年相差 N 年) | stage 3 like a birth year: row 4 with every prerequisite EXACT and nothing unsettled in DOCUMENT or EMPLOYMENT, else row 5; never row 3 (not HIGH) |
| none agrees or is within two years; both are full dates and a Profile value has the customer's month and day with the year exactly 11 apart, either way (the calendar pattern, below) | NEUTRAL, UNCERTAIN: no support, no conflict | `DOB_CALENDAR_YEAR_PATTERN`; the note names both dates, the years apart, the fit with a 民國紀年誤植 and asks for review | no hard conflict from the DOB; stage 3 as with no DOB support (alone, with name, gender and nationality EXACT: row 6, REVIEW) unless another rule decides |
| every value is more than two years away | CONFLICT | `FULL_DOB_CONFLICT` (full dates on both sides) or `DOB_CONFLICT` | [hard conflict](#hard-conflict-gate), validated: NO_MATCH |
| either side has no DOB | NEUTRAL, missing | none | no conflict, no support |

**The calendar pattern** (user's decision 2026-12-03). A Republic of China (民國) year written with two digits and read as a Western 19yy year puts the birth year exactly 11 years off with the same month and day (民國 70 = 1981, misread as 1970). On generated Cases this pattern accounted for every wrong NO_MATCH of that kind, and relaxing it gave up no right NO_MATCH ([the eighth experiment](../plan/funnel-experiments.md#the-eighth-experiment-evidence-rates-that-can-carry-a-cut)). So the user ruled that such a pair is no conflict and stays for review. The offsets are one list, `EvidenceBuilder.CalendarYearOffsets` = {11} (`TaiwanIdentity.MinguoYearOffset`): Taiwan's two-digit 民國 misreading only; other eras and per-country offsets come with another country profile. It applies only to full dates on both sides in the Profile's own DOB field; a year-only or year-month value 11 years off is still `DOB_CONFLICT`, a day or a year beyond the pattern (10 or 12 years) still `FULL_DOB_CONFLICT`, and dates stated in news keep their own rules. One Profile DOB fitting the pattern is enough, whatever the others; when several fit, the note names the earliest. A source that clamps 29 February to 28 February gives a date that does not fit the pattern (the day differs), and the pair remains `FULL_DOB_CONFLICT`. It is never birth-date support: no stage 3 row, no [direct name and birth match](#direct-name-and-birth-match), no score item, and the evidence score lists it as the note `SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN` ([scoring rule](scoring-rule.md#identity-score)). The code is always among the pair's reason codes, and its note leads the summary's agreements and differences. Gender, national ID, impossible age and death before birth still conclude. A far birth date stated in attached news does not: [`STATED_DOB_CONFLICT`](#two-year-conflict-on-stated-values) applies only to a Profile without a DOB of its own, so beside the pattern the news date is the row 1 difference, REVIEW with `NEWS_BIRTH_DATE_DIFFERENCE`. Scattered Profile DOBs give no contrast ([wouldChangeIf](#contrastive-explanation)) also when one fits the pattern. It blocks the [direct document match](#direct-document-match) as strong counter-evidence: with an agreeing document the pair is stage 3 row 2 (`UNIQUE_IDENTIFIER_AGREEMENT` with `DOB_CALENDAR_YEAR_PATTERN`), never MATCH.

The boundary, in calendar terms. Each value stands for the days it can mean: a full date one day, a year-month its month, a year its year. Two values are more than two years apart only when the later one's first possible day comes after the earlier one's last possible day plus two calendar years (`PartialDate.IsMoreThanYearsApart`); 29 February plus two years is 28 February. So:

- full dates: 1980-05-20 and 1982-05-20 are within (exactly two years), 1982-05-21 is a conflict; 2000-02-29 and 2002-02-28 are within, 2002-03-01 is a conflict;
- coarser values are compared at the coarser precision, and a difference that may be two years or less is never a conflict: years 1980 and 1982 are within, 1980 and 1983 a conflict; 1980-05 and 1982-05 within, 1982-06 a conflict; 1980-05-20 against the year 1982 within, against 1983 a conflict;
- 民國 dates are read as their AD year first (民國69年 = 1980); ROC year 0 is no year.

Where it applies, and where not:

- Only the Profile's own DOB field. A birth date or age stated in attached text keeps its own rules: a stated birth date still agrees only when equal at its precision, a stated age is compatible when the births it allows at the report date are within two years of the customer's DOB ([age stated in a source](#age-stated-in-a-source), [birth date and gender stated in a source](#birth-date-and-gender-stated-in-a-source)); only the rule's conflict side applies to them, when the Profile has no DOB of its own ([two-year conflict on stated values](#two-year-conflict-on-stated-values)). A Profile DOB within tolerance counts as the Profile's DOB agreeing there (the same fact told twice).
- Scattered Profile DOBs (three or more values, or over two years apart) stay source ambiguity: agreeing within tolerance with one of them is `PROFILE_MULTIPLE_DOB`, neutral; a conflict with all of them is downgraded to REVIEW (`SOURCE_QUALITY_DOWNGRADE`).
- Profile merges still refuse a merge only on no agreeing DOB (`DOB_CONFLICT` there keeps its merge meaning).

Its cost, stated plainly:

- a different person with the same name born within two years of the customer is read as a birth-date agreement: with name, gender and nationality EXACT that is PROBABLE_MATCH (row 4), as a shared birth year is; on the synthetic set 10 strangers' pairs carry it and 4 of them reach PROBABLE_MATCH ([measurement](../plan/poc-delivery-plan.md#synthetic-end-to-end-set));
- a Profile DOB entered more than two years wrong concludes NO_MATCH for the right person, without a reviewer. A one-day or a one-year recording error is within tolerance, so it is not a conflict, and neither is the calendar pattern above;
- a placeholder day on the list (1 January for a year-only value) is compared as a full date; only the placeholder dates listed in [date precision](extraction-and-normalization.md#date-precision) (such as 1900-01-01; 1970-01-01 is a real date) are left out ([real dates](#real-dates)).

## Comparison measures

Per evidence group (step 6 of the [operating architecture](system-overview.md#operating-architecture)):

| Group | Measure | Implementation |
|---|---|---|
| NAME | exact after normalization, with disclosed relaxations; romanization variants and Jaro-Winkler / Levenshtein as `PARTIAL` features inside the group | yes; see [name comparison](#name-comparison) |
| DATE_OF_BIRTH | precision-aware comparison, two-year tolerance and conflict check | yes; agreement within two years is `DOB_AGREES_WITHIN_TOLERANCE`, more than two years the hard conflict ([birth-date tolerance](#birth-date-tolerance)); scattered Profile DOBs give `PROFILE_MULTIPLE_DOB` ([comparison rules](#comparison-rules)) |
| DOCUMENT | type + issuing country/authority + number | yes: same key and number is `UNIQUE` support (row 2), same key with a different number is `DOCUMENT_IDENTITY_CONFLICT` (row 1), except as specified by the [national-ID rule](#hard-conflict-gate); a document of another type or country is UNCERTAIN `NOT_COMPARABLE`, which does not block row 4; no sample Profile carries a document yet |
| ADDRESS | structured Taiwan address fields; token Jaccard for unstructured text | yes: city to floor key (old names and full-width digits folded), else Jaccard over words and CJK bigrams; always UNCERTAIN (`SAME_ADDRESS_NO_PERIOD` or `SOFT_DIFFERENCE`), since neither source gives validity periods |
| EMPLOYMENT | occupation and employer company, same period only | yes: same organization with periods that overlap under every reading of the dates as written (each needs a start and an end) is `MEDIUM` support; an overlap that is only possible (dates to the year or month that touch, or an end missing) is UNCERTAIN `SAME_ORGANIZATION_POSSIBLE_PERIOD`; periods apart, or a start missing (a period that ends before it starts under every reading counts as a start missing), `SAME_ORGANIZATION_NO_COMMON_PERIOD`; a different employer is UNCERTAIN `DIFFERENT_ORGANIZATION`, never a conflict. An organisation that is a placeholder (`SourceValues.IsOrganization`) is no employer on either side: it neither agrees nor differs. A possible overlap is shown but does not support, score or block a conclusion. The bank export has an occupation category only, so subject employments are not yet extracted: an occupation category against Profile roles is `NOT_COMPARABLE` (subject employer missing), which does not block row 4 |
| STATED_BIRTH_DATE / STATED_GENDER | the birth date and gender attached news writes next to the Profile person's name, against the customer's | yes; see [birth date and gender stated in a source](#birth-date-and-gender-stated-in-a-source) |
| OTHER_IDENTIFIER | labelled number equality | yes: the same number on both sides is `LOW` support with `SAME_IDENTIFIER_NATURE_UNCONFIRMED`; a different number is UNCERTAIN, never a conflict |
| TEMPORAL_ROLE | age at every dated role start and the report date | yes: `TEMPORALLY_PLAUSIBLE` (neutral, never support) when every age reaches `MinimumRoleAge`; the hard-conflict code when the gate fires |
| RELATIONSHIP / COMPANY_ASSOCIATION | spouse, parents, related companies named on both sides | yes: same relation and an EXACT name is support (`MEDIUM` for relatives, `LOW` for companies); the employer goes to EMPLOYMENT. Subject-side relatives are not in the bank export yet |

Similarity values only grade `PARTIAL` within a group (placeholder thresholds, pending calibration: Jaro-Winkler 0.90 for names, set separately for Chinese-character and Latin keys, and Jaccard 0.5 for addresses label the detail SIMILAR or DISSIMILAR); they are never summed across groups or turned into a likelihood ([decisions: identity and identification](../decisions.md#identity-and-identification)). Thresholds are set from labelled cases, not by default.

### Name comparison

`NameComparison.CompareNames` compares every subject name with every Profile name (aliases included). A value that is not a name (`NameComparison.IsName`: a placeholder, digits only, a document number's form; [missing values](extraction-and-normalization.md#missing-values)) is left out first: with none left on a side the NAME is `SUBJECT_MISSING` or `PROFILE_MISSING`, never EXACT. Comparison keys apply NFKC, fold case, drop spaces and punctuation, and keep letters, digits and private-use (造字) characters per code point, so a supplementary-plane character is one character. A character the source could not render or chose to hide stays in the key as an unknown character: ?, ＊, U+FFFD, the masks ○ 〇 ◯ ● ×, and O, o, X or x (Ｏ ｏ Ｘ ｘ after NFKC), alone or in a run, standing next to a CJK character on one side with no Latin letter on the other (張○華, 張O華, 陳XX, 林OO, X文華; but not 王大明Oscar or 張文華Xu, [the full rule](extraction-and-normalization.md#name-normalization)). A key holding one is never EXACT, not even against the same masked form, so a masked name never meets the name prerequisite of a [direct document match](#direct-document-match).

A name is EXACT when a subject key equals a Profile key, trying the fewest relaxations first (each alone, then combined). Each relaxation used is disclosed as a finding in the NAME detail:

| Relaxation | Finding |
|---|---|
| none: same characters in source order | none |
| surname moved to the other end (given-first vs surname-first) | `NAME_ORDER_VARIANT` |
| diacritics folded (Nguyễn = Nguyen; a kana voicing mark is no diacritic: ゴウダ ≠ コウダ) | `DIACRITIC_VARIANT` |
| controlled variant characters folded (鍾/鐘/钟, 傑/杰, 啟/啓/启 … [the list](extraction-and-normalization.md#name-normalization), simplified → traditional); distinct surnames such as 涂/塗 or 余/餘 never fold | `VARIANT_CHARACTERS` |

Otherwise the name is `PARTIAL`:

- `ROMANIZATION_VARIANT` when both names are romanized and read the same: every word segments into syllables (Hanyu Pinyin, Wade-Giles, Tongyong or passport spellings), the syllable counts agree and every syllable shares a Pinyin reading, in source order or with the surname moved. A hyphenated given name marks Taiwanese passport style, so its syllables read only in those systems.
- `NOT_COMPARABLE_CROSS_SCRIPT` when no subject and Profile key share a script (for example Chinese characters against a romanization); no similarity is computed.
- Otherwise `NOT_IDENTICAL_AFTER_NORMALIZATION` with the best Jaro-Winkler and the lowest Levenshtein distance over key pairs sharing a script, labelled SIMILAR or DISSIMILAR against that script's threshold. Both measures count code points; the Winkler prefix bonus applies only when the Jaro value exceeds 0.7.

A PARTIAL name is never support, a conflict or a hit, whatever the similarity.

### Native-script name conflict

The customer's names (local name, romanised name, alias) and the Profile's names (primary, native-script forms, spelling variants) are each one list, and the name is EXACT when any form agrees with any form. So a customer whose romanised name equals the Profile's while the Chinese characters differ would read as an agreeing name with nothing against it. The same romanisation with other characters (張文華 against 章文華, both Chang Wen-Hua) is evidence of another person: homophone names are common, the bank's record always holds the local name and the vendor lists native forms for Chinese, Japanese and Korean persons. `NativeNames.Find` (called by `EvidenceBuilder`) records it as `NATIVE_NAME_CONFLICT` when all of these hold:

- the names agree by romanisation: NAME is EXACT, or PARTIAL with `ROMANIZATION_VARIANT`;
- both sides have a Han form: a name holding a Chinese character ([which forms count](extraction-and-normalization.md#name-normalization));
- every Han form on either side is complete: Han characters only (no kana, hangul or Latin in the same form), no masked form (`CjkText.IsMasked`), no unknown or private-use (造字) character, not an anonymised form (林姓男子, 歐陽男);
- no customer Han form, the alias included, may be the same as a Profile Han form: same length and, at every position, characters that may be the same (below), in either name order, spaces and middle dots ignored;
- no customer and Profile Han form are one character apart: the shorter is the longer with one character left out, compared the same way (張華 against 張文華, 歐文華 against 歐陽文華);
- at least one customer and one Profile Han form have the same length.

"May be the same character" (`NativeNames.MayBeSameCharacter`) is wider than name equality and serves only to silence: two characters fold equal under the name comparison's table, or they are joined, directly or through others, by `Data/possibly-same-characters.txt`, a list of 169 pairs this project curated by hand: Simplified ↔ Traditional mappings of one to many that the equality table drops on purpose (余/餘, 于/於, 云/雲, 里/裡/裏, 后/後, 谷/穀 …), Taiwan and Hong Kong variants (启/啟/啓, 为/為/爲, 裏/裡, 衞/衛, 着/著, 綫/線), old forms (眞/真, 敎/教, 髙/高, 邨/村) and Japanese shinjitai (沢/澤, 広/廣, 栄/榮, 斉/齊). The list is closed and known incomplete; the full OpenCC variant tables are not in the repository (only the one-to-one simplified → traditional entries are). A pair of forms that may be the same is silence, not agreement: name equality, the NAME status and every other comparison are unchanged, and no support is added.

Otherwise the two native names are not comparable and nothing is recorded: one masked, partial or mixed-script form anywhere silences the pair, a Profile with kana or hangul forms only has no Han form, and forms of lengths two or more apart are left out. Each boundary errs to silence.

The NAME evidence keeps its status and direction (EXACT or PARTIAL, PREREQUISITE): the romanised names do agree. Its detail lists `NATIVE_NAME_CONFLICT` after any relaxation finding, and its note shows the first contrasted pair, customer form first (羅馬拼音姓名相同，但中文姓名不同：客戶姓名「張文華」、名單 DJ:1 姓名「章文華」；同音不同字可能是另一人，未自動判定，請覆核). In [stage 3](#stage-3-table) it rules out rows 3 and 4 as opposite genders do: the pair falls to row 5 (REVIEW, priority NORMAL) or row 6 (LOW), with `NATIVE_NAME_CONFLICT` among the reason codes. Row 1 and row 2 keep their place; with an agreeing document the pair stays row 2 PROBABLE_MATCH and the code is recorded beside it. It is not a hard conflict and not a validated code, so it never gives NO_MATCH. The explanation opens the 相符／衝突 sentence with the note. Agreement in native script is never flagged and adds no support: it is already EXACT. The [evidence score](scoring-rule.md#proposal-table) gives it a proposed −15 and the note `SCORE_CAPPED_NATIVE_NAME_CONFLICT`, the note left out with an agreeing document, as row 2.

Known ways the signal is wrong (each a same person left to REVIEW, not concluded):

- a variant pair neither the fold table nor the possibly-same list holds (for example 喆/哲, kept apart from name equality on purpose);
- a vendor native form of another reading or of an alias the bank does not hold, or a vendor that lists another person's characters under a shared romanisation;
- a data-entry error in one character on either side.

The other way round, the list silences a different person whose characters differ only by a listed pair (余 against 餘 are two surnames). On invented probes all ten different persons are signalled, and one of twenty-one same-person pairs, exactly the variant in neither table above ([measurement](../plan/poc-delivery-plan.md#native-script-name-probes)). Whether the signal may conclude NO_MATCH is an [open question](../plan/open-questions.md#data-and-source).

## Attribution

- A relative's age is not the subject's age; acts of family members, related companies or co-defendants are not attributed to the Profile person.
- Age or capacity at a time point is inferred only when the source names the person and the time point explicitly. "Family-controlled" or "signed by a family member" is limitation or background only.
- An indictment in a later year for a case that started earlier does not prove the person took part, or was an adult, in the start year.
- An undated spouse or family relationship is valid only as of the source capture date; it is not projected backwards.

## Temporal and role consistency

When the source states an event date and role, compute the customer's age at the event and test only approved role constraints.

Do not infer a hard conflict from vague family or organization wording.

### Age stated in a source

Applies only to an age explicitly stated for a named person in a bounded source section ([extraction](extraction-and-normalization.md#ages-in-source-text)).

- Compare ages at the same time point: the time point stated in the source, else the report date, which is disclosed. Today's age is never compared with an old report.
- Age at time point = year of time point − birth year, minus 1 if the time point's month/day precedes the birthday. Difference = stated age − age at time point.
- Requires a full DOB on the subject side; otherwise the result is `AGE_NOT_COMPARABLE`, and with a partial DOB and a report date the note gives the possible age range at the report date (`StatedAgeCheck.AgeRange`, e.g. 45～46 歲 for a birth year only), which is shown, not compared.
- |difference| ≤ 2 (inclusive) → `AGE_COMPATIBLE_AT_REPORT`, recorded like `TEMPORALLY_PLAUSIBLE`: compatible is not support.
- |difference| > 2 → `AGE_DIFFERENCE_AT_REPORT`, a conflict: row 1 of [stage 3](#stage-3-table) (row 2 when a document agrees), and the hard conflict `STATED_DOB_CONFLICT` when nothing else stated and no Profile DOB says otherwise ([two-year conflict on stated values](#two-year-conflict-on-stated-values)).
- The comparison is made on the births the age allows (below), so it is the ±2 test except by a day at 29 February.
- Without a full subject DOB or a report date the result is `AGE_NOT_COMPARABLE`. The report date of attached news is its published date; of a received page, the publication date the page states (`publishedOn`, [external sources](external-sources.md#common-path)), so a page without one gives `AGE_NOT_COMPARABLE`, never a comparison at the fetch date. A page dated only by its update date (`publishedOnSource` `UPDATE_DATE`) has no report date either: `AGE_NOT_COMPARABLE`, so an update-dated age never concludes `STATED_DOB_CONFLICT`: an update date can lie up to a year after the publication date, which makes a stated age look too young, toward a wrong conflict (measured in [external sources](external-sources.md#common-path)). The date is shown in the explanation, marked as an update date.
- An age stated with 時年 is the age when the reported event happened, whose date the text does not give; it is never compared with the report date and gives `AGE_NOT_COMPARABLE`. The marker counts in either order: after the name (張文華時年45歲) or before the age that precedes the name (時年45歲的張文華).
- Phase 1 reads the age only when it is adjacent to the Profile person's name in the same sentence of attached news (e.g. 張文華（45歲）, 張文華（男，45歲）, 45歲的張文華). An age read next to a name that is not a whole mention (`StatedAges.IsWholeMention`) is uncertain: it may be another person's. The name's open side is judged, the one away from the age: after the name when the age comes first (45歲的張文華, 45-year-old Chang Wen-Hua: in 主嫌張文華與25歲的張文華明遭起訴 the 25 is 張文華明's; 25-year-old Chang Wen-Huason), before it when the name comes first (張文華（30歲）: in 歐陽張文華（30歲） the 30 may be 歐陽張文華's). Each side has its closed list, kept short, so an incomplete list costs a REVIEW, never a conclusion:
  - on either side a name separator other than whitespace (·, ‧, ・, ･, as the [name comparison](#name-comparison) splits names) or a hyphen (-, ‐, ‑, －) continues the name: in 阿里·張文華（1995年生） and 30歲的張文華-阿里 the value is uncertain;
  - after the name: the end, punctuation, whitespace, or a [safe follower](#implausible-age-at-a-dated-document-advisory) (45歲的張文華表示 is uncertain: 表 is not one);
  - before the name: the start of the sentence, punctuation, whitespace, an ASCII digit or letter before a name that starts with an ideograph, a role word the news digest knows (被告, 嫌犯, 董事長 …), or one of the safe preceders (`StatedAges.SafePreceders`: 據了解, 據報, 據悉, 主嫌, 偵辦, 審理, 搜索, 與, 及, 跟, 的, 是, 對, 將, 被, 把, 給, 稱, 指, 即, 而, 並, 且; characters that are also surnames, 和, 向, 由, 但 (但馬太郎), or that end a given name, 為 (王有為張文華), are left out; none of those kept is in the surname or given-name tables of the [name statistics](#direct-name-and-birth-match)). Any other character before the name, an ideograph of a supplementary plane or a private-use character included, may begin a longer name;
  - on either side format characters and combining marks (a variation selector, U+200D) are skipped, and the character beyond them decides (25歲的張文華 + U+FE00 + 明 is uncertain).

  Both forms are read around every mention, so 30歲的張文華（45歲） gives both ages; every 分別 statement of a sentence is read. Every age read next to any of the Profile's name forms, in every item, every match, certain or uncertain, counts, and the outcome depends neither on their order in the text nor on the order of the name forms (`StatedAges.FindAll`, `StatedAgeCheck`):
  - **MATCH is blocked** when at least one age read, certain or uncertain, is far: the STATED_AGE evidence is then `AGE_DIFFERENCE_AT_REPORT`, which blocks every automatic MATCH (direct document, direct name and birth, the match weight). Otherwise it is `AGE_COMPATIBLE_AT_REPORT` when one is compatible, else `AGE_NOT_COMPARABLE`.
  - **`STATED_DOB_CONFLICT` (NO_MATCH)** needs at least one *certain* far age read next to a full name form, and no compatible age of any kind (certain or uncertain, next to any form) in any item (`StatedAgeCheck.Concludes`). A compatible age anywhere keeps the pair open, within one item as across items.
  - So an uncertain far age alone, or a far age beside a compatible one, ends REVIEW (PROBABLE_MATCH beside an agreeing document), never MATCH, never NO_MATCH. The name-then-age form finds the name at the end of a longer one too (歐陽張文華（30歲）); that age is uncertain, so it blocks and never concludes.
  - 25歲的張文華遭起訴 is a whole mention and is compared as usual. A received page's person shows an age only when the text states exactly one distinct certain age for the name.
  - In a 分別 list a participant is a list element that ends with the name; its age is certain when the name is whole on the left within the element (王大同、張文華, 被告張文華, 據報張文華), uncertain otherwise (歐陽張文華).
  - Stated values conclude only from a complete read. A reader that stops at one of its bounds may leave a compatible value unread, so then its ages and birth dates block like any, but never conclude `STATED_DOB_CONFLICT`. The bounds: the age reader searches the first 100 name forms (`StatedAges.SearchesEveryName`); the [stated birth date](#birth-date-and-gender-stated-in-a-source)'s identifier reader searches the first 20 forms of two characters or more, 200 occurrences of each, keeps 20 identifiers, reads 12 bracket items and 6 comma items, and looks 200 characters past the name (a bracket or an identifier list still open there is cut). `NewsStated.ReadsCompletely` records for each item whether any of these stopped its read; one such item is enough.
- Full-width digits are read as their half-width value (張文華（４５歲） is 45; `TextFolding.HalfWidthDigits`, [text cleaning](extraction-and-normalization.md#text-cleaning)) by every reader of an age or a date over news text (the stated age, the age that silences the [implausible-age hint](#implausible-age-at-a-dated-document-advisory), the stated birth date, the digest's event date); digits of another script (٤٥) are no digits, so they give no age or date and no failure. A run of ASCII digits that touches a digit of any other script on either side, judged on whole characters so a supplementary-plane digit counts (3٥, ٥3, 3𝟝), is one mixed number and no age, in every age form (after the name, before it, the 分別 list, the English forms) and in the hint's age reading (`StatedAges.AsciiDigits`): its ASCII part is never read alone (王大同、張文華分別為44歲、3٥歲 states no age of 張文華). The Profile's names are searched with their full-width digits made half-width too, as the text is, so a name and the text match whatever width each writes its digits in (張文１ and 張文1 both find 張文１（30歲）). The English Profile notes read ASCII digits only: a full-width or other-script number there is no date.
- A number that is not an age is missing: an age needs its unit (歲, 岁, aged, year-old, years old) and lies from 1 to 120. A bare bracket after a name (張文華(1), Chang Wen-Hua (45)) or 0歲, 121歲, 999歲 is no stated age: no STATED_AGE evidence, never `AGE_DIFFERENCE_AT_REPORT` or `STATED_DOB_CONFLICT`.
- This ±2 tolerance is the stated age's own; the Profile's DOB field has its [two-year tolerance](#birth-date-tolerance), in calendar days, not in ages.

### Birth date and gender stated in a source

Attached news and judgments often write a person's birth date and gender right next to the name (a judgment's party line, a bracket after the name). `NewsStatedCheck` sets the ones written next to the Profile person's names (the first 20, the identifier reader's limit) against the customer's. They are read by the [identifier rules](watchlist-and-adverse-information.md#news-digest), not by the news models, which feed no decision.

The news is not an approved Profile field, and the value belongs to the Profile person only because it stands next to the name. So it weighs less than the Profile's own field ([decisions: sources and list types](../decisions.md#sources-and-list-types)); it concludes only on the different-person side, by the [two-year conflict](#two-year-conflict-on-stated-values).

Birth date (`STATED_BIRTH_DATE`). A year under 1000 is a ROC year (民國70年1月1日生, 70年次), with or without 民國; ROC year 0 (`00年1月1日生`, `00年次`) is no year; precision is kept as written.

| News against the customer | Profile's own DATE_OF_BIRTH | Evidence | Code |
|---|---|---|---|
| a news date agrees | not support | support one level below a Profile field: `MEDIUM` for a full date on both sides, else `LOW` | `NEWS_BIRTH_DATE_AGREES` |
| a news date agrees | support | NEUTRAL: the same fact told twice is one piece of evidence | `NEWS_BIRTH_DATE_AGREES` |
| a news date agrees, but the news dates are scattered (3 or more, or over 2 years apart) | any | NEUTRAL: several people written the same way (masked names) | `NEWS_BIRTH_DATE_AMBIGUOUS` |
| no news date agrees | not support | CONFLICT, [stage 3](#stage-3-table) row 1, REVIEW; every one more than two years off and no Profile DOB: [`STATED_DOB_CONFLICT`](#two-year-conflict-on-stated-values) | `NEWS_BIRTH_DATE_DIFFERENCE` |
| no news date agrees | support | NEUTRAL, UNCERTAIN: two sources disagree with each other, not with the customer | `NEWS_BIRTH_DATE_DIFFERENCE` |
| the customer has no birth date | any | NEUTRAL, `SUBJECT_MISSING`; the news date is shown | none |

- A news birth date is not a direct identifier and never satisfies row 4, which needs the Profile's own DATE_OF_BIRTH; `MEDIUM` is below the `HIGH` row 3 needs. Alone it moves a pair from row 6 to row 5.
- Every form the reader takes writes the date after the name, behind a bracket, a comma or a space (張文華（1995年3月1日生）, 張文華，民國84年3月1日出生, 張文華 1995年生), so the name is closed on the right and its open side is the left. A date read next to a mention that is not whole on the left, by the [stated age's rule](#age-stated-in-a-source) (`StatedAges.IsWholeMention`), is uncertain: in 歐陽張文華（1995年3月1日生） it may be 歐陽張文華's. It counts in the evidence above like any (a far one blocks every automatic MATCH, a compatible one holds the pair open), but it never grounds `STATED_DOB_CONFLICT` (`NewsIdentifiers.Read` with `wholeMentions`).
- A coarser news date that a more precise one covers is dropped, as for Profile DOBs.
- An agreeing document outranks it: with UNIQUE support a news birth date difference does not make row 1 nor the hard conflict; the pair is row 2 and `NEWS_BIRTH_DATE_DIFFERENCE` is recorded alongside. The same holds for a stated-age difference.

Gender (`STATED_GENDER`). Read only when the customer has a gender and exactly one gender stands next to the names.

| News against the customer | Profile's own gender | Evidence | Code |
|---|---|---|---|
| same | any | NEUTRAL; shown, never support | `NEWS_GENDER_AGREES` |
| different | missing | CONFLICT: rules out rows 3 and 4, recorded alongside the row's code; never concludes | `NEWS_GENDER_DIFFERENCE` |
| different | different (the Profile's own field differs too) | CONFLICT, as above; the gate's [`GENDER_CONFLICT`](#opposite-genders) on the Profile's field decides the pair | `NEWS_GENDER_DIFFERENCE` |
| different | same as the customer | NEUTRAL, UNCERTAIN: two sources disagree | `NEWS_GENDER_DIFFERENCE` |

The comparison table has no row for news values: the birth date note and code sit on the 出生日期 row, the gender ones on the 性別 row, and those rows keep the status of the Profile's own field. A conflict from the news (stated age, birth date or gender) is therefore named in the explanation summary's 衝突 list (報導年齡, 新聞所載出生日期, 新聞所載性別).

**When the two sources disagree** (the NEUTRAL, UNCERTAIN rows above: the Profile's own birth date or gender agrees with the customer and the news next to the name says otherwise), the identity decision stands on the Profile's fields, but the reviewer is told, since the rows show no conflict and the attached news may be another person's:

- the pair carries `ATTACHED_NEWS_DISAGREES_WITH_PROFILE` in `pairReasonCodes`, whatever its result;
- the summary's 相符／衝突／無法比對 sentence ends with 來源不一致：新聞所載出生日期（、新聞所載性別）與名單記錄不同，附加新聞可能不是這位名單人物的。;
- a PROBABLE_MATCH is reviewed at NORMAL priority instead of HIGH: what the news says of the person (and the legal stage read from it) is in doubt, the match with the Profile is not. A raised Sanction condition keeps HIGH.

Measured on a development set of annotated judgments (35 suspects with an annotated birth date, 34 with a gender; the customer set to the annotated value, then to another person with the same name): for the same person no conflict was raised (birth date 27 support, 7 ambiguous, 1 not read; gender 30 agree, 4 not read); for the other person 33 of 35 birth dates and 30 of 34 genders gave the conflict. Judgments there give a birth year or year and month, so the support was `LOW`. The supplied cases' news carries no such value.

Nationality and residence written next to the name are shown in the news digest for the reviewer and are not compared: a residence has no period, and a nationality word in news is often a description, not a citizenship.

### Several news items

A Profile can have several attached news files (新聞資訊_, 新聞資訊1_, 新聞資訊2_ …, [extraction](extraction-and-normalization.md#file-layouts)). Every item is read; with one item the rules below reduce to the single-item rules.

- Stated age: every age read in every item, each at its item's report date, is one reading, in any order ([age stated in a source](#age-stated-in-a-source)): a far age anywhere stands (`AGE_DIFFERENCE_AT_REPORT`, blocking every automatic MATCH); otherwise a compatible one (`AGE_COMPATIBLE_AT_REPORT`); otherwise not comparable. The note lists every distinct reading. A compatible age in any item keeps the pair from closing.
- Stated birth dates and genders: the values of all items are one reading, as if written in one item. 男 in one item and 女 in another gives no gender reading.
- Temporal check: every item's report date is an event.
- The [two-year conflict](#two-year-conflict-on-stated-values) keeps its meaning across items: at least one value compared, and every compared value, in every item, more than two years off. One near item beside one far item never concludes; an item whose value is not compared neither blocks nor concludes.
- [Implausible age at a dated document](#implausible-age-at-a-dated-document-advisory): one qualifying item gives the hint, whatever the others say.
- The legal stage across items: [watchlist and adverse information](watchlist-and-adverse-information.md#several-news-items).

### Two-year conflict on stated values

By the user's decisions of 2026-11-27, the two-year rule of the [birth-date tolerance](#birth-date-tolerance) concludes on what attached news of a list Profile, or a received page (`WEB:` key, [external sources](external-sources.md#matched-against-the-customer)), states next to the name, on the different-person side only (`HardConflictGate`):

| What the text states, against the customer's DOB | Evidence | Decision |
|---|---|---|
| every comparable value (each stated birth date; the age at the report date) more than two years off, the Profile with no DOB of its own and no HIGH or UNIQUE support | the value's own codes (`NEWS_BIRTH_DATE_DIFFERENCE`, `AGE_DIFFERENCE_AT_REPORT`) | [hard conflict](#hard-conflict-gate) `STATED_DOB_CONFLICT`: NO_MATCH |
| the same, but the Profile has a DOB (reaching the check, it agrees with the customer's, exactly or within two years) | the value's own rules: the age a conflict, the birth date NEUTRAL, UNCERTAIN | stage 3: the news may be about someone else |
| the same, but HIGH or UNIQUE support for the pair (an agreeing document is UNIQUE) | the value's own rules | stage 3 row 2, the difference recorded alongside |
| a birth date not equal but within two years | attached news: CONFLICT `NEWS_BIRTH_DATE_DIFFERENCE`, row 1; a page: NEUTRAL, PARTIAL, `PAGE_BIRTH_DATE_WITHIN_TOLERANCE`, no score | stage 3; blocks the conflict |
| an age within ±2 (`AGE_COMPATIBLE_AT_REPORT`), or an equal birth date (`NEWS_BIRTH_DATE_AGREES`) | the value's own rules | stage 3; blocks the conflict |
| an age not comparable (no report date, including a page dated only by its update date, `UPDATE_DATE`; 時年; no full customer DOB), or no customer DOB | not compared; stays explicitly `AGE_NOT_COMPARABLE` or `SUBJECT_MISSING` | nothing changes |

- A birth date is compared as a Profile DOB is (`PartialDate.IsMoreThanYearsApart`, at its precision: 67年次 may be two years from 1980-05-20, 66年次 cannot). An age N at the report date stands for the births from the day after the date N + 1 years before up to the date N years before; `AGE_DIFFERENCE_AT_REPORT` means that interval is more than two calendar years from the customer's full DOB, counted as for birth dates (29 February plus two years is 28 February). Away from 29 February this is the ±2 age test; for a customer born on 29 February the two differ by a day (aged 23 on 2026-02-28 allows births from 2002-03-01, one day past two years from 2000-02-29: a conflict, where an age difference gives 25 and compatible). With either date coarser the age is not compared, so it never concludes.
- Every comparable value must be off: a compatible age beside a far birth date keeps the conflict of row 1. A value not compared does not block.
- Within two years, a page and attached news differ: a page's birth date within two years is neutral, since on the synthetic pages agreement would lift same-name strangers (12 of them: 4 birth dates within a year, 8 ages 1 to 2 years off), while the conflict side concludes 10 strangers and no customer ([measurement](../plan/poc-delivery-plan.md#received-url-matched-against-the-customer)); attached news keeps its difference (row 1).
- On the synthetic list set the conflict concludes 34 pairs with a stated difference (an age 26, a birth date 8), none the same person ([measurement](../plan/poc-delivery-plan.md#synthetic-end-to-end-set)).
- Only a value read next to a full name form concludes: a CJK form of three characters or more that names somebody, or a form without CJK characters standing as a whole word (no letter, combining mark, digit, hyphen or apostrophe next to it). Anonymised and masked forms are never full forms: they fit anyone of that surname. Anonymised is a surname followed by 姓 and any noun (林姓男子, 張姓負責人, 歐陽姓主嫌) or by one of the short marks of the news digest (歐陽男, 歐陽嫌); 姓 counts only right after the surname, so a 姓 elsewhere stays a name character. Masked is a form holding 某 (陳某某), or one whose characters other than ideographs are all masks (○, 〇, ◯, ●, ×, Ｏ, O, ＊, *, Ｘ, X: 歐陽○明). The readers find a name where it appears, so a two-character alias (文華) is read inside another person's name (林文華（30歲）), and 'Hua' inside 'Wen-Hua'; such a reading stays evidence with its row (and a near value read by it still blocks), but it never concludes. A Profile whose only form has two CJK characters therefore never concludes by this rule. A stated age or birth date read next to a mention that is not whole on its open side (歐陽大華（30歲） or 歐陽大華（1995年3月1日生） for 陽大華, [age stated in a source](#age-stated-in-a-source), [birth date stated in a source](#birth-date-and-gender-stated-in-a-source)) is uncertain and never concludes either. Residual case of the guard: rare characters outside the basic CJK range (written as surrogate pairs) are not counted as CJK, so a two-character alias made of them counts as a full form and the guard does not protect it.
- The source-quality downgrade applies as to any validated rule (an unparseable Profile value gives REVIEW with `SOURCE_QUALITY_DOWNGRADE`); HIGH or UNIQUE support stops the check first, MEDIUM or LOW support (an employer over the same period, a birth year) does not.
- A pending impossible-role conflict (`IMPOSSIBLE_ROLE_AT_REPORTED_EVENT`) comes first in the gate: such a pair stays REVIEW on the pending rule, not NO_MATCH on this one.
- List Profiles without a birth date of their own are the usual case for this rule: there the stated value is the only date, so it decides. Residual risk of closing the same person, accepted with the decision and not measured (the synthetic sets have no such text); to be checked on real labelled pages and news before the rule is relied on: (a) a text that states the age as of a past event without 時年 (in either order) while its report or publication date is later (a retrospective report, a reprint, an updated article) has that age compared with the age at the report date; (b) an age counted the traditional way (虛歲, up to two years over) sits on the boundary, so any further offset concludes; (c) a wrong or late report date (a retrieval or reprint date taken for the publication date) shifts every stated age; (d) a typo in a stated age or birth date; (e) MEDIUM support for the same person (an agreeing employer) does not stop the conclusion.

## Hard conflict gate

Stage 1 of the three-stage policy ([decisions: identity and identification](../decisions.md#identity-and-identification)). This section is the one list of the rules that may close a pair as different persons. The validated rules, and the only sources of an automatic NO_MATCH, are the seven rows below marked automatic NO_MATCH (`HardConflictGate.ValidatedReasonCodes`): `IMPOSSIBLE_AGE_AT_REPORTED_EVENT`, `FULL_DOB_CONFLICT`, `DOB_CONFLICT`, `STATED_DOB_CONFLICT`, `GENDER_CONFLICT`, `DEATH_BEFORE_CUSTOMER_BIRTH` and `NATIONAL_ID_CONFLICT`. Any of them is held at REVIEW by the source-quality downgrade below, which HIGH or UNIQUE support for the same pair triggers. Other documents link here and do not restate the list.

| Rule | Reason code | Validation | Phase 1 effect |
|---|---|---|---|
| impossible age at explicitly attributed event | `IMPOSSIBLE_AGE_AT_REPORTED_EVENT` | GC-01 | automatic NO_MATCH |
| impossible role at explicitly attributed event | `IMPOSSIBLE_ROLE_AT_REPORTED_EVENT` | pending; exercised by [AUG-01-01](../plan/poc-delivery-plan.md#augmented-cases) | REVIEW |
| every Profile DOB more than two years from the customer's, full dates on both sides, none fitting the [calendar pattern](#birth-date-tolerance) (exactly 11 years apart on the same month and day: `DOB_CALENDAR_YEAR_PATTERN`, no conflict, user's decision 2026-12-03) | `FULL_DOB_CONFLICT` | user's decision 2026-11-27 ([birth-date tolerance](#birth-date-tolerance)); GC-06 not supplied; exercised by unit tests | automatic NO_MATCH |
| the same at year or month precision | `DOB_CONFLICT` | user's decision 2026-11-27; exercised by AUG-02-02 | automatic NO_MATCH |
| every birth date and dated age attached news or a received page states next to the name more than two years from the customer's DOB, the Profile without a DOB of its own | `STATED_DOB_CONFLICT` | user's decisions 2026-11-27 ([two-year conflict on stated values](#two-year-conflict-on-stated-values)); exercised by unit tests, AUG-02-04, AUG-02-16 and both synthetic sets | automatic NO_MATCH |
| the Profile's own gender field opposite to the customer's, on a Person record | `GENDER_CONFLICT` | user's decision 2026-11-28 ([opposite genders](#opposite-genders)); exercised by unit tests and both synthetic sets | automatic NO_MATCH |
| both sides a person with a `TW_NATIONAL_ID`; every number of that type is a valid Taiwan national ID and every Profile number differs from the customer's in at least three of the ten positions; the customer's number is absent from all Profile document numbers and other identifiers | `NATIONAL_ID_CONFLICT` | user's decision 2026-12-01; exercised by unit tests and AUG-11-02 | automatic NO_MATCH |
| any other comparable document-identity conflict (same type and country, different real numbers) | `DOCUMENT_IDENTITY_CONFLICT` | pending (reissued documents unverified); exercised by unit tests | REVIEW |
| the Profile's latest possible death day is more than two calendar years before the customer's earliest possible birth day, both sides a person | `DEATH_BEFORE_CUSTOMER_BIRTH` | user's decision 2026-12-01; exercised by unit tests and AUG-11-06 | automatic NO_MATCH |

A pending rule still fires and records its reason code; it only cannot close the pair automatically. The gate checks, first rule wins: death before birth, impossible age, the DOB conflict, impossible role, the stated-value conflict, opposite genders, the national-ID conflict. Opposite genders and the national-ID conflict do not need a DOB. A birth date the Profile notes state is no gate rule: it is read only where the gate is silent, as a [review note](#birth-date-stated-in-the-profile-notes) that concludes nothing. Neither the death rule nor the national-ID rule applies to an entity on either side. A rule moves to automatic NO_MATCH when its Golden Case is validated or the user decides it, and the policy version is released.

The death rule uses the same calendar and precision boundary as the [birth-date tolerance](#birth-date-tolerance): exactly two years does not suffice, and two year-only values need a gap of at least three years. Impossible age and impossible role need a subject DOB to the day. Impossible role uses a controlled title list pending approval: directors and supervisors (董事, 董事長, 副董事長, 常務董事, 獨立董事, 監察人, Director, Supervisor) need full legal capacity, adulthood being 20 before 2023-01-01 and 18 since. The whole title must be on the list, so "Director of Marketing" is not a board director. The DOB conflict is validated by the user's decision, not by a Golden Case; GC-06 is still to come.

`TW_NATIONAL_ID` implies Taiwan when 發照地 is absent, as in the [direct document match](#direct-document-match); a stated country other than TW keeps the pair out of the rule. A valid number has the right format and check digit and no mask. The check digit catches most typing errors, not all. A number that fails is missing; a valid different number only one or two positions away remains `DOCUMENT_IDENTITY_CONFLICT`, REVIEW at stage 3 row 1. A match on the loose identifier key anywhere on the Profile cancels the document conflict without turning another document type or another identifier into UNIQUE support. When the gate records `NATIONAL_ID_CONFLICT`, it is the DOCUMENT detail instead of `DOCUMENT_IDENTITY_CONFLICT`.

Each rule records its reason code as the pair's `hardConflict`. Source-quality concerns can downgrade a potential hard conflict to REVIEW. `HardConflictGate.SourceQualityConcern` (pending approval) turns a validated rule into REVIEW with `SOURCE_QUALITY_DOWNGRADE` when:

- the Profile has data the reader could not parse, except a gender or document number explicitly identified as a non-value;
- the same pair has HIGH or UNIQUE support (for a DOB conflict: an agreeing document);
- for impossible age, for a stated birth date or age (`STATED_DOB_CONFLICT`), and when no rule is named: the Profile has a dated role without its organization (none, or a placeholder such as - or N/A: `SourceValues.IsOrganization`), or a role dated to the year only, or its own DOB makes a role just as impossible, so the role date itself is suspect;
- for a DOB conflict or death before birth: the Profile's DOBs are scattered (three or more, or a span of more than two birth years);
- for death before birth: the Profile is marked not deceased despite holding the death date;
- for national IDs: the Profile holds two distinct valid Taiwan national IDs, or a valid national ID's gender digit contradicts its holder's stated gender on either side;
- for every rule: a Profile date is suspect, either a date of death the Profile's own birth date makes impossible (`FIELD_CONFLICT:Date of Death`) or two or more real dates of death that differ, even when one is after the analysis date (`AMBIGUOUS:Date of Death`). This also keeps a pair with an agreeing document at REVIEW.

When no hard conflict fires, contradictory national-ID data or a death date contradicted by the deceased flag still holds a person pair at REVIEW, even if they have an agreeing document or the date is within tolerance. Role-date concerns and scattered birth dates do not downgrade `NATIONAL_ID_CONFLICT` or `GENDER_CONFLICT`; an agreeing full DOB does. A date after the analysis date is missing, not suspect: alone it downgrades nothing (a second, differing date of death beside it does).

### Opposite genders

By the user's decision of 2026-11-28 a gender difference is a major difference: when the customer's gender and the Profile's own gender field are both present and differ, on a Person record, `GENDER_CONFLICT` closes the pair as NO_MATCH, as a Profile DOB more than two years off does. The evidence is the GENDER prerequisite with CONFLICT and detail `GENDER_CONFLICT`; a gender missing on either side is no conflict, and a Profile holds one gender value. Exceptions:

- HIGH or UNIQUE support for the same pair (an agreeing document, an agreeing full birth date) or an unparseable Profile value downgrades it to REVIEW with `SOURCE_QUALITY_DOWNGRADE`: the same number or full date with opposite genders is more likely a data error. Stage 3 is not reached, so an agreeing document gives REVIEW, not row 2's PROBABLE_MATCH, and the score holds the same pair at REVIEW;
- only the Profile's own field concludes. A gender attached news or a received page states next to the name (`NEWS_GENDER_DIFFERENCE`, [birth date and gender stated in a source](#birth-date-and-gender-stated-in-a-source)) rules out rows 3 and 4 and never concludes; a page person's Profile has no gender field;
- a record that is not a Person never reaches the rule: entity records are decided by their registration or IMO number alone.

On the synthetic list set it concludes 8 pairs that were REVIEW (row 6: 5, row 5: 3), all another person; on the real-shape set 3, all strangers; no Golden Case and no adversarial pair moves ([measurement](../plan/poc-delivery-plan.md#synthetic-end-to-end-set)). Residual risk, accepted with the decision and not measured: how often a list's gender field is wrong (a data-entry error, a transliterated name read for the wrong gender) is unknown on real labelled Cases; a wrong field with only LOW or MEDIUM support (a birth year, an address) concludes NO_MATCH on the same person ([open question](../plan/open-questions.md#identity-policy)).

### Implausible age at a dated document (advisory)

The shape it reads is a Profile without a birth date of its own and a customer far too young at a dated fact of the Profile person: on the header date of an attached item naming the person as the accused or a company officer, or at the earliest event the Profile's English notes date for the person (the second source, below). It is a hint, not a hard conflict (user's decision 2026-11-27, [decisions: identity and identification](../decisions.md#identity-and-identification)): `HardConflictGate.ImplausibleAgeAtDocument` gives the TEMPORAL_ROLE evidence a CONFLICT with the advisory code `AGE_IMPLAUSIBLE_AT_DOCUMENT` (not a validated code), and the pair goes to [stage 3](#stage-3-table) row 1, REVIEW, where a stated age difference sits; it is never NO_MATCH. With an agreeing document the pair is row 2 and the code is recorded alongside. With a DOCUMENT conflict the pair is row 1 on `DOCUMENT_IDENTITY_CONFLICT` (that conflict comes first): the note and the explanation line still appear, but `AGE_IMPLAUSIBLE_AT_DOCUMENT` is not among the pair's reason codes (a known limit). A pair a hard conflict decides (for example `STATED_DOB_CONFLICT`) carries no hint: no code, no note, no explanation line. The hint is given when all of these hold:

- the customer's birth date is known to the day, and the Profile has no birth date of its own (else the [birth-date rules](#birth-date-tolerance) decide);
- an attached item of the Profile (a list Profile's news, or a received page by its publication date, [external sources](external-sources.md#matched-against-the-customer)) has a header date to the day: the media article's date line or a court release's 公告日 ([extraction](extraction-and-normalization.md#file-layouts)). Never a date in the body, a year-only or relative date, the vendor's review date or a page's update date (`UPDATE_DATE`); the Profile notes are the second source, below;
- the customer's oldest possible age that day is under 14 (`MinimumRoleAge`, the age of criminal responsibility; the role-table rule uses the same constant). A customer born after the header date (a negative age) is hinted too;
- the role is read locally, at the Profile person's own mentions in that item (`NewsStated.RoleAChildCannotHold`, the item's stated reading), under a [full name form](#two-year-conflict-on-stated-values) only:
  - basis: a suspect word (被告, 共同被告, 嫌犯, 犯嫌, 嫌疑人) or a company officer word (董事長, 副董事長, 董事, 監察人, 總經理, 負責人, 執行長; 實際負責人 and 常務董事 end in one; a 前 prefix counts) standing directly before a whole full-name mention. Nothing else: no event the news digest attributes (its actor falls back to the last name earlier in the sentence, so 檢察官張文華今天起訴一名詐欺嫌犯 would read as the person indicted), no role or party of an anonymised alias the digest folds into the person (張嫌 beside 被害人張文華), no model reading. So 判處張文華有期徒刑, with no word before the name, does not count;
  - whole mention: the name is followed by punctuation, whitespace, the end of the text, a particle that never starts a name or an organisation (涉, 遭, 被, 與, 及, 等, 因, 已, 則, 也, 亦, 稱, 說, 並, 坦, 供, 否, 辯, 均, 獲, 未, 不, 的) or an offence or penalty word of a court text (詐欺, 貪污, 違反, 侵占, 背信, 洗錢, 竊盜, 偽造, 有期徒刑, 無期徒刑, 拘役, 罰金, 死刑). 被告張文華宏 and 張文華國小 are other names (`StatedAges.IsWholeMention`); the next character is read whole, so a supplementary-plane ideograph (張文華𡘙) or a private-use (造字) character after the name makes another name too. The mention must also be whole on the left, as the [stated age](#age-stated-in-a-source) judges it; every qualifying word ends with a role word of the news digest, so a qualifying mention always is. This boundedness applies to this rule and to the [stated age](#age-stated-in-a-source) only; the digest and the other readers do not use it. Its list is closed and incomplete, so a name followed by another word that can start a name (45歲的張文華表示) is not whole either; for an age that only makes it uncertain, never a ground of `STATED_DOB_CONFLICT`;
  - disqualifiers: any mention of a full name directly after a victim, complainant or witness word (被害人, 受害人, 被害者, 受害者, 告訴人, 告發人, 檢舉人, 證人), a child word (少年, 少女, 男童, 女童, 兒童, 學童, 幼童, 學生) or an official word (主任檢察官, 檢察官, 審判長, 法官, 律師, 辯護人, 警員, 員警, 警官) makes the item silent, whatever its other mentions say (法官張文華 beside 被告張文華 gives no hint);
  - a minor or child context anywhere in the item makes the whole item silent, on purpose for the whole item (cheap, and it errs to silence; a juvenile defendant may be the young customer): 少年, 少女, 未成年, 兒童, 男童, 女童, 幼童, 學童, 孩童, 國小, 國中, 小學, 中學生, 學生 (so also 少年法庭, 國中生, 小學生), 高中, 國一, 國二, 國三, 幼稚園, 幼兒園, 就讀, 年幼, 年紀尚幼, 幼兒, 嬰兒, 稚子, 小六生, 未滿 N 歲, or any age under 18 stated anywhere (N 歲, 年僅 N);
  - a guardian or limited capacity anywhere makes it silent (法定代理人, 監護人, 監護宣告, 受監護, 輔助宣告, 無行為能力, 限制行為能力, 代為出席, 由父母), and so does a civil or inheritance matter (民事, 原告, 繼承, 遺產, 損害賠償, 連帶給付): a minor can be a civil defendant or an heir holding shares;
  - a kinship word directly before a full name or its role word makes it silent (兒子, 女兒, 孫子, 孫女, 子女, 幼子, 幼女);
  - a role word inside another word does not qualify (原被告, 準被告, 代位被告); the officer compounds 實際負責人, 副董事長, 副總經理, 獨立董事, 常務董事 are listed and qualify, and a case number before 被告 (第1234號被告) is not such a word;
  - a nominal officer or a name used by someone else anywhere in the item makes it silent (人頭, 掛名, 冒名, 冒用, 盜用, 借名, 名義負責人, 登記負責人): a minor so registered or whose name was used is the same person;
  - a mention does not qualify when its sentence holds a negation, mistaken-identity, misuse or harm cue (否認, 並非, 不是, 誤傳, 誤認, 誤植, 同名, 冒用, 冒名, 盜用, 人頭, 掛名, 名義, 被害, 受害, 遭詐, 受騙), or 非 stands directly before its word (非董事張文華); a qualifying mention in another sentence without such a cue still counts;
- the item does not state an age compatible with the customer's at that date, or the customer's birth date.

The second source is the Profile's own English notes (`HardConflictGate.ImplausibleAgeInNotes`), read only when no attached item grounds the hint. The vendor's record usually has no birth date but a narrative with dated acts (a charge date, the years of the acts); a bank reviewer concludes "not the same person: age" from exactly that. The hint is given when all of these hold:

- the customer's birth date is known to the day and the Profile has no birth date of its own (as above). An event dated to the year only suffices: the customer's oldest possible age is taken over every day the event can stand for (`MaxAgeAt` on the partial date), so a year is enough wherever the gap is that large; a customer birth date to the year or month only gives no hint, since a bank record without a full date is itself suspect;
- the notes date an event of the Profile person ([what is read and skipped](extraction-and-normalization.md#profile-notes)): an act word in a sentence that refers to the person (a whole Latin name form, a capitalised token of three letters or more, or he / she), with no relative, associate or company named anywhere in it and no victim, witness, investor or similar party before the act word, and no review, birth, negation, hypothesis or law named by year; and a date in a date context (a full date, a month and year, a span, or a year after in, since, during, by, until, before, after, around, early, mid or late; never a bare number such as an amount or a case number). At the earliest such event the customer's oldest possible age is under 14 (the same `MinimumRoleAge`), or the customer was not yet born, the more extreme case;
- the notes, read whole (every part and subject), state no age (its reference date is not read, so it may fit the customer) and no birth date within two years of the customer's (born, birth, Date of Birth, DOB). A birth date further off, stated for the person, is the review note [`NOTES_BIRTH_DATE_CONFLICT`](#birth-date-stated-in-the-profile-notes), which concludes nothing, so the hint stays beside it;
- the notes hold at most 100 date mentions, and no pattern match takes over 200 ms; else they are silent.

Everything else is shared with the first source: the same code and evidence, stage 3 row 1 REVIEW, row 2 with the code alongside under an agreeing document, no hint on a pair a hard conflict decides, no score item. The hint is weighed before strong support that is not a document (row 3), so such a pair is REVIEW on row 1 while the scoring band, which gives the hint no item, is unaffected: the measurement-only score and the identity decision can then differ. The note names the source, the sentence, the event and the customer's age then, for example 「名單附註（名單資料_7900001.txt:14 Profile 第 2 句）記載名單人物「charged」於 2005，當時客戶最多 3 歲；未自動判定，請覆核」 or 「…當時客戶尚未出生…」, and the explanation names the conflict 名單附註事件時的年齡.

The word lists are in one place per source, `PublicText/DocumentAgeWords.cs` and `Identity/NotesEventWords.cs`. The rule reads natural-language text with these closed lists, which are known to be incomplete. The reading is linear in the item: sentence ends are found once and each sentence's cues checked once; over 1,000 mentions of the Profile's names in one item the item is silent. No hint: an official only, a person merely mentioned, a masked or anonymised form, a two-character alias, a role not read. One qualifying item is enough for the hint, whatever another item says.

What the reviewer sees: the TEMPORAL_ROLE note names the item (its place in the attached order, from 1), its header date, the role read and the customer's oldest age that day, and the explanation opens the pair's 相符／衝突 sentence with it and names it first among the conflicts (附加新聞日期時的年齡), for example 「第 1 則附加新聞（報導日期 2017-05-09）稱名單人物為「董事」，當日客戶最多 10 歲；未自動判定，請覆核。」 Review priority follows the existing rules: row 1 REVIEW is LOW, HIGH when a Sanction condition is raised; so a pair that would otherwise sit on rows 3 to 5 (PROBABLE_MATCH at HIGH, or partial support at NORMAL) is row 1 at LOW with the hint, as with a stated age difference. The [evidence score](scoring-rule.md) lists its row at 0 points and no veto.

Why it is advisory: it reads natural-language text with closed word lists known to be incomplete, and it is not measured on real labelled Cases with the bank's decisions. It becomes a concluding rule only on a measured error rate on such Cases ([open question](../plan/open-questions.md#data-and-source)). On the real-shape synthetic set the attached-item source is given to 6 pairs, all strangers, which a veto would conclude, and the notes source to 3 strangers and none of 9 same-person pairs built as traps; a concluding "not yet born" would decide 1 pair, "under 14" 3, all rightly ([measurement](../plan/poc-delivery-plan.md#real-shape-synthetic-set)). That checks the logic on chosen forms, not a rate.

Ways the hint can be wrong, were it a veto (not measured on real data): (a) a vendor Profile that merges namesakes: when the customer is one of them, an adult namesake's item on the same Profile hints against the customer, whatever the customer's own items say; (b) a compatible stated age in another item does not cancel the hint (only the qualifying item's own stated age does); (c) a wrong header date (a database's load date, a reprint); (d) a customer birth date entered wrongly at the bank; (e) a minor used as a nominal officer or account holder, or whose name was used without consent, is hinted although it is the same person when the item says nothing of it; (f) a sentence form the word lists do not know, such as a guardian, civil-suit or inheritance context written in other words than the listed ones. A minor of 14 or more who really is a defendant is outside the hint by the threshold, as wanted. From the notes, in addition: (g) the word lists are closed and English only; (h) the subject test is word-based at sentence level, not grammatical, so an unlisted co-accused ("Chen and Lin were charged in 2005") lends its date to the person, and an unlisted other party standing before the act word is not seen; (i) a vendor narrative may mix persons, and "he" is whoever the vendor meant; (j) a wrong year in the narrative, or a context year of a hearing or an appeal in a sentence with an act word, is read as the event; a date in a context the rule does not know is not read, which can only drop an event. Company officers take the same 14, not adulthood, by decision (the [impossible-role rule](#hard-conflict-gate) with adulthood stays pending).

### Birth date stated in the Profile notes

A vendor Profile often has no birth-date field while its English notes state the person's birth date. `IdentityDecisionPolicy` runs the [hard conflict gate](#hard-conflict-gate) and, when it is silent, reads the notes' facts with `HardConflictGate.NotesBirthFacts`; a far birth date there is `NOTES_BIRTH_DATE_CONFLICT`, a **review note that concludes nothing**: it is no rule of the gate, never gives NO_MATCH, and blocks the [direct document match](#direct-document-match). `HardConflictGate.StatedBirthInNotes`, the same facts with the gate's check, serves only the contrastive explanation, which re-reads them under an assumed document. It is recorded when all of these hold:

- the customer has a birth date, the Profile has none of its own and has a Latin name form; no age or birth date attached news or a page states is compatible (EXACT or PARTIAL), the record is a person, and no other rule of the [hard conflict gate](#hard-conflict-gate), validated or pending, fires for the pair (that rule's code then stands alone), asked with the analysis date the gate runs with, so a news birth date after it is missing here too and blocks nothing;
- a narrative part (no label, Profile, Comments) states a birth date for the person ([how it is read](extraction-and-normalization.md#profile-notes)): the sentence begins with a whole Latin name form of at least two tokens (split at a space or hyphen), after an optional honorific only (Mr, Mrs, Ms, Miss, Dr, Prof), and born / birth / DOB follows it, joined only by 's, a comma, a bracket, a colon, a dash, (who) was / is or date of (Chang Wen-hua, born 1950; Mr. Chang Wen-hua was born on 12 March 1950; Chang Wen-hua (DOB: 1950-03-12); Chang Wen-hua - born in 1950); the date follows the word after nothing but on, in, is, was, a colon or a dash (Chang Wen-hua, DOB - 1950); the sentence names no relative, associate, company or namesake, no other party before the birth word, no review, negation or hypothesis. Any other word before the name (A different …, The other …, Lin …, Distinct from …), a one-token alias, a pronoun or a label alone (He was born in 1950; DOB: 1950) gives nothing: the notes' wrapped lines are one text, so such a sentence may follow a relative's name;
- nothing in the notes may fit the customer: every birth date any birth sentence holds, whatever its part or subject, is more than two years from the customer's (a year by every day it can stand for); no four-digit number anywhere in the raw notes, date context or not, is within two years of the customer's birth year (Passport shows 20 May 1980, b. 1980, 1980–, an event year); and the notes state no age (aged 45, Age: 45, 45 years old). This guard is coarse on purpose: a full date two years and a day off, in a year within two of the customer's, is not recorded;
- no pattern match takes over 200 ms; else the notes are silent. Over 100 date mentions (birth and event counted together) the notes give no event, but these facts are still read. Notes the reader cut at its limit (`FIELD_TRUNCATED:ProfileNotes`, [Profile notes](extraction-and-normalization.md#profile-notes)) are read in their kept part, since nothing concludes.

What it does. The pair is decided by the rest of the policy as if the notes stated no birth date, with three additions: the DATE_OF_BIRTH evidence keeps its status (PROFILE_MISSING) and direction, so no DOB rule reads it, and carries the code as its detail and a note naming the place and the date read, for example 「名單附註（名單資料_7900001.txt:14 Profile 第 1 句）記載名單人物出生日期 1950-03-12，附註所載出生日期都與客戶出生日期 1980-05-20 相差逾 2 年；未自動判定，請覆核」; the code is among the pair's reason codes; and it is [strong counter-evidence](#direct-document-match) that blocks every automatic MATCH (both direct matches and the match weight's). **The reading that blocks is deliberately generous**: when in doubt it reads a birth date and blocks, because its only effect is PROBABLE_MATCH instead of MATCH. So a retracted or qualified statement that passes the reading blocks too, each line break of the notes may be a space or a sentence end (a statement that opens a line, wraps over at most four lines and may end at a break without a full stop is read, within 300 characters of its line start cut back to a whole token; [how](extraction-and-normalization.md#profile-notes)), 。！？； end a birth sentence too, a run of whitespace (a tab, an ideographic or no-break space) is one space since the reader compacts the notes, and, the accepted cost, a new line may split an appositive from its subject, so `His father,` / `Chang Wen-hua, was born in 1950.` holds the pair from MATCH on the father's date, and a day with a wrong ordinal suffix (`12st March 1950`) is still that date. So: plain, REVIEW on stage 3 (`NO_NON_PREREQUISITE_SUPPORT`, `NOTES_BIRTH_DATE_CONFLICT`, `NO_BILATERAL_DIRECT_IDENTIFIER`); beside an agreeing document or other HIGH or UNIQUE support, PROBABLE_MATCH on row 2 (`UNIQUE_IDENTIFIER_AGREEMENT` with the code), never MATCH; on cut notes, as plain; with one of three source-quality concerns and no gate rule (a suspect date of death: before a Profile birth date, or `AMBIGUOUS:Date of Death`; for a person subject, a Profile marked not deceased that holds a date of death; suspect national IDs while the document evidence is no conflict), REVIEW with `SOURCE_QUALITY_DOWNGRADE` and the code. An [advisory age hint](#implausible-age-at-a-dated-document-advisory) stays beside it. The explanation opens the 相符／衝突 sentence with the note and the code and names the conflict 名單附註所載出生日期; the 出生日期 row shows the code and the note. The [evidence score](scoring-rule.md#identity-score) gives it no points and the note `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT`. An agreeing notes date adds nothing.

Why it concludes nothing. On 2026-12-03 the user ruled that it concludes NO_MATCH as the gate's last rule. Three independent reviews (2026-12-03, 2026-12-04 twice) each constructed same-person pairs the rule closed, though every round narrowed it, at the end to a whitelist of sentence and label forms over the whole notes: a retraction or correction, a range or a hedge, a sentence giving the date to the father, a compatible date in fullwidth digits or as a 民國 date; then text after the vendor's review date, an unknown label, a capitalised word taken for a place; then a wife styled with her husband's full name (Mrs. …, She …), and a correction the TXT reader dropped before any rule saw it (a repeated notes heading, now kept; an erratum table, still not notes text, a [known reader limit](extraction-and-normalization.md#known-reader-limits) that can now only leave the block in place). A reader of free text could not be shown to see every way a note withdraws or re-attributes a date, so the requester withdrew the conclusion on 2026-12-04, toward REVIEW ([decisions](../decisions.md#identity-and-identification)); restoring it is the user's decision. The reviews' telling rows (a retraction, an interval, the wife's title, a hedge) are test rows in `NotesBirthTests`, REVIEW.

On the real-shape synthetic set it is recorded for 4 of 4 strangers and none of 10 same-person traps, every pair REVIEW ([measurement](../plan/poc-delivery-plan.md#real-shape-synthetic-set)), a logic check on chosen forms. Known limits: a vendor Profile that merges namesakes, where the far date is the other one's, or a wrong year in the narrative, blocks a direct document match the pair would otherwise have (PROBABLE_MATCH instead of MATCH); nothing else changes.

### Death before account opening

A person who died before the customer opened the account cannot be that customer. `HardConflictGate.DeathBeforeAccountOpening` (called by `IdentityDecisionPolicy.Decide`) records `DEATH_BEFORE_ACCOUNT_OPENING`, a recorded conflict as [`NATIVE_NAME_CONFLICT`](#native-script-name-conflict) is: by the user's decision of 2026-11-27 it is a note until real labelled Cases measure it, not a hard conflict, and never NO_MATCH. It is recorded when all of these hold:

- the screened subject is the customer (not a related party) and has an account-opening date (開戶日期, [extraction](extraction-and-normalization.md#file-layouts)); the record is a person;
- the Profile has a date of death (its 日期 rows), and every day it can stand for precedes every day the account-opening date can stand for (`HardConflictGate.Before`, as for [death before birth](#hard-conflict-gate): a missing month or day never orders, so a death in the opening year by year only is not recorded);
- no HIGH or UNIQUE support agrees (an agreeing document or full birth date outranks it), and no rule of the [hard conflict gate](#hard-conflict-gate), validated or pending, fires for the pair (`DEATH_BEFORE_CUSTOMER_BIRTH` then stands alone).

The Profile's deceased flag (已故?) without a date of death gives nothing: there is no date to order. No evidence group carries it; it is a reason code of the pair. In [stage 3](#stage-3-table) it rules out rows 3 and 4, so a pair that would be PROBABLE_MATCH on row 4 (a Profile DOB agreeing to the month) is REVIEW on row 5. The explanation opens the 相符／衝突 sentence with both dates and the code, for example 「名單記載死亡日期 2010-06-01，早於客戶開戶日期 2015-03-02；已故者不能開戶，可能是另一人，未自動判定，請覆核（DEATH_BEFORE_ACCOUNT_OPENING）。」, and names the conflict 名單死亡日期與開戶日期. The [evidence score](scoring-rule.md#identity-score) gives it no points and the note `SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING`.

Beside an agreeing document it is also read whatever HIGH or UNIQUE support agrees, as [strong counter-evidence](#direct-document-match) to the direct match. When it blocks it, the pair stays on row 2 (PROBABLE_MATCH) with the code among its reason codes, explained and capped as above.

On the real-shape synthetic set it is recorded for 2 of 2 strangers and none of 3 same-person traps; a NO_MATCH on it would decide 2 rightly and none wrongly ([measurement](../plan/poc-delivery-plan.md#real-shape-synthetic-set)), a logic check on chosen forms. Ways it can be wrong, were it a veto (not measured on real data): an account-opening date a system migration rewrote, or an account re-opened or inherited under the same customer number; a wrong date of death on the Profile. Whether it may conclude is an [open question](../plan/open-questions.md#data-and-source).

## Decision policy

```text
Hard conflict gate
    → NO_MATCH if validated without a downgrade; otherwise REVIEW

Approved direct document match, no hard conflict
    → MATCH

Direct name and birth match (TW, name not common), no hard conflict
    → MATCH

Direct document and birth match (the same document and full birth date, the name PARTIAL), no hard conflict
    → MATCH

Stage 3: other unique or sufficiently strong support
    → PROBABLE_MATCH / external REVIEW

Stage 3, a person against a Person record, the match weight past a threshold under its guards
    → MATCH (FS_WEIGHT_MATCH) or NO_MATCH (FS_WEIGHT_NO_MATCH)

Insufficient or conflicting evidence
    → REVIEW
```

The identity decision is MATCH, NO_MATCH, REVIEW or internal PROBABLE_MATCH ([decisions: identity and identification](../decisions.md#identity-and-identification)). Direct key evidence concludes first, then the stage 3 table and the match weight. The [scoring rule](scoring-rule.md)'s score never concludes (user, 2026-12-07): the explanation carries it as the complete account of the pair's evidence, beside this decision. The [match weight](#calibration-weight) is computed for every person subject against a Person record and is part of the identity result; at stage 3 it concludes MATCH or NO_MATCH under its guards at the thresholds of the parameter set in force (the default set: MATCH at 23.61 or above; no lower threshold, so by default it concludes no NO_MATCH). The identity decision gives the [combination matrix](pipeline-api-and-batch.md#combination-matrix)'s cell whatever the list type. The validated rules above and their downgrades are what stand against a wrong NO_MATCH, the costliest error; what they are not yet checked on is [open](../plan/open-questions.md#identity-policy).

### Direct document match

After the hard-conflict gate, `IdentityDecisionPolicy` applies the approved [B′ predicate](scoring-rule.md#candidate-match-condition-b) to a natural-person subject and a Person Profile. It identifies the same person as MATCH with `DIRECT_DOCUMENT_MATCH` and `UNIQUE_IDENTIFIER_AGREEMENT`, without a stage 3 row. The explanation names the agreement in document number, type and issuing country. MATCH settles identity, not disposition; Article 22 stays advisory. If B′ does not apply, the stage 3 table is unchanged.

- **A document agrees** only when [both documents are valid](extraction-and-normalization.md#documents) and their number, type and issuing country agree, and the type is [one issued to one natural person](extraction-and-normalization.md#documents) (`TW_NATIONAL_ID`, `PASSPORT`, `TW_RESIDENT_CERTIFICATE`). The direct match and the DOCUMENT evidence share the same checks. A masked, mistyped, placeholder (`P0000000`, `1234567`) or other invalid number gives neither UNIQUE support nor a document conflict. The same number under another type (a household card, an unknown or free-text type) is LOW support (`SAME_IDENTIFIER_NATURE_UNCONFIRMED`), which the stage 3 table counts as any LOW support (row 3 beside a full birth date, else row 5), never a direct match. A record with a suspect source (`HardConflictGate.SuspectSourceRecord`: a suspect date of death, an unparseable Profile field) does not block this rule; it blocks the [direct document and birth match](#direct-document-and-birth-match).
- **Strong counter-evidence blocks MATCH**, whatever the document's strength: `DEATH_BEFORE_ACCOUNT_OPENING`, `NOTES_BIRTH_DATE_CONFLICT` (both read here whatever the support of the agreeing fields), `NEWS_BIRTH_DATE_DIFFERENCE`, `NEWS_GENDER_DIFFERENCE`, `AGE_DIFFERENCE_AT_REPORT` and a Profile DOB fitting the calendar pattern (`DOB_CALENDAR_YEAR_PATTERN`, [birth-date tolerance](#birth-date-tolerance): uncertain, not agreement, and with a reissued number the birth date is the only brake; user, 2026-12-03), or any conflicting evidence group. The pair keeps the decision it would have without the direct match (stage 3) and carries the finding among its reason codes.
- **Not counter-evidence:** a romanisation variant, several Profile DOBs of which one agrees (`PROFILE_MULTIPLE_DOB`), several Profile documents of which one agrees, an unparseable Profile field and a stated age that cannot be compared (`AGE_NOT_COMPARABLE`); the pair stays MATCH.

### Direct document and birth match

The direct document match with its name condition relaxed ([decisions: identity and identification](../decisions.md#identity-and-identification), 2026-12-06, the requester's method). `DirectDocumentBirthMatch` is tried after the direct document match and the [direct name and birth match](#direct-name-and-birth-match), before stage 3 and the match weight. A natural-person subject against a Person Profile is MATCH with `DIRECT_DOCUMENT_BIRTH_MATCH` and `UNIQUE_IDENTIFIER_AGREEMENT`, without a stage 3 row, when all of these hold:

1. **Document.** The DOCUMENT evidence is UNIQUE support, the same check the direct document match makes (`DirectDocumentMatch.DocumentAgrees`): one valid document of the same number, type and issuing country on both sides, of a type issued to one natural person, and a number that is not a placeholder.
2. **Full birth date.** DATE_OF_BIRTH is EXACT HIGH support, and the birth dates as supplied are one full date on both sides with no birth-date finding, the condition the [direct name and birth match](#direct-name-and-birth-match) reads (`DirectNameBirthMatch.BirthAgrees`). A second Profile date (a 1 January sentinel such as 1900-01-01 or a date after the analysis date included), an unparseable customer date, a date to the year or month only, two dates within tolerance and a date fitting the calendar pattern all decline. So does a full date on **1 January**, the likely placeholder of a year-only value (the dates are equal, so it is on both sides): the name is not exact, so the date carries more. The product reads 1 January nowhere else (only the adversarial set's measurement reads it as a year); the direct name and birth match does not read it.
3. **The names relate.** The NAME evidence is EXACT, or PARTIAL with any detail but `NOT_COMPARABLE_CROSS_SCRIPT` (`ROMANIZATION_VARIANT`, or `NOT_IDENTICAL_AFTER_NORMALIZATION` whether SIMILAR or DISSIMILAR: a one-character slip in a three-character Han name is DISSIMILAR at Jaro-Winkler 0.82). A name missing on either side (`SUBJECT_MISSING`, `PROFILE_MISSING`) and names in no shared script decline. The name comparison never gives CONFLICT; a native-name conflict declines under 4.
4. **Nothing against the pair.** Everything that blocks the direct document match blocks this rule: no hard conflict, no `SOURCE_QUALITY_DOWNGRADE`, a Person record, no `MODEL_READ` Profile, no native-name conflict, no evidence group with a CONFLICT status or direction (a nationality or a news-stated value that differs included), and none of its strong counter-evidence (`DEATH_BEFORE_ACCOUNT_OPENING`, `NOTES_BIRTH_DATE_CONFLICT`, `NEWS_BIRTH_DATE_DIFFERENCE`, `NEWS_GENDER_DIFFERENCE`, `AGE_DIFFERENCE_AT_REPORT`, `DOB_CALENDAR_YEAR_PATTERN`). Opposite genders are the gate's `GENDER_CONFLICT` and never reach the rule. Beyond the direct document match, the record must not be suspect at all (`HardConflictGate.SuspectSourceRecord`: a suspect date of death, a sentinel or unparseable Profile value other than an absent one), which the direct document match does not read.
5. **The direct document match did not conclude.** It comes first and keeps its code. Its declines, and what this rule does with each: no agreeing document (declines, 1); the name neither EXACT nor a romanisation variant (**relaxed**: the one condition this rule changes, to 3); any reason under 4 (declines); a legal-person subject (declines). With an EXACT name the direct document match has always concluded already, or declined for a reason under 4, so this rule concludes only names that are PARTIAL.

A birth date that agrees to the month or year only, with the same document and a PARTIAL name, stays row 2 (`UNIQUE_IDENTIFIER_AGREEMENT`, PROBABLE_MATCH). The DOCUMENT evidence's note names the document that agrees by type and issuing country (`證件類型 PASSPORT（發證國 TW）號碼相符`, never the number); the explanation's conclusion says the document, the full birth date and that the name differs, with the NAME evidence's detail; the hit summary gives the document and the birth date as the decisive evidence. In the contrast (`wouldChangeIf`), an agreeing document under which this rule would hold, where the direct document match would not, says this rule's MATCH. The contrast assumes an agreeing document only of the customer's own type, so a customer holding a document of a type not issued to one person (a company registration, a household card) gets no "document agrees" line.

**Why it is safe enough.** Another holder of the same document number (a reissued or recycled passport) passes only if the full birth date also agrees. On the suite's adversarial set the recycled-number kinds give the Profile no birth date (`RECYCLED_BARE`), the year only (`RECYCLED_SAME_YEAR`) or a differing date with the opposite gender (`RECYCLED_WITH_DOB_GENDER`): the rule holds on none of them, even tried before the direct document match. The measurement and its limits: [plan](../plan/poc-delivery-plan.md#direct-document-and-birth-match-measured).

**What it cannot tell apart** (known limits, not fixed; [open questions](../plan/open-questions.md#identity-policy)):

- **A document number proves the document, not its holder.** A list record of another person carrying the same document number and the same full birth date passes: a twin's or other relative's record into which the customer's document was copied, or a recycled number whose new holder shares the birth date.
- **Several documents of one type.** A Profile listing several documents of the customer's type, one agreeing and the others different, passes: renewals look the same.
- **An estimated birth date written as a full date.** Only 1 January is read as a placeholder; a vendor's default on another day (1 July, for instance) delivered as an ordinary full date is not recognisable.

The generated sets contain none of these, so no count on them bounds these errors.

### Direct name and birth match

When the direct document match does not apply, `IdentityDecisionPolicy` tries `DirectNameBirthMatch` before stage 3. It runs after the hard-conflict gate, its NO_MATCH exclusions and the source-quality checks. It applies to a natural-person subject and a Person Profile and identifies the same person without a document ([decisions: identity and identification](../decisions.md#identity-and-identification), user 2026-12-02). A pair is MATCH with `DIRECT_NAME_BIRTH_MATCH` and no stage 3 row when all of these hold:

The rule is per country. Nothing in it names a country: the customer's one nationality selects a name statistics profile, and the rule applies only when such a profile exists and the Profile's citizenship includes that country. **TW is the only country with statistics.** A customer of any other nationality, or with more than one, is outside the rule and stays REVIEW on name and birth date. For TW the conditions read as follows.

1. **Name.** Which names qualify and when two agree is the country profile's (`Qualifies`, `Agree`). For TW, a name qualifies only as written in contiguous Han ideographs (the unified ideographs, Extension A, the compatibility ideographs, those NFKC leaves as they are such as 﨑 included, and the supplementary ideographic planes; the same test, `CjkText.IsHanIdeograph`, says whether a native name is complete): any whitespace (full-width too), separator, punctuation, mask, symbol (the Yijing hexagrams beside Extension A among them) or other script disqualifies it, and so does a name that names nobody (王某某) or leaves no comparison key. A customer name and a Profile name (primary or alias) agree when their variant-folded keys are equal in order; the same characters in another order (「華 阮彥」 against 「阮彥 華」, a surname moved to either end) are another name. Romanised agreement, `ROMANIZATION_VARIANT`, cross-script and any PARTIAL do not count.
2. **Birth date, as supplied.** The customer's birth date is precise to the day. The Profile's birth dates as supplied, before unreal or future dates are dropped, are exactly one distinct date, to the day, and it is the same date (the same date supplied twice is one date). It does not apply with two or more distinct Profile dates (even if one agrees, or the other is a sentinel such as 1900-01-01 or a date after the analysis date), a partial date on either side, or any birth-date finding on either side (unparseable, sentinel, after the analysis date: `UNPARSEABLE:出生日期`, `UNPARSEABLE:Date of Birth`, `DATE_AFTER_ANALYSIS_DATE:dateOfBirth` / `datesOfBirth`).
3. **Gender** is present on both sides and the same. Opposite genders are the gate's `GENDER_CONFLICT`.
4. **Nationality.** The customer's only nationality is TW, and the Profile's citizenship includes TW. An ambiguous or unparseable country value on either side (`AMBIGUOUS:國籍 2`, `AMBIGUOUS:Citizenship`, `UNPARSEABLE:…`) keeps the pair out, and so does a supplied value that maps to no country, wholly or in part, even without a reader finding (`TW / MarsRepublic`); a placeholder (`-`) is no value. Taiwan's statistics describe its household registration only, so they speak for Taiwanese names alone.
5. **The name is not common** (below).
6. **Nothing against it.** Whatever blocks the [direct document match](#direct-document-match) blocks this rule too (`DirectDocumentMatch.NothingAgainst` and its strong counter-evidence). A DOCUMENT conflict or an uncertain document (both sides hold a comparable document and they differ, or the Profile shares the number elsewhere) also leaves the pair to the existing handling.

If 1 to 4 and 6 hold but the name is common, the pair gets whatever decision the earlier rules and stage 3 give, plus `COMMON_NAME_NO_DIRECT_MATCH` among its reason codes, so the explanation says why it stayed undecided. A pair this rule applies to and refuses, for the name or any other of its conditions, is never concluded MATCH by the match weight ([calibration weight](#calibration-weight)). Reason codes are bare catalog codes (stored so in `hit_reason`, found by equality); the numbers used are the NAME evidence's note, shown in the explanation and the JSON: `依 TW 姓名統計，讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 4,094 人計），估計同名同姓 43.2 人，上限 100`. The explanation's conclusion names the agreeing name, birth date, gender and nationality with that note, and the hit summary gives the birth date as the decisive evidence. A MATCH by this rule leaves the Case as a document MATCH does: the pair result, priority and advisory Article 22 output are the same, and humans dispose.

**What would change it.** Where the birth dates do not already agree in full, the contrast (`wouldChangeIf`, DATE_OF_BIRTH / AGREE) re-runs the whole identity decision (`Decide`, under the numbers in force: the stage 1 checks, the direct matches and stage 3) on the pair as supplied with an agreeing full date. A customer with a full date gives it to the Profile, which then holds that date alone; else the customer is given the Profile's one full date, the Profile's other dates kept; else both sides are given the first day of the year (and month) one side gives, or any real date. It reports that result, with its row and first code, only when it differs from the present decision. So it is MATCH with `DIRECT_NAME_BIRTH_MATCH` exactly where `Decide` concludes it once that date is supplied: for a Profile or customer without a birth date, a customer with a year only, both without, or two full dates within tolerance; not for a Profile holding a second, partial date, nor where a stage 1 check (a role taken too young, an age stated in the news) would stop the pair. The document assumptions and the conflicting birth date are worked out as before (stage 3 re-run, the direct document match, the stage 1 conflict rules).

**Common-name estimate.** It is kept in four layers, each in its own place:

- **Structure:** `NameStatistics/NameFrequencyProfile` holds what a country's statistics are. That is the country code, which names qualify and when two agree, every plausible reading of a full name as surname and given part, how a surname and a given part join into the full name its full-name table lists (the country's own order), the table rows and their population, and which table holds a given part of which length. The TW profile is in `NameFrequencyProfiles`.
- **Registry:** `NameFrequencyPolicy` is the registry of countries, each with its settings.
- **Arithmetic:** `NameFrequency.Estimate` is the same arithmetic for every country.
- **Business rule:** `DirectNameBirthMatch` asks the registry for the customer's country.
- **Volatile parameters:** configuration supplies them, per country:
  - `NameFrequency:<CC>:DependenceFactor`, a number in 1..1000 (TW default 5);
  - `NameFrequency:<CC>:MaxNamesakes`, a whole number in 1..1000000 (TW default 100).

The configuration is read in `Api/NameFrequencyConfiguration.cs` and passed, as a value, through `CaseService` and `CaseAnalyzer.Analyze` to `IdentityDecisionPolicy.Decide`, the path the stage readers take. The country code matches in any case (`tw` is TW). A value outside its range (or a fraction for MaxNamesakes), a country without a profile, any other key under `NameFrequency:<CC>`, a value set directly on `NameFrequency` or `NameFrequency:<CC>`, or a number given as a section (a JSON array or object, or a sub-key such as `NameFrequency__TW__MaxNamesakes__value`) stops the start with a message naming the key and the range, so a mistyped key never leaves the defaults silently in force. Both numbers are read alike, in the invariant culture, digits only (and a decimal point for the factor), with no sign, spaces or exponent. The limit is a whole number: the estimate, rounded to one decimal, is common when it exceeds it, and both show as compared. The numbers in force show in the NAME evidence's note (the limit) and in the revision's [lineage](pipeline-api-and-batch.md#lineage-and-quality) (country, statistics file, factor, limit).

A new country needs:

- a profile;
- a data file of rows `kind TAB gender TAB name TAB holders` (kinds `SURNAME`, `FULL` and the given-name kinds the profile names), with its entry in `THIRD-PARTY-NOTICES.md` and its licence;
- its two numbers in configuration, or their defaults on the profile entry.

`DirectNameBirthMatch` and the arithmetic do not change. A unit test registers an invented test-only country (Latin names, given names first and surname last, a five-row table) and reaches MATCH and a common name through the same code path, its full-name table found in its own order. A name outside a table is described as outside that table's size (`在前 100 名外` for the TW top-100 tables, the number of rows a country's data file publishes).

For TW, the data is the published top-100 tables of 內政部戶政司《全國姓名統計分析》 (2023-10, reference date 2023-06-30; `Data/tw-name-statistics.txt`, [notices](../../THIRD-PARTY-NOTICES.md)). The tables are: every surname's holders (the top 100 kept), the top 100 two-character given names per gender, the top 100 one-character given names per gender, and the top 100 full names per gender (100th: 908 male, 1,325 female). Table keys are folded as the name comparison folds them; table rows that fold to one key are one name and their holders add up (鍾 152,552 + 鐘 28,759 = 181,311). For a qualifying full name and a gender:

- the readings (surname, given part) are exhaustive: a surname of one or two characters starting at any position, the given part every character after it (at least one), the surname first. So a compound surname (歐陽淑芬) and married names with one or more surnames in front (阮陳淑芬, 歐陽陳怡君, 阮歐陽淑芬) are also read at their own surname, and every ending of two characters or more is a reading's full name. Adding readings can only raise the largest estimate or add a full-table hit: of the 700 table names, each under both genders, none changed outcome against the earlier three readings (600 cannot be estimated, one character; 800 unchanged). A known cost of the guard: an uncommon name whose second-to-last character is a common surname is read with that surname and a one-character given name, and refused. 阮林澄 (female) is estimated at 林＋澄 = 5 × 1,947,520 × 824 / 23,373,283 = 343.3 and stays undecided, though 阮＋林澄 alone would not be common. The reading cannot be ruled out, because a married name puts the husband's surname in front of the person's own: 阮林澄 is also how a woman born 林澄 who married a 阮 is written, and 林澄 is common. So the guard keeps it;
- a name with no reading (one character), or an unknown gender, is common (it cannot be estimated: `姓名無法分出姓與名，無法估計`);
- the name is common when the whole name, or any reading's surname and given part joined in the profile's order (TW: surname first), is in the gender's full-name table (阮陳淑芬 and 歐陽陳淑芬: 陳淑芬 is in the female table);
- per reading, S is the holders of the surname, or the surname table's 100th row (15,329) when it is not listed, and g the holders of the given part: one character from the single-name table (100th: 324 male, 824 female), longer from the given-name table (100th: 4,094 male, 8,002 female), each for the gender, or that table's 100th row when it is not listed;
- per reading, estimate = DependenceFactor × S × g / Population, with Population = 23,373,283 and the TW defaults DependenceFactor = 5 and MaxNamesakes = 100, rounded to one decimal; the rounded number is the one shown and compared. The largest over the readings decides and the note names that reading (范姜家豪: 姜＋家豪 102.4 over 范＋姜家豪 69.4 and 范姜＋家豪 46.0). The name is common when it exceeds MaxNamesakes (杜承恩 100.0 is not; 傅志成 100.1 is).

With several agreeing names, the most common one decides, and a name in the full-name table counts as the most common: this rule never calls such a name uncommon. The match weight chooses differently on purpose, each choice the cautious one for its use ([calibration weight](#calibration-weight)).

**Why these numbers.**

- **The factor.** Against the published full names, surname share × given-name holders underestimates by a factor with median 2.6 (male) and 1.0 (female), up to 8.1. Surnames and given names are not independent, so the estimate is multiplied by 5.
- **The risk.** Among people who share a full name, the birth date is one of roughly 10,000 equally likely days, once cohort concentration and the 1/2 of "one of two" are counted. So about N/10,000 of such MATCHes name the wrong person, where N is the number of namesakes. At the limit of 100 that is about 1% at worst.
- **Who it reaches.** With these constants, for a given name outside the tables, the rule can apply to people whose surname is outside about the top 41 (male, 15% of the population) or the top 54 (female, 10%). A limit of 500 (about 5% at worst) would reach about 47% and 31%.
- **Whose choice.** The limit of 100 is decided from the statistics of the generated worlds (2026-12-06): the closest different person the guard could have let through was estimated at 236, and by a factor-of-two margin, the requester's method, the limit may not exceed 118 ([decisions](../decisions.md#identity-and-identification)). The factor of 5 is the requester's and awaits the user ([open questions](../plan/open-questions.md#identity-policy)). That the rule is per country is the user's ruling (2026-12-02). Only TW has statistics, so every other nationality stays REVIEW.

On the synthetic sets the rule concludes no MATCH, because their names are common. It records `COMMON_NAME_NO_DIRECT_MATCH` on 17 end-to-end pairs and 70 adversarial ones ([scoring rule](scoring-rule.md#name-and-full-birth-date-without-a-document-opened-on-name-frequency-not-on-the-synthetic-sets)).

### Support strength

Proposed, pending GC-06/GC-07 calibration. Levels follow the chance of an accidental agreement (u): rarer agreement, higher level.

| Group | Comparison | Strength | Rough u |
|---|---|---|---|
| DOCUMENT | comparable document key, EXACT, a type issued to one natural person | UNIQUE | ≈ 0 |
| DOCUMENT | comparable document key, EXACT, any other type (`SAME_IDENTIFIER_NATURE_UNCONFIRMED`) | LOW | |
| DATE_OF_BIRTH | DAY precision on both sides, EXACT | HIGH | ≈ 1/22,000 |
| DATE_OF_BIRTH | MONTH precision agrees | MEDIUM | ≈ 1/700 |
| DATE_OF_BIRTH | YEAR only agrees | LOW | ≈ 1/60 |
| DATE_OF_BIRTH | not equal, within two years (`DOB_AGREES_WITHIN_TOLERANCE`) | LOW | ≈ 1/9 for a five-year window of births over some 45 years (not measured) |
| ADDRESS | same period, house-number level | MEDIUM | |
| ADDRESS | same period, district level only | LOW | |
| EMPLOYMENT, COMPANY_ASSOCIATION, RELATIONSHIP | explicit, same period | MEDIUM | |
| OTHER_IDENTIFIER | EXACT, nature unconfirmed | LOW | |
| NAME, NATIONALITY, GENDER | any | none: hit prerequisite | |

Age compatibility and temporal plausibility have no strength: they are not support.

### Stage 3 table

Applied when no hard conflict fired and no direct match (document, name and birth, or document and birth) concluded MATCH. The first matching row wins. The table must reproduce every validated [Golden Case](../plan/poc-delivery-plan.md#golden-cases); a row that breaks one is wrong, not the case.

| # | Condition | Decision | Reason code |
|---|---|---|---|
| 1 | a `CONFLICT` in DOCUMENT; or, without UNIQUE support, the advisory `AGE_IMPLAUSIBLE_AT_DOCUMENT` (TEMPORAL_ROLE), `AGE_DIFFERENCE_AT_REPORT` or a `CONFLICT` in STATED_BIRTH_DATE (a DATE_OF_BIRTH conflict never reaches stage 3: it is the stage 1 rule) | REVIEW | the conflict's code, the first of `DOCUMENT_IDENTITY_CONFLICT`, `AGE_IMPLAUSIBLE_AT_DOCUMENT`, `AGE_DIFFERENCE_AT_REPORT`, `NEWS_BIRTH_DATE_DIFFERENCE` |
| 2 | UNIQUE support | PROBABLE_MATCH | `UNIQUE_IDENTIFIER_AGREEMENT` |
| 3 | HIGH support plus at least one other non-prerequisite support, and no STATED_GENDER conflict or `NATIVE_NAME_CONFLICT` | PROBABLE_MATCH | `STRONG_SUPPORT_COMBINATION` |
| 4 | every hit prerequisite is EXACT (name after normalization and disclosed relaxations, without `NATIVE_NAME_CONFLICT`; gender, nationality), DATE_OF_BIRTH is support at the finest precision both sides allow, and no DOCUMENT or EMPLOYMENT value is CONFLICT or UNCERTAIN other than `NOT_COMPARABLE` and `SAME_ORGANIZATION_POSSIBLE_PERIOD` | PROBABLE_MATCH | `CONSISTENT_AT_AVAILABLE_PRECISION` |
| 5 | at least one non-prerequisite support | REVIEW | `PARTIAL_SUPPORT_ONLY` |
| 6 | none | REVIEW | `NO_NON_PREREQUISITE_SUPPORT` |

- Row 4 uses the prerequisites as preconditions, not as support: they never raise a pair on their own (row 6 still applies when nothing else agrees).
- Address and other location differences are weak ([comparison rules](#comparison-rules)); they never trigger row 1 and never block row 4.
- Employment is never a conflict (a different employer is not evidence against identity), so it never triggers row 1; an uncertain employment blocks row 4 except `NOT_COMPARABLE` and `SAME_ORGANIZATION_POSSIBLE_PERIOD`.
- A DOB agreement recorded as `PROFILE_MULTIPLE_DOB` is not support, so it does not satisfy row 4.
- Agreement within tolerance (`DOB_AGREES_WITHIN_TOLERANCE`, LOW) satisfies row 4 like a birth year agreeing, and is a support for row 5; it is never the HIGH support row 3 needs.
- Opposite genders in the Profile's own field never reach stage 3: the gate's [`GENDER_CONFLICT`](#opposite-genders) closes or downgrades them. A gender in attached news that differs from the customer's rules out rows 3 and 4; the pair falls to row 5 or 6 and `NEWS_GENDER_DIFFERENCE` is recorded alongside ([birth date and gender stated in a source](#birth-date-and-gender-stated-in-a-source)).
- Romanised names that agree over Chinese-character names that differ ([native-script name conflict](#native-script-name-conflict)) rule out rows 3 and 4 the same way, with `NATIVE_NAME_CONFLICT` recorded alongside; with UNIQUE support the pair stays row 2 and the code is recorded beside it. So does a Profile date of death before the customer's account opening ([`DEATH_BEFORE_ACCOUNT_OPENING`](#death-before-account-opening)). A far birth date the Profile notes state ([`NOTES_BIRTH_DATE_CONFLICT`](#birth-date-stated-in-the-profile-notes)) is a review note beside whatever row the pair takes; beside UNIQUE support it keeps the pair on row 2.
- A document number outranks what news states next to a name: with UNIQUE support, a stated-age or news birth date conflict does not make row 1; the pair is row 2 and the conflict's code is recorded alongside. A conflict in the Profile's own DOCUMENT still comes first.
- `NO_BILATERAL_DIRECT_IDENTIFIER` is recorded alongside whenever it applies.
- Review priority follows the row: 2, 3 and 4 first, then 5, then 1 and 6.
- After the row is found, the [match weight](#calibration-weight) may conclude: MATCH (`FS_WEIGHT_MATCH` first, the row's codes after it, no row) or NO_MATCH (`FS_WEIGHT_NO_MATCH` first, the row kept). Without a threshold in the parameter set the row's decision stands; so it does where the one-document guard closes the NO_MATCH (`FS_WEIGHT_NEGATIVES_ONE_DOCUMENT` after the row's codes).

Golden Case check:

| Case | Evidence | Row | Result | Expected |
|---|---|---|---|---|
| GC-01 | impossible age at an explicitly attributed role | stage 1 | NO_MATCH | NO_MATCH |
| GC-02 | exact name and nationality only | 6 | REVIEW | REVIEW |
| GC-03 | normalized name, gender, nationality agree; birth year agrees, Profile has year only; cross-country address | 4 | PROBABLE_MATCH | PROBABLE_MATCH / REVIEW |
| GC-11 | name, gender, nationality agree; one of two Profile birth years agrees; Profile has no document, employment or address | 4 | PROBABLE_MATCH | PROBABLE_MATCH / REVIEW |
| GC-12 | related party: name and nationality agree, gender missing; Profile has no DOB; nothing else comparable | 6 | REVIEW | REVIEW |

The birth-date tolerance decides no Golden Case: GC-01 is the impossible-age veto, GC-03 and GC-11 agree on the birth year, GC-02 and GC-12 have no Profile DOB. Two augmented cases sit on its boundary ([augmented cases](../plan/poc-delivery-plan.md#augmented-cases)): AUG-02-02 (a year more than two years off) is stage 1 NO_MATCH `DOB_CONFLICT`, and AUG-11-05 (a full Profile DOB under two years from the customer's) is row 4 `DOB_AGREES_WITHIN_TOLERANCE`.

Row 4 makes common names with a shared birth year, or a birth date within two years, PROBABLE_MATCH. That only raises review priority; GC-07 (highly similar, final NO_MATCH) will show whether it needs narrowing.

### Calibration weight

The match weight (`Identity/FellegiSunter.cs`) is the Fellegi-Sunter sum over the pair's compared evidence groups: each group gives one **level**, and the level weighs log₂(m/u), where m is the share of same persons at that level and u the share of different persons at it by chance, computed as log₂ m − log₂ u so that it stays finite for every m and u in (0, 1). One term a **fact**, so one fact is never counted twice (below). It is a sum of log ratios in bits, never a probability, and is never shown or described as one. It is computed for every natural-person subject against a Person record, whatever decides the pair, and is part of the identity result (`matchWeight`: the parameter version, the total and every term's level, m, u, weight, u source and the group it restates); entity subjects and non-Person records carry none. The decision rules below read it at stage 3 only. The user's ruling of 2026-12-03 that puts it there, and the limit of its parameters, are in [decisions: identity and identification](../decisions.md#identity-and-identification).

**Levels** (the definition is code; every number is in the parameter set):

| Group | Levels | No term |
|---|---|---|
| NAME | `EXACT`; `PARTIAL_READING` (`ROMANIZATION_VARIANT`); `PARTIAL_NEAR` (not identical, lowest edit distance between the names' keys sharing a script at most `nearNameEditDistance`, default 1, `NameComparison.LowestEditDistance`); `PARTIAL_FAR` (farther); `NATIVE_CONFLICT` (`NATIVE_NAME_CONFLICT`, which outranks the status) | `NOT_COMPARABLE_CROSS_SCRIPT`, missing |
| GENDER, NATIONALITY | `EXACT`; `DIFFERENT` (CONFLICT, or PARTIAL) | missing, uncertain |
| DATE_OF_BIRTH (support only) | `DAY` (HIGH), `MONTH` (MEDIUM), `YEAR` (LOW), `WITHIN_TOLERANCE` (`DOB_AGREES_WITHIN_TOLERANCE`) | a conflict (the gate's), the calendar pattern, `PROFILE_MULTIPLE_DOB`, missing |
| DOCUMENT | `AGREES` (support), `DIFFERENT` (conflict) | uncertain, not comparable, missing |
| STATED_GENDER, STATED_AGE | `AGREES` (EXACT), `DIFFERENT` (CONFLICT) | uncertain (the Profile's own field already agrees), missing |
| STATED_BIRTH_DATE | `AGREES` (support), `DIFFERENT` (conflict) | neutral (the Profile's own DOB agrees, ambiguous, a page within tolerance) |
| TEMPORAL_ROLE | `AGE_IMPLAUSIBLE` (the advisory `AGE_IMPLAUSIBLE_AT_DOCUMENT`) | anything else |
| OTHER_IDENTIFIER, EMPLOYMENT, RELATIONSHIP, COMPANY_ASSOCIATION, ADDRESS, ENTITY_IDENTIFIER | `SUPPORT_LOW`, `SUPPORT_MEDIUM`, `SUPPORT_HIGH`, `SUPPORT_UNIQUE` | not support |

A level key is `GROUP:LEVEL` (`NAME:PARTIAL_FAR`, `DATE_OF_BIRTH:DAY`); `FellegiSunter.AllLevels` lists all 46: 22 named in the table and 4 for each of the 6 support groups. A level the parameter set does not give weighs 0 and is listed with m and u null (unweighted), never guessed, with one exception: **a far name never counts less against than a near one.** Where the set gives `NAME:PARTIAL_FAR` nothing and `NAME:PARTIAL_NEAR` weighs against (m below u), a far name takes the near name's m, u and weight, and its term names `NAME:PARTIAL_NEAR` in `parametersFrom` (`farNameTakesNearWeight`, default true). The trained default needs it: no same person had a far name, so `PARTIAL_FAR` was not retained, while `PARTIAL_NEAR` weighs −2.35.

**One term a fact.** Two facts can each be stated by more than one group, and which groups restate which fact is structure in code (`FellegiSunter.RestatementFamilies`): gender (GENDER, STATED_GENDER) and birth (DATE_OF_BIRTH, STATED_BIRTH_DATE, STATED_AGE). The set's `facts` give each family's order of precedence; it must hold exactly these two families, each with all of its groups and no other, the structured group first, so the only freedom is the order of the stated groups (by default STATED_BIRTH_DATE before STATED_AGE). Within a fact the first group in that order that gives a level key stands for the fact, whether or not the set weighs that level, and every other group of the fact gives no term: where the structured group (GENDER, DATE_OF_BIRTH) gives a level the stated groups give none. A level that gives no term is still listed, with weight 0, m and u null and `restates` naming the group that stands for its fact (`STATED_GENDER:AGREES` restates `GENDER`). The weight and the rules' count of informative negative terms both read the terms, so both count facts.

**Several Profile birth dates.** Agreeing with any one of k Profile DOBs is k times as likely by chance, so for k ≥ 2 a DATE_OF_BIRTH level's u is k·u (`severalDatesFactor`, default true), capped at `severalDatesUBound` (default 1 − 10⁻⁶) so that the chance never reaches 1. The cap only caps: the u used is max(u, min(k·u, cap)), never below the set's u, so no cap makes an agreement weigh more. With one date (k = 1) the set's u is used exactly. Two Profile dates close together, one agreeing, give such a level and block neither rule: only `PROFILE_MULTIPLE_DOB` or scattered dates make the birth date uncertain (below), and the factor k covers the rest. **The name's u from population statistics:** where the [direct name and birth match](#direct-name-and-birth-match)'s statistics apply to the pair (the customer's one nationality has name statistics and the Profile holds it, an agreeing name of the counted form, a gender), `NAME:EXACT` takes as u the largest namesake estimate among the agreeing names (at least one) over the population the tables count, and its term names the source `NAME_STATISTICS:<country>`; elsewhere it takes the set's u. That differs on purpose from the direct match's choice (a name in the full-name table counts as the most common there, though its own estimate may be small): each is the cautious one for its use, so the exact-name term is never larger than the commonest agreeing name allows. The parameter set's `nameFrequencyAsU` (default true) turns this off, so a trained set states what it was trained with. `FellegiSunter.NameFrequencyU` gives the u and its source.

**The parameter set** (`FellegiSunterParameters`, JSON) is the one home of every number and policy list the weight and its two rules read; the logic reads them from it. The embedded default is `fs-synthetic-2-t1` (`Identity/Data/fs-synthetic-2-t1.json`): the trained set `fs-synthetic-2` (`tools/Aml.MatchEval/fs-synthetic-2.json`; how it was trained and what it shows: [FS-SYNTHETIC-2](../../tools/Aml.MatchEval/FS-SYNTHETIC-2.md)) with the upper threshold set, and nothing else changed, which a test keeps so in content (line endings follow the checkout). A set with a threshold is a different set from the trained table alone, so it has its own version; `fs-synthetic-2`, the default without thresholds until 2026-12-06, stays the name stored revisions carry. It weighs 12 of the 46 levels.

**The thresholds** are derived from the statistics of the existing data ([decisions: identity and identification](../decisions.md#identity-and-identification)) by the requester's rule: one bit beyond the worst wrong pair seen in any measured set, the training set included (a weight is log₂ of a likelihood ratio, so one bit is a factor of two). The highest weight of a different person the weight could conclude was 22.61, the lowest of a same person −6.07, giving 23.61 and −7.07. **In force in the default set: `matchAtOrAbove` 23.61 only; `noMatchAtOrBelow` is null** (why, below). They are parameters, not code: a bank's file sets either, or turns a side off with null. The measurement, and what it does not show, is in the [plan](../plan/poc-delivery-plan.md#match-weight-thresholds); they are to be derived again when labelled real pairs exist.

**Evidence sources.** Evidence read from a text names the documents it rests on (`Evidence.Sources`, `sources` in the JSON, an array of ids; null and left out for evidence not read from a text): `STATED_GENDER`, `STATED_AGE` and `STATED_BIRTH_DATE`, and the advisory `AGE_IMPLAUSIBLE_AT_DOCUMENT` on `TEMPORAL_ROLE`. A source is named by the id the explanation lists it by (`NewsItem.SourceId`, never blank): an attached item's document id when it is not empty or white space, else `<key>#news` for the Profile's first item and `<key>#news-<n>` for the n-th; a received page's page id (its attached text carries the page id as document id); the Profile notes `<key>#notes`. The sources are the documents stating the value the outcome rests on:

| Evidence | Sources |
|---|---|
| `STATED_GENDER` (only one gender read across the items) | every item stating that gender |
| `STATED_BIRTH_DATE` agreeing (`NEWS_BIRTH_DATE_AGREES`) | the items stating a date that agrees with the customer's |
| `STATED_BIRTH_DATE` differing (`NEWS_BIRTH_DATE_DIFFERENCE`, `PAGE_BIRTH_DATE_WITHIN_TOLERANCE`) | the items stating a date that does not agree |
| `STATED_BIRTH_DATE` ambiguous, or the customer without a birth date | every item stating a date |
| `STATED_AGE` | the items with an age of the outcome that stands: a far age for `AGE_DIFFERENCE_AT_REPORT`, a compatible one for `AGE_COMPATIBLE_AT_REPORT`, else one not comparable |
| `TEMPORAL_ROLE` `AGE_IMPLAUSIBLE_AT_DOCUMENT` | the item the hint read, or the notes |

**The one-document guard** (`FS_WEIGHT_NEGATIVES_ONE_DOCUMENT`, the requester's guard; `IdentityDecisionPolicy.NegativesRestOnOneDocument`). It guards a supplied set that sets a lower threshold; the default sets none (below). Under the trained table the only level combinations that reach −7.07 are a partial name (`NAME:PARTIAL_NEAR`, or `NAME:PARTIAL_FAR` taking its weight, −2.35) with `STATED_GENDER:DIFFERENT` and one of `STATED_AGE:DIFFERENT` or `STATED_BIRTH_DATE:DIFFERENT`. One article about a namesake, attached to the Profile, can state both a gender and an age or birth date, and one misattributed document is one piece of evidence, not two (−7.925 in the second model family's pair). So the weight's NO_MATCH is closed when the informative negative facts beside the name all rest on one document: every one of them is read from a text (a `STATED_*` group, or evidence that names its sources) and one document is a source of every one of them, or one of them names no source. The name is left out: it is what puts the article and the Profile side by side, and alone never concludes. It is open when a negative fact comes from a structured field other than the name (a nationality, or a document under a set that weighs it), or when no single document supplies all the text-read negatives:

| Informative negatives beside the name, with their sources | Guard |
|---|---|
| gender difference and birth-date difference, both stated by item 2 only | closed |
| gender difference stated by item 1, birth-date difference by item 2 | open |
| gender difference stated by items 1 and 2, birth-date difference by item 2 only | closed: item 2 alone supplies both |
| one stated difference (reaching the threshold only under a supplied set) | closed |
| a structured negative (`NATIONALITY:DIFFERENT`) beside one stated difference | open |
| a stated difference from an attached item and one from a received page (not reachable in one pair today: a page pair has the page alone) | open |
| a text-read negative without sources, or with a blank one | closed |

Where it closes a pair the weight's other NO_MATCH conditions accepted, the stage 3 row decides as without a lower threshold and `FS_WEIGHT_NEGATIVES_ONE_DOCUMENT` is added after the row's codes; it is added only where it changed the outcome. The contrast applies the same guard. A pair of received-page persons has one text, so the guard closes every NO_MATCH by the weight that rests on the page's stated values.

**Why the default sets no lower threshold** (the requester's withholding of −7.07, [decisions](../decisions.md#identity-and-identification)):

- With the one-document guard it concluded none of the measured pairs: every pair reaching −7.07 rested on one document, so the guard closed all of them ([plan](../plan/poc-delivery-plan.md#match-weight-thresholds)). It would add no decided pair.
- A document id is not an origin. Excerpts or an update of one report, or two reports about the same namesake, split the stated facts across ids and pass the guard, and a news item carries nothing that tells a copy from an independent report (no content hash, story id or similarity).
- A stated age conflict takes precedence over a compatible age in another item, so a wrong gender in one item with a compatible age, and a far age only in another, reach the threshold as two documents.

To set it, the product would need an origin for a news item (at least a content hash of the folded text, and a way to group near-copies) and a rule that the stated values are attributed to the Profile's person rather than a namesake ([open questions](../plan/open-questions.md#technology-governance)). A supplied set may set `noMatchAtOrBelow`; it then concludes behind the guard at the bank's own risk.

**The weight never concludes MATCH on a pair the [direct name and birth match](#direct-name-and-birth-match) refused.** Without this guard an exact Chinese name whose u comes from the name statistics, the full birth date to the day (+6.49) and the gender (+0.21) reach 23.61 up to about 149 estimated namesakes (阮彥澄, 43.2 namesakes: 25.39), so the weight would raise the rule's common-name limit of 100, make a configured lower limit ineffective, and conclude pairs the rule refuses for its other conditions. The rule applies to a pair when the customer supplies a full birth date that is kept and the Profile supplies that date among its own, and a name agrees (the NAME evidence EXACT, or a name the statistics describe agreeing as written); `DirectNameBirthMatch.Read` returns its verdict, and `IdentityDecisionPolicy.Decide` reads it. Where it applies and does not give MATCH, the weight's MATCH side is closed and the stage 3 row decides as it would without thresholds. Each refusal closes it:

| The rule refuses because | Closes the weight's MATCH | Said by |
|---|---|---|
| the name is common at the configured limit, or cannot be estimated | yes: the limit is the rule's, decided at 100 ([decisions](../decisions.md#identity-and-identification)) | `COMMON_NAME_NO_DIRECT_MATCH` (always among the codes) |
| a birth-date finding on either side (a customer `UNPARSEABLE:出生日期`, a dropped Profile date such as one after the analysis date) | yes: the rule needs the dates as supplied, unquestioned | `DIRECT_NAME_BIRTH_NOT_MET` |
| the Profile supplies another date beside the agreeing one (a second full date, a year, a sentinel) | yes: which date is the person's is uncertain | `DIRECT_NAME_BIRTH_NOT_MET` |
| the genders do not both agree (one missing included) | yes: the rule requires gender | `DIRECT_NAME_BIRTH_NOT_MET` |
| no name statistics for the customer's one nationality, the Profile without it, an unreadable country value | yes: no estimate of namesakes exists (the name's u then is the set's, so the weight stays far below 23.61 anyway) | `DIRECT_NAME_BIRTH_NOT_MET` |
| no agreeing name of the form the statistics describe (romanised only, a space inside) | yes, as above | `DIRECT_NAME_BIRTH_NOT_MET` |
| counter-evidence that blocks the direct document match, an unsettled document | yes (the weight's own guards already close it) | `DIRECT_NAME_BIRTH_NOT_MET` |

`DIRECT_NAME_BIRTH_NOT_MET` is added only where it changed the outcome: the weight's other MATCH conditions held. A pair the rule does not apply to (no full birth date on one side, the full dates apart, no agreeing name) is untouched, and the weight may conclude there under its own guards. The NO_MATCH side is not affected.

The fields, each with the default set's value. A parameter moves a judgment only within safe bounds: validation refuses any value that removes a guard or lets weaker evidence conclude than the rule below states, and every floor is in the last column.

| Field | Default | What it steers | Refused when |
|---|---|---|---|
| `version` | `fs-synthetic-2-t1` | the name on every weight and in the lineage | missing or blank (never taken from the default); in a supplied file, the embedded default's own version or any earlier embedded default's (below) |
| `levels` | the trained table, 12 levels | m and u per level key; a level not given weighs 0 and is listed unweighted | null; an unknown key; a level without its m and u; m or u outside (0, 1); empty while a threshold is set (every level unweighted, the rule would be its guards alone; an empty table must give both thresholds null) |
| `noMatchAtOrBelow` | null | the lower threshold, behind the one-document guard; null: the weight concludes no NO_MATCH (unset by default, above) | not finite; 0 or above (a NO_MATCH needs weight against) |
| `matchAtOrAbove` | 23.61 | the upper threshold; null: the weight concludes no MATCH | not finite; 0 or below (a MATCH needs weight for) |
| `nameFrequencyAsU` | true | `NAME:EXACT` takes the name statistics' u where they apply | — |
| `minimumNegativeGroups` | 2 | the fewest informative negative facts a NO_MATCH needs | below 2 (the name alone never concludes) |
| `informativeNegativeWeight` | −1 | a term at or below it is informative negative (both rules) | not finite; 0 or above |
| `noMatchBlockingSupport` | `MEDIUM` | support at this strength or stronger, in any group, blocks a NO_MATCH | `UNIQUE` (strong support always blocks) |
| `matchSupportStrength` | `HIGH` | the strength a discriminating group's support needs for a MATCH | anything but `HIGH` or `UNIQUE` (a MATCH needs direct evidence) |
| `discriminatingGroups` | every group but NAME, GENDER, NATIONALITY and the STATED_* groups | the groups whose support counts for a MATCH | null or empty; NAME, GENDER or NATIONALITY (they alone never conclude); STATED_GENDER, STATED_AGE or STATED_BIRTH_DATE (what news states is supplementary) |
| `facts` | `[[GENDER, STATED_GENDER], [DATE_OF_BIRTH, STATED_BIRTH_DATE, STATED_AGE]]` | each restatement family's order of precedence (one term a fact) | anything but exactly the two families, each with all of its groups and no other, the structured group first (only the stated groups' order is free) |
| `severalDatesFactor` | true | a DATE_OF_BIRTH level's u is multiplied by the number of Profile birth dates | — |
| `severalDatesUBound` | 0.999999 | the cap on that product; it never lowers u below the set's | outside (0, 1) |
| `nearNameEditDistance` | 1 | the edit distance up to which a PARTIAL name is `PARTIAL_NEAR`, beyond it `PARTIAL_FAR` | below 0 or above 2 |
| `farNameTakesNearWeight` | true | a far name the set does not weigh takes the near name's term where that weighs against | — |

Strengths and groups are written as one exact code each (`MEDIUM`, `DATE_OF_BIRTH`); a number, another casing (`Medium`) or a list (`"LOW, HIGH"`) is refused. Whether a side may conclude at all is said by its threshold alone: there is no second switch. Removing the STATED_* groups from the default `discriminatingGroups` changed no decision: a stated birth date is support at MEDIUM at most and a stated gender or age is never support, so under HIGH they could never qualify.

**What stays code, on purpose:** the level keys and how evidence maps to a level (the structure the trained table is keyed by); that the several-dates factor applies to the DATE_OF_BIRTH levels only; the guards that reuse the product's own rules (source quality, suspect national IDs, an uncertain Profile birth date, the direct document match's counter-evidence, an unsettled document); and that a gate rule or a direct match decides first. Nothing in the weight's code is country-specific: the name's u comes from the customer's nationality's name statistics.

**A partial file.** `Identity:FellegiSunterParameters`, a file path read in `Api/MatchWeightConfiguration.cs`, replaces the default at startup and is passed as a value through `CaseService` and `CaseAnalyzer.Analyze` to `IdentityDecisionPolicy.Decide`, as the name statistics are. The file may be partial: every field it leaves out takes the default set's value, one by one, except `levels`: a `levels` object given replaces the default's whole table (a trained table is one coherent whole, never merged), and a file without `levels` keeps the default's table; a set built in code without a table reads the same. Each threshold is a field of its own: a file that gives one keeps the default's other, and `null` turns that side off. **A file that leaves a threshold out inherits the default's value**, so a file written before the default had a threshold (a version-only or a levels-only file) now concludes MATCH at 23.61 (and no NO_MATCH, the default's lower threshold being null); to keep the weight from concluding, a file sets both thresholds to `null`. The host logs at start, at Information, the version in force and each threshold's value or "not set" (`MatchWeightConfiguration.LogInForce`; numbers only). The `version` must always be given, and a supplied file may not use the embedded default's version (`fs-synthetic-2-t1`) nor any version the product embedded before it (`FellegiSunterParameters.EarlierDefaultVersions`: `fs-shadow-0.1`, `fs-calibration-0.1`, `fs-calibration-0.2`, `fs-placeholder-0.3`, `fs-synthetic-2`; a new embedded default adds its predecessor's), so the lineage always tells them apart. A file that cannot be read, a file of the wrong shape (a value of the wrong type, `levels` not an object: the message names the key, the path and, from the JSON reader, the JSON path), an unknown field, or any refusal in the table above stops the start with what is wrong; the same checks apply to a set built in code. The revision's lineage names the version in force (`matchWeightParameters`).

**NO_MATCH by the weight** (`FS_WEIGHT_NO_MATCH`), at stage 3 only (no gate rule fired, no direct match concluded), a person subject against a Person record, when all hold:

- a lower threshold is set (the default set has none: only a supplied set concludes here) and the total is at or below it;
- at least `minimumNegativeGroups` facts whose own term is at or below `informativeNegativeWeight` (the name alone never concludes; a zero-information term never counts, nor a level that restates another fact's group);
- no evidence group is support at `noMatchBlockingSupport` (default MEDIUM) or stronger;
- no source-quality concern: the ones every gate rule shares (a suspect date of death, an unparseable Profile value) and suspect national IDs;
- the Profile's birth date is not uncertain (`DOB_CALENDAR_YEAR_PATTERN`, `PROFILE_MULTIPLE_DOB`, scattered DOBs);
- the informative negative facts beside the name do not all rest on one document ([the one-document guard](#calibration-weight), above; else `FS_WEIGHT_NEGATIVES_ONE_DOCUMENT` and the row decides).

The result is NO_MATCH with no hard conflict, the stage 3 row kept, and `FS_WEIGHT_NO_MATCH` first before the row's codes. A Case whose NO_HIT pairs are all excluded by a validated hard conflict or by this rule is closed ([case lifecycle](pipeline-api-and-batch.md#case-lifecycle)).

**MATCH by the weight** (`FS_WEIGHT_MATCH`), at stage 3 only, a person subject against a Person record, when all hold:

- an upper threshold is set and the total is at or above it;
- one of `discriminatingGroups` agrees at `matchSupportStrength` or stronger (HIGH or UNIQUE only; by default any group but name, gender, nationality and what news states: a full birth date, a document or another HIGH support); name, gender and nationality never count, so they alone never conclude, whatever their weight, and a stated value never counts: news is supplementary;
- nothing stands against the pair: what blocks the [direct document match](#direct-document-match) (any conflicting group, `NATIVE_NAME_CONFLICT`, a model-read Profile, `SOURCE_QUALITY_DOWNGRADE`, and its strong counter-evidence on the reason codes or the evidence, `DEATH_BEFORE_ACCOUNT_OPENING` and `NOTES_BIRTH_DATE_CONFLICT` read whatever the support), an unsettled document, any term at or below `informativeNegativeWeight`, a source-quality concern about the record or suspect national IDs, and an uncertain Profile birth date;
- the direct name and birth match did not apply to the pair, or applied and gave MATCH (it then decided first): a pair it refused stays with its row (above).

The result is MATCH with no hard conflict and no stage 3 row (as the direct matches), `FS_WEIGHT_MATCH` first before the stage 3 codes. A pair a direct match concludes is untouched: they run first. An automatic MATCH is an identification; humans dispose.

The explanation's key evidence says the conclusion as a reader checks it: for NO_MATCH each informative negative group, for MATCH each agreeing group, with its level, weight and, for the name, where its u came from or the level whose parameters a far name borrows (姓名（NAME:PARTIAL_FAR，-2.35，沿用 NAME:PARTIAL_NEAR 的參數）); the total against the threshold; and the parameter version. The [evidence score](scoring-rule.md) lists the pair's evidence beside the weight's conclusion and adds no note of its own: the conclusion and its code are the rule's. The Excel export has no weight column: the weight reaches it through the key-evidence text.

The product only weighs; it estimates nothing. A parameter set is estimated outside it, per level, by `tools/Aml.MatchEval` (`fs-train`, [funnel experiments](../plan/funnel-experiments.md)), and reaches the analysis as a parameter file.

Limits of the default set:

- **Generated Cases.** Its m and u are the generator's assumptions, learnt on generated Cases that carry the fields and the text the product reads ([FS-SYNTHETIC-2](../../tools/Aml.MatchEval/FS-SYNTHETIC-2.md), summary in [funnel experiments](../plan/funnel-experiments.md)); the independent verification found a measured "zero wrong" untested. That is why both rules carry the guards above.
- **A threshold above the error bound.** No wrong pair in 74 concluded MATCH bounds the error rate at 4.1 %, above the 1 % limit `fs-train` holds a cut to; the upper threshold is in force by the user's ruling, not by that bound ([plan](../plan/poc-delivery-plan.md#match-weight-thresholds)). The 74 were counted before the weight's MATCH was closed on pairs the direct name and birth match refused. The lower threshold is unset (above).
- **Little is left to its MATCH side.** Without the name statistics' u its weighted levels sum to about 8.6 at most, so 23.61 needs `NAME:EXACT` with that u. Where the HIGH support is the shared full birth date, the direct name and birth match applies, so the weight concludes only what that rule concludes first. What remains is a rare exact name with a HIGH support from another group (an identifier, an employer: support the default set does not weigh) and no shared full birth date, for example with a birth year (about 30 estimated namesakes or fewer).
- **Levels it does not weigh.** Training kept 12 of the 46 levels; the others (among them `NATIONALITY:*`, `DATE_OF_BIRTH:MONTH`, `DOCUMENT:AGREES`, `NAME:PARTIAL_FAR` and every `SUPPORT_*` level) weigh 0 and are listed unweighted, except a far name, which takes the near name's term (above).

## Reason code registry

Only codes in the code catalog may appear in decisions. The catalog (`Core/Codes/CodeCatalog.cs`, served by `GET /api/codes`) is the one registry: each code's name, meaning, emitter and the section of this or another spec that defines it. A new code is added there with the rule that emits it; this document defines the rules, not a copy of the list.

Comparison findings are evidence details, not decision reason codes; they explain an evidence status and never change a row on their own:

| Finding | Recorded on | Meaning |
|---|---|---|
| `NAME_ORDER_VARIANT` | NAME, EXACT | names agree with the surname moved |
| `DIACRITIC_VARIANT` | NAME, EXACT | names agree after diacritics are folded |
| `VARIANT_CHARACTERS` | NAME, EXACT | names agree after controlled variant characters are folded |
| `ROMANIZATION_VARIANT` | NAME, PARTIAL | romanized names read the same in different romanization systems |
| `NOT_COMPARABLE_CROSS_SCRIPT` | NAME, PARTIAL | no subject and Profile name share a script |
| `NATIVE_NAME_CONFLICT` | NAME, EXACT or PARTIAL `ROMANIZATION_VARIANT` | romanised names agree, complete Chinese-character names differ; also a reason code: it rules out rows 3 and 4 ([native-script name conflict](#native-script-name-conflict)) |
| `NOTES_BIRTH_DATE_CONFLICT` | DATE_OF_BIRTH, PROFILE_MISSING | the Profile notes state the person's birth date, and nothing in them fits the customer's; a review note and reason code that concludes nothing and blocks every automatic MATCH (row 2 beside HIGH or UNIQUE support) ([birth date stated in the Profile notes](#birth-date-stated-in-the-profile-notes)) |
| `DEATH_BEFORE_ACCOUNT_OPENING` | no evidence group: a reason code of the pair only | the Profile's date of death precedes the customer's account opening; it rules out rows 3 and 4 ([death before account opening](#death-before-account-opening)) |
| `PROFILE_MULTIPLE_DOB` | DATE_OF_BIRTH, neutral | the agreeing DOB is one of many or scattered Profile values; not support |
| `NOT_COMPARABLE` | DOCUMENT or EMPLOYMENT | a value is present but cannot be compared (another document type or country; occupation category only); does not block row 4 |
| `SAME_ORGANIZATION_POSSIBLE_PERIOD` | EMPLOYMENT, UNCERTAIN | same organization; the periods might overlap, but not under every reading; no support, score or block on row 4 |
| `OVERSIZED_GROUP` | Profile merge group | more than ten Profiles merged; inspect the edges |

## Explainability

Every decision records its evidence per group, its hard-conflict code or stage 3 row, and its reason codes. The hit explanation restates it as:

- supporting evidence;
- conflicts;
- unknown fields;
- hard conflict and stage 3 row;
- reason codes.

The revision's lineage records the input file hashes, the list version of each Profile used and the source-condition policy, code catalog, schema and app versions, the name statistics' numbers and the [match weight](#calibration-weight)'s parameter version. The identity rules have no version of their own; the app version identifies them. Retrieval scope is not recorded.

Every code a decision or explanation emits is in the code catalog, served by `GET /api/codes` with its meaning and the section that defines it.

### Contrastive explanation

`IdentityDecisionPolicy.Contrast` answers "what would change the decision": it assumes agreement and conflict for a document of the same type and issuing country, or for a full DOB. A document assumption re-runs the [stage 3 table](#stage-3-table) and the match weight with other evidence fixed; an agreeing full DOB re-runs the whole decision on the pair with that date supplied (stage 1 checks, the direct matches and the weight included) and is listed only when the decision or row differs. A full DOB more than two years off is listed as the stage 1 `FULL_DOB_CONFLICT` (NO_MATCH, no row), without re-checking the source-quality downgrade. If the customer has a valid Taiwan national ID and the Profile has no `TW_NATIONAL_ID` and no matching key elsewhere, the document-conflict contrast assumes a valid Profile ID at least three positions away whose gender digit does not contradict the Profile. It lists `NATIONAL_ID_CONFLICT` with NO_MATCH, or REVIEW when the [source-quality downgrade](#hard-conflict-gate) applies. If the customer's ID already appears elsewhere on the Profile, a conflicting document is not listed.

A document assumption runs the [match weight](#calibration-weight)'s rules as stage 3 does, MATCH first: where the weight would conclude it is listed as `FS_WEIGHT_MATCH` (MATCH, no row) or `FS_WEIGHT_NO_MATCH`, so an agreeing document beside a name one letter off, which the direct document match does not take, is listed as the [direct document and birth match](#direct-document-and-birth-match) where the full birth dates agree and otherwise as the `FS_WEIGHT_MATCH` Decide would give; the assumed full DOB re-runs the whole decision, the weight's rules included. An outcome on the current row is left out. An agreeing document gives a [direct document match](#direct-document-match) where it would hold, else a [direct document and birth match](#direct-document-and-birth-match) where that would hold, REVIEW if it would make the national-ID data suspect, `FS_WEIGHT_MATCH` where the weight would conclude, or row 2 `UNIQUE_IDENTIFIER_AGREEMENT` otherwise. For GC-03 (row 4), document agreement gives the direct match, document conflict moves the pair to row 1, and a full DOB more than two years off gives the stage 1 `FULL_DOB_CONFLICT`. A full DOB that agrees keeps row 4 and is not listed.

- It is empty for non-Person records, a pair with a hard conflict, rows 1 and 2, and a Profile whose DOBs are scattered (`PROFILE_MULTIPLE_DOB`).
- It names the row, the identity decision and the code only, never the external result: Phase 1 shows every PROBABLE_MATCH as REVIEW.
- A document assumption re-runs only stage 3 and the weight (a conflicting national ID is listed as the stage 1 rule above); an agreeing full DOB re-runs the whole decision; a conflicting full DOB is listed as the stage 1 rule without a re-run.
- The wording of each line (`若同類證件相符：身分判斷移至第三階段第 2 列 …`) is on the business confirmation list; changing it touches the text only, not the rule.

A name similarity score is shown only for names located in a single source field. A full score means the names are identical after normalization; a missing score does not mean the source has no name. The score is never converted into a likelihood.
