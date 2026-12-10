using System.Reflection;
using System.Text.RegularExpressions;
using Aml.Core.Cases;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// A news digest is explanation only and reaches no decision (watchlist-and-adverse-information.md#news-digest,
/// platform-contract.md#operations): the deciding code (identity, source condition, assessment, CaseAnalyzer) and the
/// evidence score name no digest, no digest reading and no news model readout, CaseAnalyzer.Analyze takes none, and CaseService gives
/// the analysis the stage readings alone. A source scan with comments and literals masked; NewsDigests' word tables
/// (OffenceWords, WithoutInnocentCompounds), which the relevance facts share with the digest, are words, not a digest. It
/// does not catch a digest passed under another name or a deciding file added elsewhere.
/// </summary>
public class AnalysisReadsNoDigestTests
{
    private static readonly string[] DecidingFolders = ["src/Aml.Core/Identity", "src/Aml.Core/Screening", "src/Aml.Core/Scoring", "src/Aml.Core/Assessment"];

    // The stage reading and its relevance facts, which the source condition reads.
    private static readonly string[] DecidingInputs = ["src/Aml.Core/Cases/CaseAnalyzer.cs", "src/Aml.Core/PublicText/NewsStageReading.cs", "src/Aml.Core/PublicText/AmlRelevanceStated.cs"];

    private static readonly Regex Digest = new(@"\b(?:NewsDigest|NewsDigestReading|NewsReading|NewsModelReadout|NewsPerson|NewsEvent|NewsModelEntity)\b|\.\s*(?:Digests|ReadDigest|Cite)\b");

    [Fact]
    public void The_deciding_code_names_no_digest()
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        var files = DecidingFolders.SelectMany(f => Directory.EnumerateFiles(Path.Combine(repo, f), "*.cs", SearchOption.AllDirectories))
            .Select(p => Path.GetRelativePath(repo, p).Replace('\\', '/'))
            .Concat(DecidingInputs);
        var violations = (from path in files
                          let code = CoreDirectionTests.MaskNonCode(File.ReadAllText(Path.Combine(repo, path)))
                          from Match m in Digest.Matches(code)
                          select $"{path}: {m.Value}").ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void The_analysis_takes_no_digest()
    {
        string[] digestTypes = ["NewsDigest", "NewsDigestReading", "NewsReading", "NewsModelReadout"];
        static IEnumerable<Type> Within(Type t) => t.IsGenericType ? [t, .. t.GetGenericArguments().SelectMany(Within)] : t.HasElementType ? [t, .. Within(t.GetElementType()!)] : [t];

        var taken = typeof(CaseAnalyzer).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == nameof(CaseAnalyzer.Analyze))
            .SelectMany(m => m.GetParameters()).SelectMany(p => Within(p.ParameterType)).Select(t => t.Name).ToList();

        Assert.NotEmpty(taken);
        Assert.DoesNotContain(taken, digestTypes.Contains);
    }

    // CaseService passes the analysis the stage readings of the port's answer only (r.Value.Stage), never its digests.
    [Fact]
    public void Case_service_gives_the_analysis_the_stage_readings_alone()
    {
        var code = CoreDirectionTests.MaskNonCode(File.ReadAllText(Path.Combine(CoreDirectionTests.RepositoryRoot(), "src/Aml.Services/CaseService.cs")));
        var stages = Regex.Match(code, @"var stages = [^;]*;");
        var analyze = Regex.Match(code, @"CaseAnalyzer\.Analyze\(([^;]*)\);");

        Assert.True(stages.Success && analyze.Success);
        Assert.Contains(".Stage", stages.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("Digest", stages.Value, StringComparison.Ordinal);
        Assert.Matches(@"^input, asOf, stages,", analyze.Groups[1].Value.Trim());
    }
}
