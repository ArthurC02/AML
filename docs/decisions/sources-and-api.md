# Source and API decisions

Why the sources are read, the platform is asked and the bank's API is shaped as they are, and what each ruling forbids. The rules are in [list conditions](../domain/list-conditions.md), [legal stage](../domain/legal-stage.md), [source admission](../domain/source-admission.md) and the [personal data boundary](../domain/contexts-and-boundaries.md); the mechanisms in the [platform contract](../feature/platform/contract.md) and the [bank API](../feature/cases/bank-api.md).
"(user)" marks a ruling only the user may change; an unmarked decision is the project's own and stands until the user rules otherwise.

## List types and conditions

- **A condition's `type` is one of the bank's list types**; a Profile can carry several, since real Profiles hold official-list entries and overlapping risk categories.
- **Risk categories are allegations**, carried as `riskCategories` and `legalStage` on an `ADVERSE_MEDIA` condition. In the Dow Jones data Financial Crime and Tax Crime are Special Interest Person subcategories, not list types.
- **Flags decide first.** A flag with a value decides the list types it speaks for; the category mapping is used only where that type's own flag is missing. An unmapped category gives `UNKNOWN`, never a guess.
- **What was not seen does not close a Case** (user). An unreadable row of the candidate table makes the analysis incomplete. A list Profile for which nothing decides a condition gets one `UNKNOWN` condition: `Is RCA? = NO` alone does not say the Profile is on no list.

## What is fetched

- **Three external sources, one page path**: court judgments collected from the Judicial Yuan's open data, a news page whose URL is received, and a grounding search (user). Each is read into persons with attributes and events, each person a source Profile (`WEB:`, `JY:`) matched like a list Profile. Another source is a new Infra adapter; normalization and adjudication do not change.
- **Adverse news comes with its URL and need not be searched for** (user). The page is fetched directly from the news site's own address in the list's file, which costs no grounding query. The bank sends all of a Case's news URLs to the platform and gets back what can be used to decide.
- **The news URLs of one Case go together** (user), up to 500 a request: a public figure's Profile can carry news by the hundred. The Case is analysed at once with the pages already read; the rest come as one new revision when they settle. The decision does not wait, since news is supporting explanation.
- **The sources are asked in order, and the asking stops once every pair is decided** (user). The step follows from the latest revision (`CaseWorkflow`) and one job written in the revision's own transaction, not from a workflow engine or a stored state, so nothing can disagree with the revision and a lost process loses no step. No request starts a lookup or a search by itself; `resumeCase` lets the workflow go on (user).
- **A web search only where it can change something** (user): for a Case without a news address, or one the data at hand does not conclude. A page asked for and not read counts as not concluded, and no search is made while one is being read. Each search the model runs is billed and the daily number is limited. The price: in a concluded Case that came with news, news nobody attached is not looked for.
- **A page not read never holds a Case** (user), nor does the whole platform being down: the Case is analysed with what the bank holds, counts the pages not read, and is read further once the platform answers.
- **The platform keeps what it read of a news URL and answers the same URL at once** (user), whatever its age; a submit never fetches it again. A published article rarely changes. A page refused or failed is tried again after a day.
- **Many pages are answered as a stream, a page at a time, and the platform finishes the fetches whether or not the caller is connected** (user). Every fetch is queued before the first line is sent, so a caller that lost the connection finds the work done.
- **A grounding search is one call** (user). The provider, the allowlist, the URL checks and the page submission are the platform's one orchestration. What knows the customer stays in the bank: building the queries, the found-page gate, the comparison and the decision.
- **The search provider is Gemini with Google Search grounding, and no other is pursued** (user, who cleared its terms with a GCP solutions architect). Its answer cites sources rather than listing results, so the cited sources are the results and the generated text is not used.
- **A page found by a search is assessed first, from the page alone** (user), as finance-related negative content or not; a forum counts. Only then is information extracted, and the persons and firms (user) on it are matched in the bank. Extraction is spent only on pages worth reading, and the question about the customer stays where the customer's data is. A received URL gets the same judgment but is read anyway (user), since it was supplied on purpose.

## What leaves the bank

