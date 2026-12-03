using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal static class World
{
    private const int FixedSeed = 20261202;
    internal sealed record Plan(string Kind, bool Edge, string List);
    private sealed record Result(Plan Plan, Observation[] Pairs, string? Finding);

    internal static Plan[] Schedule(JsonObject table, int count, decimal edge, Random rng)
    {
        int unusual = (int)Math.Round(count * edge, MidpointRounding.AwayFromZero);
        var kinds = WorldComposition.Allocate(count - unusual, table["ordinary"]!.AsObject()).Select(k => (kind: k, edge: false))
            .Concat(WorldComposition.Allocate(unusual, table["edge"]!.AsObject()).Select(k => (kind: k, edge: true))).ToArray();
        var lists = WorldComposition.Allocate(count, table["lists"]!.AsObject());
        rng.Shuffle(kinds);
        rng.Shuffle(lists);
        return kinds.Select((k, i) => new Plan(k.kind, k.edge, lists[i])).ToArray();
    }

    internal static WorldCase Generate(Plan p, Random rng, JsonObject table, PopulationWorld.Sampler? population = null)
    {
        var c = p.Edge ? WorldEdge.Generate(p.Kind, p.List, rng, table, population) : WorldOrdinary.Generate(p.Kind, p.List, rng, table, population);
        if (p.Edge && population != null) c = WorldOrdinary.DropEdgeFields(c, p.List, table, rng);
        if (c.Truth.Length == 0 || c.Profiles.Length != c.Truth.Length)
            throw new InvalidDataException("World case needs one truth per profile.");
        return c;
    }

    internal static async Task<object> RunAsync(IReadOnlyDictionary<string, string> options, CancellationToken token)
    {
        var seed = int.Parse(options.GetValueOrDefault("seed", FixedSeed.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
        var count = int.Parse(options.GetValueOrDefault("cases", "10000"), CultureInfo.InvariantCulture);
        var edge = decimal.Parse(options.GetValueOrDefault("edge", "0.05"), CultureInfo.InvariantCulture);
        if (count <= 0 || edge is < 0 or > 1) throw new FormatException("Invalid composition.");
        var table = WorldComposition.Load(options.GetValueOrDefault("table"));
        var rng = new Random(seed);
        var plans = Schedule(table, count, edge, rng);
        var dump = options.GetValueOrDefault("dump");
        if (dump != null)
        {
            var dir = new DirectoryInfo(dump);
            for (var parent = dir; parent != null; parent = parent.Parent)
                if (File.Exists(Path.Combine(parent.FullName, ".git")) || Directory.Exists(Path.Combine(parent.FullName, ".git")) ||
                    parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Unsafe dump location.");
            if (dir.Exists && dir.EnumerateFileSystemInfos().Any()) throw new IOException("Dump directory must be empty.");
            dir.Create();
        }
        var rows = new List<Result>(count);
        using var worker = new WorldWorker();
        for (var i = 0; i < plans.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var plan = plans[i];
            WorldCase c;
            Dictionary<string, string> files;
            try
            {
                c = Generate(plan, rng, table);
                files = WorldExport.Files(c, plan.List);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                rows.Add(new(plan, [], "generationError"));
                continue;
            }
            if (dump != null)
            {
                var folder = Directory.CreateDirectory(Path.Combine(dump, (i + 1).ToString("D6", CultureInfo.InvariantCulture)));
                foreach (var (name, contents) in files) File.WriteAllText(Path.Combine(folder.FullName, name), contents);
                File.WriteAllText(Path.Combine(folder.FullName, "world.json"), JsonSerializer.Serialize(new { plan.Kind, plan.List, plan.Edge, c.Truth }));
            }
            try
            {
                var pairs = await worker.EvaluateAsync(files, token);
                if (pairs.Length != c.Truth.Length) throw new InvalidDataException("Missing product outcome.");
                rows.Add(new(plan, pairs.Select((x, n) => x with { Same = c.Truth[n] }).ToArray(), null));
            }
            catch (Exception ex) when (ex is TimeoutException or InvalidDataException or IOException or JsonException)
            {
                rows.Add(new(plan, [], ex is TimeoutException ? "over5Seconds" : "error"));
            }
        }

        static object Summary(IEnumerable<Result> group)
        {
            var cases = group.ToArray();
            var pairs = cases.SelectMany(c => c.Pairs).ToArray();
            var undecidable = pairs.Where(p => !p.Same.HasValue).ToArray();
            return new
            {
                cases = cases.Length,
                failedCases = cases.Count(c => c.Finding != null),
                undecidable = new
                {
                    pairs = undecidable.Length,
                    review = undecidable.Count(p => p.Decision == "REVIEW"),
                    match = undecidable.Count(p => p.Decision == "MATCH"),
                    noMatch = undecidable.Count(p => p.Decision == "NO_MATCH")
                },
                measurement = Metrics.Summarize(pairs)
            };
        }
        static object Kinds(IEnumerable<Result> group) => group.GroupBy(c => c.Plan.Kind).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new { kind = g.Key, result = Summary(g) }).ToArray();
        return new
        {
            seed,
            total = Summary(rows),
            ordinaryTotal = Summary(rows.Where(c => !c.Plan.Edge)),
            edgeTotal = Summary(rows.Where(c => c.Plan.Edge)),
            ordinary = Kinds(rows.Where(c => !c.Plan.Edge)),
            edgeKinds = Kinds(rows.Where(c => c.Plan.Edge)),
            lists = rows.GroupBy(c => c.Plan.List).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new { list = g.Key, result = Summary(g) }).ToArray(),
            findings = rows.Where(c => c.Finding != null).GroupBy(c => (c.Plan.Kind, c.Finding)).OrderBy(g => g.Key.Kind, StringComparer.Ordinal)
                .ThenBy(g => g.Key.Finding, StringComparer.Ordinal).Select(g => new { g.Key.Kind, g.Key.Finding, count = g.Count() }).ToArray()
        };
    }

    internal static async Task SelfCheckAsync(CancellationToken token)
    {
        var table = WorldComposition.Load(null);
        var first = new Random(FixedSeed);
        var second = new Random(FixedSeed);
        var a = Schedule(table, 10000, 0.05m, first);
        var b = Schedule(table, 10000, 0.05m, second);
        var edges = a.Where(p => p.Edge).GroupBy(p => p.Kind).ToArray();
        var composition = string.Join('\n', a.GroupBy(p => p.Kind).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => FormattableString.Invariant($"{g.Key}={g.Count()}")));
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(composition)));
        if (digest != "2D1512998ED63279226E622BE77800980A5D6F14FF45FF6B6FA97422E40FA8AB") throw new InvalidDataException("Default kind counts differ from the published table.");
        if (!a.SequenceEqual(b) || edges.Length < 30 || edges.Sum(g => g.Count()) != 500 || edges.Any(g => g.Count() > 40))
            throw new InvalidDataException("World composition selfcheck failed.");
        foreach (var p in a.DistinctBy(p => (p.Kind, p.Edge)))
        {
            var one = WorldExport.Files(Generate(p, first, table), p.List);
            var two = WorldExport.Files(Generate(p, second, table), p.List);
            if (!one.SequenceEqual(two)) throw new InvalidDataException("World not reproducible.");
        }
        var options = new Dictionary<string, string> { ["cases"] = "100", ["edge"] = "0.39" };
        var run = JsonSerializer.Serialize(await RunAsync(options, token));
        if (run != JsonSerializer.Serialize(await RunAsync(options, token)))
            throw new InvalidDataException("World report changed for the same seed.");
    }
}
