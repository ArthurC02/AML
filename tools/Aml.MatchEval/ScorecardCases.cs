using System.Text.Json;
using Aml.Core.Scoring;
using Aml.Core.Shared;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private sealed record CardRow(string[] Levels, string Strict, string Direct, string Today, string NoMatch,
        double Posterior, bool LowerEligible, bool MediumSupport, string[] MediumFields, string Cause, int IdentityTruth)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ApprovalRow? Approval { get; init; }
    }

    private sealed record CardPattern(string List, string Truth, string Kind, double[] Mass, CardRow[] Rows, int Count = 1);

    private static object ScorecardCases(List<BankTrial> testPool, List<BankTrial>? natural, BankFit fit, SharpRates rates, bool approval)
    {
        var predict = PrepareCorrectedSharp(rates);
        var scenarios = BankShares.ToDictionary(share => Key(share) + "/" + Key(share),
            share => Export(Mix(testPool, share), share), StringComparer.Ordinal);
        if (natural != null) scenarios.Add("natural/0.05", Export(natural, .05));
        return new { fit = new { fit.Prior }, rates, scenarios };

        object Export(List<BankTrial> cases, double share)
        {
            var patterns = new Dictionary<string, CardPattern>(StringComparer.Ordinal);
            var calibration = new List<(double Probability, bool Same)>();
            var proposed = new SortedDictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
            foreach (var trial in cases)
            {
                var scored = predict(trial, fit, share);
                var rows = trial.Case.Rows.Select((c, i) =>
                {
                    var product = c.Product ?? throw new InvalidDataException("Case lacks product evidence.");
                    string[] levels = [.. c.Fields, ScoreNameLevel(c)];
                    var medium = product.MediumFields;
                    if (product.ContextDocument && levels[3] == "agree")
                        medium = [.. medium, "ContextDocument"];
                    string current = c.Row.Route.Today;
                    double posterior = scored.Prediction.Probabilities[i];
                    bool lower = scored.Lower[i];
                    if (c.SinglePattern.GetValueOrDefault("calendar-11", current) == "REVIEW" && lower && c.Row.Score.Truth < 2)
                        calibration.Add((posterior, c.Row.Score.Truth == 0));
                    RecordProposals(proposed, levels, product.ProposalItems);
                    return new CardRow(levels, c.Row.Route.Strict.ToString(), current, Assess(c, current).ToString(), Assess(c, "NO_MATCH").ToString(),
                        posterior, lower, medium.Length != 0, medium, c.Cause, c.Row.Score.Truth)
                    { Approval = approval ? ApprovalDetails(product, levels, current) : null };
                }).ToArray();
                var pattern = new CardPattern(trial.List, trial.Case.Rows.Max(Truth).ToString(), trial.Case.Kind, BankMass(trial, fit, share), rows);
                string key = JsonSerializer.Serialize(pattern);
                if (patterns.TryGetValue(key, out var previous)) patterns[key] = previous with { Count = previous.Count + 1 };
                else patterns.Add(key, pattern);
            }
            var bins = Enumerable.Range(1, BankEdges.Length - 1).Where(i => BankEdges[i] <= LowerCuts.Max()).Select(i =>
            {
                double from = BankEdges[i - 1], to = BankEdges[i];
                var bin = Interval(calibration.Where(x => x.Probability >= from && x.Probability < to));
                return new { from, to, bin.Count, bin.Same, bin.Predicted, bin.Observed };
            }).ToArray();
            return new { cases = cases.Count, patterns = patterns.Values.ToArray(), bins, proposalItems = proposed };
        }
    }

    private static void RecordProposals(SortedDictionary<string, Dictionary<string, int>> byLevel, string[] levels, IReadOnlyList<ScoreItem> items)
    {
        // The 095 'other' level contains all direct product groups outside the named fields.
        static int Field(string group) => group switch
        {
            nameof(EvidenceGroup.Name) => 9,
            nameof(EvidenceGroup.DateOfBirth) => 0,
            nameof(EvidenceGroup.Gender) => 1,
            nameof(EvidenceGroup.Nationality) => 2,
            nameof(EvidenceGroup.Document) => 3,
            nameof(EvidenceGroup.Address) => 4,
            nameof(EvidenceGroup.Employment) => 5,
            _ => 6
        };
        for (int i = 0; i < levels.Length; i++)
        {
            var key = (i == 9 ? "name" : BankFields[i]) + "=" + levels[i];
            if (!byLevel.TryGetValue(key, out var counts)) byLevel.Add(key, counts = new(StringComparer.Ordinal));
            bool any = false;
            foreach (var item in items)
                if (Field(item.Of) == i)
                {
                    Increment(counts, FormattableString.Invariant($"{item.Of}/{item.Code}/{item.Points}/{item.Source}"));
                    any = true;
                }
            if (!any) Increment(counts, "none");
        }
    }
}
