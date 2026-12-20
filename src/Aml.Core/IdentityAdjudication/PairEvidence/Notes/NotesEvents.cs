using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.IdentityAdjudication.PairEvidence.Notes;

/// <summary>
/// docs/domain/identity-rules.md#implausible-age-at-a-dated-document; when unsure, a sentence is skipped. NonBacktracking,
/// no match timeout: the size guard bounds the cost (extraction-and-normalization.md#profile-notes).
/// </summary>
public static partial class NotesEvents
{
    public sealed record Event(PartialDate On, string Act, string Location)
    {
        internal static IEnumerable<Event> In(string sentence, string act, string location) =>
            DateMention().Matches(sentence).Where(m => !NotADate().IsMatch(sentence.AsSpan(m.Index + m.Length)))
                .SelectMany(ToDates).Select(on => new Event(on, act, location));
    }

    private static string Place(ProfileNotes notes, ProfileNotePart part, int number) => NotesEventWords.Place(notes.Location, part.Label, number);

    /// <summary>BirthDates whatever the sentence's subject (the guard); PersonBirths strictly the Profile person's.</summary>
    public sealed record Reading(IReadOnlyList<Event> Events, IReadOnlyList<PartialDate> BirthDates, bool StatesAge, IReadOnlyList<Event> PersonBirths, IReadOnlyList<int> Years);

    /// <returns>Null when the notes are over <see cref="ProfileNotes.MaxCharacters"/>: not read (the caller fails closed).</returns>
    public static Reading? Read(ProfileNotes notes, IReadOnlyList<string> latinNames, DateOnly? asOf = null)
    {
        if (notes.Raw.Length > ProfileNotes.MaxCharacters) return null;
        // Over the whole notes whatever the part or subject: it can only silence the hint.
        var statesAge = StatedAge().IsMatch(notes.Raw);
        var births = new BirthMentions(notes, latinNames);
        foreach (var (part, text) in notes.Parts.Zip(WithLineBreaks(notes))) births.ReadPart(part, text);
        var acts = NarrativeActs(notes, latinNames);
        // Birth and event mentions together make the maximum, one that NotADate drops too.
        var dates = births.Dates + acts.Sum(x => DateMention().Count(x.Sentence));
        var events = acts.SelectMany(x => Event.In(x.Sentence, x.Act, Place(notes, x.Part, x.Number)));
        var years = Digits().Matches(notes.Raw).Where(m => m.Length == 4).Select(m => int.Parse(m.ValueSpan, provider: CultureInfo.InvariantCulture)).ToList();
        var over = dates > NotesEventWords.MaxDates;
        return new(over ? [] : [.. events.Where(e => e.On.IsRealDate(asOf))], [.. births.All.Where(b => b.IsRealDate(asOf))], statesAge,
            [.. births.OfPerson.Where(e => e.On.IsRealDate(asOf)).Distinct()], years);
    }

    private static List<(ProfileNotePart Part, int Number, string Sentence, string Act)> NarrativeActs(ProfileNotes notes, IReadOnlyList<string> latinNames) =>
        [.. notes.Parts.Where(x => NotesEventWords.ReadLabels.Contains(x.Label))
            .SelectMany(part => Sentences(part.Text).Select((sentence, i) => (Part: part, Number: i + 1, Sentence: sentence, Act: EventAct(sentence, latinNames))))
            .Where(x => x.Act is not null).Select(x => (x.Part, x.Number, x.Sentence, x.Act!.Value.Word))];

    /// <summary>
    /// Births are read generously, since they only block an automatic MATCH: a line break may be a wrapped line or a sentence
    /// end, so every reading counts; dates are counted on the first only.
    /// </summary>
    private sealed class BirthMentions(ProfileNotes notes, IReadOnlyList<string> latinNames)
    {
        public int Dates { get; private set; }
        public List<PartialDate> All { get; } = [];
        public List<Event> OfPerson { get; } = [];

        public void ReadPart(ProfileNotePart part, string withLineBreaks)
        {
            // Skipping a part with no birth word changes nothing but the cost.
            if (!MayHoldBirth(part.Text) && !MayHoldBirth(withLineBreaks)) return;
            var spans = SentenceSpans(part.Text, cjkEnds: true).ToList();
            // Ascending, so a sentence's place is found by binary search and the reading stays linear.
            var froms = spans.Select(s => s.From).ToArray();
            foreach (var (from, sentence) in spans) ReadSentence(part, froms, from, sentence, counted: true);
            foreach (var (from, sentence) in SentenceSpans(withLineBreaks, lineEnds: true, cjkEnds: true).Concat(LineOpenings(withLineBreaks)))
                ReadSentence(part, froms, from, sentence, counted: false);
        }

