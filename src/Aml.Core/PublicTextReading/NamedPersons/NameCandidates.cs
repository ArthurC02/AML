using System.Buffers;
using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization.NameForms;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NamedPersons;

internal static partial class NameCandidates
{
    [GeneratedRegex(@"\G當庭(?![訊審期外長上後])")]
    internal static partial Regex InCourt();

    [GeneratedRegex(@"\G(?:當[天場時日晚]|羈押|收押|聲押|延押|逮捕|批捕|拘提|拘留|到案|落網|交保|具保|無保|執行|作出|採取|提起|提請|提出|批准|裁定|判[處決刑]|起訴|違反|決定|[夥伙]同|擔任|坦承|否認|收受|詐騙|夫[婦妻]|犯(?:[^，,。；]{1,20}罪|案|行|嫌))")]
    private static partial Regex StepAfterName();

    internal static bool EndsBefore(string text, int next) => InCourt().IsMatch(text, next) || StepAfterName().IsMatch(text, next);

    internal static string UpToItsEnd(string text, Group name)
    {
        var at = Enumerable.Range(name.Index, name.Length).Skip(2).FirstOrDefault(i => EndsBefore(text, i), name.Index + name.Length);
        return text[name.Index..at];
    }

    internal static string? TrimName(string candidate)
    {
        var compound = candidate.Length >= 3 && NativeNameForms.CompoundSurnames.Contains(candidate[..2]);
        int min = compound ? 3 : 2, max = compound ? 4 : 3;
        var name = candidate.Length > max ? candidate[..max] : candidate;
        if (name.Length > min && AfterName.Contains(name[^1], StringComparison.Ordinal)) name = name[..^1];
        if (name.Length < min) return null;
        var given = name[(compound ? 2 : 1)..];
        if (!compound && !Surnames.IsCommonSurname(name[0])) return null;
        if (NotGivenName.Contains(given[0], StringComparison.Ordinal)) return null;
        return given.Length == 2 && Organisation.Contains(given[1], StringComparison.Ordinal) ? null : name;
    }

    internal static bool SurelyEnds(string text, int start, int end) =>
        end - start < 3 || text[start..end].Any(c => !TextCharacters.IsCjk(c)) || end == text.Length || !char.IsLetterOrDigit(text[end]) || EndsName.Contains(text[end], StringComparison.Ordinal) || NameFrequencyProfiles.Taiwan.Tables.EndsGivenName(text[end - 1])
        || (SentenceText.EndsWithAny(text.AsSpan(0, start), Defendants) && CommitsAnOffence().IsMatch(text, end));

    private static readonly string[] Defendants = ["被告", "被告人"];

    [GeneratedRegex(@"\G(?<![共另屢累慣常重初從主正嫌要罪人逃侵冒觸違所還既連續復同各分合確故先後妻夫父母子女兄弟姊姐妹])犯(?!案|後|行|意|嫌)[^，,。；的之]{1,30}罪(?![的之嫌])")]
    private static partial Regex CommitsAnOffence();

    internal static bool HoldsOrganisation(string text, int at, int length)
    {
        var k = 0;
        while (k <= length && at + k < text.Length && !OrganisationOrAssetAt(text.AsSpan(at + k), k, length)) k++;
        return k <= length && at + k < text.Length;
    }

    private static bool OrganisationOrAssetAt(ReadOnlySpan<char> rest, int k, int length) =>
        (k > 0 && SentenceText.StartsWithAny(rest, OrganisationWords)) || (k < length && SentenceText.StartsWithAny(rest, AssetWords));

    private static readonly string[] AssetWords =
        ["帳戶", "帳號", "金融", "金額", "資產", "財產", "田產", "房產", "地產", "金條", "金飾", "存款", "股票", "股份", "車輛", "名下"];

    private static readonly string[] OrganisationWords =
    [
        "公司", "集團", "控股", "企業", "實業", "銀行", "商銀", "證券", "投信", "投顧", "壽險", "產險", "基金會", "協會", "公會", "農會",
        "地檢", "法院", "地院", "分局", "派出所", "大學", "醫院", "國小", "國中", "高中", "宮", "廟", "寺",
    ];

    internal const string AfterName = "涉遭被於在與和及等因已則也亦向將稱表說為以今昨日前後是並經對到把從坦供否辯指曾仍再又均都一的獲未不有無竟卻改得應隨";
    private const string EndsName = "及與和";
    private const string NotGivenName = "多姓男女嫌翁婦某家氏方達等們層務官司局會署院校部處所隊組系廠業界商";
    private const string Organisation = "局會司署院校部處所隊組廠行社團";

    internal static readonly SearchValues<char> AfterNameChars = SearchValues.Create(AfterName);

    internal const string BeforeAnonymisedName = "與和及將由對向讓名的夥伙";
}
