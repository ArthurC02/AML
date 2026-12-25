using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.MatchEval;

internal static class BankCaseCounts
{
    internal static void Add(BankCounts counts, CaseInput input, CaseAnalysis analysis)
    {
        var bank = BankAnswer(input.Rows.Select(r => BankPairCounts.Label(r.LegacyDecision)));
        var system = EnumCodes.Code(CaseLifecycle.Aggregate(analysis));
        counts.Add($"case/all/{system}/{bank}");
        var candidates = analysis.Hits.Count + analysis.NotEvaluatedProfiles.Count;
        counts.Add("candidates-per-case/" + candidates.ToString(CultureInfo.InvariantCulture));
        counts.Add("profiles/not-evaluated", analysis.NotEvaluatedProfiles.Count);

        if (input.Subject.Role == SubjectRole.Customer)
            counts.Add("customer-nationalities/" + input.Subject.Nationalities.Distinct().Count().ToString(CultureInfo.InvariantCulture));
        foreach (var finding in input.Subject.Findings.Concat(input.Subject.Addresses.Select(a => a.Detail).OfType<string>()))
            CountFinding(counts, finding);
        foreach (var hit in analysis.Hits)
        {
            var profile = hit.Profile;
            CountField("birth-date", profile.DatesOfBirth.Count > 0);
            CountField("notes", !string.IsNullOrWhiteSpace(profile.Notes?.Raw));
            CountField("native-name", profile.Names.Any(n => n.EnumerateRunes().Any(CjkText.IsHanIdeograph)));
            foreach (var finding in profile.Findings.Concat(hit.Identity.Findings ?? []))
                CountFinding(counts, finding);
            foreach (var condition in hit.Conditions)
                counts.Add($"source-condition/{EnumCodes.Code(condition.Type)}/{EnumCodes.Code(condition.Status)}");
        }

        var hits = analysis.Hits.ToDictionary<HitResult, SourceProfile>(h => h.Profile, ReferenceEqualityComparer.Instance);
        var duplicateFlags = input.Rows.GroupBy(r => r.ProfileId).Where(g => g.Count() > 1)
            .ToDictionary(g => g.Key, g => ListFlags.Merge(g.Select(r => r.Flags ?? ListFlags.None)));
        var byFamily = input.Rows.SelectMany(row =>
        {
            var hit = input.Profiles.TryGetValue(row.ProfileId, out var profile) ? hits.GetValueOrDefault(profile) : null;
            var families = RowAssessments(row, hit, duplicateFlags.GetValueOrDefault(row.ProfileId));
            var label = BankPairCounts.Label(row.LegacyDecision);
            // A positive label on one row spanning several list families does not say which family matched.
            bool? attributable = label == true && families.Count > 1 ? null : label;
            return families.Select(f => (Family: f.Key, System: f.Value, Bank: attributable));
        }).GroupBy(f => f.Family);
        foreach (var group in byFamily)
        {
            counts.Add($"case/{group.Key}/{system}/{bank}");
            counts.Add($"case-by-family/{group.Key}/{EnumCodes.Code(group.Max(f => f.System))}/{BankAnswer(group.Select(f => f.Bank))}");
        }

        void CountField(string field, bool present) => counts.Add($"profile-field/{field}/{(present ? "present" : "absent")}");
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

    private static Dictionary<string, ScreeningAssessment> RowAssessments(CandidateRow row, HitResult? hit, ListFlags? mergedFlags)
    {
        var flags = row.Flags ?? ListFlags.None;
        Dictionary<string, ScreeningAssessment> results = [];
        if (hit is null)
        {
            if (flags.Pep is FlagValue.Yes or FlagValue.Unparseable || row.IsRca || flags.Rca is FlagValue.Yes or FlagValue.Unparseable)
                results["pep-rca"] = ScreeningAssessment.NotEvaluated;
            if (flags.AdverseNews is FlagValue.Yes or FlagValue.Unparseable)
                results["adverse-news"] = ScreeningAssessment.NotEvaluated;
            // Without the Profile, a blacklist flag cannot distinguish sanctions from official lists.
            if (flags.Blacklist is FlagValue.Yes or FlagValue.Unparseable || results.Count == 0)
                results["unknown"] = ScreeningAssessment.NotEvaluated;
            return results;
        }

        // Determine the Profile's own categories with all row flags absent. A PEP category still
        // identifies the family when a row explicitly clears the PEP flag and the condition is NOT_HIT.
        HashSet<ListType>? categoryTypes = null;
        foreach (var condition in hit.Conditions)
        {
            var flag = FlagFor(condition, flags);
            // Merged candidate rows share one product assessment; the row's own flags still govern attribution.
            if (condition.Basis == ConditionBasis.Flag && flag is FlagValue.Missing or FlagValue.No)
            {
                if (flag == FlagValue.No && mergedFlags is not null && FlagFor(condition, mergedFlags) != FlagValue.No)
                    continue;
                categoryTypes ??= SourceConditions.Determine(hit.Profile, false, null, DateOnly.FromDateTime(DateTime.UtcNow)).Select(c => c.Type).ToHashSet();
                if (!categoryTypes.Contains(condition.Type) &&
                    !(flag == FlagValue.No && condition.Type == ListType.Sanction && condition.Status == ConditionStatus.Unknown))
                    continue;
            }
            var family = Family(condition.Type);
            var result = AssessmentPolicy.Combine(condition.Status, hit.Identity.Decision);
            if (!results.TryGetValue(family, out var current) || result > current) results[family] = result;
        }
        // Filtering flags merged across duplicate rows can leave this row without an attributable family.
        if (results.Count == 0) results["unknown"] = ScreeningAssessment.NotApplicable;
        return results;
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
        ListType.BankInternalList => "bank-internal",
        _ => "unknown"
    };

    // The TXT reader also emits filenames, line numbers and arbitrary address/table headings after a colon.
    // Report only known field names, including the fixed location categories, never arbitrary suffixes.
    private static readonly HashSet<string> SafeFields = new(StringComparer.Ordinal)
    {
        "本地名稱", "客戶名稱", "客戶別名", "姓名/名稱", "性別", "出生日期", "開戶日期", "國籍", "國籍 1", "國籍 2",
        "證件號碼", "證件種類", "發照地", "地址", "永久地址", "通訊位址", "永久地址(國家)", "通訊位址(國家)",
        "主要名稱", "拼寫變化", "國家資料", "日期", "職位", "職位.機構", "身分證明", "其他識別碼", "名單資訊", "類別", "來源", "已故?",
        "Citizenship", "Resident of", "Country of Reported Allegation", "Date of Birth", "Date of Death", "ProfileNotes",
        "dateOfBirth", "datesOfBirth", "dateOfDeath", "accountOpenedOn", "employments", "roles", "publishedOn", "statedAge",
        "candidate_row", "candidate_header"
    };

    private static void CountFinding(BankCounts counts, string finding)
    {
        string[] parts = finding.Split(':', 3);
        var kind = CodeCatalog.Find(parts[0])?.Code ?? "other";
        var field = parts.Length == 1 ? "none" : SafeFields.Contains(parts[1]) ? parts[1] : "other";
        if (kind is "UNSUPPORTED_ATTACHMENT" or "ENCODING_FALLBACK") field = "file";
        if (kind == Findings.Unparseable && parts is [_, _, "header"]) field = "news-header";
        counts.Add($"finding/{kind}/{field}");
    }
}
