using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Infra.Cases.Txt;
using static Aml.Tests.Unit.Cases.RelatedPartyFiles;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(RelatedPartyReader))]
public class RelatedPartyRegistrationTests
{
    [Theory]
    [InlineData("統一編號", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 統一編號")]
    [InlineData("營利事業統一編號", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 營利事業統一編號")]
    [InlineData("公司統一編號", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 公司統一編號")]
    [InlineData("公司登記", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 公司登記")]
    [InlineData("商業登記", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 商業登記")]
    [InlineData("Registration Number", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW Registration Number")]
    [InlineData("Company Registration", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW Company Registration")]
    [InlineData("Company Registration Number", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW Company Registration Number")]
    [InlineData("Company Identification Number", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW Company Identification Number")]
    [InlineData("ｒｅｇｉｓｔｒａｔｉｏｎ　ｎｕｍｂｅｒ", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW ｒｅｇｉｓｔｒａｔｉｏｎ　ｎｕｍｂｅｒ")]
    [InlineData("統一 編號", "Company", "[TW] Taiwan", "REGISTRATION_NUMBER TW 統一 編號")]
    [InlineData("統一編號", "法人", "-", "REGISTRATION_NUMBER  統一編號")]
    [InlineData("統一編號", "法人", "Atlantis", "REGISTRATION_NUMBER  統一編號")]
    [InlineData("統一編號", "法人", "[TW] Japanese registry", "REGISTRATION_NUMBER  統一編號")]
    [InlineData("營業登記證", "法人", "[TW] Taiwan", "營業登記證 TW ")]
    [InlineData("Tax ID", "法人", "[TW] Taiwan", "Tax ID TW ")]
    [InlineData("統一編號", "個人", "[TW] Taiwan", "統一編號 TW ")]
    [InlineData("統一編號", "-", "[TW] Taiwan", "統一編號 TW ")]
    public void A_legal_persons_registration_wording_is_a_registration_number_of_the_stated_country(string docType, string type, string issuing, string expected)
    {
        var input = Read(FirmA(docType: docType, issuing: issuing, type: type), RefA, "鼎盛資產管理股份有限公司", FirmPid);

        var d = input.Subject.Identification!;
        Assert.Equal(expected, $"{d.Type} {d.IssuingCountry} {d.TypeAsWritten}");
    }

    [Theory]
    [InlineData("ＣＯＭＰＡＮＹ　ＲＥＧＩＳＴＲＡＴＩＯＮ", "Taiwan", "REGISTRATION_NUMBER TW ＣＯＭＰＡＮＹ　ＲＥＧＩＳＴＲＡＴＩＯＮ")]
    [InlineData("統一編號", "[TW] Japanese registry", "REGISTRATION_NUMBER  統一編號")]
    [InlineData("Tax ID", "Taiwan", "TAX ID TW ")]
    public void A_profiles_registration_wording_is_a_registration_number(string listedType, string country, string expected)
    {
        var profile = ListSearchFiles.EntityProfile(FirmPid, "鼎盛資產管理股份有限公司", "53917462", listedType, country);

        var d = Assert.Single(Read(FirmA(), RefA, "鼎盛資產管理股份有限公司", FirmPid, profile).Profiles[new(FirmPid)].Identifications!);

        Assert.Equal(expected, $"{d.Type} {d.IssuingCountry} {d.TypeAsWritten}");
    }

    [Fact]
    public void A_legal_person_related_party_is_searched_by_its_registration_number()
    {
        var input = Read(FirmA(), RefA, "鼎盛資產管理股份有限公司", FirmPid);

        var found = Assert.Single(new ProfileIndex(input.Profiles.Values).Candidates([], IdentityDecisionPolicy.SearchIdentifications(input.Subject)));
        Assert.Equal(($"DJ:{FirmPid}", ProfileIndex.Document), (found.ProfileKey.ToString(), found.Route));
    }
}
