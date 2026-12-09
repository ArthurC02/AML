using System.Globalization;
using System.Text.RegularExpressions;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// Dated events and birth dates of the Profile person read from the vendor's English notes, for the advisory implausible age
/// (identity-adjudication.md#implausible-age-at-a-dated-document-advisory; extraction-and-normalization.md#profile-notes).
/// Only the narrative parts are read (<see cref="NotesEventWords.ReadLabels"/>), sentence by sentence. A sentence gives
/// events when it refers to the Profile person (<see cref="RefersToPerson"/>), names no relative, associate or company
/// (<see cref="NotesEventWords.OtherPersons"/>) and no other party before its act word
/// (<see cref="NotesEventWords.OtherSubjects"/>), is no review, negation, hypothesis or birth, names no law or event by year,
/// and holds an act word (<see cref="NotesEventWords.Acts"/>): each date written in a date context is then an event
/// (<see cref="DateMention"/>). Birth dates and stated ages are read over the whole notes; a birth date the narrative parts
/// state for the Profile person, read strictly (<see cref="PersonBirth"/>), may give the review note NOTES_BIRTH_DATE_CONFLICT
/// (<see cref="HardConflictGate.NotesBirthFacts"/>). When unsure, a sentence is skipped. Over
/// <see cref="NotesEventWords.MaxDates"/> date mentions (birth and event together) no event, the birth dates still read.
/// Notes over <see cref="ProfileNotes.MaxCharacters"/> are not read (null). The patterns are NonBacktracking, linear in the
/// text, and have no match timeout; every loop is linear too. The size guard bounds the cost (447 ms of processor time
/// measured at the cap on the slowest invented shape, Release), so the reading never depends on machine load.
/// </summary>
public static partial class NotesEvents
{
    /// <summary>An event: its date at the precision written, the act word read, and the sentence's place in the notes.</summary>
    public sealed record Event(PartialDate On, string Act, string Location)
    {
        /// <summary>
        /// The events a sentence that gives events (<see cref="EventAct"/>) states, in order: each date written in a date
        /// context (<see cref="DateMention"/>) that no unit or number follows (<see cref="NotADate"/>), at the precision
        /// written, with the act word read and the sentence's place.
        /// </summary>
        internal static IEnumerable<Event> In(string sentence, string act, string location) =>
            DateMention().Matches(sentence).Where(m => !NotADate().IsMatch(sentence.AsSpan(m.Index + m.Length)))
                .SelectMany(ToDates).Select(on => new Event(on, act, location));
    }

    // A sentence's place in the notes: the notes' place, the part's label (附註 before the first) and the sentence's number in its part.
    private static string Place(ProfileNotes notes, ProfileNotePart part, int number) => $"{notes.Location} {part.Label ?? "附註"} 第 {number} 句";

    /// <summary>
    /// What the notes say of the person's time line: the events, the birth dates in any birth sentence whatever its subject
    /// (the guard), the birth dates strictly attributed to the Profile person (<see cref="PersonBirth"/>; Act holds the birth
    /// word read), whether an age is stated anywhere, and every four-digit number of the raw text, date context or not.
    /// </summary>
    public sealed record Reading(IReadOnlyList<Event> Events, IReadOnlyList<PartialDate> BirthDates, bool StatesAge, IReadOnlyList<Event> PersonBirths, IReadOnlyList<int> Years);

