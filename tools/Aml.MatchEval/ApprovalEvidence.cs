using Aml.Core.Identity;
using Aml.Core.PublicText;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private sealed record ApprovalDate(string Source, bool OutsideTolerance, bool YearGapOverTwo, bool Agrees);
    private sealed record ApprovalSupport(string Code, string Group, string Strength, decimal Points, string Source);
    private sealed record ApprovalPairEvidence(List<ApprovalDate> Dates, string? HardConflict, IReadOnlyList<string> ReasonCodes,
        int? Stage3Row, string IdentityDecision, string? DobDetail, string? StatedDobDetail, bool Entity)
    {
        public IReadOnlyList<string> Applied { get; init; } = [];
        public ApprovalSupport[] Support { get; init; } = [];
    }

    private sealed record ApprovalRow(string BirthSource, string BirthPath, bool BirthOutsideTolerance, bool BirthYearGapOverTwo,
        ApprovalDate[] BirthSources, string? HardConflict, IReadOnlyList<string> ReasonCodes, int? Stage3Row, string IdentityDecision,
        string? DobDetail, string? StatedDobDetail, bool Held, bool Entity, IReadOnlyList<string> Applied, ApprovalSupport[] Support);

    private static ApprovalDate ReadApprovalDate(string source, PartialDate customer, IReadOnlyList<PartialDate> dates) =>
        new(source, dates.All(d => customer.IsMoreThanYearsApart(d, EvidenceBuilder.DobToleranceYears)),
            dates.All(d => Math.Abs(customer.Year - d.Year) > EvidenceBuilder.DobToleranceYears), dates.Any(customer.AgreesWith));

    private static ApprovalPairEvidence ApprovalPair(ScreenedSubject subject, SourceProfile profile, IReadOnlyList<NewsItem> news,
        DateOnly asOf, IdentityResult identity, PartialDate[] structured)
    {
        var detail = identity.Evidence.GetValueOrDefault(EvidenceGroup.DateOfBirth)?.Detail;
        var stated = identity.Evidence.GetValueOrDefault(EvidenceGroup.StatedBirthDate);
        List<ApprovalDate> sources = [];
        if (subject.DateOfBirth is { } dob && dob.IsRealDate(asOf))
        {
            if (structured.Length > 0) sources.Add(ReadApprovalDate("structured", dob, structured));
            // This product reason requires all note birth dates to be far and every four-digit year outside tolerance.
            if (detail == ReasonCodes.NotesBirthDateConflict || identity.ReasonCodes.Contains(ReasonCodes.NotesBirthDateConflict))
                sources.Add(new("notes", true, true, false));
            if (stated != null)
            {
                var dates = news.SelectMany(n => NewsIdentifiers.Read(n.Text, profile.Names))
                    .Where(i => i.Kind == NewsIdentifierKind.BirthDate && i.Text != null)
                    .Select(i => NewsBirthDates.Parse(i.Text!)).OfType<PartialDate>().Where(d => d.IsRealDate(asOf)).Distinct().ToArray();
                var precise = dates.Where(d => !dates.Any(x => x.Precision > d.Precision && d.AgreesWith(x))).ToArray();
                if (precise.Length > 0) sources.Add(ReadApprovalDate("news", dob, precise));
            }
        }
        return new(sources, identity.HardConflict, identity.ReasonCodes, identity.Stage3Row, identity.Decision.ToString(),
            detail, stated?.Detail, !profile.RecordType.Equals("Person", StringComparison.OrdinalIgnoreCase));
    }

    internal static void CheckApprovalEvidence()
    {
        var customer = new PartialDate(1980, 6, 15);
        var near = ReadApprovalDate("structured", customer, [new(1982)]);
        var far = ReadApprovalDate("context", customer, [new(1973)]);
        var mixed = ReadApprovalDate("structured", customer, [new(1982), new(1961)]);
        if (near.OutsideTolerance || near.YearGapOverTwo || !far.OutsideTolerance || !far.YearGapOverTwo ||
            mixed.OutsideTolerance || mixed.YearGapOverTwo)
            throw new InvalidDataException("Approval birth tolerance must use every stated date and its precision.");
        var evidence = new ApprovalPairEvidence([], null, [], 4, "Review", null, null, false);
        var product = new ScoreProduct([], false, false) { Approval = evidence, ContextBirth = true, ContextBirthYear = far };
        var levels = Enumerable.Repeat("missing", 10).ToArray();
        var context = ApprovalDetails(product, levels, "REVIEW");
        var downgrade = ApprovalDetails(product with
        {
            Approval = evidence with
            {
                HardConflict = ReasonCodes.DobConflict,
                ReasonCodes = [ReasonCodes.DobConflict, ReasonCodes.SourceQualityDowngrade]
            }
        }, levels, "REVIEW");
        levels[0] = "year-agree";
        var fallback = ApprovalDetails(product with { ContextBirthYear = new("context", false, false, true) }, levels, "REVIEW");
        if (context.BirthPath != "context-review" || downgrade.BirthPath != "downgraded-conflict" ||
            ApprovalDetails(product, levels, "NO_MATCH").BirthPath != "veto" ||
            fallback.Support is not [{ Strength: "Low", Points: 8, Source: "context" }])
            throw new InvalidDataException("Approval origin, direct veto or contextual support changed.");
    }

    private static ApprovalRow ApprovalDetails(ScoreProduct product, string[] levels, string direct)
    {
        var evidence = product.Approval ?? throw new InvalidDataException("Missing approval evidence.");
        ApprovalDate[] dates = product.ContextBirthYear is { } contextual ? [.. evidence.Dates, contextual] : [.. evidence.Dates];
        string source = dates.Length == 0 ? "missing" : dates.Length == 1 ? dates[0].Source : "multiple";
        bool far = dates.Length > 0 && dates.All(d => d.OutsideTolerance);
        bool farYear = dates.Length > 0 && dates.All(d => d.YearGapOverTwo);
        string path = dates.Length == 0 ? "missing" : direct == "NO_MATCH" ? "veto" : direct == "MATCH" ? "direct-match" :
            evidence.DobDetail == ReasonCodes.DobCalendarYearPattern ? "calendar" :
            evidence.HardConflict != null && evidence.ReasonCodes.Contains(ReasonCodes.SourceQualityDowngrade) ? "downgraded-conflict" :
            evidence.HardConflict != null ? "pending-conflict" : evidence.Entity ? "entity-review" :
            dates.Any(d => d.OutsideTolerance) && !far ? "mixed-evidence" : far ? source + "-review" :
            dates.Any(d => d.Agrees) ? "agreement" : "within-tolerance";
        var support = evidence.Support.ToList();
        if (product.ContextDocument && levels[3] == "agree" && !support.Any(i => i.Group == nameof(EvidenceGroup.Document)))
            support.Add(new("document-agree", nameof(EvidenceGroup.Document), Strength.Unique.ToString(), ItemPolicy.Document, "context"));
        if (product.ContextBirth && !support.Any(i => i.Group == nameof(EvidenceGroup.DateOfBirth)))
        {
            if (levels[0] == "year-agree")
                support.Add(new("birth-year-agree", nameof(EvidenceGroup.DateOfBirth), Strength.Low.ToString(), ItemPolicy.DobYear, "context"));
            if (levels[0] is "partial-gap-1" or "partial-gap-2")
                support.Add(new(ReasonCodes.DobAgreesWithinTolerance, nameof(EvidenceGroup.DateOfBirth), Strength.Low.ToString(), ItemPolicy.DobWithinTolerance, "context"));
        }
        return new(source, path, far, farYear, dates, evidence.HardConflict, evidence.ReasonCodes, evidence.Stage3Row,
            evidence.IdentityDecision, evidence.DobDetail, evidence.StatedDobDetail, product.Held, evidence.Entity, evidence.Applied, [.. support]);
    }
}
