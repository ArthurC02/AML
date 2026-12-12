using Aml.Analyzers;

namespace Aml.Tests.Architecture.Build;

[Architecture(typeof(SourceConditionsReadNoNewsTextAnalyzer))]
public class SourceConditionsReadNoNewsTextAnalyzerTests
{
    private const string Rules = "build/Aml.Analyzers/Rules/source-conditions-read-no-news-text.txt";
    private const string Data = """
        file src/Aml.Core/Screening/SourceConditions.cs
        file src/Aml.Core/Screening/Gone.cs
        allow SourceConditions.cs: ? NewsStageReading.Read(news, readers) : null;
        """;

    [Fact]
    public async Task The_deciding_files_read_no_text_but_on_an_allowed_line()
    {
        (string, string)[] sources =
        [
            ("src/Aml.Core/Screening/SourceConditions.cs", """
                class SourceConditions
                {
                    object R(bool a) => a ? NewsStageReading.Read(news, readers) : null;
                    bool S(Item i) => i.Text.Length > 0;
                    bool T() => Regex.IsMatch("", "");
                    bool U() => QuoteGrounding.Grounded("", "");
                    object V() => SecondLookFacts.Quote;
                    object W() => NewsNames.OtherNames("") ?? NameCandidates.TrimName("");
                    object X() => AnonymisedForms.LinkAliases([]) ?? NewsRoles.Party([]) ?? NameOccurrences.Any;
                }
                """),
            ("src/Aml.Core/Screening/Other.cs", "class Other { bool S(Item i) => i.Text.Length > 0; }"),
        ];

        Assert.Equal(
            [
                $"AML0015 {Rules}:2: src/Aml.Core/Screening/Gone.cs: no such file: update its row",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:4: src/Aml.Core/Screening/SourceConditions.cs: .Text in bool S(Item i) => i.Text.Length > 0;",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:5: src/Aml.Core/Screening/SourceConditions.cs: Regex in bool T() => Regex.IsMatch(\"\", \"\");",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:6: src/Aml.Core/Screening/SourceConditions.cs: QuoteGrounding in bool U() => QuoteGrounding.Grounded(\"\", \"\");",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:7: src/Aml.Core/Screening/SourceConditions.cs: SecondLookFacts in object V() => SecondLookFacts.Quote;",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:8: src/Aml.Core/Screening/SourceConditions.cs: NameCandidates in object W() => NewsNames.OtherNames(\"\") ?? NameCandidates.TrimName(\"\");",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:8: src/Aml.Core/Screening/SourceConditions.cs: NewsNames in object W() => NewsNames.OtherNames(\"\") ?? NameCandidates.TrimName(\"\");",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:9: src/Aml.Core/Screening/SourceConditions.cs: AnonymisedForms in object X() => AnonymisedForms.LinkAliases([]) ?? NewsRoles.Party([]) ?? NameOccurrences.Any;",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:9: src/Aml.Core/Screening/SourceConditions.cs: NameOccurrences in object X() => AnonymisedForms.LinkAliases([]) ?? NewsRoles.Party([]) ?? NameOccurrences.Any;",
                "AML0015 src/Aml.Core/Screening/SourceConditions.cs:9: src/Aml.Core/Screening/SourceConditions.cs: NewsRoles in object X() => AnonymisedForms.LinkAliases([]) ?? NewsRoles.Party([]) ?? NameOccurrences.Any;",
            ],
            await AnalyzerRun.Diagnostics(new SourceConditionsReadNoNewsTextAnalyzer(), "src/Aml.Core/", sources, [(Rules, Data)]));
    }
}
