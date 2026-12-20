using Aml.Core.PartiesAndLists;
using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>
/// What a written document type is, and a document's comparable number, key and kind (identity-rules.md#documents,
/// identity-adjudication.md#direct-document-match): one row a kind of input.
/// </summary>
[Unit(typeof(Document))]
public class DocumentTests
{
    [Theory]
    [InlineData(null, null, false, false, false, false)]
    [InlineData("", null, false, false, false, false)]
    [InlineData("   ", null, false, false, false, false)]
    [InlineData("N/A", null, false, false, false, false)]
    [InlineData("unknown", null, false, false, false, false)]
    [InlineData(" tw_National_ID ", "TW_NATIONAL_ID", false, false, true, true)]
    [InlineData("Passport", "PASSPORT", false, false, false, true)]
    [InlineData(" tw_resident_certificate", "TW_RESIDENT_CERTIFICATE", false, false, false, true)]
    [InlineData("registration_Number ", "REGISTRATION_NUMBER", false, true, false, false)]
    [InlineData(" imo_number", "IMO_NUMBER", true, false, false, false)]
    [InlineData("TW NATIONAL ID", "TW NATIONAL ID", false, false, false, false)]   // spaces inside are kept: another type
    [InlineData("Household Card", "HOUSEHOLD CARD", false, false, false, false)]
    public void Type_is_read_from_the_written_type(string? written, string? code, bool imo, bool registration, bool nationalId, bool personUnique)
    {
        var type = DocumentType.Of(written);
        Assert.Equal(code, type.Code);
        Assert.Equal(code is null, type.IsNone);
        Assert.Equal(imo, type.IsImo);
        Assert.Equal(registration, type.IsRegistration);
        Assert.Equal(imo || registration, type.IsEntity);
        Assert.Equal(nationalId, type.IsNationalId);
        Assert.Equal(personUnique, type.IsPersonUnique);
    }

    private static readonly Document Ambiguous = new("TW_NATIONAL_ID", "A123456789") { IssuingCountryAmbiguous = true };

    public static TheoryData<string, Document, string?, string?, string?> Numbers() => new()
    {
        // row, document, comparable number for a person, for any party, document key
        { "passport of a country", new("Passport", "P00654321", "TW"), "P00654321", "P00654321", "PASSPORT|TW|P00654321" },
        { "passport without a country", new("PASSPORT", "P00654321"), null, null, null },
        { "TW_ type implies Taiwan", new(" tw_national_id ", "A123456789"), "A123456789", "A123456789", "TW_NATIONAL_ID|TW|A123456789" },
        { "TW_ type, country ambiguous", Ambiguous, null, null, null },
        { "national ID failing its check digit", new("TW_NATIONAL_ID", "A123456780"), null, null, null },
        { "registration number: an entity's type", new("REGISTRATION_NUMBER", "04595257", "TW"), null, "04595257", "REGISTRATION_NUMBER|TW|04595257" },
        { "registration number without a digit", new("REGISTRATION_NUMBER", "PENDING", "TW"), null, null, null },
        { "IMO number keeps no country", new("IMO_NUMBER", "IMO 9123456", "PA"), null, "9123456", "IMO_NUMBER||9123456" },
        { "IMO number without a country", new("IMO_NUMBER", "9123456"), null, "9123456", "IMO_NUMBER||9123456" },
        { "free-text type of a country", new("Household Card", "H1234567", "TW"), "H1234567", "H1234567", "HOUSEHOLD CARD|TW|H1234567" },
        { "no type", new(null, "P00654321", "TW"), null, null, null },
        { "placeholder type", new("N/A", "P00654321", "TW"), null, null, null },
        { "placeholder number", new("PASSPORT", "P0000000", "TW"), null, null, null },
    };

    [Theory]
    [MemberData(nameof(Numbers))]
    public void Comparable_number_and_key(string row, Document document, string? forPerson, string? forAny, string? key)
    {
        Assert.Equal(forPerson, document.ComparableNumber(person: true));
        Assert.Equal(forAny, document.ComparableNumber(person: false));
        _ = row;
        Assert.Equal(key, document.DocumentKey());
    }

    public static TheoryData<string, Document, Document, bool, bool> Kinds() => new()
    {
        // row, a, b, same kind for a person, for any party
        { "same type and country", new("PASSPORT", "P00654321", "TW"), new(" passport ", "P00999999", "TW"), true, true },
        { "other country", new("PASSPORT", "P00654321", "TW"), new("PASSPORT", "P00654321", "JP"), false, false },
        { "no country on either", new("PASSPORT", "P00654321"), new("PASSPORT", "P00654321"), false, false },
        { "no country on one", new("PASSPORT", "P00654321", "TW"), new("PASSPORT", "P00654321"), false, false },
        { "TW_ type implies Taiwan", new("TW_NATIONAL_ID", "A123456789"), new("TW_NATIONAL_ID", "A123456789", "TW"), true, true },
        { "TW_ type, country ambiguous", Ambiguous, new("TW_NATIONAL_ID", "A123456789", "TW"), false, false },
        { "other type", new("PASSPORT", "P00654321", "TW"), new("TW_NATIONAL_ID", "A123456789", "TW"), false, false },
        { "IMO numbers whatever their flags", new("IMO_NUMBER", "9123456", "PA"), new("IMO_NUMBER", "9123456"), false, true },
        { "registration numbers of one registry", new("REGISTRATION_NUMBER", "04595257", "TW"), new("REGISTRATION_NUMBER", "04595257", "TW"), false, true },
        { "registration numbers of two registries", new("REGISTRATION_NUMBER", "04595257", "TW"), new("REGISTRATION_NUMBER", "04595257", "HK"), false, false },
        { "no type on either", new(null, "P00654321", "TW"), new(null, "P00654321", "TW"), false, false },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Same_kind(string row, Document a, Document b, bool forPerson, bool forAny)
    {
        Assert.Equal(forPerson, a.SameKind(b, person: true));
        Assert.Equal(forAny, a.SameKind(b, person: false));
        _ = row;
        Assert.Equal(forAny, b.SameKind(a, person: false));
    }

    public static TheoryData<string, Document, bool> Comparables() => new()
    {
        // row, the other document beside a Taiwan passport, comparable
        { "same kind, a number on both", new("PASSPORT", "P00999999", "TW"), true },
        { "same kind, a placeholder number", new("PASSPORT", "P0000000", "TW"), false },
        { "other kind", new("PASSPORT", "P00999999", "JP"), false },
    };

    [Theory]
    [MemberData(nameof(Comparables))]
    public void Comparable_needs_the_same_kind_and_a_number_on_both(string row, Document other, bool expected)
    {
        _ = row;
        var passport = new Document("PASSPORT", "P00654321", "TW");
        Assert.Equal(expected, passport.IsComparableWith(other, person: true));
        Assert.Equal(expected, other.IsComparableWith(passport, person: false));
    }
}
