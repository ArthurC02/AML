using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.MatchEval;

internal static class BankCaseCounts
{
    private static readonly HashSet<string> SafeFields = new(StringComparer.Ordinal)
    {
        "本地名稱", "客戶名稱", "客戶別名", "姓名/名稱", "性別", "出生日期", "開戶日期", "國籍", "國籍 1", "國籍 2",
        "證件號碼", "證件種類", "發照地", "地址", "永久地址", "通訊位址", "永久地址(國家)", "通訊位址(國家)",
        "主要名稱", "拼寫變化", "國家資料", "日期", "職位", "職位.機構", "身分證明", "其他識別碼", "名單資訊", "類別", "來源", "已故?",
        "Citizenship", "Resident of", "Country of Reported Allegation", "Date of Birth", "Date of Death", "ProfileNotes",
        "dateOfBirth", "datesOfBirth", "dateOfDeath", "accountOpenedOn", "employments", "roles", "publishedOn", "statedAge",
        "candidate_row", "candidate_header"
    };

    internal static void Add(BankCounts counts, CaseInput input, CaseAnalysis analysis)
    {
        var bank = BankAnswer(input.Rows.Select(r => BankPairCounts.Label(r.LegacyDecision)));
        var system = EnumCodes.Code(analysis.CaseResult());
        AddHeaderCounts(counts, input, analysis, system, bank);
        foreach (var alert in analysis.Alerts)
            AddAlertCounts(counts, alert);
        AddFamilyCounts(counts, input, analysis, system, bank);
    }

    private static void AddHeaderCounts(BankCounts counts, CaseInput input, CaseAnalysis analysis, string system, string bank)
    {
        counts.Add($"case/all/{system}/{bank}");
        var candidates = analysis.Alerts.Count + analysis.NotEvaluatedProfiles.Count;
        counts.Add("candidates-per-case/" + candidates.ToString(CultureInfo.InvariantCulture));
        counts.Add("profiles/not-evaluated", analysis.NotEvaluatedProfiles.Count);
        if (input.Subject.Role == SubjectRole.Customer)
            counts.Add("customer-nationalities/" + input.Subject.Nationalities.Distinct().Count().ToString(CultureInfo.InvariantCulture));
        foreach (var finding in input.Subject.Findings.Select(f => f.ToString()).Concat(input.Subject.Addresses.Select(a => a.Detail).OfType<string>()))
            CountFinding(counts, finding);
    }

    private static void AddAlertCounts(BankCounts counts, AlertResult alert)
    {
        var profile = alert.Profile;
        CountField(counts, "birth-date", profile.DatesOfBirth.Count > 0);
        CountField(counts, "notes", !string.IsNullOrWhiteSpace(profile.Notes?.Raw));
        CountField(counts, "native-name", profile.Names.Any(n => n.EnumerateRunes().Any(TextCharacters.IsHanIdeograph)));
        foreach (var finding in profile.Findings.Select(f => f.ToString()).Concat(alert.Identity.Findings ?? []))
            CountFinding(counts, finding);
        foreach (var condition in alert.Conditions)
            counts.Add($"source-condition/{EnumCodes.Code(condition.Type)}/{EnumCodes.Code(condition.Status)}");
    }

    private static void CountField(BankCounts counts, string field, bool present) =>
        counts.Add($"profile-field/{field}/{(present ? "present" : "absent")}");

