using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.Digest;

internal static partial class VacatedRuling
{
    private const string Undone = "(?:撤銷|廢棄)";
    private const string Plainly = "(?:(?!聲請|請求|要求|建議|駁回|拒絕|將(?!原)|[盼應可能擬若如未不無沒毋]|希望|期待)[^，,。；;])";

    public static IReadOnlyList<NewsEvent> WithVacated(this IReadOnlyList<NewsEvent> events, IReadOnlyList<NewsPerson> people)
    {
        var vacated = events.Index().Where(row => IsVacating(row.Item)).SelectMany(row => VacatedBy(events, row.Index, people)).ToHashSet();
        return vacated.Count == 0 ? events : [.. events.Select((e, row) => vacated.Contains(row) ? e with { Vacated = true } : e)];
    }

    private static bool IsVacating(NewsEvent told) => told is { Type: NewsEventType.Appeal, Certainty: NewsCertainty.Stated }
        && WrittenText.ForCues(told.Quote) is var said && SetAside().IsMatch(said) && !OfSomethingElse().IsMatch(said);

    private static List<int> VacatedBy(IReadOnlyList<NewsEvent> events, int vacating, IReadOnlyList<NewsPerson> people)
    {
        var rulings = Enumerable.Range(0, vacating).Where(row => events[row] is { Type: NewsEventType.Detention or NewsEventType.Arrest or NewsEventType.Bail, Certainty: NewsCertainty.Stated }).ToList();
        if (rulings.Count == 0) return [];
        var last = events[rulings[^1]];
        var same = rulings.FindAll(row => (events[row].Type, events[row].Quote) == (last.Type, last.Quote));
        var owners = same.ConvertAll(row => events[row].Actor);
        var others = people.Where(p => p.Party != NewsPartyRole.Official && !owners.Contains(p.Name));
        return owners.Contains(null) || rulings.Exists(row => !owners.Contains(events[row].Actor)) || others.Any(p => events[vacating].Quote.Contains(p.Name, StringComparison.Ordinal)) ? [] : same;
    }

    [GeneratedRegex($"(?:^|[，,。；;]){Plainly}{{0,24}}(?:{Undone}原?(?:羈押|交保|具保)?[之的]?(?:裁定|處分)(?![之的]?(?:聲請|請求))|(?:原|羈押|交保)裁定{Plainly}{{0,4}}{Undone})")]
    private static partial Regex SetAside();

    [GeneratedRegex("部分|另(?!行)|他案|前案|別案|就[^，,。；;]{2,8}提起")]
    private static partial Regex OfSomethingElse();
}
