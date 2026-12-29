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

    private static (bool Entity, bool LegalPerson) Read(string? partyType)
    {
        var s = Subject("張文華") with { PartyType = partyType };
        return (s.IsEntity, s.IsLegalPerson);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("個人")]
    [InlineData("自然人")]
    [InlineData("Individual")]
    [InlineData(" natural person ")]
    [InlineData("NATURAL PERSON (INDIVIDUAL)")]
    [InlineData("自然人客戶")]
    [InlineData("本行個人戶")]
    [InlineData("境內个人")]
    [InlineData("本國個人")]
    [InlineData("外籍自然人")]
    [InlineData("高資產自然人")]
    [InlineData("非居民個人")]
    [InlineData("Non-resident Individual")]
    [InlineData("Individual Customer")]
    [InlineData("Foreign Individual")]
    [InlineData("Sole Individual")]
    [InlineData("Natural Person (KYC)")]
    public void A_party_type_missing_or_wholly_in_the_natural_person_vocabulary_is_a_person(string? partyType) => Assert.Equal((false, false), Read(partyType));

    [Theory]
    [InlineData("法人")]
    [InlineData("財團法人")]
    [InlineData("社團法人")]
    [InlineData("外國法人")]
    [InlineData("公司")]
    [InlineData("非自然人")]
    [InlineData("非個人")]
    [InlineData("Non Natural Person")]
    [InlineData("Non-individual")]
    [InlineData("Legal Person")]
    [InlineData("Legal Entity")]
    [InlineData("Entity")]
    [InlineData("Company")]
    [InlineData("Private Company")]
    [InlineData("Non-resident Company")]
    [InlineData("ｃｏｒｐｏｒａｔｅ")]
    [InlineData("Corporation")]
    [InlineData("Organisation")]
    [InlineData("organization")]
    public void A_party_type_wholly_in_the_legal_person_vocabulary_is_a_legal_person(string partyType) => Assert.Equal((true, true), Read(partyType));

    [Theory]
    [InlineData("非　個人")]
    [InlineData("法人（非屬自然人）")]
    [InlineData("自然人以外之法人")]
    [InlineData("法人個人")]
    [InlineData("個人獨資")]
    [InlineData("外國客戶")]
    [InlineData("Foreign Customer")]
    [InlineData("Juridical Person")]
    [InlineData("Natural Person (sole proprietor)")]
    [InlineData("Sole Proprietorship")]
    [InlineData("Single Person Corporation")]
    [InlineData("Company Trust")]
    [InlineData("Trust Resident Individual")]
    [InlineData("Non Person")]
    [InlineData("Individual Non")]
    [InlineData("¬Individual")]
    [InlineData("¬Company")]
    public void A_party_type_neither_vocabulary_reads_is_no_person_and_no_legal_person(string partyType) => Assert.Equal((true, false), Read(partyType));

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
