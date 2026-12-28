using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;

namespace Aml.MatchEval;

internal static partial class FsTextWorld
{
    internal static object GuardCombinations(IReadOnlyList<FsCase> cases, FellegiSunterParameters set, CancellationToken token)
    {
        var tallies = new GuardTallies(set);
        foreach (var c in cases)
        {
            token.ThrowIfCancellationRequested();
            foreach (var p in c.Pairs)
                tallies.Record(c, p);
        }
        return tallies.ToReport();
    }

    private sealed class GuardTallies(FellegiSunterParameters set)
    {
        private readonly SortedDictionary<string, int> same = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> strangers = new(StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> sameByList = new(StringComparer.Ordinal);

        internal void Record(FsCase c, FsPair p)
        {
            if (p.IdentityTruth == 0)
            {
                var low = IdentityDecisionPolicy.Decide(new(c.Subject, p.Profile, p.News, c.Date),
                    new(matchWeight: set with { NoMatchAtOrBelow = double.MaxValue, MatchAtOrAbove = null }));
                if (!low.ReasonCodes.Contains(ReasonCodes.FsWeightNoMatch)) return;
                sameByList[p.List] = sameByList.GetValueOrDefault(p.List) + 1;
                var key = (p.List == "Sanction" ? "Sanction: " : "other: ") + string.Join(" + ",
                    low.MatchWeight!.Terms.Where(t => t.Weight <= set.InformativeNegativeWeight).Select(t => t.Level).Order(StringComparer.Ordinal));
                same[key] = same.GetValueOrDefault(key) + 1;
                return;
            }
            if (p.IdentityTruth != 1) return;
            var high = IdentityDecisionPolicy.Decide(new(c.Subject, p.Profile, p.News, c.Date),
                new(matchWeight: set with { NoMatchAtOrBelow = null, MatchAtOrAbove = double.MinValue }));
            if (!high.ReasonCodes.Contains(ReasonCodes.FsWeightMatch)) return;
            var strangerKey = string.Join(" + ", high.Evidence.Values.Where(e => e.IsSupport && e.Strength >= Strength.High)
                .Select(e => EnumCodes.Code(e.Group)).Order(StringComparer.Ordinal)) + " / " + c.Kind;
            strangers[strangerKey] = strangers.GetValueOrDefault(strangerKey) + 1;
        }

        internal object ToReport() => new { samePersonsAtNoMatchGuard = same, sameByList, strangersAtMatchGuard = strangers };
    }

    internal static object SourceReadChanges(IReadOnlyList<IReadOnlyList<FsCase>> withText, IReadOnlyList<IReadOnlyList<FsCase>> without)
    {
        long compared = 0, changed = 0, unmatched = 0;
        foreach (var (a, b) in withText.Zip(without))
            CompareCaseLists(a, b, ref compared, ref changed, ref unmatched);
        return new { compared, changed, unmatched };
    }

    private static void CompareCaseLists(IReadOnlyList<FsCase> a, IReadOnlyList<FsCase> b,
        ref long compared, ref long changed, ref long unmatched)
    {
        if (a.Count != b.Count) { unmatched += Math.Abs(a.Count - b.Count); return; }
        for (int i = 0; i < a.Count; i++)
        {
            var plain = b[i].Pairs.ToDictionary(p => p.Profile.ProfileKey);
            foreach (var p in a[i].Pairs)
            {
                if (!plain.TryGetValue(p.Profile.ProfileKey, out var q)) { unmatched++; continue; }
                compared++;
                if (p.SourceRead != q.SourceRead) changed++;
            }
        }
    }

    internal static void SelfCheck()
    {
        var pop = BuildSelfCheckPopulation();
        var always = new FsTextKind(new Dictionary<string, double> { ["Court"] = 1, ["Sanction"] = 1 }, "fixture");
        var settings = new FsTextSettings(new Dictionary<string, FsTextKind>
        {
            ["newsGender"] = always,
            ["newsAge"] = always with { Rates = new Dictionary<string, double> { ["News"] = 1 } },
            ["newsBirthDate"] = always,
            ["notesBirthYear"] = always,
            ["notesEvent"] = always
        }, new(new Dictionary<string, string>(), new Dictionary<string, double> { ["none"] = 0 }, "fixture", "none"));
        var stats = new FsTextStats();
        var written = Apply(pop, 7, settings, 0, stats);
        var again = Apply(pop, 7, settings, 0, new FsTextStats());
        if (!written.News!["DJ:000001"][0].Text.EndsWith("張文華（男，民國69年5月20日生）。", StringComparison.Ordinal) ||
            !written.News["DJ:000003"][0].Text.EndsWith("張文華（45歲）。", StringComparison.Ordinal) ||
            written.Profiles[1].Notes?.Raw.Contains("Chang Wen-hua was born in 1970.", StringComparison.Ordinal) != true ||
            written.News["DJ:000001"][0].Text != again.News!["DJ:000001"][0].Text || written.Profiles[1].Notes!.Raw != again.Profiles[1].Notes!.Raw ||
            FsTextSettings.Kinds.Any(k => stats.Kinds[k] is not { Generated: 1, Read: 1 }) ||
            stats.ProfilesWithText != 3)
            throw new InvalidDataException("Generated text must be written for the Profile's own person, reproducibly, and read back by the product.");
    }

    private static FunnelPopulation BuildSelfCheckPopulation()
    {
        NewsItem Item(string id) => new(new(id), null, "刑事判決", null, new PartialDate(2025, 11, 1), "刑事判決\n張文華本院受理案件。");
        SourceProfile Listed(string key, string[] names) => new(ProfileKey.Of(key), null, names, [], [], [], [], [], [], [], null, [], []);
        var sanction = Listed("DJ:000002", ["張文華", "Chang Wen-hua"]) with { Notes = new("Profile: 張文華列入名冊。", "DJ:000002", [new("Profile", "張文華列入名冊。")]) };
        return new([Listed("DJ:000001", ["張文華"]), sanction, Listed("DJ:000003", ["張文華"])], [],
            News: new Dictionary<string, IReadOnlyList<NewsItem>> { ["DJ:000001"] = [Item("000001")], ["DJ:000003"] = [Item("000003")] },
            Attachments: new Dictionary<string, CaseAttachment> { ["DJ:000001"] = new("Court", null), ["DJ:000002"] = new("Sanction", null), ["DJ:000003"] = new("News", null) },
            Facts: new Dictionary<string, PersonFacts>
            {
                ["DJ:000001"] = new(new(1980, 5, 20), true, false),
                ["DJ:000002"] = new(new(1970, 3, 3), true, true),
                ["DJ:000003"] = new(new(1980, 5, 20), true, null)
            });
    }
}
