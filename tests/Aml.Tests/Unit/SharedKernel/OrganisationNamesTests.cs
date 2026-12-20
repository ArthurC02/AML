using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Unit.SharedKernel;

/// <summary>
/// The organisation name comparison (identity-adjudication.md#organisation-name-comparison): the stem is the key without a
/// trailing branch part and one legal-form suffix, the longest that ends the name; trade words stay. Invented firm names.
/// </summary>
[Unit(typeof(OrganisationNames))]
public class OrganisationNamesTests
{
    [Theory]
    // Each Chinese legal form.
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理")]
    [InlineData("鼎盛資產管理有限公司", "鼎盛資產管理")]
    [InlineData("鼎盛無限公司", "鼎盛")]
    [InlineData("鼎盛兩合公司", "鼎盛")]
    [InlineData("鼎盛創投有限合夥", "鼎盛創投")]
    [InlineData("鼎盛公司", "鼎盛")]
    // Latin legal forms are trailing words of the name as written (split on white space and . , &amp; - / ( ) and their
    // full-width forms), compared upper case; the whole trailing run goes, then the rest is keyed.
    [InlineData("Acme Holdings Company Limited", "ACMEHOLDINGS")]
    [InlineData("Acme Holdings Co., Ltd.", "ACMEHOLDINGS")]
    [InlineData("Acme Holdings (Co.) Ltd", "ACMEHOLDINGS")]
    [InlineData("Acme Corporation", "ACME")]
    [InlineData("Acme Incorporated", "ACME")]
    [InlineData("Acme Holdings Limited", "ACMEHOLDINGS")]
    [InlineData("Acme Corp.", "ACME")]
    [InlineData("acme inc", "ACME")]
    [InlineData("Acme Ltd", "ACME")]
    [InlineData("Acme LLC", "ACME")]
    [InlineData("Acme LLP", "ACME")]
    [InlineData("Acme LP", "ACME")]
    [InlineData("Acme PLC", "ACME")]
    [InlineData("Acme GmbH", "ACME")]
    [InlineData("Acme AG", "ACME")]
    [InlineData("Acme SA", "ACME")]
    [InlineData("Acme ASA", "ACME")]
    [InlineData("Acme AB", "ACME")]
    [InlineData("Acme AS", "ACME")]
    [InlineData("Acme Oy", "ACME")]
    [InlineData("Acme NV", "ACME")]
    [InlineData("Acme BV", "ACME")]
    [InlineData("Acme SARL", "ACME")]
    [InlineData("Acme SAS", "ACME")]
    [InlineData("Acme SpA", "ACME")]
    [InlineData("Acme Srl", "ACME")]
    [InlineData("Acme Pte. Ltd.", "ACME")]
    [InlineData("Acme Pty Ltd", "ACME")]
    [InlineData("Acme Sdn. Bhd.", "ACME")]
    [InlineData("Acme KK", "ACME")]
    [InlineData("Acme＆Sons，Ｌｔｄ．", "ACMESONS")]
    [InlineData("Acme-Co", "ACME")]
    // A dotted letter abbreviation splits into single letters, which are no legal-form word: kept as written.
    [InlineData("Acme S.A.", "ACMESA")]
    // Only whole trailing words: a name ending in the letters of a form keeps them, and the last word is never dropped.
    [InlineData("ELISA", "ELISA")]
    [InlineData("TERESA", "TERESA")]
    [InlineData("Mesa", "MESA")]
    [InlineData("Inc", "INC")]
    [InlineData("Co Ltd", "CO")]
    [InlineData("XYZ Ltd", "XYZ")]
    [InlineData("HP Inc", "HP")]
    // A name may hold both: the Latin words go first, then the Chinese suffix on the key.
    [InlineData("鼎盛 Ltd", "鼎盛")]
    [InlineData("鼎盛資產管理股份有限公司 Co., Ltd.", "鼎盛資產管理")]
    // A suffix that would leave nothing stays, and the longest that ends the name decides (no shorter one is tried).
    [InlineData("股份有限公司", "股份有限公司")]
    [InlineData("公司", "公司")]
    // A branch tail after a head-office word is cut whole (up to 12 characters), then one legal form.
    [InlineData("鼎盛銀行高雄分行", "鼎盛銀行")]
    [InlineData("鼎盛資產管理股份有限公司高雄分公司", "鼎盛資產管理")]
    [InlineData("鼎盛人壽保險股份有限公司高雄分公司", "鼎盛人壽保險")]
    [InlineData("鼎盛銀行一二三四五六七八九十分行", "鼎盛銀行")]
    // A tail of 13 after the head-office word: only the marker is cut.
    [InlineData("鼎盛銀行一二三四五六七八九十甲分行", "鼎盛銀行一二三四五六七八九十甲")]
    // No head-office word before the marker: only the marker is cut.
    [InlineData("鼎盛資產管理分公司", "鼎盛資產管理")]
    [InlineData("鼎盛辦事處", "鼎盛")]
    [InlineData("分行", "分行")]
    // Trade words are not legal forms.
    [InlineData("鼎盛世華銀行", "鼎盛世華銀行")]
    [InlineData("鼎盛集團", "鼎盛集團")]
    [InlineData("鼎盛控股股份有限公司", "鼎盛控股")]
    [InlineData("鼎盛證券", "鼎盛證券")]
    public void The_stem_is_the_key_without_a_branch_part_and_one_legal_form(string name, string stem) =>
        Assert.Equal(stem, OrganisationNames.Stem(name));

