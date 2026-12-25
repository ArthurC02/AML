namespace Aml.Infra.PublicTextReading.GoogleCloud.Facts;

/// <summary>The SQL that adds rows given as one JSON array a table, in a parameter of the table's name, and that removes a document.</summary>
internal static class FactStatements
{
    public const string DocumentKey = "document_key";
    public const string Tombstone = "tombstone";
    public const string Reason = "reason";

    /// <summary>All the tables' rows or none: an error before the commit rolls the transaction back.</summary>
    public static string Transaction(IEnumerable<string> statements) => $"BEGIN TRANSACTION;\n{string.Concat(statements)}COMMIT TRANSACTION;";

    private static string Named(FactStoreSettings settings, string table) => $"`{settings.Project}.{settings.Dataset}.{table}`";

    /// <summary>Every partition named, as a table that requires a partition filter wants.</summary>
    public static string Delete(FactStoreSettings settings, string table, string? partition) =>
        $"DELETE FROM {Named(settings, table)} WHERE {(partition is null ? "" : $"`{partition}` >= TIMESTAMP '1970-01-01' AND ")}`{DocumentKey}` = @{DocumentKey};\n";

    /// <summary>The tombstone of the latest removal, in whatever order they come.</summary>
    public static string Bury(FactStoreSettings settings, string at) =>
        $"""
        IF EXISTS (SELECT 1 FROM {Named(settings, Tombstone)} WHERE `{DocumentKey}` = @{DocumentKey} AND `removed_at` < TIMESTAMP '{at}') THEN
        DELETE FROM {Named(settings, Tombstone)} WHERE `{DocumentKey}` = @{DocumentKey};
        END IF;
        INSERT INTO {Named(settings, Tombstone)} (`{DocumentKey}`, `removed_at`, `{Reason}`)
        SELECT @{DocumentKey}, TIMESTAMP '{at}', @{Reason} FROM UNNEST([1])
        WHERE NOT EXISTS (SELECT 1 FROM {Named(settings, Tombstone)} WHERE `{DocumentKey}` = @{DocumentKey});

        """.ReplaceLineEndings("\n");

    /// <summary>A reading's statements, unless the document was removed at or after its instant.</summary>
    public static IEnumerable<string> UnlessRemovedSince(FactStoreSettings settings, string at, IEnumerable<string> statements) =>
        Unless($"{Named(settings, Tombstone)} WHERE `removed_at` >= TIMESTAMP '{at}'", statements);

    /// <summary>A removal's statements, unless the document was read again after its instant.</summary>
    public static IEnumerable<string> UnlessReadSince(FactStoreSettings settings, string at, IEnumerable<string> statements) =>
        Unless($"{Named(settings, FactTables.Document.Name)} WHERE `{FactTables.Document.Partition}` > TIMESTAMP '{at}'", statements);

    private static IEnumerable<string> Unless(string rows, IEnumerable<string> statements) =>
        [$"IF NOT EXISTS (SELECT 1 FROM {rows} AND `{DocumentKey}` = @{DocumentKey}) THEN\n", .. statements, "END IF;\n"];

    /// <summary>Only where there is one: a DELETE of nothing would still conflict with another document's.</summary>
    public static string Unbury(FactStoreSettings settings) =>
        $"IF EXISTS (SELECT 1 FROM {Named(settings, Tombstone)} WHERE `{DocumentKey}` = @{DocumentKey}) THEN\n{Delete(settings, Tombstone, partition: null)}END IF;\n";

    /// <summary>Adds only the rows the reading does not have yet.</summary>
    /// <param name="at">Written into the text as a constant: only then does BigQuery read one partition.</param>
    public static string Insert(FactStoreSettings settings, FactTable table, string at)
    {
        var target = Named(settings, table.Name);
        return $"""
            INSERT INTO {target} ({string.Join(", ", table.Columns.Select(c => $"`{c.Name}`"))})
            SELECT {string.Join(", ", table.Columns.Select(c => Read(c, "r")))}
            FROM UNNEST(JSON_QUERY_ARRAY(@{table.Name})) AS r
            WHERE {Read(table.Columns.Single(c => c.Name == table.RowKey), "r")} NOT IN (
              SELECT `{table.RowKey}` FROM {target} WHERE {(table.Partition is null ? "" : $"`{table.Partition}` = TIMESTAMP '{at}' AND ")}`{DocumentKey}` = @{DocumentKey});

            """.ReplaceLineEndings("\n");
    }

    private static string Read(FactColumn column, string row) => (column.Mode, column.Type) switch
    {
        (FactColumn.Repeated, FactColumn.Group) => $"ARRAY(SELECT AS STRUCT {string.Join(", ", column.Fields.Select(f => $"{Read(f, "f")} AS `{f.Name}`"))} "
            + $"FROM UNNEST(JSON_QUERY_ARRAY({row}, '$.{column.Name}')) AS f WITH OFFSET AS i ORDER BY i)",
        (FactColumn.Repeated, _) => $"JSON_VALUE_ARRAY({row}, '$.{column.Name}')",
        (_, FactColumn.Whole) => $"CAST(JSON_VALUE({row}, '$.{column.Name}') AS INT64)",
        (_, FactColumn.Flag) => $"CAST(JSON_VALUE({row}, '$.{column.Name}') AS BOOL)",
        (_, FactColumn.Instant) => $"CAST(JSON_VALUE({row}, '$.{column.Name}') AS TIMESTAMP)",
        _ => $"JSON_VALUE({row}, '$.{column.Name}')",
    };
}
