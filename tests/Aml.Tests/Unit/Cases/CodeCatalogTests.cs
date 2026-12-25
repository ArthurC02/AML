using Aml.Core.Cases.Codes;
using Aml.Core.PublicTextReading.Stages;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.PublicTextReading.Stages;
using Aml.Services.Search;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// Every code the product emits is in the catalog with a name, a description and its own key, each kind in its own
/// place; augmented cases check theirs in Augment.
/// </summary>
[Unit(typeof(CodeCatalog))]
public class CodeCatalogTests
{
    [Theory]
    [InlineData(Core.PartiesAndLists.Retrieval.ProfileIndex.ExactAlias, "別名完全相符")]
    [InlineData(Core.PartiesAndLists.Retrieval.ProfileIndex.Bm25, "詞彙檢索")]
    [InlineData(Core.PartiesAndLists.Retrieval.ProfileIndex.NGram, "字元 n-gram")]
    [InlineData(Core.PartiesAndLists.Retrieval.ProfileIndex.Reading, "讀音")]
    [InlineData(Core.PartiesAndLists.Retrieval.ProfileIndex.Document, "同一可比對證件")]
    [InlineData(Core.PartiesAndLists.Retrieval.ProfileIndex.OrganisationStem, "組織名稱主體相同")]
    public void Every_retrieval_route_is_named_under_its_kind(string route, string expected) =>
        Assert.Equal(expected, CodeCatalog.Find("RETRIEVAL_ROUTE", route)?.Name);

    [Fact]
    public void Every_job_error_code_is_in_the_catalog()
    {
        string[] codes = [CaseAnalysisJob.InvalidInput, JobOutcome.InvalidPayload, JobOutcome.Timeout, JobOutcome.LeaseExpired,
            JobOutcome.ReleaseLimit, JobOutcome.JobNotOnThisHost, StageAnswerMissingException.Code,
            CasePageReanalysis.InputSuperseded, KeptPages.PagesPending, CasePagesService.PagesPending, Core.Search.WebSearchCodes.ProviderFault,
            JobOutcome.ExceptionCode(new InvalidOperationException())];
        Assert.All(codes, c => Assert.Equal("JOB_ERROR", CodeCatalog.Find(c)?.Kind));
    }

    // A closed set of string codes a stored record or the API writes is exactly its kind's entries.
    [Theory]
    [MemberData(nameof(StringCodeSets))]
    public void Every_closed_string_code_set_is_exactly_its_kind(string kind, string[] codes) =>
        Assert.Equal(codes.Order(StringComparer.Ordinal), CodeCatalog.All.Keys.Where(k => k.Kind == kind).Select(k => k.Code).Order(StringComparer.Ordinal));

    public static TheoryData<string, string[]> StringCodeSets() => new()
    {
        { "JOB_TYPE", [.. JobTypes.All] },
        { "PROFILE_ORIGIN", [Core.Cases.AnalysisLineage.ListDatabase, Core.Cases.AnalysisLineage.CaseFiles] },
        { "SCORE_APPROVAL", [Core.Cases.Scoring.ScoringPolicy.ProposedApproval] },
        { "U_SOURCE", [Core.IdentityAdjudication.MatchWeights.FellegiSunter.NameStatisticsSource] },
        { "RELATED_PARTY_SIDE", [Core.Cases.Explanation.RelatedPartySide.Subject, Core.Cases.Explanation.RelatedPartySide.Profile] },
        { "JUDGMENT_PROBLEM", [.. typeof(Core.PublicTextReading.Pages.JudgmentProblems).GetFields().Select(f => (string)f.GetRawConstantValue()!)] },
        { "PAGE_PROBLEM", ["HTTP_STATUS", .. typeof(Core.PublicTextReading.Pages.PageProblems).GetFields().Select(f => (string)f.GetRawConstantValue()!)] },
        { "SOURCE_USE", [Core.Cases.Explanation.SourceUse.ProfileRecord, Core.Cases.Explanation.SourceUse.LegalStage, Core.Cases.Explanation.SourceUse.Context] },
    };

