using System.Globalization;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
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

    public static string Identification(AlertExplanation alert) => alert.ProfileKey.ToString();

    public static ReviewBlock Listed(AlertExplanation alert, CaseAnalysis analysis) =>
        new(ListedTitle, "1A", Numbered(FirstListed, new JudgedCandidate(alert, analysis).Fields.Select(field => (field.Item, ListedValue(alert, field)))));

    public static ReviewBlock Compared(AlertExplanation alert, CaseAnalysis analysis) =>
        new(ComparedTitle, "2", Numbered(FirstCompared, new JudgedCandidate(alert, analysis).Fields.Select(field => (field.Item, field.Answer))));

    public static ReviewBlock Judged(AlertExplanation alert, CaseAnalysis analysis)
    {
        var judged = new JudgedCandidate(alert, analysis);
        string[] answers = [CandidateWords.Judged(judged.Label, judged.Grounds()), judged.InternalMaterial(), ExternalMaterial.Of(judged, analysis), judged.Weighing(), judged.Conclusion()];
        return new(JudgedTitle, "3", Numbered(FirstJudged, Questions.Zip(answers)));
    }

    public static IReadOnlyList<ReviewAnswer> Numbered(int first, IEnumerable<(string Item, string Answer)> answers) =>
        [.. answers.Select((given, i) => new ReviewAnswer(string.Create(CultureInfo.InvariantCulture, $"P{first + i:00}"), given.Item, given.Answer))];

    private static string ListedValue(AlertExplanation alert, ComparedField field)
    {
        if (field.Listed is { } listed) return listed;
        if (field.NotOfItsKind) return NotOfAnEntity;
        if (field.DiffersFromTheNotes) return OnlyInNotes(field.Row.Note!);
        if (field.HoldsUnreadValue && field.Own is not null) return ListUnread;
        var kinds = StatedKinds.GetValueOrDefault(field.Row.Field) ?? [];
        var stated = alert.NewsDigests.SelectMany(digest => digest.People).Where(person => person.Match == NewsMatch.ProfileName).SelectMany(person => person.Identifiers)
            .Where(identifier => kinds.Contains(identifier.Kind)).Select(identifier => $"{CodeCatalog.Name(identifier.Kind)} {identifier.Text ?? identifier.Number}").Distinct().ToList();
        return stated.Count == 0 ? NotListed : AlsoStated(stated);
    }
}
