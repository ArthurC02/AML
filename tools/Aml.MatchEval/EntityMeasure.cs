using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;
using Aml.Tests.Synthetic;

namespace Aml.MatchEval;

internal static class EntityMeasure
{
    private static readonly string[] ProbableMatchKinds = ["two-numbers", "invalid-check", "vessel", "generic-label"];

    private sealed record Pair(string Kind, bool Same, IdentityDecision? Decision, string? FirstReason, string? Route);
    private sealed record RetrievalSummary(int Retrieved, int NotRetrieved, int OrgStem, int EntityNameAgreement);

    internal static object Run(IReadOnlyDictionary<string, string> options, CancellationToken token)
    {
        int count = int.Parse(options.GetValueOrDefault("pairs", "1200"), CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        int? seed = options.TryGetValue("seed", out var value) ? int.Parse(value, CultureInfo.InvariantCulture) : null;
        var table = WorldComposition.Load(options.GetValueOrDefault("table"));
        var pairs = EntityWorld.Generate(count, seed, table).Select(row =>
        {
            token.ThrowIfCancellationRequested();
            return Observe(row.Kind, row.Case);
        }).ToArray();
        return Summarize(pairs);
    }

    private static object Summarize(Pair[] pairs)
    {
        var byKind = pairs.GroupBy(p => p.Kind).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => new
        {
            pairs = g.Count(),
            match = g.Count(p => p.Decision == IdentityDecision.Match),
            probableMatch = g.Count(p => p.Decision == IdentityDecision.ProbableMatch),
            review = g.Count(p => p.Decision == IdentityDecision.Review),
            noMatch = g.Count(p => p.Decision == IdentityDecision.NoMatch),
            wrongMatch = g.Count(p => p.Decision == IdentityDecision.Match && !p.Same),
            wrongNoMatch = g.Count(p => p.Decision == IdentityDecision.NoMatch && p.Same)
        });
        int decided = byKind.Values.Sum(k => k.match + k.noMatch);
        return new
        {
            decidedRate = (decimal)decided / pairs.Length,
            wrongConclusions = byKind.Values.Sum(k => k.wrongMatch + k.wrongNoMatch),
            pairs = pairs.Length,
            decided,
            byKind,
            retrieval = SummarizeRetrieval(pairs)
        };
    }

    private static Dictionary<string, RetrievalSummary> SummarizeRetrieval(Pair[] pairs) =>
        pairs.Where(p => SearchesByStem(p.Kind)).GroupBy(p => p.Kind)
            .OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => new RetrievalSummary(
                g.Count(p => p.Route is not null),
                g.Count(p => p.Route is null),
                g.Count(p => p.Route == ProfileIndex.OrganisationStem),
                g.Count(p => p.FirstReason == ReasonCodes.EntityNameAgreement)));

    private static bool SearchesByStem(string kind) => kind is EntityWorld.LongStem or EntityWorld.ShortStem;

    private static Pair Observe(string kind, WorldCase c)
    {
        var input = TxtCaseReader.ReadFiles(WorldExport.Files(c, "Sanction"));
        var same = c.Truth.Single() ?? throw new InvalidDataException("Entity pair has no truth label.");
        string? route = null;
        if (SearchesByStem(kind))
        {
            var candidates = new ProfileIndex(input.Profiles.Values)
                .Candidates(input.Subject.Names, IdentityDecisionPolicy.SearchIdentifications(input.Subject), organisations: input.Subject.IsEntity);
            route = candidates.SingleOrDefault()?.Route;
            input = input with { Rows = [], Retrieved = new(1, candidates) };
        }
        var alerts = CaseAnalyzer.Analyze(input, SyntheticAssumptions.Default.AsOf, CaseLoad.Stages(input), IdentityRules.Default).Alerts;
        var identity = SearchesByStem(kind) ? alerts.SingleOrDefault()?.Identity : alerts.Single().Identity;
        return new(kind, same, identity?.Decision, identity?.ReasonCodes[0], route);
    }

    internal static void SelfCheck()
    {
        CheckSingleKinds();
        CheckCohort();
    }

    private static void CheckSingleKinds()
    {
        var random = new Random(EntityWorld.RegressionSeed);
        Pair Read(string kind) => Observe(kind, EntityWorld.Create(kind, random));
        var same = Read("same-valid");
        if (same.Decision != IdentityDecision.Match || same.FirstReason != ReasonCodes.DirectEntityIdentifierMatch)
            throw new InvalidDataException("The equal registration number must conclude by the direct entity rule.");
        if (Read("missing").Decision == IdentityDecision.Match)
            throw new InvalidDataException("A missing registration number must not identify the entity.");
        if (Read("different").Decision is IdentityDecision.Match or IdentityDecision.NoMatch)
            throw new InvalidDataException("Different registration numbers must leave the entity pair undecided.");
        foreach (var kind in ProbableMatchKinds)
            if (Read(kind).Decision != IdentityDecision.ProbableMatch)
                throw new InvalidDataException($"Expected PROBABLE_MATCH for the generated {kind} pair.");
        if (Read("proprietor").Decision == IdentityDecision.Match)
            throw new InvalidDataException("A proprietor screened personally must not match the business.");
        var longStem = Read(EntityWorld.LongStem);
        if (longStem is not { Route: ProfileIndex.OrganisationStem, Decision: IdentityDecision.Review, FirstReason: ReasonCodes.EntityNameAgreement })
            throw new InvalidDataException("A matching organisation stem must retrieve the Profile for a name-only REVIEW.");
        if (Read(EntityWorld.ShortStem) is not { Route: null, Decision: null })
            throw new InvalidDataException("A short organisation stem must leave the Profile unretrieved.");
    }

    private static void CheckCohort()
    {
        var table = WorldComposition.Load(null);
        string[] Kinds(int? seed) => EntityWorld.Generate(120, seed, table).Select(row => row.Kind).Order(StringComparer.Ordinal).ToArray();
        var sampled = Kinds(42);
        if (!sampled.SequenceEqual(Kinds(42)) || sampled.SequenceEqual(Kinds(7)))
            throw new InvalidDataException("The entity kind counts must be reproducible and vary between the two sample seeds.");
        if (Kinds(null).Count(kind => kind == "same-valid") != 50)
            throw new InvalidDataException("The default entity cohort must retain the published registration-number quota.");
        foreach (var row in EntityWorld.Generate(100, null, table))
        {
            var pair = Observe(row.Kind, row.Case);
            if (!pair.Same && pair.Decision == IdentityDecision.Match)
                throw new InvalidDataException("The fixed-seed entity set contains a wrong MATCH.");
        }
    }
}
