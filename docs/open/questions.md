# Open questions

What waits on a person or on real data: the question, who decides, and what the product does meanwhile ("Now"). Do not settle one in code; an answer moves to the document of its subject and the question leaves this list.
What is designed but not built is in [not built](not-built.md), work on models in [model work](model-work.md), architecture proposals in [architecture](architecture.md).

**Numbers from real Cases** come from one run inside the bank of `Aml.MatchEval bank-agreement` ([README](../../tools/Aml.MatchEval/README.md#count-agreement-inside-the-bank)): it writes counts only, for every signal that does not conclude, against the bank's recorded decisions. "Wanted 0" below is the number of pairs a rule would close that the bank judged the same person.

## Data and source

The bank decides, by an answer or a real export.

- **Production input**: the `.txt` export or the HTML, and which schema versions? Now: both are read; the HTML is assumed to use the export's labels.
- **Candidate table**: an export with the flags set is needed, and the meaning of the 全不符合 and 全符合 cells (that row, or the whole Case?). Now: columns are found by label (`CaseTable`), and the cells are kept as imported decisions, never evidence.
- **Structured fields**: does the Profile export carry dated roles (`職位`), keywords (`關鍵字`), official-list details (`名單資訊`) and an identity document table (`身分證明`)? Now: assumed so; no real sample shows one.
- **Identification labels**: which 證件種類 does the export write for a legal person, and which label does the vendor give a Taiwan uniform number? Now: only the known words are read, and a generic Registration Number stays PROBABLE_MATCH.
- **ROC dates**: is any form written other than an explicit 民國 or a zero-led three-digit year? Now: another bare two- or three-digit year is UNPARSEABLE.
- **A Taiwan address written only in English** under a TW country field: consistent? Now: `FIELD_CONFLICT`.
- **Bank-internal lists**: how are they marked, which count as PEP or ADVERSE_MEDIA, and does their note count as attached news? Now: `UNKNOWN` with `UNMAPPED_CATEGORY`, the note not read.
- **Employer and relatives of the subject**: can the bank supply them, with periods? Now: the comparisons are built and have no subject-side data.
- **Senior managers**: does a legal person's own Case carry `客戶-關聯人背景資料.txt` with one block per manager? Is one same-named manager enough to raise the priority to NORMAL, or must the post or a second field agree? Now: both assumed so.
- **A role without an end date**: still held? Now: the end is unknown, so it gives at most a possible overlap.
- Which source fields are authoritative for classification and status, and how are removal, correction and historical states of a Profile represented?

## Identity policy

The user decides; the first group needs numbers from real Cases.

**May a signal conclude NO_MATCH?** Now each only blocks or informs. Wanted 0 for each, every wrong one read for its cause.

- Implausible age at a dated document, from an attached item or from the Profile notes; for the notes, only when the customer was not yet born, or also under 14? Check wrong header dates (load or reprint dates) first.
- [Native-script name conflict](../domain/comparison-rules.md), alone or beside other evidence? Add the variant pairs found to `possibly-same-characters.txt` first, or replace that list with the full OpenCC variant tables (Apache-2.0).
- [Death before account opening](../domain/identity-rules.md#death-before-account-opening): the causes to look for are a date rewritten by a migration, an inherited account, a wrong date of death.
- `DOCUMENT_IDENTITY_CONFLICT`: needs a Golden Case and a rule for reissued identifications, since a new passport has a new number.
- `IMPOSSIBLE_ROLE_AT_REPORTED_EVENT`: needs a Golden Case and approval of the titles (`TaiwanIdentity.AdultOnlyTitles`).
- Accumulated differences the product already records: approved by the user before a check showed that its [zero error was untested](../development/measurements.md#screening-funnel-not-adopted). Confirm or withhold? Now: not built.

**How often does a rule in force close the same person?** Now each concludes.

- `GENDER_CONFLICT`: how often is the gender wrong on the list or on the customer's record? Should MEDIUM support (address, employer, relative) hold the pair open? Which other words for a gender do lists use? Now: only HIGH or UNIQUE support holds it open, and a word not read counts as missing.
- The [two-year conflict on stated values](../domain/stated-values.md): how often on real pages and news?
- A list birth date on 1 January: compare it as a year everywhere? Does a vendor deliver estimated dates on another fixed day? Now: it concludes no MATCH on name and birth date, but is a full date in every other comparison, so it can conclude NO_MATCH, and it can raise a same-name stranger to PROBABLE_MATCH.

**Matches.**

- Whose identification is it? A relative's record with the customer's number, or a recycled number, with the same birth date passes the [direct match](../domain/direct-matches.md#direct-identification-and-birth-match). How often, and does any field tell the holder?
- Should the direct identification match be looser on weak counter-evidence: several birth dates or identifications of which one agrees, an unparseable field, a stated age that cannot be compared? Now: these block it.
- Row 4 of the [stage 3 table](../domain/identity-rules.md#stage-3-table) raises same-name strangers to PROBABLE_MATCH by the year alone. Ask for more? GC-07 would help.
- The lower threshold of the match weight needs an origin for a news item (copy or independent report) and attribution to the Profile's person. Now: [withheld](../development/measurements.md#match-weight-thresholds).

**To approve.** Now each is in force as built.

- The variant characters (`CharacterVariants`) and the romanisation table (`Romanization`).
- The minimum age for an adult role, 14 (`IdentityParameters.MinimumRoleAge`).
- The dependence factor 5 of the common-name guard (`NameFrequencySettings`). A nationality other than Taiwan's stays REVIEW on name and birth date until it has its own statistics.
- The guards of the match weight's two rules.
- The points of the [scoring rule](../feature/identity-adjudication/scoring-rule.md) (`ScoringRule.Version`, a proposal); they decide nothing.
- The wording of the contrastive explanation (`wouldChangeIf`).
- The precedence that gives the [Case-level result](../domain/pair-result.md).
- Every sentence of `docs/domain/` marked "(not ruled on by the user)", above all: a court judgment's stated values conclude NO_MATCH like a received page's; a tax number has no jurisdiction beside a foreign nationality; three safe bounds of the weight's parameter set.
- Priority HIGH for every Sanction pair left in REVIEW, strangers included, where LOW was asked for strangers.

**Before use in another country**: the national ID checks, the address keys, the romanisation tables and the variant folding are Taiwan's. Make them per country? Now: only the direct name and birth match is.

**Legal persons and ships** (needs an entity Golden Case):

- How is a customer that is a ship marked? Now: only 船舶, Vessel or Ship in 客戶類型 is read as one, so no IMO number concludes until the bank writes one.
- May a different number under the same key conclude NO_MATCH? Now: REVIEW, since a branch can hold its own.
- Which formats have other countries' registration numbers? Now: only Taiwan's concludes.
- May a legal person's tax field take its country from 國籍? Now: it does.

**Placeholder thresholds** to calibrate from labelled Cases: `NameSimilarityThreshold`, `JaccardThreshold`, the n-gram floors, BM25 and rank-fusion constants, the scattered birth date cut-off, the shortest comparable identification. None gives support, a conflict or an alert.

## PEP and Sanction

The bank decides.

- Keep each of these? Now: a listed person whose attached item states an acquittal or no outcome is a hit; a former PEP and a PEP without role detail are a hit; an inactive sanction entry is unknown until an active measure is confirmed.
- Which PEP and RCA categories does the bank use beyond the mapped ones? Approve the words that mark a [former PEP](../domain/list-conditions.md#former-pep) and a relative outside the [family scope](../domain/list-conditions.md#rca-relationship-scope).
- Which sanctions programmes and jurisdictions are in scope?

## Article 22

The bank's compliance decides.

- **The 65 % ruling** (no bilateral direct identifier and a likelihood below 65 %: not on list) has no likelihood to use. Recommend NOT_ON_LIST for every REVIEW pair with `NO_BILATERAL_DIRECT_IDENTIFIER`, or only when no group beyond the prerequisites supports? GC-03 must stay reachable. Now: `ART22_RULING_20261014_MAY_APPLY`, no recommendation.
- Approve that ② sets aside only the adverse-news condition of an alert, so that ① or a sanction survives it? The legacy system let ② override the whole alert. Now: per condition.
- Which channels must be used before "exhausted" (③) may be claimed?
- Approve the word lists read from attached news: legal stage, predicate offences, conduct that is none, serious consequences.

## Case and execution

- **A Case with too little data**: does the bank score it 待審核 or 不符合? The bank. Now: 待審核.
- Batch volume, latency and retry expectations? The bank.
- **Mass download of Case reports**: a limit per user, the user in the log, an alert, a permission of its own? The business, once authentication is wired. Now: an instance-wide limit, a log entry and a counter (`aml.reports`).
- **Retention** of revisions, Case inputs, payloads of dead-lettered jobs, fetched pages, judgments and search runs; and is a judgment the source withdrew deleted from stored inputs too? The bank. Now: no period is set; only a page found by a search has a bound.
- RPO, RTO and backup tooling of the target database; who may read the audit view. The bank.

Known in the code, changed only on a measurement:

- The second look accepts any part of the context as its quote (`SecondLookVerification`), a single character included. Tighten it only by the stage vote's precision and coverage.
- Page and search jobs that wait hold a worker slot, and one handler's failing upkeep stops every claim. It delays; no wrong decision or lost write was found.
- With a supplied lower threshold only: a far stated age beside a compatible one weighs as a difference, and a NO_MATCH by the weight can list supports as its decisive evidence.

## External sources

The user decides unless said otherwise.

- **Search provider**: a first live run of the [adapter](../feature/search/grounding-search.md), and which model `Search:Gemini:Model` names. Each search the model runs is billed, and no setting limits their number, so cost grows with the Cases searched. Now: built from the documentation, never run live.
- **Query keywords**: approve `SearchQueries.Taiwan` and `Search:MaxQueries`. The lists stay apart: one query with all of them found far fewer pages. Natural persons were not measured.
- **Allowlist**: which domains, and the wording of the exemption for attached URLs? Now: `Search:AllowedHosts` has no default, and a host with a provider does not start without it.
- **Court judgments**: who holds the account; which kinds and courts; is the history of the monthly archives wanted; should a new judgment re-screen existing customers? Now: the [collection](../feature/public-text-reading/court-judgments.md) is built and has never asked its source.
- **A deliberate re-read** of a kept page (an article corrected or withdrawn): when, and how asked for? Now: a kept page is never fetched again.
- **Page assessment**: approve the categories; which complaint count is high, over which windows and counted for whom; what makes two sources independent; what a highlight is and how many; may forums be allowed, and how reliable is a post? Now: the [assessment](../domain/source-admission.md) runs, highlights and complaint statistics are not built.
- **A page that addresses the model**: may one model's `NONE` keep a page out, and should such a page be asked again in parts? Now: it is not read into the Case ([residual](../development/measurements.md#page-assessment)).
- **A firm as the party of a page**: what may an agreeing name conclude? It needs pairs whose truth is known. Now: a candidate, always REVIEW. A product makes no candidate.
- **Which sites may be read**: Threads, Instagram and Facebook close themselves to crawlers and need the operator's written agreement (business and counsel). Which user agent is declared, and does assessing a page count as the use a site's signal allows? Now: each site's robots file is obeyed, and a closed page stays a reference.
- **Page kind and publisher**: read them from the page, or from the allowlist entry? Now: the URL's host, scored as allowlisted news.
- **A page dated only by its update**: may that date become the report date? Now: its stated ages are `AGE_NOT_COMPARABLE`.
- **Victim words that conclude NOT_HIT**: measure them on news, since a complainant in one count can be a defendant in another (互告).
- **Anonymised and masked names** on a page (王姓男子, 王○明): candidates by surname? Now: none.

## Target architecture

The user decides.

- Where does the search service process a query that holds the customer's name, and what does the provider keep?
- How many persons does a lookup by a common name return, with and without the birth year?
- May the news vendor's text be processed outside the bank (`readText`)? The bank, with the vendor, before production.
- Shall a legal person be looked up, by the assessed parties or by firms read from the text? Now: refused (`LOOKUP_KIND_NOT_SUPPORTED`), and the bank sends none.
- Shall an incomplete judgment lookup keep a Case open, and for which causes? With `MORE_PAGES` the customer's own judgment may lie beyond the first ones taken. Now: it is said on the Case, which can close.
- **An Agent as a second caller of the platform**: may it read a page's text, which is untrusted for a model; which rights and quota per caller; subjects that are financial products? Now: not built, and no operation checks who calls.

## Technology governance

The bank decides.

- Is .NET approved for production support?
- SQL Server or Oracle, and which version?
- Which container platform and CI/CD controls, and which SAST, SCA, SBOM and patch deadlines?
- When does the list data refresh: a schedule, or which source events?
- Should the fused results of the list search also become a Case's candidates, and how many? The user. Now: only identification, exact-name and reading matches do.

## Models and training material

The user decides.

- **Is Gemini 3.5 Flash-Lite as good a stage reader as the measured Gemma?** It was never run on the labelled sets; comparing them needs the sets sent to the API, and the cost approved. The harmful errors seen: a victim read as indicted, and a case that is not criminal read as `ACQUITTED`. Is another Gemini model tried?
- **A key that expires**: `StageModels:LlmApiKey` is read once at the start, so Vertex, whose token lasts an hour, needs a token source first.
- Token vectors of bank documents were once uploaded to Colab for a design then rejected; they can be turned back into approximate text. Was that within what was allowed?
- Samples of public releases gathered after the first: who reads them, and may they be used?
