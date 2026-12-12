using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication;

/// <summary>The identity decision, in the order of docs/domain/identity-rules.md#order-of-the-decision.</summary>
public static class IdentityDecisionPolicy
{
    // A DOB or Profile gender conflict never reaches stage 3: the gate closes it (HardConflictGate.Check).
    private static readonly EvidenceGroup[] ProfileGroupsWithConflictCode = [EvidenceGroup.Document];
    // A TEMPORAL_ROLE conflict reaching stage 3 is only the advisory age hint: a role-table one stops at the gate.
    private static readonly EvidenceGroup[] NewsGroupsWithConflictCode = [EvidenceGroup.TemporalRole, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate];

    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, NewsItem? news = null, DateOnly? asOf = null) =>
        Decide(s, p, news is null ? [] : [news], asOf);

    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, NameFrequencyPolicy? nameFrequency = null,
        FellegiSunterParameters? matchWeight = null) =>
        Decide(s, p, news, PairTexts.ReadNews(p, news), asOf, nameFrequency, matchWeight);

    /// <summary>From stated readings made elsewhere, one per item; that each was read for the Profile's names is trusted, not checked.</summary>
    internal static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, DateOnly? asOf = null,
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null)
    {
        if (stated.Count != news.Count)
            throw new ArgumentException($"One stated reading per news item is needed: {stated.Count} readings for {news.Count} items.", nameof(stated));
        var pair = CandidatePair.Of(s, p, news, stated, asOf);
        var weights = matchWeight ?? FellegiSunterParameters.Default;
        var result = Decide(pair, nameFrequency ?? NameFrequencyPolicy.Default, weights);
        if (result.MatchWeight is null && !s.IsEntity && p.IsPersonRecord)
            result = result with { MatchWeight = FellegiSunter.Weigh(result.Evidence, pair.Subject, pair.Profile, weights, nameFrequency) };
        return pair.Findings.Count == 0 ? result : result with { Findings = pair.Findings.Distinct().ToList() };
    }

    private static IdentityResult Decide(CandidatePair pair, NameFrequencyPolicy nameFrequency, FellegiSunterParameters weights)
    {
        var (s, p, ids) = (pair.Subject, pair.Profile, pair.Ids);
        var e = EvidenceBuilder.Build(s, p, pair.News, pair.Texts, ids, pair.Findings);
        if (!p.IsPersonRecord)
            return EntityDecision(pair, new Dictionary<EvidenceGroup, Evidence>(e));
        // A far birth date the notes state stays PROFILE_MISSING, so no rule reads it as a DOB; it blocks every automatic MATCH.
        var gate = HardConflictGate.Check(s, p, e, pair.News, pair.Texts, ids, pair.AsOf);
        if (gate is { } hard)
            return HardConflictDecision(pair, WithoutAgeHint(pair, e), hard);
        var notesBirth = HardConflictGate.NotesBirthFacts(pair, e);
        List<string> notesCode = notesBirth is null ? [] : [ReasonCodes.NotesBirthDateConflict];
        if (notesBirth is { } born)
            e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.DateOfBirth] = EvidenceBuilder.WithNotesBirth(e[EvidenceGroup.DateOfBirth], s, born) };

        if (HardConflictGate.SuspectDeathDate(p) || !s.IsEntity && HardConflictGate.DeathFlagContradictsDate(p)
            || ids.Suspect && e[EvidenceGroup.Document].Status != ComparisonStatus.Conflict)
            return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.SourceQualityDowngrade, .. notesCode]);

        var deathBeforeOpening = HardConflictGate.DeathBeforeAccountOpening(s, p);
        List<string> recorded = deathBeforeOpening ? [ReasonCodes.DeathBeforeAccountOpening] : [];
        // Not handed to the two direct birth matches: they need a Profile DOB of its own, where the notes rules give no gap.
        var notesGaps = HardConflictGate.NotesGaps(pair);
        List<string> againstMatch = [.. recorded, .. notesGaps];

        var documentMatch = !s.IsEntity && DirectDocumentMatch.Holds(p, e, hardConflict: null, reasonCodes: []);
        // Strong counter-evidence the rules record without a conflict status keeps the pair on stage 3, said in its codes.
        List<string> blockedBy = documentMatch ? DirectDocumentMatch.Against(e, againstMatch) : [];
        if (documentMatch && blockedBy.Count == 0)
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]);

        var nameBirth = DirectNameBirthMatch.Read(pair, e, recorded, nameFrequency);
        if (nameBirth?.Note is { } note) e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.Name] = e[EvidenceGroup.Name] with { Note = note } };
        if (nameBirth is { Match: true })
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectNameBirthMatch.Reason]);

        if (DirectDocumentBirthMatch.Holds(s, p, e, recorded, pair.Supplied))
        {
            e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.Document] = e[EvidenceGroup.Document] with { Note = DirectDocumentBirthMatch.DocumentNote(s.Document!) } };
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectDocumentBirthMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]);
        }

        var deathFirst = deathBeforeOpening && !HardConflictGate.HasStrongSupport(e);
        var (row, decision, code) = Stage3(e, deathFirst);
        var reasons = Stage3Reasons(pair, e, row, code, deathFirst, [.. blockedBy, .. notesCode], nameBirth);
        if (s.IsEntity) return new IdentityResult(e, null, row, decision, reasons);

        var weight = FellegiSunter.Weigh(e, s, p, weights, nameFrequency);
        var weightMatch = WeightConcludesMatch(weight, e, p, ids.Suspect, weights, [.. reasons, .. againstMatch]);
        if (weightMatch && nameBirth is null)
            return new IdentityResult(e, null, null, IdentityDecision.Match, [ReasonCodes.FsWeightMatch, .. reasons]) { MatchWeight = weight };
        // The direct name and birth match applied and refused the pair: that closes the weight's MATCH; the row decides.
        if (weightMatch && nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Declined }) reasons.Add(DirectNameBirthMatch.NotMet);
        reasons.AddRange(notesGaps.Where(c => !reasons.Contains(c)));
        var weightNoMatch = WeightConcludesNoMatch(weight, e, p, ids.Suspect, weights);
        var oneDocument = weightNoMatch && NegativesRestOnOneDocument(weight, e, weights);
        if (weightNoMatch && !oneDocument)
            return new IdentityResult(e, null, row, IdentityDecision.NoMatch, [ReasonCodes.FsWeightNoMatch, .. reasons]) { MatchWeight = weight };
        if (oneDocument) reasons.Add(ReasonCodes.FsWeightNegativesOneDocument);
        return new IdentityResult(e, null, row, decision, reasons) { MatchWeight = weight };
    }

    private static List<string> Stage3Reasons(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, int row, string code, bool deathFirst,
        IReadOnlyList<string> held, DirectNameBirthMatch.Outcome? nameBirth)
    {
        var reasons = new List<string> { code };
        if (pair.Ids.Suspect) reasons.Add(ReasonCodes.SourceQualityDowngrade);
        if (e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict) reasons.Add(ReasonCodes.NewsGenderDifference);
        if (NativeNames.In(e[EvidenceGroup.Name])) reasons.Add(ReasonCodes.NativeNameConflict);
        if (CalendarYearPattern(e)) reasons.Add(ReasonCodes.DobCalendarYearPattern);
        if (deathFirst) reasons.Add(ReasonCodes.DeathBeforeAccountOpening);
        if (row == Stage3Rows.UniqueIdentifier)
            reasons.AddRange(NewsGroupsWithConflictCode.Select(g => e.GetValueOrDefault(g)).Where(v => v?.Status == ComparisonStatus.Conflict).Select(v => v!.Detail!));
        reasons.AddRange(held.Distinct().Where(c => !reasons.Contains(c)));
        if (NoBilateralDirectIdentifier(pair)) reasons.Add(ReasonCodes.NoBilateralDirectIdentifier);
        if (nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Common }) reasons.Add(DirectNameBirthMatch.CommonName);
        return reasons;
    }

    /// <summary>docs/domain/identity-rules.md#match-by-the-weight.</summary>
    private static bool WeightConcludesMatch(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, bool suspectNationalIds,
        FellegiSunterParameters weights, IReadOnlyList<string> codes) =>
        weights.MatchAtOrAbove is { } threshold && w.Total >= threshold
        && e.Values.Any(v => v.IsSupport && v.Strength >= weights.MatchSupportStrength && weights.DiscriminatingGroups.Contains(v.Group))
        && DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, codes) && DirectDocumentMatch.Against(e, codes).Count == 0
        && !IsUnsettled(e.GetValueOrDefault(EvidenceGroup.Document))
        && !w.Terms.Any(t => t.Weight <= weights.InformativeNegativeWeight)
        && !suspectNationalIds && !HardConflictGate.SuspectSourceRecord(p)
        && !BirthDateUncertain(e, p);

    private static bool BirthDateUncertain(IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p) =>
        CalendarYearPattern(e) || EvidenceBuilder.ProfileDatesScattered(p);

    /// <summary>docs/domain/identity-rules.md#no_match-by-the-weight; callers also need <see cref="NegativesRestOnOneDocument"/> false.</summary>
    private static bool WeightConcludesNoMatch(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, bool suspectNationalIds,
        FellegiSunterParameters weights) =>
        weights.NoMatchAtOrBelow is { } threshold && w.Total <= threshold
        && w.Terms.Count(t => t.Weight <= weights.InformativeNegativeWeight) >= weights.MinimumNegativeGroups
        && !e.Values.Any(v => v.IsSupport && v.Strength >= weights.NoMatchBlockingSupport)
        && !suspectNationalIds && !HardConflictGate.SharedSourceQualityConcern(p, e)
        && !BirthDateUncertain(e, p);

    /// <summary>One misattributed article about a namesake is one piece of evidence, however many facts it states.</summary>
    internal static bool NegativesRestOnOneDocument(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, FellegiSunterParameters weights)
    {
        var negatives = w.Terms.Where(t => t.Restates is null && t.Weight <= weights.InformativeNegativeWeight)
            .Select(t => e.GetValueOrDefault(FellegiSunter.GroupOf(t.Level))).OfType<Evidence>()
            .Where(v => v.Group != EvidenceGroup.Name).ToList();
        if (negatives.Count == 0 || negatives.Exists(v => !FellegiSunter.StatedGroups.Contains(v.Group) && v.Sources is null)) return false;
        // No source, or a blank one, is no recorded source: it cannot show a second document.
        if (negatives.Exists(v => v.Sources is not { Count: > 0 } || v.Sources.Any(string.IsNullOrWhiteSpace))) return true;
        return negatives[0].Sources!.Any(d => negatives.TrueForAll(v => v.Sources!.Contains(d, StringComparer.Ordinal)));
    }

    internal static bool NotesBirthDiffers(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.NotesBirthDateConflict;

    internal static bool CalendarYearPattern(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.DobCalendarYearPattern;

    /// <summary>The hint asks for a review that the hard conflict already settles.</summary>
    private static IReadOnlyDictionary<EvidenceGroup, Evidence> WithoutAgeHint(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e)
    {
        if (e.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail != ReasonCodes.AgeImplausibleAtDocument) return e;
        var without = new Dictionary<EvidenceGroup, Evidence>(e);
        if (EvidenceBuilder.TemporalEvidence(pair.Subject, pair.Profile, pair.News, hint: false) is { } plain) without[EvidenceGroup.TemporalRole] = plain;
        else without.Remove(EvidenceGroup.TemporalRole);
        return without;
    }

    private static IdentityResult HardConflictDecision(CandidatePair pair, IReadOnlyDictionary<EvidenceGroup, Evidence> e, string hard)
    {
        if (!HardConflictGate.ValidatedReasonCodes.Contains(hard)) return new IdentityResult(e, hard, null, IdentityDecision.Review, [hard]);
        if (HardConflictGate.SourceQualityConcern(pair.Profile, e, hard, pair.Ids.Suspect))
            return new IdentityResult(e, hard, null, IdentityDecision.Review, [hard, ReasonCodes.SourceQualityDowngrade]);
        return new IdentityResult(e, hard, null, IdentityDecision.NoMatch, [hard]);
    }

    /// <summary>docs/domain/identity-rules.md#direct-entity-identifier-match (user, 2026-12-08); nothing here is automatic NO_MATCH.</summary>
    private static IdentityResult EntityDecision(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        var (s, p) = (pair.Subject, pair.Profile);
        if (!s.IsEntity) return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
        var subject = SubjectEntityIdentifiers(s);
        var profile = (p.Documents ?? []).Where(d => d.DocumentType.IsEntity).ToList();
        var comparable = subject.SelectMany(a => profile.Where(b => EvidenceBuilder.AreComparable(a, b)), (a, b) => (a, b)).ToList();
        if (comparable.Count == 0) return NoComparableIdentifier(e, subject, profile);
        var equal = comparable.Where(x => x.a.ComparableNumber(person: false) == x.b.ComparableNumber(person: false)).ToList();
        if (equal.Count > 0) return EqualIdentifiers(pair, e, equal, comparable, subject, profile);
        e[g] = new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.EntityIdentifierConflict);
        return new IdentityResult(e, null, Stage3Rows.Conflict, IdentityDecision.Review, [ReasonCodes.EntityIdentifierConflict]);
    }

    private static IdentityResult NoComparableIdentifier(Dictionary<EvidenceGroup, Evidence> e, List<Document> subject, List<Document> profile)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        e[g] = new(g, Direction.Neutral, subject.Count == 0 ? ComparisonStatus.SubjectMissing : profile.Count == 0 ? ComparisonStatus.ProfileMissing : ComparisonStatus.Uncertain);
        // A senior manager of the same name on both sides is partial support: a person still decides, but sooner.
        if (e.GetValueOrDefault(EvidenceGroup.Relationship)?.Detail == EvidenceDetails.SameNamedSeniorManager)
            return new IdentityResult(e, null, Stage3Rows.PartialSupport, IdentityDecision.Review, [ReasonCodes.EntitySeniorManagerAgreement]);
        // A name alone concludes nothing (user: name-only agreement stays REVIEW until measured); differing names are no NO_MATCH.
        return e[EvidenceGroup.Name].OrganisationNames?.Names is { Agrees: true } names
            ? new IdentityResult(e, null, names.Level == OrganisationNameLevel.ShortStem ? null : Stage3Rows.PartialSupport, IdentityDecision.Review,
                [ReasonCodes.EntityNameAgreement])
            : new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
    }

    private static IdentityResult EqualIdentifiers(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e, List<(Document a, Document b)> equal,
        List<(Document a, Document b)> comparable, List<Document> subject, List<Document> profile)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        var (s, p) = (pair.Subject, pair.Profile);
        var identifiers = equal.GroupBy(x => (Type: x.a.DocumentType, Key: x.a.ComparableNumber(person: false)!, Country: x.a.KeyCountry()))
            .Select(g => (g.Key.Type, g.Key.Key, g.Key.Country,
                Labelled: g.Any(x => DocumentNumbers.IsUniformNumberLabel(x.a.TypeAsWritten) && DocumentNumbers.IsUniformNumberLabel(x.b.TypeAsWritten)),
                Other: OtherNumberOfKind(g.Key.Type, g.Key.Key, g.Key.Country, subject, profile, p) ?? OtherKindDiffers(g.Key.Type, comparable))).ToList();
        // A record is never both a vessel and an organisation, so one kind decides; anything else is UNIQUE support on row 2.
        var deciding = identifiers.Where(i => i.Other is null && (i.Type.IsImo
            ? s.IsVessel && p.IsVesselRecord && RegistrationNumbers.IsValidImo(i.Key)
            : s.IsLegalPerson && p.IsOrganisationRecord && RegistrationNumbers.IsValid(i.Key, i.Country)
                && (i.Country != TaiwanIdentity.RegistrationCountry || i.Labelled))).Select(i => i.Type).ToList();
        if (deciding.Count == 0)
        {
            e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, Note: identifiers.Select(i => i.Other).FirstOrDefault(n => n is not null));
            return new IdentityResult(e, null, Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, [ReasonCodes.EntityIdentifierAgreement]);
        }
        var imo = !deciding.Exists(t => t.IsRegistration);
        e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, imo ? EvidenceDetails.SameImoNumber : null,
            NamesDiffer(pair, e[EvidenceGroup.Name], imo ? "船舶 IMO 號碼" : "登記號碼"));
        return new IdentityResult(e, null, null, IdentityDecision.Match, [ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.EntityIdentifierAgreement]);
    }

    // A note beside the MATCH; it blocks nothing.
    private static string? NamesDiffer(CandidatePair pair, Evidence name, string identifier)
    {
        if (name.Status is not (ComparisonStatus.Partial or ComparisonStatus.Conflict) || name.Detail == EvidenceDetails.NotComparableCrossScript) return null;
        static string Named(IEnumerable<string> names) => string.Join("、", names.Where(n => OrganisationNames.Key(n) is not null).Select(n => $"「{n}」"));
        var (subject, profile) = (Named(pair.Subject.Names), Named(pair.Profile.Names));
        return subject.Length == 0 || profile.Length == 0 ? null
            : $"{identifier}相同，但名稱不完全相同：受檢對象{subject}；名單 {pair.Profile.ProfileKey}{profile}；依{identifier}判定為同一實體，請留意名稱差異（更名、譯名或分支機構）";
    }

    /// <summary>
    /// Another number of the kind on one side (identity-rules.md#direct-entity-identifier-match): the user's ruling for a list
    /// Profile's registration numbers (2026-12-08, 「保守」); the subject side and IMO numbers are the requester's, by analogy.
    /// </summary>
    private static string? OtherNumberOfKind(DocumentType type, string key, string? country, List<Document> subject, List<Document> profile, SourceProfile p)
    {
        bool Other(Document d) => d.DocumentType == type && d.KeyCountry() == country && d.ComparableNumber(person: false) is { } other && other != key;
        var side = subject.Exists(Other) ? "受檢對象" : profile.Exists(Other) ? $"名單 {p.ProfileKey}" : null;
        return side is null ? null
            : type.IsImo ? $"船舶 IMO 號碼相同，但{side}另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核"
            : $"登記號碼相同，但{side}另載同一登記處（{country}）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核";
    }

    private static string? OtherKindDiffers(DocumentType type, List<(Document a, Document b)> comparable) =>
        comparable.Where(x => x.a.DocumentType != type && x.a.ComparableNumber(person: false) != x.b.ComparableNumber(person: false))
            .Select(x => type.IsImo
                ? $"船舶 IMO 號碼相同，但雙方同一登記處（{x.a.ComparedCountry()}）的登記號碼不同，可能不是同一實體；未自動判定，請覆核"
                : "登記號碼相同，但雙方的船舶 IMO 號碼不同，可能不是同一實體；未自動判定，請覆核")
            .FirstOrDefault();

    private static List<Document> SubjectEntityIdentifiers(ScreenedSubject s) =>
        new[] { s.Document, TaxRegistration(s) }.OfType<Document>().Where(d => d.DocumentType.IsEntity).ToList();

    /// <summary>No country where the nationality cannot be read, so a Hong Kong company's number is never read as a 統一編號.</summary>
    private static Document? TaxRegistration(ScreenedSubject s)
    {
        if (s.TaxId is not { State: ValueState.Present, Value: { } tax }) return null;
        var countries = EvidenceBuilder.ComparedCountries(s.Nationalities);
        var unread = s.Nationalities.Any(n => SourceValues.NullIfPlaceholder(n) is not null && SourceValues.TypedCountries(n).Count == 0)
            || s.Findings.Any(f => NationalityUnread.Any(prefix => f.StartsWith(prefix, StringComparison.Ordinal)));
        var country = countries.Contains(TaiwanIdentity.RegistrationCountry) ? TaiwanIdentity.RegistrationCountry
            : unread ? null
            : countries.Count == 0 ? TaiwanIdentity.RegistrationCountry
            : countries.Count == 1 ? countries.First() : null;
        return new Document(DocumentType.RegistrationNumber, tax, country) { TypeAsWritten = TaxFieldLabel };
    }

    private const string TaxFieldLabel = "稅號/統一編號";

    // The reader's findings (ProfileExportReader.ReadCountryCell) on a nationality given but not read as one country.
    private static readonly string[] NationalityUnread = [$"{Findings.Ambiguous}:國籍", "PLACEHOLDER_TEXT:國籍"];

    /// <summary>docs/feature/identity-adjudication.md#the-list-search-of-a-case.</summary>
    public static IReadOnlyList<Document> SearchDocuments(ScreenedSubject s) =>
        [.. new[] { s.Document, s.IsEntity ? TaxRegistration(s) : null }.OfType<Document>()];

    /// <summary>docs/feature/identity-adjudication.md#contrastive-explanation.</summary>
    /// <param name="r">What Decide gave this pair with the same arguments: its codes are trusted, not read again.</param>
    public static IReadOnlyList<WouldChangeIf> Contrast(IdentityResult r, ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null,
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null)
    {
        if (r.Stage3Row is not (Stage3Rows.StrongSupport or Stage3Rows.ConsistentAtPrecision or Stage3Rows.PartialSupport or Stage3Rows.NoSupport)) return [];
        if (r.Evidence.ContainsKey(EvidenceGroup.EntityIdentifier)) return [];
        var dob = r.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth);
        if (dob?.Detail == Findings.ProfileMultipleDob) return [];

        var real = RealDates.Keep(s, p, news, asOf);
        // Scattered DOBs give no contrast also when one fits the calendar pattern (its code then stands for the DOB evidence).
        if (EvidenceBuilder.ProfileDatesScattered(real.Profile)) return [];
        var decided = new DecidedPair(r, s, p, real.Subject, real.Profile, HardConflictGate.CompareNationalIds(real.Subject, real.Profile), news, asOf, nameFrequency, matchWeight);
        return [.. Assumptions(dob).Select(decided.WouldChange).OfType<WouldChangeIf>()];
    }

    private sealed record AssumedEvidence(Evidence Evidence, Assumption Assumption, string Label)
    {
        public WouldChangeIf Gives(int? row, IdentityDecision decision, string code, string? hard = null) => Says(row, decision, code, Describe(Label, decision, row, code, hard));

        public WouldChangeIf Says(int? row, IdentityDecision decision, string code, string text) => new(Evidence.Group, Assumption, row, decision, code, text);
    }

    private sealed record DecidedPair(IdentityResult Result, ScreenedSubject SuppliedSubject, SourceProfile SuppliedProfile, ScreenedSubject Subject, SourceProfile Profile,
        HardConflictGate.NationalIds Ids, IReadOnlyList<NewsItem> News, DateOnly? AsOf, NameFrequencyPolicy? NameFrequency, FellegiSunterParameters? MatchWeight)
    {
        public WouldChangeIf? WouldChange(AssumedEvidence a) => a.Evidence switch
        {
            // A conflicting full DOB is the validated stage 1 rule, not a stage 3 row.
            { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Conflict } => a.Gives(null, IdentityDecision.NoMatch, a.Evidence.Detail!, a.Evidence.Detail),
            { Group: EvidenceGroup.DateOfBirth, Direction: Direction.Support } => UnderAgreeingBirth(a),
            { Group: EvidenceGroup.Document, Direction: Direction.Conflict } => UnderConflictingDocument(a),
            { Group: EvidenceGroup.Document, Direction: Direction.Support } => UnderAgreeingDocument(a),
            _ => AtStage3(a),
        };

        private Dictionary<EvidenceGroup, Evidence> EvidenceUnder(AssumedEvidence a) => new(Result.Evidence) { [a.Evidence.Group] = a.Evidence };

        // The whole decision re-run with the date supplied, so every direct match is asked too.
        private WouldChangeIf? UnderAgreeingBirth(AssumedEvidence a)
        {
            var (customer, profile) = AssumedBirth(SuppliedSubject, SuppliedProfile);
            var would = Decide(customer, profile, News, AsOf, NameFrequency, MatchWeight);
            return (would.Decision, would.Stage3Row) == (Result.Decision, Result.Stage3Row) ? null
                : a.Gives(would.Stage3Row, would.Decision, would.ReasonCodes[0], would.HardConflict);
        }

        private WouldChangeIf? UnderConflictingDocument(AssumedEvidence a)
        {
            if (Ids.SharesNumber) return null;
            if (!HardConflictGate.NationalIdConflictWouldApply(Subject, Profile)) return AtStage3(a);
            const string far = "若有效身分證字號至少三個字元不同且與名單性別不矛盾";
            var downgraded = HardConflictGate.SourceQualityConcern(Profile, EvidenceUnder(a), ReasonCodes.NationalIdConflict);
            return a.Says(null, downgraded ? IdentityDecision.Review : IdentityDecision.NoMatch, ReasonCodes.NationalIdConflict,
                downgraded ? $"{far}：第一階段硬衝突 {ReasonCodes.NationalIdConflict}，因來源品質降級仍需覆核"
                    : $"{far}：身分判斷為第一階段硬衝突 {ReasonCodes.NationalIdConflict}");
        }

        // The assumed document is the customer's type: UNIQUE support only for a type issued to one natural person.
        private WouldChangeIf? UnderAgreeingDocument(AssumedEvidence a)
        {
            if (Subject.Document is { } held && !held.DocumentType.IsPersonUnique) return null;
            if (Subject.Document is { } own && HardConflictGate.CompareNationalIds(Subject, Profile with { Documents = [.. Profile.Documents ?? [], own] }).Suspect)
                return a.Says(null, IdentityDecision.Review, ReasonCodes.SourceQualityDowngrade, $"若{a.Label}：因來源品質降級仍需覆核 {ReasonCodes.SourceQualityDowngrade}");
            var e = EvidenceUnder(a);
            if (DirectMatchWould(Result, Subject, Profile, e)) return a.Gives(null, IdentityDecision.Match, DirectDocumentMatch.Reason);
            if (DirectDocumentBirthMatch.Holds(Subject, Profile, e, CodesWithRecorded(Result, Subject, Profile), DirectNameBirthMatch.SuppliedBirth.Of(SuppliedSubject, SuppliedProfile)))
                return a.Gives(null, IdentityDecision.Match, DirectDocumentBirthMatch.Reason);
            return AtStage3(a);
        }

        // The direct name and birth match's refusal cannot arise here: an agreeing document is already the direct match.
        // The outcome always differs from the result's: the contrast runs on rows 3 to 6, an assumed document makes row 1 or 2.
        private WouldChangeIf AtStage3(AssumedEvidence a)
        {
            var e = EvidenceUnder(a);
            var (row, decision, code) = Stage3(e);
            var weights = MatchWeight ?? FellegiSunterParameters.Default;
            var weight = Subject.IsEntity ? null : FellegiSunter.Weigh(e, Subject, Profile, weights, NameFrequency);
            if (weight is not null && WeightConcludesMatch(weight, e, Profile, Ids.Suspect, weights, CodesWithRecorded(Result, Subject, Profile)))
                return a.Gives(null, IdentityDecision.Match, ReasonCodes.FsWeightMatch);
            if (weight is not null && WeightConcludesNoMatch(weight, e, Profile, Ids.Suspect, weights) && !NegativesRestOnOneDocument(weight, e, weights))
                return a.Gives(row, IdentityDecision.NoMatch, ReasonCodes.FsWeightNoMatch);
            return a.Gives(row, decision, code);
        }
    }

    // Any real date will do where neither side gives a real one: the assumption is that both agree.
    private static readonly PartialDate AnyFullBirthDate = new(1970, 1, 1);

    private static (ScreenedSubject Customer, SourceProfile Profile) AssumedBirth(ScreenedSubject s, SourceProfile p)
    {
        if (s.DateOfBirth is { Precision: DatePrecision.Day } own) return (s, p with { DatesOfBirth = [own] });
        if (p.DatesOfBirth.Where(d => d.Precision == DatePrecision.Day).Distinct().ToList() is [var one]) return (s with { DateOfBirth = one }, p);
        var stand = (s.DateOfBirth ?? (p.DatesOfBirth.Count > 0 ? p.DatesOfBirth[0] : null)) is { } partial && partial.IsRealDate()
            ? new PartialDate(partial.Year, partial.Month ?? 1, 1) : AnyFullBirthDate;
        return (s with { DateOfBirth = stand }, p with { DatesOfBirth = [stand] });
    }

    private static string Describe(string label, IdentityDecision decision, int? row, string code, string? hard = null) => decision switch
    {
        IdentityDecision.Match => code switch
        {
            DirectDocumentMatch.Reason => $"若{label}：身分判斷為證件直接相符 {code}（MATCH）",
            DirectNameBirthMatch.Reason => $"若{label}：身分判斷為姓名與出生日期直接相符 {code}（MATCH）",
            DirectDocumentBirthMatch.Reason => $"若{label}：身分判斷為證件與完整出生日期直接相符 {code}（MATCH）",
            ReasonCodes.FsWeightMatch => $"若{label}：身分判斷依比對權重為同一人 {code}（MATCH）",
            _ => throw new InvalidOperationException($"No MATCH rule is named {code}."),
        },
        IdentityDecision.NoMatch when code == ReasonCodes.FsWeightNoMatch => $"若{label}：身分判斷依比對權重為不是同一人 {code}（NO_MATCH）",
        _ when row is { } r => $"若{label}：身分判斷移至第三階段第 {r} 列 {code}",
        IdentityDecision.NoMatch when hard is not null => $"若{label}：身分判斷為第一階段硬衝突 {hard}",
        _ => $"若{label}：仍需覆核 {code}",
    };

    private static bool DirectMatchWould(IdentityResult r, ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        !s.IsEntity && DirectDocumentMatch.NameHolds(e) && DirectDocumentMatch.NothingAgainst(p, e, r.HardConflict, r.ReasonCodes)
        && DirectDocumentMatch.Against(e, CodesWithRecorded(r, s, p)).Count == 0;

    // What Decide hands the MATCH paths: r lists DEATH_BEFORE_ACCOUNT_OPENING only without HIGH or UNIQUE support, so add it.
    private static IReadOnlyList<string> CodesWithRecorded(IdentityResult r, ScreenedSubject s, SourceProfile p) =>
        HardConflictGate.DeathBeforeAccountOpening(s, p) ? [.. r.ReasonCodes, ReasonCodes.DeathBeforeAccountOpening] : r.ReasonCodes;

    private static List<AssumedEvidence> Assumptions(Evidence? dob)
    {
        var assumptions = new List<AssumedEvidence>
        {
            new(new(EvidenceGroup.Document, Direction.Support, ComparisonStatus.Exact, Strength.Unique), Assumption.Agree, "同類證件相符"),
            new(new(EvidenceGroup.Document, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.DocumentIdentityConflict), Assumption.Conflict, "同類證件不符"),
        };
        if (dob?.Status != ComparisonStatus.Exact)
        {
            assumptions.Add(new(new(EvidenceGroup.DateOfBirth, Direction.Support, ComparisonStatus.Exact, Strength.High), Assumption.Agree, "完整出生日期相符"));
            assumptions.Add(new(new(EvidenceGroup.DateOfBirth, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.FullDobConflict), Assumption.Conflict,
                $"完整出生日期相差逾 {EvidenceBuilder.DobToleranceYears} 年"));
        }
        return assumptions;
    }

    /// <param name="deathFirst">The contrast leaves it false: each of its assumptions is HIGH or UNIQUE support or a conflict, under which it never holds.</param>
    private static (int, IdentityDecision, string) Stage3(IReadOnlyDictionary<EvidenceGroup, Evidence> e, bool deathFirst = false)
    {
        var supports = e.Values.Where(v => v.IsSupport).ToArray();

        Evidence? ConflictIn(EvidenceGroup[] groups) => groups.Select(g => e.GetValueOrDefault(g)).FirstOrDefault(v => v?.Status == ComparisonStatus.Conflict);
        if (ConflictIn(ProfileGroupsWithConflictCode) is { } conflict)
            return (Stage3Rows.Conflict, IdentityDecision.Review, conflict.Detail!);

        // An agreeing document outranks what news states next to a name: that conflict is recorded beside row 2.
        if (supports.Any(v => v.Strength == Strength.Unique))
            return (Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement);

        if (ConflictIn(NewsGroupsWithConflictCode) is { } stated)
            return (Stage3Rows.Conflict, IdentityDecision.Review, stated.Detail!);

        // These rule out rows 3 and 4 without concluding; the notes' far birth date blocks only the automatic MATCH.
        var oppositeGenders = e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict;
        var recordedConflict = NativeNames.In(e.GetValueOrDefault(EvidenceGroup.Name)) || deathFirst;
        if (!oppositeGenders && !recordedConflict && supports.Any(v => v.Strength == Strength.High) && supports.Length >= IdentityParameters.StrongSupportMinimumCount)
            return (Stage3Rows.StrongSupport, IdentityDecision.ProbableMatch, ReasonCodes.StrongSupportCombination);

        var dobAgrees = e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.IsSupport == true;
        if (PrerequisitesSettled(e) && !oppositeGenders && !recordedConflict && dobAgrees)
            return (Stage3Rows.ConsistentAtPrecision, IdentityDecision.ProbableMatch, ReasonCodes.ConsistentAtAvailablePrecision);

        return supports.Length > 0
            ? (Stage3Rows.PartialSupport, IdentityDecision.Review, ReasonCodes.PartialSupportOnly)
            : (Stage3Rows.NoSupport, IdentityDecision.Review, ReasonCodes.NoNonPrerequisiteSupport);
    }

    internal static bool PrerequisitesSettled(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        new[] { EvidenceGroup.Name, EvidenceGroup.Gender, EvidenceGroup.Nationality }.All(g => e.GetValueOrDefault(g)?.Status == ComparisonStatus.Exact)
        && !new[] { EvidenceGroup.Document, EvidenceGroup.Employment }.Any(g => IsUnsettled(e.GetValueOrDefault(g)));

    internal static bool IsUnsettled(Evidence? v) =>
        v?.Status is ComparisonStatus.Conflict or ComparisonStatus.Uncertain
        && v.Detail != EvidenceBuilder.NotComparable
        && v.Detail != EvidenceDetails.SameOrganizationPossiblePeriod;

    private static bool NoBilateralDirectIdentifier(CandidatePair pair) =>
        !BothHaveFullDob(pair.Subject, pair.Profile) && !BothHaveComparableDocument(pair.Subject, pair.Profile);

    private static bool BothHaveFullDob(ScreenedSubject s, SourceProfile p) =>
        s.DateOfBirth?.Precision == DatePrecision.Day && p.DatesOfBirth.Any(d => d.Precision == DatePrecision.Day);

    private static bool BothHaveComparableDocument(ScreenedSubject s, SourceProfile p) =>
        s.Document is { } d && (p.Documents ?? []).Any(x => x.IsComparableWith(d, person: true));
}
