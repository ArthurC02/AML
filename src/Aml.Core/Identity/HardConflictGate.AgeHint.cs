using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

// The advisory implausible age at a dated document or at an event the Profile notes date (AGE_IMPLAUSIBLE_AT_DOCUMENT):
// no gate rule, a hint carried on the TEMPORAL_ROLE evidence.
public static partial class HardConflictGate
{
    /// <summary>The attached item that grounds the hint: its place (from 1), its header date, the role read and the customer's oldest age that day.</summary>
    public sealed record DocumentAge(int Item, PartialDate On, string Role, int MaxAge);

    /// <summary>
    /// Implausible age at a dated document, advisory (user, 2026-11-27: a hint until real labelled Cases measure it; it is
    /// no hard conflict and never concludes): the customer, born on a known day, was under <see cref="MinimumRoleAge"/> at
    /// most on the header date (to the day) of an attached item in which the rules read for the Profile person, under a full
    /// name form (<see cref="StatedAges.IsFullForm"/>), a role a child cannot hold (<see cref="RoleAChildCannotHold"/>);
    /// a customer born after the header date (a negative age) too. One such item is enough. Silent when the Profile has a
    /// DOB of its own (the birth-date rules decide), and for an item whose stated age is compatible or stated birth date
    /// agrees with the customer's (the item may be about the customer).
    /// </summary>
    public static DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
        ImplausibleAgeAtDocument(s, p, news, NewsStatedCheck.ReadStated(p, news));

