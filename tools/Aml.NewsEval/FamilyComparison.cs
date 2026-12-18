using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Counts = NewsGate.Counts;

// The 407 assignment joins related documents across splits. Score and resample each split separately.
internal sealed class FamilyComparison
{
    private readonly Dictionary<string, string> _assignment;
    private readonly HashSet<string> _seen = [];
    private readonly SortedDictionary<string, Family> _families = new(StringComparer.Ordinal);

    private FamilyComparison(Dictionary<string, string> assignment) => _assignment = assignment;

    private sealed class Family
    {
        internal Counts Before, Now;
        internal int Lost, Fixed, Gained, AddedFalse;
        internal int Changes => Lost + Fixed + Gained + AddedFalse;

        internal Counts Revert(Counts total) => new(total.TP - Now.TP + Before.TP,
            total.FP - Now.FP + Before.FP, total.FN - Now.FN + Before.FN);
    }

    internal static FamilyComparison Load(string train, string split)
    {
        var path = Path.Combine(train, "measurements", "wi07-465", "fam.json");
        using var map = JsonDocument.Parse(File.ReadAllBytes(path));
        var assignment = map.RootElement.GetProperty(split).EnumerateObject()
            .ToDictionary(e => e.Name, e => e.Value.GetString() ?? throw new InvalidDataException());
        var expected = split switch
        {
            "dev" => "c714f487c1656f46718a69b575cd0fc5239d42e4d326f4e983dd26b10f9aa128",
            "dev2" => "0f69eb8f643c70e69f5c82521ad27053cdcb8d3a6954912e5fdb190220a6aaf9",
            _ => throw new InvalidDataException()
        };
        var canonical = string.Join('\n', assignment.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => $"{x.Key}={x.Value}"));
        if (Hash(canonical) != expected) throw new InvalidDataException();
        return new(assignment);
    }

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    internal int DocumentCount => _assignment.Count;
    internal string FamilyOf(string document) => _assignment[Hash(document)[..16]];

    internal void Add(string document, Counts before, Counts now, Counts removed, Counts added)
    {
        var key = Hash(document)[..16];
        if (!_assignment.TryGetValue(key, out var id)) throw new InvalidDataException();
        _seen.Add(key);
        if (!_families.TryGetValue(id, out var f)) _families.Add(id, f = new Family());
        f.Before += before;
        f.Now += now;
        // Net TP/FP deltas would hide a different key replacing one with the same correctness.
        f.Lost += removed.TP;
        f.Fixed += removed.FP;
        f.Gained += added.TP;
        f.AddedFalse += added.FP;
    }

    internal void Report(string split, Counts total)
    {
        var all = _families.Values.ToArray();
        if (!_seen.SetEquals(_assignment.Keys) || all.Length == 0 ||
            all.Aggregate(default(Counts), (sum, f) => sum + f.Now) != total) throw new InvalidDataException();
        var before = all.Aggregate(default(Counts), (sum, f) => sum + f.Before);
        var changed = all.Where(f => f.Changes > 0).OrderByDescending(f => f.Changes).ToArray();
        Console.WriteLine($"{split} pre444 {before}");
        Console.WriteLine($"{split} families={all.Length} changedFamilies={changed.Length} changedKeys={changed.Sum(f => f.Changes)}");
        int rank = 0, erased = 0;
        foreach (var f in changed)
        {
            var reverted = f.Revert(total);
            if (reverted.F1 <= before.F1) erased++;
            Console.WriteLine($"{split} rank={++rank} keys={f.Changes} removedTP={f.Lost} removedFP={f.Fixed} " +
                $"addedTP={f.Gained} addedFP={f.AddedFalse} reverted {reverted}");
        }
        Console.WriteLine($"{split} reversionsAtOrBelowControl={erased} of={changed.Length}");
        var (low, high) = Interval(all);
        Console.WriteLine(FormattableString.Invariant(
            $"{split} paired seed=437 draws={Draws} deltaF1={total.F1 - before.F1:F6} lower95={low:F4} upper95={high:F4}"));
    }

    private const int Draws = 10_000;

    private static (double Low, double High) Interval(Family[] all)
    {
        var random = new FamilyDraws();
        var differences = new double[Draws];
        for (int i = 0; i < Draws; i++)
        {
            Counts before = default, now = default;
            for (int j = 0; j < all.Length; j++)
            {
                var f = all[random.Next(all.Length)];
                before += f.Before;
                now += f.Now;
            }
            differences[i] = now.F1 - before.F1;
        }
        Array.Sort(differences);
        double Quantile(double p)
        {
            double index = p * (Draws - 1);
            int j = (int)index;
            return differences[j] + (index - j) * (differences[j + 1] - differences[j]);
        }
        return (Quantile(.025), Quantile(.975));
    }

    // Reproduce the review's NumPy default_rng(437).integers(n) stream. Fixed PCG64 initial
    // state and increment from bit_generator.state['state'], low 32 bits first.
    private sealed class FamilyDraws
    {
        private static readonly UInt128 Multiplier = UInt128.Parse("47026247687942121848144207491837523525", CultureInfo.InvariantCulture);
        private static readonly UInt128 Increment = UInt128.Parse("330817722349241265564556776287159031719", CultureInfo.InvariantCulture);
        private UInt128 _state = UInt128.Parse("274422651753294722108163516903476811340", CultureInfo.InvariantCulture);
        private uint? _upper;

        private uint Word()
        {
            if (_upper is { } saved)
            {
                _upper = null;
                return saved;
            }
            _state = unchecked(_state * Multiplier + Increment);
            ulong word = BitOperations.RotateRight((ulong)(_state >> 64) ^ (ulong)_state, (int)(_state >> 122));
            _upper = (uint)(word >> 32);
            return (uint)word;
        }

        internal int Next(int size)
        {
            uint n = (uint)size;
            uint threshold = unchecked(0u - n) % n;
            ulong product;
            do { product = (ulong)Word() * n; } while ((uint)product < threshold);
            return (int)(product >> 32);
        }
    }

    internal static void SelfTest()
    {
        var rng = new FamilyDraws();
        if (!Enumerable.Range(0, 12).Select(_ => rng.Next(48)).SequenceEqual([27, 11, 7, 37, 15, 19, 41, 44, 18, 5, 33, 17]))
            throw new InvalidDataException();
        var test = new FamilyComparison(new() { [Hash("a")[..16]] = "1", [Hash("b")[..16]] = "1", [Hash("c")[..16]] = "2" });
        test.Add("a", new(4, 1, 2), new(5, 1, 1), default, new(1, 0, 0));
        test.Add("b", new(3, 0, 1), new(3, 0, 1), new(1, 0, 0), new(1, 0, 0));
        test.Add("c", new(0, 0, 2), new(1, 0, 1), default, new(1, 0, 0));
        var first = test._families["1"];
        if (test._families.Count != 2 || first.Changes != 3 || first.Revert(new(9, 1, 3)) != new Counts(8, 1, 4))
            throw new InvalidDataException();
        var replacement = new Family { Before = new(3, 1, 2), Now = new(2, 2, 3), Lost = 1, AddedFalse = 1 };
        if (replacement.Revert(new(7, 5, 4)) != new Counts(8, 4, 3) || replacement.Changes != 2 ||
            Math.Abs(Interval([replacement]).High + (6.0 / 9 - 4.0 / 9)) > 1e-12)
            throw new InvalidDataException();
        var (low, high) = Interval([first, test._families["2"],
            new() { Before = new(3, 2, 2), Now = new(3, 2, 2) }, new() { Before = new(2, 1, 0), Now = new(2, 1, 0) }]);
        if (low != 0 || Math.Abs(high - .256578947368421) > 1e-10) throw new InvalidDataException();
    }
}
