using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Aml.MatchEval;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const string usage = "Aml.MatchEval decide|search|fuzzy|case|opendata|case-load|case-answers|fs-train|selfcheck [key=value ...] [out=<directory>]";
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
        "case-load" or "case-answers" => ["cases", "profiles", "seed", "source", "targets", "work", "table", "density", "caseWorld", "parameters", "dependence"],
        "fs-train" => ["cases", "profiles", "trainingSeeds", "calibrationSeeds", "testSeeds", "minimum", "version", "text"],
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
            FsFit.SelfCheck();
            FsThresholds.SelfCheck();
            FsTextWorld.SelfCheck();
            await FsTrain.CheckReleasedSet(cancel.Token);
            SecondExperiment.SelfCheck();
            CaseLoad.SelfCheck();
            Metrics.SelfCheck();
            Decide.SelfCheck();
            result = new { passed = true };
            break;
        case "fs-train":
            result = await FsTrain.RunAsync(options, cancel.Token);
            break;
        case "case-load":
        case "case-answers":
            result = await SecondExperiment.RunAsync(options, command == "case-answers", cancel.Token);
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
    Print("", report);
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
                if (p.Name != "points") Print(path.Length == 0 ? p.Name : path + "." + p.Name, p.Value);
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
