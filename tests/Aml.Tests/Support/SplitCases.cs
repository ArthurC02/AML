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
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static SyntheticCase WithNews { get; } = SyntheticCaseGenerator.Generate()
        .First(c => !c.Html && CaseAnalyzer.StageReadingRequests(TxtCaseReader.ReadFiles(c.Files)).Count > 0);

    public static async Task<AnalysisRecord> AnalysisAsync(this WebApplicationFactory<Program> host, string caseId, int revision = 1) =>
        (await host.Services.GetRequiredService<ICaseStore>().GetAnalysisAsync(new(caseId), revision, Ct))!;

    public static async Task<long> TransientDocumentsAsync(this PlatformHost platform)
    {
        await using var c = new Microsoft.Data.Sqlite.SqliteConnection(platform.ConnectionString);
        var (documents, transient) = await Dapper.SqlMapper.QuerySingleAsync<(long, long)>(c, "SELECT COUNT(*), SUM(transient) FROM document");
        Microsoft.Data.Sqlite.SqliteConnection.ClearPool(c);
        Assert.Equal(documents, transient);
        return documents;
    }
}
