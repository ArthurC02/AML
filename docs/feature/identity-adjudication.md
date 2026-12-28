# Candidate Retrieval and Identity Adjudication

> Module: Candidate and Identity Adjudication.

The rules that decide whether two records are the same person or party have their home in [identity rules](../domain/identity-rules.md); the rulings and their reasons are in [decisions: identity and identification](../decisions.md#identity-and-identification). This document says how each rule is built: where it runs, the codes and details it gives, its parameters, and the measured numbers it rests on. A section here links to its rule and does not restate it.

## Retrieval modes

| Mode | Candidates come from | Use |
|---|---|---|
| CONTROLLED_SET | the bank's case table | input of `POST /api/v1/cases`; the PoC default |
| INDEX_SEARCH | a name query over the list database; for a Case, the subject's document and names (`searchList`) | large source sets; the system finding a Case's candidates itself, beside the bank's table |
| SOURCE_PAGE | the persons of a received page the Case names (`documentIds`) | flow B; a person whose written name is EXACT against the subject's by the [name comparison](#name-comparison) is a candidate, every other person is recorded as not one ([external sources](external-sources.md#matched-against-the-customer)) |
| SOURCE_SEARCH | the persons of a page the grounding search found and pinned into the Case's input (`搜尋網頁_<documentId>.json`) | flow C; compared as a received page's persons are, the same `WEB:` keys; a page the input also holds as received is that, SOURCE_PAGE ([grounding search](external-sources.md#grounding-search-source-3)) |
| SOURCE_JUDGMENT | the persons of a court judgment the Case's lookup found and pinned (`裁判書_<documentId>.json`) | flow A; compared as a received page's persons are, keys `JY:<judgment id>-<n>` ([the judgment lookup](external-sources.md#the-judgment-lookup-of-a-case)) |

A page person's Profile holds its names only; the page's text is its attached news and the page's publication date the report date ([external sources](external-sources.md#identity-condition-score)). The values written next to the name are compared as [stated values](#two-year-conflict-on-stated-values).

The modes are served by `POST /api/v1/profiles/search` (INDEX_SEARCH) and `GET /api/v1/cases/{caseId}/candidates?source=table|search` (CONTROLLED_SET, and a Case's own list search). INDEX_SEARCH runs `Core/PartiesAndLists/Retrieval/ProfileIndex` over the structured Profiles of the list database. What a retrieval score may and may not be: [identity rules](../domain/identity-rules.md#what-decides-and-what-does-not).

- `EXACT_ALIAS` tier: the query and an alias share a key under which the [name comparison](#name-comparison) finds them EXACT (`NameComparison.ExactKeys`: controlled variants folded, diacritics stripped, in source order or with the surname moved to either end). Listed first, ordered by alias text, never cut by Top N. A name holding a mask or unknown character (○, ?, *, 張O華 …) has no such key, on either side. The one exception is 〇, also the numeral zero: the tier drops it from the key (臺北一〇一 keeps its key), so no candidate is lost by it, while the comparison still never rates the pair EXACT. Masks are read on the characters as written, so an accented letter beside an ideograph (陳Ô) is a letter.
- `READING` tier: a Profile outside the exact tier with an alias sharing a whole-name Hanyu Pinyin reading key (`Romanization.ReadingKeys`) with the query: a Chinese name by its characters' readings, a romanized name by its syllables in each word order. Polyphones expand to at most 64 keys per word order, so a name with more combinations may miss a match; a name with an unread character, an unsegmentable word or a mask has no key. One row a Profile (its smallest matching alias), ordered by alias text, score 1, never cut by Top N. It finds names across scripts and romanization systems and is never an exact match.
- The other Profiles are ranked by two routes, each on its own scale, and fused by reciprocal rank (k 60):
  - `BM25` over words (k1 1.2, b 0.3); Chinese aliases count characters and Latin aliases count words, so each script has its own average alias length.
  - `NGRAM`: Dice coefficient over character n-grams of the key padded with boundary marks (CJK bigrams, plus single characters for names of up to three characters; Latin trigrams), counted per code point. Floor by query script: 0.3 for Chinese, 0.46 (Jaccard 0.3) for Latin.
- Several forms of one name (`Search(names, top)`): the two tiers are the union over the forms, a Profile once and exact before reading; the fused rest is ranked per form and merged by each Profile's best fused score.
- `DOCUMENT` route (`ByIdentification`): every Profile holding an identification with the given identification's comparable key (`PartyIdentification.IdentificationKey`, the key `SHARED_DOCUMENT_KEY` merges on). Ordered by Profile key, named by the Profile's first name, score 1. A document that gives no comparable number finds nothing.
- Ties break on alias text, then Profile key. A name whose key is empty, or a value that is no name (`NameComparison.IsName`), is neither indexed nor searched. A Profile key given twice keeps its last Profile.
- The index is built once and never changed, so searches share it without locks. The fused routes score only the aliases that share at least one of the query's words or n-grams, so a search never scans the whole list; a very common term (a frequent surname) still reaches a large share of it.

A name query returns both tiers whole and fills the rest up to Top N with fused Profiles, counted after deduplication; when more Profiles matched than are returned, or the tiers alone exceed Top N, every result carries `truncated`. The constants are literature defaults pending tuning on Recall@K.

### The list search of a Case

A Case asking for it (`searchList`, [request](pipeline-api-and-batch.md#rest-resources)) has its candidates found in the list database as well as in the bank's table ([decisions: validation backlog and deferred capabilities](../decisions.md#validation-backlog-and-deferred-capabilities)). Without it nothing is searched.

- **Which Profiles are candidates** (`ProfileIndex.Candidates`): those holding one of the subject's document keys (`DOCUMENT`: its document, and for a legal person its tax field as the [entity decision](#direct-entity-identifier-match) reads it), then the exact alias tier, then the reading tier, over all of the subject's names; one row a Profile, the first route winning, each route ordered by matched name then Profile key, no Top N. A reading-tier pair is a candidate when (a) the comparison rates it EXACT or `ROMANIZATION_VARIANT`, (b) it is across scripts, which the comparison does not compare, or (c) both names are Chinese characters with the same whole-name reading (章文華 for 張文華, kept for recall: a candidate costs at most a REVIEW). A romanized pair the comparison rejects (LEE and LI, four words in another rotation) is no candidate. The fused BM25 and NGRAM results are not candidates: they find 7 to 29 % of names with one character wrong ([measured recall](#measured-recall-of-the-index-search)) and would add up to ten pairs a Case that no rule can decide. So a name written wrongly becomes a candidate only through its document.
- **A legal person's organisation stem route** (`ORG_STEM`). `ListSearch.Candidates` (`PartiesAndLists/Retrieval/ListSearch`, the one entry `ListService` calls, given the subject's search identifications `IdentityDecisionPolicy.SearchIdentifications`) asks for it when the subject is not a natural person (`ScreenedSubject.IsEntity`). After the three routes above: the organisation records (`SourceProfile.IsOrganisationRecord`) one of whose names has the same [organisation name stem](#organisation-name-comparison) as one of the subject's names, the stem at least 4 characters. So a list firm without a number written with another legal form or as a branch is a candidate, REVIEW on its name, instead of absent. A shorter stem is no key, being too often another firm's ([the numbers](#organisation-name-comparison)); the known limit this leaves is a firm with such a stem, written on the list with another legal form and without a comparable identifier, which is not found by name. One row a Profile (its name of the smallest text), ordered by that name then Profile key. At most 100 Profiles, the Case's limit below; past it the first 100 are kept, each marked `truncated` in the Case's list-search record (`名單搜尋.json`, `retrieved[].truncated`).
- **What the request may send.** With `searchList`, a `名單資料_<id>` or `新聞資訊_<id>` file the request sends must be for a row of the candidate table; one for any other Profile is refused (`INPUT_UNREADABLE`, problem `NOT_IN_CASE_TABLE`, naming the file), on `POST /api/v1/cases` (multipart and JSON), a batch item and `POST …/analyses`. So the text of a Profile only the search found always comes from the list database. For every Case, a `名單資料_<id>` file whose body declares another `Profile_ID` is refused (`PROFILE_ID_MISMATCH`). The stored input a later re-analysis reads is not a request and is not checked again.
- **Pinned at request time.** The search runs on the current list database when the request is read, after the subject: the input gains `名單搜尋.json` (each candidate's profileId, profileKey, matched name and route, and the list database version searched) and, for each evaluated candidate whose `名單資料_<id>` file the caller did not send, `名單資料_<id>.txt` with that version's stored text (lineage `LIST_DATABASE`). The version stamped, the index searched and every text pinned are of one list version: the version is read before and after the Profiles, and a capture in between reads them again; a list still changing after three reads fails the request with 503 `LIST_CHANGING` and `Retry-After` rather than pin a mixed snapshot. A caller's `.json` file is refused, as for a page snapshot. A re-analysis screens the same candidates; a Profile that enters the list later reaches only a new Case.
- **In the analysis** every candidate is an alert: one the table also holds is that table alert (its rows, RCA and flags); any other has no rows (`candidateRows` 0), is not RCA, has no list flags and no attached news, so its source conditions come from the Profile's own categories. Its identity is decided as a table candidate's is ([identity rules: candidates and Profiles](../domain/identity-rules.md#candidates-and-profiles)). The same pair can therefore conclude differently than through the bank's table with news attached, where a news item's stated age can block a direct match. A candidate without its Profile file is listed in `notEvaluatedProfiles` (the revision incomplete, its Case result NOT_EVALUATED), never dropped. The revision lists the candidates under `retrieved` (profile key, matched name, route, mode `INDEX_SEARCH`).
- **Limit**: 100 candidates a Case over all routes together (`ProfileIndex.MaxCandidates`, a judgement call pending real list volumes). The first 100 in the order above are evaluated; the rest are listed in `notEvaluatedProfiles` unless the table holds them.
- The search runs in process over the local list database; no customer or related-party field leaves ([personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary)).

### Measured recall of the index search

Two invented lists of 20,000 Profiles (heavy and light same-name crowding), 400 target persons, `Search(name, 10)`; share of targets in the returned list:

| Query against the list | Found |
|---|---|
| Same name; other width, case, spacing, hyphenation; name order; simplified or traditional; an alias only; an extra English given name | 100 % |
| Across scripts or romanization systems (Wade-Giles, Hanyu, Tongyong) | 100 % (reading tier) |
| Married-name prefix | 84 to 100 % |
| One Latin letter wrong, dropped or swapped | 59 to 83 % |
| One Chinese character wrong | 7 to 29 % |
| One given-name character or syllable missing | 2 to 24 % |

A search takes about 1 ms; the longest returned list was 27 Profiles. The rows below 100 % are found only by the fused routes, so a name written wrongly is found reliably only through the document route.

On a real published list (`tools/Aml.MatchEval`, `opendata source=ofac`: the US OFAC SDN list of 2026-11-23, 7,573 individuals, 100 target Profiles, customers derived from the list's own entries), the routes that feed a Case against `Search` Top 10 by name alone:

| Customer's name against the list | A Case's candidates | `Search` Top 10 |
|---|---|---|
| Same name; other width, case, spacing; an alias on the list | 100 % | 100 % |
| Latin name parts reversed | 31 % | 100 % |
| An alias the list does not hold | 28 % | 51 of 57 |
| Married-name prefix; one name part missing; one letter dropped, replaced or swapped | 16 % (those found by the passport) | 98 to 100 % |

No same person was concluded NO_MATCH and no different person MATCH (same: 83 MATCH, 1,031 REVIEW; different: 107 REVIEW, 93 NO_MATCH). So a customer whose name is written otherwise than the list writes it is mostly not a candidate today, while the fused search would find it; on the synthetic sets the fused results add 1,153 to 6,353 different persons a set and no same person, because those sets hold no such name ([open question](../plan/open-questions.md#identity-policy)).

## Profile-level deduplication

All alerts with the same `profileKey` (`DJ:` + `profileId`) become one candidate, and Top K and a Case's alert count count Profiles, alerts on related parties included, never alias rows or news articles. A Profile listed in the source but missing from the candidate table still counts.

The rules for merging Profiles that describe the same person: [identity rules: candidates and Profiles](../domain/identity-rules.md#candidates-and-profiles). Implemented by `ProfileMerge`, served by `GET /api/v1/profiles/merges`:

- `SHARED_DOCUMENT_KEY`: the same document type, issuing country and number, compared as the [direct document match](#direct-document-match) compares them (type in any case, the country as its code, a `TW_` type without a country is Taiwan's, an IMO number without a country; the numbers refused: [documents](extraction-and-normalization.md#documents)). The known types are `TW_NATIONAL_ID`, `PASSPORT`, `TW_RESIDENT_CERTIFICATE` (issued to one natural person) and `REGISTRATION_NUMBER`, `IMO_NUMBER` (an entity's).
- `RECORDED_SOURCE_LINK`: a relationship the source labels as the same person (Same As, Duplicate, Duplicate Of, Alias Profile, 同一人).
- The links join Profiles into would-be groups (union-find, iterative, union by size). A contradiction is `MERGE_GENDER_CONFLICT` or `MERGE_DOB_CONFLICT` (both Profiles give dates and no two agree at their common precision, without the two-year tolerance); these codes are the merge's own, not identity adjudication's. A refused link is listed under `rejected` with the group's first contradicting pair in key order. So A (female, document X), E (X and Z), F (Y and Z) and C (male, Y) give no group.
- Every accepted merge is kept as an edge with its own basis and document key.
- The group-size limit is ten Profiles: the links of a larger would-be group are refused with `OVERSIZED_GROUP` before any pair is compared (the comparison is pairwise, so the limit bounds it); a judgement call pending real list volumes.

## Evidence groups

The groups, what each may hold and which records they describe: [identity rules: evidence](../domain/identity-rules.md#evidence) and [kinds of record](../domain/identity-rules.md#kinds-of-record). Each pair compares one [screened subject](../domain/identity-rules.md#the-screened-subject).

Jaro-Winkler, Levenshtein and exact comparison of the same name are features inside the one NAME group; both measures compare at most the first 256 characters, since their cost is the product of the two lengths. Stated ages and the news legal stage look for the first 100 names of a Profile only, since each name is searched for in every sentence. `OTHER_IDENTIFIER` is filled from the Profile's `其他識別碼` table ([documents](extraction-and-normalization.md#documents)); GC-12 holds a reference number that passes the national-ID checksum.

That photos are no evidence is the bank's current specification, not an industry rule; photo comparison needs a business-rule change, source and quality conditions and human review.

**The natural-person vocabulary** (`TypeWords.HoldsNaturalPerson`) reads both a party type (客戶類型, 類型 for a related party; `ScreenedSubject.IsNaturalPersonType`) and a Profile's record type (`SourceProfile.IsPersonRecord`). After NFKC and lower case, the value is split only at whitespace and `( ) （ ） [ ] 【 】 , ， 、 / ／ : ： . -`; it must hold a natural-person word and nothing else but the allowed words around it. The complete list:

- CJK natural-person words: 個人, 个人, 自然人. Allowed with them: 本國, 本国, 外國, 外国, 境內, 境内, 境外, 國內, 国内, 國外, 国外, 居民, 非居民 (one word; 非 alone is not allowed), 外籍, 本籍, 本行, 居住, 高資產, 一般, 戶, 户, 客戶, 客户, 帳戶, 账户 (本國個人, 個人戶, 自然人客戶, 非居民個人).
- Latin natural-person words, whole words: person, individual. Allowed with them: natural, private, personal, retail, domestic, foreign, local, resident, customer, client, account, sole, kyc, a, an, the, and non only when resident follows it (Natural Person, Individual (non-resident), Natural Person (KYC)).

So 非自然人, 非個人, 法人（非屬自然人）, 個人工作室, 個體戶, Non-individual, Sole Trader, Single Person Corporation, Natural Person (sole proprietor) and ≠ 個人 are not natural persons. No list of legal-person words can be complete, and a legal person read as a natural one is the costly error; an unrecognised natural person costs a REVIEW.

A Profile's record type (記錄類型; the reader writes `Person` when the field is absent) is otherwise an organisation record (`Entity`, `Organization`, `Organisation`, `Company`; `IsOrganisationRecord`), a vessel record (`Vessel`, `Ship`, `船舶`; `IsVesselRecord`), both with full width folded, trimmed and in any case, or neither (a blank or an unknown word). A record that is no Person takes the [entity decision](../domain/identity-rules.md#legal-persons-organisations-and-ships), whose codes are:

| Outcome | Code |
|---|---|
| the [direct entity identifier match](#direct-entity-identifier-match) | `DIRECT_ENTITY_IDENTIFIER_MATCH`, then `ENTITY_IDENTIFIER_AGREEMENT` |
| any other equal number | `ENTITY_IDENTIFIER_AGREEMENT` alone (row 2, PROBABLE_MATCH) |
| a different number under the same key | `ENTITY_IDENTIFIER_CONFLICT` (row 1, REVIEW) |
| no comparable number | `ENTITY_SENIOR_MANAGER_AGREEMENT` (row 5) or `ENTITY_NAME_AGREEMENT` ([organisation name](#organisation-name-comparison)) |
| otherwise, and always for a natural-person subject | `NON_PERSON_SUBJECT_REVIEW` |

[Senior managers](../domain/identity-rules.md#senior-managers) are compared without the relation label, because the bank and the list word the post differently (負責人, Director). A manager both sides name is RELATIONSHIP support with detail `SAME_NAMED_SENIOR_MANAGER`. The managers come from the related-party file of the customer's own Case ([extraction](extraction-and-normalization.md)); a manager who is screened is also a Case of their own, as a related party. Until an entity Golden Case is supplied the entity rules are checked on made-up companies only.

### Organisation name comparison

The rule: [identity rules: organisation names](../domain/identity-rules.md#organisation-names). `OrganisationNames` compares a legal person's names with an organisation record's: a list vendor's or a firm named on a received page. The pair predicate is `SourceProfile.ComparesNamesAsOrganisation`; the words and numbers are one parameter place, `OrganisationNameWords`.

- **Key.** The key a name is EXACT by in the [name comparison](#name-comparison) (`NameComparison.ExactKeys`, in source order).
- **Stem.** First, on the name as written, the Latin legal-form words go; then, on the key of what is left, (a) a trailing branch part is cut and (b) one trailing Chinese legal-form suffix.
  - Latin legal forms are trailing words: the name is split on white space and . , & - / ( ) (and their full-width forms), and the trailing run of legal-form words (CO, COMPANY, LTD, INC, CORP, LLC, GMBH, PTE, SDN, BHD …) is dropped, never the last remaining word ("Acme Co., Ltd." → ACME; ELISA, TERESA and "Inc" alone stay). A form written as dotted letters ("S.A.") splits into single letters, which are no legal-form word, and stays.
  - (a) Branch markers: 分公司, 分行, 支行, 辦事處 and the like. When a head-office word (公司, 銀行, 證券, 保險, 農會 …) is followed by a tail of 1 to 12 characters ending in a marker, the whole tail is cut, the head-office word nearest the end that leaves such a tail deciding (某某銀行高雄分行 → 某某銀行); otherwise only the marker is cut. A marker that is the whole name stays.
  - (b) Chinese legal forms: 股份有限公司, 有限公司, 無限公司, 兩合公司, 有限合夥, 公司. The longest suffix that ends the key decides, and it is removed only when it leaves something; no shorter one is tried in its place.
  - Trade words (銀行, 人壽, 證券, 集團, 控股) are not legal forms: 某某世華銀行 and 某某世華 are different stems.
- **Compare** (`OrganisationNames.Compare`, giving an `OrganisationNameComparison`: the level, the stem's length and the first agreeing pair of forms in source order, for a stem the longest stem's). The levels, as the NAME evidence shows them:

| Level | When | NAME evidence |
|---|---|---|
| `SUBJECT_UNNAMED`, `PROFILE_UNNAMED` | a side has no name with a key (blank or masked) | `SUBJECT_MISSING`, `PROFILE_MISSING` |
| `CROSS_SCRIPT` | no name of one side shares a script with a name of the other (`CjkText.HasCjk`) | UNCERTAIN, `NOT_COMPARABLE_CROSS_SCRIPT` |
| `FULL` | some subject key equals some firm key, the names as written | EXACT, `ORG_NAME_FULL` |
| `STEM` | some pair of stems is equal, 4 characters or more | PARTIAL, `ORG_NAME_STEM` |
| `SHORT_STEM` | the same with 2 or 3 characters (`OrganisationNameWords.ShortStemBelow`) | PARTIAL, `ORG_NAME_STEM_SHORT` |
| `DIFFERENT` | otherwise | CONFLICT, no detail: listed under 不一致, counted as a conflict cell in `AnalysisQuality` |

Why a short stem is weak: on the business registration open data a company's stem is also another firm's, mostly a sole proprietorship's, in 32.6% of cases at two characters, 5.1% at three and 1.8% at four ([firm names, measured](../plan/poc-delivery-plan.md#firm-names-measured)). So it is reviewed at LOW priority and is no key of the list search's stem route.

The comparison is computed once, when the evidence is built (`EvidenceBuilder`), and carried typed on the NAME evidence (`Evidence.OrganisationNames`: over all names, and over each script's names for the explanation's two name rows; held in the process, not stored).

**In the entity decision** (`EntityDecision.Decide`) a name agreement is `ENTITY_NAME_AGREEMENT`, on row 5 (review priority NORMAL) for `FULL` and `STEM`, on no row (LOW) for `SHORT_STEM`; names that differ are `NON_PERSON_SUBJECT_REVIEW`. Beside an identifier MATCH the names-differ note is given when the NAME evidence was compared and is not EXACT and each side has a name to show; none when a side is unnamed or masked or the names share no script. A vessel keeps the person-name comparison, because a ship's name has no legal form or branch.

### A firm named on a received page

The rule for a firm a received page's judgment names (an `Entity` record, key `WEB:<documentId>-F<n>`, [external sources](external-sources.md#a-firm-named-on-a-received-page)): [identity rules](../domain/identity-rules.md#a-firm-named-on-a-received-page). In the explanation every comparison row but the two name rows says the page lists the firm's name alone and the field is not read for a firm (Profile side empty, `PROFILE_MISSING`). NAME, its reason code and row are a list organisation record's; the key tells a page firm apart, so it has no code of its own. A direct call for a pair that is no candidate gives `NON_PERSON_SUBJECT_REVIEW`.

## Alert prerequisites and direct identifiers

The rule: [identity rules: alert prerequisites and direct identifiers](../domain/identity-rules.md#alert-prerequisites-and-direct-identifiers). The prerequisites are recorded with direction `PREREQUISITE`; a pair without a direct identifier on both sides records `NO_BILATERAL_DIRECT_IDENTIFIER`.

## Comparison rules

The rules: [identity rules: comparison rules](../domain/identity-rules.md#comparison-rules) and [birth-date tolerance](../domain/identity-rules.md#birth-date-tolerance). A value from another or an unknown period is `UNCERTAIN` with direction NEUTRAL; the explanation states "source relationship unknown". An agreement with one of many or scattered Profile DOBs is recorded as `PROFILE_MULTIPLE_DOB` (the scattered cut-off, three or more values or a span over two years, is a placeholder pending calibration).

### Real dates

The rule: [identity rules: dates](../domain/identity-rules.md#dates). `IdentityDecisionPolicy.Decide`, given the `ScreenedPair` (subject, Profile, news, `AsOf`), checks every date first (`RealDates.Keep`), with the one validity check `PartialDate.IsRealDate(asOf)` ([date precision](extraction-and-normalization.md#date-precision)); the case analysis passes its analysis date as `AsOf`, and without it no date is after the analysis date. `CaseService` takes its clock's time in the time zone `Analysis:TimeZone` (an IANA id, default `Asia/Taipei`), resolved once at the host's start by `Api/Cases/AnalysisConfiguration.cs`; an id the system does not know stops the start. The revision's lineage records it ([lineage](pipeline-api-and-batch.md#lineage-and-quality)). The dates checked are the customer's DOB, account opening and employment dates, the Profile's DOBs, date of death and role dates, dates read from the Profile notes, and the news publication date (`IsRealPublicationDate`).

- A placeholder date, a year outside 1800–9998 or a publication date before 1990 is left out with `UNPARSEABLE:<field>` (`dateOfBirth`, `accountOpenedOn`, `employments`, `datesOfBirth`, `dateOfDeath`, `roles`, `publishedOn`), recorded on its own side's findings.
- A date after the analysis date is left out with `DATE_AFTER_ANALYSIS_DATE:<field>`, including a future end of a role or an employment; that finding is not a [source-quality concern](#hard-conflict-gate).
- What attached news states next to the Profile person's name is checked too (`NewsStatedCheck`, `StatedAgeCheck`): `UNPARSEABLE:statedBirthDate`, `DATE_AFTER_ANALYSIS_DATE:statedBirthDate`, and `UNPARSEABLE:statedAge` for an age that cannot be read or lies outside 1 to 120. Each item's text is read once into its stated reading (`NewsStated`: what is written and the ages read next to any name form and next to full forms, whether the read was complete, the role a child cannot hold); the rules compare that reading with the customer, and no identity rule reads the text itself.
- The pair's identity result and explanation carry these findings.

### Birth-date tolerance

The rule, its decision table, its boundary and the calendar pattern: [identity rules: birth-date tolerance](../domain/identity-rules.md#birth-date-tolerance) and [the calendar pattern](../domain/identity-rules.md#the-calendar-pattern). `EvidenceBuilder.DateOfBirthEvidence` compares the customer's DOB with the Profile's own DOB field, with one policy value, `EvidenceBuilder.DobToleranceYears` = 2. The codes of each row of the rule's table:

| Row of the rule | Code and note |
|---|---|
| a value agrees at the precision both sides have | none, or `BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE` |
| none agrees, a value is two years or less away (evidence PARTIAL) | `DOB_AGREES_WITHIN_TOLERANCE`; the note says how far apart (相差 N 天 for two full dates, else 出生年相差 N 年) |
| the calendar pattern (evidence NEUTRAL, UNCERTAIN) | `DOB_CALENDAR_YEAR_PATTERN`; the note names both dates, the years apart, the fit with a 民國紀年誤植 and asks for review |
| every value is more than two years away | `FULL_DOB_CONFLICT` (full dates on both sides) or `DOB_CONFLICT` |
| either side has no DOB | none |

The boundary is computed by `PartialDate.IsMoreThanYearsApart`:

- full dates: 1980-05-20 and 1982-05-20 are within, 1982-05-21 is a conflict; 2000-02-29 and 2002-02-28 are within, 2002-03-01 is a conflict;
- coarser values: years 1980 and 1982 are within, 1980 and 1983 a conflict; 1980-05 and 1982-05 within, 1982-06 a conflict; 1980-05-20 against the year 1982 within, against 1983 a conflict;
- 民國69年 = 1980.

**The calendar pattern.** 民國 70 = 1981, misread as 1970. The offsets are one list, `EvidenceBuilder.CalendarYearOffsets` = {11} (`TaiwanIdentity.MinguoYearOffset`). On generated Cases this pattern accounted for every wrong NO_MATCH of that kind, and relaxing it gave up no right one ([funnel experiments](../plan/funnel-experiments.md#what-the-experiments-established)). When several Profile DOBs fit, the note names the earliest. A source that clamps 29 February to 28 February gives a date that does not fit the pattern. The code is always among the pair's reason codes, its note leads the summary's agreements and differences, and the evidence score lists the note `SCORE_CAPPED_DOB_CALENDAR_YEAR_PATTERN` ([scoring rule](scoring-rule.md#identity-score)).

A conflict with all of scattered Profile DOBs is downgraded with `SOURCE_QUALITY_DOWNGRADE`. The accepted cost of the tolerance:

- a same-name stranger born within two years reads as a birth-date agreement: on the synthetic set 10 strangers' pairs carry it and 4 of them reach PROBABLE_MATCH ([measurement](../plan/poc-delivery-plan.md#synthetic-end-to-end-set));
- a Profile DOB entered more than two years wrong, and not by the calendar pattern, concludes NO_MATCH for the right person, without a reviewer;
- a placeholder day on the list (1 January for a year-only value) is compared as a full date here; only the placeholder dates listed in [date precision](extraction-and-normalization.md#date-precision) are left out.

## Comparison measures

How each evidence group is measured; what each comparison may support or conflict with: [identity rules: comparison rules](../domain/identity-rules.md#comparison-rules) and [support strength](../domain/identity-rules.md#support-strength).

| Group | Measure and codes |
|---|---|
| NAME | exact after normalization, with disclosed relaxations; romanization variants and Jaro-Winkler / Levenshtein as `PARTIAL` features ([name comparison](#name-comparison)) |
| DATE_OF_BIRTH | precision-aware, two-year tolerance and conflict check ([birth-date tolerance](#birth-date-tolerance)) |
| DOCUMENT | type + issuing country/authority + number: equal is `UNIQUE` support; the same key with a different number is `DOCUMENT_IDENTITY_CONFLICT`, except under the [national-ID rule](#hard-conflict-gate); another type or country is UNCERTAIN `NOT_COMPARABLE`, which does not block row 4 |
| ADDRESS | city to floor key (old names and full-width digits folded), else token Jaccard over words and CJK bigrams; always UNCERTAIN (`SAME_ADDRESS_NO_PERIOD` or `SOFT_DIFFERENCE`), since neither source gives validity periods |
| EMPLOYMENT | employer company, same period: periods that overlap under every reading are `MEDIUM` support; an overlap only possible is UNCERTAIN `SAME_ORGANIZATION_POSSIBLE_PERIOD`; periods apart, or a start missing (a period that ends before it starts counts as one), `SAME_ORGANIZATION_NO_COMMON_PERIOD`; another employer `DIFFERENT_ORGANIZATION`. A placeholder organisation is read by `SourceValues.IsOrganization`. The bank export has an occupation category only, which against Profile roles is `NOT_COMPARABLE` (subject employer missing) and does not block row 4 |
| STATED_BIRTH_DATE, STATED_GENDER | what attached news writes next to the Profile person's name ([below](#birth-date-and-gender-stated-in-a-source)) |
| STATED_AGE | the age written next to the name, at the report date ([below](#age-stated-in-a-source)) |
| OTHER_IDENTIFIER | labelled number equality: equal is `LOW` support with `SAME_IDENTIFIER_NATURE_UNCONFIRMED`; a different number, or a placeholder written as a number (`IdentificationNumbers.IsPlaceholderNumber`), is UNCERTAIN |
| TEMPORAL_ROLE | age at every dated role start and the report date: `TEMPORALLY_PLAUSIBLE` (neutral, never support) when every age reaches `MinimumRoleAge`; the hard-conflict code when the gate fires |
| RELATIONSHIP, COMPANY_ASSOCIATION | the same relation and an EXACT name is support (`MEDIUM` for relatives, `LOW` for companies); the employer goes to EMPLOYMENT. Subject-side relatives are not in the bank export yet |

Placeholder thresholds, to be set from labelled cases: Jaro-Winkler 0.90 for names, set separately for Chinese-character and Latin keys, and Jaccard 0.5 for addresses label the detail SIMILAR or DISSIMILAR.

### Name comparison

The rule: [identity rules: names](../domain/identity-rules.md#names). `NameComparison.CompareNames` compares every subject name with every Profile name (aliases included). A value that is not a name (`NameComparison.IsName`, [missing values](extraction-and-normalization.md#missing-values)) is left out first, so a side left without one is `SUBJECT_MISSING` or `PROFILE_MISSING`. Comparison keys apply NFKC, fold case, drop spaces and punctuation, and keep letters, digits and private-use (造字) characters per code point. A character the source could not render or chose to hide stays in the key as an unknown character: ?, ＊, U+FFFD, the masks ○ 〇 ◯ ● ×, and O or X in either case standing next to a CJK character on one side with no Latin letter on the other (張O華, 陳XX; but not 王大明Oscar, [the full rule](extraction-and-normalization.md#name-normalization)).

Dropping the spaces makes Li Ang and Liang EXACT. It is kept, by measurement (2026-12-24, 39,500 names from the published Taiwan tables in Hanyu Pinyin): of 38,219 pairs of different names that are EXACT, 63 are so only through the dropped boundary (0.7% weighted by holders), and such a pair never concludes by itself. Of the stricter rules, one that asks for the same word boundary wherever both sides write one leaves the pair EXACT, and one that never equates one word with several loses half of the same-person spellings that are EXACT today (Chang Wenhua, CHANGWENHUA). How often each spelling is written in real files is not known.

The keys are compared trying the fewest relaxations first (each alone, then combined). Each relaxation used is disclosed as a finding in the NAME detail:

| Relaxation | Finding |
|---|---|
| none: same characters in source order | none |
| surname moved to the other end | `NAME_ORDER_VARIANT` |
| diacritics folded (Nguyễn = Nguyen; a kana voicing mark is no diacritic: ゴウダ ≠ コウダ) | `DIACRITIC_VARIANT` |
| controlled variant characters folded (鍾/鐘/钟, 傑/杰 … [the list](extraction-and-normalization.md#name-normalization)); distinct surnames such as 涂/塗 or 余/餘 never fold | `VARIANT_CHARACTERS` |

Otherwise the name is `PARTIAL`:

- `ROMANIZATION_VARIANT` when both names are romanized and read the same: every word segments into syllables (Hanyu Pinyin, Wade-Giles, Tongyong or passport spellings), the syllable counts agree and every syllable shares a Pinyin reading, in source order or with the surname moved. A hyphenated given name marks Taiwanese passport style, so its syllables read only in those systems.
- `NOT_COMPARABLE_CROSS_SCRIPT` when no subject and Profile key share a script; no similarity is computed.
- Otherwise `NOT_IDENTICAL_AFTER_NORMALIZATION` with the best Jaro-Winkler and the lowest Levenshtein distance over key pairs sharing a script, labelled SIMILAR or DISSIMILAR against that script's threshold. Both measures count code points; the Winkler prefix bonus applies only when the Jaro value exceeds 0.7.

### Native-script name conflict

The rule: [identity rules: native-script name conflict](../domain/identity-rules.md#native-script-name-conflict). A name is EXACT when any form agrees with any form, so without it a customer whose romanised name equals the Profile's while the Chinese characters differ (張文華 against 章文華, both Chang Wen-Hua) would read as an agreeing name with nothing against it. `NativeNames.Find` (called by `EvidenceBuilder`) records it as `NATIVE_NAME_CONFLICT`. A Han form is a name holding a Chinese character ([which forms count](extraction-and-normalization.md#name-normalization)), so a Profile with kana or hangul forms only has none; a masked form is read by `CjkText.IsMasked`. "May be the same" is compared at every position, in either name order, spaces and middle dots ignored, the alias included; "one character apart" is the shorter form being the longer with one character left out (張華 against 張文華).

"May be the same character" is wider than name equality: two characters fold equal under the name comparison's table, or they are joined, directly or through others, by `Data/possibly-same-characters.txt`, 169 pairs this project curated by hand: Simplified ↔ Traditional mappings of one to many that the equality table drops on purpose (余/餘, 后/後 …), Taiwan and Hong Kong variants, old forms and Japanese shinjitai. The list is closed and known incomplete; the full OpenCC variant tables are not in the repository.

The NAME evidence's detail lists `NATIVE_NAME_CONFLICT` after any relaxation finding, and its note shows the first contrasted pair, customer form first; the explanation opens the 相符／不一致 sentence with it. The code is among the pair's reason codes on whatever row. The [evidence score](scoring-rule.md#proposal-table) gives it a proposed −15 and the note `SCORE_CAPPED_NATIVE_NAME_CONFLICT`, left out with an agreeing document.

Known ways the signal is wrong, each a same person left to REVIEW: a variant pair neither table holds (喆/哲, kept apart from name equality on purpose); a vendor native form of an alias the bank does not hold, or of another person under a shared romanisation; a data-entry error in one character. The other way round, the list silences a different person whose characters differ only by a listed pair (余 against 餘). On invented probes all ten different persons are signalled, and four of twenty-one same-person pairs, all variants in neither table ([measurement](../plan/poc-delivery-plan.md#native-script-name-probes)). Whether the signal may conclude NO_MATCH is an [open question](../plan/open-questions.md#data-and-source).

## Temporal and role consistency

The rules: [identity rules: attribution and time](../domain/identity-rules.md#attribution-and-time); the role constraints in force are the [hard conflict gate](#hard-conflict-gate)'s.

### Age stated in a source

The rules: [identity rules: age stated in a source](../domain/identity-rules.md#age-stated-in-a-source). How an age is read, its closed forms and its unread ages: [extraction](extraction-and-normalization.md#ages-in-source-text). How it is compared (`StatedAgeCheck`):

- Age at time point = year of time point − birth year, minus 1 if the time point's month/day precedes the birthday; the time point used is disclosed. The comparison is made on the births the age allows ([two-year conflict on stated values](#two-year-conflict-on-stated-values)), so it is a ±2 age test except by a day at 29 February. An uncertain span's births are widened by two years.
- The STATED_AGE evidence is `AGE_DIFFERENCE_AT_REPORT`, a conflict, when at least one age read is far; otherwise `AGE_COMPATIBLE_AT_REPORT`, recorded like `TEMPORALLY_PLAUSIBLE`, when one is compatible; else `AGE_NOT_COMPARABLE`. Whether it concludes is `StatedAgeCheck.Concludes`.
- `AGE_NOT_COMPARABLE` is given without a full subject DOB (with a partial DOB and a report date the note shows the possible age range, `StatedAgeCheck.AgeRange`, not compared), for an event age (時年, 時 after the unit), and without a report date. A page dated only by its update date (`publishedOnSource` `UPDATE_DATE`) has none, since an update date can lie up to a year after the publication date, which makes a stated age look too young, toward a wrong conflict ([external sources](external-sources.md#identity-condition-score)); the date is shown, marked as an update date.
- Whether a mention is whole on its open side is judged by `WholeMentions.IsWholeMention`: format characters and combining marks are skipped and the character beyond them decides, a supplementary-plane or private-use character read whole. Its closed lists `SafePreceders` and `SafeFollowers` are kept short, characters that are also surnames (和, 向, 但) or end a given name (為 in 王有為) left out, so an incomplete list costs a REVIEW, never a conclusion.
- Both forms are read around every mention, so 30歲的張文華（45歲） gives both ages (`StatedAges.FindAll`). A received page's person shows an age only when the text states exactly one distinct certain age for the name.
- The bounds of a complete read ([the rule](../domain/identity-rules.md#values-stated-in-a-source)): the age reader searches the first 100 name forms (`StatedAges.SearchesEveryName`); the identifier reader of the [stated birth date](#birth-date-and-gender-stated-in-a-source) searches the first 20 forms of two characters or more, 200 occurrences of each, keeps 20 identifiers, reads 12 bracket items and 6 comma items, and looks 200 characters past the name (a bracket or an identifier list still open there is cut). `NewsStated.ReadsCompletely` records for each item whether any of these stopped its read, or whether a sentence naming the person holds an age marker that no closed form reads; one such item is enough.
- Full-width digits are read as their half-width value (`TextFolding.HalfWidthDigits`, [text cleaning](extraction-and-normalization.md#text-cleaning)) by every reader of an age or a date over news text, in the text and in the Profile's names alike. Digits of another script (٤٥) are no digits, and a run of ASCII digits that touches one (3٥, 3𝟝) is one mixed number and no age (`StatedAgeForms.AsciiDigits`). The English Profile notes read ASCII digits only.

### Birth date and gender stated in a source

The rules, their tables included: [identity rules: values stated in a source](../domain/identity-rules.md#values-stated-in-a-source), [birth date](../domain/identity-rules.md#birth-date-stated-in-a-source) and [gender](../domain/identity-rules.md#gender-stated-in-a-source). `NewsStatedCheck` sets the values written next to the Profile person's names against the customer's. They are read by the [identifier rules](watchlist-and-adverse-information.md#news-digest), not by the news models, which feed no decision.

- Birth date (`STATED_BIRTH_DATE`; 民國70年1月1日生, 70年次 and others): an agreeing date `NEWS_BIRTH_DATE_AGREES`; scattered news dates `NEWS_BIRTH_DATE_AMBIGUOUS`; none agreeing `NEWS_BIRTH_DATE_DIFFERENCE`, recorded alongside row 2 with UNIQUE support; the customer without a birth date gives no code, and the news date is shown. Every form the reader takes writes the date after the name, so the open side judged is the left (`NewsIdentifiers.Read` with `wholeMentions`).
- Gender (`STATED_GENDER`): the same gender `NEWS_GENDER_AGREES`; a different one `NEWS_GENDER_DIFFERENCE`, recorded alongside the row's code.

The comparison table has no row for news values: the note and code sit on the 出生日期 and 性別 rows, which keep the status of the Profile's own field. A conflict from the news is therefore named in the summary's 不一致 list (報導年齡, 新聞所載出生日期, 新聞所載性別).

**When the two sources disagree** ([the rule](../domain/identity-rules.md#when-the-sources-disagree)), the pair carries `ATTACHED_NEWS_DISAGREES_WITH_PROFILE` in `pairReasonCodes`, and the summary's 相符／不一致／無法比對 sentence ends by naming the news values that differ from the list record and saying that the attached news may be another person's.

Measured on a development set of annotated judgments (35 suspects with an annotated birth date, 34 with a gender; the customer set to the annotated value, then to another person of the same name): for the same person no conflict was raised; for the other person 33 of 35 birth dates and 30 of 34 genders gave the conflict.

### Several news items

A Profile can have several attached news files ([extraction](extraction-and-normalization.md#file-layouts)). The rules: [identity rules: several items](../domain/identity-rules.md#several-items). The note lists every distinct age reading; in the temporal check every item's report date is an event; the legal stage across items: [watchlist and adverse information](watchlist-and-adverse-information.md#several-news-items).

### Two-year conflict on stated values

The rule, its table included: [identity rules: two-year conflict on stated values](../domain/identity-rules.md#two-year-conflict-on-stated-values). `HardConflictGate` checks it for attached news of a list Profile, a received page (`WEB:` key) and a court judgment (`JY:` key). The differences keep their own codes (`NEWS_BIRTH_DATE_DIFFERENCE`, `AGE_DIFFERENCE_AT_REPORT`) and the conflict is `STATED_DOB_CONFLICT`; a page's birth date within two years is NEUTRAL, PARTIAL, `DOCUMENT_BIRTH_DATE_WITHIN_TOLERANCE`, with no score; a value not compared stays explicitly `AGE_NOT_COMPARABLE` or `SUBJECT_MISSING`.

- A birth date is compared by `PartialDate.IsMoreThanYearsApart` at its precision: 67年次 may be two years from 1980-05-20, 66年次 cannot. An age N at the report date stands for the births from the day after the date N + 1 years before up to the date N years before.
- Why a page and attached news differ within two years: on the synthetic pages agreement would lift 12 same-name strangers, while the conflict side concludes 10 strangers and no customer ([measurement](../plan/poc-delivery-plan.md#received-url-matched-against-the-customer)). On the synthetic list set the conflict concludes 34 pairs, none the same person ([measurement](../plan/poc-delivery-plan.md#synthetic-end-to-end-set)).
- Anonymised is a surname followed by 姓 and any noun (林姓男子) or by a short mark of the news digest (歐陽男); 姓 counts only right after the surname. Masked is a form holding 某, or one whose characters other than ideographs are all masks (歐陽○明).
- A pending impossible-role conflict (`IMPOSSIBLE_ROLE_AT_REPORTED_EVENT`) beside it does not hold the pair, by the gate's order.

List Profiles without a birth date of their own are the usual case for this rule: there the stated value is the only date, so it decides. The residual risk of closing the same person is accepted with the decision and not measured (the synthetic sets have no such text); it is to be checked on real labelled pages and news before the rule is relied on: (a) an age as of a past event written without 時年 in a later report (a retrospective, a reprint, an updated article); (b) an age counted the traditional way (虛歲, up to two years over), which sits on the boundary; (c) a wrong or late report date; (d) a typo in a stated age or birth date; (e) MEDIUM support for the same person (an agreeing employer) does not stop the conclusion.

## Hard conflict gate

The rules, their validation, their order and the source-quality downgrade: [identity rules: hard conflict gate](../domain/identity-rules.md#hard-conflict-gate). It is stage 1 of the policy, `HardConflictGate`; the validated reason codes are `HardConflictGate.ValidatedReasonCodes`, and each rule records its code as the pair's `hardConflict`.

| Rule | Reason code | Exercised by |
|---|---|---|
| impossible age at explicitly attributed event | `IMPOSSIBLE_AGE_AT_REPORTED_EVENT` | GC-01 |
| impossible role at explicitly attributed event (pending) | `IMPOSSIBLE_ROLE_AT_REPORTED_EVENT` | [AUG-01-01](../plan/poc-delivery-plan.md#augmented-cases) |
| Profile DOBs more than two years off, full dates | `FULL_DOB_CONFLICT` | unit tests; GC-06 not supplied |
| the same at year or month precision | `DOB_CONFLICT` | AUG-02-02 |
| stated values more than two years off | `STATED_DOB_CONFLICT` | unit tests, AUG-02-04, AUG-02-16 and both synthetic sets |
| opposite genders | `GENDER_CONFLICT` | unit tests and both synthetic sets |
| two Taiwan national IDs | `NATIONAL_ID_CONFLICT` | unit tests and AUG-11-02 |
| other document conflict (pending) | `DOCUMENT_IDENTITY_CONFLICT` | unit tests |
| death before the customer's birth | `DEATH_BEFORE_CUSTOMER_BIRTH` | unit tests and AUG-11-06 |

- Every set of rules that can hold together, for a customer with and without a date of birth, is checked for the order (`GateOrderTests`, Integration).
- The title list of the impossible role (董事, 董事長, 副董事長, 常務董事, 獨立董事, 監察人, Director, Supervisor) is pending approval; "Director of Marketing" is not a board director.
- The customer's national ID is looked for on the Profile by the loose identifier key ([documents](extraction-and-normalization.md#documents)). When the gate records `NATIONAL_ID_CONFLICT`, it is the DOCUMENT detail instead of `DOCUMENT_IDENTITY_CONFLICT`.
- The downgrade is `HardConflictGate.SourceQualityConcern` (pending approval), with `SOURCE_QUALITY_DOWNGRADE`; a role without its organisation is one with none or a placeholder (`SourceValues.IsOrganization`); the suspect Profile dates are recorded as `FIELD_CONFLICT:Date of Death` and `AMBIGUOUS:Date of Death`.

### Opposite genders

The rule: [identity rules: opposite genders](../domain/identity-rules.md#opposite-genders). The evidence is the GENDER prerequisite with CONFLICT and detail `GENDER_CONFLICT`; a page person's Profile has no gender field. On the synthetic list set it concludes 8 pairs that were REVIEW, all another person; on the real-shape set 3, all strangers ([measurement](../plan/poc-delivery-plan.md#synthetic-end-to-end-set)). Residual risk, accepted and not measured: how often a list's gender field is wrong on real Cases; a wrong field with only LOW or MEDIUM support concludes NO_MATCH on the same person ([open question](../plan/open-questions.md#identity-policy)).

### Implausible age at a dated document (advisory)

The rule: [identity rules: implausible age at a dated document](../domain/identity-rules.md#implausible-age-at-a-dated-document). `TemporalConsistency.ImplausibleAgeAtDocument` gives the TEMPORAL_ROLE evidence a CONFLICT with the advisory code `AGE_IMPLAUSIBLE_AT_DOCUMENT`, on [stage 3](#stage-3-table) row 1. With a DOCUMENT conflict that conflict's code comes first: the note and the explanation line still appear, but `AGE_IMPLAUSIBLE_AT_DOCUMENT` is not among the pair's reason codes (a known limit). The age threshold is `MinimumRoleAge` (14), the constant the role-table rule uses.

**From an attached item** (`ImplausibleAgeAtDatedDocument.RoleAChildCannotHold`, beside the item's stated reading; its closed word lists are `PublicTextReading/Ages/ImplausibleAgeWords.cs`):

- The header date is the media article's date line, a court release's 公告日 ([extraction](extraction-and-normalization.md#file-layouts)) or a received page's publication date; never a date in the body, a relative date, the vendor's review date or a page's update date.
- The role is a suspect or officer word standing directly before a whole mention of a full name form. Nothing else counts: not an event the news digest attributes, whose actor falls back to the last name earlier in the sentence (檢察官張文華今天起訴一名詐欺嫌犯 would read as the person indicted), and not 判處張文華有期徒刑, with no word before the name.
- A role word inside another word does not qualify (原被告, 準被告, 代位被告), nor after 非; the listed officer compounds do, and a case number before 被告 is not such a word.
- The silencing contexts (minor, guardian, civil or inheritance, nominal or misused name) silence the whole item on purpose: it is cheap and errs to silence, and a juvenile defendant, a minor heir or a minor whose name was used may be the young customer.
- The hint's sentence ends at 。！？；, a line end and the half-width ! ? ; too (`TextCharacters.SentenceOrLineEnds`), unlike the stated-age reading's (`CjkText.Sentences`; not unified, [decisions](../decisions.md#sources-and-list-types)).
- The reading is linear in the item; over 1,000 mentions of the Profile's names in one item the item is silent.

**From the Profile's English notes** (`TemporalConsistency.ImplausibleAgeInNotes`; word lists in `IdentityAdjudication/PairEvidence/Notes/NotesEventWords.cs`; [what is read and skipped](extraction-and-normalization.md#profile-notes)), read only when no attached item grounds the hint, because a bank reviewer concludes "not the same person: age" from exactly such dated acts:

- An event dated to the year suffices: the customer's oldest possible age is taken over every day the event can stand for (`MaxAgeAt` on the partial date).
- Notes over 100 date mentions or 32,767 characters (`ProfileNotes.MaxCharacters`) are silent.
- A far birth date the notes state is the review note [`NOTES_BIRTH_DATE_CONFLICT`](#birth-date-stated-in-the-profile-notes), and the hint stays beside it.

The TEMPORAL_ROLE note names the item (its place in the attached order) and its header date, or the notes' sentence and its event, with the role or act read and the customer's oldest age then; the explanation opens the pair's 相符／不一致 sentence with it and names it first among the conflicts (附加新聞日期時的年齡, 名單附註事件時的年齡). Row 1 REVIEW is LOW priority, HIGH when a Sanction condition is raised, so a pair that would otherwise sit on rows 3 to 5 moves down with the hint. The [evidence score](scoring-rule.md) lists its row at 0 points and no veto.

It stays advisory because its error rate is not measured on real labelled Cases with the bank's decisions ([open question](../plan/open-questions.md#data-and-source)). On the real-shape synthetic set the attached-item source hints 6 pairs, all strangers, and the notes source 3 strangers and none of 9 same-person traps ([measurement](../plan/poc-delivery-plan.md#real-shape-synthetic-set)), a check of the logic on chosen forms. Ways the hint can be wrong, were it a veto: (a) a vendor Profile that merges namesakes, one of them the customer; (b) a compatible stated age in another item does not cancel the hint; (c) a wrong header date (a load date, a reprint); (d) a customer birth date entered wrongly at the bank; (e) a minor used as a nominal officer, or whose name was used, when the item says nothing of it; (f) a sentence form the word lists do not know. From the notes, in addition: (g) the subject test is word-based at sentence level, so an unlisted co-accused lends its date to the person ("Chen and Lin were charged in 2005"); (h) a wrong year in the narrative, or a hearing's or an appeal's year in a sentence with an act word, is read as the event.

### Birth date stated in the Profile notes

The rule: [identity rules: birth date stated in the Profile notes](../domain/identity-rules.md#birth-date-stated-in-the-profile-notes); why it concludes nothing: [decisions](../decisions.md#identity-and-identification) (the reviews' telling rows are test rows: the sentences in `NotesBirthTests`, REVIEW; the blocks and the text layouts in `NotesBirthBlockTests`). `IdentityDecisionPolicy.Decide` runs the [hard conflict gate](#hard-conflict-gate) and, when it is silent, reads the notes' facts once with `HardConflictGate.NotesBirthFacts`; a far birth date there is `NOTES_BIRTH_DATE_CONFLICT`. The [contrastive explanation](#contrastive-explanation) reads the code and the notes gaps from the pair's result, not the notes again. How a birth sentence is read: [Profile notes](extraction-and-normalization.md#profile-notes).

- The near-year guard reads every four-digit number of the raw notes, date context or not (Passport shows 20 May 1980, 1980–, an event year), a year by every day it can stand for, and the ages aged 45, Age: 45, 45 years old. It is coarse on purpose: a full date two years and a day off, in a year within two of the customer's, is not recorded.
- The notes gaps (`PairNotes.NotesGaps`): notes over `ProfileNotes.MaxCharacters` (the reader's cap, checked again where they are read) are not read, with the finding `UNPARSEABLE:ProfileNotes`; notes the reader cut (`FIELD_TRUNCATED:ProfileNotes`) are read in their kept part. The finding is among the pair's stage 3 reason codes whatever the outcome. Over 100 date mentions the notes give no event, but these facts are still read.
- Accepted cost of the generous reading: a new line may split an appositive from its subject, so `His father,` / `Chang Wen-hua, was born in 1950.` holds the pair from MATCH on the father's date.
- The DATE_OF_BIRTH evidence keeps its status (PROFILE_MISSING) and direction, so no DOB rule reads it, and carries the code as its detail and a note naming the place and the date read. The explanation opens the 相符／不一致 sentence with it and names the conflict 名單附註所載出生日期. With a source-quality concern and no gate rule the codes are `SOURCE_QUALITY_DOWNGRADE` and the code. The [evidence score](scoring-rule.md#identity-score) gives no points and the note `SCORE_CAPPED_NOTES_BIRTH_DATE_CONFLICT`.

On the real-shape synthetic set it is recorded for 4 of 4 strangers and none of 10 same-person traps ([measurement](../plan/poc-delivery-plan.md#real-shape-synthetic-set)). Known limit: a merged namesake's far date, or a wrong year in the narrative, blocks a direct document match the pair would otherwise have (PROBABLE_MATCH instead of MATCH).

### Death before account opening

The rule: [identity rules: death before account opening](../domain/identity-rules.md#death-before-account-opening). `HardConflictGate.DeathBeforeAccountOpening` (called by `IdentityDecisionPolicy.Decide`) records `DEATH_BEFORE_ACCOUNT_OPENING`, a reason code of the pair that no evidence group carries. The account-opening date is 開戶日期 ([extraction](extraction-and-normalization.md#file-layouts)); the date of death comes from the Profile's 日期 rows; the order is `RealDates.Before`: a missing month or day never orders, so a death in the opening year by year only is not recorded. The deceased flag is 已故?.

The explanation opens the 相符／不一致 sentence with both dates and the code and names the conflict 名單死亡日期與開戶日期. The [evidence score](scoring-rule.md#identity-score) gives it no points and the note `SCORE_CAPPED_DEATH_BEFORE_ACCOUNT_OPENING`. Where the [direct name and birth match](#direct-name-and-birth-match) applies (`DirectNameBirthMatch.Read` is not null), it declines that match before the name's commonness is judged, so no `COMMON_NAME_NO_DIRECT_MATCH` follows.

On the real-shape synthetic set it is recorded for 2 of 2 strangers and none of 3 same-person traps ([measurement](../plan/poc-delivery-plan.md#real-shape-synthetic-set)). Ways it can be wrong, were it a veto: an account-opening date a system migration rewrote, an account re-opened or inherited under the same customer number, a wrong date of death on the Profile. Whether it may conclude is an [open question](../plan/open-questions.md#data-and-source).

## Decision policy

The outcomes and the order of the rules: [identity rules: outcomes](../domain/identity-rules.md#outcomes) and [order of the decision](../domain/identity-rules.md#order-of-the-decision). `IdentityDecisionPolicy.Decide` runs them in that order, for a person record from the source-quality check on through `PersonRecordDecision`; the codes are `DIRECT_ENTITY_IDENTIFIER_MATCH`, the gate's reason codes, `DIRECT_DOCUMENT_MATCH`, `DIRECT_NAME_BIRTH_MATCH`, `DIRECT_DOCUMENT_BIRTH_MATCH`, the stage 3 row's code, `FS_WEIGHT_MATCH` and `FS_WEIGHT_NO_MATCH`. A direct match has no stage 3 row. The [scoring rule](scoring-rule.md)'s score is carried by the explanation beside the decision. By default the match weight concludes MATCH at 23.61 or above and no NO_MATCH ([calibration weight](#calibration-weight)).

### Direct document match

The rule (B′; measured in the [scoring rule](scoring-rule.md#candidate-match-condition-b)): [identity rules: direct document match](../domain/identity-rules.md#direct-document-match) and [strong counter-evidence](../domain/identity-rules.md#strong-counter-evidence). `DirectDocumentMatch` gives MATCH with `DIRECT_DOCUMENT_MATCH` and `UNIQUE_IDENTIFIER_AGREEMENT`; the explanation names the agreement in document number, type and issuing country.

- **A document agrees**: the direct match and the DOCUMENT evidence share the same checks ([valid documents](extraction-and-normalization.md#documents); the types issued to one natural person are `TW_NATIONAL_ID`, `PASSPORT`, `TW_RESIDENT_CERTIFICATE`). The same number under another type is `SAME_IDENTIFIER_NATURE_UNCONFIRMED`, LOW support. A suspect date of death (`HardConflictGate.SuspectDeathDate`), a death flag against the date, and suspect national IDs while the DOCUMENT evidence is no conflict are checked in `IdentityDecisionPolicy.Decide` before the rule is tried; the unparseable findings of `HardConflictGate.SuspectSourceRecord` are not read by it.
- **Strong counter-evidence**, by code (`DirectDocumentMatch.NothingAgainst`): `DEATH_BEFORE_ACCOUNT_OPENING`, `NOTES_BIRTH_DATE_CONFLICT`, `UNPARSEABLE:ProfileNotes` and `FIELD_TRUNCATED:ProfileNotes` (these four read whatever the support), `NEWS_BIRTH_DATE_DIFFERENCE`, `NEWS_GENDER_DIFFERENCE`, `AGE_DIFFERENCE_AT_REPORT`, `DOB_CALENDAR_YEAR_PATTERN` (with a reissued number the birth date is the only brake), `NATIVE_NAME_CONFLICT`, `SOURCE_QUALITY_DOWNGRADE`, a `MODEL_READ` person, and any evidence group with conflict status or direction. A blocked pair carries the finding among its reason codes.
- **Not counter-evidence**, by code: `ROMANIZATION_VARIANT`, `PROFILE_MULTIPLE_DOB`, `DOB_AGREES_WITHIN_TOLERANCE`, `AGE_NOT_COMPARABLE`.

### Direct entity identifier match

The rule, all its conditions and whose each is: [identity rules: direct entity identifier match](../domain/identity-rules.md#direct-entity-identifier-match) and [decisions](../decisions.md#identity-and-identification). `EntityDecision.Decide` gives MATCH with `DIRECT_ENTITY_IDENTIFIER_MATCH` then `ENTITY_IDENTIFIER_AGREEMENT`; it runs before the gate and the source-quality checks of a Person record.

Registration number:

- **Comparable**: the subject's document and, for a legal person, its tax field read as a `REGISTRATION_NUMBER`, against the record's `REGISTRATION_NUMBER` documents, by the test every document rule uses (`EvidenceBuilder.AreComparable`).
- **The tax field's jurisdiction**: `EntityDecision.TaxRegistration` gives the tax field as one `REGISTRATION_NUMBER` of the jurisdiction `TaxJurisdiction` reads from 國籍. A value not read as a country is a cell not read wholly as countries (`EvidenceBuilder.ReadAsCountries`), or the reader's `AMBIGUOUS:國籍…` or `PLACEHOLDER_TEXT:國籍…` finding; a dash (`PLACEHOLDER_DASH`) is no nationality. The list search reads the tax field the same way (`IdentityDecisionPolicy.SearchIdentifications`).
- **Equal keys**: `IdentificationNumbers.ComparableKey`. Separators inside one number (`5391-7462`) are dropped; `0053917462` is another number; two space-separated parts of four or more characters read as two numbers and give no key.
- **Valid in its jurisdiction**: one table (`SharedKernel/Normalization/Identifications/RegistrationNumbers.cs`, a parameter place; Taiwan is the one profile). `TW` is a 統一編號, exactly 8 digits passing the Ministry of Finance check in force since 2023 (`IdentificationNumbers.IsValidBusinessNumber`): each digit times its weight 1,2,1,2,1,2,4,1, the digits of each product summed; valid when the total is divisible by 5, or, when the 7th digit is 7, when the total or the total + 1 is (53917462 totals 45; 10000073 totals 14, valid by 15).
- **One number of the registry on each side**: otherwise the ENTITY_IDENTIFIER evidence carries a note that the named side holds another number of the same registry.
- **An organisation record**: `SourceProfile.IsOrganisationRecord`. Known limit: a vendor that files a vessel under `Entity` is read as an organisation.
- **An affirmative legal person** (`ScreenedSubject.IsLegalPersonType`, beside the natural-person vocabulary in `PartiesAndLists/TypeWords.cs` and split as it is): every word is a legal-person word (法人, 財團法人, 社團法人, 公司, 企業, 機構, 團體, 組織, 非自然人, 非個人; company, corporate, corporation, entity, organisation, organization, legal person, legal entity, non individual, non natural person) or an allowed word around it, and at least one is a legal-person word. Types that are neither (個人獨資, 工作室, Juridical Person): an equal valid number from such a subject's tax field is PROBABLE_MATCH, and a related party of such a type has no registration number at all ([documents](extraction-and-normalization.md#documents)), so it is REVIEW.
- **Labelled a uniform number**: the label is kept as written (`PartyIdentification.TypeAsWritten`) and read by `IdentificationNumbers.IsUniformNumberLabel`: 稅號/統一編號, 統一編號, 營利事業統一編號 or 公司統一編號 (width, case and spaces folded). The generic labels (公司登記, 商業登記, Registration Number, Company Registration, Company Registration Number, Company Identification Number) read as `REGISTRATION_NUMBER` and do not conclude ([open question](../plan/open-questions.md#identity-policy)).
- **A jurisdiction read strictly**: `SourceValues.CountryValues(…, strict: true)` ([country roles](extraction-and-normalization.md#country-roles)).
- **Names that differ**: when the two sides are named and no pair of names is `FULL`, the ENTITY_IDENTIFIER evidence carries a note listing every name of each side, shown in the conclusion and in the identifier's comparison row.

IMO number:

- The comparable key drops an `IMO` prefix and the separators inside the number (`IMO 912-3453` and `9123453` are one number). Valid when the last digit is the last digit of d1×7 + d2×6 + d3×5 + d4×4 + d5×3 + d6×2 (`RegistrationNumbers.IsValidImo`).
- Both sides are a ship: `SourceProfile.IsVesselRecord`, and the subject's party type is one of the same words (`ScreenedSubject.IsVessel`). **Known gap:** the bank's customer export writes 個人 or 法人 as 客戶類型 and carries no kind for a ship, so no IMO number concludes until it does ([open questions](../plan/open-questions.md#identity-policy)).
- The evidence has detail `SAME_IMO_NUMBER` and the conclusion names the IMO number. On an organisation record with both kinds equal and valid there is no detail.

A pair left undecided because of another number on a side, or of differing numbers of the other kind, carries a note naming the reason, and an entity pair is worded as an entity (`很可能是同一實體`, `無法確定是否同一實體`).

### Direct document and birth match

The rule: [identity rules: direct document and birth match](../domain/identity-rules.md#direct-document-and-birth-match). `DirectDocumentBirthMatch` gives MATCH with `DIRECT_DOCUMENT_BIRTH_MATCH` and `UNIQUE_IDENTIFIER_AGREEMENT`.

1. **Document.** `DirectDocumentMatch.DocumentAgrees`, the DOCUMENT evidence UNIQUE.
2. **Full birth date.** DATE_OF_BIRTH EXACT HIGH, and `DirectNameBirthMatch.BirthAgrees` on the dates as supplied, which declines a 1 January.
3. **The names relate.** The NAME evidence EXACT, or PARTIAL with any detail but `NOT_COMPARABLE_CROSS_SCRIPT`, SIMILAR or DISSIMILAR (a one-character slip in a three-character Han name is DISSIMILAR at Jaro-Winkler 0.82).
4. **Nothing against the pair.** `DirectDocumentMatch.NothingAgainst`, then `HardConflictGate.SuspectSourceRecord`, whose unparseable findings the direct document match does not read. The notes' findings never meet this rule, since they need a Profile without a birth date.

The DOCUMENT evidence's note names the document by type and issuing country, never the number; the conclusion says the document, the full birth date and that the name differs, with the NAME evidence's detail; the alert summary gives the document and the birth date as the decisive evidence.

Another holder of the same document number (a reissued or recycled passport) passes only if the full birth date also agrees; the rule holds on none of the adversarial set's recycled-number kinds. The measurement (44 MATCH, 0 wrong) and its limits: [plan](../plan/poc-delivery-plan.md#direct-document-and-birth-match-measured).

**What it cannot tell apart** (known limits, not fixed and not in any generated set; [open questions](../plan/open-questions.md#identity-policy)):

- **A document number proves the document, not its holder.** A twin's or other relative's record into which the customer's document was copied, or a recycled number whose new holder shares the birth date, passes.
- **Several documents of one type.** A Profile listing several documents of the customer's type, one agreeing and the others different, passes: renewals look the same.
- **An estimated birth date written as a full date.** Only 1 January is read as a placeholder; a vendor's default on another day is not recognisable.

### Direct name and birth match

The rule: [identity rules: direct name and birth match](../domain/identity-rules.md#direct-name-and-birth-match). `IdentityDecisionPolicy` tries `DirectNameBirthMatch` after the direct document match: MATCH with `DIRECT_NAME_BIRTH_MATCH`. **TW is the only country with statistics.** As built for TW:

- **Name.** Which names qualify and when two agree is the country profile's (`Qualifies`, `Agree`). Han ideographs are the unified ideographs, Extension A, the compatibility and the supplementary ideographic planes (`CjkText.IsHanIdeograph`); any whitespace, separator, punctuation, mask, symbol or other script disqualifies a name, and so does a name that names nobody (王某某). Primary names and aliases are compared.
- **Birth date, as supplied**: before unreal or future dates are dropped; the same date supplied twice is one date (`BirthAgrees`). The findings that keep the pair out: `UNPARSEABLE:出生日期`, `UNPARSEABLE:Date of Birth`, `DATE_AFTER_ANALYSIS_DATE:dateOfBirth` / `datesOfBirth`.
- **Nationality**: findings such as `AMBIGUOUS:國籍 2`, `AMBIGUOUS:Citizenship` or `UNPARSEABLE:…`, and an unmapped value even without a finding (`TW / MarsRepublic`), keep the pair out; a placeholder (`-`) is no value.
- **Nothing against it**: `DirectDocumentMatch.NothingAgainst`; an uncertain document is one where both sides hold a comparable document and they differ, or the Profile shares the number elsewhere.
- **A common name** adds `COMMON_NAME_NO_DIRECT_MATCH` to the pair's reason codes. The numbers used are the NAME evidence's note, shown in the explanation and the JSON: `依 TW 姓名統計，讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 4,094 人計），估計同名同姓 43.2 人，上限 100`.

**Common-name estimate.** It is kept in layers, each in its own place:

- **Structure:** `PartiesAndLists/NameStatistics/NameFrequencyProfile` holds what a country's statistics are: which names qualify and when two agree, every plausible reading of a full name as surname and given part and how the two join, the table rows and their population. The TW profile is in `NameFrequencyProfiles`.
- **Registry:** `IdentityAdjudication/DirectMatches/NameFrequencyPolicy` is the registry of countries, each with its settings (`NameFrequencySettings`); `NameFrequencyCountry.Judge` holds a name's estimate against the limit (`NamesakeJudgement`).
- **Arithmetic:** `NameFrequencyProfile.Estimate` is the same for every country, given the dependence factor.
- **Parameters:** configuration supplies them, per country: `NameFrequency:<CC>:DependenceFactor`, a number in 1..1000 (TW default 5), and `NameFrequency:<CC>:MaxNamesakes`, a whole number in 1..1000000 (TW default 100).

The configuration is read in `Api/IdentityAdjudication/NameFrequencyConfiguration.cs` and passed, with the match weight's parameter set, in one value, `IdentityAdjudication/MatchWeights/IdentityRules` (`IdentityRules.Default` fills what is left out), through `CaseService` and `CaseAnalyzer.Analyze` to `IdentityDecisionPolicy.Decide`, the contrast, the explanation and the lineage. A value outside its range, a country without a profile, an unknown key or a number given as a section stops the start with a message naming the key and the range, so a mistyped key never leaves the defaults silently in force. The country code matches in any case; numbers are read in the invariant culture, digits only, with no sign, spaces or exponent. The numbers in force show in the NAME evidence's note and in the revision's [lineage](pipeline-api-and-batch.md#lineage-and-quality).

A new country needs a profile, a data file of rows `kind TAB gender TAB name TAB holders` (kinds `SURNAME`, `FULL` and the given-name kinds the profile names) with its entry in `THIRD-PARTY-NOTICES.md` and its licence, and its two numbers. `DirectNameBirthMatch` and the arithmetic do not change; a unit test proves it with an invented country.

For TW, the data is the published top-100 tables of 內政部戶政司《全國姓名統計分析》 (2023-10, reference date 2023-06-30; `Data/tw-name-statistics.txt`, [notices](../../THIRD-PARTY-NOTICES.md)): surnames, two-character and one-character given names per gender, and full names per gender. Table keys are folded as the name comparison folds them, and rows that fold to one key add up (鍾 152,552 + 鐘 28,759 = 181,311). For a qualifying full name and a gender:

- The readings (surname, given part) are exhaustive: a surname of one or two characters starting at any position, the given part every character after it. So a compound surname (歐陽淑芬) and married names with surnames in front (阮陳淑芬) are also read at their own surname. Adding readings can only raise the largest estimate or add a full-table hit. A known cost: an uncommon name whose second-to-last character is a common surname is refused (阮林澄, female, is estimated at 林＋澄 = 343.3), because 阮林澄 is also how a woman born 林澄 who married a 阮 is written.
- A name with no reading is one of one character; the note then says `姓名無法分出姓與名，無法估計`.
- Each reading, joined in the profile's order, is looked up in the gender's full-name table; a name found there counts as common, whatever its estimate.
- Per reading, S is the holders of the surname, or the surname table's 100th row (15,329) when it is not listed, and g the holders of the given part from the table of its length, or that table's 100th row (one character: 324 male, 824 female; longer: 4,094 male, 8,002 female).
- Estimate = DependenceFactor × S × g / Population, with Population = 23,373,283, rounded to one decimal; the rounded number is the one shown and compared, and it is common when it exceeds MaxNamesakes: 杜承恩 100.0 is not common; 傅志成 100.1 is. The largest over the readings decides and the note names that reading.

Among several agreeing names, a name in the full-name table counts as the most common. The match weight chooses differently on purpose, each choice the cautious one for its use ([calibration weight](#calibration-weight)).

**Why these numbers.**

- **The factor.** Against the published full names, surname share × given-name holders underestimates by a factor with median 2.6 (male) and 1.0 (female), up to 8.1, so the estimate is multiplied by 5. It is the requester's and awaits the user ([open questions](../plan/open-questions.md#identity-policy)).
- **The limit.** Among people who share a full name, the birth date is one of roughly 10,000 equally likely days, so about N/10,000 of such MATCHes name the wrong person, N the number of namesakes: at 100 about 1% at worst, at 500 about 5%. How 100 was decided: [decisions](../decisions.md#identity-and-identification).
- **Who it reaches.** For a given name outside the tables, the rule can apply to people whose surname is outside about the top 41 (male, 15% of the population) or the top 54 (female, 10%).

On the synthetic sets the rule concludes no MATCH, because their names are common ([scoring rule](scoring-rule.md#name-and-full-birth-date-without-a-document-opened-on-name-frequency-not-on-the-synthetic-sets)).

### Support strength

The levels: [identity rules: support strength](../domain/identity-rules.md#support-strength). Their calibration is pending GC-06/GC-07. The rough chance of an accidental agreement (u) behind the order: an issued document (UNIQUE) ≈ 0; a birth date to the day (HIGH) ≈ 1/22,000; to the month (MEDIUM) ≈ 1/700; the year only (LOW) ≈ 1/60; within two years (LOW) ≈ 1/9 for a five-year window of births over some 45 years (not measured).

### Stage 3 table

The table and what rules a row out: [identity rules: stage 3 table](../domain/identity-rules.md#stage-3-table). The reason code of each row:

| # | Reason code |
|---|---|
| 1 | the conflict's code, the first of `DOCUMENT_IDENTITY_CONFLICT`, `AGE_IMPLAUSIBLE_AT_DOCUMENT`, `AGE_DIFFERENCE_AT_REPORT`, `NEWS_BIRTH_DATE_DIFFERENCE` |
| 2 | `UNIQUE_IDENTIFIER_AGREEMENT` |
| 3 | `STRONG_SUPPORT_COMBINATION` |
| 4 | `CONSISTENT_AT_AVAILABLE_PRECISION` |
| 5 | `PARTIAL_SUPPORT_ONLY` |
| 6 | `NO_NON_PREREQUISITE_SUPPORT` |

- Recorded alongside the row's code: the codes that rule out rows 3 and 4 (`NEWS_GENDER_DIFFERENCE`, `NATIVE_NAME_CONFLICT`, `DEATH_BEFORE_ACCOUNT_OPENING`), `NOTES_BIRTH_DATE_CONFLICT` on whatever row, a stated-value conflict's code beside row 2, and `NO_BILATERAL_DIRECT_IDENTIFIER` whenever it applies.
- After the row is found, the [match weight](#calibration-weight) may conclude: MATCH (`FS_WEIGHT_MATCH` first, the row's codes after it, no row) or NO_MATCH (`FS_WEIGHT_NO_MATCH` first, the row kept).
- A pair the row leaves at REVIEW may carry `EVIDENCE_AGAINST_WITHOUT_SUPPORT` last, `NoMatchByWeight.AgainstWithoutSupport`: [evidence against without support](../domain/identity-rules.md#evidence-against-without-support).
- Whether a PROBABLE_MATCH is strong without a concluding rule, the [leaning toward MATCH](../domain/screening-and-sources.md#leaning-of-a-review), is established where the decision is made and carried on the identity result as `StrongWithoutConcludingRule` (`strongWithoutConcludingRule`, false by default; stored since format 17); `AssessmentPolicy` reads only it. For a person record `PersonRecordDecision` sets it on row 2 or 3 from `AgainstAnyMatch`, the one value that also refuses the direct document match; for an organisation or ship record `EntityDecision` sets it on an equal identifier that does not conclude when no identifier carries another number of its kind or a differing one of the other kind.

The table reproduces the Golden Cases: GC-01 is stage 1 NO_MATCH; GC-02 and GC-12 row 6, REVIEW; GC-03 and GC-11 row 4, PROBABLE_MATCH ([the cases](../plan/poc-delivery-plan.md#golden-cases)). Row 4 makes common names with a shared birth year, or a birth date within two years, PROBABLE_MATCH; that only raises review priority, and GC-07 (highly similar, final NO_MATCH) will show whether it needs narrowing.

### Calibration weight

The rule, when the weight may conclude and under which guards: [identity rules: match weight](../domain/identity-rules.md#match-weight); the ruling that puts it there: [decisions](../decisions.md#identity-and-identification). `IdentityAdjudication/MatchWeights/FellegiSunter.cs` computes the Fellegi-Sunter sum over the pair's compared evidence groups: each group gives one **level**, weighing log₂(m/u), where m is the share of same persons at that level and u the share of different persons at it by chance (computed as log₂ m − log₂ u, so it stays finite). The identity result carries it as `matchWeight`: the parameter version, the total and every term's level, m, u, weight, u source and the group it restates.

**Levels** (the definition is code; every number is in the parameter set):

| Group | Levels | No term |
|---|---|---|
| NAME | `EXACT`; `PARTIAL_READING` (`ROMANIZATION_VARIANT`); `PARTIAL_NEAR` (not identical, lowest edit distance between the names' keys sharing a script at most `nearNameEditDistance`, `NameComparison.LowestEditDistance`); `PARTIAL_FAR` (farther); `NATIVE_CONFLICT` (`NATIVE_NAME_CONFLICT`, which outranks the status) | `NOT_COMPARABLE_CROSS_SCRIPT`, missing |
| GENDER, NATIONALITY | `EXACT`; `DIFFERENT` (CONFLICT, or PARTIAL) | missing, uncertain |
| DATE_OF_BIRTH (support only) | `DAY` (HIGH), `MONTH` (MEDIUM), `YEAR` (LOW), `WITHIN_TOLERANCE` (`DOB_AGREES_WITHIN_TOLERANCE`) | a conflict (the gate's), the calendar pattern, `PROFILE_MULTIPLE_DOB`, missing |
| DOCUMENT | `AGREES` (support), `DIFFERENT` (conflict) | uncertain, not comparable, missing |
| STATED_GENDER, STATED_AGE | `AGREES` (EXACT), `DIFFERENT` (CONFLICT) | uncertain (the Profile's own field already agrees), missing |
| STATED_BIRTH_DATE | `AGREES` (support), `DIFFERENT` (conflict) | neutral (the Profile's own DOB agrees, ambiguous, a page within tolerance) |
| TEMPORAL_ROLE | `AGE_IMPLAUSIBLE` (the advisory `AGE_IMPLAUSIBLE_AT_DOCUMENT`) | anything else |
| OTHER_IDENTIFIER, EMPLOYMENT, RELATIONSHIP, COMPANY_ASSOCIATION, ADDRESS, ENTITY_IDENTIFIER | `SUPPORT_LOW`, `SUPPORT_MEDIUM`, `SUPPORT_HIGH`, `SUPPORT_UNIQUE` | not support |

A level key is `GROUP:LEVEL` (`NAME:PARTIAL_FAR`); `FellegiSunter.AllLevels` lists all 46. A level the parameter set does not give weighs 0 and is listed with m and u null, never guessed, with one exception: where the set gives `NAME:PARTIAL_FAR` nothing and `NAME:PARTIAL_NEAR` weighs against, a far name takes the near name's m, u and weight, and its term names `NAME:PARTIAL_NEAR` in `parametersFrom`. The trained default needs it: no same person had a far name, so `PARTIAL_FAR` was not retained, while `PARTIAL_NEAR` weighs −2.35.

**One term a fact.** Which groups restate which fact is structure in code (`FellegiSunter.RestatementFamilies`): gender (GENDER, STATED_GENDER) and birth (DATE_OF_BIRTH, STATED_BIRTH_DATE, STATED_AGE). Within a fact the first group in the set's `facts` order that gives a level key stands for the fact, whether or not the set weighs that level; every other group's level is still listed, with weight 0, m and u null and `restates` naming the group that stands for it.

**u from the pair.** For k ≥ 2 Profile DOBs a DATE_OF_BIRTH level's u is max(u, min(k·u, `severalDatesUBound`)). Where the [direct name and birth match](#direct-name-and-birth-match)'s statistics apply to the pair, `NAME:EXACT` takes as u the largest namesake estimate among the agreeing names (at least one) over the population the tables count, with the source `NAME_STATISTICS:<country>` (`FellegiSunter.NameFrequencyU`); a name in the full-name table does not count as the most common here, since the exact-name term must never be larger than the commonest agreeing name allows. Where either u passes an agreeing level's m, the term weighs 0 and keeps the m and u used (`FellegiSunter.Weight`); under the default set neither does.

**The parameter set** (`FellegiSunterParameters`) is the one home of every number and policy list the weight and its two rules read. The default is `fs-synthetic-2-t1` (`FellegiSunterParameters.Default`, written in Core's code): the trained set `fs-synthetic-2` (`tools/Aml.MatchEval/fs-synthetic-2.json`; [how it was trained and what it shows](../../tools/Aml.MatchEval/FS-SYNTHETIC-2.md)) with the upper threshold set and nothing else changed, which a test keeps so. It weighs 12 of the 46 levels. A parameter file is read and written by `FellegiSunterParameterJson` (`Aml.Infra`, `IdentityAdjudication/MatchWeights/`), which calls the record's own checks (`Validated`).

**The thresholds** are derived by the requester's rule: one bit beyond the worst wrong pair seen in any measured set, the training set included. The highest weight of a different person the weight could conclude was 22.61, the lowest of a same person −6.07, giving 23.61 and −7.07. **In force in the default set: `matchAtOrAbove` 23.61 only; `noMatchAtOrBelow` is null**: every measured pair that reached −7.07 rested on one document, and a document id is not an origin, so two reports about one namesake would pass the one-document guard ([decisions](../decisions.md#identity-and-identification), [measurement](../plan/poc-delivery-plan.md#match-weight-thresholds)). To set it, the product would need an origin for a news item (at least a content hash of the folded text, and a way to group near-copies) and a rule that the stated values are attributed to the Profile's person rather than a namesake ([open questions](../plan/open-questions.md#technology-governance)). A supplied set may set it at the bank's own risk. Both are to be derived again when labelled real pairs exist.

**Evidence sources.** Evidence read from a text names the documents it rests on (`Evidence.Sources`, `sources` in the JSON; null for evidence not read from a text). A source is named by the id the explanation lists it by (`NewsItem.SourceId`): an attached item's own id (`ItemId`) when it is not blank, else `<key>#news` for the Profile's first item and `<key>#news-<n>` for the n-th; a received page's page id; the Profile notes `<key>#notes`. The sources are the documents stating the value the outcome rests on:

| Evidence | Sources |
|---|---|
| `STATED_GENDER` (only one gender read across the items) | every item stating that gender |
| `STATED_BIRTH_DATE` agreeing (`NEWS_BIRTH_DATE_AGREES`) | the items stating a date that agrees with the customer's |
| `STATED_BIRTH_DATE` differing (`NEWS_BIRTH_DATE_DIFFERENCE`, `DOCUMENT_BIRTH_DATE_WITHIN_TOLERANCE`) | the items stating a date that does not agree |
| `STATED_BIRTH_DATE` ambiguous, or the customer without a birth date | every item stating a date |
| `STATED_AGE` | the items with an age of the outcome that stands: a far age for `AGE_DIFFERENCE_AT_REPORT`, a compatible one for `AGE_COMPATIBLE_AT_REPORT`, else one not comparable |
| `TEMPORAL_ROLE` `AGE_IMPLAUSIBLE_AT_DOCUMENT` | the item the hint read, or the notes |

**NO_MATCH by the weight** (`FS_WEIGHT_NO_MATCH`; [the conditions and the one-document guard](../domain/identity-rules.md#no_match-by-the-weight)). The threshold is `noMatchAtOrBelow`; a fact is informative when its own term is at or below `informativeNegativeWeight`, and `minimumNegativeGroups` of them are needed; the blocking strength is `noMatchBlockingSupport`; an uncertain Profile birth date is `DOB_CALENDAR_YEAR_PATTERN`, `PROFILE_MULTIPLE_DOB` or scattered DOBs. The one-document guard is `NoMatchByWeight.NegativesRestOnOneDocument`: a text-read fact is a `STATED_*` group, or evidence that names its sources. Where it changed the outcome, `FS_WEIGHT_NEGATIVES_ONE_DOCUMENT` follows the row's codes.

**MATCH by the weight** (`FS_WEIGHT_MATCH`; [the conditions](../domain/identity-rules.md#match-by-the-weight)). The threshold is `matchAtOrAbove`; the groups are `discriminatingGroups` at `matchSupportStrength`; what stands against the pair is what blocks the [direct document match](#direct-document-match), and any term at or below `informativeNegativeWeight`. A pair the direct name and birth match applied to and refused is closed (`DirectNameBirthMatch.Read` returns its verdict): without this the weight would reach 23.61 up to about 149 estimated namesakes, above that rule's limit of 100. The refusal is said by `COMMON_NAME_NO_DIRECT_MATCH` for a common name, and otherwise by `DIRECT_NAME_BIRTH_NOT_MET`, added only where it changed the outcome. The 1 January refusal where no name agrees as written is `DirectNameBirthMatch.RestsOnFirstOfJanuary`; under the default set such a pair never reaches 23.61, but a supplied set may weigh the day alone past its threshold.

**The fields**, each with the default set's value. "A safe bound" marks a field validation also checks against one of the [safe bounds of the parameter set](../domain/identity-rules.md#safe-bounds-of-the-parameter-set).

| Field | Default | What it steers | Refused when |
|---|---|---|---|
| `version` | `fs-synthetic-2-t1` | the name on every weight and in the lineage | missing or blank (never taken from the default); a safe bound (below) |
| `levels` | the trained table, 12 levels | m and u per level key | null; an unknown key; a level without its m and u; m or u outside (0, 1); a safe bound (an empty table must give both thresholds null; each level's sense in `FellegiSunter.Senses`) |
| `noMatchAtOrBelow` | null | the lower threshold; null: the weight concludes no NO_MATCH | not finite; a safe bound |
| `matchAtOrAbove` | 23.61 | the upper threshold; null: the weight concludes no MATCH | not finite; a safe bound |
| `nameFrequencyAsU` | true | `NAME:EXACT` takes the name statistics' u where they apply | — |
| `minimumNegativeGroups` | 2 | the fewest informative negative facts a NO_MATCH needs | a safe bound |
| `informativeNegativeWeight` | −1 | a term at or below it is informative negative (both rules) | not finite; 0 or above |
| `noMatchBlockingSupport` | `MEDIUM` | support at this strength or stronger, in any group, blocks a NO_MATCH | not a strength code; a safe bound |
| `matchSupportStrength` | `HIGH` | the strength a discriminating group's support needs for a MATCH | not a strength code; a safe bound |
| `discriminatingGroups` | every group but NAME, GENDER, NATIONALITY and the STATED_* groups | the groups whose support counts for a MATCH | null or empty; a safe bound |
| `facts` | `[[GENDER, STATED_GENDER], [DATE_OF_BIRTH, STATED_BIRTH_DATE, STATED_AGE]]` | each restatement family's order of precedence | a safe bound (only the stated groups' order is free) |
| `severalDatesFactor` | true | a DATE_OF_BIRTH level's u is multiplied by the number of Profile birth dates | — |
| `severalDatesUBound` | 0.999999 | the cap on that product | outside (0, 1) |
| `nearNameEditDistance` | 1 | the edit distance up to which a PARTIAL name is `PARTIAL_NEAR` | below 0; a safe bound |
| `farNameTakesNearWeight` | true | a far name the set does not weigh takes the near name's term where that weighs against | — |

Strengths and groups are written as one exact code each (`MEDIUM`, `DATE_OF_BIRTH`); a number, another casing or a list is refused.

**What stays code, on purpose:** the level keys and how evidence maps to a level; that the several-dates factor applies to the DATE_OF_BIRTH levels only; the guards that reuse the product's own rules; and that a gate rule or a direct match decides first. Nothing in the weight's code is country-specific.

**A partial file.** `Identity:FellegiSunterParameters`, a file path read in `Api/IdentityAdjudication/MatchWeightConfiguration.cs`, replaces the default at startup. Every field the file leaves out takes the default set's value, except that a `levels` object given replaces the whole table (a trained table is one coherent whole, never merged). **A file that leaves a threshold out inherits the default's value**: to keep the weight from concluding, a file sets both thresholds to `null`. The host logs at start the version in force and each threshold's value or "not set" (`MatchWeightConfiguration.LogInForce`). A supplied file may not use the default set's version nor an earlier default's (`FellegiSunterParameters.EarlierDefaultVersions`; a new default set adds its predecessor's), so the lineage always tells them apart. A file that cannot be read, a wrong shape, an unknown field or any refusal above stops the start with what is wrong; the same checks apply to a set built in code. The revision's lineage names the version in force (`matchWeightParameters`).

The explanation's key evidence says the conclusion as a reader checks it: each group with its level, weight and, for the name, where its u came from or the level whose parameters a far name borrows; the total against the threshold; and the parameter version. The Case report has no weight column.

The product only weighs; it estimates nothing. A parameter set is estimated outside it by `tools/Aml.MatchEval` (`fs-train`, [funnel experiments](../plan/funnel-experiments.md#the-trained-parameter-sets)). Limits of the default set:

- **Generated Cases.** Its m and u are the generator's assumptions; the independent verification found a measured "zero wrong" untested. That is why both rules carry guards.
- **A threshold above the error bound.** No wrong pair in 74 concluded MATCH, counted before the refusal guard above, bounds the error rate at 4.1 %, above the 1 % limit `fs-train` holds a cut to; the upper threshold is in force by the user's ruling, not by that bound.
- **Little is left to its MATCH side.** Re-measured with the guard it concludes 0 pairs on every set. Without the name statistics' u its weighted levels sum to about 8.6 at most, so 23.61 needs a rare exact name with a HIGH support other than a shared full birth date.
- A level's weight is computed as log2 m minus log2 u, never as the log of m / u, so it stays finite for every m and u in (0, 1), the smallest included.

## Reason code registry

Only codes in the code catalog may appear in decisions. The catalog (`Core/Cases/Codes/CodeCatalog.cs`, served by `GET /api/v1/codes`) is the one registry: each code's name, meaning, emitter and the section of this or another spec that defines it. A new code is added there with the rule that emits it. Comparison findings are evidence details, not decision reason codes: they explain an evidence status and never change a row on their own. `NATIVE_NAME_CONFLICT` and `NOTES_BIRTH_DATE_CONFLICT` are both.

## Explainability

What every decision records and restates: [case and explanation: the explanation](../domain/case-and-explanation.md#the-explanation), [its lineage](../domain/case-and-explanation.md#lineage) and [its codes](../domain/case-and-explanation.md#codes). Retrieval scope is not recorded.

### Contrastive explanation

What the contrast (`wouldChangeIf`) says, what it never names and when it is empty: [case and explanation: what would change the decision](../domain/case-and-explanation.md#what-would-change-the-decision). `DecisionContrast.Of` assumes agreement and conflict for a document of the same type and issuing country, or for a full DOB, and lists an outcome only when it differs from the present decision or row.

- **A document assumption** re-runs the [stage 3 table](#stage-3-table) and the match weight's rules with other evidence fixed, and the direct matches against what the pair's result records. An agreeing document gives a [direct document match](#direct-document-match) where it would hold, else a [direct document and birth match](#direct-document-and-birth-match), REVIEW if it would make the national-ID data suspect, `FS_WEIGHT_MATCH` where the weight would conclude, or row 2 otherwise. It is assumed only of the customer's own type, so a customer holding a document of a type not issued to one person gets no such line.
- **A conflicting document**: if the customer has a valid Taiwan national ID and the Profile has no `TW_NATIONAL_ID`, the contrast assumes a valid Profile ID at least three positions away whose gender digit does not contradict the Profile, and lists `NATIONAL_ID_CONFLICT` with NO_MATCH, or REVIEW when the [source-quality downgrade](#hard-conflict-gate) applies. If the customer's ID already appears elsewhere on the Profile, it is not listed.
- **An agreeing full DOB** re-runs the whole decision (`Decide`, under the numbers in force) on the pair as supplied with that date. A customer with a full date gives it to the Profile, which then holds that date alone; else the customer is given the Profile's one full date, the Profile's other dates kept; else both sides are given the second day of the month one side gives (January where it gives the year only), or any real date: never a 1 January, on which no birth match concludes.
- **A full DOB more than two years off** is listed as the stage 1 `FULL_DOB_CONFLICT` (NO_MATCH, no row), without a re-run and without re-checking the source-quality downgrade. Scattered Profile DOBs give no such line, also when one fits the calendar pattern.
- For GC-03 (row 4), document agreement gives the direct match, document conflict moves the pair to row 1, and a full DOB more than two years off gives the stage 1 conflict; a full DOB that agrees keeps row 4 and is not listed.
- The wording of each line (`若同類證件相符：身分判斷移至第三階段第 2 列 …`) is on the business confirmation list; changing it touches the text only, not the rule.
