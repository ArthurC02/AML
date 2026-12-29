using System.Text.Json.Nodes;
using Aml.Services.Cases;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static Aml.Tests.ApiCalls;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseService))]
public sealed class CaseSettingsApiTests(ApiHost api) : IClassFixture<ApiHost>, IDisposable
{
    private const string Llm = "StageModels:LlmUrl=http://127.0.0.1:9/", Model = "StageModels:LlmModel=m", ParametersKey = "Identity:FellegiSunterParameters";

    private readonly string _parameters = Path.GetTempFileName();

    public void Dispose() => File.Delete(_parameters);

    [Theory]
    [InlineData("Api:ReportConcurrency", "Api:ReportConcurrency=0", "Api:ReportQueue=64")]
    [InlineData("Api:ReportConcurrency", "Api:ReportConcurrency=16", "Api:ReportQueue=-1")]
    [InlineData("StageModels:LlmTimeoutSeconds", Llm, Model, "StageModels:LlmTimeoutSeconds=120")]
    [InlineData("StageModels:LlmTimeoutSeconds", Llm, Model, "StageModels:LlmTimeoutSeconds=0")]
    [InlineData("StageModels:LlmTimeoutSeconds", Llm, Model, "Batch:Timeout=00:00:30")]
    [InlineData("StageModels:LlmBudgetSeconds", Llm, Model, "StageModels:LlmBudgetSeconds=30")]
    [InlineData("StageModels:LlmBudgetSeconds", Llm, Model, "StageModels:LlmBudgetSeconds=120")]
    [InlineData("StageModels:LlmBudgetSeconds", Llm, Model, "StageModels:LlmBudgetSeconds=0")]
    [InlineData("StageModels:LlmConcurrency", Llm, Model, "StageModels:LlmConcurrency=0")]
    [InlineData("NameFrequency:TW:DependenceFactor must be a number in 1..1000", "NameFrequency:TW:DependenceFactor=0")]
    [InlineData("NameFrequency:TW:MaxNamesakes", "NameFrequency:TW:MaxNamesakes=40.5")]
    [InlineData("NameFrequency:TW:MaxNamesakes must be a whole number in 1..1000000", "NameFrequency:TW:MaxNamesakes=1000001")]
    [InlineData("NameFrequency:tw:MaxNamesakes", "NameFrequency:tw:MaxNamesakes=0")]
    [InlineData("NameFrequency:JP", "NameFrequency:JP:MaxNamesakes=100")]
    [InlineData("NameFrequency:TW:MaxNamesake is not a setting", "NameFrequency:TW:MaxNamesake=40")]
    [InlineData("NameFrequency:TW must hold", "NameFrequency:TW=40")]
    [InlineData("NameFrequency must hold", "NameFrequency=40")]
    [InlineData("NameFrequency:TW:DependenceFactor must be one number", "NameFrequency:TW:DependenceFactor:0=10")]
    [InlineData("NameFrequency:TW:DependenceFactor", "NameFrequency:TW:DependenceFactor=+5")]
    [InlineData("NameFrequency:TW:MaxNamesakes", "NameFrequency:TW:MaxNamesakes=+40")]
    [InlineData("Identity:FellegiSunterParameters: the file 'no-such-fs-parameters.json' cannot be read", "Identity:FellegiSunterParameters=no-such-fs-parameters.json")]
    [InlineData("Analysis:TimeZone", "Analysis:TimeZone=Mars/Olympus_Mons")]
    public void A_setting_that_cannot_work_stops_the_start(string named, params string[] settings)
    {
        using var broken = api.With(_ => { }, [.. settings.Select(s => s.Split('=', 2)).Select(s => (s[0], s[1]))]);
        Assert.Contains(named, Assert.Throws<InvalidOperationException>(() => broken.CreateClient()).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"levels":{}}""", "The Fellegi-Sunter parameter set has no version.")]
    [InlineData("""{"version":"fs-synthetic-2-t1","matchAtOrAbove":12}""", "the version 'fs-synthetic-2-t1' is the default set's; a supplied set needs a version of its own.")]
    [InlineData("""{"version":"fs-synthetic-2","matchAtOrAbove":12}""", "the version 'fs-synthetic-2' was an earlier default set's; a supplied set needs a version of its own.")]
    public void A_match_weight_file_that_names_no_version_of_its_own_stops_the_start(string json, string error)
    {
        using var broken = WithParameters(json);
        Assert.Equal($"{ParametersKey} ('{_parameters}'): {error}", Assert.Throws<InvalidOperationException>(() => broken.CreateClient()).Message);
    }

    private WebApplicationFactory<Program> WithParameters(string? json, ILoggerProvider? log = null)
    {
        if (json is null) return api.With(_ => { });
        File.WriteAllText(_parameters, json);
        return api.With(s => { if (log is not null) s.AddSingleton(log); }, (ParametersKey, _parameters), ("Logging:LogLevel:Default", log is null ? "Warning" : "Information"));
    }

    private static async Task<JsonNode> CommonNameRevisionAsync(WebApplicationFactory<Program> host, string trigger)
    {
        using var client = host.CreateClient();
        var files = ListSearchFiles.Case("阮彥澄", "Juan Yen-Cheng", ListSearchFiles.NationalId, ["90000071"]);
        files[ListSearchFiles.FileName("90000071")] = ListSearchFiles.Profile("90000071", ["阮彥澄"], ["Yen-Cheng|Juan"]);
        var caseId = await client.AnalysedIdAsync(client.PostAsync("/api/v1/cases", CaseForm("subject-common-name", trigger, files), TestContext.Current.CancellationToken));
        return await client.GetNodeAsync($"/api/v1/cases/{caseId}/revisions/1");
    }

    [Theory]
    [InlineData(null, null, "MATCH", "估計同名同姓 43.2 人，上限 100", "5", "100")]
    [InlineData(null, "40", "PROBABLE_MATCH", "估計同名同姓 43.2 人，上限 40", "5", "40")]
    [InlineData("2", null, "MATCH", "估計同名同姓 17.3 人，上限 100", "2", "100")]
    public async Task The_configured_common_name_limit_decides_and_is_in_the_lineage(string? factor, string? limit, string decision, string numbers, string storedFactor, string stored)
    {
        (string, string)[] settings = [.. factor is null ? [] : new[] { ("NameFrequency:TW:DependenceFactor", factor) }, .. limit is null ? [] : new[] { ("NameFrequency:tw:MaxNamesakes", limit) }];
        await using var host = api.With(_ => { }, settings);

        var revision = await CommonNameRevisionAsync(host, $"evt-name-birth-{factor}-{limit}");

        var identity = revision.NodeAt("result/alerts/0/identity");
        Assert.Equal((decision, limit is null ? "DIRECT_NAME_BIRTH_MATCH" : "CONSISTENT_AT_AVAILABLE_PRECISION"), (identity.At("decision"), identity.At("reasonCodes/0")));
        Assert.EndsWith(numbers, identity.At("evidence/NAME/note"), StringComparison.Ordinal);
        var used = Assert.Single(revision.NodeAt("lineage/nameFrequency")!.AsArray());
        Assert.Equal(("TW", storedFactor, stored), (used.At("country"), used.At("dependenceFactor"), used.At("maxNamesakes")));
    }

    [Theory]
    [InlineData("""{"version":"fs-api-test","levels":{"NAME:EXACT":{"m":0.8,"u":0.0125}}}""", "fs-api-test", 0.8)]
    [InlineData("""{"version":"fs-api-partial","noMatchAtOrBelow":-30}""", "fs-api-partial", 0.7840165721761884)]
    [InlineData(null, "fs-synthetic-2-t1", 0.7840165721761884)]
    public async Task The_configured_match_weight_parameters_reach_the_weight_and_the_lineage(string? json, string version, double nameM)
    {
        await using var host = WithParameters(json);

        var revision = await CommonNameRevisionAsync(host, $"evt-match-weight-{version}");

        var weight = revision.NodeAt("result/alerts/0/identity/matchWeight");
        Assert.Equal((version, version), (weight.At("parameterVersion"), revision.At("lineage/matchWeightParameters")));
        var term = weight!["terms"]!.AsArray().Single(t => t.At("level") == "NAME:EXACT")!;
        Assert.Equal(("NAME_STATISTICS:TW", 43.2 / 23_373_283, nameM), (term.At("uSource"), (double)term["u"]!, (double)term["m"]!));
    }

    [Theory]
    [InlineData("""{"version":"bank-old"}""", "Match weight parameter set bank-old: MATCH at or above 23.61, NO_MATCH at or below not set")]
    [InlineData("""{"version":"bank-low","noMatchAtOrBelow":-7.07}""", "Match weight parameter set bank-low: MATCH at or above 23.61, NO_MATCH at or below -7.07")]
    [InlineData("""{"version":"bank-off","matchAtOrAbove":null,"noMatchAtOrBelow":null}""", "Match weight parameter set bank-off: MATCH at or above not set, NO_MATCH at or below not set")]
    public void The_start_logs_the_parameter_set_in_force(string json, string line)
    {
        using var log = new EveryLog();
        using var host = WithParameters(json, log);
        using var client = host.CreateClient();
        Assert.StartsWith($"Information | {line} |", Assert.Single(log.Entries, e => e.Contains("Match weight parameter set", StringComparison.Ordinal)), StringComparison.Ordinal);
    }
}
