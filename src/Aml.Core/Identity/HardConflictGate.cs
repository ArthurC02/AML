using System.Text.RegularExpressions;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>
/// Stage 1 hard conflict gate. Only a validated rule closes a pair as NO_MATCH; a pending rule still fires and records its
/// code, but the pair stays REVIEW. A Profile DOB more than <see cref="EvidenceBuilder.DobToleranceYears"/> years from the
/// customer's (FULL_DOB_CONFLICT, DOB_CONFLICT), and so is every birth date or age attached news or a received page states
/// for the person (STATED_DOB_CONFLICT), is validated by the user's decisions of 2026-11-27; a gender in the Profile's own
/// field opposite to the customer's (GENDER_CONFLICT) by the decision of 2026-11-28, with or without a DOB on either side;
/// a date of death more than two years before the customer's birth (DEATH_BEFORE_CUSTOMER_BIRTH) and two materially different national IDs
/// (NATIONAL_ID_CONFLICT) by the decision of 2026-12-01; a far birth date the Profile notes state for the person
/// (NOTES_BIRTH_DATE_CONFLICT, <see cref="StatedBirthInNotes"/>, the last gate rule) by the decision of 2026-12-03. Any
/// other DOCUMENT_IDENTITY_CONFLICT is pending and reaches REVIEW through stage 3 row 1.
/// </summary>
public static partial class HardConflictGate
{
    public static readonly IReadOnlySet<string> ValidatedReasonCodes = new HashSet<string>
        { ReasonCodes.ImpossibleAgeAtReportedEvent, ReasonCodes.FullDobConflict, ReasonCodes.DobConflict, ReasonCodes.StatedDobConflict, ReasonCodes.GenderConflict,
          ReasonCodes.DeathBeforeCustomerBirth, ReasonCodes.NationalIdConflict, ReasonCodes.NotesBirthDateConflict };

    // ponytail: minimum plausible age for an attributed adult role; pending business calibration (open question).
    public const int MinimumRoleAge = 14;

    // ponytail: role constraints pending business approval. Directors and supervisors need full legal capacity
    // (Company Act art. 192, 216): adulthood was 20 before 2023-01-01 and 18 since. The whole title must be listed
    // ("Director of Marketing" is not a board director); add titles as exports show them.
    private static readonly HashSet<string> AdultOnlyTitles = new(StringComparer.OrdinalIgnoreCase)
        { "董事", "董事長", "副董事長", "常務董事", "獨立董事", "監察人", "Director", "Supervisor" };

    private const int AdultAgeChangeYear = 2023;
    private const int AdultAgeBeforeChange = 20;
    private const int AdultAgeSinceChange = 18;

    private static int AdultAgeIn(int year) => year < AdultAgeChangeYear ? AdultAgeBeforeChange : AdultAgeSinceChange;

    /// <summary>
    /// Source-quality concerns that downgrade a validated hard conflict to REVIEW: Profile values the reader could not parse,
    /// or HIGH or UNIQUE support for the same pair; for a role rule also a dated role without its organization, a role dated to
    /// the year only, or a role the Profile's own DOB makes just as impossible (the role date is suspect); for a DOB conflict
    /// (<paramref name="rule"/>) scattered Profile DOBs instead, since the role dates say nothing about the birth date.
    /// The death-before-birth rule also yields to scattered Profile DOBs or a Profile marked not deceased.
    /// For every rule also a suspect date of the Profile's: a date of death the Profile's own DOB
    /// makes impossible (it precedes a Profile birth date) or dates of death that differ (AMBIGUOUS:Date of Death). A date after
    /// the analysis date (DATE_AFTER_ANALYSIS_DATE) is missing and no concern: it neither concludes nor blocks.
    /// ponytail: criteria pending business approval; they only ever make the result more cautious.
    /// </summary>
    public static bool SourceQualityConcern(SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, string? rule = null) =>
        (rule switch
        {
            ReasonCodes.FullDobConflict or ReasonCodes.DobConflict => EvidenceBuilder.AreScattered(EvidenceBuilder.ProfileDatesOfBirth(p)),
            ReasonCodes.DeathBeforeCustomerBirth => DeathFlagContradictsDate(p) || EvidenceBuilder.AreScattered(EvidenceBuilder.ProfileDatesOfBirth(p)),
            // Rules that read no role date and no Profile DOB: only the concerns every rule shares.
            ReasonCodes.GenderConflict or ReasonCodes.NationalIdConflict => false,
            // The last rule yields to what holds a pair no rule decides at REVIEW (with suspect national IDs, IdentityDecisionPolicy).
            ReasonCodes.NotesBirthDateConflict => DeathFlagContradictsDate(p),
            _ => p.Roles.Any(r => r.From is { } from && IsSuspectRoleDate(p, r, from)),
        })
        || SuspectDeathDate(p)
        || p.Findings.Any(f => f.StartsWith(Findings.Unparseable, StringComparison.Ordinal) && !SourceValues.IsAbsentValueFinding(f))
        || (evidence?.Values.Any(e => e.IsSupport && e.Strength >= Strength.High) ?? false);

