using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(ScreenedSubject))]
public class ScreenedSubjectTests
{
    private static ScreenedSubject Subject(string name) =>
        new(SubjectRole.Customer, null, [name], Gender.Male, new PartialDate(1980, 5, 20), ["TW"],
            null, null, null, null, [], []);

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
    [InlineData("Natural Person (sole proprietor)", true, false)]
    [InlineData("Single Person Corporation", true, false)]
    [InlineData("個人獨資", true, false)]
    [InlineData("法人個人", true, false)]
    [InlineData("¬Individual", true, false)]
    [InlineData("¬Company", true, false)]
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
    [InlineData("Individual Non", true, false)]
    [InlineData("Company Non", true, false)]
    [InlineData("Trust Resident Individual", true, false)]
    [InlineData("Trust Resident Company", true, false)]
    [InlineData("Company Trust", true, false)]
    [InlineData("Foreign Customer", true, false)]
    [InlineData("外國客戶", true, false)]
    public void Party_type_decides_between_person_and_entity(string? partyType, bool entity, bool legalPerson)
    {
        var s = Subject("張文華") with { PartyType = partyType };
        Assert.Equal((entity, legalPerson), (s.IsEntity, s.IsLegalPerson));
    }

    [Theory]
    [InlineData("   ", false)]
    [InlineData("個人", false)]
    [InlineData("法人", true)]
    public void A_party_type_makes_an_entity_when_it_is_not_a_natural_persons(string? type, bool entity) =>
        Assert.Equal(entity, ScreenedSubject.IsEntityType(type));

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

    [Theory]
    [InlineData("個人", "", "PASSPORT:P00123456:TW")]
    [InlineData("公司", "", "PASSPORT:P00123456:TW;REGISTRATION_NUMBER:24536817:TW")]
    [InlineData("公司", "HK", "PASSPORT:P00123456:TW;REGISTRATION_NUMBER:24536817:HK")]
    [InlineData("公司", "Atlantis", "PASSPORT:P00123456:TW;REGISTRATION_NUMBER:24536817:TW")]
    public void The_subject_is_identified_by_its_document_and_a_legal_persons_tax_registration(string partyType, string nationality, string documents)
    {
        var s = Subject("福爾摩沙貿易") with { Nationalities = nationality is "" ? [] : [nationality], Identification = PairInputs.Passport, TaxId = "24536817", PartyType = partyType };
        Assert.Equal(documents, string.Join(";", s.AllIdentifications().Select(d => $"{d.Type}:{d.Number}:{d.Country}")));
    }
}