    /// <param name="stated">What each item states next to the names (<see cref="NewsStatedCheck.ReadStated"/>), read once for the pair.</param>
    internal static DocumentAge? ImplausibleAgeAtDocument(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<IReadOnlyList<NewsIdentifier>> stated)
    {
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob || p.DatesOfBirth.Count > 0) return null;
        var names = p.Names.Where(StatedAges.IsFullForm).ToList();
        if (names.Count == 0) return null;
        for (var i = 0; i < news.Count; i++)
        {
            if (news[i].PublishedOn is not { Precision: DatePrecision.Day } on || dob.MaxAgeAt(on) >= MinimumRoleAge) continue;
            if (StatedAgeCheck.Check(s, p, news[i])?.Status == ComparisonStatus.Exact
                || NewsStatedCheck.CheckBirthDate(s, p, [stated[i]], null)?.Detail == ReasonCodes.NewsBirthDateAgrees) continue;
            if (RoleAChildCannotHold(news[i].Text, names) is { } role) return new(i + 1, on, role, dob.MaxAgeAt(on));
        }
        return null;
    }

    /// <summary>The notes' event that grounds the hint: its date, the act word read, the customer's oldest age then (negative: not yet born) and the sentence's place.</summary>
    public sealed record NotesAge(PartialDate On, string Act, int MaxAge, string Location);

    /// <summary>
    /// The same advisory hint from the Profile's own English notes: the customer, born on a known day, was under
    /// <see cref="MinimumRoleAge"/> at most at the earliest event the notes date for the Profile person
    /// (<see cref="NotesEvents"/>), or not yet born. An event dated to the year only suffices: the oldest age is taken over
    /// every day it can stand for. Silent when the Profile has a DOB of its own, has no Latin name form, when the notes state
    /// an age of the person (its reference date is not read), or a birth date within
    /// <see cref="EvidenceBuilder.DobToleranceYears"/> years of the customer's.
    /// </summary>
    public static NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p) => ImplausibleAgeInNotes(s, p, ReadNotes(s, p));

    /// <param name="notes">The pair's notes, read once (<see cref="ReadNotes"/>).</param>
    internal static NotesAge? ImplausibleAgeInNotes(ScreenedSubject s, SourceProfile p, NotesEvents.Reading? notes)
    {
        if (s.DateOfBirth is not { Precision: DatePrecision.Day } dob || p.DatesOfBirth.Count > 0 || p.Notes is null) return null;
        if (notes is not { Events.Count: > 0 } r || r.StatesAge
            || r.BirthDates.Any(b => !dob.IsMoreThanYearsApart(b, EvidenceBuilder.DobToleranceYears))) return null;
        var first = r.Events.MinBy(e => dob.MaxAgeAt(e.On))!;
        var age = dob.MaxAgeAt(first.On);
        return age < MinimumRoleAge ? new(first.On, first.Act, age, first.Location) : null;
    }

    /// <summary>
    /// The word a child cannot be called that stands directly before a whole full-name mention of the Profile person in
    /// <paramref name="text"/>: a suspect word or a company officer word, optionally after 前. Read from the mentions alone:
    /// no event the digest attributes, no role of an alias folded into the person. Null when any mention of a full name is
    /// directly preceded by a victim, complainant, witness, child or official word, or when none is preceded by a
    /// qualifying word. A mention is whole when the name is followed by punctuation, whitespace, the end, or one of
    /// <see cref="DocumentAgeWords.SafeFollowers"/> (張文華宏, 張文華國小 are other names). Silent for the whole item when it
    /// holds a minor or child cue or an age under 18 anywhere, or a nominal-officer or used-name cue; a mention whose
    /// sentence holds a negation, mistaken-identity, misuse or harm cue, or whose word follows 非, does not qualify.
    /// </summary>
    internal static string? RoleAChildCannotHold(string text, IReadOnlyList<string> fullNames)
    {
        // A minor or child context, or a nominal officer or used name, anywhere in the item: silent, on purpose for the whole item.
        if (DocumentAgeWords.MinorCues.Concat(DocumentAgeWords.NominalCues).Any(w => text.Contains(w, StringComparison.Ordinal)) || StatesMinorAge(text)) return null;
        // Sentence ends found once; each sentence's cues are checked once (linear in the text, whatever the mentions).
        var ends = new List<int>();
        for (var i = text.AsSpan().IndexOfAny(DocumentAgeWords.SentenceEnds); i >= 0;)
        {
            ends.Add(i);
            var next = text.AsSpan(i + 1).IndexOfAny(DocumentAgeWords.SentenceEnds);
            i = next < 0 ? -1 : i + 1 + next;
        }
        var cueBySentence = new Dictionary<int, bool>();
        bool SentenceHasCue(int at)
        {
            var k = ends.BinarySearch(at);
            k = k < 0 ? ~k : k; // the sentence ends at ends[k], or at the text's end
            if (cueBySentence.TryGetValue(k, out var hit)) return hit;
            var from = k == 0 ? 0 : ends[k - 1] + 1;
            var sentence = text.AsSpan(from, (k < ends.Count ? ends[k] : text.Length) - from);
            hit = false;
            foreach (var c in DocumentAgeWords.SentenceCues) hit |= sentence.Contains(c, StringComparison.Ordinal);
            return cueBySentence[k] = hit;
        }

        string? basis = null;
        var mentions = 0;
        foreach (var name in fullNames)
            for (var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(name, at + name.Length, StringComparison.OrdinalIgnoreCase))
            {
                if (++mentions > DocumentAgeWords.MaxMentions) return null;
                // Any such mention blocks, whole or not: a victim, witness, child or official word, or a kinship word, before the name.
                if (WordBefore(text, at, DocumentAgeWords.Disqualifying) is not null || WordBefore(text, at, DocumentAgeWords.Kinship) is not null) return null;
                if (!IsWhole(text, at + name.Length) || WordBefore(text, at, DocumentAgeWords.Qualifying) is not { } word) continue;
                var wordAt = at - word.Length;
                if (WordBefore(text, wordAt, DocumentAgeWords.Kinship) is not null) return null; // 兒子董事張文華
                if (basis is not null) continue;
                if (wordAt > 0 && text[wordAt - 1] == DocumentAgeWords.NegationBeforeRole) continue; // 非董事張文華
                if (WordBefore(text, wordAt, DocumentAgeWords.NotRolePrefixes) is not null) continue; // 原被告, 準被告: another word
                if (SentenceHasCue(at)) continue;
                basis = word;
            }
        return basis;
    }

    // 12歲, 十二歲, 未滿18歲, 年僅12: any age under 18 stated anywhere. ponytail: the first 1000 ages only; a longer list is no article.
    private static bool StatesMinorAge(string text) =>
        AgeAnywhere().Matches(text).Take(DocumentAgeWords.MaxMentions)
            .Any(m => m.Groups["under"].Success || ChineseNumerals.Parse(m.Groups["n"].Value) is < DocumentAgeWords.MinorAge);

    [GeneratedRegex("(?<under>未滿)?\\s?(?<n>\\d{1,3}|[〇零一二兩三四五六七八九十廿]{1,4})\\s?(?:足|周|週)?歲|年僅\\s?(?<n>\\d{1,3}|[〇零一二兩三四五六七八九十廿]{1,4})")]
    private static partial Regex AgeAnywhere();

    private static string? WordBefore(string text, int at, string[] words)
    {
        var before = text.AsSpan(0, at);
        foreach (var w in words)
            if (before.EndsWith(w, StringComparison.Ordinal))
                return before.Length > w.Length && before[^(w.Length + 1)] == '前' ? "前" + w : w;
        return null;
    }

    private static bool IsWhole(string text, int end) =>
        end >= text.Length || !char.IsLetterOrDigit(text[end]) || DocumentAgeWords.SafeFollowers.Any(f => text.AsSpan(end).StartsWith(f, StringComparison.Ordinal));
}
