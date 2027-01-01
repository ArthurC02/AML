# Pair evidence

Decided here: how one screened subject is compared with one Profile, group by group, and which codes and details the evidence carries.
Code: `EvidenceBuilder.Build` in `src/Aml.Core/IdentityAdjudication/PairEvidence/`; the result is a `ComparedPair`.
Rules: [evidence](../../domain/comparison-rules.md#evidence) and [comparison rules](../../domain/comparison-rules.md). What text states next to a name: [values stated in news](values-stated-in-news.md). What the evidence decides: [identity decision](identity-decision.md).

## Evidence groups

- NAME, GENDER and NATIONALITY carry direction `PREREQUISITE`; a pair without a direct identifier on both sides records `NO_BILATERAL_DIRECT_IDENTIFIER`.
- All measures of one name (Jaro-Winkler, Levenshtein, exact) are features inside the one NAME group. Both distances compare at most the first 256 characters, since their cost is the product of the lengths.
- `OTHER_IDENTIFIER` comes from the Profile's `其他識別碼` table. A reference number that passes the national-ID checksum is still one (GC-12), shown as `NOT_A_DOCUMENT`.
- A comparison finding (a detail such as `ROMANIZATION_VARIANT` or `NOT_COMPARABLE`) explains an evidence status and never changes a row on its own. `NATIVE_NAME_CONFLICT` and `NOTES_BIRTH_DATE_CONFLICT` are both a detail and a reason code.

### Kinds of subject and record

- `TypeWords.HoldsNaturalPerson` reads a party type and a Profile's record type by one closed vocabulary (the lists in `TypeWords.cs`): the value must hold a natural-person word and nothing but the allowed words around it. So 非自然人, 個人工作室, 個體戶, Sole Trader and Natural Person (sole proprietor) are not natural persons.
- `ScreenedSubject.IsLegalPersonType` reads the legal-person vocabulary the same way. Types neither reads (個人獨資, 工作室, Juridical Person) are not compared as persons and conclude on no registration number.
- Extend these lists with care: an unrecognised word costs a REVIEW, a legal person read as a natural one is the costly error. No list of legal-person words can be complete, which is why the natural-person list is the closed one.
- The Profile reader writes `Person` when the record type is absent. An organisation record is `IsOrganisationRecord`, a vessel `IsVesselRecord`; a blank or unknown word is neither.
- Known limit: a vendor that files a vessel under `Entity` is read as an organisation.

## Comparison measures

What is not obvious from `EvidenceBuilder`:

| Group | Measure and codes |
|---|---|
| IDENTITY_DOCUMENT | type, issuing country and number together. Another number under the same key is `DOCUMENT_IDENTITY_CONFLICT`, or `NATIONAL_ID_CONFLICT` when the gate's rule holds. Another type or country is `NOT_COMPARABLE`, which does not block stage 3 row 4. The same number under a type not issued to one person is LOW, `SAME_IDENTIFIER_NATURE_UNCONFIRMED` |
| ADDRESS | city-to-floor key, else token Jaccard (`AddressCompare.JaccardThreshold` only labels SIMILAR or DISSIMILAR). Always UNCERTAIN: neither source gives a validity period |
| EMPLOYMENT | same employer over periods that overlap under every reading is MEDIUM; a missing start, or an end before the start, counts as no common period. The bank export has an occupation category only, which against Profile roles is `NOT_COMPARABLE` and does not block row 4 |
| OTHER_IDENTIFIER | equal is LOW, `SAME_IDENTIFIER_NATURE_UNCONFIRMED`; a different number or a placeholder is UNCERTAIN |
| TEMPORAL_ROLE | the subject's oldest possible age at every dated role start and report date: `TEMPORALLY_PLAUSIBLE` (neutral) when each reaches `IdentityParameters.MinimumRoleAge`; the gate's code when a role is impossible |
| RELATIONSHIP, COMPANY_ASSOCIATION | the same relation (`ProfileRelations`) and an EXACT name: MEDIUM for relatives, LOW for companies. The Profile's employer goes to EMPLOYMENT. The bank export gives no relatives of a person |

- A senior manager is compared without the relation, because bank and list word the post differently (負責人, Director): `SAME_NAMED_SENIOR_MANAGER`. The managers come from the related-party file of the customer's own Case; a manager who is screened is also a Case of their own.
- Values of different or unknown periods are UNCERTAIN and neutral, and the explanation says the source relationship is unknown.

## Real dates

The rule: [dates](../../domain/comparison-rules.md#dates).

- `RealDates.Keep` checks every structured date before anything is compared, by the one test `PartialDate.IsRealDate(asOf)`. A date that fails is left out with a finding on its own side: `UNPARSEABLE:<field>` for a placeholder or an impossible year, `DATE_AFTER_ANALYSIS_DATE:<field>` for a later one. A future end of a role or an employment is left out too.
- `DATE_AFTER_ANALYSIS_DATE` is not a source-quality concern; `UNPARSEABLE` is one (`SourceProfile.IsSuspect`).
- Dates and ages read from news are checked where they are read (`statedBirthDate`, `statedAge`).
- `ScreenedPair.AsOf` is the analysis date: the clock's time in the zone `Analysis:TimeZone` (an IANA id, default `Asia/Taipei`), read once at the host's start. An unknown id stops the start.

## Birth-date tolerance

The rule and its boundary: [birth-date tolerance](../../domain/comparison-rules.md#birth-date-tolerance) and [the calendar pattern](../../domain/comparison-rules.md#the-calendar-pattern). `EvidenceBuilder.DateOfBirthEvidence` compares the customer's date with the Profile's own field; the tolerance is `IdentityParameters.DobToleranceYears`, the boundary `PartialDate.IsMoreThanYearsApart`.

| Outcome | Code |
|---|---|
| agrees at the precision both sides have | none, or `BIRTH_YEAR_MATCH_FULL_DATE_NOT_COMPARABLE` |
| not equal, within two years (PARTIAL, LOW) | `DOB_AGREES_WITHIN_TOLERANCE`; the note says how far apart |
| the calendar pattern (NEUTRAL, UNCERTAIN) | `DOB_CALENDAR_YEAR_PATTERN` |
| every value further | `FULL_DOB_CONFLICT` with a full date on both sides, else `DOB_CONFLICT` |
| agrees with one of scattered Profile dates (neutral) | `PROFILE_MULTIPLE_DOB` |

- **Calendar pattern**: 民國 70 is 1981, misread as 1970. The offsets are one list, `EvidenceBuilder.CalendarYearOffsets`. The code is always among the pair's reason codes. A source that clamps 29 February to 28 February does not fit the pattern.
- The scattered cut-off (`ScatteredDobCount`, `ScatteredDobSpanYears`) is a placeholder, not calibrated.

Accepted costs of the tolerance:

- A same-name stranger born within two years reads as a birth-date agreement and can reach PROBABLE_MATCH.
- A Profile date entered more than two years wrong, and not by the calendar pattern, concludes NO_MATCH on the right person without a reviewer.
- A placeholder day on the list (1 January for a year-only value) is compared as a full date here.

## Name comparison

The rule: [names](../../domain/comparison-rules.md#names). `NameComparison.CompareNames` compares every subject name with every Profile name, aliases included. How a name becomes a key, and the masks and variant characters: [normalization](../parties-and-lists/normalization.md).

- Relaxations are tried fewest first, each alone and then combined, and each one used is disclosed in the NAME detail: `NAME_ORDER_VARIANT`, `DIACRITIC_VARIANT`, `VARIANT_CHARACTERS`. A kana voicing mark is no diacritic (ゴウダ is not コウダ).
- **Spaces are dropped by design**, so Li Ang and Liang are EXACT. Such a pair never concludes by itself, and a rule that never equates one word with several was measured worse: it loses half of the same-person spellings (Chang Wenhua, CHANGWENHUA).
- `ROMANIZATION_VARIANT`: both names romanized, every word segments into syllables of a known system, the counts agree and every syllable shares a Pinyin reading, in source order or with the surname moved. A hyphenated given name marks Taiwanese passport style, so its syllables read only in those systems.
- `NOT_COMPARABLE_CROSS_SCRIPT`: no names in a shared script; no similarity is computed.
- `NOT_IDENTICAL_AFTER_NORMALIZATION` otherwise. SIMILAR or DISSIMILAR (`NameSimilarityThreshold`, not calibrated) is a label for the reader; no rule reads it.

### Native-script name conflict

The rule: [native-script name conflict](../../domain/comparison-rules.md#native-script-name-conflict). `NativeNames.Find` records `NATIVE_NAME_CONFLICT` when romanized names agree over different Chinese characters (張文華 against 章文華, both Chang Wen-Hua). The note shows the first contrasted pair, customer form first.

- "May be the same character" is wider than name equality: the comparison's fold, joined transitively with `IdentityAdjudication/Data/possibly-same-characters.txt`. That list is curated by hand (余/餘, 后/後, regional variants, old forms, shinjitai), closed and incomplete.
- A character pair added to that list only silences the conflict; it never makes names equal.
- Known ways the signal is wrong, each the same person left to REVIEW: a variant pair in neither table (喆/哲, kept out of name equality on purpose); a vendor's native form of an alias the bank does not hold, or of another person under a shared romanization; a data-entry error in one character.
- The other way round, the list silences a different person whose characters differ only by a listed pair (余 against 餘).

## Organisation name comparison

The rule: [legal persons](../../domain/legal-persons.md#organisation-names). `OrganisationNames.Compare` runs when `SourceProfile.ComparesNamesAsOrganisation` holds; words and numbers are in `OrganisationNameWords`.

- **Stem**, in this order: trailing Latin legal-form words go, never the last remaining word ("Acme Co., Ltd." is ACME; "Inc" alone stays; "S.A." splits into single letters and stays); then a trailing branch part; then one trailing Chinese legal form.
- **Branch**: when a head-office word is followed by a tail of at most `MaxBranchTail` characters ending in a branch marker, the whole tail goes (某某銀行高雄分行 is 某某銀行); otherwise only the marker.
- **Legal form**: the longest suffix decides, and goes only when something is left; no shorter one is tried in its place.
- Trade words (銀行, 人壽, 證券, 集團, 控股) are not legal forms: 某某世華銀行 and 某某世華 are different stems.
- A stem of two or three characters (`SHORT_STEM`) is weak, because it is often another firm's: LOW priority, and no key of the list search.

| Level | NAME evidence |
|---|---|
| `FULL` | EXACT, `ORG_NAME_FULL` |
| `STEM` | PARTIAL, `ORG_NAME_STEM` |
| `SHORT_STEM` | PARTIAL, `ORG_NAME_STEM_SHORT` |
| `DIFFERENT` | CONFLICT without a detail |
| `CROSS_SCRIPT` | UNCERTAIN, `NOT_COMPARABLE_CROSS_SCRIPT` |
| `SUBJECT_UNNAMED`, `PROFILE_UNNAMED` | missing on that side |

- A vessel keeps the person-name comparison: a ship's name has no legal form or branch.
- **A firm named on a received page** (key `WEB:<documentId>-F<n>`) is an `Entity` record with names only. NAME is compared as above; the other comparison rows say the field is not read for a firm. A direct call for a pair that is no candidate gives `NON_PERSON_SUBJECT_REVIEW`.

## Birth date stated in the Profile notes

The rule: [birth date stated in the Profile notes](../../domain/comparison-rules.md#birth-date-stated-in-the-profile-notes). `ComparedPair.WithNotesBirth` runs only after the hard conflict gate was silent and records `NOTES_BIRTH_DATE_CONFLICT`. How the notes are parsed: `Notes/NotesEvents.cs`.

- The guard against a near year is coarse on purpose: it reads every four-digit number of the raw notes, date or not (a passport number, an event year), and any stated age. So a full date two years and a day off, in a year within two of the customer's, is not recorded.
- Notes over `ProfileNotes.MaxCharacters` are not read (`UNPARSEABLE:ProfileNotes`); notes the reader cut are read in the kept part (`FIELD_TRUNCATED:ProfileNotes`). Both block an automatic MATCH and stay among the stage 3 reason codes whatever the outcome.
- Over 100 date mentions the notes give no event, but these facts are still read.
- Accepted cost of the generous reading: a new line can split an appositive from its subject, so `His father,` / `Chang Wen-hua, was born in 1950.` holds the pair from MATCH on the father's date.
- Known limit: a merged namesake's far date, or a wrong year in the narrative, blocks a direct identification match.
- The DATE_OF_BIRTH evidence keeps its status (PROFILE_MISSING) and direction, so no date-of-birth rule reads it; it carries the code as its detail.

## Death before account opening

The rule: [death before account opening](../../domain/identity-rules.md#death-before-account-opening). `ScreenedPair.DiedBeforeAccountOpening` gives `DEATH_BEFORE_ACCOUNT_OPENING`, a reason code of the pair that no evidence group carries.

- The order is `PartialDate.IsBefore`: a missing month or day never orders, so a death known to the opening year only is not recorded.
- Where the direct name and birth match applies, this note declines it before the name's commonness is judged, so no `COMMON_NAME_NO_DIRECT_MATCH` follows.
- Why it is no veto: a system migration can rewrite the opening date, an account can be re-opened or inherited under one customer number, and a Profile's date of death can be wrong.