    // pipeline-api-and-batch.md#errors: the bank host titles a problem from the catalog; every code its endpoints, problem
    // handlers and the shared responses name (their upper-case constants), and the code of every status, has a PROBLEM entry,
    // the kind the host looks it up under.
    [Fact]
    public void Every_problem_code_of_the_bank_host_has_a_catalog_text()
    {
        var codes = ProblemCodeConstants.Of(typeof(Program).Assembly, typeof(Aml.Hosting.Host.ProblemResponses).Assembly)
            .Concat(Enumerable.Range(400, 200).Select(Aml.Hosting.Host.ProblemResponses.CodeOf)).Distinct().ToList();
        Assert.Contains("PAGE_UNUSABLE", codes);
        Assert.All(codes, c => Assert.True(CodeCatalog.Find("PROBLEM", c) is not null, c));
    }

    // pipeline-api-and-batch.md#result-labels: every result code resolves, named by its label; HIT shares its entry with the condition status.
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

    // pipeline-api-and-batch.md#case-report: a comparison status is named in the words the report prints (user, 2026-12-18); UNCERTAIN 無法判定.
    [Theory]
    [InlineData(Core.SharedKernel.ComparisonStatus.Exact, "一致")]
    [InlineData(Core.SharedKernel.ComparisonStatus.Partial, "部分一致")]
    [InlineData(Core.SharedKernel.ComparisonStatus.Conflict, "不一致")]
    [InlineData(Core.SharedKernel.ComparisonStatus.Uncertain, "無法判定")]
    [InlineData(Core.SharedKernel.ComparisonStatus.SubjectMissing, "無資料")]
    [InlineData(Core.SharedKernel.ComparisonStatus.ProfileMissing, "無資料")]
    public void Every_comparison_status_is_named_in_words(Core.SharedKernel.ComparisonStatus status, string expected) =>
        Assert.Equal(("COMPARISON_STATUS", expected), (CodeCatalog.Find(status)?.Kind, CodeCatalog.Find(status)?.Name));

    // The evidence direction, the support strength (identity-rules.md#support-strength) and the review priority
    // (screening-and-sources.md#review-priority), each under its own kind, in its document's words (2026-12-19).
    [Theory]
    [InlineData(Core.SharedKernel.Direction.Prerequisite, "前提")]
    [InlineData(Core.SharedKernel.Direction.Support, "支持")]
    [InlineData(Core.SharedKernel.Direction.Conflict, "不一致")]
    [InlineData(Core.SharedKernel.Direction.Neutral, "中性")]
    public void Every_evidence_direction_is_named_under_its_kind(Core.SharedKernel.Direction d, string expected) =>
        Assert.Equal(("EVIDENCE_DIRECTION", expected), (CodeCatalog.Find(d)?.Kind, CodeCatalog.Find(d)?.Name));

    [Theory]
    [InlineData(Core.SharedKernel.Strength.None, "無")]
    [InlineData(Core.SharedKernel.Strength.Low, "低")]
    [InlineData(Core.SharedKernel.Strength.Medium, "中")]
    [InlineData(Core.SharedKernel.Strength.High, "高")]
    [InlineData(Core.SharedKernel.Strength.Unique, "唯一")]
    public void Every_support_strength_is_named_under_its_kind(Core.SharedKernel.Strength s, string expected) =>
        Assert.Equal(("EVIDENCE_STRENGTH", expected), (CodeCatalog.Find(s)?.Kind, CodeCatalog.Find(s)?.Name));

    [Theory]
    [InlineData(Core.Cases.Assessment.ReviewPriority.High, "高")]
    [InlineData(Core.Cases.Assessment.ReviewPriority.Normal, "一般")]
    [InlineData(Core.Cases.Assessment.ReviewPriority.Low, "低")]
    public void Every_review_priority_is_named_under_its_kind(Core.Cases.Assessment.ReviewPriority p, string expected) =>
        Assert.Equal(("REVIEW_PRIORITY", expected), (CodeCatalog.Find(p)?.Kind, CodeCatalog.Find(p)?.Name));