    private static void AddFamilyCounts(BankCounts counts, CaseInput input, CaseAnalysis analysis, string system, string bank)
    {
        var alerts = analysis.Alerts.ToDictionary<AlertResult, SourceProfile>(a => a.Profile, ReferenceEqualityComparer.Instance);
        var duplicateFlags = input.Rows.GroupBy(r => r.ProfileId).Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => ListFlags.Merge(g.Select(r => r.Flags ?? ListFlags.None)));
        var byFamily = input.Rows.SelectMany(row => RowFamilyEntries(input, row, alerts, duplicateFlags)).GroupBy(f => f.Family);
        foreach (var group in byFamily)
        {
            counts.Add($"case/{group.Key}/{system}/{bank}");
            counts.Add($"case-by-family/{group.Key}/{EnumCodes.Code(group.Max(f => f.System))}/{BankAnswer(group.Select(f => f.Bank))}");
        }
    }

    private static IEnumerable<(string Family, ScreeningAssessment System, bool? Bank)> RowFamilyEntries(
        CaseInput input, CandidateRow row, Dictionary<SourceProfile, AlertResult> alerts, Dictionary<ProfileId, ListFlags> duplicateFlags)
    {
        var alert = input.Profiles.TryGetValue(row.ProfileId, out var profile) ? alerts.GetValueOrDefault(profile) : null;
        var families = RowAssessments(row, alert, duplicateFlags.GetValueOrDefault(row.ProfileId));
        var label = BankPairCounts.Label(row.LegacyDecision);
        bool? attributable = label == true && families.Count > 1 ? null : label;
        return families.Select(f => (Family: f.Key, System: f.Value, Bank: attributable));
    }

    private static string BankAnswer(IEnumerable<bool?> labels)
    {
        var anyNegative = false;
        var incomplete = false;
        foreach (var label in labels)
        {
            if (label == true) return "符合";
            if (label == false) anyNegative = true;
            else incomplete = true;
        }
        return anyNegative && !incomplete ? "未符合" : "unknown";
    }

    private static Dictionary<string, ScreeningAssessment> RowAssessments(CandidateRow row, AlertResult? alert, ListFlags? mergedFlags)
    {
        var flags = row.Flags ?? ListFlags.None;
        if (alert is null) return MissingAlertAssessments(row, flags);
        Dictionary<string, ScreeningAssessment> results = [];
        HashSet<ListType>? categoryTypes = null;
        foreach (var condition in alert.Conditions)
        {
            if (ShouldSkipCondition(condition, flags, mergedFlags, alert, ref categoryTypes)) continue;
            var family = Family(condition.Type);
            var result = AssessmentPolicy.Combine(condition.Status, alert.Identity.Decision);
            if (!results.TryGetValue(family, out var current) || result > current) results[family] = result;
        }
        if (results.Count == 0) results["unknown"] = ScreeningAssessment.NotApplicable;
        return results;
    }

    private static Dictionary<string, ScreeningAssessment> MissingAlertAssessments(CandidateRow row, ListFlags flags)
    {
        Dictionary<string, ScreeningAssessment> results = [];
        if (flags.Pep is FlagValue.Yes or FlagValue.Unparseable || row.IsRca || flags.Rca is FlagValue.Yes or FlagValue.Unparseable)
            results["pep-rca"] = ScreeningAssessment.NotEvaluated;
        if (flags.AdverseNews is FlagValue.Yes or FlagValue.Unparseable)
            results["adverse-news"] = ScreeningAssessment.NotEvaluated;
        if (flags.Blacklist is FlagValue.Yes or FlagValue.Unparseable || results.Count == 0)
            results["unknown"] = ScreeningAssessment.NotEvaluated;
        return results;
    }

    private static bool ShouldSkipCondition(SourceCondition condition, ListFlags flags, ListFlags? mergedFlags,
        AlertResult alert, ref HashSet<ListType>? categoryTypes)
    {
        var flag = FlagFor(condition, flags);
        if (condition.Basis != ConditionBasis.Flag || flag is not (FlagValue.Missing or FlagValue.No))
            return false;
        if (flag == FlagValue.No && mergedFlags is not null && FlagFor(condition, mergedFlags) != FlagValue.No)
            return true;
        categoryTypes ??= SourceConditions.Determine(new(alert.Profile, false, ListFlags.None), null, DateOnly.FromDateTime(DateTime.UtcNow))
            .Select(c => c.Type).ToHashSet();
        return !categoryTypes.Contains(condition.Type) &&
            !(flag == FlagValue.No && condition.Type == ListType.Sanction && condition.Status == ConditionStatus.Unknown);
    }

    private static FlagValue FlagFor(SourceCondition condition, ListFlags flags) => condition.Type switch
    {
        ListType.Pep => flags.Pep,
        ListType.Rca => flags.Rca,
        ListType.AdverseMedia => flags.AdverseNews,
        ListType.Sanction or ListType.OfficialWantedList or ListType.OtherOfficialList => flags.Blacklist,
        ListType.Unknown when condition.Basis == ConditionBasis.Flag => flags.Blacklist,
        _ => FlagValue.Missing
    };

    private static string Family(ListType type) => type switch
    {
        ListType.Sanction => "sanction",
        ListType.Pep or ListType.Rca => "pep-rca",
        ListType.OfficialWantedList or ListType.OtherOfficialList => "official",
        ListType.AdverseMedia => "adverse-news",
        ListType.Sie => "sie",
        _ => "unknown"
    };

    private static void CountFinding(BankCounts counts, string finding)
    {
        string[] parts = finding.Split(':', 3);
        var kind = CodeCatalog.Find(parts[0])?.Code ?? "other";
        var field = parts.Length == 1 ? "none" : parts[1];
        if (parts.Length > 1 && !SafeFields.Contains(field)) field = "other";
        if (kind is "UNSUPPORTED_ATTACHMENT" or "ENCODING_FALLBACK") field = "file";
        if (kind == Findings.Unparseable && parts is [_, _, "header"]) field = "news-header";
        counts.Add($"finding/{kind}/{field}");
    }
}
