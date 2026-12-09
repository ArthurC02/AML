using Aml.Core.NameStatistics;
using Aml.Core.Normalization;
using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.Core.Identity;

/// <summary>Identity decision: entity records, then hard conflicts, direct document agreement, direct name and birth agreement,
/// direct document and birth agreement, and the stage 3 table.</summary>
public static class IdentityDecisionPolicy
{
    // A DOB or Profile gender conflict never reaches stage 3: the gate closes it (HardConflictGate.Check).
    private static readonly EvidenceGroup[] ProfileGroupsWithConflictCode = [EvidenceGroup.Document];
    // What attached news says that conflicts without concluding: the advisory implausible age at a dated document first
    // (a TEMPORAL_ROLE conflict reaching stage 3 is only that: a role-table one stops at the gate), then stated values.
    private static readonly EvidenceGroup[] NewsGroupsWithConflictCode = [EvidenceGroup.TemporalRole, EvidenceGroup.StatedAge, EvidenceGroup.StatedBirthDate];

    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, NewsItem? news = null, DateOnly? asOf = null) =>
        Decide(s, p, news is null ? [] : [news], asOf);

    /// <param name="news">Every news item attached to the Profile; what each states next to the name is read as described in <see cref="EvidenceBuilder.Build(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem})"/>.</param>
    /// <param name="asOf">The analysis date: a date after it is missing (<see cref="RealDates"/>); without it no future bound applies.</param>
    /// <param name="nameFrequency">The countries with name statistics and their numbers (<see cref="DirectNameBirthMatch"/>); <see cref="NameFrequencyPolicy.Default"/> when null.</param>
    /// <param name="matchWeight">The match weight's parameter set (<see cref="FellegiSunter"/>); <see cref="FellegiSunterParameters.Default"/> when null.</param>
    public static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, DateOnly? asOf = null, NameFrequencyPolicy? nameFrequency = null,
        FellegiSunterParameters? matchWeight = null) =>
        Decide(s, p, news, PairTexts.ReadNews(p, news), asOf, nameFrequency, matchWeight);

    /// <summary>
    /// As <see cref="Decide(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, DateOnly?, NameFrequencyPolicy?, FellegiSunterParameters?)"/>,
    /// from each item's stated reading made elsewhere: the items' texts are not read, their dates are.
    /// </summary>
    /// <param name="stated">Each item's stated reading (<see cref="NewsStated"/>), in the order of <paramref name="news"/>, one
    /// per item; that each was read for <paramref name="p"/>'s names is trusted, not checked.</param>
    /// <exception cref="ArgumentException">The readings are not one per item.</exception>
    internal static IdentityResult Decide(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news, IReadOnlyList<NewsStated> stated, DateOnly? asOf = null,
        NameFrequencyPolicy? nameFrequency = null, FellegiSunterParameters? matchWeight = null)
    {
        if (stated.Count != news.Count)
            throw new ArgumentException($"One stated reading per news item is needed: {stated.Count} readings for {news.Count} items.", nameof(stated));
        var pair = CandidatePair.Of(s, p, news, stated, asOf);
        var weights = matchWeight ?? FellegiSunterParameters.Default;
        var result = Decide(pair, nameFrequency ?? NameFrequencyPolicy.Default, weights);
        // Every person subject against a Person record carries its weight, whatever decided the pair.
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
        // The gate, run once. Where no rule fires, a far birth date the notes state (HardConflictGate.NotesBirthFacts) is a
        // review note, never a conclusion: shown on the DATE_OF_BIRTH evidence (still PROFILE_MISSING, so no rule reads it as
        // a DOB) and among the reason codes, and it blocks both direct matches.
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

        // Recorded against every automatic MATCH whatever the support. A far birth date the notes state needs no entry here:
        // the DATE_OF_BIRTH evidence carries it, and every MATCH path reads the evidence (DirectDocumentMatch.Against).
        var deathBeforeOpening = HardConflictGate.DeathBeforeAccountOpening(s, p);
        List<string> recorded = deathBeforeOpening ? [ReasonCodes.DeathBeforeAccountOpening] : [];
        // Notes the notes rules read but could not read whole: against the direct document match and the weight's MATCH, and
        // always among the stage 3 codes (after the weight's MATCH is asked), so a MATCH they closed says why. The two direct
        // birth matches need a Profile DOB of its own, where the notes rules read nothing and no gap is given.
        var notesGaps = HardConflictGate.NotesGaps(pair);
        List<string> againstMatch = [.. recorded, .. notesGaps];

        List<string> blockedBy = [];
        if (!s.IsEntity && DirectDocumentMatch.Holds(p, e, hardConflict: null, reasonCodes: []))
        {
            // Strong counter-evidence the rules record without a conflict status keeps the pair on stage 3, said in its codes.
            blockedBy = DirectDocumentMatch.Against(e, againstMatch);
            if (blockedBy.Count == 0)
                return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectDocumentMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]);
        }

        // Without a document: the name, the one full birth date, gender and a nationality with name statistics, for a name not common there.
        var nameBirth = DirectNameBirthMatch.Read(pair, e, recorded, nameFrequency);
        // The numbers it used are the NAME evidence's note, as a native-name conflict's words are; the reason code stays bare.
        if (nameBirth?.Note is { } note) e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.Name] = e[EvidenceGroup.Name] with { Note = note } };
        if (nameBirth is { Match: true })
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectNameBirthMatch.Reason]);

        // The document and the full birth date agree, the name only relates: the direct document match without its name condition.
        if (DirectDocumentBirthMatch.Holds(s, p, e, recorded, pair.Supplied))
        {
            e = new Dictionary<EvidenceGroup, Evidence>(e) { [EvidenceGroup.Document] = e[EvidenceGroup.Document] with { Note = DirectDocumentBirthMatch.DocumentNote(s.Document!) } };
            return new IdentityResult(e, null, null, IdentityDecision.Match, [DirectDocumentBirthMatch.Reason, ReasonCodes.UniqueIdentifierAgreement]);
        }

        var deathFirst = deathBeforeOpening && !HardConflictGate.HasStrongSupport(e);
        var (row, decision, code) = Stage3(e, deathFirst);
        var reasons = new List<string> { code };
        if (ids.Suspect) reasons.Add(ReasonCodes.SourceQualityDowngrade);
        if (e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict) reasons.Add(ReasonCodes.NewsGenderDifference);
        if (NativeNames.In(e[EvidenceGroup.Name])) reasons.Add(ReasonCodes.NativeNameConflict);
        if (CalendarYearPattern(e)) reasons.Add(ReasonCodes.DobCalendarYearPattern);
        if (deathFirst) reasons.Add(ReasonCodes.DeathBeforeAccountOpening);
        if (row == Stage3Rows.UniqueIdentifier)
            reasons.AddRange(NewsGroupsWithConflictCode.Select(g => e.GetValueOrDefault(g)).Where(v => v?.Status == ComparisonStatus.Conflict).Select(v => v!.Detail!));
        reasons.AddRange(blockedBy.Concat(notesCode).Distinct().Where(c => !reasons.Contains(c)));
        if (NoBilateralDirectIdentifier(pair)) reasons.Add(ReasonCodes.NoBilateralDirectIdentifier);
        if (nameBirth is { Verdict: DirectNameBirthMatch.Verdict.Common }) reasons.Add(DirectNameBirthMatch.CommonName);
        if (s.IsEntity) return new IdentityResult(e, null, row, decision, reasons);

        var weight = FellegiSunter.Weigh(e, s, p, weights, nameFrequency);
        if (WeightConcludesMatch(weight, e, p, ids.Suspect, weights, [.. reasons, .. againstMatch]))
        {
            if (nameBirth is null)
                return new IdentityResult(e, null, null, IdentityDecision.Match, [ReasonCodes.FsWeightMatch, .. reasons]) { MatchWeight = weight };
            // The direct name and birth match applied and refused the pair: the weight's MATCH is closed, said by the rule's
            // own code (a common name) or by NotMet, and the row decides.
            if (nameBirth.Verdict == DirectNameBirthMatch.Verdict.Declined) reasons.Add(DirectNameBirthMatch.NotMet);
        }
        // Read by the MATCH paths through againstMatch only; listed here so that a pair whose MATCH they closed says why. The
        // contrast reads them here (CodesWithRecorded).
        reasons.AddRange(notesGaps.Where(c => !reasons.Contains(c)));
        if (WeightConcludesNoMatch(weight, e, p, ids.Suspect, weights))
        {
            if (!NegativesRestOnOneDocument(weight, e, weights))
                return new IdentityResult(e, null, row, IdentityDecision.NoMatch, [ReasonCodes.FsWeightNoMatch, .. reasons]) { MatchWeight = weight };
            // Every other condition held: the one-document guard alone closed the weight's NO_MATCH, said by its code; the row decides.
            reasons.Add(ReasonCodes.FsWeightNegativesOneDocument);
        }
        return new IdentityResult(e, null, row, decision, reasons) { MatchWeight = weight };
    }

    /// <summary>
    /// FS_WEIGHT_MATCH (identity-adjudication.md#calibration-weight), at stage 3 of a person subject against a Person record:
    /// an upper threshold is set and the weight is at or above it; one of the set's discriminating groups agrees at its
    /// support strength or stronger (default HIGH; the name, gender and nationality never count); and nothing stands against the
    /// pair: what blocks the direct document match (<see cref="DirectDocumentMatch.NothingAgainst"/>, its strong
    /// counter-evidence on <paramref name="codes"/> or the evidence, an unsettled document), no informative negative term,
    /// no source-quality concern about the record, no suspect national IDs, and the Profile's birth date not uncertain.
    /// Decide also closes it where the direct name and birth match applied and refused the pair
    /// (<see cref="DirectNameBirthMatch.Read"/> not null and not MATCH).
    /// </summary>
    /// <param name="codes">The stage 3 reason codes, DEATH_BEFORE_ACCOUNT_OPENING where its facts hold and the notes gaps (<see cref="HardConflictGate.NotesGaps"/>).</param>
    private static bool WeightConcludesMatch(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, bool suspectNationalIds,
        FellegiSunterParameters weights, IReadOnlyList<string> codes) =>
        weights.MatchAtOrAbove is { } threshold && w.Total >= threshold
        && e.Values.Any(v => v.IsSupport && v.Strength >= weights.MatchSupportStrength && weights.DiscriminatingGroups.Contains(v.Group))
        && DirectDocumentMatch.NothingAgainst(p, e, hardConflict: null, codes) && DirectDocumentMatch.Against(e, codes).Count == 0
        && !IsUnsettled(e.GetValueOrDefault(EvidenceGroup.Document))
        && !w.Terms.Any(t => t.Weight <= weights.InformativeNegativeWeight)
        && !suspectNationalIds && !HardConflictGate.SuspectSourceRecord(p)
        && !BirthDateUncertain(e, p);

    // DOB_CALENDAR_YEAR_PATTERN, or scattered Profile birth dates read as ambiguity.
    private static bool BirthDateUncertain(IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p) =>
        CalendarYearPattern(e) || EvidenceBuilder.ProfileDatesScattered(p);

    /// <summary>
    /// FS_WEIGHT_NO_MATCH (identity-adjudication.md#calibration-weight), at stage 3 of a person subject against a Person record:
    /// a lower threshold is set and the weight is at or below it; at least the minimum count of groups whose own term is
    /// informative negative (the name alone never concludes); no support at the set's blocking strength or stronger
    /// (default MEDIUM); no source-quality concern
    /// (the ones every gate rule shares, suspect national IDs); and the Profile's birth date is not uncertain (the calendar
    /// pattern, scattered DOBs). Decide and the contrast then also need <see cref="NegativesRestOnOneDocument"/> false.
    /// </summary>
    private static bool WeightConcludesNoMatch(MatchWeight w, IReadOnlyDictionary<EvidenceGroup, Evidence> e, SourceProfile p, bool suspectNationalIds,
        FellegiSunterParameters weights) =>
        weights.NoMatchAtOrBelow is { } threshold && w.Total <= threshold
        && w.Terms.Count(t => t.Weight <= weights.InformativeNegativeWeight) >= weights.MinimumNegativeGroups
        && !e.Values.Any(v => v.IsSupport && v.Strength >= weights.NoMatchBlockingSupport)
        && !suspectNationalIds && !HardConflictGate.SharedSourceQualityConcern(p, e)
        && !BirthDateUncertain(e, p);

    /// <summary>
    /// The weight's NO_MATCH is closed because the informative negative facts that carry it rest on one document
    /// (FS_WEIGHT_NEGATIVES_ONE_DOCUMENT, identity-adjudication.md#calibration-weight; the requester's guard): beside the name,
    /// which alone never concludes, every informative negative fact is read from a text (a STATED_* group, or evidence that
    /// names its <see cref="Evidence.Sources"/>), and one document is a source of every one of them, or one of them names no
    /// source (none, or a blank one). One misattributed article about a namesake is one piece of evidence, however many facts it states. A negative
    /// fact from a structured field other than the name (a nationality, a document under a set that weighs it) opens it.
    /// </summary>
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

    /// <summary>The DATE_OF_BIRTH evidence carries NOTES_BIRTH_DATE_CONFLICT (<see cref="HardConflictGate.NotesBirthFacts"/>).</summary>
    internal static bool NotesBirthDiffers(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.NotesBirthDateConflict;

    /// <summary>The DATE_OF_BIRTH evidence carries DOB_CALENDAR_YEAR_PATTERN (EvidenceBuilder.DateOfBirthEvidence).</summary>
    internal static bool CalendarYearPattern(IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        e.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail == ReasonCodes.DobCalendarYearPattern;

    /// <summary>A pair a hard conflict decides carries no advisory age hint: the hint asks for a review that the conflict settles.</summary>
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

    /// <summary>
    /// Entity evidence groups: a registration number with its jurisdiction, or an IMO number for a vessel. An equal registration
    /// number concludes MATCH, DIRECT_ENTITY_IDENTIFIER_MATCH (user, 2026-12-08: 「法人統一編號完全相同就是MATCH」), and so does an
    /// equal IMO number (user, 2026-12-08: 「可以，他就是id」), whatever the names (names that differ are said in the
    /// identifier's note). The limits: the number is valid (<see cref="RegistrationNumbers"/>); neither side holds another
    /// number of that kind (and registry; user, 2026-12-08, 「保守」, for the registration number; by analogy for the IMO number);
    /// no comparable pair of the other kind differs; a registration number needs an organisation record and a subject read
    /// affirmatively as a legal person (<see cref="ScreenedSubject.IsLegalPerson"/>), and a Taiwan one a uniform-number label on
    /// both sides (the briefing session's, from a second-family review), an IMO number a
    /// vessel record and a subject that is itself a ship (<see cref="ScreenedSubject.IsVessel"/>; the briefing session's). Any other equal pair (an invalid number, a vessel record's registration
    /// number, another number, said in the note) is UNIQUE support (PROBABLE_MATCH, externally REVIEW). Any equal pair
    /// outweighs a different one; with none, a different number under the same key is a conflict (REVIEW). A natural-person
    /// subject is never compared with an entity record. Nothing here is automatic NO_MATCH.
    /// </summary>
    private static IdentityResult EntityDecision(CandidatePair pair, Dictionary<EvidenceGroup, Evidence> e)
    {
        const EvidenceGroup g = EvidenceGroup.EntityIdentifier;
        var (s, p) = (pair.Subject, pair.Profile);
        if (!s.IsEntity) return new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
        var subject = SubjectEntityIdentifiers(s);
        var profile = (p.Documents ?? []).Where(d => d.DocumentType.IsEntity).ToList();
        var comparable = subject.SelectMany(a => profile.Where(b => EvidenceBuilder.AreComparable(a, b)), (a, b) => (a, b)).ToList();
        if (comparable.Count == 0)
        {
            e[g] = new(g, Direction.Neutral, subject.Count == 0 ? ComparisonStatus.SubjectMissing : profile.Count == 0 ? ComparisonStatus.ProfileMissing : ComparisonStatus.Uncertain);
            // A senior manager of the same name on both sides is partial support: a person still decides, but sooner.
            if (e.GetValueOrDefault(EvidenceGroup.Relationship)?.Detail == EvidenceDetails.SameNamedSeniorManager)
                return new IdentityResult(e, null, Stage3Rows.PartialSupport, IdentityDecision.Review, [ReasonCodes.EntitySeniorManagerAgreement]);
            // An organisation record whose name agrees by the organisation name comparison (a list vendor's, or a firm named on
            // a received page; identity-adjudication.md#organisation-name-comparison): a name alone concludes nothing (user:
            // name-only agreement stays REVIEW until measured); a full name or a stem is partial support, NORMAL, a short stem
            // LOW. Names that differ are no ground for NO_MATCH.
            return e[EvidenceGroup.Name].OrganisationNames?.Names is { Agrees: true } names
                ? new IdentityResult(e, null, names.Level == OrganisationNameLevel.ShortStem ? null : Stage3Rows.PartialSupport, IdentityDecision.Review,
                    [ReasonCodes.EntityNameAgreement])
                : new IdentityResult(e, null, null, IdentityDecision.Review, [ReasonCodes.NonPersonSubjectReview]);
        }
        var equal = comparable.Where(x => x.a.ComparableNumber(person: false) == x.b.ComparableNumber(person: false)).ToList();
        if (equal.Count > 0)
        {
            // The equal identifiers, each with what keeps it from concluding: another number of its kind (and registry) on a
            // side, or comparable numbers of the other kind that differ.
            var identifiers = equal.GroupBy(x => (Type: x.a.DocumentType, Key: x.a.ComparableNumber(person: false)!, Country: x.a.KeyCountry()))
                .Select(g => (g.Key.Type, g.Key.Key, g.Key.Country,
                    Labelled: g.Any(x => DocumentNumbers.IsUniformNumberLabel(x.a.TypeAsWritten) && DocumentNumbers.IsUniformNumberLabel(x.b.TypeAsWritten)),
                    Other: OtherNumberOfKind(g.Key.Type, g.Key.Key, g.Key.Country, subject, profile, p) ?? OtherKindDiffers(g.Key.Type, comparable))).ToList();
            // A valid IMO number between a ship subject and a vessel record, a valid registration number between an affirmative
            // legal person and an organisation record, labelled a uniform number on both sides when it is Taiwan's (a record
            // is never both, so one kind decides); anything else (an invalid number, a generic label, a party type that is
            // neither a person's nor a legal person's, an IMO number a company or aircraft record carries for a ship it
            // operates, a vessel record's registration number, another number): UNIQUE support on row 2.
            var deciding = identifiers.Where(i => i.Other is null && (i.Type.IsImo
                ? s.IsVessel && p.IsVesselRecord && RegistrationNumbers.IsValidImo(i.Key)
                : s.IsLegalPerson && p.IsOrganisationRecord && RegistrationNumbers.IsValid(i.Key, i.Country)
                    && (i.Country != TaiwanIdentity.RegistrationCountry || i.Labelled))).Select(i => i.Type).ToList();
            if (deciding.Count > 0)
            {
                var imo = !deciding.Exists(t => t.IsRegistration);
                e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, imo ? EvidenceDetails.SameImoNumber : null,
                    NamesDiffer(pair, e[EvidenceGroup.Name], imo ? "船舶 IMO 號碼" : "登記號碼"));
                return new IdentityResult(e, null, null, IdentityDecision.Match, [ReasonCodes.DirectEntityIdentifierMatch, ReasonCodes.EntityIdentifierAgreement]);
            }
            e[g] = new(g, Direction.Support, ComparisonStatus.Exact, Strength.Unique, Note: identifiers.Select(i => i.Other).FirstOrDefault(n => n is not null));
            return new IdentityResult(e, null, Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, [ReasonCodes.EntityIdentifierAgreement]);
        }
        e[g] = new(g, Direction.Conflict, ComparisonStatus.Conflict, Strength.None, ReasonCodes.EntityIdentifierConflict);
        return new IdentityResult(e, null, Stage3Rows.Conflict, IdentityDecision.Review, [ReasonCodes.EntityIdentifierConflict]);
    }

    // The pair's NAME evidence (the organisation name comparison for an organisation record, the person-name one for a vessel
    // record) compared and not EXACT (PARTIAL or CONFLICT, not across scripts), with a name to show on each side: said beside
    // the MATCH, every shown name of each side listed; it blocks nothing. Missing, masked or not comparable: no note.
    private static string? NamesDiffer(CandidatePair pair, Evidence name, string identifier)
    {
        if (name.Status is not (ComparisonStatus.Partial or ComparisonStatus.Conflict) || name.Detail == EvidenceDetails.NotComparableCrossScript) return null;
        static string Named(IEnumerable<string> names) => string.Join("、", names.Where(n => OrganisationNames.Key(n) is not null).Select(n => $"「{n}」"));
        var (subject, profile) = (Named(pair.Subject.Names), Named(pair.Profile.Names));
        return subject.Length == 0 || profile.Length == 0 ? null
            : $"{identifier}相同，但名稱不完全相同：受檢對象{subject}；名單 {pair.Profile.ProfileKey}{profile}；依{identifier}判定為同一實體，請留意名稱差異（更名、譯名或分支機構）";
    }

    /// <summary>
    /// The note that one side holds another comparable number of the same kind beside the equal one <paramref name="key"/>, of
    /// the same registry (country) for a registration number, any for an IMO number: two companies' or ships' numbers on one
    /// record, or a subject that is not one; null when neither does. The same number written otherwise is not another.
    /// </summary>
    private static string? OtherNumberOfKind(DocumentType type, string key, string? country, List<Document> subject, List<Document> profile, SourceProfile p)
    {
        bool Other(Document d) => d.DocumentType == type && d.KeyCountry() == country && d.ComparableNumber(person: false) is { } other && other != key;
        var side = subject.Exists(Other) ? "受檢對象" : profile.Exists(Other) ? $"名單 {p.ProfileKey}" : null;
        return side is null ? null
            : type.IsImo ? $"船舶 IMO 號碼相同，但{side}另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核"
            : $"登記號碼相同，但{side}另載同一登記處（{country}）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核";
    }

    /// <summary>
    /// The note that a comparable pair of the other kind than <paramref name="type"/> differs (an equal IMO number beside
    /// different registration numbers of one registry on the two sides, or the reverse): evidence against itself; null when none does.
    /// </summary>
    private static string? OtherKindDiffers(DocumentType type, List<(Document a, Document b)> comparable) =>
        comparable.Where(x => x.a.DocumentType != type && x.a.ComparableNumber(person: false) != x.b.ComparableNumber(person: false))
            .Select(x => type.IsImo
                ? $"船舶 IMO 號碼相同，但雙方同一登記處（{x.a.ComparedCountry()}）的登記號碼不同，可能不是同一實體；未自動判定，請覆核"
                : "登記號碼相同，但雙方的船舶 IMO 號碼不同，可能不是同一實體；未自動判定，請覆核")
            .FirstOrDefault();

    private static List<Document> SubjectEntityIdentifiers(ScreenedSubject s) =>
        new[] { s.Document, TaxRegistration(s) }.OfType<Document>().Where(d => d.DocumentType.IsEntity).ToList();

    /// <summary>
    /// The subject's tax field as a registration number: Taiwan's (TW) when the subject names TW among its countries (國籍 for
    /// a legal person), or gives no nationality at all; the one country it names otherwise. No country (not comparable) when
    /// it names several and none is TW, or gives a nationality that is not read as a country (unrecognised, ambiguous: the
    /// value, or the reader's finding on 國籍). A Hong Kong company's number is never read as a 統一編號.
    /// </summary>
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

    // The customer's tax field is a uniform number by its label in the export.
    private const string TaxFieldLabel = "稅號/統一編號";

    // The reader's findings on a nationality given but not read as one country (TxtCaseReader.ReadCountryCell: AMBIGUOUS, or
    // PLACEHOLDER_TEXT for text that names none), on the customer's 國籍 1 / 國籍 2 and a related party's 國籍.
    private static readonly string[] NationalityUnread = [$"{Findings.Ambiguous}:國籍", "PLACEHOLDER_TEXT:國籍"];

    /// <summary>
    /// The documents the list search looks the subject up by (identity-adjudication.md#the-list-search-of-a-case): its
    /// document and, for a legal person, its tax registration number read as the entity decision reads it (REGISTRATION_NUMBER, TW unless the subject names another country).
    /// </summary>
    public static IReadOnlyList<Document> SearchDocuments(ScreenedSubject s) =>
        [.. new[] { s.Document, s.IsEntity ? TaxRegistration(s) : null }.OfType<Document>()];

    /// <summary>
    /// Contrastive explanation: the same document type and a full DOB, each assumed to agree and to conflict. An agreeing
    /// full DOB re-runs the whole decision (<see cref="Decide(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, DateOnly?, NameFrequencyPolicy?, FellegiSunterParameters?)"/>,
    /// stage 1 checks and every direct match included) on the pair given that date (<see cref="AssumedBirth"/>); a
    /// conflicting one is the stage 1 rule; a document assumption re-runs stage 3 and the weight's rules (MATCH, then NO_MATCH, as stage 3 orders them). An agreeing document under which
    /// the direct document match (<see cref="DirectDocumentMatch"/>), else the direct document and birth match
    /// (<see cref="DirectDocumentBirthMatch"/>), would hold is that MATCH instead of a row; a conflicting
    /// one beside a valid customer national ID assumes a valid number differing by at least three positions and
    /// consistent with the Profile gender, where the gate would consider NATIONAL_ID_CONFLICT. A number already
    /// present on the Profile rules that out. Outcomes on the current row are left out. Empty outside rows 3 to 6
    /// (which also leaves out hard conflicts and non-Person records) and for Profiles with scattered DOBs.
    /// </summary>
    /// <param name="r">What Decide gave this pair with these <paramref name="news"/> and <paramref name="asOf"/>: its codes are
    /// read as the facts Decide recorded (the notes' far birth date and gaps among them), not read again.</param>
    /// <param name="news">Every news item attached to the Profile, as given to <see cref="Decide(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, DateOnly?, NameFrequencyPolicy?, FellegiSunterParameters?)"/>.</param>
    /// <param name="nameFrequency">As given to <see cref="Decide(ScreenedSubject, SourceProfile, IReadOnlyList{NewsItem}, DateOnly?, NameFrequencyPolicy?, FellegiSunterParameters?)"/>.</param>
    /// <param name="matchWeight">As given there: an assumption under which the weight would conclude says FS_WEIGHT_MATCH or FS_WEIGHT_NO_MATCH.</param>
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

    /// <summary>One assumption of the contrast: the evidence assumed, whether it agrees or conflicts, and how it is said.</summary>
    private sealed record AssumedEvidence(Evidence Evidence, Assumption Assumption, string Label)
    {
        /// <summary>The pair under this assumption, said as <see cref="Describe"/> says it.</summary>
        public WouldChangeIf Gives(int? row, IdentityDecision decision, string code, string? hard = null) => Says(row, decision, code, Describe(Label, decision, row, code, hard));

        public WouldChangeIf Says(int? row, IdentityDecision decision, string code, string text) => new(Evidence.Group, Assumption, row, decision, code, text);
    }

    /// <summary>
    /// A pair as Decide gave it, asked what one assumption would change (<see cref="Contrast"/>): the result, the pair as
    /// supplied and with its real dates kept, its national IDs compared, and what Decide was given beside it.
    /// </summary>
    private sealed record DecidedPair(IdentityResult Result, ScreenedSubject SuppliedSubject, SourceProfile SuppliedProfile, ScreenedSubject Subject, SourceProfile Profile,
        HardConflictGate.NationalIds Ids, IReadOnlyList<NewsItem> News, DateOnly? AsOf, NameFrequencyPolicy? NameFrequency, FellegiSunterParameters? MatchWeight)
    {
        /// <summary>What the pair would be under the assumption; null where the assumption does not apply or changes nothing.</summary>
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

        // An agreeing full birth date is what Decide gives once the date is supplied: the whole decision is re-run on the
        // pair with that date, stage 1 checks and both direct matches included, and reported only when it differs.
        private WouldChangeIf? UnderAgreeingBirth(AssumedEvidence a)
        {
            var (customer, profile) = AssumedBirth(SuppliedSubject, SuppliedProfile);
            var would = Decide(customer, profile, News, AsOf, NameFrequency, MatchWeight);
            return (would.Decision, would.Stage3Row) == (Result.Decision, Result.Stage3Row) ? null
                : a.Gives(would.Stage3Row, would.Decision, would.ReasonCodes[0], would.HardConflict);
        }

        // A conflicting document: nothing where the Profile already holds the customer's number; the stage 1 rule where a
        // valid national ID at least three positions away would be considered (NationalIdConflictWouldApply); else stage 3.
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

        // An agreeing document is the customer's type: UNIQUE support only for a type issued to one natural person. A suspect
        // national ID keeps it in review; else the direct document match, then the direct document and birth match; else stage 3.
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

        // The same order as stage 3: the weight's MATCH, then its NO_MATCH, then the row; reported only where it differs.
        // Only a document is assumed here, and the weight's MATCH below needs nothing against the pair: where the direct
        // name and birth match applies (an EXACT name, a shared full birth date) an agreeing document is the direct
        // document match above, so the refusal that closes the weight's MATCH in Decide cannot arise.
        private WouldChangeIf? AtStage3(AssumedEvidence a)
        {
            var e = EvidenceUnder(a);
            var (row, decision, code) = Stage3(e);
            var weights = MatchWeight ?? FellegiSunterParameters.Default;
            var weight = Subject.IsEntity ? null : FellegiSunter.Weigh(e, Subject, Profile, weights, NameFrequency);
            if (weight is not null && WeightConcludesMatch(weight, e, Profile, Ids.Suspect, weights, CodesWithRecorded(Result, Subject, Profile)))
                return a.Gives(null, IdentityDecision.Match, ReasonCodes.FsWeightMatch);
            if (weight is not null && WeightConcludesNoMatch(weight, e, Profile, Ids.Suspect, weights) && !NegativesRestOnOneDocument(weight, e, weights))
                return (row, IdentityDecision.NoMatch) == (Result.Stage3Row, Result.Decision) ? null : a.Gives(row, IdentityDecision.NoMatch, ReasonCodes.FsWeightNoMatch);
            return (row, decision) == (Result.Stage3Row, Result.Decision) ? null : a.Gives(row, decision, code);
        }
    }

    // Stands in for a birth date neither side holds in full: the first of the year (and month) one side gives, else any
    // real date, since the assumption is that both agree.
    private static readonly PartialDate AnyFullBirthDate = new(1970, 1, 1);

    /// <summary>
    /// The pair as supplied, with an agreeing full birth date: a customer with a full date gives it to the Profile (which
    /// then holds that date alone); else the customer is given the Profile's one full date, the Profile's other dates
    /// kept; else both are given a stand-in.
    /// </summary>
    private static (ScreenedSubject Customer, SourceProfile Profile) AssumedBirth(ScreenedSubject s, SourceProfile p)
    {
        if (s.DateOfBirth is { Precision: DatePrecision.Day } own) return (s, p with { DatesOfBirth = [own] });
        if (p.DatesOfBirth.Where(d => d.Precision == DatePrecision.Day).Distinct().ToList() is [var one]) return (s with { DateOfBirth = one }, p);
        var stand = (s.DateOfBirth ?? (p.DatesOfBirth.Count > 0 ? p.DatesOfBirth[0] : null)) is { Year: var y } partial && y > 0
            ? new PartialDate(y, partial.Month ?? 1, 1) : AnyFullBirthDate;
        return (s with { DateOfBirth = stand }, p with { DatesOfBirth = [stand] });
    }

    /// <summary>
    /// What the pair would be under the assumption <paramref name="label"/>: a MATCH by the rule <paramref name="code"/> names,
    /// the weight's NO_MATCH (whatever its row), a stage 3 <paramref name="row"/>, a concluding stage 1
    /// <paramref name="hard"/> conflict, else REVIEW.
    /// </summary>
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
        // The weight's NO_MATCH keeps its stage 3 row, but the weight decided it.
        IdentityDecision.NoMatch when code == ReasonCodes.FsWeightNoMatch => $"若{label}：身分判斷依比對權重為不是同一人 {code}（NO_MATCH）",
        _ when row is { } r => $"若{label}：身分判斷移至第三階段第 {r} 列 {code}",
        IdentityDecision.NoMatch when hard is not null => $"若{label}：身分判斷為第一階段硬衝突 {hard}",
        _ => $"若{label}：仍需覆核 {code}",
    };

    /// <summary>The direct document match on the pair's evidence with an agreeing document assumed: everything but the document itself.</summary>
    private static bool DirectMatchWould(IdentityResult r, ScreenedSubject s, SourceProfile p, IReadOnlyDictionary<EvidenceGroup, Evidence> e) =>
        !s.IsEntity && DirectDocumentMatch.NameHolds(e) && DirectDocumentMatch.NothingAgainst(p, e, r.HardConflict, r.ReasonCodes)
        && DirectDocumentMatch.Against(e, CodesWithRecorded(r, s, p)).Count == 0;

    // What Decide hands the automatic MATCH paths beside the evidence: the pair's reason codes, which on a stage 3 row hold
    // every notes gap (Decide lists them there) and NOTES_BIRTH_DATE_CONFLICT (also on r's DATE_OF_BIRTH evidence), and
    // DEATH_BEFORE_ACCOUNT_OPENING where its facts hold, whatever the support (r lists it only without HIGH or UNIQUE support).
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

    /// <param name="deathFirst">DEATH_BEFORE_ACCOUNT_OPENING holds (<see cref="HardConflictGate.DeathBeforeAccountOpening"/>). The
    /// contrast leaves it false: each of its assumptions is HIGH or UNIQUE support or a conflict, under which it never holds.</param>
    private static (int, IdentityDecision, string) Stage3(IReadOnlyDictionary<EvidenceGroup, Evidence> e, bool deathFirst = false)
    {
        var supports = e.Values.Where(v => v.IsSupport).ToArray();

        // Every DOB, document, stated-age and news birth date conflict carries its code.
        Evidence? ConflictIn(EvidenceGroup[] groups) => groups.Select(g => e.GetValueOrDefault(g)).FirstOrDefault(v => v?.Status == ComparisonStatus.Conflict);
        if (ConflictIn(ProfileGroupsWithConflictCode) is { } conflict)
            return (Stage3Rows.Conflict, IdentityDecision.Review, conflict.Detail!);

        // An agreeing document outranks what news states next to a name: that conflict is recorded beside row 2.
        if (supports.Any(v => v.Strength == Strength.Unique))
            return (Stage3Rows.UniqueIdentifier, IdentityDecision.ProbableMatch, ReasonCodes.UniqueIdentifierAgreement);

        if (ConflictIn(NewsGroupsWithConflictCode) is { } stated)
            return (Stage3Rows.Conflict, IdentityDecision.Review, stated.Detail!);

        // Opposite genders in the Profile's own field never reach here (the gate's GENDER_CONFLICT); a gender attached news
        // states for the Profile person that differs from the customer's rules out rows 3 and 4 without concluding.
        var oppositeGenders = e.GetValueOrDefault(EvidenceGroup.StatedGender)?.Status == ComparisonStatus.Conflict;
        // Chinese-character names that differ under agreeing romanised names rule out rows 3 and 4 as a stated gender does.
        // So does a death before the account was opened. (A far birth date the Profile notes state rules out no row: it is a
        // review note that blocks only the automatic MATCH: both direct matches and the match weight's.)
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

    /// <summary>Name, gender and nationality EXACT, and neither the document nor the employment comparison unsettled (<see cref="IsUnsettled"/>).</summary>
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
