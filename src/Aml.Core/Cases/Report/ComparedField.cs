using System.Text.RegularExpressions;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Core.Cases.Report.CandidateWords;

namespace Aml.Core.Cases.Report;

internal sealed partial record ComparedField(ComparisonRow Row, string Item, string Side)
{
    public required bool OfAnEntity { get; init; }

    public string Name => Item.Split('（')[0];

    public string? Own => Worded(Row.SubjectValue);

    public string? Listed => Worded(Row.ProfileValue);

    public bool NotOfItsKind => OfAnEntity && Listed is null && Row.Field is ComparisonWords.Age or ComparisonWords.Gender;

    public bool DiffersFromTheNotes => Holds(ReasonCodes.NotesBirthDateConflict) && Row.Note is not null;

    public IEnumerable<string> DifferencesFromTheNews => Holds(ReasonCodes.NewsBirthDateAgrees) ? []
        : AllCodes().Intersect([ReasonCodes.AgeDifferenceAtReport, ReasonCodes.NewsBirthDateDifference, ReasonCodes.NewsGenderDifference]);

    public string Outcome => Row.Status switch
    {
        ComparisonStatus.Exact => Same,
        ComparisonStatus.Partial or ComparisonStatus.Uncertain when Holds(EvidenceDetails.NotComparable) || Holds(EvidenceDetails.NotComparableCrossScript) => NotCompared,
        ComparisonStatus.Partial => Holds(EvidenceDetails.NotIdenticalAfterNormalization) ? NotIdentical : PartlySame,
        ComparisonStatus.Conflict => Different,
        ComparisonStatus.Uncertain => Undecided,
        ComparisonStatus.ProfileMissing when DifferencesFromTheNews.Any() => Different,
        _ => NotOfItsKind && Own is null ? NotApplicable : NotCompared,
    };

    public string Answer => Outcome == NotApplicable ? NotOfAnEntity : SummarySentences.JoinParts(new[] { Compared(), Row.Note }.OfType<string>());

    private string Compared() => Row.Status switch
    {
        ComparisonStatus.Exact when string.Equals(Own, Listed, StringComparison.OrdinalIgnoreCase) => $"{Listed}，{SameAsCustomer(Side, Because(Codes()))}",
        ComparisonStatus.Exact => SameAsCustomer(Side, Because(Codes())) + BothValues(),
        ComparisonStatus.SubjectMissing or ComparisonStatus.ProfileMissing => $"{Outcome}：{Lacking()}{Because(Codes().Except([EvidenceDetails.NotComparable]))}",
        _ => Outcome + Because(Codes()) + BothValues(),
    };

    private string BothValues() => Holds(ReasonCodes.DobAgreesWithinTolerance) || Holds(ReasonCodes.DobCalendarYearPattern) ? "" : $"：{Values(Side, Own, Listed)}";

    public bool HoldsUnreadValue => AllCodes().Intersect(Findings.NotReadable).Any();

    private string Lacking() => (Own, Listed) switch
    {
        (null, null) when HoldsUnreadValue => Unread($"本行{Side}資料或名單", Name),
        (null, _) when HoldsUnreadValue => Unread($"本行{Side}資料", Name),
        (_, null) when HoldsUnreadValue => Unread("名單", Name),
        (null, null) => NeitherHas(Side, Name),
        (null, _) => CustomerLacks(Side, Name),
        (_, null) => ListLacks(Name),
        _ => SummarySentences.Noted(NotOfOneKind, Values(Side, Own, Listed)),
    };

    private IEnumerable<string> Codes() => AllCodes().Except([EvidenceDetails.NotADocument, EvidenceDetails.NotIdenticalAfterNormalization, .. Findings.NotReadable]);

    private IEnumerable<string> AllCodes() => (Row.Difference?.Split(EvidenceDetails.Separator) ?? []).Select(CodeCatalog.Key);

    private bool Holds(string code) => AllCodes().Contains(code);

    private string? Worded(string? value) => (value, Row.Field) switch
    {
        (null, _) => null,
        (_, ComparisonWords.Identifier) => WithIdentificationNames(value),
        (_, ComparisonWords.Country) => CountryCodes().Replace(value, code => Countries.DisplayName(code.Value)),
        _ => value,
    };

    [GeneratedRegex(@"\b[A-Z]{2}\b")]
    private static partial Regex CountryCodes();
}
