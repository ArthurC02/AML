using System.Globalization;
using System.Text;
using Aml.Api.IdentityAdjudication;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Infra.Cases.Txt;

namespace Aml.MatchEval;

internal sealed class BankCounts
{
    private readonly SortedDictionary<string, long> _values = new(StringComparer.Ordinal);

    internal void Add(string key, long amount = 1) => _values[key] = checked(_values.GetValueOrDefault(key) + amount);

    internal string Report()
    {
        var text = new StringBuilder("measurement\tcount\n");
        foreach (var (key, value) in _values)
            text.Append(key).Append('\t').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        return text.ToString();
    }
}

internal static class BankAgreement
{
    internal static void Write(IReadOnlyDictionary<string, string> options, CancellationToken token)
    {
        string output = Path.GetFullPath(options.GetValueOrDefault("out") ?? ".");
        string root = Path.GetFullPath(options["dir"]);
        RequirePhysicalPath(output);
        // The report must never replace an input or become a Case on a subsequent run.
        string relative = Path.GetRelativePath(root, output);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Choose an output directory outside the input.");
        var report = Run(options, token);
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(output);
        var destination = Path.Combine(output, "bank-agreement.tsv");
        var temporary = Path.Combine(output, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temporary, report);
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
        Console.Write(report);
    }

    internal static string Run(IReadOnlyDictionary<string, string> options, CancellationToken token)
    {
        var root = Path.GetFullPath(options["dir"]);
        RequirePhysicalPath(root);
        var date = options.TryGetValue("asOf", out var supplied) ? DateOnly.ParseExact(supplied, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : DateOnly.FromDateTime(DateTime.Today);
        var config = new ConfigurationBuilder();
        if (options.TryGetValue("nameFrequency", out var frequencyFile))
        {
            using var stream = File.OpenRead(frequencyFile);
            var parsed = new ConfigurationBuilder().AddJsonStream(stream).Build().GetSection("NameFrequency");
            if (!parsed.Exists()) throw new FormatException("Missing NameFrequency section.");
            config.AddInMemoryCollection(parsed.AsEnumerable());
        }
        if (options.TryGetValue("parameters", out var weights))
            config.AddInMemoryCollection(new Dictionary<string, string?> { [MatchWeightConfiguration.Key] = weights });
        var settings = config.Build();
        var names = NameFrequencyConfiguration.Read(settings);
        var parameters = MatchWeightConfiguration.Read(settings);
        var counts = new BankCounts();
        var pairs = new BankPairCounts();
        foreach (var kind in new[] { "cases/read", "cases/unreadable", "cases/skipped", "files/read", "files/unreadable", "files/skipped" })
            counts.Add(kind, 0);
        BankPairCounts.Initialize(counts);
        var topFiles = Directory.GetFiles(root);
        bool single = topFiles.Any(f => Path.GetFileName(f).StartsWith("案件資訊", StringComparison.Ordinal)
            && Path.GetExtension(f).ToLowerInvariant() is ".txt" or ".htm" or ".html");
        string[] folders = single ? [root] : Directory.GetDirectories(root);
        if (folders.Length == 0 && topFiles.Any(f => Path.GetFileName(f).StartsWith("客戶-", StringComparison.Ordinal)
            || ProfileFileNames.Parse(Path.GetFileName(f)) is not null))
        {
            single = true;
            folders = [root];
        }
        if (!single) counts.Add("files/skipped", topFiles.Length);
        foreach (var folder in folders)
        {
            token.ThrowIfCancellationRequested();
            CaseInput input;
            CaseAnalysis analysis;
            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                {
                    counts.Add("cases/skipped");
                    continue;
                }
                var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                Exception? failure = null;
                foreach (var path in single ? topFiles : Directory.GetFiles(folder))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var filename = Path.GetFileName(path);
                        if (DocumentSnapshots.IsFile(filename) || ListSearchFile.IsFile(filename))
                        {
                            counts.Add("files/skipped");
                            continue;
                        }
                        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        {
                            counts.Add("files/skipped");
                            failure ??= new IOException();
                            continue;
                        }
                        files.Add(filename, File.ReadAllBytes(path));
                        counts.Add("files/read");
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        counts.Add("files/unreadable");
                        failure ??= error;
                    }
                }
                if (failure is not null)
                {
                    Unreadable(counts, failure);
                    continue;
                }
                input = TxtCaseReader.ReadFiles(files);
                analysis = CaseAnalyzer.Analyze(input, date, CaseLoad.Stages(input), new(names, parameters));
            }
            catch (Exception error) when (error is not (OperationCanceledException or OutOfMemoryException))
            {
                Unreadable(counts, error);
                continue;
            }
            BankCaseCounts.Add(counts, input, analysis);
            pairs.Add(counts, input, analysis, date, names, parameters);
            counts.Add("cases/read");
        }
        pairs.Complete(counts);
        return counts.Report();
    }

    private static void Unreadable(BankCounts counts, Exception error)
    {
        counts.Add("cases/unreadable");
        counts.Add("cases/error/" + error.GetType().Name);
    }

    private static void RequirePhysicalPath(string directory)
    {
        for (var entry = new DirectoryInfo(directory); entry is not null; entry = entry.Parent)
        {
            if (entry.Exists && (entry.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("A linked directory cannot be used.");
        }
    }
}
