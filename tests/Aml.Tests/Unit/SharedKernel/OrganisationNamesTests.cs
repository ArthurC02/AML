using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Unit.SharedKernel;

[Unit(typeof(OrganisationNames))]
public class OrganisationNamesTests
{
    [Theory]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理")]
    [InlineData("鼎盛創投有限合夥", "鼎盛創投")]
    [InlineData("鼎盛資產管理(股)公司", "鼎盛資產管理")]
    [InlineData("鼎盛資產管理（股）公司高雄分公司", "鼎盛資產管理")]
    [InlineData("鼎盛控股公司", "鼎盛控股")]
    [InlineData("Acme Holdings Company Limited", "ACMEHOLDINGS")]
    [InlineData("Acme Holdings Co., Ltd.", "ACMEHOLDINGS")]
    [InlineData("Acme Holdings (Co.) Ltd", "ACMEHOLDINGS")]
    [InlineData("acme inc", "ACME")]
    [InlineData("Acme＆Sons，Ｌｔｄ．", "ACMESONS")]
    [InlineData("Acme-Co", "ACME")]
    [InlineData("Acme S.A.", "ACMESA")]
    [InlineData("ELISA", "ELISA")]
    [InlineData("Inc", "INC")]
    [InlineData("Co Ltd", "CO")]
    [InlineData("鼎盛資產管理股份有限公司 Co., Ltd.", "鼎盛資產管理")]
    [InlineData("股份有限公司", "股份有限公司")]
    [InlineData("鼎盛銀行高雄分行", "鼎盛銀行")]
    [InlineData("鼎盛人壽保險股份有限公司高雄分公司", "鼎盛人壽保險")]
    [InlineData("鼎盛銀行一二三四五六七八九十分行", "鼎盛銀行")]
    [InlineData("鼎盛銀行一二三四五六七八九十甲分行", "鼎盛銀行一二三四五六七八九十甲")]
    [InlineData("鼎盛資產管理分公司", "鼎盛資產管理")]
    [InlineData("分行", "分行")]
    [InlineData("鼎盛世華銀行", "鼎盛世華銀行")]
    [InlineData("鼎盛集團", "鼎盛集團")]
    public void The_stem_is_the_key_without_a_branch_part_and_one_legal_form(string name, string stem) =>
        Assert.Equal(stem, OrganisationNames.Stem(name));

    [Theory]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理股份有限公司", "Full", null)]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理 股份有限公司", "Full", null)]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理公司", "Stem", 6)]
    [InlineData("鼎股份有限公司", "鼎公司", "Different", null)]
    [InlineData("鼎盛股份有限公司", "鼎盛公司", "ShortStem", 2)]
    [InlineData("鼎盛華股份有限公司", "鼎盛華公司", "ShortStem", 3)]
    [InlineData("鼎盛華興股份有限公司", "鼎盛華興公司", "Stem", 4)]
    [InlineData("鼎盛資產管理股份有限公司", "宏遠投資股份有限公司", "Different", null)]
    [InlineData("鼎盛世華銀行", "鼎盛世華", "Different", null)]
    [InlineData("Equinor ASA", "Equinor", "Stem", 7)]
    [InlineData("Acme Company", "Acme Ltd", "Stem", 4)]
    [InlineData("鼎盛 Ltd", "鼎盛", "ShortStem", 2)]
    [InlineData("Acme Ltd", "ACME LTD", "Full", null)]
    [InlineData("Visa", "Vi", "Different", null)]
    [InlineData("鼎盛資產管理股份有限公司|Dingsheng Asset Management Co., Ltd.", "Dingsheng Asset Management Ltd", "Stem", 24)]
    [InlineData("鼎盛公司|鼎盛華興公司", "宏遠投資公司|鼎盛有限公司|鼎盛華興有限公司", "Stem", 4)]
    [InlineData("宏遠投資公司|鼎盛資產管理股份有限公司", "鼎盛資產管理股份有限公司|鼎盛公司", "Full", null)]
    [InlineData("鼎盛資產管理股份有限公司", "Dingsheng Asset Management Co., Ltd.", "CrossScript", null)]
    [InlineData("Dingsheng Asset Management Co., Ltd.", "鼎盛資產管理股份有限公司|宏遠投資股份有限公司", "CrossScript", null)]
    [InlineData("鼎盛資產管理股份有限公司|Hongyuan Investment Co.", "Dingsheng Asset Management Co., Ltd.", "Different", null)]
    [InlineData("鼎盛○○管理股份有限公司| ", "鼎盛資產管理股份有限公司", "SubjectUnnamed", null)]
    [InlineData("鼎盛資產管理股份有限公司", "○○○○", "ProfileUnnamed", null)]
    public void Two_name_sets_agree_in_full_by_stem_or_not(string subject, string firm, string level, int? stemLength)
    {
        var compared = OrganisationNames.Compare(subject.Split('|'), firm.Split('|'));
        Assert.Equal((Enum.Parse<OrganisationNameLevel>(level), stemLength), (compared.Level, compared.StemLength));
    }

    [Theory]
    [InlineData("宏遠投資公司|鼎盛資產管理股份有限公司", "鼎盛資產管理股份有限公司|鼎盛公司", "鼎盛資產管理股份有限公司", "鼎盛資產管理股份有限公司")]
    [InlineData("鼎盛公司|鼎盛華興公司", "宏遠投資公司|鼎盛有限公司|鼎盛華興有限公司", "鼎盛華興公司", "鼎盛華興有限公司")]
    [InlineData("鼎盛資產管理股份有限公司", "宏遠投資股份有限公司", null, null)]
    public void An_agreement_names_the_forms_it_rests_on(string subject, string firm, string? subjectForm, string? firmForm)
    {
        var compared = OrganisationNames.Compare(subject.Split('|'), firm.Split('|'));
        Assert.Equal((subjectForm, firmForm), (compared.SubjectForm, compared.ProfileForm));
    }
}
