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
    private const string Yes = "符合";
    private const string No = "未符合";
    private static readonly string[] RateNames = ["decided", "match-agreement", "no-match-agreement"];
    private static readonly string[] ReasonCategories = ["年齡", "出生", "性別", "國籍", "姓名", "證號", "地址", "職業", "已故"];

    private readonly BankWeightCurve _curve = new();

    internal sealed record PairContext(BankCounts Counts, CaseInput Input, DateOnly Date,
        NameFrequencyPolicy NameFrequency, FellegiSunterParameters Parameters);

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
        if (labels.Contains(true)) return true;
        return labels.All(label => label == false) ? false : null;
    }

    internal void Complete(BankCounts counts) => _curve.Complete(counts);

    internal static void Initialize(BankCounts counts)
    {
        InitializeMatrix(counts, "pair/identity");
        foreach (var rate in RateNames)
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

    internal void Add(PairContext context, CaseAnalysis analysis)
    {
        var rows = context.Input.Rows.ToLookup(r => ProfileKey.Of(r.ProfileId));
        foreach (var alert in analysis.Alerts.DistinctBy(a => a.Profile.ProfileKey))
            AddAlert(context, alert, rows[alert.Profile.ProfileKey]);
    }

    private void AddAlert(PairContext context, AlertResult alert, IEnumerable<CandidateRow> candidates)
    {
        var labelled = candidates.Where(r => Labels(r.LegacyDecision).Any(label => label.HasValue)).ToList();
        var labels = labelled.SelectMany(r => Labels(r.LegacyDecision)).OfType<bool>().Distinct().ToArray();
        if (labels.Length != 1)
        {
            context.Counts.Add(labels.Length == 0 ? "pair/unlabelled/missing" : "pair/unlabelled/conflicting");
            return;
        }
        var bank = labels[0] ? Yes : No;
        var system = EnumCodes.Code(alert.Identity.Decision);
        AddDecisionCounts(context.Counts, alert.Identity, labels[0], system, bank);
        AddReasonAndEvidenceCounts(context.Counts, alert, labelled, system, bank);
        var entityRecord = !string.Equals(alert.Profile.RecordType, "Person", StringComparison.OrdinalIgnoreCase);
        var score = ScoringRule.Identity(alert.Identity, entityRecord).Total;
        context.Counts.Add($"pair/score/{(10 * decimal.Floor(score / 10)).ToString(CultureInfo.InvariantCulture)}/{bank}");
        if (alert.Identity.MatchWeight is { } weight)
            AddWeight(context, alert, context.Input.NewsByProfileId.GetValueOrDefault(candidates.First().ProfileId) ?? [], weight, bank);
    }

    private static void AddDecisionCounts(BankCounts counts, IdentityResult identity, bool bankLabel, string system, string bank)
    {
        counts.Add($"pair/identity/{system}/{bank}");
        counts.Add("pair/rate/decided/denominator");
        if (identity.Decision is not (IdentityDecision.Match or IdentityDecision.NoMatch))
            return;
        counts.Add("pair/rate/decided/numerator");
        var match = identity.Decision == IdentityDecision.Match;
        var rate = match ? "match-agreement" : "no-match-agreement";
        counts.Add($"pair/rate/{rate}/denominator");
        if (match == bankLabel) counts.Add($"pair/rate/{rate}/numerator");
        var rule = CatalogCode(identity.ReasonCodes[0]);
        InitializeMatrix(counts, $"pair/deciding-rule/{rule}");
        counts.Add($"pair/deciding-rule/{rule}/{system}/{bank}");
    }

    private static void AddReasonAndEvidenceCounts(BankCounts counts, AlertResult alert, List<CandidateRow> labelled, string system, string bank)
    {
        foreach (var code in Reasons(alert))
            counts.Add($"pair/reason/{code}/{system}/{bank}");
        foreach (var category in labelled.SelectMany(r => Categories(r.LegacyReason)).Distinct())
            counts.Add($"pair/bank-reason/{category}/{system}");
        foreach (var group in Enum.GetValues<EvidenceGroup>())
        {
            var status = alert.Identity.Evidence.TryGetValue(group, out var evidence) ? evidence.Status.ToString() : "NotEvaluated";
            counts.Add($"pair/evidence/{group}/{status}/{bank}");
        }
    }

    private static string CatalogCode(string value) => CodeCatalog.Find(value)?.Code ?? "UnknownCode";

    private static IEnumerable<string> Reasons(AlertResult alert)
    {
        var evidenceReasons = alert.Identity.Evidence.Values.Select(e => e.Detail).OfType<string>()
            .SelectMany(detail => detail.Split('；')).Select(CodeCatalog.Find)
            .Where(c => c?.Kind == "IDENTITY_REASON").Select(c => c!.Code);
        return alert.Identity.ReasonCodes.Concat(alert.PairReasonCodes)
            .Concat(alert.Conditions.SelectMany(c => c.ReasonCodes)).Concat(alert.Disposition.ReasonCodes)
            .Select(CatalogCode).Concat(evidenceReasons).Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<string> Categories(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return ["blank"];
        return ReasonCategories.Where(c => reason.Contains(c, StringComparison.Ordinal)).DefaultIfEmpty("other");
    }

    private void AddWeight(PairContext context, AlertResult alert, IReadOnlyList<NewsItem> news, MatchWeight weight, string bank)
    {
        var withoutWeight = alert.Identity.ReasonCodes is [ReasonCodes.FsWeightMatch or ReasonCodes.FsWeightNoMatch, ..]
            ? IdentityDecisionPolicy.Decide(new(context.Input.Subject, alert.Profile, news, context.Date),
                new(context.NameFrequency, context.Parameters with { MatchAtOrAbove = null, NoMatchAtOrBelow = null })).Decision
            : alert.Identity.Decision;
        var baseline = EnumCodes.Code(withoutWeight);
        var bin = Math.Floor(weight.Total).ToString("0", CultureInfo.InvariantCulture);
        context.Counts.Add($"pair/weight/{baseline}/{bin}/{bank}");
        RecordWeightTerms(context.Counts, weight, bank);
        var low = IdentityDecisionPolicy.Decide(new(context.Input.Subject, alert.Profile, news, context.Date),
            new(context.NameFrequency, context.Parameters with { NoMatchAtOrBelow = double.MaxValue, MatchAtOrAbove = null }));
        var high = IdentityDecisionPolicy.Decide(new(context.Input.Subject, alert.Profile, news, context.Date),
            new(context.NameFrequency, context.Parameters with { NoMatchAtOrBelow = null, MatchAtOrAbove = double.MinValue }));
        var canReject = low.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch);
        var canMatch = high.ReasonCodes.Contains(ReasonCodes.FsWeightMatch);
        context.Counts.Add($"pair/weight-guard/NO_MATCH/{baseline}/{(canReject ? "holds" : "fails")}/{bin}/{bank}");
        context.Counts.Add($"pair/weight-guard/MATCH/{baseline}/{(canMatch ? "holds" : "fails")}/{bin}/{bank}");
        _curve.Add(withoutWeight, weight.Total, canMatch, canReject, bank == Yes);
    }

    private static void RecordWeightTerms(BankCounts counts, MatchWeight weight, string bank)
    {
        foreach (var term in weight.Terms)
        {
            if (!FellegiSunter.AllLevels.Contains(term.Level))
                throw new InvalidDataException("Unknown match-weight level.");
            var parts = term.Level.Split(':');
            counts.Add($"pair/weight-term/{parts[0]}/{parts[1]}/{bank}");
        }
    }
}
