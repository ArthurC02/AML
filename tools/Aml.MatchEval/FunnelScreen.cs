using System.Diagnostics;
using Aml.Core.Identity;
using Aml.Core.Retrieval;
using Aml.Core.Scoring;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static class FunnelScreen
{
    internal static readonly string[] Variants = ["current", "top5", "top10", "top20", "top50", "dice0.5", "dice0.7", "dice0.9"];
    private static readonly int[] Top = [5, 10, 20, 50];
    private static readonly double[] Floors = [0.5, 0.7, 0.9];

    internal static void Run(FunnelPopulation population, Action<FunnelQuery, IReadOnlyList<FunnelHit>, int[]> consume, CancellationToken token)
    {
        var profiles = population.Profiles.ToDictionary(p => p.ProfileKey, StringComparer.Ordinal);
        var news = population.News;
        var index = new ProfileIndex(population.Profiles);
        var asOf = population.PublicationDate ?? new DateOnly(2026, 11, 26);
        var queries = population.Queries.AsParallel().AsOrdered().WithDegreeOfParallelism(Math.Min(4, Environment.ProcessorCount))
            .WithCancellation(token).WithMergeOptions(ParallelMergeOptions.NotBuffered);
        foreach (var row in queries.Select(query =>
        {
            var (members, times) = Retrieve(index, profiles.Count, query.Subject, token);
            var hits = new List<FunnelHit>(members.Count);
            foreach (var (key, membership) in members)
            {
                token.ThrowIfCancellationRequested();
                var profile = profiles[key];
                var items = news?.GetValueOrDefault(key) ?? [];
                var identity = IdentityDecisionPolicy.Decide(query.Subject, profile, items, asOf);
                var text = items.Any(n => n.Publisher == "合成地方法院") ? SourceKind.CourtJudgment : SourceKind.AllowlistedNews;
                var score = ScoringRule.Identity(identity, !profile.RecordType.Equals("Person", StringComparison.OrdinalIgnoreCase),
                    ScoringPolicy.Proposed, text: text);
                var decision = identity.Decision switch
                {
                    IdentityDecision.Match => "MATCH",
                    IdentityDecision.NoMatch => "NO_MATCH",
                    _ => "REVIEW"
                };
                // Death-before-birth and validated role-age conflicts precede FULL_DOB_CONFLICT. Stated DOB cannot
                // close a pair that has a Profile DOB. The later independent gates are gender and national ID.
                // A concluding DOB conflict has already passed the common source-quality check. Gender uses that same
                // check. For a possible national-ID conflict the public policy also checks for suspect IDs.
                var birthOnly = identity.Decision == IdentityDecision.NoMatch && identity.HardConflict == ReasonCodes.FullDobConflict
                    && identity.Evidence[EvidenceGroup.Gender].Status != ComparisonStatus.Conflict
                    && (query.Subject.Document is null || profile.Documents is not { Count: > 0 }
                        || IdentityDecisionPolicy.Decide(query.Subject with { DateOfBirth = null }, profile, items, asOf).Decision != IdentityDecision.NoMatch);
                hits.Add(new(key, query.Own.GetValueOrDefault(key, false), score.Total, decision, birthOnly, membership));
            }
            return (query, hits, times);
        }))
            consume(row.query, row.hits, row.times);
    }

    private static (Dictionary<string, int>, int[]) Retrieve(ProfileIndex index, int profileCount, ScreenedSubject subject, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        var all = (1 << Variants.Length) - 1;
        var members = index.Candidates(subject.Names, IdentityDecisionPolicy.SearchDocuments(subject))
            .ToDictionary(c => c.ProfileKey, _ => all, StringComparer.Ordinal);
        var times = new int[Variants.Length];
        times[0] = Microseconds(start);
        // One full ranked search is shared by the four prefixes and three floor variants. Search's ranking score
        // is reciprocal-rank fusion. The similarity floor instead uses the product's Dice on its returned alias.
        var ranked = index.Search(subject.Names, profileCount);
        if (ranked.Any(c => c.Truncated)) throw new InvalidDataException("Incomplete funnel candidate search.");
        var rankedTime = Microseconds(start);
        for (var i = 0; i < Top.Length; i++)
        {
            var prefixStart = Stopwatch.GetTimestamp();
            foreach (var candidate in ranked.Take(Top[i]))
                members[candidate.ProfileKey] = members.GetValueOrDefault(candidate.ProfileKey) | (1 << (1 + i));
            times[1 + i] = rankedTime + Microseconds(prefixStart);
        }
        var diceStart = Stopwatch.GetTimestamp();
        var aliases = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var candidate in ranked)
        {
            token.ThrowIfCancellationRequested();
            var membership = members.GetValueOrDefault(candidate.ProfileKey);
            if (membership == all) continue;
            if (!aliases.TryGetValue(candidate.MatchedName, out var dice))
            {
                dice = subject.Names.Max(n => ProfileIndex.NGramScore(n, candidate.MatchedName));
                aliases.Add(candidate.MatchedName, dice);
            }
            for (var i = 0; i < Floors.Length; i++)
                if (dice >= Floors[i]) membership |= 1 << (1 + Top.Length + i);
            if (membership != 0) members[candidate.ProfileKey] = membership;
        }
        Array.Fill(times, rankedTime + Microseconds(diceStart), 1 + Top.Length, Floors.Length);
        return (members, times);
    }

    private static int Microseconds(long start) => checked((int)Stopwatch.GetElapsedTime(start).TotalMicroseconds);
}
