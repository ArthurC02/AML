using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Digest;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class UnresolvedQuoteCaseTests : ServiceTestBase
{
    private const string News = "檢方調查張文華。他遭逮捕並以１０萬元交保。";

    [Fact]
    public async Task A_stored_Case_gives_the_same_groups_and_quotes_each_of_two_files_as_written()
    {
        var ct = TestContext.Current.CancellationToken;
        var files = Case("張文華", tableRows: ["701"]);
        files[FileName("701")] = Profile("701", ["張文華"], []);
        files["新聞資訊_701.txt"] = files["新聞資訊1_701.txt"] = News;
        var service = TestCases.Service(_cases, new ManualTimeProvider(T0));

        var created = await service.CreateAsync("s-quote", new TriggerEventId("e-quote"), TxtCaseReader.ReadFiles(files), ct, files);

        var digests = Assert.Single((await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!.Explanation.Alerts).NewsDigests;
        Assert.Equal(2, digests.Select(d => d.SourceRef).Distinct().Count());
        Assert.All(digests, digest =>
        {
            var quote = Assert.Single(UnresolvedQuote.In(digest.Events, News));
            Assert.Equal([1, 2], quote.Rows);
            Assert.Equal(new SourcePlace("他遭逮捕並以１０萬元交保", 8, 20), quote.Place);
            Assert.EndsWith($"「他遭逮捕並以１０萬元交保」[{digest.SourceRef}]。", digest.Summary[^1], StringComparison.Ordinal);
        });
    }
}
