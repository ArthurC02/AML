using Aml.Core.Cases;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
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
        foreach (var person in selected.Take(targets))
        {
            token.ThrowIfCancellationRequested();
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
            if (person.Surname.Length > 0)
            {
                var parts = ProbeName.GivenPair(SearchNameTables.GivenExtra, random);
                var name = person.Surname.Any(c => c is >= '\u3400' and <= '\u9fff')
                    ? person.Surname + string.Concat(parts.Select(g => g.Hant))
                    : string.Concat(parts.Select(g => g.Py)) + " " + person.Surname;
                var stranger = new ScreenedSubject(SubjectRole.Customer, null, [name], null, null, [], null, null, null, null, [], []);
                yield return new(data.PrefixOnly ? "different-invented-prefix" : "different-invented-surname", profile, stranger, false);
            }
        }
    }

    private static object Measure(Snapshot data, int targets, int seed, CancellationToken token)
    {
        var fullIndex = new ProfileIndex(data.People.Select(p => p.Profile));
        var heldProfiles = data.People.Select(p => HoldOut(p.Profile)).ToArray();
        var aliasIndex = new ProfileIndex(heldProfiles);
        var results = new List<Trial>();
        var held = heldProfiles.ToDictionary(p => p.ProfileKey);
        foreach (var trial in Queries(data, targets, seed, token))
        {
            var key = trial.Target.ProfileKey;
            Check(trial.Kind, trial.Subject.Names[0], trial.HeldOut ? held[key] : trial.Target, trial.Subject,
                trial.Same, trial.HeldOut ? aliasIndex : fullIndex);
        }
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

        void Check(string kind, string query, SourceProfile target, ScreenedSubject subject, bool same, ProfileIndex index)
        {
            token.ThrowIfCancellationRequested();
            var candidates = ListSearch.Candidates(index, subject, IdentityDecisionPolicy.SearchIdentifications(subject));
            var top = index.Search(query, 10);
            var id = target.ProfileKey.Id;
            var input = new CaseInput(subject, [new(query, id, null, false)], new Dictionary<ProfileId, SourceProfile> { [id] = target },
                new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
            var identity = CaseAnalyzer.Analyze(input, data.Date ?? new DateOnly(2026, 12, 2), CaseLoad.Stages(input)).Alerts.Single().Identity;
            var decision = identity.Decision switch { IdentityDecision.NoMatch => "NO_MATCH", IdentityDecision.Match => "MATCH", _ => "REVIEW" };
            var score = ScoringRule.Identity(identity, false);
            results.Add(new(kind, candidates.Any(c => c.ProfileKey == target.ProfileKey), top.Any(c => c.ProfileKey == target.ProfileKey),
                candidates.Count, new(same, decision, score.Total, identity.ReasonCodes.Count > 0 ? identity.ReasonCodes[0] : "MISSING",
                    identity.ReasonCodes.Contains(ReasonCodes.EvidenceAgainstWithoutSupport))));
        }
    }

    internal static Task<IReadOnlyList<FunnelPopulation>> FunnelAsync(int targets, int seed, string? work, string? output, CancellationToken token, string source = "ofac")
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targets);
        return WithSnapshotAsync<IReadOnlyList<FunnelPopulation>>(source, work, output, false, (data, hash, date, _) =>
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
