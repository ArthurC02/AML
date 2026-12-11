# 261: product code and tests cut by the domain's Contexts

## Goal

Every rule, record and file has one Context of `docs/domain/contexts-and-boundaries.md`, visibly: `Aml.Core` has six
top-level namespaces, the other projects' folders name the Context each file serves, and the test modules are the
Contexts. No file serves two (user, 2026-12-10: no ambiguous area, not negotiable).

## Owner and status

Owner: aml-claude (its `writer` subagents, one step a change). Status: taken. Steps done are struck from "Steps".

## Target

Abbreviations: SK `SharedKernel`, PL `PartiesAndLists`, PTR `PublicTextReading`, SE `Search`,
IA `IdentityAdjudication`, CA `Cases`. Core's order, each using only those before it: SK, PL, PTR, SE, IA, CA.

### Core, files that move whole (`src/Aml.Core/`)

| Today | Target |
|---|---|
| `Shared/*` | `SharedKernel/` |
| `Normalization/*` (code), `Data/hans-hant.txt`, `hanzi-pinyin.txt`, `romanization.txt` | `SharedKernel/Normalization/`, its `Data/` |
| `Screening/PlatformExceptions.cs` | `SharedKernel/PlatformExceptions.cs` |
| `Normalization/Data/tw-name-statistics.txt` | `PartiesAndLists/NameStatistics/Data/` |
| `Normalization/Data/possibly-same-characters.txt`, `Identity/Data/*` | `IdentityAdjudication/Data/` |
| `Retrieval/*` | `PartiesAndLists/Retrieval/` |
| `NameStatistics/*` (statistics and the estimate) | `PartiesAndLists/NameStatistics/` |
| `PublicText/*` | `PublicTextReading/` |
| `Screening/Stage/*` | `PublicTextReading/Stages/` (not `LegalStage`: an enum has that name) |
| `Pages/IReceivedPages.cs`, `PageJudgment.cs`, `PageReceipt.cs`, `PageReading.cs`, `PageUrl.cs` | `PublicTextReading/Pages/` |
| `Pages/SearchRules.cs`, `WebSearch.cs` | `Search/` |
| `Identity/*` (`NotesEvents*` included) | `IdentityAdjudication/` |
| `Screening/ListCategories.cs`, `PepScope.cs`, `PredicateOffences.cs`, `SourceConditionTypes.cs`, `SourceConditions.cs` | `Cases/Conditions/` (not `SourceConditions`: a class has that name) |
| `Assessment/*`, `Scoring/*`, `Codes/*`, `Explanation/*` | `Cases/Assessment/`, `Cases/Scoring/`, `Cases/Codes/`, `Cases/Explanation/` |
| `CaseState/*` | `Cases/State/` |
| `Cases/*` | `Cases/` |

### Core, members that leave their file

