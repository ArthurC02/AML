using Aml.Core.Cases.Codes;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Stages;
using Aml.Services.Search;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(CodeCatalog))]
public class CodeCatalogTests
{
    [Fact]
    public void Every_job_error_code_is_in_the_catalog()
    {
        string[] codes = [CaseAnalysisJob.InvalidInput, JobOutcome.InvalidPayload, JobOutcome.Timeout, JobOutcome.LeaseExpired,
            JobOutcome.ReleaseLimit, JobOutcome.JobNotOnThisHost, StageAnswerMissingException.Code,
            CaseDocumentReanalysis.InputSuperseded, HeldDocuments.DocumentsPending, CaseDocumentsService.DocumentsPending, Core.Search.WebSearchCodes.ProviderFault,
            JobOutcome.ExceptionCode(new InvalidOperationException())];
        Assert.All(codes, c => Assert.Equal("JOB_ERROR", CodeCatalog.Find(c)?.Kind));
    }

    [Theory]
    [MemberData(nameof(StringCodeSets))]
    public void Every_closed_string_code_set_is_exactly_its_kind(string kind, string[] codes) =>
        Assert.Equal(codes.Order(StringComparer.Ordinal), CodeCatalog.All.Keys.Where(k => k.Kind == kind).Select(k => k.Code).Order(StringComparer.Ordinal));

    public static TheoryData<string, string[]> StringCodeSets() => new()
    {
        { "JOB_TYPE", [.. typeof(JobTypes).GetFields().Select(f => (string)f.GetRawConstantValue()!)] },
        { "RETRIEVAL_ROUTE", [ProfileIndex.ExactAlias, ProfileIndex.Bm25, ProfileIndex.NGram, ProfileIndex.Reading, ProfileIndex.Document, ProfileIndex.OrganisationStem, "CASE_TABLE"] },
        { "PROFILE_ORIGIN", [Core.Cases.AnalysisLineage.ListDatabase, Core.Cases.AnalysisLineage.CaseFiles] },
        { "U_SOURCE", [Core.IdentityAdjudication.MatchWeights.FellegiSunter.NameStatisticsSource] },
        { "RELATED_PARTY_SIDE", [Core.Cases.Explanation.RelatedPartySide.Subject, Core.Cases.Explanation.RelatedPartySide.Profile] },
        { "JUDGMENT_PROBLEM", [.. typeof(Core.PublicTextReading.Documents.JudgmentProblems).GetFields().Select(f => (string)f.GetRawConstantValue()!)] },
        { "DOCUMENT_PROBLEM", ["HTTP_STATUS", .. typeof(Core.PublicTextReading.Documents.DocumentProblems).GetFields().Select(f => (string)f.GetRawConstantValue()!)] },
        { "SOURCE_USE", [Core.Cases.Explanation.SourceUse.ProfileRecord, Core.Cases.Explanation.SourceUse.LegalStage, Core.Cases.Explanation.SourceUse.Context] },
    };

    [Fact]
    public void Every_problem_code_of_the_bank_host_has_a_catalog_text()
    {
        var codes = ProblemCodeConstants.Of(typeof(Program).Assembly, typeof(Aml.Hosting.Host.ProblemResponses).Assembly)
            .Concat(Enumerable.Range(400, 200).Select(Aml.Hosting.Host.ProblemResponses.CodeOf)).Distinct().ToList();
        Assert.Contains("DOCUMENT_UNUSABLE", codes);
        Assert.All(codes, c => Assert.True(CodeCatalog.Find("PROBLEM", c) is not null, c));
    }

    [Fact]
    public void Every_result_code_is_in_the_catalog_named_by_its_label()
    {
        foreach (var r in Enum.GetValues<Core.Cases.Assessment.ScreeningAssessment>())
        {
            var entry = CodeCatalog.Find(r);
            Assert.NotNull(entry);
            Assert.Equal(r == Core.Cases.Assessment.ScreeningAssessment.Hit ? ("CONDITION_STATUS", $"條件成立／{Core.Cases.Assessment.ResultLabels.Of(r)}") : ("SCREENING_RESULT", Core.Cases.Assessment.ResultLabels.Of(r)),
                (entry.Kind, entry.Name));
        }
    }

    [Fact]
    public void Every_value_of_a_catalogued_enum_has_an_entry_under_its_kind_and_nothing_else_is_of_it()
    {
        Assert.Subset(CodeCatalog.EnumKinds.Keys.ToHashSet(), new HashSet<Type>
        {
            typeof(Core.SharedKernel.Direction), typeof(Core.SharedKernel.Strength), typeof(Core.Cases.Assessment.ReviewPriority), typeof(Core.Cases.Assessment.Leaning),
            typeof(Core.IdentityAdjudication.IdentityDecision), typeof(Core.SharedKernel.EvidenceGroup), typeof(Core.Cases.Assessment.Recommendation),
            typeof(Core.PublicTextReading.Documents.DocumentStatus), typeof(Core.PublicTextReading.Documents.PublicationSource), typeof(Core.Search.SearchRunStatus),
            typeof(Core.PublicTextReading.Identifiers.NewsIdentifierKind), typeof(Core.SharedKernel.Sensitivity),
            typeof(Core.IdentityAdjudication.Assumption), typeof(Core.Cases.Conditions.AmlRelevance), typeof(Core.PartiesAndLists.Retrieval.RetrievalMode),
            typeof(Core.SharedKernel.Dates.DatePrecision), typeof(Core.SharedKernel.Gender), typeof(Core.PublicTextReading.Lookups.LookupIncompleteness),
            typeof(Core.SharedKernel.Ids.DocumentSource),
        });
        Assert.All(CodeCatalog.EnumKinds, x =>
        {
            var codes = Enum.GetValues(x.Key).Cast<Enum>().Select(v => System.Text.Json.JsonSerializer.Serialize(v, x.Key, AmlJson.Options).Trim('"')).ToList();
            var shared = x.Value == "CONDITION_STATUS" ? [] : codes.Intersect(["HIT", "UNKNOWN"]).ToList();
            Assert.Equal(codes.Except(shared).Order(), CodeCatalog.All.Values.Where(e => e.Kind == x.Value).Select(e => e.Code).Order());
            Assert.All(shared, c => Assert.Equal("CONDITION_STATUS", CodeCatalog.Find(c)?.Kind));
        });
    }

