using System.Text.RegularExpressions;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// The source condition decides from the stage reading of a Profile's attached news (PublicText.NewsStageReading) and
/// never reads a text or asks a stage reader: only the reader, PublicText/NewsStageReading.cs, and the relevance facts'
/// reader, PublicText/AmlRelevanceStated.cs, read the texts (watchlist-and-adverse-information.md#three-readers,
/// platform-contract.md#the-document-reading). A source scan of the deciding files with comments and literals masked,
/// deny by default: no stage reading, vote, second look, stage reader, text cleaning or text member, except the lines
/// listed in <see cref="Allowed"/>. A use that needs another such line adds it here with the reason. It does not catch a
/// text read through a plain string method (Contains, IndexOf) on a value it does not recognise as text, a deciding file
/// added under another name, or a second violation written on an allowed line.
/// </summary>
public class SourceConditionsReadNoNewsTextTests
{
    private static readonly string[] Deciding = ["src/Aml.Core/Screening/SourceConditions.cs", "src/Aml.Core/Screening/PredicateOffences.cs"];

    private static readonly Regex TextRead = new(
        @"\b(?:NewsStages|LegalStageReading|StageVote|SecondLook|IStageReader|IStageSecondLook|TextFolding|TextSpacing|CjkText|NewsDigests|StageText|Regex)\b"
        + @"|\.\s*Read\s*\(|\.\s*Text\b|\bText\s*:");

    // (file, a fragment of the line as written): the thin overloads for a caller with the texts and the stage readers.
    private static readonly (string File, string Line)[] Allowed =
    [
        // Determine's and DetermineWithNews's stage readers, passed on to the reader
        ("SourceConditions.cs", "IReadOnlyList<IStageReader>? stageReaders = null) =>"),
        ("SourceConditions.cs", "ListFlags? flags = null, IReadOnlyList<IStageReader>? stageReaders = null)"),
        // the adapter: DetermineWithNews reads the texts into their stage reading, only when an ADVERSE_MEDIA condition takes it
        ("SourceConditions.cs", "? NewsStageReading.Read(news, profile.Names, stageReaders ?? []) : null;"),
    ];

    [Fact]
    public void The_source_condition_decides_from_the_reading_and_reads_no_news_text()
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        var violations = new List<string>();
        var used = new HashSet<(string, string)>();
        foreach (var path in Deciding)
        {
            var source = File.ReadAllText(Path.Combine(repo, path));
            var code = CoreDirectionTests.MaskNonCode(source);
            var lines = source.Split('\n');
            foreach (Match m in TextRead.Matches(code))
            {
                var line = lines[code.AsSpan(0, m.Index).Count('\n')].Trim();
                var allowed = Allowed.FirstOrDefault(a => path.EndsWith("/" + a.File, StringComparison.Ordinal) && line.Contains(a.Line, StringComparison.Ordinal));
                if (allowed.File is null) violations.Add($"{path}: {m.Value} in {line}");
                else used.Add(allowed);
            }
        }
        violations.AddRange(Allowed.Where(a => !used.Contains(a)).Select(a => $"allowed line no longer found: {a.File}: {a.Line}"));
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }
}
