using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PartiesAndLists.Txt;

namespace Aml.Tests;

internal static class PairInputs
{
    internal const string Org = "宏遠投資股份有限公司";

    internal static readonly PartialDate Born = new(1980, 5, 20);
    internal static readonly PartyIdentification Passport = new("PASSPORT", "P00123456", "TW");
    internal static readonly PartyIdentification NationalId = new("TW_NATIONAL_ID", "A123456789");
    internal static readonly PartyIdentification StatedId = new("TW_NATIONAL_ID", "A123456789", "TW");

    internal static readonly FellegiSunterParameters NoThresholds =
        FellegiSunterParameters.Default with { Version = "fs-no-thresholds", NoMatchAtOrBelow = null, MatchAtOrAbove = null };

    internal static ScreenedSubject Customer(params string[] names) =>
        new(SubjectRole.Customer, null, names is [] ? ["張文華"] : names, Gender.Male, Born, ["TW"], null, null, null, null, [], []);

    internal static SourceProfile Listed(params string[] names) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, names is [] ? ["張文華"] : names, [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")],
            [], [], [], null, [], []);

    internal static SourceProfile ListedBorn(params PartialDate[] births) => Listed() with { DatesOfBirth = births };

    internal static NewsItem News(string text, PartialDate? on = null) => new("DOC1", "標題", "某報", on ?? new PartialDate(2026, 3, 1), text);

    internal static NewsItem Item(string text, string? itemId = null) => News(text, new(2026, 11, 20)) with { ItemId = itemId };

    internal static PartialDate? Date(string? written) => PartialDate.Parse(written);

    internal static PartialDate[] Dates(string written) =>
        [.. written.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(d => PartialDate.Parse(d)!.Value)];

    internal static ProfileNotes Notes(string text, string? label = "Profile", string? keywords = null) =>
        new($"Last Reviewed Date: 14-Sep-2026 {(keywords is null ? "" : $"Keywords: {keywords} ")}Profile: {text}", "名單資料_1.txt:20",
            [new ProfileNotePart("Last Reviewed Date", "14-Sep-2026"), .. keywords is null ? Array.Empty<ProfileNotePart>() : [new ProfileNotePart("Keywords", keywords)],
             new ProfileNotePart(label, text)]);

    internal static SourceProfile TxtProfile(string notes) => ProfileExportReader.ParseProfile(string.Join('\n',
        "Profile_ID:\t1", "記錄類型:\tPerson", "性別:\tMale", "已故?:\tFalse", "狀態:\tActive",
        "主要名稱:", "編號\t名字\t姓", "1\tWen-hua\tChang", "OSN\t張文華",
        "國家資料:", "編號\t類型\t國家", "1\tCitizenship\tTaiwan",
        "類別:", "編號\t描述1\t描述2", "1\tSpecial Interest Person (SIP)\tFraud",
        $"Watchlist ProfileNotes: {notes}") + "\n");
}