    internal static bool SuspectDeathChronology(SourceProfile p) =>
        p.DateOfDeath is { } death && p.DatesOfBirth.Any(b => Before(death, b));

    internal static bool SuspectDeathDate(SourceProfile p) =>
        SuspectDeathChronology(p) || p.Findings.Contains($"{Findings.Ambiguous}:{Findings.DateOfDeathField}");

    internal static bool DeathFlagContradictsDate(SourceProfile p) => p.Deceased == false && p.DateOfDeath is not null;

    private static bool IsSuspectRoleDate(SourceProfile p, ProfileRole role, PartialDate from) =>
        !SourceValues.IsOrganization(role.Organization)
        || from.Precision == DatePrecision.Year
        || p.DatesOfBirth.Any(d => d.MaxAgeAt(from) < MinimumRoleAge);

    /// <summary>
    /// The first rule that fires: death before birth, impossible age, the DOB conflict, impossible role, and the values the
    /// text <paramref name="news"/> states next to the name, as compared in <paramref name="evidence"/> (<see cref="StatedConflict"/>);
    /// then opposite genders (<see cref="GenderConflict"/>) and materially different national IDs.
    /// The last two rules do not need a customer DOB.
    /// </summary>
    public static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence = null, NewsItem? news = null) =>
        Check(s, p, evidence, news is null ? [] : [news]);

    /// <summary>As <see cref="Check(ScreenedSubject, SourceProfile, IReadOnlyDictionary{EvidenceGroup, Evidence}?, NewsItem?)"/>, the stated values read across every news item of the Profile.</summary>
    public static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence, IReadOnlyList<NewsItem> news) =>
        Check(s, p, evidence, news, NewsStatedCheck.ReadStated(p, news), CompareNationalIds(s, p));

    internal static string? Check(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence, IReadOnlyList<NewsItem> news,
        IReadOnlyList<IReadOnlyList<NewsIdentifier>> stated, NationalIds ids, DateOnly? asOf = null)
    {
        var idConflict = ids.Conflict ? ReasonCodes.NationalIdConflict : null;
        if (s.DateOfBirth is not { } dob) return GenderConflict(s, p) ?? idConflict;
        if (!s.IsEntity && IdentityDecisionPolicy.IsPersonRecord(p) && p.DateOfDeath is { } death
            && Before(death, dob) && death.IsMoreThanYearsApart(dob, EvidenceBuilder.DobToleranceYears))
            return ReasonCodes.DeathBeforeCustomerBirth;
        var role = RoleConflict(dob, p);
        if (role == ReasonCodes.ImpossibleAgeAtReportedEvent) return role;
        return EvidenceBuilder.DateOfBirthEvidence(s, p) is { Direction: Direction.Conflict, Detail: { } dobConflict } ? dobConflict
            : role ?? StatedConflict(s, dob, p, evidence, news, stated, asOf) ?? GenderConflict(s, p)
            ?? idConflict;
    }

    private const string Taiwan = "TW";
    private const int MinimumDifferentIdCharacters = 3;

    internal readonly record struct NationalIds(bool SharesNumber, bool Conflict, bool Suspect);

    internal static NationalIds CompareNationalIds(ScreenedSubject s, SourceProfile p)
    {
        if (s.IsEntity || !IdentityDecisionPolicy.IsPersonRecord(p)) return default;
        var own = s.Document is { } doc ? NationalIdKey(doc) : null;
        var keys = ProfileNationalIdKeys(p);
        var suspect = own is not null && ContradictsGender(own, s.Gender)
            || keys.Exists(key => key is not null && ContradictsGender(key, p.Gender))
            || keys.OfType<string>().Distinct().Skip(1).Any();
        if (own is null) return new(false, false, suspect);
        var shares = ProfileContainsNumber(p, own);
        var conflict = !shares && keys.Count > 0 && keys.TrueForAll(key => key is not null && FarApart(own, key));
        return new(shares, conflict, suspect);
    }

    /// <summary>
    /// The contrast assumes one valid Taiwan ID at least three positions away, consistent with the Profile gender.
    /// A matching key elsewhere is checked by the caller.
    /// </summary>
    internal static bool NationalIdConflictWouldApply(ScreenedSubject s, SourceProfile p) =>
        !s.IsEntity && IdentityDecisionPolicy.IsPersonRecord(p) && s.Document is { } own && NationalIdKey(own) is not null
        && !(p.Documents ?? []).Any(IsNationalIdType);

    private static List<string?> ProfileNationalIdKeys(SourceProfile p) =>
        (p.Documents ?? []).Where(IsNationalIdType).Select(NationalIdKey).ToList();

    // A hit on the loose identifier key only cancels the conflict; it never becomes document support.
    private static bool ProfileContainsNumber(SourceProfile p, string own) =>
        (p.Documents ?? []).Any(d => DocumentNumbers.Key(d.Number) == own)
        || (p.OtherIdentifiers ?? []).Any(id => DocumentNumbers.Key(id.Number) == own);

    private static bool ContradictsGender(string key, Gender? gender) =>
        (key[1], gender) is ('1', Gender.Female) or ('2', Gender.Male);

    private static bool FarApart(string own, string other) =>
        own.Zip(other, (a, b) => a != b).Count(different => different) >= MinimumDifferentIdCharacters;

    private static bool IsNationalIdType(Document d) => DocumentNumbers.TypeKey(d.Type) == DocumentNumbers.NationalIdType;

    private static string? NationalIdKey(Document d) =>
        IsNationalIdType(d) && d.ComparedCountry() == Taiwan ? DocumentNumbers.ComparableKey(d.Number, d.Type) : null;

    /// <summary>
    /// GENDER_CONFLICT (user, 2026-11-28): the customer's gender and the Profile's own gender field differ on a Person record.
    /// Missing on either side is no conflict; a gender stated next to the name in attached news or on a page never concludes
    /// (STATED_GENDER blocks rows 3 and 4 only). Checked after date and role rules, before the national-ID rule.
    /// </summary>
    private static string? GenderConflict(ScreenedSubject s, SourceProfile p) =>
        SourceValues.ComparedGender(s.Gender) is { } g && SourceValues.ComparedGender(p.Gender) is { } h
        && g != h && IdentityDecisionPolicy.IsPersonRecord(p) ? ReasonCodes.GenderConflict : null;

    /// <summary>
    /// The Profile notes' time line (<see cref="NotesEvents"/>) read once for a pair where a notes rule can use it: the
    /// customer has a DOB, the Profile none of its own, notes and a Latin name form; else null.
    /// </summary>
    internal static NotesEvents.Reading? ReadNotes(ScreenedSubject s, SourceProfile p, DateOnly? asOf = null)
    {
        if (s.DateOfBirth is null || p.DatesOfBirth.Count > 0 || p.Notes is not { } notes) return null;
        var latin = p.Names.Where(n => n.Any(char.IsAsciiLetter)).ToList();
        return latin.Count == 0 ? null : NotesEvents.Read(notes, latin, asOf);
    }

    /// <summary>
    /// The Profile notes' own statement of the person's birth date that gives NOTES_BIRTH_DATE_CONFLICT, the last gate rule
    /// (user, 2026-12-03: it concludes NO_MATCH unless <see cref="SourceQualityConcern"/> downgrades it; read
    /// <paramref name="whateverSupport"/>, it only blocks the direct document match): the record is a
    /// person and no gate rule, validated or pending, fires for the pair; no HIGH or UNIQUE support agrees, and no age or birth date attached news or a page states is
    /// compatible with the customer's (EXACT or PARTIAL); the Profile has no DOB of its own and a Latin name form; a narrative
    /// part states a birth date strictly for the person (<see cref="NotesEvents"/>); the notes state no age; every birth date
    /// any birth sentence of the notes holds, whatever its subject, is more than <see cref="EvidenceBuilder.DobToleranceYears"/>
    /// years from the customer's (a year by every day it can stand for); and no four-digit number anywhere in the notes is
    /// within that many years of the customer's birth year (a near date written without a birth word: b. 1980, 1980–). One
    /// near value anywhere keeps the pair open: it may be the person's. Silent where the notes are (cap, timeout). On notes
    /// the reader cut (FIELD_TRUNCATED:ProfileNotes), whose unread tail may hold such a value, silent as a conclusion only:
    /// read <paramref name="whateverSupport"/> it still blocks the direct document match.
    /// </summary>
    /// <param name="texts">The pair's notes and news, read once (<see cref="PairTexts"/>).</param>
    /// <param name="whateverSupport">Read it whatever HIGH or UNIQUE support agrees (the direct document match's counter-evidence).</param>
    internal static NotesEvents.Event? StatedBirthInNotes(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence, IReadOnlyList<NewsItem> news, PairTexts texts, bool whateverSupport = false)
    {
        // Notes cut at the reader's limit may hold a near value in the tail: they never conclude, but still block a direct match.
        if (s.DateOfBirth is not { } dob || p.DatesOfBirth.Count > 0 || p.Notes is null || evidence is null
            || (!whateverSupport && p.Findings.Contains(Findings.NotesTruncated))
            || evidence.Values.Any(v => (!whateverSupport && v.IsSupport && v.Strength >= Strength.High)
                || (v.Group is EvidenceGroup.StatedAge or EvidenceGroup.StatedBirthDate && v.Status is ComparisonStatus.Exact or ComparisonStatus.Partial))
            // A pair a gate rule speaks on (validated or pending) carries that rule's code alone; a company record has no birth.
            || !IdentityDecisionPolicy.IsPersonRecord(p) || Check(s, p, evidence, news, texts.Stated, CompareNationalIds(s, p)) is not null) return null;
        if (texts.Notes is not { PersonBirths.Count: > 0, StatesAge: false } r
            || r.Years.Any(y => Math.Abs(y - dob.Year) <= EvidenceBuilder.DobToleranceYears)) return null;
        bool Far(PartialDate d) => dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears);
        return r.BirthDates.All(Far) && r.PersonBirths.All(b => Far(b.On)) ? r.PersonBirths[0] : null;
    }

    /// <summary>
    /// The recorded, non-concluding DEATH_BEFORE_ACCOUNT_OPENING (user, 2026-11-27: a note until real Cases measure it; no
    /// hard conflict): the screened customer (not a related party) has an account-opening date, the record is a person whose
    /// date of death precedes it by every day either can stand for (<see cref="Before"/>), no HIGH or UNIQUE support agrees,
    /// and no gate rule, validated or pending, fires for the pair (DEATH_BEFORE_CUSTOMER_BIRTH then stands alone): the
    /// caller asks only for a pair it has already found <see cref="Check(ScreenedSubject, SourceProfile, IReadOnlyDictionary{EvidenceGroup, Evidence}?, IReadOnlyList{NewsItem})"/> null for.
    /// </summary>
    internal static bool DeathBeforeAccountOpening(ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> evidence, bool whateverSupport = false) =>
        s is { Role: SubjectRole.Customer, IsEntity: false, AccountOpenedOn: { } opened } && p.DateOfDeath is { } death && Before(death, opened)
        && IdentityDecisionPolicy.IsPersonRecord(p) && (whateverSupport || !evidence.Values.Any(v => v.IsSupport && v.Strength >= Strength.High));

    /// <summary>The attached item that grounds the hint: its place (from 1), its header date, the role read and the customer's oldest age that day.</summary>
    public sealed record DocumentAge(int Item, PartialDate On, string Role, int MaxAge);

    /// <summary>
    /// Implausible age at a dated document, advisory (user, 2026-11-27: a hint until real labelled Cases measure it; it is
    /// no hard conflict and never concludes): the customer, born on a known day, was under <see cref="MinimumRoleAge"/> at
    /// most on the header date (to the day) of an attached item in which the rules read for the Profile person, under a full
    /// name form (<see cref="StatedAgeCheck.IsFullForm"/>), a role a child cannot hold (<see cref="RoleAChildCannotHold"/>);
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
        var names = p.Names.Where(StatedAgeCheck.IsFullForm).ToList();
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

    /// <summary>
    /// The birth dates and the age at the report date that attached news or a received page states next to the name (user,
    /// 2026-11-27): when at least one was compared and every one compared is more than
    /// <see cref="EvidenceBuilder.DobToleranceYears"/> years from the customer's DOB (an age by the births it allows,
    /// <see cref="StatedAgeCheck"/>), STATED_DOB_CONFLICT. A value within two years, or one not comparable (no report date, an
    /// age at the event, no full customer DOB for an age), never closes. Nor does it when the Profile has a DOB of its own
    /// (reaching here, that DOB agrees with the customer's, within tolerance, or fits the calendar pattern
    /// DOB_CALENDAR_YEAR_PATTERN; the news may be about someone else), or when HIGH or UNIQUE
    /// support agrees (a document outranks the text). The far value must also be read next to a full name form
    /// (<see cref="StatedAgeCheck.IsFullForm"/>): a short alias may stand inside another person's name; what such an alias
    /// reads still blocks, but never concludes. Across several news items the same holds of all their values together: a
    /// compatible age or a near birth date in any item keeps the pair open.
    /// </summary>
    private static string? StatedConflict(ScreenedSubject s, PartialDate dob, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence>? evidence, IReadOnlyList<NewsItem> news,
        IReadOnlyList<IReadOnlyList<NewsIdentifier>> stated, DateOnly? asOf)
    {
        // An agreeing document (or any HIGH support) outranks what a text states next to a name, as in stage 3 row 2.
        if (evidence is null || p.DatesOfBirth.Count > 0 || evidence.Values.Any(v => v.IsSupport && v.Strength >= Strength.High)) return null;
        var compared = new[] { EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate }.Select(evidence.GetValueOrDefault)
            .OfType<Evidence>().Where(v => v.Status is not (ComparisonStatus.Uncertain or ComparisonStatus.SubjectMissing)).ToList();
        bool FarDates(List<PartialDate> dates) => dates.Count > 0 && dates.TrueForAll(d => dob.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears));
        // A news birth date is a CONFLICT whenever none agrees; it closes only when every one is more than two years off.
        bool Far(Evidence v) => v.Status == ComparisonStatus.Conflict && (v.Group != EvidenceGroup.StatedBirthDate || FarDates(NewsStatedCheck.StatedBirthDates(stated)));
        if (compared.Count == 0 || !compared.All(Far)) return null;

        var age = StatedAgeCheck.Check(s, p, news, fullFormsOnly: true);
        if (age?.Status == ComparisonStatus.Exact) return null; // compatible, read next to a full form
        return age?.Status == ComparisonStatus.Conflict || FarDates(NewsStatedCheck.StatedBirthDates(p, news, fullFormsOnly: true, asOf: asOf))
            ? ReasonCodes.StatedDobConflict : null;
    }

    /// <summary>Impossible age, else impossible role, at a dated role start; both need the customer's DOB to the day.</summary>
    public static string? RoleConflict(PartialDate dob, SourceProfile p)
    {
        if (dob.Precision != DatePrecision.Day) return null;
        var roleStarts = p.Roles.Where(r => r.From is not null).Select(r => (Role: r, From: r.From!.Value)).ToList();
        if (roleStarts.Any(x => dob.MaxAgeAt(x.From) < MinimumRoleAge)) return ReasonCodes.ImpossibleAgeAtReportedEvent;
        if (roleStarts.Any(x => AdultOnlyTitles.Contains(x.Role.Title.Trim()) && dob.MaxAgeAt(x.From) < AdultAgeIn(x.From.Year)))
            return ReasonCodes.ImpossibleRoleAtReportedEvent;
        return null;
    }

    /// <summary>
    /// True only when every date <paramref name="a"/> can stand for precedes every date <paramref name="b"/> can. A comparison
    /// with a missing month or day is false (lifted operators), so an unknown part never orders two dates.
    /// </summary>
    public static bool Before(PartialDate a, PartialDate b) =>
        a.Year != b.Year ? a.Year < b.Year
        : a.Month != b.Month ? a.Month < b.Month
        : a.Day < b.Day;

    /// <inheritdoc cref="PartialDate.MaxAgeAt"/>
    public static int MaxAgeAt(PartialDate dob, PartialDate at) => dob.MaxAgeAt(at);
}
