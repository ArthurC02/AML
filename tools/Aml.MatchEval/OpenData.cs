using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Microsoft.VisualBasic.FileIO;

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
        return WithSnapshotAsync<object>(source, options.GetValueOrDefault("work"), options.GetValueOrDefault("out"),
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

    private static async Task<T> WithSnapshotAsync<T>(string? source, string? work, string? output, bool retain,
        Func<Snapshot, string, DateOnly?, long, T> measure, CancellationToken token)
    {
        var uri = source switch
        {
            "ofac" => new Uri(OfacUrl),
            "tw-moda" => new Uri(TaiwanUrl),
            "tw-cec" when !retain => new Uri(CecUrl),
            _ => throw new ArgumentException("Invalid source or retention option")
        };
        var parent = new DirectoryInfo(work ?? Path.GetTempPath());
        if (!parent.Exists) throw new ArgumentException("work must be an existing directory");
        if (output is not null)
        {
            for (var directory = new DirectoryInfo(output); directory is not null; directory = directory.Parent)
                if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new ArgumentException("out must have no linked ancestors");
            var relative = Path.GetRelativePath(output, parent.FullName);
            if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new ArgumentException("work must be outside out");
        }
        for (var dir = parent; dir is not null; dir = dir.Parent)
        {
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0 || Path.Exists(Path.Combine(dir.FullName, ".git")))
                throw new ArgumentException("work must be outside a checkout and without linked ancestors");
        }
        var folder = parent.CreateSubdirectory("aml-matcheval-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder.FullName, "source");
        var catalogue = Path.Combine(folder.FullName, "catalogue");
        bool keep = false;
        try
        {
            var lastModified = await Fetch(uri, file, token, source == "tw-cec" ? 160 * 1024 * 1024 : MaxBytes);
            DateOnly? published = null;
            if (source == "tw-moda")
            {
                await Fetch(new Uri(TaiwanCatalogue), catalogue, token);
                using var metadata = JsonDocument.Parse(await File.ReadAllBytesAsync(catalogue, token));
                published = DateOnly.ParseExact(metadata.RootElement.GetProperty("result").GetProperty("publishedDate").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            using var input = File.OpenRead(file);
            var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(input, token));
            input.Position = 0;
            var data = source switch { "ofac" => ReadOfac(input), "tw-cec" => ReadCec(input, lastModified), _ => ReadTaiwan(input, lastModified ?? published) };
            if (data.People.Count < 2) throw new InvalidDataException("Too few individuals to benchmark.");
            var result = measure(data, hash, published ?? data.Date, input.Length);
            keep = retain;
            return result;
        }
        finally
        {
            Finish(folder, file, catalogue, keep);
        }
    }

    private static void Finish(DirectoryInfo folder, string file, string catalogue, bool keep)
    {
        long bytes = File.Exists(file) ? new FileInfo(file).Length : 0;
        if (File.Exists(catalogue)) bytes += new FileInfo(catalogue).Length;
        if (!keep)
        {
            try
            {
                File.Delete(file);
                File.Delete(catalogue);
                folder.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"work cleanup incomplete: {folder.FullName}");
                throw;
            }
        }
        Console.WriteLine(FormattableString.Invariant($"work {(keep ? "kept" : "removed")} {folder.FullName}; bytes freed {(keep ? 0 : bytes)}"));
    }

    private static async Task<DateOnly?> Fetch(Uri uri, string file, CancellationToken token, int maxBytes = MaxBytes)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        for (int i = 0; i < 4; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("Aml.MatchEval/1.0");
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var next = response.Headers.Location;
                if (next is null || !next.IsAbsoluteUri || next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0 ||
                    !(next.Host == uri.Host || (uri.Host == "sanctionslistservice.ofac.treas.gov" && next.Host == "wc2h-sls-prod-public-published.s3.us-gov-west-1.amazonaws.com")))
                    throw new InvalidDataException("Unexpected publisher redirect.");
                uri = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > maxBytes) throw new InvalidDataException("Source exceeds download limit.");
            using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            byte[] buffer = new byte[81920];
            int count;
            while ((count = await stream.ReadAsync(buffer, timeout.Token)) > 0)
            {
                if (output.Length + count > maxBytes) throw new InvalidDataException("Source exceeds download limit.");
                await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token);
            }
            return response.Content.Headers.LastModified is { } date ? DateOnly.FromDateTime(date.UtcDateTime) : null;
        }
        throw new InvalidDataException("Too many publisher redirects.");
    }

    private static Snapshot ReadOfac(Stream input)
    {
        using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxBytes });
        var root = XDocument.Load(reader).Root ?? throw new InvalidDataException();
        if (root.Name.LocalName != "sdnList") throw new InvalidDataException("Unexpected OFAC XML root.");
        var ns = root.Name.Namespace;
        string Value(XElement e, string key) => ((string?)e.Element(ns + key))?.Trim() ?? "";
        string Name(XElement e) => (Value(e, "firstName") + " " + Value(e, "lastName")).Trim();
        var people = new List<Person>();
        foreach (var entry in root.Elements(ns + "sdnEntry").Where(e => Value(e, "sdnType") == "Individual"))
        {
            List<string> names = [Name(entry), .. entry.Descendants(ns + "aka").Select(Name)];
            var dates = entry.Descendants(ns + "dateOfBirthItem").Select(e => Birth(Value(e, "dateOfBirth"))).OfType<PartialDate>().Distinct().ToArray();
            var countries = entry.Descendants().Where(e => e.Name == ns + "nationality" || e.Name == ns + "citizenship")
                .Select(e => SourceValues.Country(Value(e, "country"))).OfType<string>().Distinct().ToArray();
            var docs = entry.Descendants(ns + "id").Where(e => Value(e, "idType") == "Passport" && Value(e, "idNumber").Length > 0)
                .Select(e => new PartyIdentification("PASSPORT", Value(e, "idNumber"), SourceValues.Country(Value(e, "idCountry")))).ToArray();
            var profile = Profile(people.Count, names, dates, countries, SourceValues.Gender(Value(entry, "gender")), docs);
            if (profile.Names.Count > 0) people.Add(new(profile, Value(entry, "lastName")));
        }
        var pub = (string?)root.Element(ns + "publshInformation")?.Element(ns + "Publish_Date");
        var date = DateOnly.ParseExact(pub ?? "", ["MM/dd/yyyy", "M/d/yyyy"], CultureInfo.InvariantCulture);
        return new(people, date);
    }

    private static PartialDate? Birth(string value)
    {
        if (DateOnly.TryParseExact(value, ["dd MMM yyyy", "d MMM yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            return new(d.Year, d.Month, d.Day);
        if (DateOnly.TryParseExact(value, "MMM yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
            return new(d.Year, d.Month);
        return value.Length == 4 && value.All(char.IsAsciiDigit) ? PartialDate.Parse(value) : null;
    }

    private static Snapshot ReadCec(Stream input, DateOnly? modified)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read, true, Encoding.GetEncoding(950));
        var member = zip.Entries.Single(e => e.FullName.EndsWith("/2022-111年地方公職人員選舉/V1/elcand.csv", StringComparison.Ordinal));
        if (member.Length > 8 * 1024 * 1024) throw new InvalidDataException("Unexpected CEC member size.");
        using var csv = new TextFieldParser(member.Open(), new UTF8Encoding(false, true));
        csv.SetDelimiters(",");
        var people = new List<Person>();
        while (!csv.EndOfData)
        {
            var row = csv.ReadFields() ?? throw new InvalidDataException();
            if (row.Length < 14 || string.IsNullOrWhiteSpace(row[6])) throw new InvalidDataException("Unexpected CEC schema.");
            var name = row[6].Trim();
            var gender = row[8] switch { "1" => Gender.Male, "2" => Gender.Female, _ => (Gender?)null };
            var stamp = row[9].Trim();
            PartialDate? birth = null;
            if (stamp.Length is 3 or 7 && int.TryParse(stamp.AsSpan(0, 3), out int roc) && roc > 0)
            {
                int year = 1911 + roc;
                birth = new(year);
                if (stamp.Length == 7 && DateOnly.TryParseExact(year.ToString(CultureInfo.InvariantCulture) + stamp[3..], "yyyyMMdd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) birth = new(year, d.Month, d.Day);
            }
            var profile = Profile(people.Count, [name], birth.HasValue ? [birth.Value] : [], [], gender, []);
            // The file has a full name only. A Han prefix supports a constructed prefix-sharing probe.
            string prefix = Aml.Core.PartiesAndLists.NameStatistics.NameFrequencyProfiles.Taiwan.Qualifies(name)
                ? name.EnumerateRunes().First().ToString() : "";
            people.Add(new(profile, prefix));
        }
        return new(people, modified, PrefixOnly: true);
    }

    private static Snapshot ReadTaiwan(Stream input, DateOnly? modified)
    {
        using var json = JsonDocument.Parse(input);
        var rows = json.RootElement.EnumerateArray().ToArray();
        var term = rows.Max(r => int.Parse(r.GetProperty("屆期").GetString()!, CultureInfo.InvariantCulture));
        var people = new List<Person>();
        foreach (var row in rows.Where(r => int.Parse(r.GetProperty("屆期").GetString()!, CultureInfo.InvariantCulture) == term))
        {
            var name = row.GetProperty("姓名").GetString()?.Trim();
            if (string.IsNullOrEmpty(name)) continue;
            var profile = Profile(people.Count, [name], [], [], null, []);
            people.Add(new(profile, name[..1]));
        }
        return new(people, modified);
    }

    private static SourceProfile Profile(int i, IEnumerable<string> names, PartialDate[] dates, string[] countries, Gender? gender, PartyIdentification[] docs)
        => new(ProfileKey.Of("DJ:" + i.ToString(CultureInfo.InvariantCulture)), gender, names.Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            dates, countries, [], [], [], [], [], null, [], [], docs);
}
