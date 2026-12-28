using System.Text.Json;
using static EvidenceOrder;

internal sealed class EvidenceOrderReport
{
    private static readonly JsonSerializerOptions Strict = new()
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    private sealed record Query(string Route, EvidenceOrder Input, int? Start, int? End)
    {
        internal void Validate()
        {
            if (Route is not ("profile" or "page") || Input?.Text is null || Input.Terms is not { Length: > 0 }
                || Input.Terms.Any(string.IsNullOrWhiteSpace) || (Input.Name is null ? Route == "profile" : string.IsNullOrWhiteSpace(Input.Name))
                || Start.HasValue != End.HasValue || Start < 0 || End > Input.Text.Length || End <= Start)
                throw new InvalidDataException();
        }
    }

    private int rows, missing, references, first, second;
    private long units;

    internal static void Read(string file)
    {
        var groups = new Dictionary<(string Route, string Method), EvidenceOrderReport>();
        foreach (var line in File.ReadLines(file))
        {
            var query = JsonSerializer.Deserialize<Query>(line, Strict) ?? throw new InvalidDataException();
            query.Validate();
            Measure(query, groups);
        }
        if (groups.Count == 0) throw new InvalidDataException();
        foreach (var (key, value) in groups) value.Print(key.Route, key.Method);
    }

    internal static void CheckFields()
    {
        const string wrongCase = """{"Route":"profile","Input":{"Text":"甲","Name":"甲","Terms":["聲押"]},"start":0,"end":1}""";
        try
        {
            JsonSerializer.Deserialize<Query>(wrongCase, Strict);
        }
        catch (JsonException)
        {
            return;
        }
        throw new InvalidDataException();
    }

    private static void Measure(Query query, Dictionary<(string, string), EvidenceOrderReport> groups)
    {
        var input = query.Input;
        var spans = input.Original();
        void Record(string method, IEnumerable<Sentence> order)
        {
            var key = (query.Route, method);
            groups.TryAdd(key, new());
            groups[key].Add(query, order);
        }
        Record("source", spans);
        Record("raw", input.Rank(spans, false));
        var folded = input.Rank(spans, true).ToArray();
        Record("folded", folded);
        Record("named", input.Named(folded));
    }

    private void Add(Query query, IEnumerable<Sentence> order)
    {
        rows++;
        if (query.Start.HasValue) references++;
        if (query.Input.Name is null)
        {
            missing++;
            return;
        }
        var top = order.Take(2).ToArray();
        units += top.Sum(s => s.End - s.Start);
        bool Contains(Sentence s) => s.Start <= query.Start && query.End <= s.End;
        if (top.Take(1).Any(Contains)) first++;
        if (top.Any(Contains)) second++;
    }

    private void Print(string route, string method) =>
        Console.WriteLine($"{route} {method} queries={rows} missing={missing} references={references} top1={first} top2={second} units={units}");
}