- **A grounding search may send the customer's name forms and nothing else** (user), since a search for the customer can only be run with them. An employer, a city or another attribute needs its own decision. A Profile's own names and URLs may be followed to the web (public list data); that is not built.
- **Two exits and no third** (user): the name forms in a search, and the name forms with the birth year in the judgment lookup. The year keeps a common name from bringing back plainly other persons; it is the year only, and the platform leaves out a person only where the bank's own two-year rule would conclude. The lookup also says whether the customer is a natural or a legal person, so one it does not cover is refused, not answered with nobody found. The platform stores nothing of a search or a lookup.
- **The platform is never shown which page, person or firm resembled the customer** (user): that would reveal the customer.
- **A page a search found is held for a bounded time, and the platform alone ends it.** The set of such pages is customer-derived, so they are not kept. A caller can neither remove one (pages are shared by URL, another may be waiting) nor state how long it is held. A run that outlives the bound records the page as not read; the Case's own copy is the snapshot pinned with it. A received URL that a search also found stays kept.
- **A hosted model may read** (user): it is given public text and the names of Profile persons, never a customer field. The Gemini API names no region of processing.

## Reading a text

- **Rules and models side by side.** The rule digest and the models' readout are kept apart, each with its provenance; neither overrides the other. Rule results merged into the models' readout made it worse on judgments and press releases; a fixed rule corrects a model only where the correction measurably helped. In the report the model only suggests the person of an event the rules read but could give nobody, and the event stays to be checked (user): it finds the person far more often than the rules do, but a wrong name told as a fact costs more than one more look at the text. The models are optional. A model reading is never identity evidence, but a person only the models found on a page is still a candidate by name.
- **The paired evidence of news events is retired** (user): a second reading that settled whose each event is. It read the reported events better than the pair alone on the sets its rules were chosen on, but did not pass the 0.95 goal, took tens of seconds a reading, and the rights to its training text were never cleared. What it was and when to reconsider it: [news models](../models/news-models.md#tried-and-not-adopted).
- **Web facts are identity evidence**, weighted by their source's reliability. Until a Golden Case validates it, web evidence neither closes a pair as NO_MATCH nor raises it above PROBABLE_MATCH; the one exception is the two-year conflict on stated birth dates and ages.
- **One event, one piece of evidence.** Several reports of one event count once and the summary lists every source. Fixed code finds them, no model. A missed join leaves two entries, a wrong one hides an event, so the conditions are strict and seldom fire. Reprints are known by the event's own sentence, not by how alike two articles are: notices on one form are nearly identical and tell different events.
- **Every source used has a summary** in fixed sentence patterns, each phrase cut from a cited sentence. A page's date is the publication date it states, or `MISSING`; only when it states none is its update date shown (user), never as a report date, since it can lie far from the publication.
- **One offence table** (user) serves AML relevance and the digest's offence words, because two lists kept by hand drifted apart. Plain 恐嚇 and 妨害自由 are no predicate conduct (user): 洗錢防制法第 3 條 needs a minimum sentence of six months or a listed statute, which 刑法 305, 302 and 304 lack. Extortion of property (刑法 346), the aggravated form (302-1) and kidnapping are; an unclear wording reads as predicate conduct.
- **The legal stage in attached news is a vote of three readings**: the rules, a person-stage classifier and a language model. Only a unanimous stage decides, because a stage only two give is wrong too often. The second look (user) lets one two-against-one case decide; the other such cases did not reach the bar. A missing answer is never imputed: the rules alone give a stage to many persons who are not suspects.
- **A stage rule is kept only if removing it lowers the vote's precision on a measured set**, so the rules alone are a weaker reader than the vote.
- **The stage models are asked when a Case is analysed, not when a page is fetched**, and for every person of the web pages that are no Profile's own news, not only those who resemble the customer (that choice would show who the customer is). A stage read at the fetch would mostly be read by nobody. A judgment's person keeps the rules' stage, and a judgment gets no page assessment, since it is taken into a Case whatever that would say. The price: with two stage models configured, a judgment's stage is not put to the vote.
- **Two sentence ends, not unified.** The stated-age reading ends a sentence at 。！？； and a line end, the implausible-age hint also at the half-width `!` `?` `;`. Each was reviewed on its own sentences; unify only behind a measurement.
- **A Case keeps the readings of its news** (user). A re-analysis takes a kept reading where the news' text, names and dates are the same. The price: a new model or rule on the platform does not reach news an older Case holds.
- **With models configured a revision depends on their answers.** Temperature 0 makes the language model repeatable on one server and model build, not across builds. Its calls are made before the analysis, which stays pure and synchronous; their budget stays below the job's deadline, so a slow server leaves answers missing, never the revision.

## The bank's API

- **One way in, one state, one repair** (user). `POST /cases` always answers `202` and the analysis is a job, so nothing waits for the cloud. A batch is many creates; there are no batch endpoints. Repair is `resumeCase` by Case id.
- **A Case always finishes** (user). A source that cannot be asked is tried again with growing pauses up to `CaseWorkflow:MaxWaitHours`, a spent daily quota included, then written as not checked. A failed first analysis finishes too, with its reason.
- **No callback to the AML system.** The change feed gives the same with nothing to deliver, sign or repeat, and works after an outage of either side.
- **Full objects by default.** A Case, alert and Profile are returned whole; `view=summary` holds no identifier values and, of personal data, only names. A consumer that passes data on asks for the summary or drops the `x-sensitivity` fields.
- **A customer's name or reference never travels in a URL** (user): proxies and servers log URLs, so a search by one is a `POST` with a body.
- **A request with a field the operation does not have is refused** (user): a misspelt `pageUrls` would silently analyse a Case without its pages.
- **Contracts are snapshots.** The OpenAPI document and every published JSON Schema stand in `tests/Aml.Tests/Integration/Host/Contracts`; a difference fails a test, and a change updates them in the same commit. Operations have a unique stable `operationId`, one tag, every status declared, and RFC 9457 problems whose `type` is a catalog code.
- **When a version rises** (user), for the bank's `/api/v1` and the platform's `/v1` alike:
  - a change that can break a caller (a field, route or code removed, renamed or given another meaning, a request refused that was accepted, a new required field) gets a new path version, served beside the old one until its callers have moved;
  - an added route, optional request field or answer field raises nothing, so a caller ignores fields it does not know and treats an unknown code as undecided;
  - the path is the only version of the platform's answers (user): a version field in them cut the bank off from a platform released first;
  - before the first deployment no version rises.

## The platform's callers

- **The platform serves other systems of the bank beside the bank host** (user). Its contract names nothing of a Case or of the bank, and no caller has to be deployed before a field another caller needs.
- **No precedence between callers, and it is known who calls** (user). One fetch queue, first come first served; the caller is on every usage line, a fetch's included. An Agent is a caller like any other.
- **No quota a caller** (user). Nothing limits what one caller takes of the provider's quota or the instances; the usage lines show it afterwards.
- **`searchWeb` has no idempotency key, on purpose.** To answer a repeat the platform would have to keep what a query with a customer's name returned. A lost answer costs a query again.
- **The platform never calls the bank**, and gets no Case id and no trace context.
- **The bank checks every answer before it uses it.**

## Records and codes

- **The stored JSON is for use by others**: typed records with published schemas; `case_analysis` holds every alert with its evidence and reason codes, `analysis_quality` the counts of each revision. Fact tables that repeated the JSON were deleted (user) and are not to come back.
- **A revision's lineage names only what ran.** The news models record a version, the language model its name and prompt with each reading; the stage classifier and the embedding model record none.
- **One source of meaning, no old formats.** The code catalog and the schema descriptions are the one source of meaning. A record or schema change raises `StoredFormat.Version` and the PoC database is rebuilt: no code reads what an earlier version stored (user). From the first production database on, every change is an add-only script.
- **The catalog is keyed by kind and code together**; keyed by code alone, one spelling could mean only one thing. A lookup by a code of several kinds is refused without the kind.
- **Every enum and closed set of string codes the API, the report or a stored record writes is a catalog kind**, one entry a value; tests keep it so.

## The Case report

- **One revision for a person to read**, restating it and adding no finding ([spec](../feature/cases/case-report.md)). It is named by what it is, not by a file format (user): it is built once, format-free, and each format is a sink that writes it (`ICaseReportSink`). `xlsx` is the only sink; no Word or text sink is built until asked.
- **It takes the form of the bank's PoC workbook** (user): 42 questions a Case, each marked 正確, 錯誤, AI 漏答 or 不適用, so an omission costs as much as an error. What the reviewers mark and correct is left empty (user).
- **An answer is never empty and nothing is inferred to fill it**: a gap is said in words. No probability is given (user).
- **One form, with identifying data**, since the questions ask for it. A report is a copy outside the system: access control stops at the download, and each issue is logged.
- **The overview sums hidden subtotals across the sheets**, because a formula naming every page grows with the candidates and Excel limits its length. A text a spreadsheet would run as a formula is written as text.
- **Three result labels** (user): 符合, 不符合, 待審核. An undecided pair that leans reads 不符合（待審核） or 符合（待審核） and is still counted as REVIEW.
- **Results and comparisons read in a reviewer's words** (user); nothing decided, coded or counted changes. A comparison is worded 一致, 部分一致, 不一致, 無法判定 or 無資料 with the code beside it; 硬衝突 and 軟衝突 stay the names of the rules.
