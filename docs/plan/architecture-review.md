# Architecture review

A review of the system as built, against the frame the user set on 2026-12-09: a cloud-native base; C4 as the lens (context, container, component, code); modules cut by domain-driven design, with `Aml.Core` as plain as it can be; non-functional requirements deciding the architecture's shape; and, because an Agent will be a second caller, solid identity and authorization, observability, and records that cost can be allocated from.

What is stated as fact was read in the code (commit `9084106`, then the streamed page read of change 216). Everything under a heading or in a column marked **Proposed** is Claude's proposal and is not built; none of it is a ruling. It was reviewed by a second model family (handoff 219, 2026-12-09), whose corrections are in the text. Decisions that are the user's are collected in [decisions asked for](#decisions-asked-for). The rules in force stay in the feature documents and in [decisions](../decisions.md); this document links to them and does not restate them.

## Summary

| Lens | State | The gap that matters most |
|---|---|---|
| C4 1, context | sound | the Agent is a named actor with no identity |
| C4 2, containers | two deployables with one versioned contract; never deployed | the platform keeps its state in a local file, so it is one instance and loses its pages on a restart |
| C4 3, components | dependency rules enforced by tests | the platform has no internal components; its pages are in a local file, behind a port that no longer needs a transaction |
| C4 4, code | one owner per rule, tests by decision table, mutation score 0.929 | the widest classes are being cut by responsibility, a file at a time (the three application services, the two export readers, the news models' reader and reading, the digest's events: done; [code](#c4-level-4-code)); `Aml.Services` still passes four outcomes between a job and its worker as exceptions |
| DDD | the namespace order is a usable context map; the platform names nothing of the Case context (`AML0008`) | one `Aml.Core` assembly serves both deployables |
| Core as POCO | no package, no I/O, no clock, no JSON options or converters of the stored or wire formats; storage ports and the ambient flag in the application layer | no file names `System.Text.Json` (the ratchet on each file's uses lists none); the match weight's default set is still Core's, as code, and the fallback where a caller gives none |
| Identity and authorization | none anywhere | everything below depends on it |
| Observability | traces, metrics, logs exported; four alert rules; a platform request joined to its bank call by the caller's request id | no actor, no audit trail |
| Cost allocation | nothing that can be reconciled | no usage record, no caller to allocate to |

The order that follows from it is in [order of work](#order-of-work).

## Requirements that shape the architecture

A requirement is listed here only if it forces a structural choice. *Measured* means a number exists from a run; *placeholder* means a default nobody measured; *open* means no value.

| Requirement | Source | What it forces | State |
|---|---|---|---|
| Customer data stays inside the bank; exactly two name-carrying exits | [personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary) | two deployables; the platform keyed by document, never by person; no trace context across the boundary | built, tested (`PersonalDataBoundaryTests`) |
| A wrong MATCH or NO_MATCH costs far more than REVIEW | [decisions](../decisions.md#identity-and-identification) | deterministic rules decide, a model only reads; every decision explained by codes; a second model family reviews a deciding rule | built |
| A decision can be shown again | [lineage](../feature/pipeline-api-and-batch.md#persistence) | append-only revisions, inputs pinned with the Case, versions in the lineage | built for inputs and pages; the platform's readings are not pinned ([open](open-questions.md#external-sources)) |
| A Case can carry news by the hundred | user, 2026-12-09 | many URLs a request, receipts, fetch jobs independent of the connection, a streamed answer; a Case carrying its URLs, analysed at once and re-analysed when they settle | built (a Case's URLs: change 217, [received URL](../feature/external-sources.md#received-url-source-2)) |
| A site is asked one request at a time, at its own delay | [common path](../feature/external-sources.md#common-path) | a floor on first-read latency (URLs on one site × delay); the reason reuse by URL matters | built |
| What was read of a news URL is kept; what a search found is not | user, 2026-12-09 | two retention classes in one page store (`transient`) | built |
| A second caller, an Agent, whose volume the bank does not control | user, 2026-12-09 | caller identity, authorization by operation and by resource, a quota and a usage record per caller | **not built** |
| One caller's burst must not starve another's work | follows from the row above | the fetch queue shared fairly between callers; interactive work ahead of bulk | **not built**: one queue, first come first served, a priority column unused for this |
| Who did what can be shown and not denied | the bank's audit needs ([target](../feature/system-overview.md#deployment)) | an audit record apart from telemetry, written with the act | **not built** |
| The platform fetches what callers name, and holds a provider's key | [URL guard](../feature/external-sources.md#received-url-source-2) | every fetch through the address guard; egress limited by the network; keys in a secret store | guard built and tested; egress rules defined, never applied; no secret store defined |
| The platform scales out | cloud-native base | a stateless platform host: state in managed stores, work in a queue any instance can take | **not built** (one instance, local file) |
| Latency of an analysis | [service](poc-delivery-plan.md#service) | — | open; measured: about 0.6 ms CPU a Case without models, 0.3 to 8 s with the ONNX models by news length |
| Availability, recovery point and time | [operations](poc-delivery-plan.md#service) | replication and backup of both stores | open |
| Retention of revisions, pages, search runs, audit and usage records | [open questions](open-questions.md#external-sources) | storage lifecycle rules, deletion paths | open, except the transient pages' one-day bound |
| Clean licences only | [decisions](../decisions.md#licences) | no commercial package or model anywhere in either image | built |
| Other countries later | user, 2026-12-01 | country rules and thresholds as parameters, Taiwan one profile | partly: name statistics and identity numbers are profiles; text rules are Taiwan's |

**The open rows are architecture, not tuning.** Without a latency target the choice between an in-process worker and a managed queue cannot be argued; without recovery objectives the stores cannot be chosen between single-region and multi-region; without retention the usage and audit records have no lifecycle. They are asked for [below](#decisions-asked-for).

## C4 level 1: context

```mermaid
flowchart LR
  officer[Case officer] -->|reads the Case report, disposes| kyc
  aml[Bank AML system] -->|Cases: customer + candidate list records| kyc[KYC Screener]
  agent[Agent, later] -->|queries, URLs| kyc
  kyc -->|one query string| search[Search provider: Gemini with Google Search]
  kyc -->|fetch, obeying robots| web[Public web: news, rulings, pages]
  vendor[List vendor] -->|list Profiles| aml
```

- The system identifies; people dispose ([decisions](../decisions.md#identity-and-identification)).
- **Gap.** The Agent appears in the user's plan and in no part of the system: there is no notion of who is calling, in code, in a stored row or in telemetry.

## C4 level 2: containers

```mermaid
flowchart LR
  subgraph bank[Inside the bank]
    api[Bank host, Aml.Api: Cases, lists, profiles, batches, pages, searches, reports]
    bdb[(SQLite: Cases, revisions, lists, jobs, search runs)]
    api --- bdb
  end
  subgraph cloud[GCP, public data only]
    plat[Platform host, Aml.Platform: readText, readUrls, getDocument, getDocuments, releaseDocument, searchWeb]
    pdb[(SQLite file: pages, fetch jobs)]
    plat --- pdb
  end
  api -->|platform contract v1, JSON over HTTPS| plat
  plat --> ext[Search provider and public web]
```

| Container in the target picture | As built | Gap |
|---|---|---|
| Service API (Cloud Run) | `Aml.Platform`, one process | no caller check |
| Public-data processing service (Cloud Run / Jobs) | the same process, an in-process worker polling a job table | not separable until the state leaves the process |
| Search coordination service | none; the bank builds the query, the platform runs one string (kept so: user, 2026-12-09) | the picture changes, not the code |
| Model inference (Compute Engine, Gemma) | the code calls an Ollama endpoint when configured | no host defined; the platform runs with no language model |
| Public document store (Cloud Storage), public fact store (BigQuery) | defined in OpenTofu, unused; pages in a SQLite file on the instance | **state is local**: one instance, no rolling update, pages lost on a restart |
| Scheduler | none | flow A (timed collection) is not built |

**Cloud-native properties.** Held: configuration from the environment, containers that run unprivileged on a read-only file system, health checks, a drain on shutdown, idempotent jobs with leases, timeouts and failure classes on every outbound call, telemetry over OTLP, infrastructure as code checked in CI. Not held: statelessness and scale-out (above), identity between the services, secrets in a secret store, an image built and deployed by a pipeline, and anything proven on a real deployment: the definitions have never been applied, and the streamed answer has only been run against the test host, never over a real connection through a proxy.

## C4 level 3: components

### Bank host

```mermaid
flowchart TB
  subgraph Api[Aml.Api: endpoints, composition root]
    ep[Cases, Lists, Profiles, Batches, Pages, Searches, Codes endpoints]
  end
  subgraph Host[Aml.Hosting: what both hosts compose alike]
    hs[models, search provider, page reading, job worker, problem answers, telemetry]
  end
  subgraph Svc[Aml.Services: application services]
    cg[CaseInputGathering] --- ci[CaseIntake] --- cs[CaseService] --- bs[BatchService] --- jd[JobDispatcher] --- ls[ListService] --- ss[SearchService] --- pr[PageReceiver] --- pf[PageFetcher]
  end
  subgraph Core[Aml.Core: domain]
    an[CaseAnalyzer] --> id[IdentityAdjudication] & sc[Cases.Conditions] & asm[Cases.Assessment]
    ex[Cases.Explanation] --> an
  end
  subgraph Infra[Aml.Infra: adapters]
    st[Persistence] --- rd[Txt / Html readers, xlsx report sink] --- pc[Platform clients] --- md[Ollama, ONNX models] --- sr[Search provider]
  end
  ep --> Host --> Svc --> Core
  Host --> Infra --> Core
  ep --> Svc
  ep --> Infra
```

`Aml.Platform` sits where `Aml.Api` does, over the same `Aml.Hosting` ([dependency rules](../../AGENTS.md)).

- **Held.** `Aml.Core` references no package. Its 64 namespaces form one order, each using only those before it, held by the build (`AML0003`) with further forbidden pairs. The build's checks ([build checks](poc-delivery-plan.md#build-checks)) hold the rules that matter (the deciding code reads no score, no digest, no news text; text cleaning in one place; the personal data boundary).
- **Held: project references.** Each project references exactly its row's projects and the two hosts reach each other through no chain (`AML0004`); the platform names neither `IdentityAdjudication` nor `Cases` (`AML0008`).
- **Gap: the application services are wide.** Constructor parameters: `CaseService` 12 (the writer only: the read side is `StoredCases` 1, the Profiles' lineage `ProfileLineage` 2), `SearchService` 6, `CasePagesService` 7, `JobDispatcher` 4 (its job handlers one parameter). The grounding search is two types: `SearchService` 6 (the run: queries, provider, record, write intent) and `KeptPages` 4 (a run's kept pages: submit, wait and gate, release). The job table is three types by responsibility: `BatchService` 2 (a batch as its caller sees it: submit, read, rerun), `JobDispatcher` 4 (claim, lease, deadline, the slots, the stop) and `JobOutcomeRecorder` 4 (an attempt's outcome written under its lease, the backoff, an unmapped exception's outcome), which the dispatcher alone builds and shares its warning sink with. The received pages are three types by responsibility: `PageReceiver` 2 (the receipts and the reuse rule, the release, the read as the pages settle; the port `IReceivedPages`), `PageFetcher` 4 (the `FETCH_PAGE` job: fetch, store the outcome under the job) and `PageReader` 7 (a fetched text into persons and judgment); they share only the store port.

### Platform host

As built the platform is three endpoint files and a composition root over the same `PageReceiver` and `PageFetcher`, the stage and news models, and the search provider. The target picture names five components; their state:

| Component in the target picture | As built |
|---|---|
| Document fetch and parse | `Infra/PublicTextReading/Web` (guarded fetch, robots, main text), inside the fetch job |
| Extraction | `Core/PublicTextReading`, `Core/PublicTextReading/Stages`, `Core/PublicTextReading/Pages` readings, inside the same job |
| Evidence quality check (does a quote match its source) | built as rules, not as a component: the second look keeps only a quote found in the text, and the bank's client refuses a reading whose quote is not in the text it sent (`NewsStages.QuoteFound`, `ReadingFaithfulness.StageUnfaithful`). No separate step checks a digest's events or marks omissions |
| Answer assembly | the endpoint writes the stored record |
| Output and storage routing (A / B kept, C not) | the `transient` flag on the page store |

**The page store's port needs no transaction.** BigQuery has no cheap transaction and a managed queue shares none with the data, so `IPageStore` assumes none: each operation writes in an order whose every prefix is harmless (a page marked `PENDING` before its job is queued, a page's jobs deleted before the page), and the same operation run again completes it; the fetch job's ids follow from its key, so a repeated submit names the job the page already waits for, and with no submit the job worker's upkeep queues it a minute on (its probe, run every round, reads index entries only: with 10,000 `PENDING` pages of 2 KB text, all with their jobs, a median 7.5 ms against 86 ms when it read the page rows; 21 runs on one machine, 2026-12-10) ([the page store's writes](../feature/pipeline-api-and-batch.md#the-page-stores-writes)). SQLite is still the one implementation. **Gap:** the pages are still in the instance's file (Cloud Storage and BigQuery behind the port are not built), and the job store's dead letter still fails a dead fetch job's page in its own transaction (`Page.FailDeadLettered`, run by the page store as the job store's [owner](../feature/pipeline-api-and-batch.md#sql-catalog)).

## Domain-driven design: the context map

The two sides, the six Contexts, each one's responsibility and side, and the relations between them have their home in [contexts and boundaries](../domain/contexts-and-boundaries.md); this section maps them to the code and records what is found there.

**Between the deployables.** On the bank side the checks of every answer (`PlatformAnswer`'s strict reading, `ReadingFaithfulness`'s against the text sent) are the anti-corruption layer towards the platform's public data; `GeminiWebSearch` with its types (`Infra/Search/Gemini/`) is the one towards the search provider. The Agent will be a second customer of the same published language, the [platform contract](../feature/platform-contract.md).

**Inside `Aml.Core`.** The 64 namespaces are the six Contexts, one folder each (the storage ports, application layer, are in `Aml.Services`); the full list is the [namespace order](poc-delivery-plan.md#namespace-order):

| Context | Namespaces |
|---|---|
| Shared kernel | `SharedKernel.TextCleaning` (the text cleaning module, before all), `SharedKernel` (used by most of the others), `SharedKernel.Dates`, `SharedKernel.Ids` (the identifiers every Context passes), `SharedKernel.Normalization` with its `.NameForms`, `.Documents` and `.Addresses` |
| Parties and lists | `PartiesAndLists`, `PartiesAndLists.Parties`, `PartiesAndLists.Profiles`, `PartiesAndLists.Retrieval` after its `.Terms` and `.Aliases`, `PartiesAndLists.NameStatistics` (named only by `IdentityAdjudication.DirectMatches`, for the common-name guard of the identity decision; the Case reaches a country's statistics only through its `NameFrequencyPolicy`, for the lineage and the explanation) |
| Public text reading | `PublicTextReading.Sentences` (a text's sentences and clauses, which every reader shares), `PublicTextReading.Stages` with its wording, forms, rules, vote and second look, the readers of names, ages, identifiers, procedure events and the news models, `PublicTextReading.Digest`, `PublicTextReading`, `PublicTextReading.Pages` (a page's reading and judgment); `IdentityAdjudication.PairEvidence` and `.DecisionOrder` also use `PublicTextReading` on the bank for the values attached news states next to a Profile person's name |
| Search | `Search` (queries, filter, found-page gate, run) |
| Identity adjudication | `IdentityAdjudication` (the outcome), `.PairEvidence` after its `.Parameters`, `.PairDates` and `.Notes`, `.LegalPersons`, `.HardConflicts`, `.DirectMatches`, `.Stage3`, `.MatchWeights`, `.DecisionOrder` |
| Case | `Cases.Conditions`, `Cases.Assessment`, `Cases.Scoring`, `Cases.Codes`, `Cases`, `Cases.Explanation`, `Cases.State`, `Cases.Report`; the words a person reads are kept apart from the code that chooses them: the explanation's in `SummarySentences` and `ComparisonWords`, the report's in `CaseReport.Wording.cs`, a Case summary's in `CaseViewWords` |

Across Core, a word or sentence in a method body is either output kept in its folder's wording class (`*Words`, as above) or vocabulary a reader reads data with, named in its folder's glossary or a small words class beside the code that reads it (`ProfileRelations`, `GenderValues`, `FieldLabels`, `EventWords`, `IdentifierWords`, `CourtOrderWords`, `OfficialListWords`, `NewsRoles`, `CorrectionText`); what stays inline is a glossary or character table's own body (`SecondLookGlossary`, `TextCharacters`, `TextFolding`, `TextSpacing`, `ChineseNumerals`, `CodeCatalog`, `ProfileFileNames`), the evidence details' shape that the code catalog and the native-name check read back (`EvidenceDetails`: a code, its measures in （）, codes joined with ；), and a single punctuation character a parser splits on.

Findings:

1. **One assembly serves both deployables.** The platform's image contains the identity and Case code it must never run; only the build's checks keep the platform from calling it. The platform names nothing of the Case context: the JSON options and the wire types of `readText` and `searchWeb` are in `Aml.Contracts`, and the readings port with its reading (`INewsStageReadings`, `NewsStageReading`, `AmlRelevanceStated`) in `PublicTextReading`, the public text reading context (`AML0008` forbids the platform `IdentityAdjudication` and `Cases`, and the contracts the deciding namespaces).
2. **`Cases` holds formats beside the analysis**: the Case input files' names (`ListSearchFile`, `RequestedPages`, the page snapshots' in `PageCandidates`); the stored format's version is in `SharedKernel` (`StoredFormat`).
3. **`IdentityAdjudication` (38 files, 2,735 lines) is laid out by concern**, a folder a step each using only those before it (the pair's evidence, legal persons, hard conflicts, direct matches, stage 3, match weights, the rule order); the texts are read inside `PairEvidence`: `CandidatePair` reads the Profile's notes through `PairNotes.ReadNotes` and passes that reading into `PairTexts.Of`, which reads the attached news. `AML0014` exempts only `PairTexts.cs`, the one adapter of the attached news's text, and scans `PairNotes.cs` like the rest.
4. **Domain types are also the API's types.** 453 `Description` attributes and 39 `Sensitivity` marks on Core records are read by the bank host to build its schemas. The contract cannot move without moving the domain; a deliberate shortcut while the contract may still change.

## How plain is Core

`Aml.Core` has no package and no framework reference, no logger, no HTTP, no file access, no random source, no generated identifier. What is not plain domain code, with a verdict that is **Proposed**, not ruled:

| Kind | Count | Proposed |
|---|---|---|
| Storage ports with `Task` signatures (Case, job, list, page, search stores) | 5 ports, 34 methods | **Moved** (change 236) to the application layer, `Aml.Services/Ports`: no Core code called them; Infra references Services to implement them |
| Ambient flag `WriteDurability` (`AsyncLocal`) | 1 | **Moved** with the ports (change 236); it is infrastructure |
| Serialization | `System.Text.Json` in no file of Core, held by a ratchet of the build (`AML0009`) on each file's uses, by the name matched and how often | **Moved** (change 251): the options, the enum converter, the resolver that requires enums, and the Case input files' JSON (static extension members of `ListSearch`, `PageSnapshots`, `RequestedPages`, so their callers are unchanged) are in `Aml.Contracts`; the stored format's version stays in Core (`SharedKernel`'s `StoredFormat.Version`), which the Case stamps and the database checks. **Moved** since: the `JsonIgnore` marks to one modifier, `AmlJson.CoreMembers` (each member by `nameof`), on `AmlJson.Options` and both hosts' HTTP options; the computed `HitExplanation.AllNewsDigests` became a method; the codes' spelling is `EnumCodes`' own (a test sweeps every Core enum against `JsonNamingPolicy.SnakeCaseUpper`); the match weight's parameter file to `Aml.Infra` (`IdentityAdjudication/MatchWeights/FellegiSunterParameterJson`; `Aml.Contracts` may not name `IdentityAdjudication`, `AML0008`), its default set written in Core's code; `PartialDate`'s `[JsonConstructor]` to `AmlJson.CoreMembers`, which reads it through its default constructor (no contract customisation picks another), its parts kept as read and the whole checked as its constructor checks it (a missing year, a month 13 or a day the month lacks still throws `ArgumentOutOfRangeException`, before the serializer's own required check), and marks the year required for the schemas only, so the JSON, what it refuses and the schemas are unchanged (the Case schemas add the `default: null` of its optional parts, which the exporter took from the constructor). **Open**: Core still falls back to `FellegiSunterParameters.Default` where a caller gives no set; making the set required touches some 540 call sites, mostly tests |
| Clock | 0 | **Done**: the analysis date is a required argument of `SourceConditions.Determine`, `DetermineWithNews` and `DetermineFromReading`; a Case's is the bank's local date from the host's `TimeProvider` (`CaseService`), and each tool passes its own |
| Reflection on the assembly's version | 0 | **Done**: the host reads its entry assembly's informational version once (`HostSetup.AppVersion`, `Aml.Hosting`) and gives it to `CaseService`, which passes it to `AnalysisLineage.Of`; the stored lineage is unchanged |
| File-name handling by the operating system's rules | 0 | **Done**: a Case input file name's last segment is `ProfileFileNames.LastSegment`, after the last `/` or `\` on every operating system, used by the list search, requested pages, page snapshots and per-Profile file readers |
| Source ports with `Task` signatures (page judge, web search, received pages, stage readings) | 4 | **Keep**: they are the domain's questions to the outside; one domain routine (the page judgment) is written around its port |
| Model ports, synchronous (stage reader, second look, embedding, news model) | 4 | **Keep**; the second look's routine around them is asynchronous through delegates, in 3 files (`SecondLook`, `SecondLookFacts`, `SecondLookVerification`) |
| Exceptions about transport (`Platform…Exception`, `WebSearch…Exception`) | 5 | **Keep with their ports**, named for what the port could not do, not for HTTP statuses |
| Embedded reference tables (romanization, variants, name statistics, the match weight's parameters) | 6 files | **Keep**: reference data of the domain; one table (`hans-hant`) is loaded by two owners and should have one |
| `Description` and `Sensitivity` attributes | 453 and 39 | **Keep for now** (finding 4 above) |
| Generated regular expressions, static read-only tables | 117 and 41 | plain .NET, no change |

After the *move*, *remove*, *pass in* and *replace* rows, Core holds domain data, domain rules and the domain's own ports, and nothing else.

## C4 level 4: code

- **Held.** One owner per rule (result labels, the candidate limit, the reuse rule, the settle rule were each brought to one place on 2026-12-09). Decision tables are one theory with a row a cell, expected values from the documents. Time and outbound calls are injected. Missing values stay missing. Every emitted code is in the catalog.
- **Measured.** Mutation testing of Core (Stryker, at commit `bab4eea`, 18 of 19 folders): 8,479 testable mutants, score 0.929. Strongest where conclusions are combined (`Assessment` 1.000, source conditions 1.000, identity 0.958 to 0.995); weakest in `Retrieval` (0.747) and the stage rules (0.859). Tests for the survivors that could mean a wrong conclusion are being written (change 218).
- **Gaps.**
  1. Closed: `IdentityDecisionPolicy.cs` is 107 lines, the rule order alone; the rules it asks are `Stage3Table`, `MatchByWeight`, `NoMatchByWeight`, `EntityDecision` and `DecisionContrast`.
  2. `Aml.Services` uses exceptions as control flow between a job and its worker in four places (input superseded, stage answer missing, fetch to retry, search pages pending); typed results would say the same without a throw.

## Tactical model

Core is 50 static classes over 126 records that carry data and check nothing when built; one value (`PartialDate`) validates itself. A rule about a value therefore lives wherever it was first needed, and the nesting follows from it. Surveyed 2026-12-09 (128 files; counts by search, so close, not exact):

| Finding | Measured | What it costs |
|---|---|---|
| A document's rules are spread over nine static owners (`DocumentNumbers`, `DocumentKeys`, `RegistrationNumbers`, `TaiwanIdentity`, the gate's national-ID part, `EvidenceBuilder`, `IdentityDecisionPolicy`, `ProfileMerge`, `ProfileIndex`) | 12 rules stated more than once: the Taiwan national ID's shape in three places, "IMO has no country" in five, the raw comparable-key comparison four times past `DocumentKeys`, two functions named `IsEntityType` with different meanings | settled (change 245, user 2026-12-10): the number that cancels a national-ID conflict is found by `TaiwanNationalId.IsWrittenIn`, its key inside the loose key, so a Profile number written with a label in front, beside another number or a note cancels it; the merge filters document types and the index's document route does not |
| The pair (subject, Profile) has no type | 68 methods take both, in 16 files; with them travel the evidence groups (32 signatures), the news (38), the analysis date (39); the same preparation (real dates kept, texts read, national IDs compared) is written three times | a parameter list of six to nine values on the deciding path, and three places that must stay equal |
| Identifiers are bare strings | Profile key and Profile id in about 22 files and 40 signatures, one of them holding either by turns; the `WEB:` prefix written twice (one home since change 253, T4); page id in 16 signatures, its format check never called in Core | a key and an id are interchangeable to the compiler |
| A code with its field is a composed string | `CODE:field` built in 35 places (28 in the export readers, `Infra/Cases/Txt` and `Infra/PartiesAndLists/Txt`) and split, prefix-tested or compared in 9 (T5) | three field tests that look alike ask about different codes, and their prefix covers numbered fields; left as text (T5) |
| Nesting | six methods at depth 4, all outside the identity decision but one (`NotesEvents.Read`); the deciding path's worst was the contrast, now `DecisionContrast.Of` (96 lines, depth 3); both remodelled in T6 | held from growing by the build (`AML0010`) |

The model that removes them, in the order of work. Each step is one change with no change of any decision, on code that concludes MATCH or NO_MATCH: mutation-protected first, reviewed by a second model family, the decided rate and every snapshot unchanged. Names are the domain's words; no type carries a pattern's name.

| # | Type | Owns | Replaces |
|---|---|---|---|
| T1 | `Document` (existing) and a `DocumentType` value | what a type is (issued to one natural person, an entity's, IMO, national ID), the compared country, the comparable number and key, "same kind as" | `DocumentKeys`; the type tests in `DocumentNumbers`; the four raw comparisons and two thin wrappers in `IdentityDecisionPolicy`; the index and the merge then ask the same question. **Built** (change 237; read by a second model family for any input that changes a decision, evidence group, code, merge link or index route: none found): `SharedKernel/Normalization/Documents/DocumentType` (`Of`, `IsEntity`, `IsImo`, `IsRegistration`, `IsNationalId`, `IsPersonUnique`, the type constants) and `Document`'s internal `DocumentType`, `KeyCountry`, `ComparableNumber`, `DocumentKey`, `SameKind`, `IsComparableWith` are the one statement; no decision changed. `DocumentNumbers` keeps the written number. Still open: the merge filters document types and the index's document route does not; the national ID's own rules wait for T2 |
| T2 | `TaiwanNationalId` | read from a number only when format and check digit hold; its gender digit; positions differing from another | the shape stated three times; `ContradictsGender`, `FarApart`, `NationalIdKey` in the gate; the labelled-number question above, settled by a test first. **Built** (change 238; read twice by a second model family: the first reading found the gender test widened to any unequal value, restored to the two explicit contradictions and pinned; the second found nothing): `SharedKernel/Normalization/Documents/TaiwanNationalId` (`Read`, none without format and check digit; `CheckDigit`; `Gender`; `DifferingPositions`; `IsMateriallyDifferent`) holds the letter table, the gender digits and the three-position difference (`MaterialDifference`, moved from `TaiwanIdentity`); `DocumentNumbers.ComparableKey` still decides whether a written number is comparable and asks the value for the check digit; the gate compares values; the news reader's shape regexes (masked forms, no check digit) take the letters and gender digits from it. No decision changed. **The labelled number, settled** (change 245, the user's ruling of 2026-12-10, [hard conflict gate](../domain/identity-rules.md#hard-conflict-gate)): `TaiwanNationalId.IsWrittenIn` finds the customer's number where its key occurs inside a Profile document number's or other identifier's loose key, so `ID: …`, `身分證 …`, a second number, a note or a check character beside it now cancel the conflict and those pairs move from NO_MATCH to REVIEW (`NationalIdElsewhereTests`); a longer number containing it cancels too, notes and names are not read |
| T3 | `CandidatePair` | subject, Profile with its real dates kept, the texts read, the national IDs compared, the analysis date: built once | the preparation written three times; the leading parameters of the 68 methods, file by file (`EvidenceBuilder`, the gate, the policy). **Built, first part** (change 240; read by a second model family, with its own differential run over dropped dates, a null analysis date, duplicate news and oversized notes: no output differs): `IdentityAdjudication/PairEvidence/CandidatePair`, made only by `CandidatePair.Of` from each item's stated reading, holds the order of the preparation (dates kept, a suspect death chronology noted, notes and stated birth dates read, national IDs compared) and the birth dates as supplied; `IdentityDecisionPolicy.Decide` makes it, and the policy's private steps take it (its longest list nine parameters to seven, the public ones unchanged). The contrast keeps its own two steps (dates kept, national IDs compared): it reads no text, and the pair would read every item and the notes again. No output changed (every pair of the three invented sets: identity result, evidence and contrast byte-identical). **Built, second part** (change 241): a gate or direct-match method takes the pair where every caller has one: `PairNotes.NotesGaps(pair)` (three parameters to one), `HardConflictGate.NotesBirthFacts(pair, evidence)` (four to two), `DirectNameBirthMatch.Read(pair, evidence, recorded, names)` (six to four) and its `FullBirthOnBothSides(pair)`. Where a caller has no pair, the one implementation keeps the parts: `HardConflictGate.Check` (seven parameters; the tests' one-news form, in `tests/Aml.Tests/Support`, reads its own texts and IDs and keeps no real dates, and a pair made there would change that), `DirectDocumentBirthMatch.Holds` and `DirectNameBirthMatch.BirthAgrees` (the contrast calls them), `DeathBeforeAccountOpening`, `CompareNationalIds`, `ReadNotes` (the pair's own preparation), the age hints (the evidence builder). The contrast keeps its own preparation: a pair is its texts and findings as read, so a second maker without them would either read every item and the notes again or hold texts that say nothing was found where the notes would be read, which a rule taking the pair (`NotesGaps`, `NotesBirthFacts`) would take for a reading. No output changed (the three invented sets, each subject against its own and the next Case's Profiles, and 36 invented pairs reaching every gate rule, its downgrade, the three record concerns and each direct match, at the sets' analysis date and none: decision, evidence, contrast and gate byte-identical). Methods in Core with a subject and a Profile parameter on their signature line: 66 before, 63 after. Still open: `EvidenceBuilder`'s internals and the stated-value checks (`NewsStatedCheck`, `StatedAgeCheck`) take the pair |
| T4 | `ProfileKey` | a key's rules: namespace, id, page person or firm, ordinal order | the static `ProfileKeys` and the key held as text. **Built**: `SharedKernel/Ids/ProfileKey` is the key in every record that holds one, a page person's (`PagePerson`) and a page firm's (`PageFirm`) made there from the `PageId`, written in JSON as the same text (`AmlJson.Ids`), so no contract changed; the Profile id and `NewsStageRequest.ReadingKey` (an id, a key or a position by turns) stay text |
| T5 | none: a finding stays a string | — | **Cancelled** (change 250). Surveyed: `CODE:field` made in 35 places (5 in `Identity`, the 2 `Notes*` constants, 28 in the export readers) and read in 9 (8 rules in 7 files of `Identity`, `Assessment`, `Normalization`, and `CodeCatalog.Key`); every list that holds a finding is a contract (`ScreenedSubject`, `SourceProfile`, `IdentityResult`, `HitExplanation.DataQualityFindings`, `AnalysisQuality.FindingCounts`), so a value would be held nowhere: made then turned to text at all 35, read from text at all 9. Three of the field tests are prefix tests that carry a rule (`AMBIGUOUS:國籍` covers the reader's `國籍 1` and `國籍 2`), and they ask about different codes (`Disposition` AMBIGUOUS; `DirectNameBirthMatch` AMBIGUOUS or UNPARSEABLE; `IdentityDecisionPolicy` AMBIGUOUS or PLACEHOLDER_TEXT): they are not one test written twice, and a field equality would change decisions |
| T6 | none: nesting | `Contrast` and `NotesEvents.Read` on the types above; then the news digest's readers | the ratchet's table shrinks to the methods a model cannot shorten. **Built, the identity path** (change 242): no method in `IdentityAdjudication` nests deeper than 2, and its four rows left the table. The contrast asks a `DecidedPair` (what Decide gave, the pair as supplied and with its real dates kept, its national IDs compared) what each `AssumedEvidence` (the evidence assumed, agree or conflict, its label) would change: a conflicting full birth date, an agreeing one (Decide re-run), a conflicting document, an agreeing document, else stage 3 and the weight, one method each; the notes reading's events come from `NotesEvents.Event.In` (a sentence's dates in a date context), its birth statements that open a line and wrap from `LineOpenings`, a sentence's place from one `Place`; the stated ages' unreadable ones are one finding each in one statement; the match weight's code converter refuses a non-string first. No output changed (the three invented sets, each subject against its own and the next Case's Profiles, and 55 invented pairs under five weight sets, at the sets' analysis date and none; 113 notes texts, 50 of them invented: decision, evidence, contrast, notes reading, stated-age findings and the parameter set's reading byte-identical). Changes 241 and 242 were read twice by a second model family: the first reading found that a negative count of unreadable ages, which the old loop ignored, now threw; restored and pinned; the second found nothing. Mutation scores after (Stryker, tests added afterwards not re-run): `StatedAgeCheck` 0.919 (0.970 before), `NotesEvents` 0.962 (0.963), `IdentityDecisionPolicy` 0.971 (0.976); `FellegiSunter` did not finish in 40 minutes before or after. **Built, Core outside the identity path** (change 243): no method in Core nests deeper than 3, and of Core's methods at depth 3 fifteen are left of 32. The news models' reading asks each `Question` (the entity, the form asked, the sentence, read for a suspect it does not name or for the whole-case steps alone) whether a label counts for it (`Gives`); what an entity's sentences say is one `SaidOverSentences` (noisy-or, the most likely sentence as quote), its listed events one `ListedEvents` (a table row's answer kept when stronger, a filed appeal dropped under a sure dismissal, a fine or confiscation kept only where the judgment's order gives it), who a sentence naming nobody goes on about one `LastNamed`, and the steps a sentence of the order states `StepsStated`. The digest reads events from each `Sentence` (its slots and the events it gave, read once) and its `Clause`s (the condition that hedges it, its trigger words one a place); an offence word covers its places (`Cover`); a written day goes back to the latest year or month that has it. The index's reading tier walks the (name, alias) pairs sharing a reading key (`TermPostings.AliasesWithAny`) and keeps those a Case's candidates `Confirms`; a term is posted once and numbered at first sight (`Post`); BM25's term frequency is a span count; a word's terms are `WordTerms`. A page's model person takes the `Places` its forms are written, a located value the one nearest a mention (`Distance`); a bracketed country is `ReadBracketed`; the merge's refusal walks the group's `Pairs` and joins sets by `Union`; a modal's end is `ModalEnd`. Left at depth 3, with no concept behind a split: `Similarity.Jaro` (the algorithm's matching window), `NameComparison.Key`, `AliasProfiles.SortByScoreThenName` and `FusedRoutes.CollectReached` (loops per character or per alias over pooled spans, on the hot path), `NewsIdentifiers.Read` and `IdentifiersAfterName.After` (the bounds of an occurrence tie the loops), `ImplausibleAgeAtDatedDocument.RoleAChildCannotHold` (one scan under a mention budget, with early returns), `LegalStageReading.FromNews` and `RulingForm.SaidOfPerson` (a sentence's clauses with state carried between them), `SecondLookPassages.Retrieve` and `SecondLookVerification.VerificationContext` (kept as written for parity with the trained pipeline), `SentenceText.OnlyAsRelation` (called per sentence; a sequence of places would allocate per call), and the three party-type readings in `PartiesAndLists/TypeWords.cs`, `Parties/ScreenedSubject.cs` and `Profiles/SourceProfile.cs` (their vocabularies differ; a shared one is a change to the party-type rule, not to nesting). No output changed: 10,237 texts (the test sources' string literals and the three invented sets' news, received pages and external fixtures; 3,274 of them, holding invented names, read also with a fake news model that answers every label the reading branches on) and the three sets' 698 Cases with their Profiles gave byte-identical results in all 38 kinds measured, 156,917 results: the digest (people, events, their order, places and citations), the models' reading, a page's reading, stage readings, stated values, identifiers, the index's searches and candidates, the merge, country values, name keys and each Case's analysis. Mutation scores after (Stryker, tests added afterwards not re-run): `NewsModelReading` 0.818, `NewsModelReading.CourtOrder` 0.685, their survivors in the new types either pinned by a test or a probability boundary a float answer does not land on; `NewsDigest.Events` did not finish in 40 minutes; the other changed files were not run. **Built, outside Core** (change 244): no method in `Aml.Infra`, `Aml.Services` or `Aml.Hosting` nests at depth 4 and two at depth 3 (54 methods deeper than 2 in 24 files before). Each rule went to what it is about: a table row as it fills (`TableGrid` `GridRow`: column spans, row spans carried down, the cell limits), a heading, a description list, a label's control; the text written a line at a time (`TextLines`, with a table row's range in it), an element's counts, a paragraph's score, a ruling's defendant table; what one publication label states (`PublishedDates` `LabelDate`), a first line's dates, a heading's holders; a pending write run as its own savepoint (`SqliteDatabase`); a module's statements (`SqlCatalog`); the `getDocuments` answer as it is written (`DocumentLines`: the wait with heartbeats, the ids unanswered) and as it is read (one request, then its lines), one release; a fetch's hop and a robots.txt hop, a site's entry, the robots.txt groups as read; a grounding support's citations, a redirect hop, the results with links resolved once (`GroundingSources`, `RedirectLinks`); a list item, map entry or property lacking a value, a digest and an entity checked against the text (`PlatformAnswer`, `PlatformReadings`); a key line, a name row and a name table of a Profile file, a related-party block; the page judge's party; one job-worker round, the news models' warm-up, the second look's answers of a plan, the pages of a list of ids read a store read at a time. In the model readers only moves with the same operations in the same order: a window's encoder states, the rows' average, the Viterbi step's best predecessor, a mention's features and role biases, the document-role head, the anchors, the tokens a range covers, a batch's input and unit embeddings, the stage evidence kept within its budget, each tested on invented tensors (`ModelArithmeticTests`). Kept, each with its reason in the table: `NestingDepth.Check` (a tree walk keeping elements: the filter could only move into an enumeration that allocates per node) and `BertWordPiece.Words` (an iterator over characters that yields from inside its loop). No output changed: `MainText.FromHtml`, `HtmlExport.ToExportText` in every kind and `PublishedDates.Labelled` gave byte-identical results on 878 pages (every HTML literal of the tests, the synthetic set's pages, 600 generated ones); persistence and the document stream pass their tests unchanged. |

Typed with no rule of their own but that their text is not null, so an id of one kind cannot be passed as another's: `SharedKernel/Ids` holds those every Context passes (`CaseId`, `JobId`, `BatchId`, `IdempotencyKey`, `ProfileId`, beside `PageId` and `ProfileKey`, which have rules), and `Cases/TriggerEventId` and `Search/SearchId` stay with their Contexts. Each is a sealed record, so "no id" is `null`, as with the string before: there is no default id, a null member is left out when written, and a dictionary refuses a null key. Each is written in JSON as the same text (`AmlJson.Ids`; a JSON null or a missing member reads as null, which a job's payload check refuses; a SQL NULL in a nullable column reads as null), and is turned to text where a string is the format: a route, a SQL row, a log message, a telemetry tag, a report cell, the platform's document answer, a found page file's `searchId` member (read as a `JsonObject`), the page cursor (`PageToken`, one cursor for every list) and the news a page person is given as. A Profile id is a `ProfileId` from where it is read (a Profile file, a Case table, a relationship, a SQL row) and is a key's id part (`ProfileKey.Id`); the profiles route takes a key or an id as text and resolves it there (`ProfileKey.Of(text).Id`). Still text: `NewsStageRequest.ReadingKey` (an id, a key or a position by turns), a page id a client sends before it is read. Not typed, on purpose: country code (`Countries` already owns its reading), URL (`PageUrl` reads and checks; a type adds a wrapper, not a rule).

## Identity and authorization

**As built: none.** No authentication or authorization call exists in `src`. The bank's client sends the platform one header, `Accept`. The platform's Cloud Run definition admits only the bank's identity, which the client does not present, so the two cannot talk as defined. No stored row names who created a Case, started a search, imported a list or downloaded a report. The bank host's request limit is per instance because, as its comment says, a per-user limit needs authentication.

**Proposed.**

1. **Three kinds of principal**, each a validated token, never a header the caller writes: a *person* at the bank host (the bank's OIDC provider, as [planned](../feature/pipeline-api-and-batch.md)); a *service* (the bank host calling the platform; a batch client calling the bank host); an *Agent acting for a person*, a token that carries both the Agent (actor) and the person it acts for (subject), obtained by token exchange.
2. **The platform sees a service or an Agent, never a person.** The person an Agent acts for is known to the bank host only; no token, tag or record that reaches the platform names a bank employee, as none names a customer. The list of what may leave the bank ([personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary)) gains nothing from this proposal.
3. **Authorization by operation and by resource.** A scope per operation family on each host (bank: read Cases, write Cases, import lists, submit pages, run searches, download reports; platform: read text, read URLs, search). On top of it, a rule of *which* resources: on the bank host which Cases a person or an Agent may read (the bank's own entitlement, a decision asked for below), and an Agent never more than the person it acts for; on the platform a transient page belongs to the caller that submitted it, so only that caller reads or releases it (a kept page is public data and shared). A policy per endpoint; no check inside domain code.
4. **Bank to platform.** A Google-signed identity token for the platform's audience, from workload identity federation on the bank's cluster, checked by Cloud Run before the request reaches the code and again by the platform to learn *which* caller it is.
5. **The caller as a value the application layer receives.** A small record made by the host from the validated token and passed to the application services; Core never sees it.
6. **Quota per caller on the platform**, counted in the units queued (URLs, queries), not in requests, held in a counter that is updated atomically with the acceptance of the work and is separate from the usage ledger; refused with a problem code of its own. A ledger read at request time would be slow and would let a burst through before its rows are visible.
7. **Fair use of the fetch queue.** Work is taken by caller in turn, interactive before bulk, so one caller's 500 URLs do not hold another's ten.
8. **Who did what.** Each stored write names its caller; reads of Cases and report downloads leave an audit event, on the bank host.

## Observability

**As built.** One activity source and one meter. Three spans in code (analysis, search, report) besides the request spans. Nine instruments, among them analyses by result, job attempts by outcome, stage reader calls by reader and outcome, analysis duration. Logs are structured and carry ids, never a name or URL. Trace context does not leave the bank host, by a propagator that writes nothing and a test; a random request id does (proposal 1). Four alert rules whose thresholds are placeholders and whose expressions no tool has checked.

**Gaps.**

1. **No actor on anything**: no span, metric or log says who asked.
2. **No correlation across the boundary.** *Closed* by proposal 1, built: trace context still stays in the bank, and a platform request is joined to the bank call that caused it by the caller's request id.
3. **No audit trail distinct from telemetry.** Telemetry is sampled and lossy by design; who read which Case must be neither.
4. **Unmeasured work.** No instrument for the news models, the second look, bytes fetched, a search provider call, or the model's token counts. No sampler is set. No resource attribute but the service name.
5. **Alerts are unverified** and none watches a caller's quota or cost.

**Proposed.**

1. **A request id the caller makes.** **Built** ([request id](../feature/platform-contract.md#request-id)): the bank's client sends each platform request with an id that is random and derived from nothing (not a trace id, not from the Case), and logs it beside its own trace and Case id before sending. The platform records it with what it did. The join happens inside the bank only; and because the caller holds the id before the call, a request that times out after the platform did the work can still be joined. It adds one header to what crosses; its entry in the personal data boundary's list is the user's to add (`docs/domain/`).
2. **Caller on every platform span and log**, as a low-cardinality attribute (the service or Agent).
3. **An audit event store** on the bank host, append-only: who (caller, actor, subject), what operation, on what (Case id, search id, page id), when, outcome. On the platform the audit record names the service or Agent and the operation only (point 2 of the identity proposals). Where the store has no transaction with the write it describes, the event is written first and the write refers to it, so a write without an event cannot exist.
4. **Instruments for the units cost is counted in** (next section), and a stated sampler.

## Cost allocation

**As built: nothing that can be reconciled.** There are counters of model calls and logs of queries sent and pages kept for a search, but no model token or character counts, no fetch volume, no caller to allocate to, and metrics are not a ledger.

**Proposed: a usage record, written once per billable attempt, by the one place that makes it.**

| Field | Meaning |
|---|---|
| id, time | one id per attempt that reached a provider or did the work: a retry that calls the provider again is a second record, because it is a second cost; a failed or timed-out attempt is recorded with its outcome |
| caller | from the validated token: the service or Agent, nothing finer |
| operation | `searchWeb`, `readUrls`, `readText`, … |
| unit and quantity | search queries; pages fetched, with their redirect hops and robots fetches; bytes fetched; characters read by a model; model calls and model seconds; tokens where the provider reports them |
| provider or model, version | whose price applies |
| request id | the caller's (above): the join to the caller's own records |
| outcome | done, refused, failed: a refused request still shows demand |

- **A fetch job carries its caller and request id**, so work done after the request ended is still attributed. Today the job's payload holds the page id and URL only.
- **A page fetched once and read by many.** The fetch is recorded against the caller whose request queued it; a later caller answered from the store gets a record of a stored read at no provider cost. Whether the first caller alone bears the fetch is a chargeback rule, [asked below](#decisions-asked-for).
- **No free-text tag crosses.** A caller-declared allocation tag would be a channel for Case-derived values and a key that joins a customer's search, URLs and readings on the platform. The platform records the caller and the request id; allocation finer than the caller (a Case, a segment, a business line, a cost centre) is done by the caller in its own systems by joining on the request id. If a tag on the platform is ever wanted, it is one of a short list registered with the caller's identity, never text the request supplies.
- **What a record cannot hold** is the platform's own running cost (instances, storage, query scans): that is shared out by each caller's share of the recorded units.
- **On the platform** the records go to an append-only table beside the fact store; allocation is a query joining usage to a price table by provider and date. The quota does not read this table (identity proposal 6).
- **On the bank host** the same record covers the work done in the bank (model compute in the one-application mode, analyses, reports), and there it may name the Case.
- **The record type is plain data; writing it is a port** of the application layer, designed for a store without transactions: an append that is safe to repeat under the same id.
- **Kept work nobody collects.** The platform finishes every queued fetch whether or not the caller returns (user, 2026-12-09); the usage record is what shows that cost and whom it belongs to.

## Order of work

Each step is usable alone; later steps depend on earlier ones.

| # | Step | Why here |
|---|---|---|
| 1 | A Case carrying its news URLs (change 217), on the streamed page read (216, merged). **Built**: `pageUrls` and the `PIN_CASE_PAGES` job ([received URL](../feature/external-sources.md#received-url-source-2)) | the shape of the page operations must be settled before the store changes under them |
| 2 | Guards of project and context references (**built**, now checks of the build: `AML0004` to `AML0008`, `AML0009`, a ratchet on what Core uses of files, network, clocks and randomness, on each listed file's uses by name and count, and `AML0010`, a ratchet on control statements nested deeper than 2: 77 methods at depth 3 and 19 at depth 4 in 50 files on 2026-12-09; 74 and 18 in 46 files after change 242; Core: 32 and 6 in 22 files before change 243, 15 and 0 in 11 after; outside Core: 42 and 12 in 24 files after change 242, 2 and 0 in 2 files after change 244; none to be added), in the scope that passes today: `Aml.Api` and `Aml.Platform` never reference each other; `Aml.Platform` uses nothing of `IdentityAdjudication` or `Cases` and the namespaces nested in it | hours of work |
| 3 | Caller identity: the record, the token checks on both hosts, the bank's token to the platform, scopes by operation, ownership of a transient page | everything Agentic and every cost figure needs it |
| 4 | The page store's port without transactions; the received pages split into receiving, fetching and reading; then Cloud Storage and BigQuery behind the port. **Built**: the port without transactions, its writes ordered and repeatable (`PageStopTests`, [the page store's writes](../feature/pipeline-api-and-batch.md#the-page-stores-writes)), and `PageReceiver`, `PageFetcher`, `PageReader`. **Left**: Cloud Storage and BigQuery behind the port; the dead letter's page failure out of the job store's transaction | makes the platform stateless; needs 1. Before step 5 so the ledger and the audit store are designed once, for stores without a shared transaction |
| 5 | Usage records, the caller's request id, audit events, the quota counter, fair use of the queue | needs 3 and 4 |
| 6 | Core made plain (**built**: [how plain is Core](#how-plain-is-core)): storage ports and the ambient flag to `Aml.Services` (change 236); the clock fallback removed, the version passed in, file names split by Core's own rule; the JSON options and the Case input files' JSON to `Aml.Contracts`, the readings port and its reading to `PublicTextReading` (change 251; `AML0008`, `AML0009`) | independent of 3 to 5; completes the guard of step 2 |
| 7 | The platform contract's wire types in a module of their own (**built**: `Aml.Contracts`, `readText`'s and `searchWeb`'s in change 251, the document operations' in change 257, the `getDocuments` stream's writer, `DocumentLines`, to the platform's host); then, if still wanted, Core split by context (kernel, public data, screening) so the platform's image holds no deciding code | needs 2 and 6 |
| 8 | Secrets in a secret store; images built and deployed by a pipeline; a first real deployment, with the stream run over a real connection | needs the user's word and a project |
| 9 | Managed queue instead of the polled job table | last: the table stays correct with several instances |

## Decisions asked for

1. **Latency targets**: an analysis (interactive and batch), a page answered from the store, a first fetch.
2. **Availability and recovery objectives** for each host.
3. **Retention**: Case revisions, kept pages, search runs, audit events, usage records.
4. The identity provider is the bank's Entra ID ([decisions](../decisions.md#application-persistence-and-batch), 2026-12-12). Still asked: whether workload identity federation to Google is acceptable from the bank's cluster, and **who may read which Case** (all officers, by branch, by assignment): the resource rule an Agent inherits.
5. **What cost is allocated to on the platform**: the caller alone (proposed), with anything finer done by the caller in its own systems.
6. **Who bears a fetch that others reuse**: the first requester, or shared among those who read it within a period.
7. **Whether a page is kept or transient is the caller's statement** ([open questions](open-questions.md#target-architecture)), now also for the Agent.
8. **Whether Core is split by context** (step 7), which costs a wider change of every project file for a guarantee the build's checks give most of.
