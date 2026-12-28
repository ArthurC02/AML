using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Core.IdentityAdjudication.PairEvidence.Notes;

public static partial class NotesEvents
{
    private const string Month = "(?<m>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\\.?";
    private const string Year = "(?<y>(?:19|20)[0-9]{2})";
    private const string Year2 = "(?<y2>(?:19|20)[0-9]{2})";
    private const string FullDates = "(?<d>[0-9]{1,2})(?:st|nd|rd|th)?[ -]" + Month + "[ ,-]{1,3}" + Year + "|" + Month + " (?<d>[0-9]{1,2})(?:st|nd|rd|th)?,? " + Year
        + "|" + Month + ",? " + Year + "|" + Year + "[-/](?<n>[0-9]{1,2})[-/](?<d>[0-9]{1,2})";

    private static readonly string[] YearGroups = ["y", "y2"];
    private static readonly string[] Months = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];

    public sealed record Event(PartialDate On, string Act, string Location);

    public sealed record Reading(IReadOnlyList<Event> Events, IReadOnlyList<PartialDate> BirthDates, bool StatesAge, IReadOnlyList<Event> PersonBirths, IReadOnlyList<int> Years);

    public static Reading? Read(ProfileNotes notes, IReadOnlyList<string> latinNames, DateOnly? asOf = null)
    {
        if (notes.Raw.Length > ProfileNotes.MaxCharacters) return null;
        var statesAge = StatedAge().IsMatch(notes.Raw);
        var births = new BirthMentions(notes, latinNames);
        foreach (var (part, text) in notes.Parts.Zip(WithLineBreaks(notes))) births.ReadPart(part, text);
        var acts = NarrativeActs(notes, latinNames);
        var dates = births.Dates + acts.Sum(x => EventDate().Count(x.Sentence));
        var events = acts.SelectMany(x => EventDate().Matches(x.Sentence)
            .Where(m => !NotADate().IsMatch(x.Sentence.AsSpan(m.Index + m.Length))).SelectMany(DatesOf)
            .Select(on => new Event(on, x.Act, NotesEventWords.Place(notes.Location, x.Part.Label, x.Number))));
        var years = Digits().Matches(notes.Raw).Where(m => m.Length == 4).Select(m => int.Parse(m.ValueSpan, provider: CultureInfo.InvariantCulture)).ToList();
        var over = dates > NotesEventWords.MaxDates;
        return new(over ? [] : [.. events.Where(e => e.On.IsRealDate(asOf))], [.. births.All.Where(b => b.IsRealDate(asOf))], statesAge,
            [.. births.OfPerson.Where(e => e.On.IsRealDate(asOf)).Distinct()], years);
    }

    private static List<(ProfileNotePart Part, int Number, string Sentence, string Act)> NarrativeActs(ProfileNotes notes, IReadOnlyList<string> latinNames) =>
        [.. notes.Parts.Where(x => NotesEventWords.ReadLabels.Contains(x.Label))
            .SelectMany(part => NotesSentences.Of(part.Text).Select((s, i) => (Part: part, Number: i + 1, s.Sentence))).Where(x => RefersToPerson(x.Sentence, latinNames))
            .Select(x => (x.Part, x.Number, x.Sentence, Act: EventAct(x.Sentence))).Where(x => x.Act is not null && !NamedByYear().IsMatch(x.Sentence)).Select(x => (x.Part, x.Number, x.Sentence, x.Act!.Value.Word))];

    private sealed class BirthMentions(ProfileNotes notes, IReadOnlyList<string> latinNames)
    {
        public int Dates { get; private set; }
        public List<PartialDate> All { get; } = [];
        public List<Event> OfPerson { get; } = [];

        public void ReadPart(ProfileNotePart part, string withLineBreaks)
        {
            if (!NotesSentences.MayHoldBirth(part.Text) && !NotesSentences.MayHoldBirth(withLineBreaks)) return;
            var spans = NotesSentences.Of(part.Text, cjkEnds: true).ToList();
            var froms = spans.Select(s => s.From).ToArray();
            foreach (var span in spans) Dates += ReadSentence(part, froms, span);
            foreach (var span in NotesSentences.Of(withLineBreaks, lineEnds: true, cjkEnds: true).Concat(NotesSentences.BirthLineOpenings(withLineBreaks)))
                ReadSentence(part, froms, span);
        }

        private int ReadSentence(ProfileNotePart part, int[] froms, NotesSentences.Span span)
        {
            var (at, sentence) = span;
            if (!HasAny(sentence, NotesEventWords.Births)) return 0;
            var mentions = AnyDate().Matches(sentence);
            All.AddRange(mentions.SelectMany(DatesOf));
            if (!NotesEventWords.ReadLabels.Contains(part.Label) || PersonBirth(sentence, latinNames) is not var (word, on)) return mentions.Count;
            var found = Array.BinarySearch(froms, at);
            var n = Math.Max(1, found >= 0 ? found + 1 : ~found);
            OfPerson.AddRange(on.Select(d => new Event(d, word, NotesEventWords.Place(notes.Location, part.Label, n))));
            return mentions.Count;
        }
    }

    internal static string[] WithLineBreaks(ProfileNotes notes)
    {
        var flat = notes.Raw.Replace('\n', ' ');
        var from = 0;
        return [.. notes.Parts.Select(p =>
        {
            if (p.Label is { } label && flat.IndexOf(label, from, StringComparison.Ordinal) is var l and >= 0) from = l + label.Length;
            var at = flat.IndexOf(p.Text, from, StringComparison.Ordinal);
            if (at < 0) return p.Text;
            from = at + p.Text.Length;
            return notes.Raw.Substring(at, p.Text.Length);
        })];
    }

    private static (string Word, List<PartialDate> On)? PersonBirth(string sentence, IReadOnlyList<string> latinNames)
    {
        if (FirstAt(sentence, NotesEventWords.Births) is not { } birth || HasAny(sentence, NotesEventWords.OtherPersons) || HasAny(sentence, NotesEventWords.Reviews)
            || HasAny(sentence, NotesEventWords.Negations) || HasAny(sentence, NotesEventWords.Hypotheses)
            || FirstAt(sentence, NotesEventWords.OtherSubjects) is { At: var other } && other < birth.At) return null;
        var before = sentence[..birth.At];
        before = before[..BirthLead().Match(before).Index].TrimStart();
        before = before[Honorific().Match(before).Length..];
        if (!latinNames.Any(n => n.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries).Length >= 2 && before.Equals(n, StringComparison.OrdinalIgnoreCase))) return null;
        var after = sentence[(birth.At + birth.Word.Length)..];
        var date = AnyDate().Match(after);
        return date.Success && DateLead().IsMatch(after[..date.Index]) ? (birth.Word, DatesOf(date).ToList()) : null;
    }

    private static IEnumerable<PartialDate> DatesOf(Match date)
    {
        var month = date.Groups["m"].Success ? Array.IndexOf(Months, date.Groups["m"].Value[..3].ToUpperInvariant()) + 1 : Number(date, "n");
        var day = month is null ? null : Number(date, "d");
        var monthAndDay = string.Concat(new[] { month, day }.OfType<int>().Select(part => $"-{part}"));
        return YearGroups.Where(g => date.Groups[g].Success).Select(g => PartialDate.Parse(date.Groups[g].Value + monthAndDay)).OfType<PartialDate>();
    }

    private static int? Number(Match date, string group) =>
        date.Groups[group].Success ? int.Parse(date.Groups[group].ValueSpan, provider: CultureInfo.InvariantCulture) : null;

    private static (string Word, int At)? EventAct(string sentence)
    {
        if (HasAny(sentence, NotesEventWords.OtherPersons) || HasAny(sentence, NotesEventWords.Reviews)
            || HasAny(sentence, NotesEventWords.Negations) || HasAny(sentence, NotesEventWords.Hypotheses) || HasAny(sentence, NotesEventWords.Births)) return null;
        if (FirstAt(sentence, NotesEventWords.Acts) is not { } act) return null;
        return FirstAt(sentence, NotesEventWords.OtherSubjects) is { } other && other.At < act.At ? null : act;
    }

    [GeneratedRegex("(?:'s|’s)?\\s*[,(:-]?\\s*(?:(?:who\\s+)?(?:was|is)\\s+)?(?:date\\s+of\\s+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex BirthLead();

    [GeneratedRegex("^\\s*[:-]?\\s*(?:(?:on|in|is|was)\\s+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DateLead();

    [GeneratedRegex("^(?:(?:Mr|Mrs|Ms|Miss|Dr|Prof)\\.?\\s+)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Honorific();

    [GeneratedRegex("[0-9]+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Digits();

    internal static bool RefersToPerson(string sentence, IReadOnlyList<string> latinNames)
    {
        if (HasAny(sentence, [.. latinNames]) || HasAny(sentence, NotesEventWords.Pronouns)) return true;
        var tokens = latinNames.SelectMany(x => x.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(t => t.Count(char.IsLetter) >= 3);
        return tokens.Any(t => Whole(sentence, t, StringComparison.OrdinalIgnoreCase).Any(at => char.IsUpper(sentence[at])));
    }

    private static bool HasAny(string sentence, string[] words) => FirstAt(sentence, words) is not null;

    private static (string Word, int At)? FirstAt(string sentence, string[] words)
    {
        var found = words.Select(w => (Word: w, At: Whole(sentence, w, StringComparison.OrdinalIgnoreCase).FirstOrDefault(-1))).Where(x => x.At >= 0).ToList();
        return found.Count == 0 ? null : found.MinBy(x => x.At);
    }

    private static IEnumerable<int> Whole(string s, string w, StringComparison comparison) =>
        Occurrences(s, w, comparison).Where(at => (at == 0 || !char.IsLetterOrDigit(s[at - 1]))
            && (at + w.Length == s.Length || !char.IsLetterOrDigit(s[at + w.Length]) || !char.IsLetterOrDigit(w[^1])));

    private static IEnumerable<int> Occurrences(string s, string w, StringComparison comparison)
    {
        for (var at = s.IndexOf(w, comparison); at >= 0; at = s.IndexOf(w, at + 1, comparison)) yield return at;
    }

    [GeneratedRegex("\\b(?:" + FullDates + "|between " + Year + " and " + Year2 + "|from " + Year + " (?:to|until|through|till) " + Year2
        + "|(?:(?:early|mid|late)[- ]|(?:in|since|during|by|until|till|before|after|around) (?:the )?(?:year )?)" + Year + ")\\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex EventDate();

    [GeneratedRegex("^(?:[,./-]\\d|\\s*(?:%|\\$|USD|NTD|TWD|NT\\$|RMB|HKD|EUR|dollars?|yuan|euros?|people|persons|shares|units|kg|tons?|items|times|million|billion|thousand)\\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NotADate();

    [GeneratedRegex("\\b(?:" + FullDates + "|" + Year + ")\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex AnyDate();

    [GeneratedRegex("\\baged?:? ?\\d{1,3}\\b|\\b\\d{1,3}[- ]years?[- ]old\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex StatedAge();

    [GeneratedRegex("\\b(?:19|20)\\d{2} (?:(?:[A-Z][A-Za-z&-]*|and|of|on|the) ){0,5}(?:Act|Law|Ordinance|Code|Regulations?|Amendments?|Convention|Directive|Olympics|Games|Cup|Expo|[Ee]lections?|[Cc]ensus)\\b"
        + "|\\b(?:Act|Law|Ordinance|Code) of (?:19|20)\\d{2}\\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NamedByYear();
}