        private void ReadSentence(ProfileNotePart part, int[] froms, int at, string sentence, bool counted)
        {
            if (!HasAny(sentence, NotesEventWords.Births)) return;
            var mentions = AnyDate().Matches(sentence);
            if (counted) Dates += mentions.Count;
            All.AddRange(mentions.SelectMany(ToDates));
            if (!NotesEventWords.ReadLabels.Contains(part.Label) || PersonBirth(sentence, latinNames) is not var (word, on)) return;
            var found = Array.BinarySearch(froms, at);
            var n = Math.Max(1, found >= 0 ? found + 1 : ~found);
            OfPerson.AddRange(on.Select(d => new Event(d, word, Place(notes, part, n))));
        }
    }

    /// <summary>The reader joins wrapped lines with a space; the breaks are taken back from <see cref="ProfileNotes.Raw"/>.</summary>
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

    /// <summary>Strict, since it records a conflict: a pronoun or label alone is not enough, as "DOB: 1950" may follow a relative.</summary>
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
        var m = AnyDate().Match(after);
        return m.Success && DateLead().IsMatch(after[..m.Index]) ? (birth.Word, ToDates(m).ToList()) : null;
    }

    private static (string Word, int At)? EventAct(string sentence, IReadOnlyList<string> latinNames)
    {
        if (!RefersToPerson(sentence, latinNames) || HasAny(sentence, NotesEventWords.OtherPersons) || HasAny(sentence, NotesEventWords.Reviews)
            || HasAny(sentence, NotesEventWords.Negations) || HasAny(sentence, NotesEventWords.Hypotheses) || HasAny(sentence, NotesEventWords.Births)
            || NamedByYear().IsMatch(sentence)) return null;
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

    // A dot after these ends no sentence (Mr. Chang, Chang Jr. was …).
    private static readonly string[] Abbreviations = ["Mr", "Mrs", "Ms", "Dr", "Prof", "Jr", "Sr", "St"];

    private static bool IsAbbreviationDot(string text, int dot)
    {
        var from = dot;
        while (from > 0 && char.IsLetter(text[from - 1])) from--;
        return Abbreviations.Contains(text[from..dot], StringComparer.Ordinal);
    }

    /// <summary>A two-letter token (An, Li) alone never identifies the person.</summary>
    internal static bool RefersToPerson(string sentence, IReadOnlyList<string> latinNames)
    {
        if (HasAny(sentence, [.. latinNames]) || HasAny(sentence, NotesEventWords.Pronouns)) return true;
        var tokens = latinNames.SelectMany(x => x.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(t => t.Count(char.IsLetter) >= 3);
        return tokens.Any(t => Whole(sentence, t, StringComparison.OrdinalIgnoreCase).Any(at => char.IsUpper(sentence[at])));
    }

    private static IEnumerable<string> Sentences(string text, bool lineEnds = false) => SentenceSpans(text, lineEnds).Select(s => s.Text);

    // "Sample Co. was" and "His father, Mr. Chang …" stay whole: a wrong split could drop a person reference.
    private static IEnumerable<(int From, string Text)> SentenceSpans(string text, bool lineEnds = false, bool cjkEnds = false)
    {
        int[] ends = [.. Enumerable.Range(0, text.Length).Where(i => EndsSentence(text, i, lineEnds, cjkEnds)), text.Length];
        return ends.Select((to, k) => (From: k == 0 ? 0 : ends[k - 1] + 1, To: to)).Where(s => s.To > s.From).Select(s => (s.From, text[s.From..s.To]));
    }

    private static bool EndsSentence(string text, int i, bool lineEnds, bool cjkEnds)
    {
        var c = text[i];
        return c is ';' || (lineEnds && c == '\n') || (cjkEnds && TextCharacters.IsCjkSentenceEnd(c))
            || (c is '.' or '!' or '?' && i + 2 < text.Length && char.IsWhiteSpace(text[i + 1]) && (char.IsUpper(text[i + 2]) || text[i + 2] is '"' or '(')
                && !(c == '.' && IsAbbreviationDot(text, i)));
    }

    private const int MaxLineStartLookAhead = 300;

    private const int MaxWrappedLines = 4;

    private static IEnumerable<(int From, string Text)> LineOpenings(string text)
    {
        List<int> starts = [0];
        for (var at = text.IndexOf('\n', StringComparison.Ordinal); at >= 0; at = text.IndexOf('\n', at + 1)) starts.Add(at + 1);
        return from l in Enumerable.Range(0, starts.Count)
               where MayHoldBirth(text.AsSpan(starts[l], Math.Min(MaxLineStartLookAhead, text.Length - starts[l])))
               from end in Enumerable.Range(l, MaxWrappedLines).Select(j => j + 1 < starts.Count ? starts[j + 1] - 1 : text.Length)
                   .Append(text.Length).Distinct()
               let first = SentenceSpans(LookAhead(text, starts[l], end), cjkEnds: true).FirstOrDefault()
               where first.Text is not null
               select (starts[l], first.Text);
    }
    // A token the bound would cut is left out whole, so no partial date or word is read.
    private static string LookAhead(string text, int from, int to)
    {
        var end = Math.Min(to, from + MaxLineStartLookAhead);
        if (end < to && !char.IsWhiteSpace(text[end]) && text.LastIndexOfAny([' ', '\n'], end - 1, end - from) is var space)
            end = space < from ? from : space;
        return text[from..end].Replace('\n', ' ');
    }

    private static bool HasAny(string sentence, string[] words) => FirstAt(sentence, words) is not null;

    // A span cannot be captured by a query's lambda.
    private static bool MayHoldBirth(ReadOnlySpan<char> text)
    {
        var words = NotesEventWords.Births;
        var i = 0;
        while (i < words.Length && !text.Contains(words[i], StringComparison.OrdinalIgnoreCase)) i++;
        return i < words.Length;
    }

    /// <summary>The word found earliest in the sentence; of two at one place, the one listed first.</summary>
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

    private static IEnumerable<PartialDate> ToDates(Match m)
    {
        int? month = m.Groups["m"].Success ? Array.IndexOf(Months, m.Groups["m"].Value[..3].ToUpperInvariant()) + 1
            : m.Groups["n"].Success ? int.Parse(m.Groups["n"].ValueSpan, provider: CultureInfo.InvariantCulture) : null;
        int? day = m.Groups["d"].Success ? int.Parse(m.Groups["d"].ValueSpan, provider: CultureInfo.InvariantCulture) : null;
        return YearGroups.Where(g => m.Groups[g].Success).Select(g => m.Groups[g].Value)
            .Select(year => PartialDate.Parse(month is null ? year : day is null ? $"{year}-{month}" : $"{year}-{month}-{day}"))
            .OfType<PartialDate>();
    }

    private static readonly string[] YearGroups = ["y", "y2"];

    private static readonly string[] Months = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];

    private const string Month = "(?<m>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\\.?";
    // [0-9], not \d: extraction-and-normalization.md#text-cleaning.
    private const string Year = "(?<y>(?:19|20)[0-9]{2})";
    private const string Year2 = "(?<y2>(?:19|20)[0-9]{2})";
    private const string FullDates = "(?<d>[0-9]{1,2})(?:st|nd|rd|th)?[ -]" + Month + "[ ,-]{1,3}" + Year + "|" + Month + " (?<d>[0-9]{1,2})(?:st|nd|rd|th)?,? " + Year
        + "|" + Month + ",? " + Year + "|" + Year + "[-/](?<n>[0-9]{1,2})[-/](?<d>[0-9]{1,2})";

    // The only way a number becomes an event year: a bare number (USD 2000, Case 2005-123) is no date.
    [GeneratedRegex("\\b(?:" + FullDates + "|between " + Year + " and " + Year2 + "|from " + Year + " (?:to|until|through|till) " + Year2
        + "|(?:(?:early|mid|late)[- ]|(?:in|since|during|by|until|till|before|after|around) (?:the )?(?:year )?)" + Year + ")\\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DateMention();

    [GeneratedRegex("^(?:[,./-]\\d|\\s*(?:%|\\$|USD|NTD|TWD|NT\\$|RMB|HKD|EUR|dollars?|yuan|euros?|people|persons|shares|units|kg|tons?|items|times|million|billion|thousand)\\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NotADate();

    // In a birth sentence any written date counts, a bare year too (DOB: 1980, born 1980).
    [GeneratedRegex("\\b(?:" + FullDates + "|" + Year + ")\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex AnyDate();

    [GeneratedRegex("\\baged?:? ?\\d{1,3}\\b|\\b\\d{1,3}[- ]years?[- ]old\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex StatedAge();

    // A law or an event named by its year (the 2008 Olympics): its year is no event of the person.
    [GeneratedRegex("\\b(?:19|20)\\d{2} (?:(?:[A-Z][A-Za-z&-]*|and|of|on|the) ){0,5}(?:Act|Law|Ordinance|Code|Regulations?|Amendments?|Convention|Directive|Olympics|Games|Cup|Expo|[Ee]lections?|[Cc]ensus)\\b"
        + "|\\b(?:Act|Law|Ordinance|Code) of (?:19|20)\\d{2}\\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NamedByYear();
}
