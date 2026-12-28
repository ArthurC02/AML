using System.Globalization;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.Identifiers;
using static Aml.Core.Cases.Report.CandidateWords;

namespace Aml.Core.Cases.Report;

internal static class CandidateAnswers
{
    private const int FirstListed = 1, FirstCompared = 23, FirstJudged = 32;

    private static readonly Dictionary<string, NewsIdentifierKind[]> StatedKinds = new()
    {
        [ComparisonWords.Country] = [NewsIdentifierKind.Nationality],
        [ComparisonWords.Age] = [NewsIdentifierKind.Age, NewsIdentifierKind.BirthDate],
        [ComparisonWords.Gender] = [NewsIdentifierKind.Gender],
        [ComparisonWords.Identifier] = [NewsIdentifierKind.IdNumber],
        [ComparisonWords.Occupation] = [NewsIdentifierKind.Occupation, NewsIdentifierKind.Employer],
    };

    public static ReviewBlock Listed(JudgedCandidate judged) =>
        new(ListedTitle, "1A", Numbered(FirstListed, judged.Fields.Select(field => (field.Item, ListedValue(judged, field)))));

    public static ReviewBlock Compared(JudgedCandidate judged) =>
        new(ComparedTitle, "2", Numbered(FirstCompared, judged.Fields.Select(field => (field.Item, field.Answer))));

    public static ReviewBlock Judged(JudgedCandidate judged, CaseAnalysis analysis)
    {
        string[] answers = [CandidateWords.Judged(judged.Label, judged.Grounds()), judged.InternalMaterial(), ExternalMaterial.Of(judged, analysis), judged.Weighing(), judged.Conclusion()];
        return new(JudgedTitle, "3", Numbered(FirstJudged, Questions.Zip(answers)));
    }

    public static IReadOnlyList<ReviewAnswer> Numbered(int first, IEnumerable<(string Item, string Answer)> answers) =>
        [.. answers.Select((given, i) => new ReviewAnswer(string.Create(CultureInfo.InvariantCulture, $"P{first + i:00}"), given.Item, given.Answer))];

    private static string ListedValue(JudgedCandidate judged, ComparedField field)
    {
        if (field.Listed is { } listed) return listed;
        if (field.NotOfItsKind) return NotOfAnEntity;
        if (field.DiffersFromTheNotes) return OnlyInNotes(field.Row.Note!);
        if (field.HoldsUnreadValue && field.Own is not null) return ListUnread;
        var kinds = StatedKinds.GetValueOrDefault(field.Row.Field) ?? [];
        var stated = judged.StatedInTheNews.Where(identifier => kinds.Contains(identifier.Kind)).Select(identifier => $"{CodeCatalog.Name(identifier.Kind)} {identifier.Text ?? identifier.Number}").Distinct().ToList();
        return stated.Count == 0 ? NotListed : AlsoStated(stated);
    }
}
