using System.Text.Json;
using Aml.Core.Cases;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using Aml.Tests.Synthetic;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests;

internal static class SplitCases
{
    public const string TriggerId = "evt-split";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static SyntheticCase WithNews { get; } = SyntheticCaseGenerator.Generate()
        .First(c => !c.Html && CaseAnalyzer.StageReadingRequests(TxtCaseReader.ReadFiles(c.Files)).Count > 0);

    public static Task<HttpResponseMessage> PostCaseAsync(this HttpClient http, string subjectRef, IReadOnlyDictionary<string, string>? files = null) =>
        http.PostAsync("/api/v1/cases", ApiCalls.CaseForm(subjectRef, TriggerId, files ?? WithNews.Files), Ct);

    public static async Task<IReadOnlyList<CaseRecord>> CasesOfAsync(this WebApplicationFactory<Program> host, string subjectRef) =>
        await host.Services.GetRequiredService<ICaseStore>().SearchAsync(new CaseQuery(subjectRef, null), null, 10, Ct);

    public static async Task<AnalysisRecord> AnalysisAsync(this WebApplicationFactory<Program> host, string caseId, int revision = 1) =>
        (await host.Services.GetRequiredService<ICaseStore>().GetAnalysisAsync(new(caseId), revision, Ct))!;

    public static async Task<long> CountAsync(this WebApplicationFactory<Program> host, string from)
    {
        await using var c = await host.Services.GetRequiredService<Infra.Persistence.SqliteDatabase>().OpenAsync(Ct);
        return await Dapper.SqlMapper.ExecuteScalarAsync<long>(c, "SELECT COUNT(*) FROM " + from);
    }

    public static async Task<long> TransientDocumentsAsync(this PlatformHost platform)
    {
        await using var c = new Microsoft.Data.Sqlite.SqliteConnection(platform.ConnectionString);
        var (documents, transient) = await Dapper.SqlMapper.QuerySingleAsync<(long, long)>(c, "SELECT COUNT(*), SUM(transient) FROM document");
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(c);
        Assert.Equal(documents, transient);
        return documents;
    }

    public static void AssertSame<T>(T expected, T actual) =>
        Assert.Equal(JsonSerializer.Serialize(expected, AmlJson.Options), JsonSerializer.Serialize(actual, AmlJson.Options));
}
