using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Ages;
using Aml.Core.SharedKernel.Normalization.Documents;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static partial class IdentifierItem
{
    internal static NewsIdentifierKind? Kind(string item)
    {
        var h = item.Trim(); // cut from the folded text: its digits are ASCII
        if (h.Length == 0) return null;
        if (GenderItem().IsMatch(h)) return NewsIdentifierKind.Gender;
        if (AgeItem().IsMatch(h)) return NewsIdentifierKind.Age;
        if (BirthItem().IsMatch(h)) return NewsIdentifierKind.BirthDate;
        if (IdItem().IsMatch(h)) return NewsIdentifierKind.IdNumber;
        if (NationalityItem().IsMatch(h)) return NewsIdentifierKind.Nationality;
        if (ResidenceItem().IsMatch(h)) return NewsIdentifierKind.Residence;
        if (EmployerItem().IsMatch(h)) return NewsIdentifierKind.Employer;
        return h.Length <= 12 && (Occupations.Any(o => h.EndsWith(o, StringComparison.Ordinal)) || TradeItem().IsMatch(h)) ? NewsIdentifierKind.Occupation : null;
    }

    // Not party words (被告, 證人): those are roles, read by the digest.
    internal static readonly string[] Occupations =
    [
        "副董事長", "董事長", "總經理", "副總經理", "負責人", "執行長", "監察人", "業務員", "董事", "會計", "立法委員", "立委", "議員", "議長",
        "市長", "縣長", "鄉長", "鎮長", "村長", "里長", "部長", "局長", "處長", "署長", "院長", "主任", "經理", "主管", "理專", "襄理",
        "協理", "副總", "總監", "廠長", "店長", "組長", "課長", "科長", "秘書", "助理", "專員", "行員", "營業員", "職員", "員工", "店員",
        "司機", "工程師", "醫師", "護理師", "藥師", "教師", "老師", "教授", "校長", "律師", "會計師", "代書", "地政士", "仲介", "房仲",
        "顧問", "業者", "老闆", "老闆娘", "商人", "工人", "粗工", "技工", "技師", "廚師", "學生", "軍人", "公務員", "主委", "委員",
        "檢察官", "法官", "警員", "員警", "警官", "記者", "保全", "移工", "看護", "書記官長", "書記官", "檢察長", "審判長", "理事長",
        "分局長", "大隊長", "隊長", "司長", "次長", "主任委員", "典獄長", "總統", "主任秘書", "研究員", "總幹事", "客服", "小編", "攤販",
        "學徒", "零工", "清潔員", "美甲師", "美髮師", "設計師", "業務", "外送員", "通譯",
    ];

    internal static readonly string OccupationAlternatives =
        $"(?:副|前|代理|常務|政務|主任|執業|承辦)?(?:{string.Join('|', Occupations.OrderByDescending(o => o.Length))})";

    internal const string AgeNumber = StatedAgeForms.IdentifierAgeNumber + StatedAgeForms.AgeUnit;
    internal const string Places = "臺北|台北|新北|桃園|臺中|台中|臺南|台南|高雄|基隆|新竹|苗栗|彰化|南投|雲林|嘉義|屏東|宜蘭|花蓮|臺東|台東|澎湖|金門|連江|馬祖";

    [GeneratedRegex(@"^(?:從事|擔任|任職)?\p{IsCJKUnifiedIdeographs}{1,6}(?:業|工作|工)$")]
    private static partial Regex TradeItem();

    [GeneratedRegex(@"^[男女]性?$")]
    private static partial Regex GenderItem();

    [GeneratedRegex($@"^(?:今年|現年|時年)?\s?{AgeNumber}$")]
    private static partial Regex AgeItem();

    [GeneratedRegex(@"^(?:民國)?\s?\d{2,4}\s?年(?:\s?\d{1,2}\s?月(?:\s?\d{1,2}\s?日)?)?\s?出?生$|^\d{2,3}\s?年次$")]
    private static partial Regex BirthItem();

    // A national ID's shape only (TaiwanNationalId's letters, also full width; its gender digits half width only), no check digit: a masked one is read too.
    [GeneratedRegex(@"^(?:(?:國民)?身分證(?:統一編號|字號|號碼)?\s?[:：]?\s?)?[" + TaiwanNationalId.Letters + "Ａ-Ｚ][" + TaiwanNationalId.GenderDigits + TextCharacters.IdNumberMasks + @"][\d" + TextCharacters.IdNumberMasks + "]{8}號?$")]
    private static partial Regex IdItem();

    [GeneratedRegex("[" + TaiwanNationalId.Letters + "Ａ-Ｚ][" + TaiwanNationalId.GenderDigits + "１２" + TextCharacters.IdNumberMasks + @"][\d０-９" + TextCharacters.IdNumberMasks + "]{8}")]
    internal static partial Regex IdCore();

    [GeneratedRegex(@"^\p{IsCJKUnifiedIdeographs}{1,8}籍(?:人士|男子|女子|勞工|移工|配偶|人)?$")]
    private static partial Regex NationalityItem();

    // Opens with a city or county (not 住院治療); a published judgment masks parts of it.
    [GeneratedRegex($@"^(?:住|居住|住居|設籍|戶籍)?(?:在|於)?(?:{Places})[\p{{IsCJKUnifiedIdeographs}}\d{TextCharacters.AddressMasks}之\-]{{0,30}}$")]
    private static partial Regex ResidenceItem();

    // Never a clause about one (涉嫌詐欺某某銀行款項).
    [GeneratedRegex(@"^(?:任職於?|受僱於?)?(?!.*(?:涉|款|詐|騙|前往|向))[\p{IsCJKUnifiedIdeographs}A-Za-z0-9]{0,20}?(?:股份有限公司|有限公司|公司|銀行|證券|集團|企業社|企業|商行|工作室|事務所|診所|醫院|協會|基金會|農會)\p{IsCJKUnifiedIdeographs}{0,8}$")]
    internal static partial Regex EmployerItem();
}
