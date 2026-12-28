using Aml.Core.Cases;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.MatchEval;

internal static partial class OpenData
{
    private sealed record Trial(string Kind, bool Found, bool FoundInSearch, int Candidates, Observation Outcome);

    private sealed record Query(string Kind, SourceProfile Target, ScreenedSubject Subject, bool Same, bool HeldOut = false);

    private static IEnumerable<Query> Queries(Snapshot data, int targets, int seed, CancellationToken token)
    {
        var random = new Random(seed);
        var selected = data.People.ToArray();
        random.Shuffle(selected);
        var donors = selected.Where(p => p.Profile.DatesOfBirth.Count > 0 && (p.Profile.Citizenship.Count > 0 || p.Profile.Gender.HasValue)).ToArray();
        return selected.Take(targets).SelectMany(person =>
        {
            token.ThrowIfCancellationRequested();
            return Probes(person, donors, random, data.PrefixOnly);
        });
    }

    private static IEnumerable<Query> Probes(Person person, Person[] donors, Random random, bool prefixOnly)
    {
        var profile = person.Profile;
        int offset = donors.Length == 0 ? 0 : random.Next(donors.Length);
        var donor = Enumerable.Range(0, donors.Length).Select(i => donors[(offset + i) % donors.Length]).FirstOrDefault(p =>
            p.Profile.ProfileKey != profile.ProfileKey &&
            !p.Profile.Names.Intersect(profile.Names, StringComparer.OrdinalIgnoreCase).Any());
        if (profile.Names.Count > 1)
            yield return new("alias-held-out", profile, Subject(profile, profile.Names[0]), true, true);
        foreach (var (kind, query, _) in SearchMeasure.Perturbations(profile.Names, random))
            yield return new(kind, profile, Subject(profile, query), true);
        if (donor is not null)
        {
            var different = Subject(donor.Profile, profile.Names[0]) with { Gender = null, Identification = null };
            yield return new("different-mixed-record", profile, different, false);
        }
        if (person.Surname.Length > 0) yield return DifferentName(person, random, prefixOnly);
    }

    private static Query DifferentName(Person person, Random random, bool prefixOnly)
    {
        var parts = ProbeName.GivenPair(SearchNameTables.GivenExtra, random);
        var name = person.Surname.Any(c => c is >= '\u3400' and <= '\u9fff')
            ? person.Surname + string.Concat(parts.Select(g => g.Hant))
            : string.Concat(parts.Select(g => g.Py)) + " " + person.Surname;
        var stranger = new ScreenedSubject(SubjectRole.Customer, null, [name], null, null, [], null, null, null, null, [], []);
        return new(prefixOnly ? "different-invented-prefix" : "different-invented-surname", person.Profile, stranger, false);
    }

    private static object Measure(Snapshot data, int targets, int seed, CancellationToken token)
    {
        var fullIndex = new ProfileIndex(data.People.Select(p => p.Profile));
        var heldProfiles = data.People.Select(p => HoldOut(p.Profile)).ToArray();
        var aliasIndex = new ProfileIndex(heldProfiles);
        var held = heldProfiles.ToDictionary(p => p.ProfileKey);
        var results = new List<Trial>();
        foreach (var query in Queries(data, targets, seed, token))
        {
            token.ThrowIfCancellationRequested();
            var target = query.HeldOut ? held[query.Target.ProfileKey] : query.Target;
            results.Add(Check(query, target, query.HeldOut ? aliasIndex : fullIndex, data.Date));
        }
        return Summary(data, targets, results);
    }

    private static object Summary(Snapshot data, int targets, List<Trial> results)
    {
        return new
        {
            targets = Math.Min(targets, data.People.Count),
            exactNameMultiplicity = data.People.GroupBy(p => p.Profile.Names[0], StringComparer.Ordinal).GroupBy(g => g.Count()).ToDictionary(g => g.Key, g => g.Count()),
            targetPairs = Metrics.Summarize(results.Select(r => r.Outcome)),
            retrievedTargetPairs = Metrics.Summarize(results.Where(r => r.Found).Select(r => r.Outcome)),
            kinds = results.GroupBy(r => r.Kind).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new
            {
                kind = g.Key,
                cases = g.Count(),
                found = g.Count(r => r.Found),
                foundRate = g.Average(r => r.Found ? 1d : 0d),
                searchTop10Found = g.Count(r => r.FoundInSearch),
                candidatesPerCase = g.Average(r => r.Candidates),
                maxCandidates = g.Max(r => r.Candidates),
                identity = Metrics.Summarize(g.Select(r => r.Outcome))
            }).ToArray()
        };

    }

    private static Trial Check(Query trial, SourceProfile target, ProfileIndex index, DateOnly? date)
    {
        var subject = trial.Subject;
        var candidates = index.Candidates(subject.Names, IdentityDecisionPolicy.SearchIdentifications(subject), organisations: subject.IsEntity);
        var top = index.Search(subject.Names[0], 10);
        var id = target.ProfileKey.Id;
        var input = new CaseInput(subject, [new(subject.Names[0], id, null)], new Dictionary<ProfileId, SourceProfile> { [id] = target },
            new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        var identity = CaseAnalyzer.Analyze(input, date ?? new DateOnly(2026, 12, 2), CaseLoad.Stages(input), IdentityRules.Default).Alerts.Single().Identity;
        var decision = identity.Decision switch { IdentityDecision.NoMatch => "NO_MATCH", IdentityDecision.Match => "MATCH", _ => "REVIEW" };
        var score = ScoringRule.Identity(identity, false);
        return new(trial.Kind, candidates.Any(c => c.ProfileKey == target.ProfileKey), top.Any(c => c.ProfileKey == target.ProfileKey),
            candidates.Count, new(trial.Same, decision, score.Total, identity.ReasonCodes.Count > 0 ? identity.ReasonCodes[0] : "MISSING",
                identity.ReasonCodes.Contains(ReasonCodes.EvidenceAgainstWithoutSupport)));
    }

    internal static Task<IReadOnlyList<FunnelPopulation>> FunnelAsync(int targets, int seed, IReadOnlyDictionary<string, string> options, CancellationToken token, string source = "ofac")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targets);
        return WithSnapshotAsync<IReadOnlyList<FunnelPopulation>>(source, options, false, (data, hash, date, _) =>
            Queries(data, targets, seed, token).GroupBy(q => q.HeldOut).Select(group => new FunnelPopulation(
                data.People.Select(p => group.Key ? HoldOut(p.Profile) : p.Profile).ToArray(),
                group.Select(q => new FunnelQuery(q.Subject, q.Kind, false,
                    new Dictionary<string, bool?> { [q.Target.ProfileKey.ToString()] = q.Same })).ToArray(), SourceHash: hash, PublicationDate: date)).ToArray(), token);
    }

    private static SourceProfile HoldOut(SourceProfile profile) =>
        profile.Names.Count > 1 ? profile with { Names = profile.Names.Skip(1).ToArray() } : profile;

    private static ScreenedSubject Subject(SourceProfile profile, string name)
        => new(SubjectRole.Customer, null, [name], profile.Gender, profile.DatesOfBirth.Count > 0 ? profile.DatesOfBirth[0] : null,
            profile.Citizenship, profile.Identifications is { Count: > 0 } docs ? docs[0] : null, null, null, null, [], []);
}
