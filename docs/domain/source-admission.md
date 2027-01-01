# Source admission

Decided here: in which order a Case's sources are asked, which pages and judgments may enter a Case, and who on them becomes a candidate.
Code: `Core/Cases/State/CaseWorkflow` (order), `Core/Cases/CaseInput` and `RequestedDocuments` (what enters), `Core/PublicTextReading/Documents/PageAssessment` (tier), `Core/Cases/DocumentCandidates` (candidates).
Beside it: what leaves the bank is the [personal data boundary](contexts-and-boundaries.md#personal-data-boundary); the condition a page gives is [list conditions](list-conditions.md#a-received-pages-person).

## Order of the sources

- The order is official information (the list Profile against the customer's data), then adverse news, then court judgments, then external data (Grounding Search). Once an earlier source has decided, a later one need not be read (user ruling).
- The bank host walks this order by itself (user ruling). The step follows from the Case's latest revision alone, nothing else is stored, and so a restart goes on from it. The first row that fits:

| Step | The latest revision | What follows |
|---|---|---|
| `READ_NEWS` | a page is still being read, or news waits for the platform | the pages, as a new revision |
| `DECIDED` | every candidate was evaluated and no pair is REVIEW | nothing |
| `LOOK_UP_JUDGMENTS` | a pair is REVIEW, and no judgment lookup is in it | the lookup, as a new revision |
| `SEARCH_WEB` | a pair is REVIEW, and no web search is in it | the search, as a new revision |
| `LEFT_TO_REVIEWER` | a pair is REVIEW and no source is left that this host asks by itself, or no pair is REVIEW but a candidate could not be evaluated | the reviewer |

- A source the host is not configured for is passed over.
- **A Case always ends.** A source that cannot be asked is waited for up to a bound; past it the revision says the source was not checked and why, and the Case goes on. A step whose work fails for another reason, a first analysis included, ends the Case at that step with the reason. What was not checked is never said as nothing found (user ruling). The waiting: [case lifecycle](../feature/cases/case-lifecycle.md).
- A Case without any candidate has no pair to decide, so it ends as `DECIDED` without a lookup or a search.
- A re-analysis with new files starts the order again, since the lookup and the search belong to the customer data they were made with.
- The news of a list Profile that the [hard conflict gate](identity-rules.md#hard-conflict-gate) excludes on the Profile's own fields is not fetched, since news cannot turn that decision; the report says so beside the source (not ruled on by the user). A NO_MATCH by the match weight is no such case: an age or birth date in the news may still turn it.
- The news of a Profile that is the customer is still read: it decides nothing more about the identity, but the report states it.

## The external sources

- Besides the Sanction / PEP list Profiles, the customer is matched against three external sources:
  - flow A: court judgments, collected on a schedule from the Judicial Yuan's open data and looked up by name;
  - flow B: news, read on demand when its URL is submitted, and kept; none is collected on a schedule;
  - flow C: a grounding search, run on demand by its query, of which the platform keeps nothing.
- Each ends as source Profiles matched like a list Profile, so identity, source condition, scoring rule and explanation do not change per source.
- A judgment is not a web page: it is the court's own document, cited by the court's id. Its persons and firms enter a Case, are compared and raise a condition by the rules for a page's below.

## Judgments found by a lookup

- A judgment the [lookup](contexts-and-boundaries.md#terms) finds enters the Case without a page assessment: it comes from the court alone, found by a name it states, while the [found-page gate](#the-found-page-gate) is for what a search engine returned from anywhere (not ruled on by the user).
- A lookup is complete only when nothing could have been missed; otherwise the Case says why, and that no judgment found is not that none exists. An incomplete lookup does not hold a Case open (not ruled on by the user).
- What a lookup does not list says nothing of a judgment the Case holds. Each one held is asked for by its own id at every lookup and leaves the Case's input only when the platform answers that it has no such document, whatever the lookup's completeness; one found, still waiting to be read or not answered for stays. Earlier revisions keep it (not ruled on by the user).
- Persons of the same name left out because every value stated of them is far from the birth year are counted on the Case, not shown.
- Known limit: a legal person is not looked up, and the Case says so.

## The domain allowlist

- New sources come only from a maintainer-managed domain allowlist. The rule is the kinds of source; which hosts are on the list is the maintainers' to set.
- Kinds allowed: company registry (MOEA), government sites (Judicial Yuan, FSC, Banking Bureau), mainstream media.
- Kinds excluded: forums, blogs, content farms, aggregators and wikis.
- A search engine is only an entry point: the cited URL must be on the allowlist, and so must the URL a found page ends at after its redirects.
- A search result's snippet and title are never evidence, and no model reads them.

## Attached URLs

Which URLs:

- URLs attached to the Profile or Case, and a URL received for screening, are recorded as "attached" and exempt from the allowlist, not from the checks against internal addresses. A newly found URL is never marked as attached.
- The exemption does not mean the text was read or supports identity: URL present, URL allowed and full text retrieved are recorded separately.
- The source URLs of every list Profile of the Case with an ADVERSE_MEDIA condition, one the list search found included, are read with the URLs the Case names (user ruling), save those of a Profile the list data alone [excludes](#order-of-the-sources). One that breaks a URL rule is left out and refuses nothing, since the caller did not write it.
- A Factiva link is never fetched: it opens only with a subscriber's login, and the login page read as news would be wrong evidence. It is recorded as attached but unread (`DOCUMENT_NOT_READ`), whoever gave it. A page that redirected there, or one pinned by its id or stored, is used as no evidence either.

What a Profile's page is:

- A page read from a Profile's source URL is that Profile's attached news: its stage, digest and stated values are read as attached text's are. It is one alert, the Profile's: the people and firms on it are no candidates of their own, also when the Case names the same URL (not ruled on by the user).
- It is that news only when it is still the page asked for: after redirects, its host, its path and the parts of its query are those asked for, as written and in the same order (`a%2Fb` is not `a/b`). Not counted: the scheme, a leading `www.` or `m.`, a trailing slash, and the parts that only say how a link was shared (`utm_…`, `fbclid`, `gclid`). `ref` and `from` count, since a site may name its article by them. A home page is never an article.
- Anything else (a section, search, consent or login page, a renamed address) is `NOT_THE_ARTICLE`: no news, no evidence of identity or stage, and its people are not screened. A dead article often lands on the home page, whose namesake's birth date would exclude the Profile wrongly.
- A page that is the article but names no name of the Profile stays the Profile's news with its digest and says nothing about the Profile: no stage, no stated birth date, age or gender, and its date is no evidence. Text the bank attached is different: an article naming nobody of the Profile is about him ([legal stage reading](../feature/public-text-reading/legal-stage-reading.md)).
- Two Profiles with one URL are each read by their own names.
- An article already attached as text under the same URL stays the text and is neither fetched nor counted again. Known limit: no likeness of texts is judged, so the same article attached as text without its URL is a second item.
- A Profile whose page was not read is judged without it, and the Case [says so](case-and-explanation.md#case-states).

## Page assessment

- Two questions, in this order. From the page alone: is it finance-related negative content (a forum thread counts, not only news)? Then, in the bank, from what was extracted: is the person the customer? That is the identity decision, and it never leaves the bank.
- The scope is wider than the [predicate offences](list-conditions.md#aml-relevance-of-adverse-news) that weigh a condition: it decides what is worth reading, not what is a HIT.
- A fixed rule over the page's category gives the tier, never the model's answer:

| Category | What the page is about | Tier |
|---|---|---|
| `CRIME` | financial crime and enforcement | `KEY` |
| `REGULATORY` | a regulator's penalty, warning or licence action | `KEY` |
| `SCAM_CLAIM` | a claim of illegal fund-raising or an investment scam with no official action | `KEY` when its victims organise, else `REFERENCE` |
| `CIVIL` | debt and other civil or financial trouble | `REFERENCE` |
| `OTHER_CRIME` | violence or drugs | `REFERENCE` |
| `PRODUCT_COMPLAINT` | a complaint about a financial product or firm | `COUNTED` |
| `NONE` | none of these | `NOT_NEGATIVE` |

- Victims are marked as organised only with `SCAM_CLAIM`.
- `REFERENCE` and `COUNTED` are no key judgment material. Debt is not a crime but key reference information; violence and drugs are of low relevance; a complaint counts only as a statistic (many in a short time, of one type), a single one may be noise.
- Across several sources, a claim of illegal fund-raising or an investment scam that several independent sources carry becomes key. That is said of the claim; it does not change any one page's tier.
- A page read in pieces takes the highest category any piece gave, in the order `CRIME`, `REGULATORY`, organised `SCAM_CLAIM`, `SCAM_CLAIM`, `CIVIL`, `OTHER_CRIME`, `PRODUCT_COMPLAINT`, `NONE`.
- The assessment names the page's parties, each a person, a firm or a product; `NONE` has none. A party whose name is blank or not written in the text is dropped.
- A missing answer for any part of the page leaves the whole assessment unanswered, with no category, tier or party.
- For a natural-person subject the assessment decides nothing: no identity decision, source condition, candidate or score reads it. For a legal-person subject its firm parties are [candidates](#firms-on-pages) and its tier decides their [condition](list-conditions.md#a-firm-named-on-a-received-page); person and product parties are shown only.
- A received URL takes the same assessment and is read in full whatever it says, the outcome shown beside what was read: it was supplied on purpose, and a wrong assessment must not leave it unread.
- A court judgment gets no page assessment.

## The found-page gate

What becomes of a page the grounding search found:

| The page | The Case |
|---|---|
| assessed negative, assessed without an answer, or not assessed | takes it, a missing assessment shown |
| assessed `NOT_NEGATIVE` | records the outcome, takes nothing |
| final URL, after its redirects, off the allowlist | records the outcome, takes nothing |
| not read (refused, failed, gone, not settled in time, never submitted) | has no evidence from it, and says how many there were |

- A search with pages not read is not a search that found nothing.
- A page assessed without an answer, or not assessed, is taken because an unread adverse page is the costlier miss (not ruled on by the user).
- The gate decides only what the Case takes; the page itself is read in full whatever the assessment.

## Page persons as candidates

- A page that is a list Profile's [attached news](#attached-urls) gives no candidate of its own.
- Any other page's person is a candidate when one of its unmasked written forms is EXACT against one of the screened subject's names by the identity's own [name comparison](comparison-rules.md#names). A PARTIAL name or the reading key alone is no candidate.
- A written form with a masking character (○ ◯) is not compared; a person with only masked forms is screened `PROFILE_MISSING` with `REDACTED_NAME` and is no candidate.
- A page naming several people gives one source Profile per person. Only those whose names match the subject become alerts; the others stay on the document.
- A person is never assigned the matched person's events: an event belongs to the persons the sentence makes its actor or object.
- Two mentions merge into one person only when an anonymised form links to exactly one full name and the forms of that surname do not tell different people apart (王男 and 王女); otherwise they stay apart.
- Reports of the same party, event time and charge are [one event](case-and-explanation.md#the-news-digest), whether they come from two pages, a page and a judgment, or a page and a list Profile's attached news. The event keeps every source; identity facts and the condition stated about it count once, at the most reliable source.
- Alerts on different namespaces for the same person stay separate alerts, linked by the shared event, so the Case's alert count stays a count of Profiles.

## Firms on pages

- A firm named on a page is extracted and matched as a person is, from the page assessment's firm parties.
- Only a legal-person subject (customer or related party) is screened against firms; for a natural-person subject no firm is screened.
- Each firm party is compared with the subject's names by the [organisation name](legal-persons.md#organisation-names) comparison.
- One firm is one alert a page: the parties that agree are one candidate, the one with the best agreement; the others are no candidates.
- A page not assessed, or assessed without an answer, gives no firms.
- A firm's identity decision is in [legal persons](legal-persons.md#a-firm-named-on-a-received-page); its condition in [list conditions](list-conditions.md#a-firm-named-on-a-received-page).
