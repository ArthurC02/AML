# Candidate retrieval

Decided here: which Profiles, and which persons of a text, become candidates of a Case, and how a name is searched in the list database.
Code: `src/Aml.Core/PartiesAndLists/Retrieval/ProfileIndex.cs`; a Case's own search is `CaseListSearch` in `src/Aml.Services/Cases/CaseJobs/`.
Rules: [candidates and Profiles](../../domain/identity-rules.md#candidates-and-profiles). Names are compared by the [name comparison](pair-evidence.md#name-comparison).

## Where candidates come from

| Source | Use |
|---|---|
| the bank's candidate table | input of `POST /api/v1/cases`; the default |
| the list search of the Case (`searchList`) | the system finds candidates itself, beside the table |
| `SOURCE_PAGE` | persons and firms of a page the Case names in `pageUrls` ([page reading](../public-text-reading/page-reading.md)) |
| `SOURCE_SEARCH` | the same for a page the [grounding search](../search/grounding-search.md) found; a page the input also names is `SOURCE_PAGE` |
| `SOURCE_JUDGMENT` | the same for a [court judgment](../public-text-reading/court-judgments.md) the Case's lookup found |

- Only the last three are a `RetrievalMode` (`CaseInput.RetrievalOf`). A candidate from the list search has a route instead (`RetrievedProfile.Route`).
- A person of a text is a candidate only when the written name is EXACT against the subject's; every other person is recorded as not one.
- A page person's Profile holds names only: the text is its attached news and the publication date the report date. Values written next to the name are compared as [stated values](values-stated-in-news.md).

### One Profile, one candidate

All alerts on one `profileKey` are one candidate. Top K and a Case's alert count count Profiles, alerts on related parties included, never alias rows or articles. A Profile in the source but missing from the candidate table still counts.

## Name search

`ProfileIndex.Search` serves `POST /api/v1/profiles/search`. It returns two tiers whole, then fills up to Top N with fused results. When more matched than are returned, or the tiers alone exceed Top N, every result carries `truncated`.

- **`EXACT_ALIAS`**: query and alias share a key of `NameComparison.ExactKeys`. A name with a mask or an unknown character has no such key, on either side. The one exception is 〇, also the numeral zero: the tier drops it from the key (臺北一〇一), so no candidate is lost, while the comparison still never rates the pair EXACT.
- **`READING`**: an alias outside the exact tier shares a whole-name Hanyu Pinyin reading (`Romanization.ReadingKeys`). It finds names across scripts and romanization systems and is never an exact match. Polyphones expand to at most 64 keys a word order (`MaxReadingKeys`), so a name with more combinations may be missed. An unread character, an unsegmentable word or a mask gives no key.
- **Fused**: `BM25` over words and `NGRAM` (Dice over character n-grams), joined by reciprocal rank because their scales differ. The constants are literature defaults, not tuned.
- Do not drop `BM25` for `NGRAM` alone: measured worse. A long Latin name searched by a few of its parts falls under the n-gram floor and only `BM25` finds it. `NGRAM` finds more one-letter errors in short names.
- A search scores only aliases sharing a word or an n-gram with the query, never the whole list; a frequent surname still reaches a large share of it.
- A value that is no name (`NameComparison.IsName`) is neither indexed nor searched. A Profile key given twice keeps its last Profile.
- Ties break on alias text, then Profile key, so the order is deterministic.

## The list search of a Case

Without `searchList` nothing is searched. `ProfileIndex.Candidates` takes the subject's identifications and all its names. The routes run in this order, one row a Profile, the first route winning, no Top N:

1. **`DOCUMENT`**: Profiles holding an identification with the same comparable key (`PartyIdentification.IdentificationKey`), listed under the Profile's first name. A legal person's tax field counts as the entity decision reads it (`ScreenedSubject.AllIdentifications`).
2. **`EXACT_ALIAS`**.
3. **`READING`**, confirmed: a pair is a candidate only when (a) the comparison rates it EXACT or `ROMANIZATION_VARIANT`, (b) the names are across scripts, which the comparison does not compare, or (c) both are Chinese characters with the same whole-name reading (章文華 for 張文華, kept for recall: a candidate costs at most a REVIEW). A romanized pair the comparison rejects (LEE and LI) is none.
4. **`ORG_STEM`**, only for a subject that is not a natural person: organisation records with the same [name stem](pair-evidence.md#organisation-name-comparison) of at least 4 characters. So a firm written with another legal form or as a branch is a candidate, reviewed on its name.

Limits:

- **The fused results are not candidates.** They find a small part of the names with one Chinese character wrong and would add pairs no rule can decide. So a name written wrongly (a letter dropped, a part missing, a married-name prefix, Latin parts reversed) is found reliably only through its identification, though the name search would often show it.
- **A firm with a stem under 4 characters**, written on the list with another legal form and without a comparable identifier, is not found by name: a shorter stem is too often another firm's.
- **At most 100 candidates a Case** over all routes (`ProfileIndex.MaxCandidates`). The first 100 are evaluated; the rest are listed in `notEvaluatedProfiles` unless the table holds them. `ORG_STEM` alone also stops at 100 and then marks its rows `truncated`.

### What is pinned

- The search runs when the request is read. The input gains `名單搜尋.json` (the candidates with their routes and the list database version) and, for each evaluated candidate whose `名單資料_<id>` file the caller did not send, that version's stored text (lineage `LIST_DATABASE`). A caller may not send `名單搜尋.json`.
- A re-analysis screens the same candidates; a Profile that enters the list later reaches only a new Case.
- Version, index and every pinned text are of one list version: `ListService.CurrentIndexAsync` reads the version before and after the Profiles. A list still changing after three reads fails the request with 503 `LIST_CHANGING` and `Retry-After` rather than pin a mixed snapshot.
- With `searchList`, a `名單資料_<id>` or `新聞資訊_<id>` file sent for a Profile outside the candidate table is refused (`INPUT_UNREADABLE`, problem `NOT_IN_CASE_TABLE`), so the text of a Profile only the search found always comes from the list database.
- For every Case, a `名單資料_<id>` file whose body declares another `Profile_ID` is refused (`PROFILE_ID_MISMATCH`).
- Both refusals are for requests; the stored input a re-analysis reads is not checked again.

### In the analysis

- A candidate the table also holds is that table alert, with its rows, RCA and flags.
- Any other has no rows, is not RCA, and has no list flags and no attached news: its source conditions come from the Profile's own categories. Its identity is decided by the same rules, but the same pair can conclude differently than through the table with news attached, where a stated age can block a direct match.
- A candidate without its Profile file is listed in `notEvaluatedProfiles`, which makes the revision incomplete; it is never dropped.
