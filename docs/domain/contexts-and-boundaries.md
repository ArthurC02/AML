# Contexts and boundaries

The parts the domain is cut into, the side of the bank's boundary each runs on, and what customer data may cross that boundary. In code a Context is the top-level folder of each project; the exits are `CaseAnalyzer.NewsReadingRequests`, `CaseLookupJob` and `CaseSearchJob`.
The language between the two sides is the [platform contract](../feature/platform/contract.md).

## Two sides

- **The bank's screening** runs inside the bank, where [customer data stays](#what-stays-inside-the-bank). **The platform's public data** handles list and public data only.
- The bank's screening is the customer of the platform's public data. What the bank's Contexts take from the platform, they take through the platform contract, and the bank checks every answer against it before use.
- Where the bank does not use the platform, the platform's work is done inside the bank.

## Contexts

| Context | Responsibility | Side |
|---|---|---|
| Shared kernel | the values every other Context shares: evidence, dates known to the year, month or day, the codes evidence carries, text cleaning, the reading and comparing of names, countries, identification numbers and addresses, the ways a call through the platform contract fails, and the identifiers passed between Contexts (a Case's, a job's and an idempotency key, each its text and never null; a public document's id, a court judgment's own id and the document key; a Profile's key, a list's or that of a person or firm of a public document) | both |
| Parties and lists | the screened subject and the list Profiles as read, with their identifications' comparable keys; finding a subject's candidate Profiles in the list; each country's published name statistics and the estimate of how many people bear a name | the bank |
| Public text reading | collecting court judgments; reading public text (attached news, received pages, court judgments; not a Profile's notes) into the persons it names, their legal stage, the events and the values stated next to a name, and assessing a page's finance-related negative content; it decides nothing | the platform reads attached news for the legal stage and the digests, reads and assesses received pages, and collects and reads court judgments; the bank reads the values attached news states next to a Profile person's name, and cites and summarises each digest |
| Search | the grounding search's rules: the queries built from the screened subject's names, the judging of results by the allowlist, and whether a found page may enter the Case | the bank builds the queries and lets a found page into the Case; the platform runs a query on the search service, judges its results by the allowlist and reads the pages of those kept |
| Identity adjudication | whether a screened subject and a candidate Profile are the same person: `NO_MATCH`, `REVIEW`, `PROBABLE_MATCH` or `MATCH`, each on its evidence; reading a Profile's notes for the birth dates and events the identity rules weigh; the judgement numbers applied to a name's estimate (dependence factor, namesake limit) | the bank |
| Case | one Case analysed: the Case's own received URLs; a page person or firm taken as a candidate; each candidate's source condition, its combination with identity, the advisory disposition recommendation, the score's account of the evidence, the explanation, the code catalog, and the Case's append-only revisions | the bank |

- Each Context owns the codes it emits; the code catalog, the Case's, lists them all.
- Every rule, record and file has one Context; none is shared between two except through the Shared kernel (user ruling).
- Each Context uses only those above it in the table; the build checks it.
- What passes between them: Public text reading gives Identity adjudication the values stated next to a name, the Case the stage, events, persons and firms of a text, and Search the assessment that decides whether a found page enters; Search gives the Case the pages it lets in; Identity adjudication gives the Case each pair's identity decision.

## Technologies

- The core meets every external technology through a port in the domain's words, owned by the side that calls it. An adapter names no other adapter of its Context and is chosen only where the system is composed, from settings. A technology's or vendor's name appears only in its adapter and where the system is composed; decision rules, orchestration, contracts and the texts a user reads name the role ("the search provider", "the store").
- A provider's own status word may be quoted where a text explains how its answer was read. A format that is part of what the domain exchanges is not a technology in this sense: the stored JSON, the bank's TXT export, and a report format a caller asks for by name.

## Personal data boundary

### Terms

- **Query**: what the system sends to a search service: name forms and fixed keywords, under the [query rules](#queries).
- **Court judgment**: a public document of its own kind, known by the id the Judicial Yuan gives it and not by a web address. The platform collects judgments on a schedule from the source that publishes them, knowing no customer; nobody submits one by its URL. One its source withdraws is removed, with every fact read from it.
- **Lookup**: the bank's system asking the platform, by a name, for the persons of the public documents it holds: court judgments, which it collects on a schedule, and news, only what was submitted to it before by its URL and kept ([`lookupPersons`](../feature/platform/person-lookup.md)).
- **Judgment lookup of a Case**: the lookup asked for one Case and for judgments alone. The judgments it finds are kept with the Case; an incomplete one is said on the Case as such, never as nothing found.
- **Judgment coverage**: the first and the last of an unbroken run of days whose judgments, those its source lists as changed that day for the kinds and courts collected, have each been read, withdrawn or given up; how many of them are not read, one listed under an id that cannot be parsed included; and those kinds and courts, since a judgment of another was never looked for.
  - While any is not read a lookup is not complete.
  - A day with a judgment still waiting to be read is not covered, nor is any after it. A day its source does not list is covered only once a later day is listed. A day missed begins the coverage anew.
  - Without coverage a lookup says that judgments are not collected, never that there is none.

### What stays inside the bank

- Customer and related-party data is received inside the bank and kept there. It leaves in two places only, the [exits](#exits-for-customer-data) (user ruling).
- A received URL and a page fetch carry no customer data.
- Results stay in the Case inside the bank.
- Where public data is processed on the platform, the two exits pass through it on their way, and it stores nothing of either.

### Exits for customer data

- **The grounding search**: the screened subject's name forms (as written, Traditional, romanized) with fixed keyword lists, to the search service ([queries](#queries)).
- **The lookup of the judgments and news the platform holds**: the name forms and the customer's birth year, the year only, and only for a customer whose full date of birth is known, and whether the customer is a natural or a legal person. The name forms are the screened subject's own, as screened. A legal person is not looked up, so nothing of one leaves here.
- The search needs `Search:Provider` on the host that runs it, the lookup needs `Platform:Url`: a bank host with neither setting sends no customer data out. A host with them sends both by itself for a Case still in REVIEW ([the Case's workflow](../feature/cases/jobs.md#the-cases-workflow)).

### List data that leaves with a Case

- Beside the two exits, list data that came with a Case leaves in two places (user rulings): the news attached to a candidate Profile, with that Profile's names, sent to the platform to be read there; and before it the [source URLs](source-admission.md#attached-urls) of the candidates that carry adverse news, sent alone, without a name, but for those the list data alone excludes.
- It is the list vendor's public text and the list's names, no customer field.
- A candidate is in the Case because its name is like the customer's, so the request shows the platform which list persons the bank is looking at, as a grounding search shows the name.
- The platform stores nothing of such a request that ties it to a Case.

The requests of one analysis carry exactly:

- per list Profile with an alert and attached news: its news texts, each page read from its source URLs included, its names, each text's publication date (a plain date, public metadata of the item), and whether the Profile is read for its digests only;
- per other pinned page, every person of the page with a readable name, in the page's order: the page, the names the platform itself read for that person, the page's publication date, and whether the page is read for its digests only, which it is exactly when it is a court judgment;
- once per request, the analysis date (a plain date, the day the analysis runs).

A page is named by its page id and the hash of its text as the bank pinned it, a text the platform itself gave; the text is sent in their place only when the platform says it no longer holds that text. Attached news without a page is sent as its text.

What is sent and what it shows:

- The list Profiles with an alert and news are the candidates the bank's own vendor screening returned for the customer, with the news the vendor attached. A Profile the list search alone found carries no attached text, so it is sent only with a page read from its source URLs.
- Every other pinned page is asked, whether or not anyone on it resembled the customer: the page items are a function of the Case's pinned pages and its Profiles' URLs alone, so neither which page, nor which person, nor which firm resembled the customer leaves.
- What is not asked follows from the Case's decisions: the source URLs of a candidate the list data excludes are left out, and a lookup or a search is made only while a pair is REVIEW. The platform is told neither the reason nor the Case's list, so an absent question names nobody to it.
- A firm a page names is compared with the customer inside the bank, from the page's assessment, and nothing is asked of the platform for it.
- The bank picks the digests of the persons with an alert from the answer itself and does not use the rest.
- Which pages a Case pins is known to the platform anyway: it keeps them and serves them by id. The page id shows it nothing that the page's full text does not.
- The request shows the names of every list person the Case holds an alert on whose Profile has news, of every list type. So a Case whose only alerts are Sanction, PEP or RCA Profiles with attached news sends their texts, which shows that the customer was screened with an alert of that kind.
- Whether a Profile is read for its digests only (`digestOnly`) shows, per Profile, whether its categories and the candidate row's flags gave an `ADVERSE_MEDIA` condition. It is sent all the same: reading the stage of every item would spend the language model's one budget per analysis on texts the bank does not need, could leave an `ADVERSE_MEDIA` item without an answer and so change a decision.
- A request groups a Case's texts: the platform sees which Profiles and pages one analysis read together. A re-analysis asks again with the same public inputs, so the platform sees the same request again.
- No title, publisher, Profile id, Case id or customer field is sent, and no trace context or cookie.
- The platform's requests and a Case are tied together only by their time and, inside the bank alone, by the request id: every request of every operation carries one (`X-Request-Id`), 128 random bits written as 32 lower-case hex digits, made by the bank for that one request and derived from nothing (no trace id, nothing of a Case, customer, URL, time or counter). The bank logs it beside the Case before sending. The platform records it with the operation, the status and the outcome of each page fetch the request caused (the fetch's task holds it beside the page id until the fetch ends, no log line does), and can tie it to nothing of the bank's.
- A digest's citation and summary are made in the bank.

### What never leaves

- Nothing else of the customer leaves: never a full date of birth, an identifier or a hash of one (the identifier space is small enough to reverse), an address, a phone number, an email, an account, an employer, a related party, the caller's reference for the screened subject, or a Case id.

### Queries

- A query uses only the name or company name (as written, Traditional, romanized) plus fixed keyword lists.
- Never in a query: dates of birth, identification numbers, addresses, phone numbers, emails, accounts, employers, the caller's reference for the screened subject, Case ids, ID-like strings, a name form holding four or more digits in total, a name form holding a search operator.
- A blocked query is recorded, not rewritten to get around the block.
- Only the search service receives a query; where the platform is used, by way of the platform.
- Fetching a page sends no customer data. The search service's own redirect link to a cited source carries no customer field either, though its provider can tie the fetch to the query it answered.
- Query texts are stored with the Case, never in general logs.
- Checks made outside the system for [verifications](pair-result.md#verifications) follow the same rules.
- How the queries are built: [grounding search](../feature/search/grounding-search.md#queries).

### What the platform keeps

- Of a page received by its URL: the page and what was read of it. It is public data, named by its URL alone. Public data can still be personal data, since a page names people.
- Of a grounding search: nothing of the query and nothing of its results as an answer; it logs nothing of a query, its usage line holding the operation, the status, the calling service, the request id and a count (keeping the results would be a new decision).
- Of the pages a search's results named and the allowlist kept: the page is held only as long as the run that searched for it can still need it, then removed by the platform itself. No caller says how long a page is held, and none can remove a page. Such a page carries no query and no name of the customer, and the platform never learns which of them, or which person or firm on them, resembled the customer.
- A page both received by its URL and found by a search is kept as received.
- Of a lookup: nothing.
- Of the collection of court judgments: the judgments and how far the collection has come, public data alone.
- Of a request carrying list data with a Case: [nothing that ties it to a Case](#list-data-that-leaves-with-a-case).

### Models that read for the bank

- A call to the language model that reads attached news carries only the news text and the Profile's names: never a customer or related-party field, nothing the customer side supplied.
- The page assessment is given a page's text alone, a received page's and a found page's alike; a court judgment's text is not given to it.
- What the language model is given is public data, so it may be a hosted model outside the bank (user ruling, [decisions](../decisions/platform-and-licences.md#licences)). The first two rules hold there as anywhere.
- Of the search service's answer, only the cited sources are used, never its generated text.
