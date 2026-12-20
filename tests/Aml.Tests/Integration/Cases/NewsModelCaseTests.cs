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

/// <summary>
/// The news models and the rest of the system on one Case, end to end through the service and the store
/// (watchlist-and-adverse-information.md#news-models, docs/decisions.md#sources-and-list-types). What the system has to give is the decision on one known
/// Profile person and its explanation; the models only restate the news beside the rules. So a Case analysed with the
/// models must differ from the same Case without them in the models' own readout and nothing else.
/// </summary>
[Integration(typeof(CaseService))]
public class NewsModelCaseTests : ServiceTestBase
{
    private const string News = "新聞資訊_90000021.txt";

    // GC-02 with the news saying the Profile person was indicted (as AUG-02-05).
    private static Dictionary<string, string> IndictedCase()
    {
        var files = GoldenCaseFiles.Read("GC-02");
        Assert.Contains("檢方已分案偵辦。", files[News], StringComparison.Ordinal);
        files[News] = files[News].Replace("檢方已分案偵辦。", "檢方已起訴林美玲。", StringComparison.Ordinal);
        return files;
    }

    private async Task<AnalysisRecord> Analyse(Dictionary<string, string> files, INewsModel? model, string key)
    {
        var ct = TestContext.Current.CancellationToken;
        var created = await new CaseService(_cases, TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), newsModel: model).CreateAsync("s-" + key, new TriggerEventId("e-" + key), TxtCaseReader.ReadFiles(files), ct, files);
        return (await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!;
    }

    private const string Judgment = """
        臺灣臺北地方法院刑事判決
        被　　告　林美玲
        被　　告　王大明
        上列被告因詐欺案件，經檢察官提起公訴，本院判決如下：
        主　文
        林美玲犯詐欺取財罪，處有期徒刑一年。
        王大明無罪。
        理　由
        被告林美玲向被害人佯稱投資獲利，致被害人陷於錯誤而匯款。被告王大明被訴部分，不能證明其犯罪。
        """;

    /// <summary>Made-up news of nine kinds about GC-02's Profile person (the stage reader tests read the same texts).</summary>
    internal static readonly Dictionary<string, string> Texts = new()
    {
        // A judgment with two defendants: the Profile person is convicted, the co-defendant acquitted.
        ["judgment"] = Judgment,
        // The Profile person is the victim of someone else's indicted fraud: no step is theirs.
        ["victim"] = "王大明涉嫌以假投資詐騙，檢方已起訴王大明。被害人林美玲表示遭騙新臺幣一百萬元。",
        // One name stands for a group: the arrest and the referral are the Profile person's too.
        ["group"] = "警方昨日逮捕林美玲等3人，全案依詐欺罪嫌移送臺北地檢署偵辦。",
        // The prosecutor decided not to indict.
        ["dismissed"] = "林美玲涉嫌詐欺一案，檢察官偵查後認罪嫌不足，對林美玲為不起訴處分。",
        // A report's own wording of a judgment, and a reversal on appeal.
        ["sentence"] = "林美玲因詐欺遭檢方起訴，臺北地院判林美玲有期徒刑二年。",
        ["acquitted"] = "林美玲被訴詐欺一案，臺北地院審理後判林美玲無罪。",
        ["reversed"] = "林美玲一審遭判處有期徒刑二年，二審改判無罪。",
        // Wanted, with no judicial step told.
        ["wanted"] = "林美玲涉嫌詐欺，棄保潛逃，臺北地檢署已對林美玲發布通緝。",
        // The husband is indicted, not the Profile person.
        ["relative"] = "林美玲的丈夫王大明涉嫌詐欺，王大明遭檢方起訴。",
    };

    /// <summary>GC-02's Case with one of <see cref="Texts"/> as its attached news.</summary>
    internal static (Dictionary<string, string> Files, Core.Cases.CaseInput Input) CaseWith(string key)
    {
        var files = IndictedCase();
        var read = TxtCaseReader.ReadFiles(files);
        return (files, read with { NewsByProfileId = read.NewsByProfileId.ToDictionary(n => n.Key, n => (IReadOnlyList<Core.PartiesAndLists.Profiles.NewsItem>)[.. n.Value.Select(v => v with { Text = Texts[key].ReplaceLineEndings("\n") })]) });
    }

