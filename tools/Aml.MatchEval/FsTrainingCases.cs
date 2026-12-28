using System.Globalization;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;

namespace Aml.MatchEval;

internal sealed record FsCase(ScreenedSubject Subject, DateOnly Date, IReadOnlyList<FsPair> Pairs, string Kind = "")
{
    internal bool IsHit => Pairs.Any(p => p.IdentityTruth == 0 && p.SourceTruth == ConditionStatus.Hit);
}

internal sealed record FsPair(SourceProfile Profile, IReadOnlyList<NewsItem> News, IdentityResult Identity,
    int IdentityTruth, string List, ConditionStatus SourceRead, ConditionStatus SourceTruth, StrictGrade Strict);

internal static class FsTrainingCases
{
    internal static IReadOnlyList<FsCase> SingleList(IReadOnlyList<FsCase> sample, int seed)
    {
        var rng = new Random(seed ^ 0x9032);
        List<FsCase> chosen = [];
        foreach (var customer in sample.OrderBy(_ => rng.Next()))
        {
            var lists = customer.Pairs.Select(p => p.List).Distinct().Order(StringComparer.Ordinal).ToArray();
            if (lists.Length == 0) continue;
            var list = lists[rng.Next(lists.Length)];
            chosen.Add(customer with { Pairs = customer.Pairs.Where(p => p.List == list).ToArray() });
        }
        return chosen;
    }

    internal static (IReadOnlyList<FsCase> Cases, int UnknownIdentityExcluded, int OutsideBankNegativeExcluded,
        int SamePersonsOutsideNegative, int NoNearStrangerCases)
        BankPool(IReadOnlyList<FsCase> sample, int seed)
    {
        List<FsCase> bankCases = [];
        int unknown = 0, outside = 0, samePairs = 0, noNear = 0;
        foreach (var intake in SingleList(sample, seed))
        {
            if (intake.Pairs.Any(p => p.IdentityTruth >= 2)) unknown++;
            else if (!intake.IsHit && (intake.Pairs.Any(p => p.IdentityTruth != 1) ||
                                       !intake.Pairs.Any(p => p.Strict >= StrictGrade.OneError)))
            {
                outside++;
                int same = intake.Pairs.Where(p => p.IdentityTruth == 0)
                    .Select(p => p.Profile.ProfileKey.ToString()).Distinct(StringComparer.Ordinal).Count();
                if (same > 0) samePairs += same;
                else noNear++;
            }
            else bankCases.Add(intake);
        }
        return (bankCases, unknown, outside, samePairs, noNear);
    }

    // Keep the same denominator at all three hit shares in each list, without repeating a customer.
    internal static IReadOnlyList<FsCase> Mix(IReadOnlyList<FsCase> bankPool, int percent)
    {
        if (percent is not (1 or 5 or 20)) throw new ArgumentOutOfRangeException(nameof(percent));
        List<FsCase> mixed = [];
        foreach (var stratum in bankPool.GroupBy(c => c.Pairs[0].List))
        {
            var hits = stratum.Where(c => c.IsHit).ToArray();
            var strangers = stratum.Where(c => !c.IsHit).ToArray();
            int count = (int)Math.Floor(Math.Min(hits.Length / .20, strangers.Length / .99));
            int wanted = (int)Math.Round(count * (percent / 100d), MidpointRounding.AwayFromZero);
            mixed.AddRange(hits.Take(wanted));
            mixed.AddRange(strangers.Take(count - wanted));
        }
        return mixed;
    }

    internal static void SelfCheck(ScreenedSubject subject, SourceProfile profile)
    {
        var date = new DateOnly(2026, 11, 26);
        var identity = IdentityDecisionPolicy.Decide(new(subject, profile, [], date));
        var hit = new FsPair(profile, [], identity, 0, "Sanction", ConditionStatus.Hit, ConditionStatus.Hit, StrictGrade.SameName);
        var sameNoHit = hit with { SourceTruth = ConditionStatus.NotHit };
        var stranger = hit with { IdentityTruth = 1 };
        FsCase Customer(params FsPair[] pairs) => new(subject, date, pairs);

        var pep = hit with { List = "PEP" };
        var chosen = SingleList([Customer(hit, stranger, pep, pep with { IdentityTruth = 1 }), Customer()], 31);
        if (chosen.Count != 1 || chosen[0].Pairs.Count != 2 || chosen[0].Pairs[0].List != chosen[0].Pairs[1].List)
            throw new InvalidDataException("A nonempty customer contributes all candidates on exactly one represented list.");
        var otherSame = sameNoHit with { Profile = profile with { ProfileKey = ProfileKey.Of(profile.ProfileKey + "-second") } };
        var sample = new[] { Customer(hit), Customer(sameNoHit, sameNoHit, otherSame), Customer(stranger),
            Customer(hit, stranger with { IdentityTruth = 2 }), Customer(stranger with { Strict = StrictGrade.None }) };
        if (!SingleList(sample, 31).Any(c => c.Pairs.Contains(sameNoHit)))
            throw new InvalidDataException("Identity fitting must keep same persons when the source condition does not hold.");
        CheckBankPool(sample);
        var pool = Enumerable.Range(0, 238).Select(i =>
            Customer((i % 119 < 20 ? hit : stranger) with { List = i < 119 ? "Sanction" : "PEP" })).ToArray();
        CheckBankMix(pool);
    }

    private static void CheckBankPool(FsCase[] sample)
    {
        var bank = BankPool(sample, 31);
        if (bank.Cases.Count != 2 || bank.Cases.Count(c => c.IsHit) != 1 ||
            bank.UnknownIdentityExcluded != 1 || bank.OutsideBankNegativeExcluded != 2 ||
            bank.SamePersonsOutsideNegative != 2 || bank.NoNearStrangerCases != 1)
            throw new InvalidDataException("Bank intake eligibility or exclusion counts changed.");
    }

    private static void CheckBankMix(FsCase[] pool)
    {
        foreach (int percent in new[] { 1, 5, 20 })
        {
            var mixed = Mix(pool, percent);
            if (mixed.Count != 200 || mixed.Distinct(ReferenceEqualityComparer.Instance).Count() != 200 ||
                mixed.GroupBy(c => c.Pairs[0].List).Any(g => g.Count() != 100 || g.Count(c => c.IsHit) != percent))
                throw new InvalidDataException("Bank mix must preserve a fixed list denominator with no repeated Case.");
        }
    }

    // Only nonempty Cases, as in case-answers. Source truth and identity truth stay separate.
    internal static async Task<IReadOnlyList<FsCase>> Generate(int seed, int cases, int profiles, CancellationToken token,
        Func<FunnelPopulation, FunnelPopulation>? world = null)
    {
        Dictionary<string, string> options = new()
        {
            ["seed"] = seed.ToString(CultureInfo.InvariantCulture),
            ["cases"] = cases.ToString(CultureInfo.InvariantCulture),
            ["profiles"] = profiles.ToString(CultureInfo.InvariantCulture)
        };
        var attached = new List<FsCase>();
        await SecondExperiment.RunAsync(options, false, attached.Add, token, world);
        return attached;
    }
}
