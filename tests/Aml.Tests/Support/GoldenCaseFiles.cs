using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Core.Cases.State;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests;

public static class GoldenCaseFiles
{
    public static TheoryData<string> Cases() => ["GC-01", "GC-02", "GC-03", "GC-11", "GC-12"];

    public static string Folder(string gc)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "golden"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("samples/golden"), "samples", "golden", gc);
    }

    public static Dictionary<string, string> Read(string gc) =>
        Directory.GetFiles(GoldenCaseFiles.Folder(gc), "*.txt").ToDictionary(p => Path.GetFileName(p), File.ReadAllText);

    public static Dictionary<string, string> IndictedGc02()
    {
        const string investigated = "檢方已分案偵辦。";
        var (files, news) = (Read("GC-02"), EditedCase.News("90000021"));
        Assert.Contains(investigated, files[news], StringComparison.Ordinal);
        files[news] = files[news].Replace(investigated, "檢方已起訴林美玲。", StringComparison.Ordinal);
        return files;
    }

    public static CaseInput Input(string gc) => TxtCaseReader.ReadFiles(Read(gc));

    public static (CaseInput Input, CaseAnalysis Analysis) Analysed(string gc)
    {
        var input = Input(gc);
        return (input, CaseAnalyzer.Analyze(input, TestDates.AsOf));
    }

    public static (CaseRecord Case, AnalysisRecord Revision) Stored(string gc)
    {
        var at = new DateTimeOffset(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);
        var (input, analysis) = Analysed(gc);
        var opened = CaseRecord.Opened(new(new("c1"), "s1", new("e1")), at);
        var revision = new AnalysisRecord(opened.CaseId, 1, analysis, ExplanationBuilder.Build(input, analysis), AnalysisLineage.Of(input, DateOnly.FromDateTime(at.UtcDateTime)), at);
        return (opened.Accept(revision), revision);
    }
}
