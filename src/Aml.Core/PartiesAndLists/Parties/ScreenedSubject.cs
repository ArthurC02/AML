using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.Identifications;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists.Parties;

public sealed partial record ScreenedSubject(
    SubjectRole Role,
    string? Relationship,
    IReadOnlyList<string> Names,
    Gender? Gender,
    PartialDate? DateOfBirth,
    IReadOnlyList<string> Nationalities,
    PartyIdentification? Identification,
    string? ReferenceNumber,
    FieldValue? TaxId,
    string? Occupation,
    IReadOnlyList<Address> Addresses,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<Employment>? Employments = null,
    IReadOnlyList<Relative>? Relatives = null,
    string? PartyType = null)
{
    private static readonly string[] LegalCjkWords =
        ["法人", "財團法人", "社團法人", "公司", "企業", "企业", "機構", "机构", "團體", "团体", "組織", "组织", "非自然人", "非個人", "非个人"];
    private static readonly string[][] LegalLatinPhrases =
    [
        ["non", "natural", "person"], ["legal", "person"], ["legal", "entity"], ["non", "individual"],
        ["company"], ["corporate"], ["corporation"], ["entity"], ["organisation"], ["organization"],
    ];
    private static readonly HashSet<string> LegalAllowedLatinWords =
        ["private", "public", "domestic", "foreign", "local", "resident", "customer", "client", "account", "kyc", "a", "an", "the"];

    public bool IsEntity => IsEntityType(PartyType);

    internal bool IsVessel => PartyType is { } t && TypeWords.VesselTypes.Contains(TextFolding.Nfkc(t).Trim());

    public IReadOnlyList<string> Aliases { get; init; } = [];

    public string? Title { get; init; }

    public string? BirthPlace { get; init; }

    public PartialDate? AccountOpenedOn { get; init; }

    public static bool IsEntityType(string? partyType) => partyType is { } t && !IsNaturalPersonType(t);

    public static bool IsNaturalPersonType(string partyType) =>
        string.IsNullOrWhiteSpace(partyType) || TypeWords.HoldsNaturalPerson(partyType);

    public bool IsLegalPerson => PartyType is { } t && IsLegalPersonType(t);

    public static bool IsLegalPersonType(string partyType) => TypeWords.Holds(TypeWords.Tokens(partyType), LegalWord);

    private static TypeWords.Word? LegalWord(List<string> tokens, int i)
    {
        var t = tokens[i];
        if (!char.IsAsciiLetter(t[0])) return TypeWords.CjkWords(t, LegalCjkWords) is { } marks ? new(marks, 1) : null;
        if (LegalLatinPhrases.FirstOrDefault(p => tokens.Skip(i).Take(p.Length).SequenceEqual(p)) is { } phrase) return new(true, phrase.Length);
        return LegalAllowedLatinWords.Contains(t) || TypeWords.IsNonResident(tokens, i) ? new(false, 1) : null;
    }

    public static bool IsRegistrationNumber(string? partyType, string? identificationLabel) =>
        partyType is { } t && IsLegalPersonType(t) && IdentificationNumbers.IsRegistrationLabel(identificationLabel);
}
