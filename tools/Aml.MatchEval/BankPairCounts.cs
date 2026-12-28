using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.MatchEval;

internal sealed class BankPairCounts
{
    private const string Yes = "符合", No = "未符合";
    private static readonly string[] ReasonCategories = ["年齡", "出生", "性別", "國籍", "姓名", "證號", "地址", "職業", "已故"];

    private readonly BankWeightCurve _curve = new();

    // The reader joins both decision columns when the export has split headings.
    private static IEnumerable<bool?> Labels(string? decision) =>
        (decision ?? "").Split(" | ", StringSplitOptions.None).Select(cell => cell.Trim() switch
        {
            Yes => (bool?)true,
            No => false,
            _ => null
        });

    internal static bool? Label(string? decision)
    {
        var labels = Labels(decision).ToArray();
        return labels.Contains(true) ? true : labels.All(label => label == false) ? false : null;
    }

    internal void Complete(BankCounts counts) => _curve.Complete(counts);

    internal static void Initialize(BankCounts counts)
    {
        InitializeMatrix(counts, "pair/identity");
        foreach (var rate in new[] { "decided", "match-agreement", "no-match-agreement" })
        {
            counts.Add($"pair/rate/{rate}/numerator", 0);
            counts.Add($"pair/rate/{rate}/denominator", 0);
        }
        counts.Add("pair/unlabelled/missing", 0);
        counts.Add("pair/unlabelled/conflicting", 0);
    }

    private static void InitializeMatrix(BankCounts counts, string prefix)
    {
        foreach (var system in Enum.GetValues<IdentityDecision>())
        {
            counts.Add($"{prefix}/{EnumCodes.Code(system)}/{Yes}", 0);
            counts.Add($"{prefix}/{EnumCodes.Code(system)}/{No}", 0);
        }
    }

    internal void Add(BankCounts counts, CaseInput input, CaseAnalysis analysis, DateOnly date,
        NameFrequencyPolicy nameFrequency, FellegiSunterParameters parameters)
    {
        var rows = input.Rows.ToLookup(r => ProfileKey.Of(r.ProfileId));
        foreach (var hit in analysis.Hits.DistinctBy(h => h.Profile.ProfileKey))
        {
            var candidates = rows[hit.Profile.ProfileKey];
            var labelled = candidates.Where(r => Labels(r.LegacyDecision).Any(label => label.HasValue)).ToList();
            var labels = labelled.SelectMany(r => Labels(r.LegacyDecision)).OfType<bool>().Distinct().ToArray();
            if (labels.Length != 1)
            {
                counts.Add(labels.Length == 0 ? "pair/unlabelled/missing" : "pair/unlabelled/conflicting");
                continue;
            }

            var identity = hit.Identity;
            var bank = labels[0] ? Yes : No;
            var system = EnumCodes.Code(identity.Decision);
            var automatic = identity.Decision is IdentityDecision.Match or IdentityDecision.NoMatch;
            counts.Add($"pair/identity/{system}/{bank}");
            counts.Add("pair/rate/decided/denominator");
            if (automatic)
            {
                counts.Add("pair/rate/decided/numerator");
                var match = identity.Decision == IdentityDecision.Match;
                var rate = match ? "match-agreement" : "no-match-agreement";
                counts.Add($"pair/rate/{rate}/denominator");
                if (match == labels[0]) counts.Add($"pair/rate/{rate}/numerator");
                var rule = CatalogCode(identity.ReasonCodes[0]);
                InitializeMatrix(counts, $"pair/deciding-rule/{rule}");
                counts.Add($"pair/deciding-rule/{rule}/{system}/{bank}");
            }

            foreach (var code in Reasons(hit))
                counts.Add($"pair/reason/{code}/{system}/{bank}");
            foreach (var category in labelled.SelectMany(r => Categories(r.LegacyReason)).Distinct())
                counts.Add($"pair/bank-reason/{category}/{system}");
            foreach (var group in Enum.GetValues<EvidenceGroup>())
            {
                var status = identity.Evidence.TryGetValue(group, out var evidence) ? evidence.Status.ToString() : "NotEvaluated";
                counts.Add($"pair/evidence/{group}/{status}/{bank}");
            }

            var entityRecord = !string.Equals(hit.Profile.RecordType, "Person", StringComparison.OrdinalIgnoreCase);
            var score = ScoringRule.Identity(identity, entityRecord).Total;
            var bin = (10 * decimal.Floor(score / 10)).ToString(CultureInfo.InvariantCulture);
            counts.Add($"pair/score/{bin}/{bank}");
            if (identity.MatchWeight is { } weight)
            {
                var news = input.NewsByProfileId.GetValueOrDefault(candidates.First().ProfileId) ?? [];
                AddWeight(counts, input.Subject, hit, news, date, nameFrequency, parameters, weight, bank);
            }
        }
    }

    // A detail may carry an explanation. Only canonical catalog keys reach the report.
    private static string CatalogCode(string value) => CodeCatalog.Find(value)?.Code ?? "UnknownCode";

