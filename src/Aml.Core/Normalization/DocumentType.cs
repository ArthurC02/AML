namespace Aml.Core.Normalization;

/// <summary>
/// What a document's written type is: read with white space trimmed and upper-cased, none for a blank or a placeholder
/// (<see cref="SourceValues.NullIfPlaceholder"/>). The readers write the five known types below; any other type is kept as
/// written (a household card, a foreign <c>NATIONAL ID</c> as free text) and is none of them.
/// </summary>
internal readonly record struct DocumentType
{
    internal const string NationalId = "TW_NATIONAL_ID";
    internal const string Passport = "PASSPORT";
    internal const string ResidentCertificate = "TW_RESIDENT_CERTIFICATE";
    internal const string RegistrationNumber = "REGISTRATION_NUMBER";
    internal const string ImoNumber = "IMO_NUMBER";

    private DocumentType(string? code) => Code = code;

    /// <summary>The type as compared and put in a document key; null when none is given.</summary>
    internal string? Code { get; }

    // Allocates no more than the trim and the upper-casing do (each returns its input when it changes nothing).
    internal static DocumentType Of(string? written) => new(SourceValues.NullIfPlaceholder(written)?.ToUpperInvariant());

    internal bool IsNone => Code is null;

    internal bool IsImo => Code == ImoNumber;

    internal bool IsRegistration => Code == RegistrationNumber;

    /// <summary>A legal person's or a ship's identifier: a registration number or an IMO number.</summary>
    internal bool IsEntity => IsImo || IsRegistration;

    internal bool IsNationalId => Code == NationalId;

    /// <summary>
    /// A type the product knows to be issued to one natural person: the Taiwan national ID, a passport, the Taiwan resident
    /// certificate. The entity types and any other or free-text type (a household card) are not: agreeing on such a number
    /// does not identify one person.
    /// </summary>
    internal bool IsPersonUnique => Code is NationalId or Passport or ResidentCertificate;
}
