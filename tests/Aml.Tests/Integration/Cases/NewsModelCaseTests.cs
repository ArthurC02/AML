using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Aml.Services.Cases;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public class NewsModelCaseTests : ServiceTestBase
{
    private async Task<AnalysisRecord> Analyse(Dictionary<string, string> files, INewsModel? model, string key)
    {
        var ct = TestContext.Current.CancellationToken;
        var created = await TestCases.Service(_cases, TimeProvider.System, TestCases.Reading(TimeProvider.System, model)).CreateAsync("s-" + key, new TriggerEventId("e-" + key), TxtCaseReader.ReadFiles(files), ct, files);
        return (await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!;
    }

    [Theory]
    [InlineData("judgment", LegalStage.Convicted)]
    [InlineData("victim", LegalStage.Indicted)]
    [InlineData("relative", LegalStage.Indicted)]
    public async Task The_rules_read_the_stage_of_each_text(string key, LegalStage stage)
    {
        var ct = TestContext.Current.CancellationToken;
        var (files, input) = NewsCaseTexts.CaseWith(key);
        var created = await TestCases.Service(_cases, TimeProvider.System).CreateAsync($"s-{key}-rules", new TriggerEventId($"e-{key}-rules"), input, ct, files);
        var alert = Assert.Single((await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!.Result.Alerts);
        Assert.Equal(stage, Assert.Single(alert.Conditions).LegalStage);
    }

    [Theory]
    [InlineData("judgment", NewsPartyRole.Suspect, "Conviction", "Acquittal", "王大明", "Acquittal", "Conviction")]
    [InlineData("victim", NewsPartyRole.Victim, "", "Indictment,Conviction,Arrest", "王大明", "Indictment", "Conviction")]
    [InlineData("group", NewsPartyRole.Suspect, "Arrest,Referral", "Indictment,Conviction", null, "", "")]
    [InlineData("dismissed", NewsPartyRole.Suspect, "NonIndictment", "Conviction", null, "", "")]
    [InlineData("sentence", NewsPartyRole.Suspect, "Indictment,Conviction", "Acquittal", null, "", "")]
    [InlineData("acquitted", NewsPartyRole.Suspect, "Acquittal", "Conviction", null, "", "")]
    [InlineData("reversed", NewsPartyRole.Suspect, "Conviction,Acquittal", "", null, "", "")]
    [InlineData("wanted", NewsPartyRole.Suspect, "WantedNotice", "Indictment,Conviction", null, "", "")]
    [InlineData("relative", null, "", "Indictment,Conviction", "王大明", "Indictment", "Conviction")]
    public async Task The_trained_models_and_the_rules_read_the_same_case(string key, NewsPartyRole? party,
        string stated, string notStated, string? other, string otherStated, string otherNotStated)
    {
        var directory = Environment.GetEnvironmentVariable("AML_NEWS_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(directory), "AML_NEWS_MODELS is not set: the trained models are outside the repository");
        var ct = TestContext.Current.CancellationToken;
        var (files, input) = NewsCaseTexts.CaseWith(key);
        using var model = new OnnxNewsModel(directory!);
        async Task<AnalysisRecord> Run(INewsModel? m, string k) =>
            (await _cases.GetAnalysisAsync((await TestCases.Service(_cases, TimeProvider.System, TestCases.Reading(TimeProvider.System, m)).CreateAsync($"s-{key}-{k}", new TriggerEventId($"e-{key}-{k}"), input, ct, files)).CaseId, 1, ct))!;

        var rulesOnly = await Run(null, "rules");
        var withModels = await Run(model, "models");

        AssertSameCase(rulesOnly, withModels);
        var entities = Assert.Single(withModels.Explanation!.Alerts).NewsDigests[0].Model!.Entities;
        static string[] Steps(NewsModelEntity e) => [.. e.Events.Where(x => x.Certainty == NewsCertainty.Stated).Select(x => x.Type.ToString())];
        static string[] List(string csv) => csv.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(("林美玲", true), (entities[0].Name, entities[0].ProfileName));
        if (party is not null) Assert.Equal(party, entities[0].Party);
        Assert.Empty(List(stated).Except(Steps(entities[0])));
        Assert.Empty(List(notStated).Intersect(Steps(entities[0])));
        if (other is null) return;
        var second = Assert.Single(entities, e => e.Name == other);
        Assert.False(second.ProfileName);
        Assert.Empty(List(otherStated).Except(Steps(second)));
        Assert.Empty(List(otherNotStated).Intersect(Steps(second)));
    }

    private static string WithoutTheReadout(AnalysisRecord r) => JsonSerializer.Serialize(new
    {
        r.CaseResult,
        r.Result,
        Explanation = r.Explanation! with { Alerts = [.. r.Explanation.Alerts.Select(h => h with { NewsDigests = [.. h.NewsDigests.Select(d => d with { Model = null })] })] },
        Lineage = r.Lineage! with { NewsModelVersion = null },
    });

    private static void AssertSameCase(AnalysisRecord rulesOnly, AnalysisRecord withModels)
    {
        Assert.Null(Assert.Single(rulesOnly.Explanation!.Alerts).NewsDigests[0].Model);
        Assert.Null(rulesOnly.Lineage!.NewsModelVersion);
        Assert.Equal(WithoutTheReadout(rulesOnly), WithoutTheReadout(withModels));
    }

    [Fact]
    public async Task The_models_add_their_readout_and_change_nothing_else()
    {
        var files = GoldenCaseFiles.IndictedGc02();
        var model = new FakeNewsModel(new Dictionary<string, string> { ["林美玲"] = "PER-Suspect" }, ("林美玲", "起訴", "Conviction", 0.99f));

        var rulesOnly = await Analyse(files, null, "rules");
        var withModels = await Analyse(files, model, "models");

        AssertSameCase(rulesOnly, withModels);
        var alert = Assert.Single(withModels.Result.Alerts);
        Assert.Equal(LegalStage.Indicted, Assert.Single(alert.Conditions).LegalStage);
        var entity = Assert.Single(Assert.Single(withModels.Explanation!.Alerts).NewsDigests[0].Model!.Entities);
        Assert.Equal(("林美玲", true, NewsEventType.Conviction), (entity.Name, entity.ProfileName, Assert.Single(entity.Events).Type));
        Assert.Equal("ner:test ev:test", withModels.Lineage!.NewsModelVersion);
    }

    [Fact]
    public async Task The_trained_models_read_the_profile_persons_step_and_leave_the_case_as_it_is()
    {
        var directory = Environment.GetEnvironmentVariable("AML_NEWS_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(directory), "AML_NEWS_MODELS is not set: the trained models are outside the repository");
        var files = GoldenCaseFiles.IndictedGc02();
        using var model = new OnnxNewsModel(directory!);

        var rulesOnly = await Analyse(files, null, "rules");
        var withModels = await Analyse(files, model, "models");

        AssertSameCase(rulesOnly, withModels);
        Assert.Equal(LegalStage.Indicted, Assert.Single(Assert.Single(withModels.Result.Alerts).Conditions).LegalStage);
        var readout = Assert.Single(withModels.Explanation!.Alerts).NewsDigests[0].Model!;
        var first = readout.Entities[0];
        Assert.Equal(("林美玲", true, false, NewsPartyRole.Suspect), (first.Name, first.ProfileName, first.Organisation, first.Party));
        Assert.Contains(first.Events, e => e is { Type: NewsEventType.Indictment, Certainty: NewsCertainty.Stated });
        Assert.DoesNotContain(first.Events, e => e.Type is NewsEventType.Conviction or NewsEventType.Acquittal);
        Assert.Matches(@"^ner:[0-9a-f]{12}\S* ev:[0-9a-f]{12}", withModels.Lineage!.NewsModelVersion);
        Assert.Equal(readout.Version, withModels.Lineage.NewsModelVersion);
    }
}
