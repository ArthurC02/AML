using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Services.Cases;
using Aml.Tests.Synthetic;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class SyntheticCaseServiceTests : ServiceTestBase
{
    [Fact]
    public async Task Imported_synthetic_cases_store_what_the_measurement_computed()
    {
        var ct = TestContext.Current.CancellationToken;
        var asOf = SyntheticAssumptions.Default.AsOf;
        var clock = new ManualTimeProvider(new DateTimeOffset(asOf.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
        var service = new CaseService(_cases, clock, TestDates.Taipei, new ProfileLineage(new ProfileExportReader(), "test", _lists), TestCases.Reading(clock));
        var all = SyntheticCaseGenerator.Generate();
        var chosen = all.GroupBy(c => c.Candidates[0].Kind).SelectMany(g => g.Where(c => c.Html).Take(1).Append(g.First(c => !c.Html))).ToList();
        var measured = SyntheticMeasure.Run(chosen, asOf);
        Assert.Equal(14, chosen.Count);

        foreach (var c in chosen)
        {
            var created = await service.CreateAsync("syn-" + c.Id, new TriggerEventId("evt-" + c.Id), TxtCaseReader.ReadFiles(c.Files), ct, c.Files);
            var detail = (await _storedCases.GetDetailAsync(created.CaseId, ct))!;
            var stored = detail.Effective!.Result.Alerts.Select(h => (h.Profile.ProfileKey.ToString(), h.Identity.Decision, h.PairResult, string.Join(",", h.Conditions.Select(x => $"{x.Type}:{x.Status}:{x.LegalStage}"))));
            var expected = measured.Where(o => o.Case == c).Select(o => (o.Truth.ProfileKey, o.Alert!.Identity.Decision, o.Alert.PairResult, string.Join(",", o.Alert.Conditions.Select(x => $"{x.Type}:{x.Status}:{x.LegalStage}"))));
            Assert.Equal(expected, stored);
        }
    }
}