    /// <param name="asOf">The analysis date: a date after it is no event nor birth date (<see cref="PartialDate.IsRealDate"/>);
    /// without it no future bound applies.</param>
    /// <returns>Null when the notes are over <see cref="ProfileNotes.MaxCharacters"/>: not read (the caller fails closed).</returns>
    public static Reading? Read(ProfileNotes notes, IReadOnlyList<string> latinNames, DateOnly? asOf = null)
    {
        if (notes.Raw.Length > ProfileNotes.MaxCharacters) return null;
        var events = new List<Event>();
        var births = new List<PartialDate>();
        var personBirths = new List<Event>();
        var dates = 0;
        // The guards, over the whole notes whatever the part or subject: they can only silence the hint.
        var statesAge = StatedAge().IsMatch(notes.Raw);
        // Births are read generously, since they only block an automatic MATCH; each line break may be a space (a wrapped
        // line) or a sentence end (a new line): read with every break a space, with every break an end, and from each line
        // start the first sentence of the rest and of the text up to each of the next MaxWrappedLines line breaks, breaks as
        // spaces (a statement that opens a line, wraps and may end at a break), the union of all; the date count only on
        // the first reading. A sentence's place is that of the first reading's sentence it starts in. 。！？； end a birth
        // sentence too (English notes written with CJK punctuation); events keep their own sentence ends.
        foreach (var (part, text) in notes.Parts.Zip(WithLineBreaks(notes)))
        {
            // Every reading reads a piece of the part, so a part (or a line start's window) with no birth word anywhere
            // in it can give none: skipping it changes nothing but the cost.
            if (!MayHoldBirth(part.Text) && !MayHoldBirth(text)) continue;
            var spans = SentenceSpans(part.Text, cjkEnds: true).ToList();
            // Where each sentence of the first reading starts, ascending: a sentence's place is found by binary search, so
            // the reading stays linear in the sentences.
            var froms = spans.Select(s => s.From).ToArray();
            foreach (var (from, sentence) in spans) ReadBirth(part, froms, from, sentence, counted: true);
            foreach (var (from, sentence) in SentenceSpans(text, lineEnds: true, cjkEnds: true).Concat(LineOpenings(text)))
                ReadBirth(part, froms, from, sentence, counted: false);
        }

        void ReadBirth(ProfileNotePart part, int[] froms, int at, string sentence, bool counted)
        {
            if (!HasAny(sentence, NotesEventWords.Births)) return;
            // Over the maximum the birth dates are still read: they only block an automatic MATCH, the cautious side.
            foreach (Match m in AnyDate().Matches(sentence))
            {
                if (counted) dates++;
                births.AddRange(ToDates(m));
            }
            if (!NotesEventWords.ReadLabels.Contains(part.Label) || PersonBirth(sentence, latinNames) is not var (word, on)) return;
            // The number of first-reading sentences starting at or before at (the starts are distinct and ascending).
            var found = Array.BinarySearch(froms, at);
            var n = Math.Max(1, found >= 0 ? found + 1 : ~found);
            personBirths.AddRange(on.Select(d => new Event(d, word, Place(notes, part, n))));
        }

        // The narrative parts' sentences in order, each with its number in its part.
        var narrative = notes.Parts.Where(x => NotesEventWords.ReadLabels.Contains(x.Label))
            .SelectMany(part => Sentences(part.Text).Select((sentence, i) => (Part: part, Number: i + 1, Sentence: sentence)));
        foreach (var (part, n, sentence) in narrative)
        {
            if (EventAct(sentence, latinNames) is not { } act) continue;
            // The count goes on: birth and event mentions together make the maximum, one that is no date (NotADate) too.
            dates += DateMention().Count(sentence);
            events.AddRange(Event.In(sentence, act.Word, Place(notes, part, n)));
        }
        var years = Digits().Matches(notes.Raw).Where(m => m.Length == 4).Select(m => int.Parse(m.ValueSpan, provider: CultureInfo.InvariantCulture)).ToList();
        // Over the maximum no narrative dates a person so often: no event (no hint); the birth facts stay, as
        // counter-evidence to the direct match.
        var over = dates > NotesEventWords.MaxDates;
        return new(over ? [] : [.. events.Where(e => e.On.IsRealDate(asOf))], [.. births.Where(b => b.IsRealDate(asOf))], statesAge,
            [.. personBirths.Where(e => e.On.IsRealDate(asOf)).Distinct()], years);
    }

    /// <summary>
    /// Each part's text with its line breaks: the reader joins wrapped lines with a space (<see cref="ProfileNotePart.Text"/>,
    /// stored as read), so the breaks are taken back from <see cref="ProfileNotes.Raw"/>, which that joined text matches
    /// character for character. Each part is looked for after its label, so a text that repeats its own label
    /// (Last Reviewed Date: Last Reviewed Date) maps to the text, not the label. A part not found in the raw notes (built by
    /// hand) is kept as it is.
    /// </summary>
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

