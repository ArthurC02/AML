using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.Documents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists.Parties;

// Only this customer's or related party's own data is compared with a Profile.
public sealed partial record ScreenedSubject(
    SubjectRole Role,
    string? Relationship,
    IReadOnlyList<string> Names,
    Gender? Gender,
    PartialDate? DateOfBirth,
    IReadOnlyList<string> Nationalities,
    Document? Document,
    string? ReferenceNumber,
    FieldValue? TaxId,
    string? Occupation,
    IReadOnlyList<Address> Addresses,
    IReadOnlyList<string> Findings,
    IReadOnlyList<Employment>? Employments = null,
    IReadOnlyList<Relative>? Relatives = null,
    string? PartyType = null)
{
    public bool IsEntity => IsEntityType(PartyType);

    /// <summary>The bank's customer export writes only 個人 or 法人 today, so no customer is yet known to be a ship (an open question).</summary>
    internal bool IsVessel => PartyType is { } t && TypeWords.VesselTypes.Contains(TextFolding.Nfkc(t).Trim());

    /// <summary>Also in <see cref="Names"/>, so compared like the other name forms.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>Shown, never compared.</summary>
    public string? Title { get; init; }

    /// <summary>Read, never compared.</summary>
    public string? BirthPlace { get; init; }

    /// <summary>Only ordered against the Profile's date of death (DEATH_BEFORE_ACCOUNT_OPENING).</summary>
    public PartialDate? AccountOpenedOn { get; init; }

    public static bool IsEntityType(string? partyType) => partyType is { } t && !IsNaturalPersonType(t);

    /// <summary>Anything unknown makes a legal person: reading a legal person as a natural one is the costly error.</summary>
    public static bool IsNaturalPersonType(string partyType) =>
        string.IsNullOrWhiteSpace(partyType) || TypeWords.HoldsNaturalPerson(partyType);

    /// <summary>A type that is neither this nor a natural person's still takes the entity decision, but concludes nothing on a registration number.</summary>
    public bool IsLegalPerson => PartyType is { } t && IsLegalPersonType(t);

    /// <summary>A natural-person word outside a legal-person phrase (個人獨資) makes it none.</summary>
    public static bool IsLegalPersonType(string partyType) => TypeWords.Holds(TypeWords.Tokens(partyType), LegalWord);

    private static TypeWords.Word? LegalWord(List<string> tokens, int i)
    {
        var t = tokens[i];
        if (!char.IsAsciiLetter(t[0])) return TypeWords.CjkWords(t, LegalCjkWords) is { } marks ? new(marks, 1) : null;
        if (LegalLatinPhrases.FirstOrDefault(p => tokens.Skip(i).Take(p.Length).SequenceEqual(p)) is { } phrase) return new(true, phrase.Length);
        return LegalAllowedLatinWords.Contains(t) || TypeWords.IsNonResident(tokens, i) ? new(false, 1) : null;
    }

    /// <summary>A sole proprietor's business number never identifies a natural person.</summary>
    public static bool IsRegistrationNumber(string? partyType, string? documentLabel) =>
        partyType is { } t && IsLegalPersonType(t) && DocumentNumbers.IsRegistrationLabel(documentLabel);

    private static readonly string[] LegalCjkWords =
        ["法人", "財團法人", "社團法人", "公司", "企業", "企业", "機構", "机构", "團體", "团体", "組織", "组织", "非自然人", "非個人", "非个人"];
    // Longer phrases first: the first that matches is taken.
    private static readonly string[][] LegalLatinPhrases =
    [
        ["non", "natural", "person"], ["legal", "person"], ["legal", "entity"], ["non", "individual"],
        ["company"], ["corporate"], ["corporation"], ["entity"], ["organisation"], ["organization"],
    ];
    private static readonly HashSet<string> LegalAllowedLatinWords =
        ["private", "public", "domestic", "foreign", "local", "resident", "customer", "client", "account", "kyc", "a", "an", "the"];
}
