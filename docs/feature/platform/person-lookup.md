# Person Lookup

What `lookupPersons` finds, whom it leaves out, when its answer is complete, and the index of names it reads.
Code: `Services/PublicTextReading/Lookups/PersonLookup`; `Platform/PublicTextReading/LookupsEndpoints`, whose description states the request's limits; the index `FreshPersonIndex` and `PersonIndex` (`Infra/PublicTextReading/GoogleCloud/Facts`).
What leaves the bank: [personal data boundary](../../domain/contexts-and-boundaries.md#personal-data-boundary). How a Case uses it: [court judgments](../public-text-reading/court-judgments.md). The table behind the index: [fact store](fact-store.md).

## What it is

- A lookup is candidate retrieval: it brings back the public persons who could be the customer. Whether one of them is, is decided inside the bank; so it needs the name, which finds them, and nothing that decides.
- It looks in the court judgments the platform collects, the news submitted before by its URL and kept, or both. Of news it can say only what those pages say, never that there is none.
- **A legal person is not covered.** The keys are made of the persons a document names; the firms on a page are the page assessment's parties and have none. A request for one is refused (`422 LOOKUP_KIND_NOT_SUPPORTED`) before anything is searched, never answered with nobody found.
- Gender is not sent: only a list Profile's own gender field concludes `NO_MATCH`, and every gender the platform holds is read from a text, so it could leave nobody out.
- **It never becomes a query.** BigQuery keeps a job's query parameters in its job history, so the name is looked up in memory, and no request to Google holds a name form or the year. The parameters travel in the request body, never in the URL, and nothing of them is kept or logged.

## Whom the name finds

Whom the bank would make a candidate: a document's person one of whose names, none masked, is EXACT to one of the customer's in the bank's own name comparison (`PersonKeys`). Not found, since the bank makes none of them a candidate: a masked or anonymised person (王○明, 王姓男子), and a name that agrees by its romanized reading alone.

## Whom the birth year leaves out

A common name returns many persons who are plainly someone else. The platform leaves out a person only where the bank's own rule, the two-year conflict on [stated values](../../domain/stated-values.md), would conclude `NO_MATCH` on the same facts, under all of its conditions:

- the person is named by a full name form;
- every stated birth year and age of that person is off, not just one: a stated birth year three or more years from the customer's, a stated age whose possible birth years at the report date are all three or more years away. Two dates in years two apart can be little more than a year apart, so a difference of two years is not off;
- an age counts only against the page's publication date: not against an update date, and never an age the text gives for an earlier time (時年);
- the person has no published ID number, whole or masked, which the bank could still compare;
- every day of the birth year is one the bank takes as a date of birth: it concludes nothing on a placeholder (`1899-12-31`, `1900-01-01`) or a day still to come, so the years 1899 and 1900 and the current year leave nobody out;
- the birth year comes from a customer whose full date of birth is known; for a customer known by the year only, none is sent.

What follows:

- A person with no stated birth year or age is returned, and so is one whose age has no report date to count from: missing is not a conflict. A lookup without the birth year returns everyone.
- The answer says how many persons were left out (`leftOut`), not who. The sum over a lookup's answers is an upper bound. The platform compares nothing else and scores nothing.
- The narrowing (`StatedBirthYears`; `LookupNarrowingSweepTests` compares it with the bank's rule) works at year precision and keeps one range of years a person, so where the stated values lie on both sides of the customer's year the person is returned, though the bank's rule would conclude. That rule gives way to strong support elsewhere; no fact of a page can give it, since a page's person is compared by name and stated values alone (`DocumentCandidates.Profile`).
- It is made when the lookup is answered, on the page as it then stands, and nothing of it is stored. It reads the stated values from the page's text again rather than from the stored person, whose one stated age hides the others, and the day it counts from is no later than the bank's own.

## Complete or not

`complete` is true exactly when `incomplete` is empty; otherwise the bank must not take a missing person as none. `incomplete` names each cause once, in this order:

| Code | Cause |
|---|---|
| `MORE_PAGES` | `nextPageToken` is given |
| `JUDGMENTS_NOT_COLLECTED` | judgments were asked for and no day is covered |
| `INDEX_ROW_UNREADABLE` | a row of the index could not be read |
| `DOCUMENT_NOT_READ` | a document the name was found on holds no reading now |
| `JUDGMENTS_NOT_READ` | the coverage counts judgments not read |

- **Coverage** is of the documents in the index as last read (`coverage.indexReadAt`). `judgments` names the days covered, the judgments not read, the kinds and the courts (empty: every court): a judgment of another day, kind or court, or one of those not read, is not known to be absent. It is read just before the index and kept with it, so the days named are never ones whose names the index was read too early to hold.
- `notRead` is of the whole coverage, not of the name looked up, so one judgment that stays unread makes every lookup of judgments incomplete while its day is covered.
- **The next answer** is the same request with `pageToken`, a position: a document's id, how many of its persons are passed, and the instant of the reading they were counted in. The platform keeps no lookup open, so any instance answers it, at any time. An answer reads on until it meets a person it has no place for, so the one that ends the list has no token.
- **One answer reads at most `PersonLookup.MaxDocuments`** and then ends with a token, whatever number of persons it holds, even none.
- **While documents change between two answers.** The order is the documents' ids'. A document read again while an answer had ended inside it is given from its first person: some can come twice, none is passed over. A document added before the position is not given.
- **The lookup as a whole is complete when its last answer is `complete` and no answer before it names a cause other than `MORE_PAGES`.** It then misses nobody who was on a document held from the earliest `indexReadAt` of its answers to the last: the earliest, because instances' indexes differ by up to five minutes.

## The index

The whole `name_key` table in memory, without the documents in `tombstone`. It says which documents hold the name, and of which source; the persons are matched and judged on the page objects as they now stand.

- **Read by `tabledata.list`, never by a query**, anew when a lookup finds it older than five minutes (`FreshPersonIndex.MaxAge`). Nothing is read between requests, so `evidence-api` needs no processor there. A name written is found at the latest five minutes after its reading is stored.
- **All who wait share one read.** It is given up after 60 s (`Limit`), below the bank's call timeout, and then the answer is `503 LOOKUP_NOT_READY`, never one from an index past its age. A read still unfinished after its 60 s is replaced by the next lookup, because an instance has no processor time between requests and the read may have stood still.
- **The index comes before the body**: not ready is answered with the body unread, since a body read before would hold the customer's name while the index loads.
- **A hash can collide.** The index holds a 64-bit hash of each name key, so a document it gives is only one to read; a person counts only after the name is matched on the page itself.
- An unreadable row is skipped, counted in a Warning, and makes every answer from that index incomplete.
- **Size limit: about 2,000,000 rows of `name_key`.** The 60 s are near at an estimated 2,500,000; memory gives out later. Past that a serving store that keeps no query history must take its place.
