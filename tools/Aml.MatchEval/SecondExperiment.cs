using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists.NameStatistics;
using Aml.Core.SharedKernel;
using Aml.Infra.Cases.Txt;

namespace Aml.MatchEval;

internal static class SecondExperiment
{
    private static string Parameters => Path.Combine(AppContext.BaseDirectory, "case-parameters.json");

    private static JsonElement ReadParameters(string? path)
    {
        var defaults = JsonNode.Parse(File.ReadAllText(Parameters))!.AsObject();
        if (path == null) return JsonSerializer.SerializeToElement(defaults);
        var supplied = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        if (supplied["populationCohort"] is not JsonObject cohort)
            return JsonSerializer.SerializeToElement(supplied);
        // Earlier Case runs read a second-parameters file plus four fixed overrides from third-parameters.
        foreach (var key in new[] { "regressionSeed", "cases", "profiles", "ofacTargets", "l1DiceFloor", "primaryCap", "birthToleranceYears", "minPartialLength", "compoundSurnames" })
            defaults[key] = supplied[key]?.DeepClone() ?? throw new InvalidDataException("Missing Case parameter.");
        defaults["tailSurnameCount"] = cohort["tailSurnameCount"]?.DeepClone();
        defaults["dependence"] = cohort["dependence"]?.DeepClone();
        defaults["referenceNameFrequency"] = supplied["formula"]?["referenceNameFrequency"]?.DeepClone();
        return JsonSerializer.SerializeToElement(defaults);
    }

    internal static Task<object> RunAsync(Dictionary<string, string> options, bool answers, CancellationToken token) =>
        RunAsync(options, answers, null, token);

    /// <param name="world">fs-train only: changes the generated world (adds the text the product reads) before any Case is compared.</param>
    internal static async Task<object> RunAsync(Dictionary<string, string> options, bool answers, Action<FsCase>? collect, CancellationToken token,
        Func<FunnelPopulation, FunnelPopulation>? world = null)
    {
        var cfg = ReadParameters(options.GetValueOrDefault("parameters"));
        int Number(string key, string setting) => options.TryGetValue(key, out string? text)
            ? int.Parse(text, CultureInfo.InvariantCulture) : cfg.GetProperty(setting).GetInt32();
        string source = options.GetValueOrDefault("source", "world"), density = options.GetValueOrDefault("density", "population");
        int seed = Number("seed", "regressionSeed"), profiles = Number("profiles", "profiles"), cases = Number("cases", "cases");
        string? table = options.GetValueOrDefault("table");
        if (options.GetValueOrDefault("caseWorld", "corrected") != "corrected")
            throw new ArgumentException("The retained Case world is corrected.");
        var dependence = options.TryGetValue("dependence", out var raw) ? double.Parse(raw, CultureInfo.InvariantCulture)
            : cfg.GetProperty("dependence").GetDouble();
        var settings = NameFrequencySettings.TaiwanDefault with { DependenceFactor = dependence };
        if (!settings.IsValid) throw new ArgumentException("Invalid dependence factor.");
        var country = new NameFrequencyCountry(NameFrequencyProfiles.Taiwan, settings);
        double? NameShare(string name, Gender? gender) => country.Profile.Qualifies(name) ?
            (gender != null ? country.Judge(name, gender)?.Estimate.Namesakes :
                Math.Max(country.Judge(name, Gender.Male)?.Estimate.Namesakes ?? 0,
                    country.Judge(name, Gender.Female)?.Estimate.Namesakes ?? 0)) / country.Profile.Population : null;

        object? audit = null;
        IReadOnlyList<FunnelPopulation> populations = source switch
        {
            "world" => [PopulationWorld.Build(cases, profiles, seed, density, table, cfg, NameShare, out audit)],
            "ofac" or "tw-cec" when table == null && density == "population" => await OpenData.FunnelAsync(Number("targets", "ofacTargets"), seed,
                options.GetValueOrDefault("work"), options.GetValueOrDefault("out"), token, source),
            _ => throw new ArgumentException("Invalid source, density or table.")
        };
        if (world != null) populations = [.. populations.Select(world)];
        return CaseLoad.Run(populations, cfg, source, density, seed, profiles, audit, answers, table, collect, token);
    }

    internal static void SelfCheck()
    {
        using var config = JsonDocument.Parse(File.ReadAllBytes(Parameters));
        var cfg = config.RootElement;
        World.SelfCheck(cfg.GetProperty("tailSurnameCount").GetInt32());
        LayerScreen.CheckStrictNames(cfg);
        var fixture = new WorldFields { Names = ["Fixture"], Address = cfg.GetProperty("residences")[0].GetString() + "17號", Title = "Manager", Employer = "Fixture Organization" };
        var input = TxtCaseReader.ReadFiles(WorldExport.Files(new(fixture, [fixture], [true]), "PEP"));
        var profile = input.Profiles.Values.Single();
        FsTrainingCases.SelfCheck(input.Subject, profile);
        if (input.Subject.Addresses.Single().Country != "TW" || !profile.AddressCountries.Contains("TW") ||
            Aml.Core.SharedKernel.Normalization.Addresses.TaiwanAddresses.Key(profile.AddressLines!.Single()) != Aml.Core.SharedKernel.Normalization.Addresses.TaiwanAddresses.Key(fixture.Address) ||
            input.Subject.Title != fixture.Title || !profile.Roles.Any(r => r.Title == fixture.Title && r.Organization == fixture.Employer))
            throw new InvalidDataException("Generated address or role did not survive the product reader.");
    }
}
