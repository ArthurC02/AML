using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public class StageModelCaseTests : ServiceTestBase
{
    private static CaseInput Input(string shape)
    {
        var files = GoldenCaseFiles.Read("GC-02");
        const string News = "新聞資訊_90000021.txt";
        files[News] = files[News].Replace("檢方已分案偵辦。", "檢方已起訴林美玲。", StringComparison.Ordinal);
        var one = TxtCaseReader.ReadFiles(files);
        var (id, news) = Assert.Single(one.NewsByProfileId);
        if (shape == "items")
            return one with { NewsByProfileId = new Dictionary<ProfileId, IReadOnlyList<NewsItem>> { [id] = [.. news, news[0] with { Text = news[0].Text + "\n另案亦遭起訴。" }] } };
        ProfileId[] ids = [id, new(id + "1"), new(id + "2")];
        return one with
        {
            Rows = [.. one.Rows.Where(r => r.ProfileId != id), .. ids.SelectMany(i => one.Rows.Where(r => r.ProfileId == id).Select(r => r with { ProfileId = i }))],
            Profiles = ids.ToDictionary(i => i, i => one.Profiles[id] with { ProfileKey = ProfileKey.Of("DJ:" + i) }),
            NewsByProfileId = shape == "none" ? new Dictionary<ProfileId, IReadOnlyList<NewsItem>>()
                : ids.ToDictionary(i => i, _ => news),
        };
    }

    private static FakeStageReader Script(string script)
    {
        var steps = new Queue<string>(script.Split(','));
        return FakeStageReader.Llm(_ => steps.Dequeue() switch
        {
            "C" => Task.FromResult<StageAnswer?>(new(LegalStage.Convicted)),
            "N" => Task.FromResult<StageAnswer?>(null),
            "E" => throw new HttpRequestException("refused"),
            _ => throw new InvalidDataException("unreadable"),
        });
    }

    [Theory]
    [InlineData("none", "", "", "")]
    [InlineData("items", "C,C", "60,60", "")]
    [InlineData("three", "C,N,C", "60,60,60", "no answer")]
    [InlineData("three", "E,U,C", "60,60,60", "HttpRequestException,InvalidDataException")]
    public async Task Each_text_of_each_Profile_is_one_call_and_a_missing_answer_stays_with_its_alert(string shape, string script, string limits, string failures)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new ManualTimeProvider(T0);
        var missing = new List<string>();
        var llm = Script(script);
        var models = new StageModels([new FakeStageReader("classifier", LegalStage.Indicted), llm], clock, (_, failure, _) => missing.Add(failure));

        await TestCases.Service(_cases, clock, TestCases.Reading(new InProcessNewsStageReadings(models)))
            .CreateAsync("s-one", new TriggerEventId("e-one"), Input(shape), ct, caseId: new CaseId("c-one"));

        Assert.Equal((limits, failures), (string.Join(',', llm.Calls.Select(c => c.Timeout.TotalSeconds)), string.Join(',', missing)));
        var alerts = (await _cases.GetAnalysisAsync(new CaseId("c-one"), 1, ct))!.Result.Alerts;
        Assert.Equal(missing.Count, alerts.Count(h => h.Conditions.Any(c => c.ReasonCodes.Contains(StageVote.ReaderNoAnswer))));
    }
}
