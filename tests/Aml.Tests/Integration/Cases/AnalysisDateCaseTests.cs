using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Services.Cases;

namespace Aml.Tests.Integration.Cases;

/// <summary>
/// The analysis date is the bank's local date (Analysis:TimeZone, default Asia/Taipei, UTC+8), not the UTC date
/// (identity-adjudication.md#real-dates; user, 2026-12-08: 「台北時間」). Invented customer 張文華, passport P00123456 (TW).
/// </summary>
[Integration(typeof(CaseService))]
public sealed class AnalysisDateCaseTests : ServiceTestBase
{
    private static readonly Document Passport = new("PASSPORT", "P00123456", "TW");

    private static CaseInput Input(PartialDate born, PartialDate? opened, PartialDate? death)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["張文華"], Gender.Male, born, ["TW"], Passport, null, null, null, [], []) { AccountOpenedOn = opened };
        var p = new SourceProfile(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [],
            Documents: [Passport], DateOfDeath: death);
        return new CaseInput(s, [new CandidateRow("張文華", new("1"), null, false)], new Dictionary<ProfileId, SourceProfile> { [new("1")] = p },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
    }

    // 2026-12-07T18:00Z is 2026-12-08 02:00 in Taipei: an account opened that day is not after the analysis date, so a death
    // before it is recorded and blocks the direct document match (row 2, PROBABLE_MATCH), never MATCH.
    [Fact]
    public async Task An_account_opened_on_the_local_day_keeps_death_before_account_opening()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero));
        await new CaseService(_cases, clock, TestDates.Taipei, "9.9.9-host", new ProfileLineage(FakeProfileExports.AsIs)).CreateAsync("s-local", new TriggerEventId("e-local"), Input(new PartialDate(1980, 5, 20), new PartialDate(2026, 12, 8), new PartialDate(2020, 1, 1)), ct, caseId: new CaseId("c-local"));

        var stored = (await _cases.GetAnalysisAsync(new CaseId("c-local"), 1, ct))!;
        var identity = Assert.Single(stored.Result.Hits).Identity;
        // The lineage records the version the host gave, the clock's local date as the analysis date.
        Assert.Equal((new DateOnly(2026, 12, 8), "9.9.9-host"), (stored.Lineage!.AsOf, stored.Lineage.AppVersion));
        Assert.Equal((IdentityDecision.ProbableMatch, (int?)Stage3Rows.UniqueIdentifier), (identity.Decision, identity.Stage3Row));
        Assert.Equal([ReasonCodes.UniqueIdentifierAgreement, ReasonCodes.DeathBeforeAccountOpening], identity.ReasonCodes);
        Assert.Null(identity.Findings);
    }

    // Taipei's midnight is 16:00Z: one second before it the analysis date is still 2026-12-07, and a customer born on
    // 8 December is 45 that day; at 16:00Z it is 2026-12-08, the birthday, and the customer is 46.
    [Theory]
    [InlineData(15, 59, 59, "2026-12-07", "1980-12-08（45 歲）")]
    [InlineData(16, 0, 0, "2026-12-08", "1980-12-08（46 歲）")]
    public async Task The_local_midnight_turns_the_analysis_date_and_the_age(int hour, int minute, int second, string asOf, string shown)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 7, hour, minute, second, TimeSpan.Zero));
        await new CaseService(_cases, clock, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs)).CreateAsync("s-midnight", new TriggerEventId("e-midnight"), Input(new PartialDate(1980, 12, 8), null, null), ct, caseId: new CaseId("c-midnight"));

        var stored = (await _cases.GetAnalysisAsync(new CaseId("c-midnight"), 1, ct))!;
        Assert.Equal(DateOnly.Parse(asOf, System.Globalization.CultureInfo.InvariantCulture), stored.Lineage!.AsOf);
        Assert.Equal(shown, Assert.Single(stored.Explanation!.Hits).Comparison[3].SubjectValue);
    }
}
