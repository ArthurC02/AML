namespace Aml.Core.SharedKernel.Normalization.Documents;

internal readonly record struct DocumentType
{
    internal const string NationalId = "TW_NATIONAL_ID";
    internal const string Passport = "PASSPORT";
    internal const string ResidentCertificate = "TW_RESIDENT_CERTIFICATE";
    internal const string RegistrationNumber = "REGISTRATION_NUMBER";
    internal const string ImoNumber = "IMO_NUMBER";

    private DocumentType(string? code) => Code = code;

    internal string? Code { get; }

    internal static DocumentType Of(string? written) => new(SourceValues.NullIfPlaceholder(written)?.ToUpperInvariant());

    internal bool IsNone => Code is null;

    internal bool IsImo => Code == ImoNumber;

    internal bool IsRegistration => Code == RegistrationNumber;

    internal bool IsEntity => IsImo || IsRegistration;

    internal bool IsNationalId => Code == NationalId;

    internal bool IsPersonUnique => Code is NationalId or Passport or ResidentCertificate;
}
