using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Aml.Core.PartiesAndLists.Profiles;

namespace Aml.MatchEval;

internal static partial class OpenData
{
    private const int MaxBytes = 64 * 1024 * 1024;
    private const string CecUrl = "https://data.cec.gov.tw/選舉資料庫/votedata.zip";
    private const string OfacUrl = "https://sanctionslistservice.ofac.treas.gov/api/PublicationPreview/exports/SDN.XML";
    private const string TaiwanUrl = "https://www-api.moda.gov.tw/OpenData/Files/9313";
    private const string TaiwanCatalogue = "https://data.gov.tw/api/v2/rest/dataset/162092";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false });

    private sealed record Person(SourceProfile Profile, string Surname);
    private sealed record Snapshot(List<Person> People, DateOnly? Date, bool PrefixOnly = false);

    internal static Task<object> RunAsync(IReadOnlyDictionary<string, string> options, CancellationToken token)
    {
        var source = options.GetValueOrDefault("source");
        var seed = int.Parse(options.GetValueOrDefault("seed", "20261202"), CultureInfo.InvariantCulture);
        var targets = int.Parse(options.GetValueOrDefault("targets", "100"), CultureInfo.InvariantCulture);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(targets);
        return WithSnapshotAsync<object>(source, options,
            options.ContainsKey("keep"), (data, hash, published, bytes) => new
            {
                source,
                sha256 = hash,
                publicationDate = published,
                sourceBytes = bytes,
                individuals = data.People.Count,
                seed,
                result = Measure(data, targets, seed, token)
            }, token);
    }

    private static async Task<T> WithSnapshotAsync<T>(string? source, IReadOnlyDictionary<string, string> options, bool retain,
        Func<Snapshot, string, DateOnly?, long, T> measure, CancellationToken token)
    {
        var uri = source switch
        {
            "ofac" => new Uri(OfacUrl),
            "tw-moda" => new Uri(TaiwanUrl),
            "tw-cec" when !retain => new Uri(CecUrl),
            _ => throw new ArgumentException("Invalid source or retention option")
        };
        var parent = Workspace(options.GetValueOrDefault("work"), options.GetValueOrDefault("out"));
        var folder = parent.CreateSubdirectory("aml-matcheval-" + Guid.NewGuid().ToString("N"));
        var keep = false;
        try
        {
            var result = await Download(uri, folder.FullName, measure, token);
            keep = retain;
            return result;
        }
        finally { Finish(folder, keep); }
    }

    private static DirectoryInfo Workspace(string? work, string? output)
    {
        var parent = new DirectoryInfo(work ?? Path.GetTempPath());
        if (!parent.Exists) throw new ArgumentException("work must be an existing directory");
        if (output is not null) CheckOutput(parent, output);
        if (Ancestors(parent).Any(dir => (dir.Attributes & FileAttributes.ReparsePoint) != 0 || Path.Exists(Path.Combine(dir.FullName, ".git"))))
            throw new ArgumentException("work must be outside a checkout and without linked ancestors");
        return parent;
    }

    private static IEnumerable<DirectoryInfo> Ancestors(DirectoryInfo directory)
    {
        for (var dir = directory; dir is not null; dir = dir.Parent) yield return dir;
    }

    private static void CheckOutput(DirectoryInfo parent, string output)
    {
        if (Ancestors(new DirectoryInfo(output)).Any(dir => dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0))
            throw new ArgumentException("out must have no linked ancestors");
        var relative = Path.GetRelativePath(output, parent.FullName);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("work must be outside out");
    }

    private static async Task<T> Download<T>(Uri uri, string folder, Func<Snapshot, string, DateOnly?, long, T> measure, CancellationToken token)
    {
        var file = Path.Combine(folder, "source");
        var date = await Fetch(uri, file, token, uri.OriginalString == CecUrl ? 160 * 1024 * 1024 : MaxBytes);
        var published = uri.OriginalString == TaiwanUrl ? await PublicationDate(Path.Combine(folder, "catalogue"), token) : null;
        using var input = File.OpenRead(file);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token));
        input.Position = 0;
        var data = uri.OriginalString switch
        {
            OfacUrl => ReadOfac(input),
            TaiwanUrl => ReadTaiwan(input, date ?? published),
            _ => ReadCec(input, date)
        };
        if (data.People.Count < 2) throw new InvalidDataException("Too few individuals to benchmark.");
        return measure(data, hash, published ?? data.Date, input.Length);
    }

    private static async Task<DateOnly?> PublicationDate(string catalogue, CancellationToken token)
    {
        await Fetch(new Uri(TaiwanCatalogue), catalogue, token);
        using var metadata = JsonDocument.Parse(await File.ReadAllBytesAsync(catalogue, token));
        return DateOnly.ParseExact(metadata.RootElement.GetProperty("result").GetProperty("publishedDate").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static void Finish(DirectoryInfo folder, bool keep)
    {
        var file = Path.Combine(folder.FullName, "source");
        var catalogue = Path.Combine(folder.FullName, "catalogue");
        long bytes = File.Exists(file) ? new FileInfo(file).Length : 0;
        if (File.Exists(catalogue)) bytes += new FileInfo(catalogue).Length;
        try
        {
            if (!keep)
            {
                File.Delete(file);
                File.Delete(catalogue);
                folder.Delete();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"work cleanup incomplete: {folder.FullName}");
            throw;
        }
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"work {(keep ? "kept" : "removed")} {folder.FullName}; bytes freed {(keep ? 0 : bytes)}"));
    }

    private static async Task<DateOnly?> Fetch(Uri uri, string file, CancellationToken token, int maxBytes = MaxBytes)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        return await Download(uri, 4);

        async Task<DateOnly?> Download(Uri address, int attempts)
        {
            if (attempts == 0) throw new InvalidDataException("Too many publisher redirects.");
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd("Aml.MatchEval/1.0");
            Uri next;
            using (var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
            {
                if (response.StatusCode is not (HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                    return await Save(response, file, maxBytes, timeout.Token);
                next = PublisherRedirect(address, response.Headers.Location);
            }
            return await Download(next, attempts - 1);
        }
    }

    private static Uri PublisherRedirect(Uri uri, Uri? next)
    {
        if (next is null || !next.IsAbsoluteUri || next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0 ||
            !(next.Host == uri.Host || (uri.Host == "sanctionslistservice.ofac.treas.gov" && next.Host == "wc2h-sls-prod-public-published.s3.us-gov-west-1.amazonaws.com")))
            throw new InvalidDataException("Unexpected publisher redirect.");
        return next;
    }

    private static async Task<DateOnly?> Save(HttpResponseMessage response, string file, int maxBytes, CancellationToken token)
    {
        response.EnsureSuccessStatusCode();
        CheckSize(response.Content.Headers.ContentLength, maxBytes);
        using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var stream = await response.Content.ReadAsStreamAsync(token);
        byte[] buffer = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(buffer, token)) > 0)
        {
            CheckSize(output.Length + count, maxBytes);
            await output.WriteAsync(buffer.AsMemory(0, count), token);
        }
        return response.Content.Headers.LastModified is { } date ? DateOnly.FromDateTime(date.UtcDateTime) : null;
    }

    private static void CheckSize(long? length, int maxBytes)
    {
        if (length > maxBytes) throw new InvalidDataException("Source exceeds download limit.");
    }
}
