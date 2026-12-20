using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>A screened party's type read as a natural person, an entity or a legal person, and its registration label.</summary>
[Unit(typeof(ScreenedSubject))]
public class ScreenedSubjectTests
{
    private static ScreenedSubject Subject(string name) =>
        new(SubjectRole.Customer, null, [name], Gender.Male, new PartialDate(1980, 5, 20), ["TW"],
            null, null, null, null, [], []);

    // Two closed vocabularies (TypeWords.cs): a natural person's type, and a legal person's, read affirmatively. Anything that
    // is no natural person takes the entity decision (entity); only an affirmative legal person concludes on a registration
    // number there (legal). Neither (entity, not legal): no person rule and no registration-number MATCH.
    [Theory]
    [InlineData(null, false, false)]
    [InlineData("個人", false, false)]
    [InlineData("自然人", false, false)]
    [InlineData("Individual", false, false)]
    [InlineData(" natural person ", false, false)]
    [InlineData("PERSON", false, false)]
    [InlineData("個人戶", false, false)]
    [InlineData("自然人客戶", false, false)]
    [InlineData("非自然人", true, true)]
    [InlineData("非個人", true, true)]
    [InlineData("非 自然人", true, false)]
    [InlineData("非　個人", true, false)]
    [InlineData("法人（非屬自然人）", true, false)]
    [InlineData("自然人以外之法人", true, false)]
    [InlineData("Non-individual", true, true)]
    [InlineData("Juridical Person", true, false)]
    [InlineData("Juristic Person", true, false)]
    [InlineData("財團法人", true, true)]
    [InlineData("Legal Person", true, true)]
    [InlineData("境內个人", false, false)]
    [InlineData("本國個人", false, false)]
    [InlineData("NATURAL PERSON (INDIVIDUAL)", false, false)]
    [InlineData("外國自然人", false, false)]
    [InlineData("Person", false, false)]
    [InlineData("Natural Person", false, false)]
    [InlineData("Individual Customer", false, false)]
    [InlineData("Foreign Individual", false, false)]
    [InlineData("法人", true, true)]
    [InlineData("Company", true, true)]
    [InlineData("公司", true, true)]
    [InlineData("外國法人", true, true)]
    [InlineData("社團法人", true, true)]
    [InlineData("ｃｏｒｐｏｒａｔｅ", true, true)]
    [InlineData("Corporation", true, true)]
    [InlineData("Legal Entity", true, true)]
    [InlineData("Entity", true, true)]
    [InlineData("Organisation", true, true)]
    [InlineData("organization", true, true)]
    [InlineData("Non Natural Person", true, true)]
    [InlineData("Private Company", true, true)]
    // A closed vocabulary: anything outside it is no natural person, however it is worded, and no legal person either.
    [InlineData("Natural Person (sole proprietor)", true, false)]
    [InlineData("Single Person Corporation", true, false)]
    [InlineData("Incorporated Person", true, false)]
    [InlineData("One Person Company", true, false)]
    [InlineData("個人工作室", true, false)]
    [InlineData("個人獨資", true, false)]
    [InlineData("個體戶", true, false)]
    [InlineData("Person X", true, false)]
    [InlineData("法人個人", true, false)]
    // A symbol is no separator: it must be part of an allowed word.
    [InlineData("¬Individual", true, false)]
    [InlineData("≠ 個人", true, false)]
    [InlineData("~Individual", true, false)]
    [InlineData("!個人", true, false)]
    [InlineData("¬Company", true, false)]
    // 非居民 is one allowed word, non only before resident; sole and KYC are allowed, an unknown word is not.
    [InlineData("非居民個人", false, false)]
    [InlineData("Non-resident Individual", false, false)]
    [InlineData("Individual (non-resident)", false, false)]
    [InlineData("外籍自然人", false, false)]
    [InlineData("高資產自然人", false, false)]
    [InlineData("本行個人戶", false, false)]
    [InlineData("Sole Individual", false, false)]
    [InlineData("Natural Person (KYC)", false, false)]
    [InlineData("Non Person", true, false)]
    [InlineData("Sole Proprietorship", true, false)]
    [InlineData("Sole Trader", true, false)]
    [InlineData("Non-resident Company", true, true)]
    [InlineData("非居民法人", true, true)]
    // non last, with no resident after it, is an unknown word; resident excuses non only, not a word before it.
    [InlineData("Individual Non", true, false)]
    [InlineData("Company Non", true, false)]
    [InlineData("Trust Resident Individual", true, false)]
    [InlineData("Trust Resident Company", true, false)]
    // A legal-person word covers itself only: an unknown word after it still makes the type none.
    [InlineData("Company Trust", true, false)]
    // Allowed words alone, with no legal-person word, make no legal person (nor a natural one).
    [InlineData("Foreign Customer", true, false)]
    [InlineData("外國客戶", true, false)]
    public void Party_type_decides_between_person_and_entity(string? partyType, bool entity, bool legalPerson)
    {
        var s = Subject("張文華") with { PartyType = partyType };
        Assert.Equal((entity, legalPerson), (s.IsEntity, s.IsLegalPerson));
    }

    // The one reading of "this party is an entity", for the customer and a related party alike: a type that is not a natural person's.
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("個人", false)]
    [InlineData("法人", true)]
    [InlineData("Natural Person (sole proprietor)", true)]
    public void A_party_type_makes_an_entity_when_it_is_not_a_natural_persons(string? type, bool entity) =>
        Assert.Equal(entity, ScreenedSubject.IsEntityType(type));

    // A related party's document is a registration number only for an affirmative legal person with a registration label
    // (extraction-and-normalization.md#documents).
    [Theory]
    [InlineData("法人", "統一編號", true)]
    [InlineData("Company", "Registration Number", true)]
    [InlineData("法人", "護照", false)]
    [InlineData("個人", "統一編號", false)]
    [InlineData("Natural Person (sole proprietor)", "統一編號", false)]
    [InlineData(null, "統一編號", false)]
    [InlineData("法人", null, false)]
    public void A_registration_label_names_a_registration_number_only_for_a_legal_person(string? partyType, string? label, bool expected) =>
        Assert.Equal(expected, ScreenedSubject.IsRegistrationNumber(partyType, label));
}
