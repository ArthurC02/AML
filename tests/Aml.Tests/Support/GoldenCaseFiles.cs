using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests;

public static class GoldenCaseFiles
{
    public static string Folder(string gc)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "golden"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("samples/golden"), "samples", "golden", gc);
    }

    public static Dictionary<string, string> Read(string gc) =>
        Directory.GetFiles(GoldenCaseFiles.Folder(gc), "*.txt").ToDictionary(p => Path.GetFileName(p), File.ReadAllText);

    public static CaseInput Input(string gc) => TxtCaseReader.ReadFiles(Read(gc));
}
