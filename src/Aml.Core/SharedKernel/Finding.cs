namespace Aml.Core.SharedKernel;

public sealed record Finding
{
    private const char Separator = ':';

    public static readonly Finding ModelRead = Of(Findings.ModelRead);
    public static readonly Finding ProfileMultipleDob = Of(Findings.ProfileMultipleDob);
    public static readonly Finding NotesTruncated = Parse(Findings.NotesTruncated);
    public static readonly Finding NotesUnparseable = Parse(Findings.NotesUnparseable);
    public static readonly Finding DeathDatesDiffer = Of(Findings.Ambiguous, Findings.DateOfDeathField);

    private Finding(string code, string? place) => (Code, Place) = (code, place);

    public string Code { get; }

    public string? Place { get; }

    public static Finding Of(string code, string? place = null) =>
        code.Contains(Separator, StringComparison.Ordinal) ? throw new ArgumentException($"A finding's code holds no '{Separator}'.", nameof(code)) : new(code, place);

    public static Finding Parse(string written) =>
        written.IndexOf(Separator, StringComparison.Ordinal) is var at and >= 0 ? new(written[..at], written[(at + 1)..]) : new(written, null);

    public bool IsAmbiguous(string field) => Is(Findings.Ambiguous, field);

    public bool IsUnparseable(string field) => Is(Findings.Unparseable, field);

    public bool IsPlaceholder(string field) => Is(Findings.PlaceholderText, field);

    private bool Is(string code, string fieldOrItsNumberedOnes) => Code == code && Place?.StartsWith(fieldOrItsNumberedOnes, StringComparison.Ordinal) == true;

    public override string ToString() => Place is null ? Code : $"{Code}{Separator}{Place}";
}

public static class Findings
{
    public const string HistoricalAdminDivision = "HISTORICAL_ADMIN_DIVISION";
    public const string PostalCodeOnly = "POSTAL_CODE_ONLY";
    public const string DuplicatedAddressLine = "DUPLICATED_ADDRESS_LINE";
    public const string ProfileMultipleDob = "PROFILE_MULTIPLE_DOB";
    public const string VariantCharacters = "VARIANT_CHARACTERS";
    public const string RomanizationVariant = "ROMANIZATION_VARIANT";
    public const string Unparseable = "UNPARSEABLE";
    public const string FieldConflict = "FIELD_CONFLICT";
    public const string Ambiguous = "AMBIGUOUS";
    public const string PlaceholderText = "PLACEHOLDER_TEXT";
    public const string DateAfterAnalysisDate = "DATE_AFTER_ANALYSIS_DATE";
    public const string DateOfDeathField = "Date of Death";
    public const string FieldTruncated = "FIELD_TRUNCATED";
    public const string NotesTruncated = FieldTruncated + ":ProfileNotes";
    public const string NotesUnparseable = Unparseable + ":ProfileNotes";
    public const string ModelRead = "MODEL_READ";
}