    private static IEnumerable<string> Reasons(HitResult hit)
    {
        var evidenceReasons = hit.Identity.Evidence.Values.Select(e => e.Detail).OfType<string>()
            .SelectMany(detail => detail.Split('；')).Select(CodeCatalog.Find)
            .Where(c => c?.Kind == "IDENTITY_REASON").Select(c => c!.Code);
        return hit.Identity.ReasonCodes.Concat(hit.PairReasonCodes)
            .Concat(hit.Conditions.SelectMany(c => c.ReasonCodes)).Concat(hit.Disposition.ReasonCodes)
            .Select(CatalogCode).Concat(evidenceReasons).Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<string> Categories(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return ["blank"];
        return ReasonCategories.Where(c => reason.Contains(c, StringComparison.Ordinal)).DefaultIfEmpty("other");
    }

    private void AddWeight(BankCounts counts, ScreenedSubject subject, HitResult hit, IReadOnlyList<NewsItem> news,
        DateOnly date, NameFrequencyPolicy frequency, FellegiSunterParameters set, MatchWeight weight, string bank)
    {
        // Turning off the cuts can only change a result that one of the two weight rules decided.
        var withoutWeight = hit.Identity.ReasonCodes is [ReasonCodes.FsWeightMatch or ReasonCodes.FsWeightNoMatch, ..]
            ? IdentityDecisionPolicy.Decide(new(subject, hit.Profile, news, date),
                new(frequency, set with { MatchAtOrAbove = null, NoMatchAtOrBelow = null })).Decision
            : hit.Identity.Decision;
        var baseline = EnumCodes.Code(withoutWeight);
        var bin = Math.Floor(weight.Total).ToString("0", CultureInfo.InvariantCulture);
        counts.Add($"pair/weight/{baseline}/{bin}/{bank}");
        void Guard(string label, bool holds) =>
            counts.Add($"pair/weight-guard/{label}/{baseline}/{(holds ? "holds" : "fails")}/{bin}/{bank}");

        foreach (var term in weight.Terms)
        {
            if (!FellegiSunter.AllLevels.Contains(term.Level)) throw new InvalidDataException("Unknown match-weight level.");
            var parts = term.Level.Split(':');
            counts.Add($"pair/weight-term/{parts[0]}/{parts[1]}/{bank}");
        }

        // As in fs-train, force just the numeric cut and ask the actual decision path whether the entire guard holds.
        var low = IdentityDecisionPolicy.Decide(new(subject, hit.Profile, news, date),
            new(frequency, set with { NoMatchAtOrBelow = double.MaxValue, MatchAtOrAbove = null }));
        var high = IdentityDecisionPolicy.Decide(new(subject, hit.Profile, news, date),
            new(frequency, set with { NoMatchAtOrBelow = null, MatchAtOrAbove = double.MinValue }));
        var canReject = low.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch);
        var canMatch = high.ReasonCodes.Contains(ReasonCodes.FsWeightMatch);
        Guard("NO_MATCH", canReject);
        Guard("MATCH", canMatch);
        _curve.Add(withoutWeight, weight.Total, canMatch, canReject, bank == Yes);
    }
}

internal sealed class BankWeightCurve
{
    private readonly Dictionary<(IdentityDecision Decision, int Edge), Bucket> _upper = [];
    private readonly Dictionary<(IdentityDecision Decision, int Edge), Bucket> _lower = [];

    private sealed class Bucket
    {
        public long Concluded;
        public long Opposite;
        public long Blocked;
    }

    internal void Add(IdentityDecision decision, double weight, bool canMatch, bool canReject, bool bankMatch)
    {
        // For a fractional weight, the inclusive upper and lower cuts first reach it at different edges.
        Record(_upper, (decision, checked((int)Math.Floor(weight))), canMatch, !bankMatch);
        Record(_lower, (decision, checked((int)Math.Ceiling(weight))), canReject, bankMatch);
    }

    private static void Record(Dictionary<(IdentityDecision, int), Bucket> changes, (IdentityDecision, int) key, bool allowed, bool opposite)
    {
        if (!changes.TryGetValue(key, out var bucket)) changes[key] = bucket = new Bucket();
        if (allowed)
        {
            bucket.Concluded++;
            if (opposite) bucket.Opposite++;
        }
        else bucket.Blocked++;
    }

    internal void Complete(BankCounts counts)
    {
        if (_upper.Count == 0) return;
        var first = _upper.Keys.Min(k => k.Edge);
        var last = _lower.Keys.Max(k => k.Edge);
        var edges = Enumerable.Range(first, last - first + 1);
        foreach (var decision in Enum.GetValues<IdentityDecision>())
        {
            Write("NO_MATCH", decision, edges, _lower);
            Write("MATCH", decision, edges.Reverse(), _upper);
        }

        void Write(string rule, IdentityDecision decision, IEnumerable<int> thresholds, Dictionary<(IdentityDecision, int), Bucket> changes)
        {
            long concluded = 0, opposite = 0, blocked = 0;
            var prefix = $"pair/weight-curve/{rule}/{EnumCodes.Code(decision)}/";
            foreach (var edge in thresholds)
            {
                if (changes.TryGetValue((decision, edge), out var added))
                {
                    concluded += added.Concluded;
                    opposite += added.Opposite;
                    blocked += added.Blocked;
                }
                var key = prefix + edge.ToString(CultureInfo.InvariantCulture);
                counts.Add(key + "/concluded", concluded);
                counts.Add(key + "/opposite", opposite);
                counts.Add(key + "/blocked", blocked);
            }
        }
    }
}
