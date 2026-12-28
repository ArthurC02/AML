using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.Report;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

internal static class ReviewedCase
{
    public static readonly PartialDate Born = new(1980, 5, 20);
    public static readonly PartyIdentification Passport = new("PASSPORT", "P12345678", "TW");
    private static readonly SourceCategory Fraud = new("Special Interest Person (SIP)", "Fraud");

    public static ScreenedSubject Customer(PartyIdentification? identification = null) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, Born, ["TW"], identification, null, null, null, [], []);

    public static SourceProfile Listed(int number, params PartialDate[] born) =>
        new(ProfileKey.Of($"DJ:{number}"), Gender.Male, ["張文華"], born, ["TW"], [], [Fraud], [], [], [], null, [], []);

    public static CaseInput Input(ScreenedSubject subject, params SourceProfile[] profiles) => new(subject,
        [.. profiles.Select(p => new CandidateRow(subject.Names[0], p.ProfileKey.Id, null))], profiles.ToDictionary(p => p.ProfileKey.Id), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);

    public static CaseReport Report(CaseInput input, Func<CaseAnalysis, CaseAnalysis>? after = null)
    {
        var analysed = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        var analysis = after is null ? analysed : after(analysed);
        return CaseReport.Of(ReportedCase.Record(), CaseRevisions.First(analysis, ExplanationBuilder.Build(input, analysis)));
    }

    public static string? Said(this CandidatePage page, string number) => page.Blocks.SelectMany(block => block.Answers).Single(answer => answer.Number == number).Answer;

    public static string? Said(this ReviewBlock block, string number) => block.Answers.Single(answer => answer.Number == number).Answer;
}
