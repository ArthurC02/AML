using System.Text.Json;
using Aml.Core.Normalization;
using Aml.Core.Shared;
using Aml.Core.Subjects;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private static readonly string[] BankFields = ["birth", "gender", "country", "document", "address", "work", "other", "role-age", "title-gender"];
    private static readonly JsonSerializerOptions BankJson = new() { PropertyNameCaseInsensitive = true };
    private static readonly double[] BankUpper = [0, .99, .999];
    private static readonly double[] BankShares = [.01, .05, .20];
    private static readonly double[] BankEdges = [0, .0001, .001, .01, .1, .5, .9, .99, .999, 1];

    private sealed record ProfileContext(string? Country, int? BirthYear, Document? Historical, int? OfficeYear, Gender? TitleGender);

    private static Dictionary<string, ProfileContext> BankProfiles(FunnelPopulation population, int seed, DateOnly date)
    {
        var owners = population.Queries.SelectMany(q => q.Own.Where(v => v.Value == true).Select(v => (v.Key, q.Subject)))
            .DistinctBy(v => v.Key).ToDictionary(v => v.Key, v => v.Subject);
        var rng = new Random(seed ^ 0x4090);
        var historicalPool = population.Profiles.SelectMany(p => p.Documents ?? []).Where(d => !d.IssuingCountryAmbiguous &&
            d.Country != null && d.Type != null && DocumentNumbers.ComparableKey(d.Number, d.Type) != null)
            .GroupBy(d => (d.Country, d.Type)).ToDictionary(g => g.Key, g => g.ToArray());
        Dictionary<string, ProfileContext> contexts = [];
        foreach (var profile in population.Profiles)
        {
            var person = owners.GetValueOrDefault(profile.ProfileKey);
            int birth = population.Facts?.GetValueOrDefault(profile.ProfileKey)?.Birth?.Year ?? person?.DateOfBirth?.Year ?? (profile.DatesOfBirth.Count > 0 ? profile.DatesOfBirth[0].Year : rng.Next(1935, 2006));
            string country = person?.Nationalities is { Count: > 0 } nats ? nats[0] : profile.Citizenship.Count > 0 ? profile.Citizenship[0] : (rng.NextDouble() < .85 ? "TW" : "JP");
            string? place = rng.NextDouble() < .40 ? rng.NextDouble() < .04 ? country == "CA" ? "JP" : "CA" : country : null;
            int? year = rng.NextDouble() < .30 ? birth - (rng.NextDouble() < .025 ? rng.Next(1, 3) : 0) : null;
            Document? document = null;
            if (rng.NextDouble() < .18)
            {
                var original = person?.Document ?? (profile.Documents is { Count: > 0 } docs ? docs[0] : null);
                if (original is { Country: not null, Type: not null } && !original.IssuingCountryAmbiguous)
                {
                    var alternatives = historicalPool.GetValueOrDefault((original.Country, original.Type));
                    document = rng.NextDouble() < .12 && alternatives is { Length: > 0 } ? alternatives[rng.Next(alternatives.Length)] : original;
                }
            }
            int? office = null;
            if ((population.Facts == null || population.Facts[profile.ProfileKey].Birth?.AddYears(18) <= date) && birth > 0 && date.Year - birth >= 18 && rng.NextDouble() < .35)
                office = birth + (population.Facts == null && rng.NextDouble() < .025 ? rng.Next(10, 18) : rng.Next(18, date.Year - birth + 1));
            Gender? title = null;
            if (profile.Gender == null && rng.NextDouble() < .45)
            {
                var gender = person?.Gender ?? (rng.Next(2) == 0 ? Gender.Male : Gender.Female);
                title = rng.NextDouble() < .035 ? gender == Gender.Male ? Gender.Female : Gender.Male : gender;
            }
            contexts.Add(profile.ProfileKey, new(place, year, document, office, title));
        }
        return contexts;
    }

    private static Candidate BankContext(FunnelQuery query, SourceProfile profile, Candidate row, ProfileContext? context, DateOnly date)
    {
        var s = query.Subject;
        string[] fields = [.. row.Fields, "missing", "missing"];
        var residence = s.Addresses.Select(a => a.Country).OfType<string>().ToArray();
        var countries = s.Nationalities.Concat(residence).ToHashSet();
        var places = profile.Citizenship.Concat(profile.AddressCountries).ToArray();
        if (places.Length == 0 && context?.Country is { } country) places = [country];
        fields[2] = places.Any(countries.Contains) ? "agree" :
            s.Nationalities.Count > 0 && residence.Length > 0 && places.Length > 0 ? "different" : "missing";
        if (s.DateOfBirth is { } birth && birth.IsRealDate(date))
        {
            if (fields[0] == "missing" && context?.BirthYear is { } year && year > 0 && year <= date.Year)
                fields[0] = birth.Year == year ? "year-agree" : $"partial-gap-{Math.Abs(birth.Year - year)}";
            if (!s.IsEntity && context?.OfficeYear is { } office)
                fields[7] = office - birth.Year < 18 ? "different" : "agree";
        }
        if (fields[3] == "missing" && context?.Historical is { } historical && s.Document is { } current &&
            !current.IssuingCountryAmbiguous && current.Country == historical.Country && current.Type == historical.Type)
        {
            var a = DocumentNumbers.ComparableKey(current.Number, current.Type);
            var b = DocumentNumbers.ComparableKey(historical.Number, historical.Type);
            if (a != null && b != null) fields[3] = a == b ? "agree" : "different";
        }
        if (context?.TitleGender is { } title && s.Gender is { } gender)
            fields[8] = title == gender ? "agree" : "different";
        bool differs = fields.Any(Difference) || !Guard(row);
        bool agrees = !differs && fields.Any(f => f != "missing");
        string cause = fields.All(f => f == "missing") ? (row.Cause.StartsWith("3-", StringComparison.Ordinal) ? row.Cause : "3-name-only/no-comparable-context") :
            row.Cause.StartsWith("4-", StringComparison.Ordinal) ? row.Cause :
            row.Fields[0] == "missing" && fields[0] != "missing" ? "4-partial-birth/year" :
            differs ? "6-disagreement" : agrees ? (row.Cause.StartsWith("5-", StringComparison.Ordinal) ? row.Cause : "5-agreement/policy") : row.Cause;
        var product = row.Product == null ? null : row.Product with
        {
            ContextBirthYear = row.Product.Approval != null && row.Fields[0] == "missing" && fields[0] != "missing" &&
                s.DateOfBirth is { } customerBirth && context?.BirthYear is { } statedYear
                ? ReadApprovalDate("context", customerBirth, [new PartialDate(statedYear)]) : null,
            ContextBirth = row.Fields[0] == "missing" && fields[0] != "missing",
            ContextDocument = row.Fields[3] == "missing" && fields[3] != "missing"
        };
        return row with { Fields = fields, Differs = differs, Agrees = agrees, Cause = cause, Product = product };
    }

    private static bool Difference(string value) => value.Contains("gap-", StringComparison.Ordinal) ||
        value is "different" or "within-year-different" || value.EndsWith("conflict", StringComparison.Ordinal);
    private static int Disagreements(Candidate c) => c.Fields.Count(Difference) +
        (c.Row.Route.Strict is > StrictGrade.None and < StrictGrade.SameName ? 1 : 0);

    private sealed record BankTrial(AttachedCase Case, string List, bool Hit);
    private sealed record Cardinality(int TotalHit, int TotalNo, int[] Hit, int No);
    private sealed record BankFit(AttachmentFit Fields, Dictionary<string, Cardinality> Prior);
    private static List<BankTrial> Mix(IEnumerable<BankTrial> pool, double share, Dictionary<string, double>? custom = null)
    {
        List<BankTrial> mixed = [];
        foreach (var stratum in pool.GroupBy(t => t.List))
        {
            var hit = stratum.Where(t => t.Hit).ToArray();
            var no = stratum.Where(t => !t.Hit).ToArray();
            int n = (int)Math.Floor(Math.Min(hit.Length / .20, no.Length / .99));
            int wanted = (int)Math.Round(n * (custom?.GetValueOrDefault(stratum.Key, share) ?? share), MidpointRounding.AwayFromZero);
            mixed.AddRange(hit.Take(wanted));
            mixed.AddRange(no.Take(n - wanted));
        }
        return mixed;
    }

    private static void CheckBankMix()
    {
        var empty = new AttachedCase("fixture", false, []);
        var trials = Enumerable.Range(0, 200).SelectMany(i => new[] { new BankTrial(empty, "PEP", i < 100), new BankTrial(empty, "Sanction", i < 100) });
        var mixed = Mix(trials, .05, new() { ["PEP"] = .20, ["Sanction"] = .01 });
        if (mixed.Count != 202 || mixed.Count(t => t.Hit && t.List == "PEP") != 20 || mixed.Count(t => t.Hit && t.List == "Sanction") != 1)
            throw new InvalidDataException("List-specific bank mix or sampling denominator changed.");
    }

    private static BankFit FitBank(List<BankTrial> training)
    {
        var prior = new Dictionary<string, Cardinality>();
        foreach (var list in training.GroupBy(t => t.List).Append(training.GroupBy(_ => "overall").Single()))
        {
            int h = list.Count(t => t.Hit), n = list.Count() - h;
            foreach (var grade in new[] { "same-name", "other-name" })
            {
                var group = list.Where(t => PriorGroup(t.Case) == grade).ToArray();
                int max = Math.Max(1, list.Max(t => t.Case.Rows.Count(r => r.Row.Score.Truth == 0)));
                prior[list.Key + "/" + grade] = new(h, n, Enumerable.Range(1, max).Select(k => group.Count(t => t.Hit &&
                    t.Case.Rows.Count(r => r.Row.Score.Truth == 0) == k)).ToArray(), group.Count(t => !t.Hit));
            }
        }
        return new(Train(training.Select(t => t.Case), BankFields.Length), prior);
    }

    private static Prediction BankPredict(BankTrial trial, BankFit fit, Dictionary<string, double>[] ratios, double share, out double[] priorOnly)
    {
        var mass = BankMass(trial, fit, share);
        string grade = PriorGroup(trial.Case);
        var units = Enumerable.Repeat(1d, trial.Case.Rows.Length).ToArray();
        priorOnly = SubsetProbabilities(units, units, mass);
        var fields = fit.Fields with { Multiplicity = new() { [grade] = mass } };
        return Predict(trial.Case, fields, ratios);
    }

    private static double[] BankMass(BankTrial trial, BankFit fit, double share)
    {
        string grade = PriorGroup(trial.Case);
        var p = fit.Prior.GetValueOrDefault(trial.List + "/" + grade) ?? fit.Prior["overall/" + grade];
        return [(1 - share) * (p.No + .5) / (p.TotalNo + 1),
            .. p.Hit.Select(h => share * (h + .5) / (p.TotalHit + p.Hit.Length))];
    }

    private static object MeasureBank(List<AttachedCase> supplied, JsonElement? frozen, int seed, bool official, string? shares, SharpRates? rates = null, bool audit = false, bool scoreItems = false, bool scorecard = false, bool approval = false)
    {
        var rng = new Random(seed ^ 0x9032);
        var trainPool = new List<BankTrial>();
        var testPool = new List<BankTrial>();
        var natural = new List<BankTrial>();
        Dictionary<string, int> excluded = [];
        foreach (var (c, index) in supplied.Select((c, index) => (c, index)).OrderBy(_ => rng.Next()))
        {
            var lists = c.Rows.Select(r => r.Row.Source.List).Distinct().Order().ToArray();
            if (lists.Length == 0) { Increment(excluded, "empty-intake"); continue; }
            var list = lists[rng.Next(lists.Length)];
            var intake = c with { Rows = c.Rows.Where(r => r.Row.Source.List == list).ToArray() };
            if (official) natural.Add(new(intake, list, intake.Rows.Any(r => Truth(r) == Verdict.Hit)));
            if (intake.Rows.Any(r => r.Row.Score.Truth >= 2))
            { Increment(excluded, "unknown-identity"); continue; }
            bool hit = intake.Rows.Any(r => Truth(r) == Verdict.Hit);
            if (!hit && (intake.Rows.Any(r => r.Row.Score.Truth != 1) || !intake.Rows.Any(r => r.Row.Route.Strict >= StrictGrade.OneError)))
            { Increment(excluded, "outside-bank-negative-definition"); continue; }
            (index % 2 == 0 ? trainPool : testPool).Add(new(intake, list, hit));
        }
        // Partition before changing prevalence. No customer is duplicated to reach a requested share.
        if (official && frozen == null) throw new InvalidDataException("Official lists require the frozen synthetic fit.");
        var fit = frozen is { } model
            ? model.GetProperty("results").GetProperty("fit").Deserialize<BankFit>(BankJson) ?? throw new InvalidDataException("Missing bank fit.")
            : FitBank(Mix(trainPool, .05));
        if (scorecard) return ScorecardCases(testPool, official ? natural : null, fit, rates!, approval);
        var ratios = Ratios(fit.Fields);
        Dictionary<string, object> scenarios = [];
        var custom = new Dictionary<string, double>();
        if (shares != null)
            foreach (var item in shares.Split(','))
            {
                var parts = item.Split(':');
                if (parts.Length != 2 || !Lists.Contains(parts[0]) || parts[0] == "overall" ||
                    !double.TryParse(parts[1], out double v) || !BankShares.Contains(v) || !custom.TryAdd(parts[0], v))
                    throw new ArgumentException("Invalid list-specific share.");
            }
        JsonElement? selection = scoreItems && frozen.HasValue
            ? frozen.Value.GetProperty("results").GetProperty("selection") : null;
        object Evaluate(List<BankTrial> cases, double prior, Dictionary<string, double>? settings)
        {
            var priors = new double[cases.Count][];
            if (scoreItems)
            {
                var points = ScoreItemsTables(cases, fit, prior, settings, rates!, selection);
                selection ??= JsonSerializer.SerializeToElement(points, JsonSerializerOptions.Web).GetProperty("selection");
                return new { probability = SharpTables(cases, fit, prior, settings, rates!, true), points };
            }
            if (rates != null) return SharpTables(cases, fit, prior, settings, rates, audit);
            var predictions = cases.Select((t, i) => BankPredict(t, fit, ratios, settings?.GetValueOrDefault(t.List, prior) ?? prior, out priors[i])).ToArray();
            return BankTables(cases, predictions, priors, audit: audit);
        }
        foreach (double share in scoreItems ? BankShares.OrderBy(s => s == .05 ? 0 : 1).ToArray() : BankShares)
        {
            var cases = Mix(testPool, share);
            foreach (double prior in new[] { share, .05 }.Distinct())
                scenarios[Key(share) + "/" + Key(prior)] = Evaluate(cases, prior, null);
        }
        if (custom.Count > 0)
        {
            var cases = Mix(testPool, .05, custom);
            scenarios["custom/matched"] = Evaluate(cases, .05, custom);
            scenarios["custom/0.05"] = Evaluate(cases, .05, null);
        }
        if (official) scenarios["natural/0.05"] = Evaluate(natural, .05, null);
        if (scoreItems) return new { fit, rates, selection, custom, excluded, eligible = trainPool.Count + testPool.Count, scenarios };
        if (rates != null) return new { fit, rates, custom, excluded, eligible = trainPool.Count + testPool.Count, scenarios };
        return new { fit, custom, excluded, eligible = trainPool.Count + testPool.Count, scenarios };
    }
}
