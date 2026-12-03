using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aml.MatchEval;

if (args is ["--world-worker"]) return WorldWorker.Serve();
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const string usage = "Aml.MatchEval decide|search|fuzzy|case|opendata|world|funnel|layers|second|third|fourth|case-load|case-answers|bank-mix|sharp-evidence|case-world|score-items|scorecard|approval-card|score-calibration|selfcheck [key=value ...] [out=<directory>]";
if (args is [] or ["--help"])
{
    Console.WriteLine(usage);
    return args.Length == 0 ? 2 : 0;
}

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
try
{
    var command = args[0];
    string[] allowed = command switch
    {
        "score-calibration" => ["runs"],
        "scorecard" or "approval-card" => ["cases", "profiles", "seed", "source", "targets", "work", "model", "table", "parameters", "density", "dependence"],
        "score-items" => ["cases", "profiles", "seed", "source", "targets", "work", "model", "table", "parameters", "density", "dependence", "shares", "rates"],
        "bank-mix" or "sharp-evidence" or "case-world" => ["caseWorld", "cases", "profiles", "seed", "source", "targets", "work", "model", "table", "parameters", "density", "dependence", "shares"],
        "case-load" or "case-answers" => ["caseWorld", "cases", "profiles", "seed", "source", "targets", "work", "model", "table", "parameters", "density", "dependence"],
        "second" or "third" or "fourth" => ["cases", "profiles", "seed", "source", "targets", "work", "model", "table", "parameters", "density", "dependence"],
        "layers" => ["cases", "profiles", "seed", "source", "targets", "work", "model", "table", "parameters"],
        "funnel" => ["cases", "profiles", "seed", "source", "targets", "work", "cuts"],
        "world" => ["cases", "seed", "edge", "table", "dump"],
        "decide" => ["set", "seed"],
        "search" => ["profiles", "targets", "top", "seed"],
        "fuzzy" => ["top", "seed", "set"],
        "case" => ["dir", "asOf"],
        "selfcheck" => [],
        "opendata" => ["source", "targets", "keep", "work", "seed"],
        _ => throw new FormatException("Invalid command or option.")
    };
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var arg in args.Skip(1))
    {
        var pair = arg.Split('=', 2);
        if (!(allowed.Contains(pair[0]) || pair[0] == "out") || pair.Length == 1 && arg != "keep" ||
            pair.Length == 2 && (pair[1].Length == 0 || pair[0] == "keep") || !options.TryAdd(pair[0], pair.Length == 1 ? "" : pair[1]))
            throw new FormatException("Invalid command or option.");
    }
    var watch = Stopwatch.StartNew();
    object result;
    switch (command)
    {
        case "selfcheck":
            await World.SelfCheckAsync(cancel.Token);
            using (var settings = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "second-parameters.json"), cancel.Token)))
            {
                SecondMetrics.SelfCheck(settings.RootElement);
                using var extra = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "third-parameters.json"), cancel.Token));
                var cfg = ThirdExperiment.Configure(settings.RootElement, extra.RootElement);
                LayerScreen.CheckStrictNames(cfg);
                LayerScreen.ThirdNames.SelfCheck(PopulationWorld.Build(30, 64, 17, "population", null, cfg, 5), cfg);
                var fixture = new WorldFields { Names = ["Fixture"], Address = cfg.GetProperty("residences")[0].GetString() + "17號", Title = "Manager", Employer = "Fixture Organization" };
                var input = Aml.Infra.Txt.TxtCaseReader.ReadFiles(WorldExport.Files(new(fixture, [fixture], [true]), "PEP", addressCountry: true));
                var profile = input.Profiles.Values.Single();
                CaseLoad.CheckReference(cfg, input.Subject, profile);
                if (input.Subject.Addresses.Single().Country != "TW" || !profile.AddressCountries.Contains("TW") ||
                    Aml.Core.Normalization.TaiwanAddresses.Key(profile.AddressLines!.Single()) != Aml.Core.Normalization.TaiwanAddresses.Key(fixture.Address) ||
                    input.Subject.Title != fixture.Title || !profile.Roles.Any(r => r.Title == fixture.Title && r.Organization == fixture.Employer))
                    throw new InvalidDataException("Generated address or role did not survive the product reader.");
            }
            CaseLoad.SelfCheck();
            ThirdExperiment.SelfCheck();
            LayerMetrics.SelfCheck();
            FunnelCuts.SelfCheck();
            Metrics.SelfCheck();
            Decide.SelfCheck();
            result = new { passed = true };
            break;
        case "score-calibration":
            result = ScoreCalibration.PoolFiles(options["runs"].Split('|', StringSplitOptions.RemoveEmptyEntries));
            break;
        case "score-items":
        case "approval-card":
        case "scorecard":
            result = await SecondExperiment.RunAsync(options, cancel.Token, third: true, caseStudy: true, answers: true, bank: true, sharp: true, scoreItems: true, scorecard: command is "scorecard" or "approval-card", approval: command == "approval-card");
            break;
        case "case-world":
            result = await SecondExperiment.RunAsync(options, cancel.Token, third: true, caseStudy: true, bank: true, sharp: true, bundle: true);
            break;
        case "sharp-evidence":
        case "bank-mix":
            result = await SecondExperiment.RunAsync(options, cancel.Token, third: true, caseStudy: true, answers: true, bank: true, sharp: command == "sharp-evidence");
            break;
        case "case-answers":
            result = await SecondExperiment.RunAsync(options, cancel.Token, third: true, caseStudy: true, answers: true);
            break;
        case "case-load":
            result = await SecondExperiment.RunAsync(options, cancel.Token, third: true, caseStudy: true);
            break;
        case "fourth":
            result = await SecondExperiment.RunAsync(options, cancel.Token, third: true, fourth: true);
            break;
        case "third":
            result = await SecondExperiment.RunAsync(options, cancel.Token, third: true);
            break;
        case "second":
            result = await SecondExperiment.RunAsync(options, cancel.Token);
            break;
        case "layers":
            result = await Layers.RunAsync(options, cancel.Token);
            break;
        case "funnel":
            result = await Funnel.RunAsync(options, cancel.Token);
            break;
        case "world":
            result = await World.RunAsync(options, cancel.Token);
            break;
        case "search":
            result = SearchMeasure.Run(options);
            break;
        case "opendata":
            result = await OpenData.RunAsync(options, cancel.Token);
            break;
        default:
            result = Decide.Run(command, options);
            break;
    }
    cancel.Token.ThrowIfCancellationRequested();
    var report = JsonSerializer.SerializeToElement(result, new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    });
    if (options.TryGetValue("out", out var directory))
    {
        Directory.CreateDirectory(directory);
        var dest = Path.Combine(directory, command + ".json");
        var temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temp, report.GetRawText() + "\n", cancel.Token);
            File.Move(temp, dest, true);
        }
        finally { File.Delete(temp); }
    }
    Console.WriteLine("measurement\tvalue");
    if (command is "scorecard" or "approval-card")
        Console.WriteLine($"cases\t{report.GetProperty("cases").GetInt32()}");
    else Print("", report);
    Console.WriteLine($"elapsed_seconds\t{watch.Elapsed.TotalSeconds:F3}");
    return 0;
}
catch (Exception e) when (e is not OutOfMemoryException)
{
    // Exception messages from the reader or network can contain input values.
    Console.Error.WriteLine($"Measurement failed ({e.GetType().Name}). See the command syntax and input schema in README.md.");
    return e is OperationCanceledException ? 130 : 2;
}

static void Print(string path, JsonElement value)
{
    switch (value.ValueKind)
    {
        case JsonValueKind.Object:
            foreach (var p in value.EnumerateObject())
                if (p.Name is not ("points" or "matchCuts" or "noMatchCuts" or "breakdown" or "roc" or "model" or "groups" or "calibration" or "endToEnd" or "grid" or "byKind")) Print(path.Length == 0 ? p.Name : path + "." + p.Name, p.Value);
            break;
        case JsonValueKind.Array:
            var i = 0;
            foreach (var item in value.EnumerateArray()) Print($"{path}[{i++}]", item);
            break;
        default:
            Console.WriteLine($"{path}\t{(value.ValueKind == JsonValueKind.Null ? "not defined" : value.ToString())}");
            break;
    }
}
