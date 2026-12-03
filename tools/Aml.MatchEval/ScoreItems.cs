using Aml.Core.Identity;
using Aml.Core.Scoring;
using Aml.Core.Shared;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static readonly ScoringPolicy ItemPolicy = ScoringPolicy.Proposed with { Version = "score-items-095" };
    private sealed record SupportItem(string Code, EvidenceGroup Group, decimal Points, bool AboveLow);
    private sealed record ScoreProduct(SupportItem[] Support, bool Held, bool NativeConflict)
    {
        public IReadOnlyList<ScoreItem> ProposalItems { get; init; } = [];
        public string[] MediumFields { get; init; } = [];
        public ApprovalPairEvidence? Approval { get; init; }
        public ApprovalDate? ContextBirthYear { get; init; }
        public bool ContextBirth { get; init; }
        public bool ContextDocument { get; init; }
    }

    private static ScoreProduct ProductItems(IdentityResult identity, bool entityRecord = false, SourceKind text = SourceKind.AllowlistedNews, ApprovalPairEvidence? approval = null)
    {
        var score = ScoringRule.Identity(identity, entityRecord, ItemPolicy, text: text);
        var support = score.Items.Where(i => i.Points > 0).Select(i =>
        {
            var group = Enum.Parse<EvidenceGroup>(i.Of);
            return new SupportItem(i.Code, group, i.Points, identity.Evidence[group].Strength > Strength.Low);
        }).ToArray();
        return new(support, identity.HardConflict != null || entityRecord,
            NativeNames.In(identity.Evidence.GetValueOrDefault(EvidenceGroup.Name)))
        {
            Approval = approval == null ? null : approval with
            {
                Applied = score.Applied,
                Support = score.Items.Where(i => i.Points > 0).Select(item => new ApprovalSupport(item.Code, item.Of,
                    identity.Evidence[Enum.Parse<EvidenceGroup>(item.Of)].Strength.ToString(), item.Points, item.Source.ToString())).ToArray()
            },
            ProposalItems = score.Items,
            MediumFields = identity.Evidence.Values.Where(e => e.IsSupport && e.Strength >= Strength.Medium)
                .Select(e => e.Group.ToString()).Order(StringComparer.Ordinal).ToArray()
        };
    }

    private static string ScoreNameLevel(Candidate c) =>
        c.Product?.NativeConflict == true ? "NativeConflict" : c.Row.Route.Strict.ToString();

    private sealed record ItemWeight(string Field, string Level, int Same, int Different,
        double SameRate, double DifferentRate, double RawRatio, double EffectiveRatio, decimal MeasuredPoints, decimal Points);
    private sealed record PointsFit(double DayRatio, Dictionary<(int Field, string Level), ItemWeight> Weights,
        Dictionary<string, double>[] Ratios);

    // Fields are in SharpSample order. Keep levels distinct so no weak level borrows a stronger level's points.
    private static PointsFit FitPoints(SharpRates rates)
    {
        var ratios = Lookup(rates.Independent);
        var dayRatio = ratios[0].GetValueOrDefault("day-agree", 1);
        if (dayRatio <= 1) throw new InvalidDataException("No informative full-date agreement for the +25 anchor.");
        var weights = new Dictionary<(int, string), ItemWeight>();
        for (int field = 0; field < rates.Independent.Length; field++)
        {
            var possible = field switch
            {
                0 => new[] { "partial-gap-1", "partial-gap-2" },
                1 or 2 or 3 or 7 or 8 => ["different"],
                4 or 5 => rates.Independent[field].Raw.Keys.Where(Difference).Order(StringComparer.Ordinal).ToArray(),
                9 => ["OneError", "SameReading", "NativeConflict"],
                _ => []
            };
            foreach (var level in possible)
            {
                var f = rates.Independent[field];
                var observed = f.Groups.SingleOrDefault(g => g.Levels.Contains(level));
                double ratio = observed?.Ratio ?? 1;
                decimal measured = ratio < 1 ? 5 * (decimal)Math.Round((double)ItemPolicy.DobDay * Math.Log(ratio) /
                    (5 * Math.Log(dayRatio)), MidpointRounding.AwayFromZero) : 0;
                decimal points = ratio >= 1 ? 0 : field == 3 ? ItemPolicy.DocumentConflict :
                    level == "NativeConflict" ? ItemPolicy.NativeNameConflict : measured;
                weights.Add((field, level), new(field == 9 ? "name" : BankFields[field], level, observed?.Same ?? 0,
                    observed?.Different ?? 0, observed?.SameRate ?? 0, observed?.DifferentRate ?? 0,
                    observed == null ? 1 : observed.SameRate / observed.DifferentRate, ratio, measured, points));
            }
        }
        return new(dayRatio, weights, ratios);
    }

    private sealed record PairPoints(decimal Total, string[] Negative, string Combination, bool StrongSingle, bool AboveLow, bool Held);
    private sealed record SignedItem(string Fact, string Code, decimal Points, double LogMagnitude, bool AboveLow);

    private static PairPoints SumItems(List<SignedItem> items, bool held)
    {
        // An unmeasured support keeps its proposed weight on its own. Ties favour support.
        var kept = items.GroupBy(i => i.Fact).Select(g => g.OrderByDescending(i => i.LogMagnitude)
            .ThenByDescending(i => i.Points).ThenBy(i => i.Code, StringComparer.Ordinal).First()).ToArray();
        var negative = kept.Where(i => i.Points < 0).Select(i => i.Code).Order(StringComparer.Ordinal).ToArray();
        var combination = string.Join("+", negative.Concat(kept.Where(i => i.Points > 0).Select(i => i.Code).Order(StringComparer.Ordinal)));
        return new(kept.Sum(i => i.Points), negative, combination, kept.Any(i => i.Points <= -40), kept.Any(i => i.AboveLow), held);
    }

    private static PairPoints ScorePair(Candidate c, PointsFit fit)
    {
        var product = c.Product ?? throw new InvalidDataException("Score-item candidate lacks product evidence.");
        string[] levels = [.. c.Fields, ScoreNameLevel(c)];
        var items = new List<SignedItem>();
        var retained = Underlying(levels, fit.Ratios);
        foreach (int field in new[] { 0, 1, 2, 3, 4, 5, 7, 8, 9 })
        {
            if (!fit.Weights.TryGetValue((field, levels[field]), out var weight) || weight.Points >= 0) continue;
            if (field is 0 or 7 && retained[0] != BankFields[field] + "/" + levels[field] ||
                field is 1 or 8 && retained[1] != BankFields[field] + "/" + levels[field]) continue;
            var fact = field switch { 0 or 7 => "birth", 1 or 8 => "gender", _ => weight.Field };
            items.Add(new(fact, weight.Field + "=" + weight.Level, weight.Points, Math.Abs(Math.Log(weight.EffectiveRatio)), false));
        }
        var supports = product.Support.ToList();
        // The context can supply a comparable historical document or year absent from the product record.
        if (product.ContextDocument && levels[3] == "agree" && !supports.Any(i => i.Group == EvidenceGroup.Document))
            supports.Add(new("document-agree", EvidenceGroup.Document, ItemPolicy.Document, true));
        if (product.ContextBirth && !supports.Any(i => i.Group == EvidenceGroup.DateOfBirth))
        {
            if (levels[0] == "year-agree")
                supports.Add(new("birth-year-agree", EvidenceGroup.DateOfBirth, ItemPolicy.DobYear, false));
            if (levels[0] is "partial-gap-1" or "partial-gap-2")
                supports.Add(new(ReasonCodes.DobAgreesWithinTolerance, EvidenceGroup.DateOfBirth, ItemPolicy.DobWithinTolerance, false));
        }
        foreach (var s in supports)
        {
            var fact = s.Group switch
            {
                EvidenceGroup.DateOfBirth or EvidenceGroup.StatedBirthDate or EvidenceGroup.StatedAge => "birth",
                EvidenceGroup.Document => "document",
                EvidenceGroup.Address => "address",
                EvidenceGroup.Employment => "work",
                _ => s.Group.ToString()
            };
            // A proposal can support a tolerated year gap. Its measured level supports that interpretation
            // only with a positive log ratio; an informative contrary reading then wins the same fact.
            var level = s.Group == EvidenceGroup.StatedBirthDate
                ? (s.AboveLow ? "month-agree" : "year-agree") : levels[0];
            double magnitude = fact == "birth" ? Math.Max(0, Math.Log(fit.Ratios[0].GetValueOrDefault(level, 1))) :
                (double)s.Points / (double)ItemPolicy.DobDay * Math.Log(fit.DayRatio);
            items.Add(new(fact, s.Code, s.Points, magnitude, s.AboveLow));
        }
        var result = SumItems(items, product.Held);
        if (result.Total < 0 && (c.Agrees && !product.NativeConflict || result.Negative.Length == 0))
            throw new InvalidDataException("All-agree evidence entered a negative band.");
        return result;
    }
}