    /// <summary>
    /// A birth sentence that states the Profile person's own birth date, read strictly since it records a conflict
    /// (identity-adjudication.md#birth-date-stated-in-the-profile-notes): the sentence begins with a whole Latin name form of at least two tokens
    /// (split at a space or hyphen), after an optional honorific only (Mr, Mrs, Ms, Miss, Dr, Prof), and the birth word
    /// follows it, joined only by 's, a comma, a bracket or colon, (who) was / is and date of ("Chang Wen-hua, born 1965",
    /// "Mr. Chang Wen-hua (DOB: 12 March 1965)", "Chang Wen-hua was born on 12 March 1965", "Chang Wen-hua's date of birth
    /// is 1965-03-12"); the first date right after the word (after on, in, is, was or a colon only) is the birth date. Any
    /// other word before the name (a different, the other, Lin, Wu …) leaves the sentence unread, whatever it says; so does a
    /// pronoun or a label alone: the notes' lines are joined into one text, so "DOB: 1950" or "He was born in 1950" may follow
    /// a relative. The sentence names no relative, associate, company or namesake (<see cref="NotesEventWords.OtherPersons"/>),
    /// no other party before the birth word, no review, negation or hypothesis. The reader has made every whitespace run one
    /// space (a tab, an ideographic or no-break space inside the name included).
    /// </summary>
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

    /// <summary>
    /// The sentence gives events (<see cref="Read"/>): it refers to the Profile person, names no relative, associate or
    /// company, no review, negation, hypothesis or birth and no law or event by year, holds an act word, and no other party
    /// stands before that word. The act word read, or null.
    /// </summary>
    private static (string Word, int At)? EventAct(string sentence, IReadOnlyList<string> latinNames)
    {
        if (!RefersToPerson(sentence, latinNames) || HasAny(sentence, NotesEventWords.OtherPersons) || HasAny(sentence, NotesEventWords.Reviews)
            || HasAny(sentence, NotesEventWords.Negations) || HasAny(sentence, NotesEventWords.Hypotheses) || HasAny(sentence, NotesEventWords.Births)
            || NamedByYear().IsMatch(sentence)) return null;
        if (FirstAt(sentence, NotesEventWords.Acts) is not { } act) return null;
        // Another party standing before the act word may be its subject (a victim said he was defrauded).
        return FirstAt(sentence, NotesEventWords.OtherSubjects) is { } other && other.At < act.At ? null : act;
    }

