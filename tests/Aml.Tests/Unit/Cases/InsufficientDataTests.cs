using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>docs/domain/screening-and-sources.md#insufficient-data-of-a-review. Invented persons.</summary>
[Unit(typeof(AssessmentPolicy), typeof(ExplanationBuilder))]
public class InsufficientDataTests
{
    private static readonly Document Passport = new("PASSPORT", "P12345678", "TW");
    private static readonly PartialDate Born = new(1980, 5, 20);

    private static readonly ScreenedSubject Complete =
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, Born, ["TW"], Passport, null, null, null, [], []);

    // Gender and nationality agree with the customer's and settle nothing.
    private static readonly SourceProfile Listed =
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static readonly SourceProfile ListedWithBirthDate = Listed with { DatesOfBirth = [Born] };
    private static readonly SourceProfile ListedWithDocument = Listed with { Documents = [Passport] };

    private static (ScreenedSubject Subject, SourceProfile Profile) Pair(string input) => input switch
    {
        "complete" => (Complete, Listed),
        "birth date" => (Complete with { DateOfBirth = null }, ListedWithBirthDate),
        "birth date, on neither side" => (Complete with { DateOfBirth = null }, Listed),
        "birth date, a default date on the record" => (Complete with { DateOfBirth = null }, Listed with { DatesOfBirth = [new PartialDate(1900, 1, 1)] }),
        "document" => (Complete with { Document = null }, ListedWithDocument),
        "document, a placeholder number" => (Complete with { Document = Passport with { Number = "無" } }, ListedWithDocument),
        "document, on neither side" => (Complete with { Document = null }, Listed),
        "document, a placeholder on the record" => (Complete with { Document = null }, Listed with { Documents = [Passport with { Number = "無" }] }),
        "gender" => (Complete with { Gender = null }, Listed),
        "gender, on neither side" => (Complete with { Gender = null }, Listed with { Gender = null }),
        "nationality" => (Complete with { Nationalities = [] }, Listed),
        "nationality, on neither side" => (Complete with { Nationalities = [] }, Listed with { Citizenship = [] }),
        "all four" => (Complete with { DateOfBirth = null, Document = null, Gender = null, Nationalities = [] }, ListedWithBirthDate with { Documents = [Passport] }),
        "birth date and gender, the record without a birth date" => (Complete with { DateOfBirth = null, Gender = null }, Listed),
        "birth date, leaning toward MATCH" => (Complete with { DateOfBirth = null }, ListedWithBirthDate with { Names = ["張文"], Documents = [Passport] }),
        "birth date, MATCH by document" => (Complete with { DateOfBirth = null }, ListedWithBirthDate with { Documents = [Passport] }),
        "birth date, NO_MATCH by gender" => (Complete with { DateOfBirth = null }, ListedWithBirthDate with { Gender = Gender.Female }),
        "birth date, legal person" => (Complete with { DateOfBirth = null, PartyType = "法人" }, ListedWithBirthDate),
        "birth date, sole proprietor" => (Complete with { DateOfBirth = null, PartyType = "Natural Person (sole proprietor)" }, ListedWithBirthDate),
        "birth date, organisation record" => (Complete with { DateOfBirth = null }, ListedWithBirthDate with { RecordType = "Entity" }),
        _ => throw new ArgumentOutOfRangeException(nameof(input), input, null),
    };

    // The input names what the customer lacks; the record holds it unless said otherwise.
    [Theory]
    [InlineData("complete", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("birth date", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, true)]
    [InlineData("birth date", ConditionStatus.Unknown, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, true)]
    [InlineData("birth date", ConditionStatus.NotHit, ScreeningAssessment.NotApplicable, null, Leaning.None, false)]
    [InlineData("birth date, on neither side", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("birth date, a default date on the record", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("document", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, true)]
    [InlineData("document, a placeholder number", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, true)]
    [InlineData("document, on neither side", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("document, a placeholder on the record", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("gender", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, true)]
    [InlineData("gender, on neither side", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("nationality", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, true)]
    [InlineData("nationality, on neither side", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("birth date, leaning toward MATCH", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.High, Leaning.TowardMatch, true)]
    [InlineData("birth date, MATCH by document", ConditionStatus.Unknown, ScreeningAssessment.Review, ReviewPriority.High, Leaning.None, false)]
    [InlineData("birth date, NO_MATCH by gender", ConditionStatus.Hit, ScreeningAssessment.NoHit, null, Leaning.None, false)]
    [InlineData("birth date, legal person", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("birth date, sole proprietor", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    [InlineData("birth date, organisation record", ConditionStatus.Hit, ScreeningAssessment.Review, ReviewPriority.Low, Leaning.None, false)]
    public void An_open_REVIEW_of_a_person_says_that_the_subject_lacks_a_key_field_the_record_holds(string input, ConditionStatus status, ScreeningAssessment result,
        ReviewPriority? priority, Leaning leaning, bool told)
    {
        var (s, p) = Pair(input);
        var pair = AssessmentPolicy.Assess([new(ListType.Pep, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, null, SourceConditions.PolicyVersion, [])],
            IdentityDecisionPolicy.Decide(s, p, []));

        Assert.Equal((result, priority, leaning), (pair.Result, pair.Priority, pair.Leaning));
        Assert.Equal(told, pair.ReasonCodes.Contains("SUBJECT_KEY_DATA_MISSING"));
    }

    [Fact]
    public void Filling_in_the_field_is_a_change_of_the_pairs_reasons()
    {
        static CaseAnalysis Analyzed(string input) => CaseAnalyzer.Analyze(Case(input), new DateOnly(2026, 12, 22));

        var change = Assert.Single(RevisionChanges.Compare(RevisionChanges.Snapshot(Analyzed("gender")), RevisionChanges.Snapshot(Analyzed("complete")), []));

        Assert.Equal(PairChangeKind.ReasonsChanged, change.Kind);
        Assert.Contains("SUBJECT_KEY_DATA_MISSING", change.From, StringComparison.Ordinal);
        Assert.DoesNotContain("SUBJECT_KEY_DATA_MISSING", change.To, StringComparison.Ordinal);
    }

    private static CaseInput Case(string input)
    {
        var (s, p) = Pair(input);
        return new(s, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
    }

    [Theory]
    [InlineData("complete", null)]
    [InlineData("birth date, on neither side", null)]
    [InlineData("birth date", "出生日期")]
    [InlineData("birth date and gender, the record without a birth date", "性別")]
    [InlineData("all four", "出生日期、證件、性別、國籍")]
    public void The_summary_names_the_missing_fields_the_record_holds(string input, string? fields)
    {
        var @case = Case(input);
        var summary = Assert.Single(ExplanationBuilder.Build(@case, CaseAnalyzer.Analyze(@case, new DateOnly(2026, 12, 22))).Hits).Summary;

        if (fields is null) Assert.DoesNotContain("資料不足", summary.KeyEvidenceOrGaps + summary.Conclusion, StringComparison.Ordinal);
        else
        {
            Assert.EndsWith($"資料不足（SUBJECT_KEY_DATA_MISSING）：受檢對象的{fields}未提供或無法使用，而名單有可比對的值；缺資料不表示是或不是同一人。", summary.KeyEvidenceOrGaps, StringComparison.Ordinal);
            Assert.Contains("資料不足（SUBJECT_KEY_DATA_MISSING）", summary.Conclusion, StringComparison.Ordinal);
        }
    }
}
