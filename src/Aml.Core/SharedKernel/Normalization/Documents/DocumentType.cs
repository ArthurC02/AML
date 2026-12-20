namespace Aml.Core.SharedKernel.Normalization.Documents;

/// <summary>Any type but the five below is kept as written (a foreign <c>NATIONAL ID</c> as free text) and is none of them.</summary>
internal readonly record struct DocumentType
{
    internal const string NationalId = "TW_NATIONAL_ID";
    internal const string Passport = "PASSPORT";
    internal const string ResidentCertificate = "TW_RESIDENT_CERTIFICATE";
    internal const string RegistrationNumber = "REGISTRATION_NUMBER";
    internal const string ImoNumber = "IMO_NUMBER";

    private DocumentType(string? code) => Code = code;

    internal string? Code { get; }

    // Allocates no more than the trim and the upper-casing do (each returns its input when it changes nothing).
    internal static DocumentType Of(string? written) => new(SourceValues.NullIfPlaceholder(written)?.ToUpperInvariant());

    internal bool IsNone => Code is null;

    internal bool IsImo => Code == ImoNumber;

    internal bool IsRegistration => Code == RegistrationNumber;

    internal bool IsEntity => IsImo || IsRegistration;

    internal bool IsNationalId => Code == NationalId;

    /// <summary>Agreeing on any other type's number (a household card) does not identify one person.</summary>
    internal bool IsPersonUnique => Code is NationalId or Passport or ResidentCertificate;
}
