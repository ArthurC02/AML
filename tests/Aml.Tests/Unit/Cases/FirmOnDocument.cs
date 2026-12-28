using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Tests.Unit.Cases;

internal static class FirmOnDocument
{
    private const string Text = "〔本報記者／臺北報導〕鼎盛資產管理公司涉嫌違法吸金，負責人王大明遭臺北地檢署提起公訴。宏遠投資股份有限公司亦遭搜索，鼎盛保本基金停售。";
    public static readonly DateOnly AsOf = new(2026, 11, 27);

    public static readonly PageParty[] Parties =
    [
        new("王大明", PagePartyKind.Person),
        new("鼎盛資產管理公司", PagePartyKind.Firm),
        new("鼎盛保本基金", PagePartyKind.Product),
        new("宏遠投資股份有限公司", PagePartyKind.Firm),
        new("鼎盛資產管理股份有限公司高雄分公司", PagePartyKind.Firm),
    ];

    public static ScreenedSubject Company(string name = "鼎盛資產管理股份有限公司") =>
        new(SubjectRole.Customer, null, [name], null, null, ["TW"], null, null, null, null, [], [], PartyType: "法人");

    public static PageAssessment Assessed(PageTier tier, params PageParty[] parties) =>
        new(PageAssessmentStatus.Assessed, tier == PageTier.NotNegative ? PageCategory.None : PageCategory.Crime, false, tier, parties, "test:0123456789ab");

    public static DocumentRecord Document(PageAssessment? assessment) => NamedOnDocument.Document(Text) with { Title = "吸金案起訴", PageAssessment = assessment };

    public static ProfileKey Key(int n) => ProfileKey.Of($"WEB:{NamedOnDocument.Id}-F{n}");
}
