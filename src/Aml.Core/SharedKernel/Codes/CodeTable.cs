namespace Aml.Core.SharedKernel.Codes;

public sealed record CodeEntry(string Code, string Kind, string Name, string Description, string Rule, string Doc)
{
    public static implicit operator CodeEntry((string Kind, string Code, string Name, string Description, string Rule, string Doc) row) =>
        new(row.Code, row.Kind, row.Name, row.Description, row.Rule, row.Doc);
}

public sealed class CodeTable
{
    private readonly ILookup<string, CodeEntry> _byCode;

    public CodeTable(IReadOnlyDictionary<Type, string> enumKinds, IEnumerable<CodeEntry> rows)
    {
        EnumKinds = enumKinds;
        All = rows.OrderBy(e => e.Kind, StringComparer.Ordinal).ToDictionary(e => (e.Kind, e.Code));
        _byCode = All.Values.ToLookup(e => e.Code, StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<Type, string> EnumKinds { get; }

    public IReadOnlyDictionary<(string Kind, string Code), CodeEntry> All { get; }

    public static string Key(string value) => value.Split('（', ':')[0].Trim();

    public IReadOnlyList<CodeEntry> Entries(string value) => [.. _byCode[Key(value)]];

    public CodeEntry? Find(string value) => Entries(value) switch
    {
        [] => null,
        [var entry] => entry,
        var several => throw new InvalidOperationException($"{Key(value)} is a code of several kinds ({string.Join(", ", several.Select(e => e.Kind))}); name the kind."),
    };

    public CodeEntry? Find(string kind, string value) => All.GetValueOrDefault((kind, Key(value)));

    public CodeEntry? Find<T>(T value) where T : struct, Enum =>
        (EnumKinds.TryGetValue(typeof(T), out var kind) ? Find(kind, EnumCodes.Code(value)) : null) ?? Find(EnumCodes.Code(value));

    public string Worded(string value) => Worded(Find(value), value);

    public string Worded<T>(T value) where T : struct, Enum => Worded(Find(value), EnumCodes.Code(value));

    public string Name<T>(T value) where T : struct, Enum => Find(value)?.Name ?? EnumCodes.Code(value);

    private static string Worded(CodeEntry? entry, string value) => entry is null ? value : $"{entry.Name}（{value}）";
}
