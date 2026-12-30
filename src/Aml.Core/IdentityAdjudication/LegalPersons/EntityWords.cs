using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.IdentityAdjudication.LegalPersons;

internal static class EntityWords
{
    public const string ImoNumber = "船舶 IMO 號碼";
    public const string RegistrationNumber = "登記號碼";
    public const string SubjectSide = "受檢對象";

    public static string ProfileSide(ProfileKey key) => $"名單 {key}";

    public static string Names(IEnumerable<string> names) => Phrasing.Join(names.Select(n => $"「{n}」"));

    public static string NamesDiffer(string identifier, string subject, string profile) =>
        $"{identifier}相同，但名稱不完全相同：{SubjectSide}{subject}；{profile}；依{identifier}判定為同一實體，請留意名稱差異（更名、譯名或分支機構）";

    public static string OtherImoNumber(string side) => $"船舶 IMO 號碼相同，但{side}另載其他 IMO 號碼，可能不是同一艘船；未自動判定，請覆核";

    public static string OtherRegistrationNumber(string side, CountryCode? country) =>
        $"登記號碼相同，但{side}另載同一登記處（{country}）的其他登記號碼，可能不是同一家公司；未自動判定，請覆核";

    public static string RegistrationDiffers(CountryCode? country) => $"船舶 IMO 號碼相同，但雙方同一登記處（{country}）的登記號碼不同，可能不是同一實體；未自動判定，請覆核";

    public const string ImoDiffers = "登記號碼相同，但雙方的船舶 IMO 號碼不同，可能不是同一實體；未自動判定，請覆核";
}
