using System.Text.Json.Nodes;

namespace Aml.MatchEval;

internal static class World
{
    private const int FixedSeed = 20261202;
    internal sealed record Plan(string Kind, bool Edge, string List);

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
        var c = p.Edge ? WorldEdge.Generate(new(p.Kind, p.List, table, population), rng) : WorldOrdinary.Generate(new(p.Kind, p.List, table, population), rng);
        if (p.Edge && population != null) c = WorldOrdinary.DropEdgeFields(c, new(p.List, table), rng);
        if (c.Truth.Length == 0 || c.Profiles.Length != c.Truth.Length)
            throw new InvalidDataException("World case needs one truth per profile.");
        return c;
    }

    internal static void SelfCheck(int tailSurnames)
    {
        var table = WorldComposition.Load(null);
        var first = new Random(FixedSeed);
        var second = new Random(FixedSeed);
        var a = Schedule(table, 10000, 0.05m, first);
        var b = Schedule(table, 10000, 0.05m, second);
        CheckSchedule(a, b);
        WorldOrdinary.CheckUnknownScenario(table);
        var population = new PopulationWorld.Sampler(table, tailSurnames);
        var plans = a.DistinctBy(p => (p.Kind, p.Edge));
        foreach (var (sampler, p) in new PopulationWorld.Sampler?[] { population, null }.SelectMany(s => plans.Select(p => (s, p))))
        {
            var one = WorldExport.Files(Generate(p, first, table, sampler), p.List);
            var two = WorldExport.Files(Generate(p, second, table, sampler), p.List);
            if (!one.SequenceEqual(two)) throw new InvalidDataException("World not reproducible.");
        }
    }

    private static void CheckSchedule(Plan[] a, Plan[] b)
    {
        var edges = a.Where(p => p.Edge).GroupBy(p => p.Kind).ToArray();
        var composition = string.Join('\n', a.GroupBy(p => p.Kind).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{g.Key}={g.Count()}")));
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(composition)));
        if (digest != "2D1512998ED63279226E622BE77800980A5D6F14FF45FF6B6FA97422E40FA8AB") throw new InvalidDataException("Default kind counts differ from the published table.");
        if (!a.SequenceEqual(b) || edges.Length < 30 || edges.Sum(g => g.Count()) != 500 || edges.Any(g => g.Count() > 40))
            throw new InvalidDataException("World composition selfcheck failed.");
    }
}