    [Theory]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理股份有限公司", "Full", null)]
    // Spacing and width are the key's, as for a person's name.
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理 股份有限公司", "Full", null)]
    [InlineData("鼎盛資產管理股份有限公司", "鼎盛資產管理公司", "Stem", 6)]
    // A stem of one character agrees on nothing; two and three are a short stem, four a stem.
    [InlineData("鼎股份有限公司", "鼎公司", "Different", null)]
    [InlineData("鼎盛股份有限公司", "鼎盛公司", "ShortStem", 2)]
    [InlineData("鼎盛華股份有限公司", "鼎盛華公司", "ShortStem", 3)]
    [InlineData("鼎盛華興股份有限公司", "鼎盛華興公司", "Stem", 4)]
    [InlineData("鼎盛資產管理股份有限公司", "宏遠投資股份有限公司", "Different", null)]
    // Trade words stay: a bank and its bare name are different stems.
    [InlineData("鼎盛世華銀行", "鼎盛世華", "Different", null)]
    // Latin legal-form words: FULL is the keys of the names as written, so the form's words make it a stem agreement.
    [InlineData("Equinor ASA", "Equinor", "Stem", 7)]
    [InlineData("Acme Company", "Acme Ltd", "Stem", 4)]
    [InlineData("Acme Co., Ltd.", "ACME", "Stem", 4)]
    [InlineData("HP Inc", "HP", "ShortStem", 2)]
    [InlineData("鼎盛 Ltd", "鼎盛", "ShortStem", 2)]
    [InlineData("Acme Ltd", "ACME LTD", "Full", null)]
    [InlineData("Visa", "Vi", "Different", null)]
    // Several names on either side: any pair; the longest agreeing stem is given.
    [InlineData("鼎盛資產管理股份有限公司|Dingsheng Asset Management Co., Ltd.", "Dingsheng Asset Management Ltd", "Stem", 24)]
    [InlineData("鼎盛公司|鼎盛華興公司", "宏遠投資公司|鼎盛有限公司|鼎盛華興有限公司", "Stem", 4)]
    [InlineData("宏遠投資公司|鼎盛資產管理股份有限公司", "鼎盛資產管理股份有限公司|鼎盛公司", "Full", null)]
    // No name of one side shares a script with a name of the other (a translated name): not compared, either way round; a
    // pair in one script is enough to compare.
    [InlineData("鼎盛資產管理股份有限公司", "Dingsheng Asset Management Co., Ltd.", "CrossScript", null)]
    [InlineData("Dingsheng Asset Management Co., Ltd.", "鼎盛資產管理股份有限公司|宏遠投資股份有限公司", "CrossScript", null)]
    [InlineData("鼎盛資產管理股份有限公司|Hongyuan Investment Co.", "Dingsheng Asset Management Co., Ltd.", "Different", null)]
    // A side whose every name is masked or blank has nothing to compare: missing, never an agreement or a difference.
    [InlineData("鼎盛○○管理股份有限公司| ", "鼎盛資產管理股份有限公司", "SubjectUnnamed", null)]
    [InlineData("鼎盛資產管理股份有限公司", "○○○○", "ProfileUnnamed", null)]
    public void Two_name_sets_agree_in_full_by_stem_or_not(string subject, string firm, string level, int? stemLength)
    {
        var compared = OrganisationNames.Compare(subject.Split('|'), firm.Split('|'));
        Assert.Equal((Enum.Parse<OrganisationNameLevel>(level), stemLength), (compared.Level, compared.StemLength));
    }

    // The forms an agreement rests on: the first agreeing pair in source order, for a stem the pair of the longest stem.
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