    // What may stand between the name and the birth word: 's, a comma, bracket, colon or dash, (who) was / is, date of.
    [GeneratedRegex("(?:'s|’s)?\\s*[,(:-]?\\s*(?:(?:who\\s+)?(?:was|is)\\s+)?(?:date\\s+of\\s+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex BirthLead();

    // What may stand between the birth word and its date: a colon, a dash, a space, on, in, is, was.
    [GeneratedRegex("^\\s*[:-]?\\s*(?:(?:on|in|is|was)\\s+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DateLead();

    // The only words that may stand before the name at the start of a birth sentence.
    [GeneratedRegex("^(?:(?:Mr|Mrs|Ms|Miss|Dr|Prof)\\.?\\s+)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Honorific();

    // A run of ASCII digits; four of them are a year for the near-year guard, whatever surrounds them.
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

    /// <summary>
    /// The sentence refers to the Profile person: a whole Latin name form (any case), a token of one of at least three
    /// letters written capitalised, or he / she. A two-letter token (An, Li) alone never identifies the person.
    /// </summary>
    internal static bool RefersToPerson(string sentence, IReadOnlyList<string> latinNames)
    {
        if (HasAny(sentence, [.. latinNames]) || HasAny(sentence, NotesEventWords.Pronouns)) return true;
        var tokens = latinNames.SelectMany(x => x.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(t => t.Count(char.IsLetter) >= 3);
        return tokens.Any(t => Whole(sentence, t, StringComparison.OrdinalIgnoreCase).Any(at => char.IsUpper(sentence[at])));
    }

    // Sentence ends: ; always; a line break only when lineEnds (else a space: wrapped lines are one text); . ! ? when whitespace and a capital, a quote or a bracket follow
    // (so "Sample Co. was" stays one sentence, "Co. Ltd" is split, which can only drop a sentence's person reference); never
    // a dot after an honorific or suffix (Mr, Mrs, Ms, Dr, Prof, Jr, Sr, St), so "His father, Mr. Chang …" stays whole.
    private static IEnumerable<string> Sentences(string text, bool lineEnds = false) => SentenceSpans(text, lineEnds).Select(s => s.Text);

    // The sentences with where each starts in the text; with cjkEnds 。！？； end a sentence too.
    private static IEnumerable<(int From, string Text)> SentenceSpans(string text, bool lineEnds = false, bool cjkEnds = false)
    {
        var from = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var end = c is ';' || (lineEnds && c == '\n') || (cjkEnds && TextCharacters.IsCjkSentenceEnd(c))
                || (c is '.' or '!' or '?' && i + 2 < text.Length && char.IsWhiteSpace(text[i + 1]) && (char.IsUpper(text[i + 2]) || text[i + 2] is '"' or '(')
                    && !(c == '.' && IsAbbreviationDot(text, i)));
            if (!end) continue;
            if (i > from) yield return (from, text[from..i]);
            from = i + 1;
        }
        if (from < text.Length) yield return (from, text[from..]);
    }

    /// <summary>How far after a line start the birth reading looks for the first sentence that opens there (characters, after
    /// whitespace runs are collapsed).</summary>
    private const int MaxLineStartLookAhead = 300;

    /// <summary>The most lines a birth statement that opens a line and ends at a line break is read over.</summary>
    private const int MaxWrappedLines = 4;

    /// <summary>
    /// The statements that open a line of a part's text and may wrap, each with its line start: from each line start whose
    /// next <see cref="MaxLineStartLookAhead"/> characters hold a birth word, the first sentence of the text up to each of
    /// the next <see cref="MaxWrappedLines"/> lines' ends and up to the part's end, line breaks as spaces (<see cref="LookAhead"/>).
    /// </summary>
    private static IEnumerable<(int From, string Text)> LineOpenings(string text)
    {
        List<int> starts = [0];
        for (var at = text.IndexOf('\n', StringComparison.Ordinal); at >= 0; at = text.IndexOf('\n', at + 1)) starts.Add(at + 1);
        return from l in Enumerable.Range(0, starts.Count)
               where MayHoldBirth(text.AsSpan(starts[l], Math.Min(MaxLineStartLookAhead, text.Length - starts[l])))
               from end in Enumerable.Range(l, Math.Min(MaxWrappedLines, starts.Count - l)).Select(j => j + 1 < starts.Count ? starts[j + 1] - 1 : text.Length)
                   .Append(text.Length).Distinct()
               let first = SentenceSpans(LookAhead(text, starts[l], end), cjkEnds: true).FirstOrDefault()
               where first.Text is not null
               select (starts[l], first.Text);
    }
    /// <summary>
    /// text[from..to] with its line breaks as spaces, at most <see cref="MaxLineStartLookAhead"/> characters (the reader has
    /// already made every whitespace run one space or one line break); a token the bound would cut is left out whole, so no
    /// partial date or word is read.
    /// </summary>
    private static string LookAhead(string text, int from, int to)
    {
        var end = Math.Min(to, from + MaxLineStartLookAhead);
        if (end < to && !char.IsWhiteSpace(text[end]) && text.LastIndexOfAny([' ', '\n'], end - 1, end - from) is var space)
            end = space < from ? from : space;
        return text[from..end].Replace('\n', ' ');
    }

    private static bool HasAny(string sentence, string[] words) => FirstAt(sentence, words) is not null;

    // A birth word anywhere in the text, whole or not: what every birth reading needs first (no birth word holds a space).
    private static bool MayHoldBirth(ReadOnlySpan<char> text)
    {
        foreach (var w in NotesEventWords.Births)
            if (text.Contains(w, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // The earliest place a listed word or phrase stands whole (no letter or digit on either side), ignoring case.
    private static (string Word, int At)? FirstAt(string sentence, string[] words)
    {
        (string Word, int At)? first = null;
        foreach (var w in words)
        {
            var at = Whole(sentence, w, StringComparison.OrdinalIgnoreCase).FirstOrDefault(-1);
            if (at >= 0 && (first is null || at < first.Value.At)) first = (w, at);
        }
        return first;
    }

    private static IEnumerable<int> Whole(string s, string w, StringComparison comparison)
    {
        for (var at = s.IndexOf(w, comparison); at >= 0; at = s.IndexOf(w, at + 1, comparison))
        {
            var end = at + w.Length;
            if ((at == 0 || !char.IsLetterOrDigit(s[at - 1])) && (end == s.Length || !char.IsLetterOrDigit(s[end]) || !char.IsLetterOrDigit(w[^1]))) yield return at;
        }
    }

    private static IEnumerable<PartialDate> ToDates(Match m)
    {
        int? month = m.Groups["m"].Success ? Array.IndexOf(Months, m.Groups["m"].Value[..3].ToUpperInvariant()) + 1
            : m.Groups["n"].Success ? int.Parse(m.Groups["n"].ValueSpan, provider: CultureInfo.InvariantCulture) : null;
        int? day = m.Groups["d"].Success ? int.Parse(m.Groups["d"].ValueSpan, provider: CultureInfo.InvariantCulture) : null;
        // The date parser checks the calendar; a date after the analysis date is dropped where the notes are read (Read).
        foreach (var g in YearGroups.Where(g => m.Groups[g].Success))
        {
            var year = m.Groups[g].Value;
            var text = g == "y2" || month is null ? year : day is null ? $"{year}-{month}" : $"{year}-{month}-{day}";
            if (PartialDate.Parse(text) is { } on) yield return on;
        }
    }

    private static readonly string[] YearGroups = ["y", "y2"];

    private static readonly string[] Months = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];

    private const string Month = "(?<m>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)\\.?";
    // [0-9], not \d: \d also takes full-width digits and those of other scripts, which int.Parse refuses (an exception).
    private const string Year = "(?<y>(?:19|20)[0-9]{2})";
    private const string Year2 = "(?<y2>(?:19|20)[0-9]{2})";
    private const string FullDates = "(?<d>[0-9]{1,2})(?:st|nd|rd|th)?[ -]" + Month + "[ ,-]{1,3}" + Year + "|" + Month + " (?<d>[0-9]{1,2})(?:st|nd|rd|th)?,? " + Year
        + "|" + Month + ",? " + Year + "|" + Year + "[-/](?<n>[0-9]{1,2})[-/](?<d>[0-9]{1,2})";

    /// <summary>
    /// A date in a date context, the only way a number becomes a year: a full date (12 March 2005, 12-Mar-2005, March 12,
    /// 2005, 2005-03-12), a month and year (March 2005), a span (between 2003 and 2006, from 2003 to 2006), or a year right
    /// after in, since, during, by, until, till, before, after, around, early, mid or late. A bare number (USD 2000, Case
    /// 2005-123, Docket 2005/123) is no date; <see cref="NotADate"/> then drops a context year a unit or a number follows.
    /// </summary>
    [GeneratedRegex("\\b(?:" + FullDates + "|between " + Year + " and " + Year2 + "|from " + Year + " (?:to|until|through|till) " + Year2
        + "|(?:(?:early|mid|late)[- ]|(?:in|since|during|by|until|till|before|after|around) (?:the )?(?:year )?)" + Year + ")\\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex DateMention();

    // Right after a context year: a separator and a digit (2005,000; 2005-123; 2005/123), a currency or a unit (in 2000 shares).
    [GeneratedRegex("^(?:[,./-]\\d|\\s*(?:%|\\$|USD|NTD|TWD|NT\\$|RMB|HKD|EUR|dollars?|yuan|euros?|people|persons|shares|units|kg|tons?|items|times|million|billion|thousand)\\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NotADate();

    // In a birth sentence any written date counts, a bare year too (DOB: 1980, born 1980).
    [GeneratedRegex("\\b(?:" + FullDates + "|" + Year + ")\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex AnyDate();

    // aged 45, age 45, Age: 45, 45-year-old, 45 years old.
    [GeneratedRegex("\\baged?:? ?\\d{1,3}\\b|\\b\\d{1,3}[- ]years?[- ]old\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex StatedAge();

    // A law or an event named by its year: the 2001 Securities and Exchange Act, the Money Laundering Control Act of 2016, the 2008 Olympics, the 2004 election.
    [GeneratedRegex("\\b(?:19|20)\\d{2} (?:(?:[A-Z][A-Za-z&-]*|and|of|on|the) ){0,5}(?:Act|Law|Ordinance|Code|Regulations?|Amendments?|Convention|Directive|Olympics|Games|Cup|Expo|[Ee]lections?|[Cc]ensus)\\b"
        + "|\\b(?:Act|Law|Ordinance|Code) of (?:19|20)\\d{2}\\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NamedByYear();
}