    /// <summary>
    /// The rules' stage of each text, without any model (watchlist-and-adverse-information.md#stage-from-attached-news).
    /// The news models never change it (the theory below checks the whole Case is the same with them).
    /// </summary>
    [Theory]
    [InlineData("judgment", LegalStage.Convicted)]
    // "a relative, a victim or witness and another person's clause are read as the rest of the text … So a Profile person who
    // is only the victim, or only a relative, of someone the text says was indicted reads INDICTED by the rules alone":
    // the over-reading only the stage models' vote can stop.
    [InlineData("victim", LegalStage.Indicted)]
    [InlineData("group", LegalStage.Alleged)]
    [InlineData("dismissed", LegalStage.Dismissed)]
    [InlineData("sentence", LegalStage.Convicted)]
    [InlineData("acquitted", LegalStage.Acquitted)]
    [InlineData("reversed", LegalStage.Acquitted)]
    // "通緝 in a report is no stage".
    [InlineData("wanted", LegalStage.Unknown)]
    [InlineData("relative", LegalStage.Indicted)]
    public async Task The_rules_read_the_stage_of_each_text(string key, LegalStage stage)
    {
        var ct = TestContext.Current.CancellationToken;
        var (files, input) = CaseWith(key);
        var created = await new CaseService(_cases, TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs)).CreateAsync($"s-{key}-rules", new TriggerEventId($"e-{key}-rules"), input, ct, files);
        var hit = Assert.Single((await _cases.GetAnalysisAsync(created.CaseId, 1, ct))!.Result.Hits);
        Assert.Equal(stage, Assert.Single(hit.Conditions).LegalStage);
    }

    /// <summary>
    /// The same texts read by the trained models (AML_NEWS_MODELS; skipped without it). The expectations are what the
    /// reviewer of a Case on this Profile person needs, not what the models happen to give: nobody else's step is the
    /// person's, and in every row the Case itself stays as it is without the models.
    /// </summary>
    [Theory]
    [InlineData("judgment", NewsParty.Suspect, "Conviction", "Acquittal", "王大明", "Acquittal", "Conviction")]
    [InlineData("victim", NewsParty.Victim, "", "Indictment,Conviction,Arrest", "王大明", "Indictment", "Conviction")]
    [InlineData("group", NewsParty.Suspect, "Arrest,Referral", "Indictment,Conviction", null, "", "")]
    [InlineData("dismissed", NewsParty.Suspect, "NonIndictment", "Conviction", null, "", "")]
    [InlineData("sentence", NewsParty.Suspect, "Indictment,Conviction", "Acquittal", null, "", "")]
    [InlineData("acquitted", NewsParty.Suspect, "Acquittal", "Conviction", null, "", "")]
    [InlineData("reversed", NewsParty.Suspect, "Conviction,Acquittal", "", null, "", "")]
    // The models state the wanted notice.
    [InlineData("wanted", NewsParty.Suspect, "WantedNotice", "Indictment,Conviction", null, "", "")]
    [InlineData("relative", null, "", "Indictment,Conviction", "王大明", "Indictment", "Conviction")]
    public async Task The_trained_models_and_the_rules_read_the_same_case(string key, NewsParty? party,
        string stated, string notStated, string? other, string otherStated, string otherNotStated)
    {
        var directory = Environment.GetEnvironmentVariable("AML_NEWS_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(directory), "AML_NEWS_MODELS is not set: the trained models are outside the repository");
        var ct = TestContext.Current.CancellationToken;
        var (files, input) = CaseWith(key);
        using var model = new OnnxNewsModel(directory!);
        async Task<AnalysisRecord> Run(INewsModel? m, string k) =>
            (await _cases.GetAnalysisAsync((await new CaseService(_cases, TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(FakeProfileExports.AsIs), newsModel: m).CreateAsync($"s-{key}-{k}", new TriggerEventId($"e-{key}-{k}"), input, ct, files)).CaseId, 1, ct))!;

        var rulesOnly = await Run(null, "rules");
        var withModels = await Run(model, "models");

        AssertSameCase(rulesOnly, withModels);
        var entities = Assert.Single(withModels.Explanation!.Hits).NewsDigest!.Model!.Entities;
        static string[] Steps(NewsModelEntity e) => [.. e.Events.Where(x => x.Certainty == NewsCertainty.Stated).Select(x => x.Type.ToString())];
        static string[] List(string csv) => csv.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(("林美玲", true), (entities[0].Name, entities[0].ProfileName));
        if (party is not null) Assert.Equal(party, entities[0].Party); Assert.Empty(List(stated).Except(Steps(entities[0])));
        Assert.Empty(List(notStated).Intersect(Steps(entities[0])));
        if (other is null) return;
        var second = Assert.Single(entities, e => e.Name == other);
        Assert.False(second.ProfileName);
        Assert.Empty(List(otherStated).Except(Steps(second)));
        Assert.Empty(List(otherNotStated).Intersect(Steps(second)));
    }

    /// <summary>Everything a consumer can act on, with the models' own readout taken out.</summary>
    private static string WithoutTheReadout(AnalysisRecord r) => JsonSerializer.Serialize(new
    {
        r.CaseResult,
        r.Result,
        r.Quality,
        Explanation = r.Explanation! with { Hits = [.. r.Explanation.Hits.Select(h => h with { NewsDigest = h.NewsDigest is { } d ? d with { Model = null } : null })] },
        Lineage = r.Lineage! with { NewsModelVersion = null },
    });

    private static void AssertSameCase(AnalysisRecord rulesOnly, AnalysisRecord withModels)
    {
        Assert.Null(Assert.Single(rulesOnly.Explanation!.Hits).NewsDigest!.Model);
        Assert.Null(rulesOnly.Lineage!.NewsModelVersion);
        Assert.Equal(WithoutTheReadout(rulesOnly), WithoutTheReadout(withModels));
    }

    [Fact]
    public async Task The_models_add_their_readout_and_change_nothing_else()
    {
        var files = IndictedCase();
        // A model that tags the Profile person a suspect and reads the indictment sentence as a conviction: louder than the text.
        var model = new FakeNewsModel(new Dictionary<string, string> { ["林美玲"] = "PER-Suspect" }, ("林美玲", "起訴", "Conviction", 0.99f));

        var rulesOnly = await Analyse(files, null, "rules");
        var withModels = await Analyse(files, model, "models");

        AssertSameCase(rulesOnly, withModels);
        var hit = Assert.Single(withModels.Result.Hits);
        Assert.Equal(LegalStage.Indicted, Assert.Single(hit.Conditions).LegalStage); // the rules' reading, not the model's conviction
        var entity = Assert.Single(Assert.Single(withModels.Explanation!.Hits).NewsDigest!.Model!.Entities);
        Assert.Equal(("林美玲", true, NewsEventType.Conviction), (entity.Name, entity.ProfileName, Assert.Single(entity.Events).Type));
        Assert.Equal("ner:test ev:test", withModels.Lineage!.NewsModelVersion);
    }

    /// <summary>
    /// The trained models themselves, which live outside the repository: set AML_NEWS_MODELS to a directory holding
    /// <c>ner/</c> and <c>ev/</c> to run it. It checks what the readout owes the reviewer on this Case: the Profile person
    /// is found and comes first, the step the news states for them is listed, and the models agree with the rules.
    /// </summary>
    [Fact]
    public async Task The_trained_models_read_the_profile_persons_step_and_leave_the_case_as_it_is()
    {
        var directory = Environment.GetEnvironmentVariable("AML_NEWS_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(directory), "AML_NEWS_MODELS is not set: the trained models are outside the repository");
        var files = IndictedCase();
        using var model = new OnnxNewsModel(directory!);

        var rulesOnly = await Analyse(files, null, "rules");
        var withModels = await Analyse(files, model, "models");

        AssertSameCase(rulesOnly, withModels);
        Assert.Equal(LegalStage.Indicted, Assert.Single(Assert.Single(withModels.Result.Hits).Conditions).LegalStage);
        var readout = Assert.Single(withModels.Explanation!.Hits).NewsDigest!.Model!;
        var first = readout.Entities[0];
        Assert.Equal(("林美玲", true, false, NewsParty.Suspect), (first.Name, first.ProfileName, first.Organisation, first.Party));
        Assert.Contains(first.Events, e => e is { Type: NewsEventType.Indictment, Certainty: NewsCertainty.Stated });
        Assert.DoesNotContain(first.Events, e => e.Type is NewsEventType.Conviction or NewsEventType.Acquittal); // nothing the news does not say
        Assert.Matches(@"^ner:[0-9a-f]{12}\S* ev:[0-9a-f]{12}", withModels.Lineage!.NewsModelVersion); // both files by their hash, then the input options
        Assert.Equal(readout.Version, withModels.Lineage.NewsModelVersion);
    }

    /// <summary>
    /// The opt-in paired evidence with its bundle (AML_EVENT_EVIDENCE beside AML_NEWS_MODELS; skipped without both): the Case
    /// completes, changes nothing but the readout, and the readout names the bundle (watchlist-and-adverse-information.md#paired-evidence-opt-in).
    /// </summary>
    [Fact]
    public async Task The_paired_evidence_bundle_reads_a_case_and_leaves_it_as_it_is()
    {
        var directory = Environment.GetEnvironmentVariable("AML_NEWS_MODELS");
        var evidence = Environment.GetEnvironmentVariable("AML_EVENT_EVIDENCE");
        Assert.SkipWhen(string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(evidence),
            "AML_NEWS_MODELS or AML_EVENT_EVIDENCE is not set: the models and the evidence bundle are outside the repository");
        var files = IndictedCase();
        using var model = new OnnxNewsModel(directory!, evidence);

        var rulesOnly = await Analyse(files, null, "rules");
        var withModels = await Analyse(files, model, "evidence");

        AssertSameCase(rulesOnly, withModels);
        Assert.Contains(" evidence:", withModels.Lineage!.NewsModelVersion, StringComparison.Ordinal);
        var first = Assert.Single(withModels.Explanation!.Hits).NewsDigest!.Model!.Entities[0];
        Assert.Equal(("林美玲", true), (first.Name, first.ProfileName));
    }
}
