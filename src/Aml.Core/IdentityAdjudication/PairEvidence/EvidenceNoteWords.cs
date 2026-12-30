using Aml.Core.IdentityAdjudication.PairEvidence.Notes;
using Aml.Core.IdentityAdjudication.PairEvidence.Parameters;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.IdentityAdjudication.PairEvidence;

internal static class EvidenceNoteWords
{
    private const string NotesHint = "名單附註";

    public static string NotesBirth(NotesEvents.Event born, PartialDate? customerBirth) =>
        $"{NotesHint}（{born.Location}）記載名單人物出生日期 {born.On}，附註所載出生日期都與客戶出生日期 {customerBirth} 相差逾 {IdentityParameters.DobToleranceYears} 年；未自動判定，請覆核";

    public static string NativeNameDiffers(string customerName, ProfileKey profileKey, string profileName) =>
        $"羅馬拼音姓名相同，但中文姓名不同：客戶姓名「{customerName}」、名單 {profileKey} 姓名「{profileName}」；同音不同字可能是另一人，未自動判定，請覆核";

    public static string AgeAtNewsItem(TemporalConsistency.DocumentAge d) =>
        $"第 {d.Item} 則附加新聞（報導日期 {d.On}）稱名單人物為「{d.Role}」，當日客戶最多 {d.MaxAge} 歲；未自動判定，請覆核";

    public static string AgeInNotes(TemporalConsistency.NotesAge n) =>
        $"{NotesHint}（{n.Location}）記載名單人物「{n.Act}」於 {n.On}，" + (n.MaxAge < 0 ? "當時客戶尚未出生" : $"當時客戶最多 {n.MaxAge} 歲") + "；未自動判定，請覆核";

    public static string YoungestAtEvent(int youngest) => $"最早事件時最多 {youngest} 歲";

    public static string DaysApart(int days) => $"相差 {days} 天";

    public static string BirthYearsApart(int years) => $"出生年相差 {years} 年";

    public static string WithinTolerance(PartialDate customer, PartialDate profile, string apart) =>
        $"客戶 {customer}、名單 {profile}，{apart}，未逾 {IdentityParameters.DobToleranceYears} 年，依出生日期容許規則視為相符";

    public static string CalendarYearPattern(PartialDate customer, PartialDate profile, int years) =>
        $"客戶 {customer}、名單 {profile}，出生年恰相差 {years} 年而月日相同，符合紀年換算錯誤（民國紀年誤植）的樣態；未自動判定，請覆核";

    public static string AgeAtEventTime(string stated) => $"報導年齡 {stated} 歲（事件當時）；事件日期未知，不與報導日期比較";

    public static string AgeWithinRange(string stated, PartialDate on, string range) => $"報導年齡 {stated} 歲；缺少完整出生日期或報導日期，依報導日期 {on} 可能為 {range}，不比較";

    public static string AgeNotConvertible(string stated) => $"報導年齡 {stated} 歲；缺少完整出生日期或報導日期，無法換算";

    public static string AgeAtReport(string stated, PartialDate at, int exactAge) => $"報導年齡 {stated} 歲；依報導日期 {at} 推算 {exactAge} 歲";

    public static string Ages(int min, int max) => min == max ? $"{max} 歲" : $"{min}～{max} 歲";

    public static string Dates(IEnumerable<PartialDate> dates) => Phrasing.Join(dates.Select(d => d.ToString()));

    public static string NewsBirthDates(string written) => $"新聞所載出生日期 {written}";

    public static string NewsBirthDatesBeside(string written, PartialDate customer) => $"新聞所載出生日期 {written}；客戶出生日期 {customer}";

    public static string NewsGender(char stated) => $"新聞所載性別 {stated}";
}
