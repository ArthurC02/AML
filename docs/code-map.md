# Code map

Where each task's code starts. The folder tree is the first map: a Context is a top-level folder in every project, a concern a folder inside it. This page adds what the tree cannot say: the entry type, the port it serves, the document that holds the rule. Read the row you need, then the document it names; [documents by subject](README.md#by-subject) has the rest. The projects and their dependency rules are in [AGENTS.md](../AGENTS.md#projects-and-dependency-rules), the order of the namespaces in [namespace order](development/build-checks.md#namespace-order). Paths are under `src/Aml.<project>/`.

## The Case

| Task | Start with |
|---|---|
| Whole flow of one Case | `Core/Cases/CaseAnalyzer.cs`, one alert from its pair to its result and its changes `Core/Cases/Alert.cs`, then the writer `Services/Cases/CaseService.cs` (reads: `StoredCases.cs`) |
| Intake: a create, a re-analysis and a resume | `Services/Cases/Intake/CaseIntake.cs` checks and stores; the job `Services/Cases/CaseJobs/CaseAnalysisJob.cs` analyses the input `CaseInputGathering.cs` gathers (pages `CaseDocumentsService.cs`, list search `CaseListSearch.cs`); [spec](feature/cases/bank-api.md#rules-for-every-route) |
| Whether a Case is finished, and the change feed | `Core/Cases/State/CaseProgress.cs`, `Services/Cases/StoredCases.cs`, the statements `Case.Standing` and `Case.Finish`; [spec](feature/cases/case-lifecycle.md#the-change-feed) |
| The bank's input files | `Infra/Cases/Txt/TxtCaseReader.cs`, the subject from `Infra/PartiesAndLists/Txt/CustomerBackgroundReader.cs` or `RelatedPartyReader.cs`; a list Profile and its news `Infra/PartiesAndLists/Txt/ProfileExportReader.cs`; the HTML layout `Infra/SharedKernel/Html/HtmlExport.cs`; [spec](feature/parties-and-lists/input-files.md#file-layouts) |
| Explanation | `Core/Cases/Explanation/ExplanationBuilder.cs`; beside it `ExplainedPair.cs` holds one alert's pair with its sources and chooses each sentence, `PairComparison.cs` fills the nine fields, the wording is in `SummarySentences.cs` and `ComparisonWords.cs`; `SharedEvent.cs` finds the events several reports tell |
| Evidence score | `Core/Cases/Scoring/ScoringRule.cs`; [spec](feature/identity-adjudication/scoring-rule.md) |
| Case report | `Core/Cases/Report/CaseReport.cs` (content only: a candidate's page from `CandidateAnswers.cs`, `NewsAnswers.cs` and `SourceAnswers.cs`, what one article says of the list person by `Core/PublicTextReading/Digest/Statements/ArticleStatement.cs`, the whole Case from `OverallAnswers.cs`, the wording in the `*Words.cs` beside them), the port `Services/Ports/ICaseReportSink.cs`, the sink `Infra/Cases/Report/Xlsx/XlsxReportSink.cs` (a page `CandidateSheet.cs`, the overview `OverviewSheet.cs`, a block's rows `QuestionBlock.cs`), `Api/Cases/CaseReportEndpoints.cs`; [spec](feature/cases/case-report.md) |
| Codes | `Core/Cases/Codes/CodeCatalog.cs` holds the Case's own and joins the others in their served order; each other table is with its owner: `SharedKernel/Codes/SharedCodes.cs`, `PartiesAndLists/Retrieval/RetrievalCodes.cs`, `PublicTextReading/Codes/ReadingCodes.cs`, `Search/WebSearchCodes.cs`, `IdentityAdjudication/IdentityCodes.cs`; the lookups `SharedKernel/Codes/CodeTable.cs`. A new code is a constant or enum value where it is emitted, a row in its owner's table (the build refuses one without), and the refreshed contract snapshots; `CodeCatalogTests` lists the codes spelled in several kinds |

## Identity and lists

| Task | Start with |
|---|---|
| Identity decision | `Core/IdentityAdjudication/DecisionOrder/IdentityDecisionPolicy.cs`, then `PersonRecordDecision.cs` for a person record, the rule order; the rules it asks are a folder each: `HardConflicts/`, `DirectMatches/`, `LegalPersons/`, `Stage3/`, `MatchWeights/`; what a result may be and the questions it answers `IdentityResult.cs`, `IdentityBasis.cs`; what would change the decision `DecisionOrder/DecisionContrast.cs`; [rules](domain/identity-rules.md), [spec](feature/identity-adjudication/identity-decision.md) |
| Comparing firms' names | `Core/SharedKernel/Normalization/NameForms/OrganisationNames.cs`; [rules](domain/legal-persons.md#organisation-names), [spec](feature/identity-adjudication/pair-evidence.md#organisation-name-comparison) |
| A pair's evidence | `Core/IdentityAdjudication/ScreenedPair.cs` (the subject and the Profile, and what the two say together), `PairEvidence/CandidatePair.cs` (the pair prepared once), `EvidenceBuilder.cs`, `ComparedPair.cs` (the pair with its `ComparedEvidence`, and what blocks a MATCH), the texts read `PairTexts.cs`; [rules](domain/comparison-rules.md), [spec](feature/identity-adjudication/pair-evidence.md) |
| Match weight | `Core/IdentityAdjudication/MatchWeights/FellegiSunter.cs`, its default set in `FellegiSunterParameters.cs`; a file at `Identity:FellegiSunterParameters` overrides it, read by `Infra/IdentityAdjudication/MatchWeights/FellegiSunterParameterJson.cs`; [spec](feature/identity-adjudication/match-weight.md) |
| Common names | `Core/PartiesAndLists/NameStatistics/` (country profiles, estimate), the judgement numbers `Core/IdentityAdjudication/DirectMatches/NameFrequencyPolicy.cs` |
| Finding candidates in the list | `Core/PartiesAndLists/Retrieval/ProfileIndex.cs`, the import `Services/PartiesAndLists/ListService.cs`; [spec](feature/identity-adjudication/candidate-retrieval.md#where-candidates-come-from) |
| Names, dates, addresses, identifications | `Core/SharedKernel/Normalization/`, `Core/SharedKernel/Dates/PartialDate.cs`; [spec](feature/parties-and-lists/normalization.md) |
| Identifiers passed between Contexts | `Core/SharedKernel/Ids/`, a type each; text only at the edges (JSON, SQL, a route, a log) |
| Text cleaning (width, masks, white space, sentence ends) | `Core/SharedKernel/TextCleaning/`; build check `AML0011`; [spec](feature/parties-and-lists/text-cleaning.md#text-cleaning); simplified and mixed public texts: `Core/PublicTextReading/Sentences/WrittenText`, the names searched in them `SearchedText` |

## Reading public text

| Task | Start with |
|---|---|
| Source condition, list types | `Core/Cases/Conditions/SourceConditions.cs`; vendor categories `ListCategories.cs`, statutory scope `PepScope.cs`; AML relevance read by `Core/PublicTextReading/AmlRelevanceStated.cs`; [rules](domain/list-conditions.md) |
| Legal stage by the rules | `Core/PublicTextReading/Stages/`: `Rules/LegalStageReading.cs` the entry, a judgment or release `Rules/RulingText.cs`, a report `Rules/ReportText.cs`, the words and patterns `Wording/`; over several items `Core/PublicTextReading/NewsStages.cs`. A new wording of a stage goes into `Wording/` where that can hold it; [rules](domain/legal-stage.md), [spec](feature/public-text-reading/legal-stage-reading.md) |
| Stage models and the vote | the questions and answers `Core/PublicTextReading/Stages/PersonNews.cs`, the vote `Stages/Vote/StageVote.cs`, the second look `Stages/SecondLooks/SecondLook.cs`; the models asked within the budget `Services/PublicTextReading/Stages/StageModels.cs`, the port `Services/Ports/IStageReader.cs`; adapters `Infra/PublicTextReading/Onnx/StageModels/`, `Infra/PublicTextReading/Llm/`; composed by `Hosting/PublicTextReading/StageModelsConfiguration.cs`; [spec](feature/public-text-reading/stage-readers.md) |
| Article facts (method, place, date) | what is kept `Core/PublicTextReading/Digest/ArticleFacts.cs`, what is sent `ArticlePassages.cs`; the calls and their budget `Services/PublicTextReading/Stages/ArticleFactReadings.cs`; the question `Infra/PublicTextReading/Llm/LlmArticleFactReader.cs`; in the report `Core/PublicTextReading/Digest/Statements/ArticleStatement.cs`; [spec](feature/public-text-reading/news-model-reading.md#article-facts) |
| Events of a news text, their person and the state of custody | under `Core/PublicTextReading/`: the words `ProcedureEvents/EventWords.cs`, `EventTriggers.cs`, whose event `EventOwners.cs`, `OwnerForms.cs`, a sentence and a clause `NewsSentence.cs`, `NewsClause.cs`; the state of a detention or arrest `Digest/SaidStep.cs`, `SaidState.cs`, its closed forms `StateForms.cs`; how each event got its person and state, for measuring only, `Digest/ProcedureTrace.cs`; [spec](feature/public-text-reading/news-events.md) |
| News digest | `Core/PublicTextReading/Digest/NewsDigest.cs` (`ReadDigest` reads the text, on the platform with `Platform:Url`), the citation and summary `NewsDigestReading.cs` (always on the bank host), the passages a reviewer reads for the events without a settled person `ReviewPassage.cs`; what it says of the list person, for the report `Statements/ArticleStatement.cs` over `EventsByOwner.cs` (whose event it is), worded in `NewsSummaryWords.cs`; what a judgment's 主文 decides `JudgmentOrder.cs`; [spec](feature/public-text-reading/news-digest.md) |
| News models | `Core/PublicTextReading/NewsModels/NewsModelReading.cs`, the port `NewsModels/Asking/INewsModel.cs`, the adapter `Infra/PublicTextReading/Onnx/NewsModels/OnnxNewsModel.cs`; the opt-in paired evidence `NewsModels/PairedEvidence/PairedEvidenceReading.cs`; [spec](feature/public-text-reading/news-model-reading.md); replacing a model: [news models](models/news-models.md#where-things-live) |
| Fetching a page or PDF | `Infra/PublicTextReading/Web/WebPages.cs`, the request and its limits `Web/Fetch/PoliteFetcher.cs`, the text `Web/Html/`, `Web/Pdf/`, the guard `Infra/Net/UrlGuard.cs`; [spec](feature/public-text-reading/page-reading.md#fetching) |
| Training or measuring a model, or judging a stage-rule change | [model training](models/training.md); the tools and their READMEs under `tools/`, the skills in `.claude/skills/` |

## The three flows

| Task | Start with |
|---|---|
| Which source a Case is read against next, and when it ends | the step `Core/Cases/State/CaseWorkflow.cs`, whether the Case ended and what was not checked `CaseProgress.cs` beside it, how long a source is waited for (`CaseWorkflow:MaxWaitHours`, the lookup and the search alike) `Services/Jobs/SourceWait.cs`, its job `Services/Cases/CaseWorkflowJob.cs`, `Services/Cases/CaseJobs/CaseAdvanceJob.cs`; [spec](feature/cases/jobs.md#the-cases-workflow) |
| A: collection of court judgments | `Services/PublicTextReading/Judgments/JudgmentCollector.cs`, the source `Infra/PublicTextReading/JudicialYuan/JudgmentApi.cs`, one judgment's reading and removal `Services/PublicTextReading/Documents/DocumentWork.cs`; [spec](feature/public-text-reading/court-judgments.md) |
| A: the lookup on the platform | `Services/PublicTextReading/Lookups/PersonLookup.cs`, who is found and left out `Core/PublicTextReading/Lookups/`, the index `Infra/PublicTextReading/GoogleCloud/Facts/FreshPersonIndex.cs`, read by `PersonIndex.cs`; [spec](feature/platform/person-lookup.md) |
| A: a Case's judgment lookup | `Services/Cases/CaseJobs/CaseLookupJob.cs`, the result `Core/Cases/JudgmentLookups/`, the client `Infra/PublicTextReading/Platform/PlatformJudgmentLookup.cs`; [spec](feature/public-text-reading/court-judgments.md#the-judgment-lookup-of-a-case) |
| B: a received URL | the port `Core/PublicTextReading/Documents/IPublicDocuments.cs`; in process `Services/PublicTextReading/Documents/DocumentReceiver.cs`, `PageFetcher.cs`, `DocumentReader.cs`; from the platform `Infra/PublicTextReading/Platform/PlatformDocuments.cs`; a Case's URLs `Services/Cases/CaseJobs/CaseDocumentsService.cs`; [spec](feature/public-text-reading/received-url.md) |
| B and C: a page's person or firm as a candidate | `Core/Cases/DocumentCandidates.cs`; the page assessment `Core/PublicTextReading/Documents/PageAssessment.cs`, its model `Infra/PublicTextReading/Llm/LlmPageAssessor.cs` |
| C: grounding search | `Core/Search/SearchRules.cs` (queries, filter, found-page gate), the ports and records `Core/Search/WebSearch.cs`, the orchestration `Services/Search/GroundingSearch.cs`, the run `Services/Search/SearchService.cs`, the Case's job `Services/Cases/CaseJobs/CaseSearchJob.cs`, the provider `Infra/Search/Gemini/GeminiWebSearch.cs`; [spec](feature/search/grounding-search.md) |
| The bank-to-platform contract | wire types `Contracts/PublicTextReading/`, `Contracts/Search/`; the platform's endpoints `Platform/PublicTextReading/`, `Platform/Search/`; the bank's clients `Infra/PublicTextReading/Platform/`, `Infra/Search/Platform/`, over `Infra/Platform/PlatformCall.cs`, chosen by `Platform:Url` in `Api/Host/PlatformReadingsConfiguration.cs`; [spec](feature/platform/contract.md) |
| The platform as three services | `Platform/Roles/PlatformRole.cs`; pages and tasks `Infra/PublicTextReading/GoogleCloud/Documents/CloudDocumentStore.cs`; [spec](feature/platform/on-gcp.md) |

## Host and storage

| Task | Start with |
|---|---|
| What an answer holds (summary, detail, revision, alert) | `Core/Cases/State/CaseViews.cs`, its schemas `Api/Cases/CaseSchemas.cs`, the snapshots `tests/Aml.Tests/Integration/Host/Contracts/`; [spec](feature/cases/bank-api.md) |
| Endpoints and problems | `Api/<Context>/`, what each Case and search endpoint says of itself in the `*EndpointWords.cs` beside it; problems `Api/Host/Problems.cs`, `Api/Cases/CaseProblems.cs`, `Api/PartiesAndLists/ListProblems.cs` |
| Jobs | `Services/Jobs/JobDispatcher.cs` (each owner registers an `IJobHandler`), the Case's handlers `Services/Cases/CaseJobs/`, `Infra/Jobs/JobStore.cs`, the worker `Hosting/Host/JobWorker.cs`; [spec](feature/cases/jobs.md#job-types) |
| Storage | the ports `Services/Ports/`; `Infra/Persistence/`, a store in each Context's `Persistence/`; [spec](feature/cases/persistence.md) |
| How records are written as JSON | `Contracts/Json/AmlJson.cs` |
| What both hosts compose alike | `Hosting/Host/HostSetup.cs`, a `*Configuration` a concern beside it |
| Where each part runs, and applying it | [two halves](feature/system-overview.md#two-halves); [cloud](../deploy/README.md), [on premises](../deploy/onprem/README.md), [alerts](../deploy/observability/README.md) |
