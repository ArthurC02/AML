using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Integration.Cases;

internal static class AttachedNewsCase
{
    public const string Name = "張文華";
    public const string Indicts = "檢方今日起訴張文華。";

    public static CaseInput Input(params string[] news)
    {
        var customer = new ScreenedSubject(SubjectRole.Customer, null, [Name], Gender.Male, null, ["TW"], null, null, null, null, [], []);
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, [Name], [], ["TW"], [], [new("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        return new(customer, [new(Name, new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = profile },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [new("1")] = [.. news.Select(t => new NewsItem(new("1"), null, "", null, new PartialDate(2026, 5, 20), t))] }, []);
    }
}
