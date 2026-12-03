using System.Text.Json;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static readonly string[] PointScopes = ["Sanction", "Other", "overall"];
    private static readonly bool[] GuardedFirst = [true, false];
    private static readonly bool[] StandardFirst = [false, true];
    private sealed record PointBand(int Threshold, bool TwoOrStrong, bool NoAboveLow, bool StrictSanction)
    {
        public string Key => $"T{Threshold}/two-{TwoOrStrong}/low-{NoAboveLow}/sanction-{StrictSanction}";
        public bool Reject(PairPoints p, bool sanction) => !p.Held && p.Negative.Length > 0 &&
            p.Total <= Threshold - (sanction && StrictSanction ? 10 : 0) &&
            (!TwoOrStrong || p.Negative.Length >= 2 || p.StrongSingle) && (!NoAboveLow || !p.AboveLow);
    }

    private sealed record PointSelection(PointBand Band, string[] Allowed);
    private static void CheckPointBands()
    {
        var guarded = new PointBand(-25, true, true, true);
        var plain = new PointBand(-25, false, false, false);
        var two = new PairPoints(-25, ["a", "b"], "a+b", false, false, false);
        var single = two with { Negative = ["a"], Combination = "a" };
        if (!guarded.Reject(two, false) || guarded.Reject(two, true) || !guarded.Reject(two with { Total = -35 }, true)
            || guarded.Reject(single, false) || !guarded.Reject(single with { Total = -40, StrongSingle = true }, false)
            || guarded.Reject(two with { AboveLow = true }, false) || !plain.Reject(single with { AboveLow = true }, false)
            || plain.Reject(two with { Held = true }, false) || plain.Reject(two with { Total = 0, Negative = [] }, false))
            throw new InvalidDataException("Score-item threshold, guard or direct-evidence hold changed.");
        var counts = new PointCounts();
        for (int i = 0; i < 150; i++) counts.Count(Verdict.NoHit);
        if (counts.InBound("Sanction/a") || !counts.InBound("Other/a"))
            throw new InvalidDataException("The two error ceilings must apply to disjoint Case strata.");
        var mixed = new PointCase("Other", Verdict.NoHit, Verdict.Review, Verdict.Review, [two, single], true);
        if (mixed.Combination(guarded) != null || mixed.Combination(plain) != "Other/a|a+b" ||
            (mixed with { CanClose = false }).Combination(plain) != null)
            throw new InvalidDataException("Every open assessment must close before scoring closes its Case.");
        var age = new SignedItem("birth", "role-age=different", -30, 4, false);
        var date = new SignedItem("birth", "date-agree", 15, 3, true);
        var other = new SignedItem("address", "address-agree", 5, 1, false);
        var adverse = SumItems([age, date, other], false);
        var supportive = SumItems([age, date with { LogMagnitude = 5 }, other], false);
        var tolerance = SumItems([new("birth", "within-tolerance", 8, 0, false),
            new("birth", "partial-gap-1", -10, 1, false)], false);
        if (adverse.Total != -25 || adverse.AboveLow || supportive.Total != 20 || !supportive.AboveLow ||
            supportive.Negative.Length != 0 || tolerance.Total != -10)
            throw new InvalidDataException("A birth or age fact can affect the score and support guard only once.");
    }

    private sealed record PointCase(string Scope, Verdict Truth, Verdict Today, Verdict Probability, PairPoints[] Open, bool CanClose)
    {
        public string? Combination(PointBand band) => CanClose && Open.All(p => band.Reject(p, Scope == "Sanction"))
            ? Scope + "/" + string.Join("|", Open.Select(p => p.Combination).Order(StringComparer.Ordinal)) : null;
    }

    private sealed class PointCounts
    {
        public int Right { get; private set; }
        public int Wrong { get; private set; }
        public int Unknown { get; private set; }
        public double? Upper95 => Right + Wrong == 0 ? null : FunnelCuts.ErrorUpper95(Wrong, Right + Wrong);
        public void Count(Verdict truth)
        {
            if (truth == Verdict.NoHit) Right++;
            else if (truth == Verdict.Hit) Wrong++;
            else Unknown++;
        }
        public bool InBound(string key) => Upper95 is { } upper && upper <= (key.StartsWith("Sanction/", StringComparison.Ordinal) ? .01 : .02);
    }

    private sealed record PointOutcomesByScope(int Cases, int Review, int RightNoHit, int WrongNoHit, double? WrongNoHitUpper95,
        int UnknownNoHit, int RightHit, int WrongHit, int UnknownHit);

    private static Dictionary<string, PointOutcomesByScope> PointOutcomes(PointCase[] cases, Func<PointCase, Verdict> outcome)
    {
        return PointScopes.ToDictionary(scope => scope, scope =>
        {
            var rows = cases.Where(c => c.Scope == scope || scope == "overall").Select(c => (c.Truth, Outcome: outcome(c))).ToArray();
            var no = new PointCounts();
            foreach (var row in rows.Where(r => r.Outcome == Verdict.NoHit)) no.Count(row.Truth);
            return new PointOutcomesByScope(rows.Length, rows.Count(r => r.Outcome == Verdict.Review), no.Right, no.Wrong, no.Upper95,
                no.Unknown, rows.Count(r => r.Outcome == Verdict.Hit && r.Truth == Verdict.Hit),
                rows.Count(r => r.Outcome == Verdict.Hit && r.Truth == Verdict.NoHit),
                rows.Count(r => r.Outcome == Verdict.Hit && r.Truth == Verdict.Review));
        });
    }

    private static object ScoreItemsTables(List<BankTrial> trials, BankFit fit, double share, Dictionary<string, double>? custom,
        SharpRates rates, JsonElement? frozenSelection)
    {
        var weights = FitPoints(rates);
        var predict = PrepareCorrectedSharp(rates);
        var cases = trials.Select(trial =>
        {
            var scored = predict(trial, fit, custom?.GetValueOrDefault(trial.List, share) ?? share);
            var candidates = trial.Case.Rows;
            var today = candidates.Select(c => Assess(c, c.Row.Route.Today)).ToArray();
            var open = candidates.Where((c, i) => today[i] == Verdict.Review).ToArray();
            var probability = candidates.Select((c, i) => Assess(c, c.Row.Route.Today == "REVIEW" &&
                scored.Prediction.Probabilities[i] < .01 && scored.Lower[i] ? "NO_MATCH" : c.Row.Route.Today)).Max();
            return new PointCase(trial.List == "Sanction" ? "Sanction" : "Other", candidates.Max(Truth), today.Max(), probability,
                open.Select(c => ScorePair(c, weights)).ToArray(), today.Max() == Verdict.Review && open.All(c => c.Row.Route.Today == "REVIEW"));
        }).ToArray();
        // Order breaks coverage ties in favour of the proposed threshold, then the guarded variants.
        var bands = (from threshold in new[] { (int)ItemPolicy.NoMatch, -20, -30 }
                     from two in GuardedFirst
                     from low in GuardedFirst
                     from strict in StandardFirst
                     select new PointBand(threshold, two, low, strict)).ToArray();
        Dictionary<string, Dictionary<string, PointCounts>> combinations = [];
        Dictionary<string, object> arms = new()
        {
            ["today"] = PointOutcomes(cases, c => c.Today),
            ["probability"] = PointOutcomes(cases, c => c.Probability)
        };
        foreach (var band in bands)
        {
            var groups = new Dictionary<string, PointCounts>();
            arms[band.Key] = PointOutcomes(cases, c => c.Combination(band) != null ? Verdict.NoHit : c.Today);
            foreach (var c in cases)
                if (c.Combination(band) is { } key) Bucket(groups, key).Count(c.Truth);
            combinations.Add(band.Key, groups);
        }
        PointSelection selection;
        if (frozenSelection is { } frozen)
            selection = frozen.Deserialize<PointSelection>(BankJson) ?? throw new InvalidDataException("Missing regression item selection.");
        else
        {
            var best = bands.MaxBy(b => combinations[b.Key].Where(p => p.Value.InBound(p.Key)).Sum(p => p.Value.Right + p.Value.Wrong))!;
            selection = new(best, combinations[best.Key].Where(p => p.Value.InBound(p.Key)).Select(p => p.Key).Order(StringComparer.Ordinal).ToArray());
        }
        var allowed = selection.Allowed.ToHashSet(StringComparer.Ordinal);
        bool Released(PointCase c) => c.Combination(selection.Band) is { } key && allowed.Contains(key);
        arms["recommended"] = PointOutcomes(cases, c => Released(c) ? Verdict.NoHit : c.Today);
        var chosen = combinations[selection.Band.Key];
        var itemParticipation = new Dictionary<string, PointCounts>();
        var recommendedItems = new Dictionary<string, PointCounts>();
        foreach (var c in cases)
        {
            if (c.Combination(selection.Band) is not { } key) continue;
            foreach (var item in c.Open.SelectMany(p => p.Negative).Distinct(StringComparer.Ordinal))
            {
                Bucket(itemParticipation, item).Count(c.Truth);
                if (allowed.Contains(key)) Bucket(recommendedItems, item).Count(c.Truth);
            }
        }
        var overlap = cases.Where(c => c.Today == Verdict.Review).GroupBy(c => c.Scope).ToDictionary(g => g.Key, g => new
        {
            probabilityOnly = g.Count(c => c.Probability == Verdict.NoHit && !Released(c)),
            pointsOnly = g.Count(c => c.Probability != Verdict.NoHit && Released(c)),
            both = g.Count(c => c.Probability == Verdict.NoHit && Released(c)),
            probabilityOnlyAtRawBand = g.Count(c => c.Probability == Verdict.NoHit && c.Combination(selection.Band) == null),
            pointsOnlyAtRawBand = g.Count(c => c.Probability != Verdict.NoHit && c.Combination(selection.Band) != null),
            bothAtRawBand = g.Count(c => c.Probability == Verdict.NoHit && c.Combination(selection.Band) != null),
            withheldCases = g.Count(c => c.Combination(selection.Band) != null && !Released(c))
        });
        return new
        {
            selection,
            weights.DayRatio,
            items = weights.Weights.Values.ToArray(),
            arms,
            combinations = chosen.ToDictionary(p => p.Key, p => new { counts = p.Value, released = allowed.Contains(p.Key), inBoundOnThisSet = p.Value.InBound(p.Key) }),
            itemParticipation,
            recommendedItems,
            overlap
        };
    }
}