    // Each enum the catalog covers: every value has an entry under the enum's kind and the kind holds nothing else; HIT and
    // UNKNOWN are one entry, the condition status's, for every enum that has them (GET /api/v1/codes).
    [Fact]
    public void Every_value_of_a_catalogued_enum_has_an_entry_under_its_kind_and_nothing_else_is_of_it()
    {
        Assert.Subset(CodeCatalog.EnumKinds.Keys.ToHashSet(), new HashSet<Type>
        {
            typeof(Core.SharedKernel.Direction), typeof(Core.SharedKernel.Strength), typeof(Core.Cases.Assessment.ReviewPriority), typeof(Core.Cases.Assessment.Leaning),
            typeof(Core.IdentityAdjudication.IdentityDecision), typeof(Core.SharedKernel.EvidenceGroup), typeof(Core.Cases.Assessment.Recommendation),
            typeof(Core.PublicTextReading.Pages.PageStatus), typeof(Core.PublicTextReading.Pages.PublicationSource), typeof(Core.Search.SearchRunStatus),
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

    // The enums a kind's entries come from but that the catalog's namespace cannot name (the Case's own records, and the job
    // store's status in Aml.Services): the same rule, looked up by kind.
    [Theory]
    [InlineData(typeof(Aml.Services.Ports.JobStatus), "JOB_STATUS")]
    [InlineData(typeof(Core.Cases.PairChangeKind), "PAIR_CHANGE")]
    [InlineData(typeof(Core.Cases.CaseStatus), "CASE_STATUS")]
    public void Every_value_of_an_enum_the_catalog_cannot_name_has_an_entry_under_its_kind_and_nothing_else_is_of_it(Type type, string kind)
    {
        var codes = Enum.GetValues(type).Cast<Enum>().Select(v => System.Text.Json.JsonSerializer.Serialize(v, type, AmlJson.Options).Trim('"'));
        Assert.Equal(codes.Order(), CodeCatalog.All.Values.Where(e => e.Kind == kind).Select(e => e.Code).Order());
    }

    // The words the explanation's summary already gave each group, and the Article 22 sentence each recommendation, kept (2026-12-19).
    [Theory]
    [InlineData(Core.SharedKernel.EvidenceGroup.Name, "姓名")]
    [InlineData(Core.SharedKernel.EvidenceGroup.Gender, "性別")]
    [InlineData(Core.SharedKernel.EvidenceGroup.Nationality, "國籍")]
    [InlineData(Core.SharedKernel.EvidenceGroup.DateOfBirth, "出生日期")]
    [InlineData(Core.SharedKernel.EvidenceGroup.Document, "證件")]
    [InlineData(Core.SharedKernel.EvidenceGroup.OtherIdentifier, "其他識別碼")]
    [InlineData(Core.SharedKernel.EvidenceGroup.Employment, "任職機構")]
    [InlineData(Core.SharedKernel.EvidenceGroup.Relationship, "關係人")]
    [InlineData(Core.SharedKernel.EvidenceGroup.CompanyAssociation, "關聯公司")]
    [InlineData(Core.SharedKernel.EvidenceGroup.Address, "地址")]
    [InlineData(Core.SharedKernel.EvidenceGroup.StatedAge, "報導年齡")]
    [InlineData(Core.SharedKernel.EvidenceGroup.TemporalRole, "時序")]
    [InlineData(Core.SharedKernel.EvidenceGroup.EntityIdentifier, "登記號碼")]
    [InlineData(Core.SharedKernel.EvidenceGroup.StatedBirthDate, "新聞所載出生日期")]
    [InlineData(Core.SharedKernel.EvidenceGroup.StatedGender, "新聞所載性別")]
    public void Every_evidence_group_is_named_under_its_kind(Core.SharedKernel.EvidenceGroup g, string expected) =>
        Assert.Equal(("EVIDENCE_GROUP", expected), (CodeCatalog.Find(g)?.Kind, CodeCatalog.Find(g)?.Name));

    [Theory]
    [InlineData(Core.Cases.Assessment.Recommendation.OnList, "列為名單對象")]
    [InlineData(Core.Cases.Assessment.Recommendation.NotOnList, "不列為名單對象")]
    public void Every_recommendation_is_named_under_its_kind(Core.Cases.Assessment.Recommendation r, string expected) =>
        Assert.Equal(("RECOMMENDATION", expected), (CodeCatalog.Find(r)?.Kind, CodeCatalog.Find(r)?.Name));

    // The comparison table's gender words and the wouldChangeIf description's assumption words, kept (2026-12-19).
    [Theory]
    [InlineData(Core.SharedKernel.Gender.Male, "男")]
    [InlineData(Core.SharedKernel.Gender.Female, "女")]
    public void Every_gender_is_named_under_its_kind(Core.SharedKernel.Gender g, string expected) =>
        Assert.Equal(("PERSON_GENDER", expected), (CodeCatalog.Find(g)?.Kind, CodeCatalog.Find(g)?.Name));

    [Theory]
    [InlineData(Core.IdentityAdjudication.Assumption.Agree, "假設相符")]
    [InlineData(Core.IdentityAdjudication.Assumption.Conflict, "假設不一致")]
    public void Every_assumption_is_named_under_its_kind(Core.IdentityAdjudication.Assumption a, string expected) =>
        Assert.Equal(("ASSUMPTION", expected), (CodeCatalog.Find(a)?.Kind, CodeCatalog.Find(a)?.Name));

    // One spelling, several kinds: each found under its own kind; the code alone names none, so it is refused, never one picked.
    [Theory]
    [InlineData("CONFLICT", "ASSUMPTION", "COMPARISON_STATUS", "EVIDENCE_DIRECTION")]
    [InlineData("UNCERTAIN", "AML_RELEVANCE", "COMPARISON_STATUS")]
    [InlineData("NONE", "EVIDENCE_STRENGTH", "PAGE_CATEGORY", "REVIEW_LEANING")]
    [InlineData("HIGH", "EVIDENCE_STRENGTH", "REVIEW_PRIORITY")]
    [InlineData("LOW", "EVIDENCE_STRENGTH", "REVIEW_PRIORITY")]
    [InlineData("REVIEW", "IDENTITY_DECISION", "SCREENING_RESULT")]
    [InlineData("MISSING", "INPUT_PROBLEM", "PUBLICATION_SOURCE")]
    [InlineData("PENDING", "JOB_STATUS", "PAGE_STATUS")]
    [InlineData("FAILED", "LOOKUP_RUN_STATUS", "PAGE_STATUS", "SEARCH_RUN_STATUS")]
    [InlineData("COMPLETED", "LOOKUP_RUN_STATUS", "SEARCH_RUN_STATUS")]
    [InlineData("QUEUED", "LOOKUP_RUN_STATUS", "SEARCH_RUN_STATUS")]
    [InlineData("GENDER", "EVIDENCE_GROUP", "NEWS_IDENTIFIER_KIND")]
    [InlineData("NATIONALITY", "EVIDENCE_GROUP", "NEWS_IDENTIFIER_KIND")]
    [InlineData("DOCUMENT", "EVIDENCE_GROUP", "RETRIEVAL_ROUTE")]
    [InlineData("PAGE_NOT_READ", "LOOKUP_INCOMPLETE", "PAGE_OUTCOME")]
    public void A_code_of_several_kinds_is_found_under_each_and_refused_alone(string code, params string[] kinds)
    {
        Assert.Equal(kinds, CodeCatalog.Entries(code).Select(e => e.Kind).Order());
        Assert.Equal(kinds, kinds.Select(k => CodeCatalog.Find(k, code)?.Kind));
        Assert.Equal($"{code} is a code of several kinds ({string.Join(", ", kinds)}); name the kind.",
            Assert.Throws<InvalidOperationException>(() => CodeCatalog.Find(code)).Message);
        Assert.Throws<InvalidOperationException>(() => CodeCatalog.Worded(code));
    }

    // Every spelling of several kinds today: a new code spelled like another kind's fails here, so its author decides
    // whether a bare Find(code) of it can be reached.
    [Fact]
    public void Only_these_codes_are_spelled_in_several_kinds() =>
        Assert.Equal(
            ["COMPLETED: LOOKUP_RUN_STATUS, SEARCH_RUN_STATUS", "CONFLICT: ASSUMPTION, COMPARISON_STATUS, EVIDENCE_DIRECTION", "DOCUMENT: EVIDENCE_GROUP, RETRIEVAL_ROUTE",
                "FAILED: LOOKUP_RUN_STATUS, PAGE_STATUS, SEARCH_RUN_STATUS", "GENDER: EVIDENCE_GROUP, NEWS_IDENTIFIER_KIND",
                "HIGH: EVIDENCE_STRENGTH, REVIEW_PRIORITY", "LOW: EVIDENCE_STRENGTH, REVIEW_PRIORITY", "MISSING: INPUT_PROBLEM, PUBLICATION_SOURCE",
                "NATIONALITY: EVIDENCE_GROUP, NEWS_IDENTIFIER_KIND", "NONE: EVIDENCE_STRENGTH, PAGE_CATEGORY, REVIEW_LEANING", "PAGE_NOT_READ: LOOKUP_INCOMPLETE, PAGE_OUTCOME", "PENDING: JOB_STATUS, PAGE_STATUS", "QUEUED: LOOKUP_RUN_STATUS, SEARCH_RUN_STATUS",
                "REVIEW: IDENTITY_DECISION, SCREENING_RESULT", "UNCERTAIN: AML_RELEVANCE, COMPARISON_STATUS"],
            CodeCatalog.All.Values.GroupBy(e => e.Code).Where(g => g.Count() > 1)
                .Select(g => $"{g.Key}: {string.Join(", ", g.Select(e => e.Kind).Order())}").Order());

    // The evidence score's 證據分數 table marks identity rows IDENTITY: its own entry, never another kind's code of the same spelling.
    [Fact]
    public void The_identity_marker_is_in_the_catalog_as_its_own_kind() =>
        Assert.Equal("SCORE_SUBJECT", CodeCatalog.Find(Aml.Core.Cases.Report.CaseReport.IdentityRows)?.Kind);

    [Fact]
    public void The_profile_conflict_note_is_named_for_the_list_document_not_a_conflict_with_the_customer()
    {
        var entry = CodeCatalog.Find("SCORE", Aml.Core.Cases.Scoring.ScoringRule.CappedProfileConflict)!;
        Assert.Equal("名單證件不一致註記", entry.Name);
        Assert.DoesNotContain("證件與客戶衝突", entry.Description, StringComparison.Ordinal);
        Assert.DoesNotContain("此衝突", entry.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_legal_stage_rule_is_in_the_catalog_and_nothing_else_is_of_its_kind()
    {
        var rules = typeof(StageBasis).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).Order().ToList();
        Assert.Equal(11, rules.Count);
        Assert.Equal(rules, CodeCatalog.All.Values.Where(e => e.Kind == "LEGAL_STAGE_BASIS").Select(e => e.Code).Order());
    }

    [Theory]
    [InlineData("CLASSIFIER_LLM", "STAGE_SECOND_LOOK_PATTERN")]
    [InlineData("CONFIRMED", "STAGE_SECOND_LOOK_OUTCOME")]
    [InlineData("NOT_CONFIRMED", "STAGE_SECOND_LOOK_OUTCOME")]
    [InlineData("NO_ANSWER", "STAGE_SECOND_LOOK_OUTCOME")]
    public void The_second_look_records_catalogued_patterns_and_outcomes(string code, string kind) =>
        Assert.Equal(kind, CodeCatalog.Find(code)?.Kind);

    [Fact]
    public void Every_entry_has_a_name_a_description_and_its_own_key() =>
        Assert.All(CodeCatalog.All, kv =>
        {
            Assert.Equal(kv.Key, (kv.Value.Kind, kv.Value.Code));
            Assert.False(string.IsNullOrWhiteSpace(kv.Value.Name) || string.IsNullOrWhiteSpace(kv.Value.Description), kv.Key.Code);
        });

}
