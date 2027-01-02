using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Tests.Unit.Cases;

internal static class ScreenedPair
{
    public static readonly SourceCategory Pep = new("Politically Exposed Person", "Minister");
    public static readonly SourceCategory Spouse = new("Relative or Close Associate (RCA)", "Spouse");

    public static ScreenedSubject Subject(params string[] nationality) =>
        nationality is [] ? PairInputs.Customer() : PairInputs.Customer() with { Nationalities = nationality };

    public static SourceProfile Profile(string category, string? sub = null, OfficialListEntry? list = null) =>
        PairInputs.Listed() with { Categories = [new SourceCategory(category, sub)], OfficialList = list };

    public static SourceProfile ForeignProfile(params SourceCategory[] categories) =>
        PairInputs.Listed() with { Citizenship = ["VN"], Categories = categories };

    public static ListFlags Flags(FlagValue pep = FlagValue.Missing, FlagValue blacklist = FlagValue.Missing,
        FlagValue adverse = FlagValue.Missing, FlagValue rca = FlagValue.Missing) => new(pep, blacklist, adverse, rca);

    public static CaseInput Input(ScreenedSubject subject, SourceProfile profile, params NewsItem[] news)
    {
        var id = profile.ProfileKey.Id;
        var attached = new Dictionary<ProfileId, IReadOnlyList<NewsItem>>();
        if (news.Length > 0) attached[id] = news;
        return new(subject, [new CandidateRow(subject.Names[0], id, null)], new Dictionary<ProfileId, SourceProfile> { [id] = profile }, attached, []);
    }

    public static Alert Analyze(SourceProfile p, ListFlags? flags = null, DateOnly? asOf = null) =>
        CaseAnalyzer.Analyze(new CaseInput(Subject(), [new CandidateRow("張文華", new("1"), null, flags)],
            new Dictionary<ProfileId, SourceProfile> { [new("1")] = p }, new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []), asOf ?? TestDates.AsOf).Alerts[0];

    public static IdentityResult Identity(IdentityDecision decision = IdentityDecision.Review, int? row = null) => IdentityResults.Of(decision, row);

    public static SourceCondition Condition(ListType type, ConditionStatus status = ConditionStatus.Hit, AmlRelevance? relevance = null) =>
        new(type, status, ConditionBasis.CategoryMapping, [], LegalStage.Unknown, relevance, []);

    public static Alert Alert(ScreeningAssessment result, IdentityDecision identity = IdentityDecision.Review, params string[] reasons) =>
        new(Profile("Special Interest Person (SIP)", "Fraud"), 1, [], Identity(identity), result, null, reasons, Leaning.None, new DispositionRecommendation(null, [], []));
}
