using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization;
using Aml.Services.Cases;
using Aml.Services.PublicTextReading.Stages;
using Dapper;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class NameFrequencyLineageTests : ServiceTestBase
{
    private static CaseInput Input(bool profileBirthDate = true)
    {
        var born = new PartialDate(1980, 5, 20);
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["阮彥澄"], Gender.Male, born, ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["阮彥澄"], profileBirthDate ? [born] : [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        return new CaseInput(s, [new CandidateRow("阮彥澄", new("1"), null)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
    }

    [Theory]
    [InlineData(null, "DIRECT_NAME_BIRTH_MATCH", 100)]
    [InlineData(40, "COMMON_NAME_NO_DIRECT_MATCH", 40)]
    public async Task The_numbers_in_force_decide_and_are_stored_in_the_lineage(int? limit, string code, int stored)
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await Service(limit).CreateAsync("s", new TriggerEventId($"evt-{limit}"), Input(), ct);

        var record = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!;
        var identity = Assert.Single(record.Result.Alerts).Identity;
        Assert.Equal(limit is null ? (IdentityDecision.Match, code) : (IdentityDecision.ProbableMatch, "CONSISTENT_AT_AVAILABLE_PRECISION"),
            (identity.Decision, identity.ReasonCodes[0]));
        Assert.DoesNotContain("FS_WEIGHT_MATCH", identity.ReasonCodes);
        Assert.Equal([new NameFrequencyUse("TW", "tw-name-statistics.txt", 5, stored)], record.Lineage!.NameFrequency);

        await using var db = await _db.OpenAsync(ct);
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM alert_reason WHERE case_id = @caseId AND reason_code = @code", new { caseId = c.CaseId.ToString(), code }));
        var note = string.Create(CultureInfo.InvariantCulture, $"依 TW 姓名統計，讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 4,094 人計），估計同名同姓 43.2 人，上限 {stored}");
        Assert.Equal(note, Assert.Single(record.Result.Alerts).Identity.Evidence[EvidenceGroup.Name].Note);

        var common = $"姓名常見，不以姓名與出生日期直接認定：{note}（COMMON_NAME_NO_DIRECT_MATCH）。";
        Assert.Equal(limit is not null, Assert.Single(record.Explanation!.Alerts).Summary.AgreementsAndDifferences.Contains(common, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(40, false)]
    public async Task What_would_change_the_decision_is_asked_under_the_numbers_in_force(int? limit, bool wouldMatch)
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await Service(limit).CreateAsync("s", new TriggerEventId($"evt-nodob-{limit}"), Input(profileBirthDate: false), ct);

        var alert = Assert.Single((await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!.Explanation!.Alerts);
        Assert.Equal(wouldMatch, alert.WouldChangeIf.Any(w => w is { Field: EvidenceGroup.DateOfBirth, Assumption: Assumption.Agree, Decision: IdentityDecision.Match }
            && w.ReasonCode == DirectNameBirthMatch.Reason));
    }

    private CaseService Service(int? limit)
    {
        var rules = limit is { } l
            ? IdentityRules.Default with { NameFrequency = NameFrequencyPolicy.Default.With(CountryCode.Taiwan, new NameFrequencySettings(5, l)) } : IdentityRules.Default;
        return TestCases.Service(_cases, TimeProvider.System, new CaseReading(new InProcessNewsStageReadings(new([], TimeProvider.System)), rules));
    }
}
