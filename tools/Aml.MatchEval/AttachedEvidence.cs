using System.Globalization;
using Aml.Core.Identity;
using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private sealed record AttachedCase(string Kind, bool Rare, Candidate[] Rows);
    private sealed record Candidate(Row Row, string Narrow, Dictionary<string, string> SinglePattern, string[] PresentPatterns, string[] Fields, string Cause, string Codes, bool Differs, bool Agrees, ScoreProduct? Product = null);
    private static readonly string[] FieldNames = ["birth", "gender", "nationality", "document", "address", "work", "other"];
    private static readonly string[] PatternNames = ["calendar", "swap-month-day", "date-digit", "date-transposition", "document-character",
        "document-transposition", "multiple-dates", "multiple-documents"];

    private static bool AdjacentSwap(string a, string b)
    {
        if (a.Length != b.Length) return false;
        int i = 0;
        while (i < a.Length && a[i] == b[i]) i++;
        return i + 1 < a.Length && a[i] == b[i + 1] && a[i + 1] == b[i] && a.AsSpan(i + 2).SequenceEqual(b.AsSpan(i + 2));
    }

    private static IEnumerable<string> DatePatterns(PartialDate a, PartialDate b)
    {
        if (a == b || a.Day == null || b.Day == null || a.Month == null || b.Month == null) yield break;
        if (Math.Abs(a.Year - b.Year) is 1911 or 1912 && a.Month == b.Month && a.Day == b.Day) yield return "calendar";
        if (a.Year == b.Year && a.Month == b.Day && a.Day == b.Month) yield return "swap-month-day";
        static string Digits(PartialDate d) => FormattableString.Invariant($"{d.Year:D4}{d.Month:D2}{d.Day:D2}");
        string left = Digits(a), right = Digits(b);
        if (left.Length == right.Length && left.Zip(right).Count(x => x.First != x.Second) == 1) yield return "date-digit";
        if (AdjacentSwap(left, right)) yield return "date-transposition";
    }

    private static bool CalendarGap(PartialDate a, PartialDate b, DateOnly asOf) => a.Day.HasValue && b.Day.HasValue &&
        a.Month.HasValue && b.Month.HasValue && a.Month == b.Month && a.Day == b.Day && Math.Abs(a.Year - b.Year) == 11 &&
        a.IsRealDate(asOf) && b.IsRealDate(asOf);

    private static Candidate Observe(FunnelQuery q, Row r, SourceProfile profile, IReadOnlyList<NewsItem> news, DateOnly date, bool sharp = false, bool scoreItems = false, bool approval = false)
    {
        var s = q.Subject;
        var identity = IdentityDecisionPolicy.Decide(s, profile, news, date);
        var dateEdits = new Dictionary<PartialDate, HashSet<string>>();
        var docEdits = new Dictionary<Document, HashSet<string>>();
        static void Mark<T>(Dictionary<T, HashSet<string>> edits, T item, string pattern) where T : notnull
        {
            if (!edits.TryGetValue(item, out var set)) edits.Add(item, set = []);
            set.Add(pattern);
        }
        var bd = s.DateOfBirth;
        var dates = profile.DatesOfBirth.Distinct().ToArray();
        if (bd is { Month: not null, Day: not null } a)
        {
            foreach (var b in dates)
            {
                foreach (string pattern in DatePatterns(a, b)) Mark(dateEdits, b, pattern);
                if (sharp && CalendarGap(a, b, date))
                    Mark(dateEdits, b, "calendar-11");
            }
            if (dates.Contains(a))
                foreach (var b in dates.Where(b => b != a)) Mark(dateEdits, b, "multiple-dates");
        }
        var comparable = new HashSet<string>(StringComparer.Ordinal);
        bool docAgrees = false, docDiffers = false;
        HashSet<Document> disagreeing = [], agreeing = [];
        foreach (var own in IdentityDecisionPolicy.SearchDocuments(s))
            foreach (var other in profile.Documents ?? [])
            {
                if (own.IssuingCountryAmbiguous || other.IssuingCountryAmbiguous || !EvidenceBuilder.AreComparable(own, other) ||
                    DocumentNumbers.ComparableKey(own.Number, own.Type) is not { } x || DocumentNumbers.ComparableKey(other.Number, other.Type) is not { } y) continue;
                comparable.Add(y);
                if (x == y) { docAgrees = true; agreeing.Add(other); continue; }
                docDiffers = true;
                disagreeing.Add(other);
                if (x.Length == y.Length && x.Zip(y).Count(v => v.First != v.Second) == 1) Mark(docEdits, other, "document-character");
                if (AdjacentSwap(x, y)) Mark(docEdits, other, "document-transposition");
            }
        if (docAgrees && comparable.Count > 1)
            foreach (var other in disagreeing.Except(agreeing)) Mark(docEdits, other, "multiple-documents");
        foreach (var other in agreeing) docEdits.Remove(other);
        string Narrow(string? only)
        {
            bool Enabled(HashSet<string> edits) => only == null || edits.Contains(only) || only == "merged" && (edits.Contains("multiple-dates") || edits.Contains("multiple-documents"));
            var adjusted = profile;
            var decision = identity;
            for (int pass = 0; pass < 2 && decision.Decision == IdentityDecision.NoMatch; pass++)
            {
                if (decision.HardConflict is ReasonCodes.FullDobConflict or ReasonCodes.DobConflict &&
                    adjusted.DatesOfBirth.Any(d => dateEdits.TryGetValue(d, out var e) && Enabled(e)))
                    adjusted = adjusted with { DatesOfBirth = adjusted.DatesOfBirth.Where(d => !dateEdits.TryGetValue(d, out var e) || !Enabled(e)).ToArray() };
                else if (decision.HardConflict is ReasonCodes.NationalIdConflict or ReasonCodes.DocumentIdentityConflict &&
                    (adjusted.Documents ?? []).Any(d => docEdits.TryGetValue(d, out var e) && Enabled(e)))
                    adjusted = adjusted with { Documents = (adjusted.Documents ?? []).Where(d => !docEdits.TryGetValue(d, out var e) || !Enabled(e)).ToArray() };
                else break;
                decision = IdentityDecisionPolicy.Decide(s, adjusted, news, date);
            }
            return decision.Decision switch { IdentityDecision.Match => "MATCH", IdentityDecision.NoMatch => "NO_MATCH", _ => "REVIEW" };
        }
        var present = dateEdits.Values.Concat(docEdits.Values).SelectMany(e => e).Distinct().Order(StringComparer.Ordinal).ToArray();
        string narrow = Narrow(null);
        var individual = new Dictionary<string, string>();
        if (r.Route.Today == "NO_MATCH")
            foreach (string pattern in sharp ? present.Append("merged") : present)
            {
                string alone = Narrow(pattern);
                if (alone != r.Route.Today) individual.Add(pattern, alone);
            }

        var validDates = dates.Where(d => d.IsRealDate(date)).ToArray();
        string birth = "missing";
        if (bd is { } valid && valid.IsRealDate(date) && validDates.Length > 0)
        {
            var nearest = validDates.OrderBy(d => Math.Abs(d.Year - valid.Year))
                .ThenByDescending(d => d.Month.HasValue && d.Month == valid.Month)
                .ThenByDescending(d => d.Day.HasValue && d.Day == valid.Day).First();
            int gap = Math.Abs(nearest.Year - valid.Year);
            bool partial = !valid.Day.HasValue || !nearest.Day.HasValue;
            birth = gap > 0 ? (partial ? "partial-gap-" : "full-gap-") + (gap.ToString(CultureInfo.InvariantCulture)) :
                valid.Month.HasValue && nearest.Month.HasValue && valid.Month != nearest.Month ||
                valid.Day.HasValue && nearest.Day.HasValue && valid.Day != nearest.Day ? "within-year-different" :
                !valid.Month.HasValue || !nearest.Month.HasValue ? "year-agree" : partial ? "month-agree" : "day-agree";
        }
        string Level(EvidenceGroup group) => identity.Evidence.GetValueOrDefault(group)?.Status switch
        {
            ComparisonStatus.Exact => "agree",
            ComparisonStatus.Conflict => "different",
            _ => "missing"
        };
        var extra = identity.Evidence.Values.Where(e => e.Group is not (EvidenceGroup.Name or EvidenceGroup.Gender or EvidenceGroup.Nationality
            or EvidenceGroup.DateOfBirth or EvidenceGroup.Document or EvidenceGroup.Address or EvidenceGroup.Employment)).ToArray();
        bool extraDifference = extra.Any(e => e.Direction == Direction.Conflict || e.Status == ComparisonStatus.Conflict ||
            e.Detail is ReasonCodes.NewsBirthDateDifference or ReasonCodes.NewsGenderDifference or ReasonCodes.AgeDifferenceAtReport);
        string extraLevel = extraDifference || r.Route.Levels[6] == "conflict" ? "conflict" : extra.Any(e => e.IsSupport) ? "agree" : "missing";
        string[] fields = [birth, Level(EvidenceGroup.Gender), Level(EvidenceGroup.Nationality), docAgrees ? "agree" : docDiffers ? "different" : "missing",
            r.Score.Address, r.Score.Work, extraLevel];
        if (sharp && present.Contains("calendar-11") && birth == "full-gap-11") fields[0] = "calendar-gap-11";
        bool differs = fields.Any(f => f.Contains("gap-", StringComparison.Ordinal) || f.Contains("different", StringComparison.Ordinal) || f.EndsWith("conflict", StringComparison.Ordinal));
        bool nameDiffers = identity.Evidence.GetValueOrDefault(EvidenceGroup.Name)?.Status == ComparisonStatus.Conflict ||
            r.Route.Levels[0] is "near" or "unrelated";
        bool agrees = !differs && !nameDiffers && r.Route.Strict == StrictGrade.SameName && fields.Any(f => f != "missing") &&
            fields.All(f => f is "missing" or "agree" || f.EndsWith("-agree", StringComparison.Ordinal));
        string cause;
        if (fields.All(f => f == "missing"))
        {
            List<string> missing = [];
            void Side(string field, bool bank, bool listed)
            {
                if (!bank) missing.Add(field + "-customer");
                if (!listed) missing.Add(field + "-profile");
            }
            Side("dob", bd is { } d && d.IsRealDate(date), validDates.Length > 0);
            Side("gender", s.Gender is Gender.Male or Gender.Female, profile.Gender is Gender.Male or Gender.Female);
            Side("nationality", s.Nationalities.Count > 0, profile.Citizenship.Count > 0);
            cause = "3-name-only/" + string.Join("+", missing);
        }
        else if (bd is { } d && d.IsRealDate(date) && validDates.Length > 0 && (!d.Day.HasValue || validDates.All(b => !b.Day.HasValue)))
            cause = "4-partial-birth/" + (d.Month.HasValue && validDates.Any(b => b.Month.HasValue) ? "month" : "year");
        else if (agrees) cause = "5-agreement/" + (identity.ReasonCodes.Contains("COMMON_NAME_NO_DIRECT_MATCH") ? "common-name" :
            birth != "day-agree" ? "no-full-date" : "policy");
        else if ((differs || nameDiffers) && identity.HardConflict == null) cause = "6-disagreement";
        else cause = "7-other/" + string.Join("+", identity.ReasonCodes.Order(StringComparer.Ordinal));
        return new(r, narrow, individual, present, fields, cause, string.Join("+", identity.ReasonCodes.Order(StringComparer.Ordinal)), differs || nameDiffers, agrees,
            scoreItems ? ProductItems(identity, !profile.RecordType.Equals("Person", StringComparison.OrdinalIgnoreCase), LayerScreen.TextSource(news),
                approval ? ApprovalPair(q.Subject, profile, news, date, identity, validDates) : null) : null);
    }
}
