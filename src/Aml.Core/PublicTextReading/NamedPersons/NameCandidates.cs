using System.Buffers;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Core.PublicTextReading.NamedPersons;

/// <summary>Whether a run of ideographs a pattern found is a person's name, and where it ends (watchlist-and-adverse-information.md#news-digest).</summary>
internal static class NameCandidates
{
    // 被告王明涉嫌 reads 王明涉 as a name, cut a character earlier.
    // ponytail: fixed character lists; a name ending in one (陳志於) is cut, one ending in 局 (林志局) dropped.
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

    // An organisation word starts inside the candidate or right after it (林口分局); an asset word anywhere in it.
    internal static bool HoldsOrganisation(string text, int at, int length)
    {
        var k = 0;
        while (k <= length && at + k < text.Length && !OrganisationOrAssetAt(text.AsSpan(at + k), k, length)) k++;
        return k <= length && at + k < text.Length;
    }

    private static bool OrganisationOrAssetAt(ReadOnlySpan<char> rest, int k, int length) =>
        (k > 0 && SentenceText.StartsWithAny(rest, OrganisationWords)) || (k < length && SentenceText.StartsWithAny(rest, AssetWords));

    private static readonly string[] AssetWords =
        ["帳戶", "帳號", "金融", "資產", "財產", "田產", "房產", "地產", "金條", "金飾", "存款", "股票", "股份", "車輛", "名下"];

    private static readonly string[] OrganisationWords =
    [
        "公司", "集團", "控股", "企業", "實業", "銀行", "商銀", "證券", "投信", "投顧", "壽險", "產險", "基金會", "協會", "公會", "農會",
        "地檢", "法院", "地院", "分局", "派出所", "大學", "醫院", "國小", "國中", "高中", "宮", "廟", "寺",
    ];

    // ponytail: a real name ending in one of these (林志和, 陳建一) is cut a character short; tune on reporting.
    internal const string AfterName = "涉遭被於在與和及等因已則也亦向將稱表說為以今昨日前後是並經對到把從坦供否辯指曾仍再又均都一的獲未不有無";
    private const string NotGivenName = "多姓男女嫌翁婦某家氏方達等們層務官司局會署院校部處所隊組系廠業界商";
    private const string Organisation = "局會司署院校部處所隊組廠行社團";

    internal static readonly SearchValues<char> AfterNameChars = SearchValues.Create(AfterName);

    internal const string BeforeAnonymisedName = "與和及將由對向讓名的";
}
