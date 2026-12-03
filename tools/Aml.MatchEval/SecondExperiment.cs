using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.NameStatistics;
using Aml.Core.Shared;

namespace Aml.MatchEval;

internal static class SecondExperiment
{
    // Git may check out the same parameter table with LF or CRLF on different machines.
    private static string TableHash(byte[] bytes) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).ReplaceLineEndings("\n"))));

    internal static async Task<object> RunAsync(Dictionary<string, string> options, CancellationToken token, bool third = false, bool fourth = false, bool caseStudy = false, bool answers = false, bool bank = false, bool sharp = false, bool bundle = false, bool scoreItems = false, bool scorecard = false, bool approval = false)
    {
        var bytes = await File.ReadAllBytesAsync(options.GetValueOrDefault("parameters", Path.Combine(AppContext.BaseDirectory, "second-parameters.json")), token);
        using var config = JsonDocument.Parse(bytes);
        var cfg = config.RootElement;
        using var extra = third ? JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "third-parameters.json"), token)) : null;
        if (third) cfg = ThirdExperiment.Configure(cfg, extra!.RootElement);
        string digest = TableHash(bytes) + (third ? "/" + TableHash(Encoding.UTF8.GetBytes(extra!.RootElement.GetRawText())) : "");
        int Number(string key, string setting) => options.TryGetValue(key, out string? text) ? int.Parse(text, CultureInfo.InvariantCulture) : cfg.GetProperty(setting).GetInt32();
        string source = options.GetValueOrDefault("source", "world"), density = options.GetValueOrDefault("density", "population");
        int seed = Number("seed", "regressionSeed"), profiles = Number("profiles", "profiles"), cases = Number("cases", "cases");
        string? table = options.GetValueOrDefault("table");
        double dependence = options.TryGetValue("dependence", out string? value) ? double.Parse(value, CultureInfo.InvariantCulture)
            : cfg.GetProperty("populationCohort").GetProperty("dependence").GetDouble();
        var settings = NameFrequencySettings.TaiwanDefault with { DependenceFactor = dependence };
        if (!settings.IsValid || density is not ("population" or "crowded")) throw new ArgumentException("Invalid density or dependence.");
        var country = new NameFrequencyCountry(NameFrequencyProfiles.Taiwan, settings);
        double? NameShare(string name, Gender? gender) => country.Profile.Qualifies(name) ?
            (gender != null ? NameFrequency.Estimate(name, gender, country)?.Namesakes :
                Math.Max(NameFrequency.Estimate(name, Gender.Male, country)?.Namesakes ?? 0,
                    NameFrequency.Estimate(name, Gender.Female, country)?.Namesakes ?? 0)) / country.Profile.Population : null;

        string worldVersion = options.GetValueOrDefault("caseWorld", caseStudy ? "corrected" : "legacy");
        if (worldVersion is not ("corrected" or "legacy" or "legacy-audit")) throw new ArgumentException("Unknown Case world.");
        if (scoreItems && worldVersion != "corrected") throw new ArgumentException("Score items require the corrected Case world.");
        using var contextConfig = scoreItems ? JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "score-context.json"), token)) : null;
        if (contextConfig != null) digest += "/" + TableHash(Encoding.UTF8.GetBytes(contextConfig.RootElement.GetRawText()));
        bool corrected = worldVersion == "corrected";
        bool fit = !options.ContainsKey("model");
        if (scorecard && (fit || !options.ContainsKey("out"))) throw new ArgumentException("scorecard requires model=<095 fit> and out=<directory>.");
        int regression = cfg.GetProperty("regressionSeed").GetInt32();
        if (fit && (source != "world" || density != "population" || seed != regression || table != null))
            throw new ArgumentException("Use the population regression cuts for transfer.");
        using var saved = fit ? null : JsonDocument.Parse(await File.ReadAllBytesAsync(options["model"], token));
        var trained = saved?.RootElement ?? default;
        if (!fit && (trained.GetProperty("experiment").GetString() != (scoreItems ? "score-items" : bundle ? "case-world" : sharp ? "sharp-evidence" : bank ? "bank-mix" : answers ? "case-answers" : caseStudy ? "case-load" : fourth ? "fourth" : third ? "third" : "second") || trained.GetProperty("mode").GetString() != "fit" ||
            trained.GetProperty("parameterSha256").GetString() != digest || trained.GetProperty("dependence").GetDouble() != dependence ||
            trained.GetProperty("seed").GetInt32() != regression || trained.GetProperty("density").GetString() != "population"))
            throw new InvalidDataException("Incompatible regression fit.");
        if (!fit && corrected != (trained.TryGetProperty("caseWorld", out var version) && version.GetString() == "corrected")) throw new InvalidDataException("Incompatible Case world.");
        bool world = source == "world";
        object? populationAudit = null;
        IReadOnlyList<FunnelPopulation> populations = source switch
        {
            "world" => [PopulationWorld.Build(cases, profiles, seed, density, table, cfg, dependence, out populationAudit, caseStudy, NameShare, corrected)],
            "ofac" or "tw-cec" when table == null && density == "population" => await OpenData.FunnelAsync(Number("targets", "ofacTargets"), seed,
                options.GetValueOrDefault("work"), options.GetValueOrDefault("out"), token, source),
            _ => throw new ArgumentException("Invalid source or table.")
        };
        var training = third ? ReferencePopulation() : fit ? populations[0] : PopulationWorld.Build(trained.GetProperty("cases").GetInt32(), trained.GetProperty("requestedProfiles").GetInt32(),
            regression, "population", null, cfg, dependence);
        var frequencies = new Layers.Frequencies(training, cfg, NameShare, populationNames: true, corrected: corrected);
        CaseLoad.SharpRates? rates = null;
        if (sharp)
        {
            if (seed is >= 910001 and <= 910100) throw new ArgumentException("Reserved rate-training seed.");
            if (scoreItems && options.TryGetValue("rates", out var ratePath))
            {
                if (!fit) throw new ArgumentException("A frozen fit already contains the training rates.");
                using var rateReport = JsonDocument.Parse(await File.ReadAllBytesAsync(ratePath, token));
                var root = rateReport.RootElement;
                if (root.GetProperty("experiment").GetString() != "score-items" || root.GetProperty("mode").GetString() != "fit" ||
                    root.GetProperty("parameterSha256").GetString() != digest || root.GetProperty("dependence").GetDouble() != dependence ||
                    root.GetProperty("seed").GetInt32() != regression)
                    throw new InvalidDataException("Incompatible training-rate report.");
                rates = root.GetProperty("results").GetProperty("rates").Deserialize<CaseLoad.SharpRates>(JsonSerializerOptions.Web);
                if (rates is not { Corrected: true, PairsPerClass: 20000 }) throw new InvalidDataException("Missing corrected training rates.");
            }
            else if (fit)
            {
                var pairs = new CaseLoad.SharpSample(scoreItems);
                for (int batchSeed = 910001; !pairs.Complete; batchSeed++)
                {
                    if (batchSeed > 910100) throw new InvalidDataException("Insufficient rate-training pairs.");
                    var sample = PopulationWorld.Build(10000, 50000, batchSeed, "population", null, cfg, dependence, out _, true, NameShare, corrected);
                    CaseLoad.Run([sample], training, frequencies, cfg, extra!.RootElement, "world", "population", batchSeed, 50000,
                        digest, dependence, true, null, token, answers: true, bank: true, sample: pairs, worldVersion: worldVersion, scoreContext: contextConfig?.RootElement);
                }
                rates = pairs.Finish();
                if (scoreItems && options.TryGetValue("out", out var directory))
                {
                    Directory.CreateDirectory(directory);
                    var checkpoint = new { experiment = "score-items", mode = "fit", parameterSha256 = digest, dependence, seed, results = new { rates } };
                    var path = Path.Combine(directory, "score-training.json");
                    var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(checkpoint, JsonSerializerOptions.Web), token);
                        File.Move(temporary, path, true);
                    }
                    finally { File.Delete(temporary); }
                }
            }
            else rates = trained.GetProperty("results").GetProperty("rates").Deserialize<CaseLoad.SharpRates>(JsonSerializerOptions.Web)
                ?? throw new InvalidDataException("Missing sharp rates.");
        }
        if (caseStudy) return CaseLoad.Run(populations, training, frequencies, cfg, extra!.RootElement, source, density, seed, profiles, digest, dependence, fit, populationAudit, token, answers, saved?.RootElement, bank, options.GetValueOrDefault("shares"), rates, worldVersion: worldVersion, bundle: bundle, scoreContext: contextConfig?.RootElement, worldTable: table, scorecard: scorecard, approval: approval, tableHash: !scoreItems || table == null ? null : TableHash(await File.ReadAllBytesAsync(table, token)));
        if (fourth) return ReviewLoad.Run(populations, training, frequencies, cfg, extra!.RootElement, fit ? null : trained, source, density, seed, profiles, dependence, digest,
            table == null ? null : TableHash(await File.ReadAllBytesAsync(table, token)), populationAudit, token);
        if (third) return ThirdExperiment.Run(populations, training, frequencies, cfg, extra!.RootElement, fit ? null : trained, source, density, seed, profiles, dependence, digest,
            table == null ? null : TableHash(await File.ReadAllBytesAsync(table, token)), populationAudit, token);
        var excluded = Strings("unfindableKinds");
        var eligible = cfg.GetProperty("second").GetProperty("ambiguousKinds").EnumerateArray().Select(x => x.GetString()!).ToHashSet(StringComparer.Ordinal);
        var caps = cfg.GetProperty("capCurve").Deserialize<int[]>()!;
        var stages = new LayerStages(cfg, caps, legacyBaselines: false);
        var audit = new SecondAudit();
        int primary = cfg.GetProperty("primaryCap").GetInt32();
        foreach (var population in populations)
        {
            var lookup = population.Profiles.ToDictionary(p => p.ProfileKey);
            var targets = population.Queries.SelectMany(q => q.Own.Keys).ToHashSet(StringComparer.Ordinal);
            SecondScreen.Run(population, cfg, (q, pairs, timing) =>
            {
                var supplied = pairs.Where(p => q.Own.ContainsKey(p.Key)).ToDictionary(p => p.Key);
                var missing = new HashSet<string>();
                foreach (var (key, truth) in q.Own)
                {
                    if (truth != true) continue;
                    if (excluded.Contains(q.Kind) && !SecondScreen.HasNameOrDocument(q, lookup[key], cfg)) missing.Add(key);
                    supplied.TryGetValue(key, out var p);
                    if (p is null || p.Passes == 0) audit.Miss(q.Kind, SecondScreen.ExplainMiss(q, lookup[key], cfg, population.PublicationDate));
                    else if (p.Rank > primary) audit.Miss(q.Kind, "outside-cap/passes-" + p.Passes);
                    else if (p.Grade == 0 && !p.Document) audit.Miss(q.Kind, "L2-unrelated/passes-" + p.Passes);
                }
                stages.Add(q, pairs, missing, world, lookup.Count, timing);
                audit.Density(q, pairs, targets);
                var groups = LayerStages.Groups(q);
                foreach (var p in pairs.Where(p => p.Levels.Length > 0))
                {
                    bool own = q.Own.TryGetValue(p.Key, out var same), labelled = own || world;
                    bool? truth = own ? same : labelled ? false : null;
                    bool ambiguous = SecondAudit.Indistinguishable(q, p, own, eligible, out var check);
                    audit.Rule(q, p, truth, labelled, own, ambiguous, groups);
                    if (p.Direct == "REVIEW")
                        audit.Residual.Add(new(frequencies.Read(q.Subject, lookup[p.Key], p, truth), q.Kind, q.Edge, labelled, groups, ambiguous, check));
                }
            }, token);
        }
        // OFAC's held-out index has the same records as its full index, with fewer aliases.
        int size = populations.Select(p => p.Profiles.Count).Distinct().Single();
        var prior = size / cfg.GetProperty("formula").GetProperty("population").GetDouble();
        if (prior is <= 0 or >= 1) throw new ArgumentException("List size outside population.");
        var (report, cuts) = SecondMetrics.Run(audit.Residual, cfg, prior, fit ? null : trained.GetProperty("cuts"));
        var formula = new SecondFormula(cfg, prior);
        return new
        {
            experiment = "second",
            mode = fit ? "fit" : "frozen",
            source,
            density = world ? density : "official",
            seed,
            cases = populations.Sum(p => p.Queries.Count),
            requestedProfiles = world ? profiles : (int?)null,
            actualProfiles = size,
            dependence,
            prior,
            parameterSha256 = digest,
            tableSha256 = table == null ? null : TableHash(await File.ReadAllBytesAsync(table, token)),
            populations = populations.Select(p => new { cases = p.Queries.Count, p.SourceHash, p.PublicationDate }),
            diagnostics = audit.Diagnostics(world),
            populationAudit,
            groups = stages.Report(),
            cuts,
            residual = report,
            endToEnd = new { d = audit.Outcomes(stages, formula, "D", cuts.D), b = audit.Outcomes(stages, formula, "B", cuts.B) }
        };

        FunnelPopulation ReferencePopulation()
        {
            var rules = extra!.RootElement;
            int referenceSeed = rules.GetProperty("referenceSeed").GetInt32();
            if (seed == referenceSeed) throw new ArgumentException("The reference sample seed is reserved.");
            int size = rules.GetProperty("referenceProfiles").GetInt32();
            var reference = PopulationWorld.Build(1, size, referenceSeed, "population", null, cfg, dependence, out _, corrected: corrected);
            return new(reference.Profiles.TakeLast(size).ToArray(), []);
        }

        HashSet<string> Strings(string name) => cfg.GetProperty(name).EnumerateArray().Select(v => v.GetString()!).ToHashSet(StringComparer.Ordinal);
    }
}