| File | Members | To |
|---|---|---|
| `Subjects/Subjects.cs` (rest to `PartiesAndLists/Subjects.cs`) | `ImportedDecision` (unless a PL record holds a field of it: then it stays, say so) | `Cases/ImportedDecision.cs` |
| `Cases/ListSearch.cs` | `RetrievedProfile`, `ListSearchSnapshot`, `ListSearch.Of`, `ListSearch.Candidates` (takes the search documents as a parameter; the caller computes `IdentityDecisionPolicy.SearchDocuments`) | `PartiesAndLists/Retrieval/ListSearch.cs`; `FileName`, `IsFile` stay as `Cases/ListSearchFile.cs` |
| `Pages/PageReading.cs` | `PageOutcome` | `Search/PageOutcome.cs` |
| `Pages/PageUrl.cs` | `PageUrls`, `BrokenPageUrl` (a Case's `pageUrls`) | `Cases/PageUrls.cs` |
| `PublicText/StatedAges.cs`, `NewsDigest.People.cs` | `IsCompleteNativeName`, `NamesNobody`, `AnonymisedSurname`, `Surname` (name-form predicates PL and IA use) | `SharedKernel/Normalization/NativeNameForms.cs` |
| `Normalization/TaiwanNationalId.cs` | `MaterialDifference`, `IsMateriallyDifferent` (an identity rule's value) | `IdentityAdjudication/HardConflictGate.NationalIds.cs` |
| `Identity/TaiwanIdentity.cs` | `IsValidBusinessNumber`, `BusinessNumberWeights` | `SharedKernel/Normalization/DocumentNumbers.cs` |
| `Identity/RegistrationNumbers.cs` | whole file (document-number checks) | `SharedKernel/Normalization/RegistrationNumbers.cs` |
| `NameStatistics/*` | the judgement numbers and what concludes from them (`NameFrequencySettings`' dependence factor and namesake limit, `NameFrequencyPolicy`) | `IdentityAdjudication/`; the statistics, how a name splits and `Estimate` stay PL |
| `Pages/PageReading.cs` | the literal `WEB:` key prefix | one definition in SK (`Shared/WebKeys.cs` today), read by PL and PTR |
| `PageRecord.JobId`, `BatchId` | job plumbing in a PTR record | built in change 267: removed from `PageRecord`; the store's `PageUnderJob` (`Services/Ports/IPageStore.cs`) holds them, and the bank API's `GET /api/pages/{pageId}` adds them on a host that keeps its own pages (`Api/Endpoints/PagesEndpoints.cs` `ReceivedPage`) |

### Dependencies to break

| From → to | Site | Fix |
|---|---|---|
| PL → PTR | `NameStatistics/NameFrequencyProfile.cs` uses `StatedAges.IsCompleteNativeName` | the name-form members to SK |
| PL → IA | `ListSearch.Candidates` calls `IdentityDecisionPolicy.SearchDocuments` | pass the documents in |
| PTR adapter → CA | `Infra/Platform/PlatformCall.cs` reads `CodeCatalog.All` | the known-code check passed in from the composition root |
| adapters → `Screening` | `PlatformExceptions` | the file to SK |

### Other projects

A folder per Context inside each project, cross-cutting folders named for what they are.

| Project | Cut |
|---|---|
| `Aml.Services` | `Cases/` (`CaseService`, `CasePagesService`, `CasePageReanalysis`, `PagePinning`, `ListService.CaseCandidatesAsync` moved here, `BatchItemRequest`, `RunAnalysisAsync`, `CaseFilesReader`); `PartiesAndLists/` (`ListService`, `ProfileFiles`, `ProfileExportText`, `UnreadableInput`); `PublicTextReading/` (`PageFetcher`, `PageReader`, `PageReceiver`, `BudgetedStageReader`, `StageReadAhead`, `InProcessNewsStageReadings`, `NewsModelMemo`, the three observers); `Search/` (`SearchService`); `Jobs/` (`BatchService` dispatcher, `BatchOptions`, job error codes); `Host/` (`AmlTelemetry`, `PageToken`); `Ports/` stays one folder (Infra may name only it), each port one Context |
| `Aml.Infra` | Context folders with the technology below: `Cases/Excel`, `Cases/Txt` (`TxtCaseReader`, `CaseExport`, `CaseInputException`), `Cases/Persistence/CaseStore`; `PartiesAndLists/Txt` (`ProfileExportReader`: the Profile and news parts split out of `TxtCaseReader`), `PartiesAndLists/Persistence/ListStore`; `PublicTextReading/Models`, `/Web`, `/Platform` (`PlatformDocuments`, `PlatformReadings`, `ReadingFaithfulness` split out of `PlatformCall`), `/Persistence/PageStore`; `Search/` (`GeminiWebSearch`, `PlatformWebSearch`, `SearchStore`); `SharedKernel/Html`; cross-cutting `Persistence/` (`SqlCatalog`, `SqliteDatabase`, `SqliteValues`, `Sql/`, `Scripts/`: scripts are never renamed), `Jobs/`, `Platform/PlatformCall.cs` (transport only) |
| `Sql.sqlite.xml` | one file (the loader reads one a provider), its modules re-cut: `System`, `Job`, `Case`, `List`, `Page`, `Search`; `Extraction` and the search statements under `Case` go to their owners |
| `Aml.Contracts` | `CaseFiles.cs` split: `ListSearchJson` PL; `PageSnapshotJson`, `RequestedPagesJson` CA; `Documents`, `ReadText` PTR; `SearchWeb` SE; `CaseJson` cross-cutting |
| `Aml.Api` | `Cases/`, `PartiesAndLists/`, `PublicTextReading/`, `Search/`, `IdentityAdjudication/` (`MatchWeightConfiguration`, the name-frequency judgement numbers), `Host/` (`Program`, `Tags`, `Examples`, problem basics); `Problems.cs` split by owner |
| `Aml.Hosting` | `PublicTextReading/`, `Search/`, `Host/`; `PageReadingConfiguration` split (database, job worker, news model, page reading) |
| `Aml.Platform` | `PublicTextReading/`, `Search/`, `Program.cs` |

### Tests

`tests/Aml.Tests/<Layer>/<Module>/`, Module one of the six Contexts or `Architecture` (guards that read source),
`Sets` (the generated sets), `Hosts` (whole-host wiring, the platform split, the OpenAPI contract, request limit),
`Jobs` (job runner and store). An adapter's test goes to the Context of the adapter. A class asserting on two
Contexts is split by assertion. Support helpers that serve one Context move into it; the rest stay in `Support/`.
`harness/test-modules.txt` follows; with folders cut by Context it needs almost no file-level lines.

### Test kinds (user, 2026-12-10)

A test's kind says what it touches, never "everything else":

| Kind | Holds | Cost |
|---|---|---|
| `Unit` | one business rule or type, in memory: no file system (golden-case folders and temp files included), database, network, host, real time or model | milliseconds; a check fails any unit test over 0.2 s |
| `Integration` | several parts together, a real resource, the whole analyzer over a Case, golden cases, generated sets | seconds allowed |
| `E2E` | through a host's API | seconds |
| `Architecture` | technical behaviour: delay, retry, timeout (the user's words); also back-off, budgets, caps and request limits (user, 2026-12-10) | no real waiting: a controllable clock or an injected limit |
| `Performance` | wall-clock and growth bounds, benchmarks | run before a commit and in CI, and alone on a hot-path change |

Every test carries three tags (user, 2026-12-10: the kind alone is too coarse): its kind; its module (the Context,
or the named non-domain group); and its object, the aggregate or the component inside the module it exercises
(for example Identity adjudication: hard conflict gate, direct document match, match weight, notes reading). A
test of two objects names both. A check fails a test without the three, and an object name no product type or
folder answers to. `harness/test.ps1` selects by any of them; a changed file maps to its object.

A check of the source's structure is a linter (analyzer `AML0001`…, change 264), not a test. Each test also carries
traits: its Context, and what it needs (database, host, model). A slow test is first examined for an avoidable cause.
Measured 2026-12-10 (88 unit-layer tests over 0.2 s, 106 s): first-use cost 22 s, deliberate cost 23 s, heavy input in
one rule 26 s (limits not injectable: parse budget 5 s, 5,000-deep pages, 5 MiB texts, 1,000 robots rules each a
regex, 1,024 hosts), real resource 13 s, whole set 11 s, real waiting 8 s, repeated setup 4 s; 18 more unit classes
read golden-case folders or write temp files.

## Steps

Each a change of its own, verified and merged before the next; steps 1 to 3 run alone (they rewrite usings everywhere).

1. Member splits in today's folders (the tables above), the four dependency fixes, the SQL modules.
2. ~~Core renamed Context by Context, bottom up, each with the build's rule data (`core-namespace-order.txt`, AML0003;
   the allowed uses `core-ambient-uses.txt`, AML0009; the forbidden-namespace rows of Platform and Contracts `deciding-names.txt`, AML0008), `Aml.Core.csproj` globs,
   `harness/test-modules.txt`, `tools/` usings (asked of aml-codex by handoff where a tool's own code needs more
   than a using), stryker paths, docs (`docs/plan/poc-delivery-plan.md#namespace-order`, AGENTS.md).~~ Built in change 269.
   Two places differ from the table: the source conditions are `Cases/Conditions/` (`Aml.Core.Cases.Conditions`),
   since a namespace `Aml.Core.Cases.SourceConditions` would hide the class `SourceConditions` from every file under
   `Aml.Core.Cases`; the stored format's version is `SharedKernel/StoredFormat.Version` (was
   `AnalysisLineage.CurrentSchemaVersion`), read by the Case and by the cross-cutting database without naming the Case.
3. ~~The other projects' folders and namespaces, a project a worktree.~~ Built in changes 276 (Services), 277 (Infra)
   and 279 (Contracts, Api, Hosting, Platform), one after another. Every project under `src/` keeps folder =
   namespace (AML0002) and one namespace order (AML0003, a rule file a project); no file needed splitting but
   `HtmlExport.Kind`, whose dialects went to the readers that own them. What it left, settled since: a job and
   its owner in the stores and the `SEARCH_WEB` retry gap (change 282: the queue names no Context, a store whose rows
   wait behind its jobs is its `IJobOwner`); the name `CaseJson` (change 284, `AmlJson`). Kept as they are, by rule
   and not by omission: `SearchRun` names its `JobId` and `BatchId` (a Context may use the queue, the direction 282
   allows) and its `CaseId`, `Revision` and each result's `Use` (the domain gives Search "whether a found page may
   enter the Case" and "Search supplies the Case with the found pages it lets in",
   [contexts](../docs/domain/contexts-and-boundaries.md)); `tools/Aml.MatchEval` compiles the two
   `Api/IdentityAdjudication` configuration readers by path (a tool reading the product's own reader so that it
   measures what the product configures; a moved file fails the tool's build in CI).
4. Tests to the new modules, the two-Context classes split, guards and runner updated.

## Rules

- No behaviour changes: every step's suite total equals the one before it, plus tests a split adds.
- A file found to serve two Contexts that this file does not list is reported with its members, never placed
  "mostly"; a boundary the domain documents do not decide goes to the user.
- The domain documents are edited only for a ruling the user gave.

## Acceptance

`harness/verify.ps1` per step; at the end `core-namespace-order.txt` (AML0003) holds the six-name order, no file under `src/` sits
outside a Context or a named cross-cutting folder, and `harness/test.ps1 -Module <Context>` runs each Context alone.

The measure of the tests' efficiency is the time mutation testing takes (user, 2026-12-10): Stryker on the same
files (`IdentityDecisionPolicy.cs`, `NotesEvents.cs`, `StatedAgeCheck.cs`, one file of each other Context), one run at
a time on a quiet machine, wall time and mutants per minute, at `9e73741` before and at the end after; a change to
one component runs only its tests, which the per-mutant test selection must show.

## Questions

None open. Decided 2026-12-10: codes with their owners and the catalog the Case's; Profile notes read by Identity
adjudication; name statistics and the estimate PL, the judgement numbers IA; page candidates and the Case's URLs CA,
the found-page gate SE; attached news supplied by PL to PTR; platform failures SK.