    [Theory]
    [InlineData(typeof(Aml.Services.Ports.JobStatus), "JOB_STATUS")]
    [InlineData(typeof(Core.Cases.PairChangeKind), "PAIR_CHANGE")]
    [InlineData(typeof(Core.Cases.CaseStatus), "CASE_STATUS")]
    [InlineData(typeof(Core.Cases.CaseStep), "CASE_STEP")]
    [InlineData(typeof(Core.Cases.ProgressState), "PROGRESS_STATE")]
    [InlineData(typeof(Core.Cases.CaseSource), "CASE_SOURCE")]
    [InlineData(typeof(Core.Cases.SourceGap), "SOURCE_GAP")]
    public void Every_value_of_an_enum_the_catalog_cannot_name_has_an_entry_under_its_kind_and_nothing_else_is_of_it(Type type, string kind)
    {
        var codes = Enum.GetValues(type).Cast<Enum>().Select(v => System.Text.Json.JsonSerializer.Serialize(v, type, AmlJson.Options).Trim('"'));
        Assert.Equal(codes.Order(), CodeCatalog.All.Values.Where(e => e.Kind == kind).Select(e => e.Code).Order());
    }

    [Fact]
    public void A_code_of_several_kinds_is_found_under_each_and_refused_alone()
    {
        const string code = "CONFLICT";
        string[] kinds = ["ASSUMPTION", "COMPARISON_STATUS", "EVIDENCE_DIRECTION"];
        Assert.Equal(kinds, CodeCatalog.Entries(code).Select(e => e.Kind).Order());
        Assert.Equal(kinds, kinds.Select(k => CodeCatalog.Find(k, code)?.Kind));
        Assert.Equal($"{code} is a code of several kinds ({string.Join(", ", kinds)}); name the kind.",
            Assert.Throws<InvalidOperationException>(() => CodeCatalog.Find(code)).Message);
        Assert.Throws<InvalidOperationException>(() => CodeCatalog.Worded(code));
    }

    [Fact]
    public void Only_these_codes_are_spelled_in_several_kinds() =>
        Assert.Equal(
            ["COMPLETED: LOOKUP_RUN_STATUS, SEARCH_RUN_STATUS", "CONFLICT: ASSUMPTION, COMPARISON_STATUS, EVIDENCE_DIRECTION",
                "DOCUMENT_NOT_READ: DOCUMENT_OUTCOME, LOOKUP_INCOMPLETE", "DOCUMENT: EVIDENCE_GROUP, RETRIEVAL_ROUTE",
                "FAILED: DOCUMENT_STATUS, LOOKUP_RUN_STATUS, SEARCH_RUN_STATUS", "GENDER: EVIDENCE_GROUP, NEWS_IDENTIFIER_KIND",
                "HIGH: EVIDENCE_STRENGTH, REVIEW_PRIORITY", "LOOK_UP_JUDGMENTS: CASE_STEP, JOB_TYPE", "LOW: EVIDENCE_STRENGTH, REVIEW_PRIORITY", "MISSING: INPUT_PROBLEM, PUBLICATION_SOURCE",
                "NATIONALITY: EVIDENCE_GROUP, NEWS_IDENTIFIER_KIND", "NONE: EVIDENCE_STRENGTH, PAGE_CATEGORY, REVIEW_LEANING", "PENDING: DOCUMENT_STATUS, JOB_STATUS, UNREAD_NEWS",
                "PLATFORM_NOT_ANSWERING: JUDGMENT_LOOKUP_GAP, SEARCH_QUERY_OUTCOME", "QUEUED: LOOKUP_RUN_STATUS, SEARCH_RUN_STATUS",
                "REVIEW: IDENTITY_DECISION, SCREENING_RESULT", "RUNNING: JOB_STATUS, PROGRESS_STATE", "SEARCH_WEB: CASE_STEP, JOB_TYPE", "UNCERTAIN: AML_RELEVANCE, COMPARISON_STATUS"],
            CodeCatalog.All.Values.GroupBy(e => e.Code).Where(g => g.Count() > 1)
                .Select(g => $"{g.Key}: {string.Join(", ", g.Select(e => e.Kind).Order())}").Order());

    [Fact]
    public void Every_legal_stage_rule_is_in_the_catalog_and_nothing_else_is_of_its_kind()
    {
        var rules = typeof(StageBasis).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).Order().ToList();
        Assert.Equal(rules, CodeCatalog.All.Values.Where(e => e.Kind == "LEGAL_STAGE_BASIS").Select(e => e.Code).Order());
    }

    [Fact]
    public void Every_entry_has_a_name_a_description_and_its_own_key() =>
        Assert.All(CodeCatalog.All, kv =>
        {
            Assert.Equal(kv.Key, (kv.Value.Kind, kv.Value.Code));
            Assert.False(string.IsNullOrWhiteSpace(kv.Value.Name) || string.IsNullOrWhiteSpace(kv.Value.Description), kv.Key.Code);
        });
}
