namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

/// <summary>A column as deploy/cloud/facts.tf defines it; Fields are a RECORD's own columns.</summary>
internal abstract record FactColumn(string Name, string Type, string Mode, IReadOnlyList<FactColumn> Fields)
{
    public const string Text = "STRING", Whole = "INTEGER", Flag = "BOOLEAN", Instant = "TIMESTAMP", Group = "RECORD";
    public const string Required = "REQUIRED", Optional = "NULLABLE", Repeated = "REPEATED";

    /// <summary>A repeated group: each item its own columns.</summary>
    public static FactColumn<T> Records<T, TItem>(string name, Func<T, IEnumerable<TItem>> items, params FactColumn<TItem>[] fields) =>
        new(name, Group, Repeated, source => items(source).Select(item => Row(fields, item)).ToList()) { Fields = fields };

    public static IReadOnlyDictionary<string, object?> Row<T>(IEnumerable<FactColumn<T>> columns, T source) => columns.ToDictionary(c => c.Name, c => c.Of(source));
}

internal sealed record FactColumn<T>(string Name, string Type, string Mode, Func<T, object?> Value) : FactColumn(Name, Type, Mode, [])
{
    public object? Of(T source) =>
        Value(source) ?? (Mode == Optional ? null : throw new InvalidDataException($"The page has no value for {Name}, which its row must have."));
}
