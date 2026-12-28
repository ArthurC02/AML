using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Unit.Cases;

internal static class ScreenedPair
{
    public static readonly SourceCategory Pep = new("Politically Exposed Person", "Minister");
    public static readonly SourceCategory Spouse = new("Relative or Close Associate (RCA)", "Spouse");

    public static ScreenedSubject Subject(params string[] nationality) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), nationality.Length == 0 ? ["TW"] : nationality,
            null, null, null, null, [], []);

    public static SourceProfile Profile(string category, string? sub = null, OfficialListEntry? list = null) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory(category, sub)], [], [], [], list, [], []);

    public static SourceProfile ForeignProfile(params SourceCategory[] categories) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["VN"], [], categories, [], [], [], null, [], []);

    public static ListFlags Flags(FlagValue pep = FlagValue.Missing, FlagValue blacklist = FlagValue.Missing,
        FlagValue adverse = FlagValue.Missing, FlagValue rca = FlagValue.Missing) => new(pep, blacklist, adverse, rca);

    public static CaseInput Input(ScreenedSubject subject, SourceProfile profile, params NewsItem[] news)
    {
        var id = profile.ProfileKey.Id;
        var attached = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>();
        if (news.Length > 0) attached[id] = news;
        return new(subject, [new CandidateRow(subject.Names[0], id, null)], new Dictionary<ProfileId, SourceProfile> { [id] = profile }, attached, []);
    }

    public static AlertResult Analyze(SourceProfile p, ListFlags? flags = null, DateOnly? asOf = null) =>
        CaseAnalyzer.Analyze(new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null, flags)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []), asOf ?? TestDates.AsOf).Alerts[0];

    public static IdentityResult Identity(IdentityDecision decision = IdentityDecision.Review, int? row = null) => IdentityResults.Of(decision, row);

    public static SourceCondition Condition(ListType type, ConditionStatus status = ConditionStatus.Hit, AmlRelevance? relevance = null) =>
        new(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, relevance, []);
}
