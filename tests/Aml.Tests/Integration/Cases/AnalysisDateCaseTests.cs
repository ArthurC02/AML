using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Services.Cases;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class AnalysisDateCaseTests : ServiceTestBase
{
    private static readonly PartyIdentification Passport = new("PASSPORT", "P00123456", "TW");

    private static CaseInput Input(PartialDate born, PartialDate? opened, PartialDate? death)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, born, ["TW"], Passport, null, null, null, [], []) { AccountOpenedOn = opened };
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            Identifications: [Passport], DateOfDeath: death);
        return new CaseInput(s, [new CandidateRow("張文華", new("1"), null)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
    }

    [Fact]
    public async Task An_account_opened_on_the_local_day_keeps_death_before_account_opening()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero));
        await new CaseService(_cases, clock, TestDates.Taipei, new ProfileLineage(FakeProfileExports.AsIs, "9.9.9-host"), TestCases.Reading(clock), CaseWorkflow.OnRequestOnly).CreateAsync("s-local", new TriggerEventId("e-local"), Input(new PartialDate(1980, 5, 20), new PartialDate(2026, 12, 8), new PartialDate(2020, 1, 1)), ct, caseId: new CaseId("c-local"));

        var stored = (await _cases.GetAnalysisAsync(new CaseId("c-local"), 1, ct))!;
        var identity = Assert.Single(stored.Result.Alerts).Identity;
        Assert.Equal((new DateOnly(2026, 12, 8), "9.9.9-host"), (stored.Lineage!.AsOf, stored.Lineage.AppVersion));
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier), (identity.Decision, identity.Stage3Row));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.DeathBeforeAccountOpening], identity.ReasonCodes);
        Assert.Null(identity.Findings);
    }

    [Theory]
    [InlineData(15, 59, 59, "2026-12-07", "1980-12-08（45 歲）")]
    [InlineData(16, 0, 0, "2026-12-08", "1980-12-08（46 歲）")]
    public async Task The_local_midnight_turns_the_analysis_date_and_the_age(int hour, int minute, int second, string asOf, string shown)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, hour, minute, second, TimeSpan.Zero));
        await TestCases.Service(_cases, clock).CreateAsync("s-midnight", new TriggerEventId("e-midnight"), Input(new PartialDate(1980, 12, 8), null, null), ct, caseId: new CaseId("c-midnight"));

        var stored = (await _cases.GetAnalysisAsync(new CaseId("c-midnight"), 1, ct))!;
        Assert.Equal(DateOnly.Parse(asOf, System.Globalization.CultureInfo.InvariantCulture), stored.Lineage!.AsOf);
        Assert.Equal(shown, Assert.Single(stored.Explanation!.Alerts).Comparison[3].SubjectValue);
    }
}
