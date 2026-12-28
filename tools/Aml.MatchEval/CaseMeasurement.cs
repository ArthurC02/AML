using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private sealed partial class Measurement(Settings settings)
    {
        private readonly Dictionary<string, int> sourceLabels = [], screening = [], causes = [], wrong = [];
        private readonly Dictionary<string, long> matrix = [];
        private readonly Dictionary<string, Table> tables = [];
        private readonly Dictionary<int, int> suppliedCounts = [];
        private readonly CalendarExposure calendar = new(settings.WorldTable);
        private int cases;

        public void Measure(FunnelPopulation original, CancellationToken token)
        {
            var sources = new CaseSources(original, settings, sourceLabels);
            LayerScreen.RunSecond(sources.Prepare(), settings.Config, (q, pairs) => Count(sources, q, pairs), token);
        }

        private void Count(CaseSources sources, FunnelQuery q, IReadOnlyList<LayerPair> pairs)
        {
            cases++;
            var near = pairs.Where(p => p.Rank > 0 && p.Strict is StrictGrade.OneError or StrictGrade.SameReading)
                .OrderByDescending(p => p.Strict).ThenBy(p => p.Rank).ThenBy(p => p.Key, StringComparer.Ordinal).FirstOrDefault()?.Key;
            var rows = pairs.Where(p => p.ExactName || p.Key == near).Select(p =>
                new Row(p, IdentityTruth(q, p.Key), sources[p.Key])).ToArray();
            if (settings.Collect is { } collect)
            {
                if (rows.Length > 0) collect(new(q.Subject, sources.Date, rows.Select(sources.Pair).ToArray(), q.Kind));
                return;
            }
            CountScreening(sources, q, rows);
            if (rows.Length == 0) return;
            if (!settings.Answers) CountCells(rows);
            IEnumerable<string> lists = settings.Answers ? rows.Select(r => r.Source.List).Distinct().Append("overall") : Lists;
            foreach (var list in lists)
                Record(new(sources, q), rows, list);
        }

        private int IdentityTruth(FunnelQuery q, string key)
        {
            if (!q.Own.TryGetValue(key, out var same)) return settings.Source == "world" ? 1 : 3;
            return same switch { true => 0, false => 1, _ => 2 };
        }

        private void CountScreening(CaseSources sources, FunnelQuery q, Row[] rows)
        {
            foreach (var r in rows)
                calendar.Add(q.Subject.DateOfBirth, sources.Profile(r.Route.Key).DatesOfBirth, r.IdentityTruth, sources.Date);
            suppliedCounts[rows.Length] = suppliedCounts.GetValueOrDefault(rows.Length) + 1;
            var reached = rows.Select(r => r.Route.Key).ToHashSet();
            var positives = q.Own.Where(x => x.Value == true && sources[x.Key].Truth == ConditionStatus.Hit).ToArray();
            foreach (var pair in positives) Increment(screening, sources[pair.Key].List + (reached.Contains(pair.Key) ? "/seen-positive-profile" : "/missed-positive-profile"));
            if (positives.Length > 0) Increment(screening, positives.Any(x => reached.Contains(x.Key)) ? "cases/seen-positive" : "cases/missed-all-positive");
            Increment(screening, rows.Length == 0 ? "intake/empty" : "intake/nonempty");
        }

        private void CountCells(Row[] rows)
        {
            foreach (var row in rows)
            {
                string cell = $"today/{row.Source.List}/{row.Identity}/{row.Source.Read}/{row.Assessment}";
                matrix[cell] = matrix.GetValueOrDefault(cell) + 1;
            }
        }

        private sealed record CaseContext(CaseSources Sources, FunnelQuery Query);

        private void Record(CaseContext context, Row[] rows, string list)
        {
            var (sources, q) = context;
            var selected = list == "overall" ? rows : rows.Where(r => r.Source.List == list).ToArray();
            if (selected.Length == 0) return;
            var assessment = selected.Max(r => r.Assessment);
            var truth = selected.Max(r => r.Truth);
            var cause = settings.Answers && assessment == Verdict.Review ? Cause(selected, q, sources) : null;
            foreach (var group in new[] { "all", q.Edge ? "rare" : "ordinary" })
            {
                var key = $"today/{group}/{list}";
                if (!tables.TryGetValue(key, out var table)) tables.Add(key, table = new());
                table.Record(selected, assessment, truth);
                if (cause != null) Increment(causes, $"{group}/{list}/{truth}/{cause}");
            }
            if (settings.Answers && Wrong(assessment, truth))
                Increment(wrong, $"today/{list}/{assessment}/{Repair(selected, truth)}/{q.Kind}");
        }

        private static string Cause(Row[] selected, FunnelQuery q, CaseSources sources)
        {
            if (selected.All(r => r.Identity != IdentityDecision.Review)) return "1-source-unknown";
            var open = selected.Where(r => r.Assessment == Verdict.Review).ToArray();
            if (open.Length > 1) return "2-multiple-open";
            var first = open[0].Route;
            if (first.Identity.Decision == IdentityDecision.Match)
                return "7-other/source-unknown/" + string.Join("+", first.Identity.ReasonCodes.Order(StringComparer.Ordinal));
            return ReviewCause(q.Subject, sources.Profile(first.Key), first, sources.Date);
        }
    }
}
