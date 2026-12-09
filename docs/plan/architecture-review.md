# Architecture review

A review of the system as built, against the frame the user set on 2026-12-09: a cloud-native base; C4 as the lens (context, container, component, code); modules cut by domain-driven design, with `Aml.Core` as plain as it can be; non-functional requirements deciding the architecture's shape; and, because an Agent will be a second caller, solid identity and authorization, observability, and records that cost can be allocated from.

What is stated as fact was read in the code (commit `9084106`, then the streamed page read of change 216). Everything under a heading or in a column marked **Proposed** is Claude's proposal and is not built; none of it is a ruling. It was reviewed by a second model family (handoff 219, 2026-12-09), whose corrections are in the text. Decisions that are the user's are collected in [decisions asked for](#decisions-asked-for). The rules in force stay in the feature documents and in [decisions](../decisions.md); this document links to them and does not restate them.

## Summary

| Lens | State | The gap that matters most |
|---|---|---|
| C4 1, context | sound | the Agent is a named actor with no identity |
| C4 2, containers | two deployables with one versioned contract; never deployed | the platform keeps its state in a local file, so it is one instance and loses its pages on a restart |
| C4 3, components | dependency rules enforced by tests | the platform has no internal components; the page store's port is shaped by SQLite's transactions |
| C4 4, code | one owner per rule, tests by decision table, mutation score 0.929 | three application services carry too much; one file holds wire types, client and server writer |
| DDD | the namespace order is a usable context map | one `Aml.Core` assembly serves both deployables, and the platform already imports two namespaces of the bank's Case context |
| Core as POCO | no package, no I/O, no clock but one fallback | serialization, storage ports and an ambient flag live in Core |
| Identity and authorization | none anywhere | everything below depends on it |
| Observability | traces, metrics, logs exported; four alert rules | no actor, no audit trail, no request correlation across the boundary |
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
  officer[Case officer] -->|reads the workbook, disposes| kyc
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
    api[Bank host, Aml.Api: Cases, lists, profiles, batches, pages, searches, workbooks]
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
    cs[CaseService] --- bs[BatchService] --- ls[ListService] --- ss[SearchService] --- ps[PageService]
  end
  subgraph Core[Aml.Core: domain]
    an[CaseAnalyzer] --> id[Identity] & sc[Screening] & asm[Assessment]
    ex[Explanation] --> an
  end
  subgraph Infra[Aml.Infra: adapters]
    st[Persistence] --- rd[Txt / Html / Excel readers] --- pc[Platform clients] --- md[Models] --- sr[Search provider]
  end
  ep --> Host --> Svc --> Core
  Host --> Infra --> Core
  ep --> Svc
  ep --> Infra
```

`Aml.Platform` sits where `Aml.Api` does, over the same `Aml.Hosting` ([dependency rules](../../AGENTS.md)).

- **Held.** `Aml.Core` references no package. Its 16 namespaces form one order, each using only those before it, held by `CoreDirectionTests` with three further forbidden pairs. Nine guard tests hold the rules that matter (the deciding code reads no score, no digest, no news text; text cleaning in one place; the personal data boundary).
- **Gap: project references are held by review only.** No test says that `Aml.Platform` never references `Aml.Api`, or which Core namespaces each host may use.
- **Gap: the application services are wide.** Constructor parameters: `CaseService` 12, `SearchService` 10, `PageService` 9, `BatchService` 8, `CasePagesService` 7. `PageService` receives URLs, applies the reuse rule, queues and runs fetch jobs, releases, and reads pages as they settle; four changes of 2026-12-09 all landed on it.

### Platform host

As built the platform is three endpoint files and a composition root over the same `PageService`, the stage and news models, and the search provider. The target picture names five components; their state:

| Component in the target picture | As built |
|---|---|
| Document fetch and parse | `Infra/Web` (guarded fetch, robots, main text), inside the fetch job |
| Extraction | `Core/PublicText`, `Core/Screening/Stage`, `Core/Pages` readings, inside the same job |
| Evidence quality check (does a quote match its source) | built as rules, not as a component: the second look keeps only a quote found in the text, and the bank's client refuses a reading whose quote is not in the text it sent (`NewsStages.QuoteFound`, `PlatformCall.StageUnfaithful`). No separate step checks a digest's events or marks omissions |
| Answer assembly | the endpoint writes the stored record |
| Output and storage routing (A / B kept, C not) | the `transient` flag on the page store |

**Gap: the page store's port carries SQLite's shape.** `IPageStore` offers operations that are one transaction each ("expire, keep and read"; "queue the job and mark the page" as a transactional outbox). BigQuery has no cheap transaction and a managed queue shares none with the data. Changing the store therefore means redesigning the port, not writing a second implementation. This was accepted on 2026-12-09 for the cost of a request (one transaction for 500 stored pages) and is the first thing the storage change has to undo.

## Domain-driven design: the context map

The two sides, the six Contexts, each one's responsibility and side, and the relations between them have their home in [contexts and boundaries](../domain/contexts-and-boundaries.md); this section maps them to the code and records what is found there.

**Between the deployables.** On the bank side `PlatformCall`'s checks of every answer are the anti-corruption layer towards the platform's public data; `GeminiWebSearch` is the one towards the search provider. The Agent will be a second customer of the same published language, the [platform contract](../feature/platform-contract.md).

**Inside `Aml.Core`.** The 16 namespaces group into the six Contexts (the storage ports, application layer, are in `Aml.Services`):

| Context | Namespaces |
|---|---|
| Shared kernel | `Shared` (used by all 15 others), `Normalization` |
| Parties and lists | `Subjects`, `Retrieval`, `NameStatistics` (read only by `Identity`, `Cases` and `Explanation`: the common-name guard of the identity decision and its explanation) |
| Public text reading | `Screening.Stage`, `PublicText`, the page reading and judgment half of `Pages`; `Identity` also uses `PublicText` on the bank for the values attached news states next to a Profile person's name |
| Search | the search half of `Pages` (queries, filter, found-page gate, run) |
| Identity adjudication | `Identity` |
| Case | `Screening`, `Assessment`, `Scoring`, `Codes`, `Cases`, `Explanation`, `CaseState` |

Findings:

1. **One assembly serves both deployables, and the cut is already crossed.** The platform's image contains the identity and Case code it must never run. Worse than convention alone: every platform file imports `Aml.Core.Cases` (for the JSON options, `CaseJson`), and two import `Aml.Core.Screening` (for `readText`'s request and reading types). Both namespaces belong to the bank's Case context. So the JSON options and the readings port's types are in the wrong context: they are part of the published language, and have to move before "the platform uses nothing of the Case context" can be a test.
2. **`Pages` is two contexts**: reading a page (the platform's work) and the grounding search's rules (the bank's), in one namespace.
3. **`Cases` holds formats beside the analysis**: the JSON options and schema version, snapshot file names, lineage that reads the assembly's version.
4. **`Screening` holds the platform's transport exceptions** and the readings port, placed there on purpose so the port sits with its caller; they describe HTTP outcomes in a domain namespace.
5. **`Identity` (21 files, 3,034 lines) is not laid out by concern**; the plan already says so.
6. **Domain types are also the API's types.** 434 `Description` attributes and 39 `Sensitivity` marks on Core records are read by the bank host to build its schemas. The contract cannot move without moving the domain; a deliberate shortcut while the contract may still change.

## How plain is Core

`Aml.Core` has no package and no framework reference, no logger, no HTTP, no file access, no random source, no generated identifier. What is not plain domain code, with a verdict that is **Proposed**, not ruled:

| Kind | Count | Proposed |
|---|---|---|
| Storage ports with `Task` signatures (Case, job, list, page, search stores) | 5 ports, 34 methods | **Moved** (change 236) to the application layer, `Aml.Services/Ports`: no Core code called them; Infra references Services to implement them |
| Ambient flag `WriteDurability` (`AsyncLocal`) | 1 | **Moved** with the ports (change 236); it is infrastructure |
| Serialization: `CaseJson` (options, an enum converter, a resolver that requires enums, the schema version), the match weight's own converter, `JsonIgnore` / `JsonConstructor` marks | 2 option objects, 2 converters, 1 resolver modifier, 6 marks, 4 files that serialize | **Move the options and converters out**, to where both hosts' contract types live (finding 1); keep the stored shapes' records. The snapshot writers in `Cases` need a formatter passed in |
| Clock | 0 | **Done**: the analysis date is a required argument of `SourceConditions.Determine`, `DetermineWithNews` and `DetermineFromReading`; a Case's is the bank's local date from the host's `TimeProvider` (`CaseService`), and each tool passes its own |
| Reflection on the assembly's version | 0 | **Done**: the host reads its entry assembly's informational version once (`HostSetup.AppVersion`, `Aml.Hosting`) and gives it to `CaseService`, which passes it to `AnalysisLineage.Of`; the stored lineage is unchanged |
| File-name handling by the operating system's rules | 0 | **Done**: a Case input file name's last segment is `ProfileFileNames.LastSegment`, after the last `/` or `\` on every operating system, used by the list search, requested pages, page snapshots and per-Profile file readers |
| Source ports with `Task` signatures (page judge, web search, received pages, stage readings) | 4 | **Keep**: they are the domain's questions to the outside; one domain routine (the page judgment) is written around its port |
| Model ports, synchronous (stage reader, second look, embedding, news model) | 4 | **Keep**; the second look's routine around them is asynchronous through delegates, in 1 file |
| Exceptions about transport (`Platform…Exception`, `WebSearch…Exception`) | 5 | **Keep with their ports**, named for what the port could not do, not for HTTP statuses |
| Embedded reference tables (romanization, variants, name statistics, the match weight's parameters) | 6 files | **Keep**: reference data of the domain; one table (`hans-hant`) is loaded by two owners and should have one |
| `Description` and `Sensitivity` attributes | 434 and 39 | **Keep for now** (finding 6 above) |
| Generated regular expressions, static read-only tables | 117 and 41 | plain .NET, no change |

After the *move*, *remove*, *pass in* and *replace* rows, Core holds domain data, domain rules and the domain's own ports, and nothing else.

## C4 level 4: code

- **Held.** One owner per rule (result labels, the candidate limit, the reuse rule, the settle rule were each brought to one place on 2026-12-09). Decision tables are one theory with a row a cell, expected values from the documents. Time and outbound calls are injected. Missing values stay missing. Every emitted code is in the catalog.
- **Measured.** Mutation testing of Core (Stryker, at commit `bab4eea`, 18 of 19 folders): 8,479 testable mutants, score 0.929. Strongest where conclusions are combined (`Assessment` 1.000, source conditions 1.000, identity 0.958 to 0.995); weakest in `Retrieval` (0.747) and the stage rules (0.859). Tests for the survivors that could mean a wrong conclusion are being written (change 218).
- **Gaps.**
  1. `Infra/Platform/*.cs` mixes wire types, the bank's client and the platform's writers of an answer. The wire types are the published language and deserve a home of their own that both hosts use.
  2. `IdentityDecisionPolicy.cs` is the largest file (618 lines of long lines); split it once the survivor tests protect it.
  3. `Aml.Services` uses exceptions as control flow between a job and its worker in four places (input superseded, stage answer missing, fetch to retry, search pages pending); typed results would say the same without a throw.

## Tactical model

Core is 50 static classes over 126 records that carry data and check nothing when built; one value (`PartialDate`) validates itself. A rule about a value therefore lives wherever it was first needed, and the nesting follows from it. Surveyed 2026-12-09 (128 files; counts by search, so close, not exact):

| Finding | Measured | What it costs |
|---|---|---|
| A document's rules are spread over nine static owners (`DocumentNumbers`, `DocumentKeys`, `RegistrationNumbers`, `TaiwanIdentity`, the gate's national-ID part, `EvidenceBuilder`, `IdentityDecisionPolicy`, `ProfileMerge`, `ProfileIndex`) | 12 rules stated more than once: the Taiwan national ID's shape in three places, "IMO has no country" in five, the raw comparable-key comparison four times past `DocumentKeys`, two functions named `IsEntityType` with different meanings | the number that cancels a national-ID conflict is looked for by the loose key, on purpose, and a Profile number written with a label in front, beside another number or a note, is then not found: toward NO_MATCH (measured in T2: the comparable key does not read such a form either); the merge filters document types and the index's document route does not |
| The pair (subject, Profile) has no type | 68 methods take both, in 16 files; with them travel the evidence groups (32 signatures), the news (38), the analysis date (39); the same preparation (real dates kept, texts read, national IDs compared) is written three times | a parameter list of six to nine values on the deciding path, and three places that must stay equal |
| Identifiers are bare strings | Profile key and Profile id in about 22 files and 40 signatures, one of them holding either by turns; the `WEB:` prefix written twice; page id in 16 signatures, its format check never called in Core | a key and an id are interchangeable to the compiler |
| A code with its field is a composed string | `CODE:field` built in six places and split or prefix-tested in eight | the same test written twice (`DirectNameBirthMatch`, `Disposition`) |
| Nesting | six methods at depth 4, all outside the identity decision but one (`NotesEvents.Read`); the deciding path's worst is `IdentityDecisionPolicy.Contrast` (96 lines, depth 3); both remodelled in T6 | held from growing by `NestingDepthTests` (change 234) |

The model that removes them, in the order of work. Each step is one change with no change of any decision, on code that concludes MATCH or NO_MATCH: mutation-protected first, reviewed by a second model family, the decided rate and every snapshot unchanged. Names are the domain's words; no type carries a pattern's name.

| # | Type | Owns | Replaces |
|---|---|---|---|
| T1 | `Document` (existing) and a `DocumentType` value | what a type is (issued to one natural person, an entity's, IMO, national ID), the compared country, the comparable number and key, "same kind as" | `DocumentKeys`; the type tests in `DocumentNumbers`; the four raw comparisons and two thin wrappers in `IdentityDecisionPolicy`; the index and the merge then ask the same question. **Built** (change 237; read by a second model family for any input that changes a decision, evidence group, code, merge link or index route: none found): `Normalization/DocumentType` (`Of`, `IsEntity`, `IsImo`, `IsRegistration`, `IsNationalId`, `IsPersonUnique`, the type constants) and `Document`'s internal `DocumentType`, `KeyCountry`, `ComparableNumber`, `DocumentKey`, `SameKind`, `IsComparableWith` are the one statement; no decision changed. `DocumentNumbers` keeps the written number. Still open: the merge filters document types and the index's document route does not; the national ID's own rules wait for T2 |
| T2 | `TaiwanNationalId` | read from a number only when format and check digit hold; its gender digit; positions differing from another | the shape stated three times; `ContradictsGender`, `FarApart`, `NationalIdKey` in the gate; the labelled-number question above, settled by a test first. **Built** (change 238; read twice by a second model family: the first reading found the gender test widened to any unequal value, restored to the two explicit contradictions and pinned; the second found nothing): `Normalization/TaiwanNationalId` (`Read`, none without format and check digit; `CheckDigit`; `Gender`; `DifferingPositions`; `IsMateriallyDifferent`) holds the letter table, the gender digits and the three-position difference (`MaterialDifference`, moved from `TaiwanIdentity`); `DocumentNumbers.ComparableKey` still decides whether a written number is comparable and asks the value for the check digit; the gate compares values; the news reader's shape regexes (masked forms, no check digit) take the letters and gender digits from it. No decision changed. **Open for the user** (`NationalIdElsewhereTests`): the customer's number written on the Profile (other identifier or passport) as `ID: …`, `ID …`, `身分證 …`, beside a second number, with a trailing note in brackets, or with a bracketed check character is not found, so the national-ID conflict stands and the pair concludes NO_MATCH (without an agreeing date of birth); plain, hyphenated, lower-case and full-width forms are found. In every row the loose key finds the number exactly where the comparable key reads it as the customer's, so neither key would cancel those forms; the same labelled forms in a second national-ID document make that document unreadable and the conflict does not fire (REVIEW). Whether a labelled number should cancel is a ruling, not a refactoring |
| T3 | `CandidatePair` | subject, Profile with its real dates kept, the texts read, the national IDs compared, the analysis date: built once | the preparation written three times; the leading parameters of the 68 methods, file by file (`EvidenceBuilder`, the gate, the policy). **Built, first part** (change 240; read by a second model family, with its own differential run over dropped dates, a null analysis date, duplicate news and oversized notes: no output differs): `Identity/CandidatePair`, made only by `CandidatePair.Of` from each item's stated reading, holds the order of the preparation (dates kept, a suspect death chronology noted, notes and stated birth dates read, national IDs compared) and the birth dates as supplied; `IdentityDecisionPolicy.Decide` and `EvidenceBuilder.Build` make it, and the policy's private steps take it (its longest list nine parameters to seven, the public ones unchanged). The contrast keeps its own two steps (dates kept, national IDs compared): it reads no text, and the pair would read every item and the notes again. No output changed (every pair of the three invented sets: identity result, evidence and contrast byte-identical). **Built, second part** (change 241): a gate or direct-match method takes the pair where every caller has one: `HardConflictGate.NotesGaps(pair)` (three parameters to one), `NotesBirthFacts(pair, evidence)` (four to two), `DirectNameBirthMatch.Read(pair, evidence, recorded, names)` (six to four) and its `FullBirthOnBothSides(pair)`. Where a caller has no pair, the one implementation keeps the parts: `HardConflictGate.Check` (seven parameters; the overload tests call reads its own texts and IDs and keeps no real dates, and a pair made there would change that), `DirectDocumentBirthMatch.Holds` and `DirectNameBirthMatch.BirthAgrees` (the contrast calls them), `DeathBeforeAccountOpening`, `CompareNationalIds`, `ReadNotes` (the pair's own preparation), the age hints (the evidence builder). The contrast keeps its own preparation: a pair is its texts and findings as read, so a second maker without them would either read every item and the notes again or hold texts that say nothing was found where the notes would be read, which a rule taking the pair (`NotesGaps`, `NotesBirthFacts`) would take for a reading. No output changed (the three invented sets, each subject against its own and the next Case's Profiles, and 36 invented pairs reaching every gate rule, its downgrade, the three record concerns and each direct match, at the sets' analysis date and none: decision, evidence, contrast and gate byte-identical). Methods in Core with a subject and a Profile parameter on their signature line: 66 before, 63 after. Still open: `EvidenceBuilder`'s internals and the stated-value checks (`NewsStatedCheck`, `StatedAgeCheck`) take the pair |
| T4 | none: `ProfileKeys` stays | it is already the one owner of a key's rules (namespace, id, page firm); a value type would add JSON converters to every contract for no rule gained | the second `WEB:` literal (`PageReadings.PersonKey`) takes `ProfileKeys.WebPrefix`; the one field that holds a key or an id by turns (`NewsStageRequest.Key`) is named for what it is |
| T5 | a finding as code and field | composing and reading `CODE:field` | the six compositions and eight splits |
| T6 | none: nesting | `Contrast` and `NotesEvents.Read` on the types above; then the news digest's readers | the ratchet's table shrinks to the methods a model cannot shorten. **Built, the identity path** (change 242): no method in `Identity` nests deeper than 2, and its four rows left the table. The contrast asks a `DecidedPair` (what Decide gave, the pair as supplied and with its real dates kept, its national IDs compared) what each `AssumedEvidence` (the evidence assumed, agree or conflict, its label) would change: a conflicting full birth date, an agreeing one (Decide re-run), a conflicting document, an agreeing document, else stage 3 and the weight, one method each; the notes reading's events come from `NotesEvents.Event.In` (a sentence's dates in a date context), its birth statements that open a line and wrap from `LineOpenings`, a sentence's place from one `Place`; the stated ages' unreadable ones are one finding each in one statement; the match weight's code converter refuses a non-string first. No output changed (the three invented sets, each subject against its own and the next Case's Profiles, and 55 invented pairs under five weight sets, at the sets' analysis date and none; 113 notes texts, 50 of them invented: decision, evidence, contrast, notes reading, stated-age findings and the parameter set's reading byte-identical). Still open: the news digest's readers  Changes 241 and 242 were read twice by a second model family: the first reading found that a negative count of unreadable ages, which the old loop ignored, now threw; restored and pinned; the second found nothing. Mutation scores after (Stryker, tests added afterwards not re-run): `StatedAgeCheck` 0.919 (0.970 before), `NotesEvents` 0.962 (0.963), `IdentityDecisionPolicy` 0.971 (0.976); `FellegiSunter` did not finish in 40 minutes before or after. **Built, outside Core** (change 244): no method in `Aml.Infra`, `Aml.Services` or `Aml.Hosting` nests at depth 4 and two at depth 3 (54 methods deeper than 2 in 24 files before). Each rule went to what it is about: a table row as it fills (`HtmlExport` `GridRow`: column spans, row spans carried down, the cell limits), a heading, a description list, a label's control; the text written a line at a time (`MainText` `TextLines`, with a table row's range in it), an element's counts, a paragraph's score, a ruling's defendant table; what one publication label states (`PublishedDates` `LabelDate`), a first line's dates, a heading's holders; a pending write run as its own savepoint (`SqliteDatabase`); a module's statements (`SqlCatalog`); the `getDocuments` answer as it is written (`DocumentLines`: the wait with heartbeats, the ids unanswered) and as it is read (one request, then its lines), one release; a fetch's hop and a robots.txt hop, a site's entry, the robots.txt groups as read; a grounding support's citations, a redirect hop, the results with links resolved once (`GeminiWebSearch`); a list item, map entry or property lacking a value, a digest and an entity checked against the text (`PlatformCall`, `PlatformReadings`); a key line, a name row and a name table of a Profile file, a related-party block; the page judge's party; one job-worker round, the news models' warm-up, the second look's answers of a plan, the pages of a list of ids read a store read at a time. In the model readers only moves with the same operations in the same order: a window's encoder states, the rows' average, the Viterbi step's best predecessor, a mention's features and role biases, the document-role head, the anchors, the tokens a range covers, a batch's input and unit embeddings, the stage evidence kept within its budget, each tested on invented tensors (`ModelArithmeticTests`). Kept, each with its reason in the table: `HtmlExport.CheckDepth` (a tree walk keeping elements: the filter could only move into an enumeration that allocates per node) and `BertWordPiece.Words` (an iterator over characters that yields from inside its loop). No output changed: `MainText.FromHtml`, `HtmlExport.ToExportText` in every kind and `PublishedDates.Labelled` gave byte-identical results on 878 pages (every HTML literal of the tests, the synthetic set's pages, 600 generated ones); persistence and the document stream pass their tests unchanged. |

Not typed, on purpose: Case id (Core has no rule about it), country code (`Countries` already owns its reading), URL (`PageUrl` reads and checks; a type adds a wrapper, not a rule), page id until a rule needs it.

## Identity and authorization

**As built: none.** No authentication or authorization call exists in `src`. The bank's client sends the platform one header, `Accept`. The platform's Cloud Run definition admits only the bank's identity, which the client does not present, so the two cannot talk as defined. No stored row names who created a Case, started a search, imported a list or downloaded a workbook. The bank host's request limit is per instance because, as its comment says, a per-user limit needs authentication.

**Proposed.**

1. **Three kinds of principal**, each a validated token, never a header the caller writes: a *person* at the bank host (the bank's OIDC provider, as [planned](../feature/pipeline-api-and-batch.md)); a *service* (the bank host calling the platform; a batch client calling the bank host); an *Agent acting for a person*, a token that carries both the Agent (actor) and the person it acts for (subject), obtained by token exchange.
2. **The platform sees a service or an Agent, never a person.** The person an Agent acts for is known to the bank host only; no token, tag or record that reaches the platform names a bank employee, as none names a customer. The list of what may leave the bank ([personal data boundary](../domain/contexts-and-boundaries.md#personal-data-boundary)) gains nothing from this proposal.
3. **Authorization by operation and by resource.** A scope per operation family on each host (bank: read Cases, write Cases, import lists, submit pages, run searches, download workbooks; platform: read text, read URLs, search). On top of it, a rule of *which* resources: on the bank host which Cases a person or an Agent may read (the bank's own entitlement, a decision asked for below), and an Agent never more than the person it acts for; on the platform a transient page belongs to the caller that submitted it, so only that caller reads or releases it (a kept page is public data and shared). A policy per endpoint; no check inside domain code.
4. **Bank to platform.** A Google-signed identity token for the platform's audience, from workload identity federation on the bank's cluster, checked by Cloud Run before the request reaches the code and again by the platform to learn *which* caller it is.
5. **The caller as a value the application layer receives.** A small record made by the host from the validated token and passed to the application services; Core never sees it.
6. **Quota per caller on the platform**, counted in the units queued (URLs, queries), not in requests, held in a counter that is updated atomically with the acceptance of the work and is separate from the usage ledger; refused with a problem code of its own. A ledger read at request time would be slow and would let a burst through before its rows are visible.
7. **Fair use of the fetch queue.** Work is taken by caller in turn, interactive before bulk, so one caller's 500 URLs do not hold another's ten.
8. **Who did what.** Each stored write names its caller; reads of Cases and workbook downloads leave an audit event, on the bank host.

## Observability

**As built.** One activity source and one meter. Three spans in code (analysis, search, workbook) besides the request spans. Nine instruments, among them analyses by result, job attempts by outcome, stage reader calls by reader and outcome, analysis duration. Logs are structured and carry ids, never a name or URL. Trace context does not leave the bank host, by a propagator that writes nothing and a test. Four alert rules whose thresholds are placeholders and whose expressions no tool has checked.

**Gaps.**

1. **No actor on anything**: no span, metric or log says who asked.
2. **No correlation across the boundary.** Trace context rightly stays in the bank, so a platform request and the bank call that caused it cannot be joined at all.
3. **No audit trail distinct from telemetry.** Telemetry is sampled and lossy by design; who read which Case must be neither.
4. **Unmeasured work.** No instrument for the news models, the second look, bytes fetched, a search provider call, or the model's token counts. No sampler is set. No resource attribute but the service name.
5. **Alerts are unverified** and none watches a caller's quota or cost.

**Proposed.**

1. **A request id the caller makes.** The bank's client sends each platform request with an id that is random and derived from nothing (not a trace id, not from the Case), and logs it beside its own trace and Case id before sending. The platform records it with what it did. The join happens inside the bank only; and because the caller holds the id before the call, a request that times out after the platform did the work can still be joined. This adds one header to what crosses, so it needs an entry in the personal data boundary's list and a test that the id is random.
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
- **On the bank host** the same record covers the work done in the bank (model compute in the one-application mode, analyses, workbooks), and there it may name the Case.
- **The record type is plain data; writing it is a port** of the application layer, designed for a store without transactions: an append that is safe to repeat under the same id.
- **Kept work nobody collects.** The platform finishes every queued fetch whether or not the caller returns (user, 2026-12-09); the usage record is what shows that cost and whom it belongs to.

## Order of work

Each step is usable alone; later steps depend on earlier ones.

| # | Step | Why here |
|---|---|---|
| 1 | A Case carrying its news URLs (change 217), on the streamed page read (216, merged). **Built**: `pageUrls` and the `PIN_CASE_PAGES` job ([received URL](../feature/external-sources.md#received-url-source-2)) | the shape of the page operations must be settled before the store changes under them |
| 2 | Guard tests for project and context references (**built**, change 234: `ProjectDirectionTests`, with a ratchet on what Core uses of files, network, clocks and randomness, and `NestingDepthTests`, a ratchet on control statements nested deeper than 2: 77 methods at depth 3 and 19 at depth 4 in 50 files on 2026-12-09; 74 and 18 in 46 files after change 242; outside Core: 42 and 12 in 24 files after change 242, 2 and 0 in 2 files after change 244; none to be added), in the scope that passes today: `Aml.Api` and `Aml.Platform` never reference each other; `Aml.Platform` uses nothing of `Identity`, `Assessment`, `Scoring`, `Explanation`, `CaseState` | hours of work; `Cases` and `Screening` join the list after step 6 moves what the platform takes from them |
| 3 | Caller identity: the record, the token checks on both hosts, the bank's token to the platform, scopes by operation, ownership of a transient page | everything Agentic and every cost figure needs it |
| 4 | The page store's port without transactions; `PageService` split into receiving, fetching and reading; then Cloud Storage and BigQuery behind the port | makes the platform stateless; needs 1. Before step 5 so the ledger and the audit store are designed once, for stores without a shared transaction |
| 5 | Usage records, the caller's request id, audit events, the quota counter, fair use of the queue | needs 3 and 4 |
| 6 | Core made plain: storage ports and the ambient flag to `Aml.Services` (**built**, change 236; `ProjectDirectionTests`); the JSON options and the readings types to where the contract's types live; the clock fallback removed; the version passed in. **Built**: the clock fallback removed, the version passed in, file names split by Core's own rule ([how plain is Core](#how-plain-is-core)) | independent of 3 to 5; completes the guard of step 2 |
| 7 | The platform contract's wire types in a module of their own; then, if still wanted, Core split by context (kernel, public data, screening) so the platform's image holds no deciding code | needs 2 and 6 |
| 8 | Secrets in a secret store; images built and deployed by a pipeline; a first real deployment, with the stream run over a real connection | needs the user's word and a project |
| 9 | Managed queue instead of the polled job table | last: the table stays correct with several instances |

## Decisions asked for

1. **Latency targets**: an analysis (interactive and batch), a page answered from the store, a first fetch.
2. **Availability and recovery objectives** for each host.
3. **Retention**: Case revisions, kept pages, search runs, audit events, usage records.
4. **The bank's identity provider**, whether workload identity federation to Google is acceptable from the bank's cluster, and **who may read which Case** (all officers, by branch, by assignment): the resource rule an Agent inherits.
5. **What cost is allocated to on the platform**: the caller alone (proposed), with anything finer done by the caller in its own systems.
6. **Who bears a fetch that others reuse**: the first requester, or shared among those who read it within a period.
7. **Whether a page is kept or transient is the caller's statement** ([open questions](open-questions.md#target-architecture)), now also for the Agent.
8. **Whether Core is split by context** (step 7), which costs a wider change of every project file for a guarantee the guard tests give most of.
