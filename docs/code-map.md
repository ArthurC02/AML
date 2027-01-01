# Code map

Where each task's code starts. The folder tree is the first map: a Context is a top-level folder in every project, a concern a folder inside it. This page adds what the tree cannot say: the entry type, the port it serves, the spec that holds the rule. Read the row you need. The projects and their dependency rules are in [AGENTS.md](../AGENTS.md#projects-and-dependency-rules), the order of the namespaces in [namespace order](plan/poc-delivery-plan.md#namespace-order). Paths are under `src/Aml.<project>/`.

## The Case

| Task | Start with |
|---|---|
| Whole flow of one Case | `Core/Cases/CaseAnalyzer.cs`, one alert from its pair to its result and its changes `Core/Cases/Alert.cs`, then the writer `Services/Cases/CaseService.cs` (reads: `StoredCases.cs`) |
| Intake: a create, a re-analysis and a resume | `Services/Cases/Intake/CaseIntake.cs` checks and stores; the job `Services/Cases/CaseJobs/CaseAnalysisJob.cs` analyses the input `CaseInputGathering.cs` gathers (pages `CaseDocumentsService.cs`, list search `CaseListSearch.cs`); [spec](feature/pipeline-api-and-batch.md#rest-resources) |
| Whether a Case is finished, and the change feed | `Core/Cases/State/CaseProgress.cs`, `Services/Cases/StoredCases.cs`, the statements `Case.Standing` and `Case.Finish`; [spec](feature/pipeline-api-and-batch.md#the-change-feed) |
| The bank's input files | `Infra/Cases/Txt/TxtCaseReader.cs`, the subject from `Infra/PartiesAndLists/Txt/CustomerBackgroundReader.cs` or `RelatedPartyReader.cs`; a list Profile and its news `Infra/PartiesAndLists/Txt/ProfileExportReader.cs`; the HTML layout `Infra/SharedKernel/Html/HtmlExport.cs`; [spec](feature/extraction-and-normalization.md#file-layouts) |
| Explanation | `Core/Cases/Explanation/ExplanationBuilder.cs`; beside it `ExplainedPair.cs` holds one alert's pair with its sources and chooses each sentence, `PairComparison.cs` fills the nine fields, the wording is in `SummarySentences.cs` and `ComparisonWords.cs`; `SharedEvent.cs` finds the events several reports tell |
| Evidence score | `Core/Cases/Scoring/ScoringRule.cs`; [spec](feature/scoring-rule.md) |
| Case report | `Core/Cases/Report/CaseReport.cs` (content only: a candidate's page from `CandidateAnswers.cs`, `NewsAnswers.cs` and `SourceAnswers.cs`, what one article says of the list person by `Core/PublicTextReading/Digest/Statements/ArticleStatement.cs`, the whole Case from `OverallAnswers.cs`, the wording in the `*Words.cs` beside them), the port `Services/Ports/ICaseReportSink.cs`, the sink `Infra/Cases/Report/Xlsx/XlsxReportSink.cs` (a page `CandidateSheet.cs`, the overview `OverviewSheet.cs`, a block's rows `QuestionBlock.cs`), `Api/Cases/CaseReportEndpoints.cs`; [spec](feature/pipeline-api-and-batch.md#case-report) |
| Codes | `Core/Cases/Codes/CodeCatalog.cs` holds the Case's own and joins the others in their served order; each other table is with its owner: `SharedKernel/Codes/SharedCodes.cs`, `PartiesAndLists/Retrieval/RetrievalCodes.cs`, `PublicTextReading/Codes/ReadingCodes.cs`, `Search/WebSearchCodes.cs`, `IdentityAdjudication/IdentityCodes.cs`; the lookups `SharedKernel/Codes/CodeTable.cs` |

## Identity and lists

| Task | Start with |
|---|---|
| Identity decision | `Core/IdentityAdjudication/DecisionOrder/IdentityDecisionPolicy.cs`, then `PersonRecordDecision.cs` for a person record, the rule order; the rules it asks are a folder each: `HardConflicts/`, `DirectMatches/`, `LegalPersons/`, `Stage3/`, `MatchWeights/`; what a result may be and the questions it answers `IdentityResult.cs`, `IdentityBasis.cs`; what would change the decision `DecisionOrder/DecisionContrast.cs`; [rules](domain/identity-rules.md), [spec](feature/identity-adjudication.md) |
| A pair's evidence | `Core/IdentityAdjudication/ScreenedPair.cs` (the subject and the Profile, and what the two say together), `PairEvidence/CandidatePair.cs` (the pair prepared once), `EvidenceBuilder.cs`, `ComparedPair.cs` (the pair with its `ComparedEvidence`, and what blocks a MATCH), the texts read `PairTexts.cs` |
| Match weight | `Core/IdentityAdjudication/MatchWeights/FellegiSunter.cs`, its default set in `FellegiSunterParameters.cs`; a file at `Identity:FellegiSunterParameters` overrides it, read by `Infra/IdentityAdjudication/MatchWeights/FellegiSunterParameterJson.cs`; [spec](feature/identity-adjudication.md#calibration-weight) |
| Common names | `Core/PartiesAndLists/NameStatistics/` (country profiles, estimate), the judgement numbers `Core/IdentityAdjudication/DirectMatches/NameFrequencyPolicy.cs` |
| Finding candidates in the list | `Core/PartiesAndLists/Retrieval/ProfileIndex.cs`, the import `Services/PartiesAndLists/ListService.cs`; [spec](feature/identity-adjudication.md#retrieval-modes) |
| Names, dates, addresses, identifications | `Core/SharedKernel/Normalization/`, `Core/SharedKernel/Dates/PartialDate.cs`; [spec](feature/extraction-and-normalization.md) |
| Identifiers passed between Contexts | `Core/SharedKernel/Ids/`, a type each; text only at the edges (JSON, SQL, a route, a log) |
| Text cleaning (width, masks, white space, sentence ends) | `Core/SharedKernel/TextCleaning/`; build check `AML0011`; [spec](feature/extraction-and-normalization.md#text-cleaning); simplified and mixed public texts: `Core/PublicTextReading/Sentences/WrittenText`, the names searched in them `SearchedText` |

## Reading public text

| Task | Start with |
|---|---|
| Source condition, list types | `Core/Cases/Conditions/SourceConditions.cs`; vendor categories `ListCategories.cs`, statutory scope `PepScope.cs`; AML relevance read by `Core/PublicTextReading/AmlRelevanceStated.cs`; [rules](domain/screening-and-sources.md) |
| Legal stage by the rules | `Core/PublicTextReading/Stages/`: `Rules/LegalStageReading.cs` the entry, a judgment or release `Rules/RulingText.cs`, a report `Rules/ReportText.cs`, the words and patterns `Wording/`; over several items `Core/PublicTextReading/NewsStages.cs`. A new wording goes into `Wording/` where that can hold it |
| Stage models and the vote | the questions and answers `Core/PublicTextReading/Stages/PersonNews.cs`, the vote `Stages/Vote/StageVote.cs`, the second look `Stages/SecondLooks/SecondLook.cs`; the models asked within the budget `Services/PublicTextReading/Stages/StageModels.cs`, the port `Services/Ports/IStageReader.cs`; adapters `Infra/PublicTextReading/Onnx/StageModels/`, `Infra/PublicTextReading/Llm/`; composed by `Hosting/PublicTextReading/StageModelsConfiguration.cs`; [spec](feature/watchlist-and-adverse-information.md#three-readers) |
| Article facts (method, place, date) | what is kept `Core/PublicTextReading/Digest/ArticleFacts.cs`, what is sent `ArticlePassages.cs`; the calls and their budget `Services/PublicTextReading/Stages/ArticleFactReadings.cs`; the question `Infra/PublicTextReading/Llm/LlmArticleFactReader.cs`; in the report `Core/PublicTextReading/Digest/Statements/ArticleStatement.cs`; [spec](feature/watchlist-and-adverse-information.md#article-facts) |
| News digest | `Core/PublicTextReading/Digest/NewsDigest.cs` (`ReadDigest` reads the text, on the platform with `Platform:Url`), the citation and summary `NewsDigestReading.cs` (always on the bank host), the passages a reviewer reads for the events without a settled person `ReviewPassage.cs`; what it says of the list person, for the report `Statements/ArticleStatement.cs` over `EventsByOwner.cs` (whose event it is), worded in `NewsSummaryWords.cs`; what a judgment's 主文 decides `JudgmentOrder.cs`; what a sentence and a clause say of an event `ProcedureEvents/NewsSentence.cs`, `NewsClause.cs`; how each event got its person and state, for measuring only, `ProcedureTrace.cs` |
| News models | `Core/PublicTextReading/NewsModels/NewsModelReading.cs`, the port `NewsModels/Asking/INewsModel.cs`, the adapter `Infra/PublicTextReading/Onnx/NewsModels/OnnxNewsModel.cs`; the opt-in paired evidence `NewsModels/PairedEvidence/PairedEvidenceReading.cs` |
| Fetching a page or PDF | `Infra/PublicTextReading/Web/WebPages.cs` (`Fetch/`, `Html/`, `Pdf/`), the guard `Infra/Net/UrlGuard.cs`; [spec](feature/external-sources.md#fetching) |
| Training or measuring a model, or judging a stage-rule change | [model training](plan/model-training.md); the tools and their READMEs under `tools/`, the skills in `.claude/skills/` |

## The three flows

| Task | Start with |
|---|---|
| Which source a Case is read against next, and when it ends | the step `Core/Cases/State/CaseWorkflow.cs`, whether the Case ended and what was not checked `CaseProgress.cs` beside it, how long a source is waited for `Services/Jobs/SourceWait.cs`, its job `Services/Cases/CaseWorkflowJob.cs`, `Services/Cases/CaseJobs/CaseAdvanceJob.cs`; [spec](feature/pipeline-api-and-batch.md#the-cases-workflow) |
| A: collection of court judgments | `Services/PublicTextReading/Judgments/JudgmentCollector.cs`, the source `Infra/PublicTextReading/JudicialYuan/JudgmentApi.cs`, one judgment's reading and removal `Services/PublicTextReading/Documents/DocumentWork.cs`; [spec](feature/external-sources.md#court-judgments-source-1) |
| A: the lookup on the platform | `Services/PublicTextReading/Lookups/PersonLookup.cs`, who is found and left out `Core/PublicTextReading/Lookups/`, the index `Infra/PublicTextReading/GoogleCloud/Facts/FreshPersonIndex.cs`, read by `PersonIndex.cs`; [spec](feature/platform-contract.md#operations) |
| A: a Case's judgment lookup | `Services/Cases/CaseJobs/CaseLookupJob.cs`, the result `Core/Cases/JudgmentLookups/`, the client `Infra/PublicTextReading/Platform/PlatformJudgmentLookup.cs`; [spec](feature/external-sources.md#the-judgment-lookup-of-a-case) |
| B: a received URL | the port `Core/PublicTextReading/Documents/IPublicDocuments.cs`; in process `Services/PublicTextReading/Documents/DocumentReceiver.cs`, `PageFetcher.cs`, `DocumentReader.cs`; from the platform `Infra/PublicTextReading/Platform/PlatformDocuments.cs`; a Case's URLs `Services/Cases/CaseJobs/CaseDocumentsService.cs`; [spec](feature/external-sources.md#received-url-source-2) |
| B and C: a page's person or firm as a candidate | `Core/Cases/DocumentCandidates.cs`; the page assessment `Core/PublicTextReading/Documents/PageAssessment.cs`, its model `Infra/PublicTextReading/Llm/LlmPageAssessor.cs` |
| C: grounding search | `Core/Search/SearchRules.cs` (queries, filter, found-page gate), the ports and records `Core/Search/WebSearch.cs`, the orchestration `Services/Search/GroundingSearch.cs`, the run `Services/Search/SearchService.cs`, the Case's job `Services/Cases/CaseJobs/CaseSearchJob.cs`, the provider `Infra/Search/Gemini/GeminiWebSearch.cs`; [spec](feature/external-sources.md#grounding-search-source-3) |
| The bank-to-platform contract | wire types `Contracts/PublicTextReading/`, `Contracts/Search/`; the platform's endpoints `Platform/PublicTextReading/`, `Platform/Search/`; the bank's clients `Infra/PublicTextReading/Platform/`, `Infra/Search/Platform/`, over `Infra/Platform/PlatformCall.cs`, chosen by `Platform:Url` in `Api/Host/PlatformReadingsConfiguration.cs`; [spec](feature/platform-contract.md) |
| The platform as three services | `Platform/Roles/PlatformRole.cs`; pages and tasks `Infra/PublicTextReading/GoogleCloud/Documents/CloudDocumentStore.cs`; [spec](plan/cloud-platform.md) |

## Host and storage

| Task | Start with |
|---|---|
| Endpoints and problems | `Api/<Context>/`, what each Case and search endpoint says of itself in the `*EndpointWords.cs` beside it; problems `Api/Host/Problems.cs`, `Api/Cases/CaseProblems.cs`, `Api/PartiesAndLists/ListProblems.cs` |
| Jobs | `Services/Jobs/JobDispatcher.cs` (each owner registers an `IJobHandler`), the Case's handlers `Services/Cases/CaseJobs/`, `Infra/Jobs/JobStore.cs`, the worker `Hosting/Host/JobWorker.cs`; [spec](feature/pipeline-api-and-batch.md#durable-batch-execution) |
| Storage | the ports `Services/Ports/`; `Infra/Persistence/`, a store in each Context's `Persistence/`; [spec](feature/pipeline-api-and-batch.md#persistence) |
| How records are written as JSON | `Contracts/Json/AmlJson.cs` |
| What both hosts compose alike | `Hosting/Host/HostSetup.cs`, a `*Configuration` a concern beside it |
| Where each part runs | [deployment](feature/system-overview.md#deployment); `deploy/` |
