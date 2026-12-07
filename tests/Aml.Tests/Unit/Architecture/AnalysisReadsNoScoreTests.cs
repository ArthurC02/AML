using System.Reflection;
using System.Text.RegularExpressions;
using Aml.Core.Cases;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// The score explains and never decides (docs/decisions.md#identity-and-identification, user 2026-12-07): only the files
/// that build, carry, store or print the account name anything of Aml.Core.Scoring, every other file under src/ (the
/// deciding code, the views that order hits, the services, the hosts) names none, and the analysis neither takes nor
/// returns a score. A source scan of every src/ file with comments and literals masked, against an allow list; it does
/// not catch a score passed on under another name.
/// </summary>
public class AnalysisReadsNoScoreTests
{
    // The files that may carry or print the account, each for the one reason given.
    private static readonly string[] Allowed =
    [
        "src/Aml.Core/Scoring/ScoringRule.cs",              // the score itself
        "src/Aml.Core/Explanation/Explanation.cs",          // the explanation record carrying it
        "src/Aml.Core/Explanation/ExplanationBuilder.cs",   // builds it from the decided analysis
        "src/Aml.Core/Cases/AnalysisLineage.cs",            // names its policy version
        "src/Aml.Core/Codes/CodeCatalog.cs",                // the doc path constant of its codes
        "src/Aml.Infra/Excel/CaseWorkbook.cs",              // prints it
    ];

    private static readonly Regex Score = new(@"\bScoring\b|\b(?:ScoringRule|ScoringPolicy|IdentityScore|ConditionScore|EvidenceScore|ScoreItem|SourceKind)\b");

    private static IEnumerable<(string Path, string Code)> SourceFiles()
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        return Directory.EnumerateFiles(Path.Combine(repo, "src"), "*.cs", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(repo, p).Replace('\\', '/'))
            .Where(p => !p.Contains("/bin/", StringComparison.Ordinal) && !p.Contains("/obj/", StringComparison.Ordinal))
            .Select(p => (p, CoreDirectionTests.MaskNonCode(File.ReadAllText(Path.Combine(repo, p)))));
    }

    [Fact]
    public void Only_the_files_that_carry_the_account_name_the_score()
    {
        var files = SourceFiles().ToList();
        var violations = (from f in files
                          where !Allowed.Contains(f.Path)
                          from Match m in Score.Matches(f.Code)
                          select $"{f.Path}: {m.Value}").ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
        // The list is not stale: every allowed file exists and names the score.
        Assert.All(Allowed, a => Assert.Matches(Score, Assert.Single(files, f => f.Path == a).Code));
    }

    [Fact]
    public void The_analysis_takes_and_returns_no_score()
    {
        static IEnumerable<Type> Within(Type t) => t.IsGenericType ? [t, .. t.GetGenericArguments().SelectMany(Within)] : t.HasElementType ? [t, .. Within(t.GetElementType()!)] : [t];
        var analyze = typeof(CaseAnalyzer).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == nameof(CaseAnalyzer.Analyze)).ToList();
        var taken = analyze.SelectMany(m => m.GetParameters()).SelectMany(p => Within(p.ParameterType));
        // The result's records, through their properties, down to the Core types they hold.
        var seen = new HashSet<Type>();
        var queue = new Queue<Type>(analyze.Select(m => m.ReturnType));
        while (queue.TryDequeue(out var t))
            foreach (var x in Within(t).Where(x => x.Namespace?.StartsWith("Aml.Core", StringComparison.Ordinal) == true && seen.Add(x)))
                foreach (var p in x.GetProperties()) queue.Enqueue(p.PropertyType);

        Assert.NotEmpty(analyze);
        Assert.Contains(typeof(CaseAnalysis), seen);
        Assert.DoesNotContain(taken.Concat(seen), t => t.Namespace == "Aml.Core.Scoring");
    }
}
