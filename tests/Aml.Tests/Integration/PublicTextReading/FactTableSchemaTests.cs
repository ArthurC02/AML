using System.Text.RegularExpressions;
using Aml.Infra.PublicTextReading.GoogleCloud.Facts;

namespace Aml.Tests.Integration.PublicTextReading;

/// <summary>The rows written and the tables defined (deploy/cloud) are one schema.</summary>
[Integration(typeof(FactTables), typeof(FactColumn))]
public partial class FactTableSchemaTests
{
    private static readonly FactTable[] Tables = [FactTables.Document, FactTables.Extraction, FactTables.Person, FactTables.Event, FactTables.NameKey];

    [Theory]
    [InlineData("document", 14)]
    [InlineData("extraction", 10)]
    [InlineData("person", 21)]
    [InlineData("event", 14)]
    [InlineData("name_key", 2)]
    public void The_columns_written_are_the_table_s_by_name_type_and_mode(string name, int columns)
    {
        var table = Tables.Single(t => t.Name == name);
        var defined = Definition(name);

        Assert.Equal(columns, table.Columns.Count);
        Assert.Equal(Defined(defined), table.Columns.SelectMany(c => c.Fields.Select(f => Line($"{c.Name}.", f)).Prepend(Line("", c))));
        if (table.Partition is null) Assert.DoesNotContain("time_partitioning", defined, StringComparison.Ordinal);
        else Assert.Matches($"""field\s*=\s*"{table.Partition}"\s""", defined);
        Assert.Matches($"""clustering\s*=\s*\["{(table.Partition is null ? "name_key" : "document_key")}"\]""", defined);
    }

    private static string Line(string within, FactColumn column) => $"{within}{column.Name} {column.Type} {column.Mode}";

    // A record's fields follow it, one level deep, until the list closes.
    private static List<string> Defined(string definition)
    {
        var within = "";
        var lines = new List<string>();
        foreach (Match m in ColumnOrClose().Matches(definition[definition.IndexOf("jsonencode(", StringComparison.Ordinal)..]))
        {
            if (m.Groups["name"].Success) lines.Add($"{within}{m.Groups["name"].Value} {m.Groups["type"].Value} {m.Groups["mode"].Value}");
            within = m.Groups["fields"].Success ? $"{m.Groups["name"].Value}." : m.Value == "]" ? "" : within;
        }
        return lines;
    }

    private static string Definition(string table)
    {
        var all = string.Concat(Directory.GetFiles(Path.Combine(RepositoryRoot(), "deploy", "cloud"), "*.tf").Select(File.ReadAllText)).ReplaceLineEndings("\n");
        return Assert.Single(Regex.Matches(all, $$"""(?s)resource "google_bigquery_table" "{{table}}" \{.*?\n\}""")).Value;
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir.FullName, "Aml.slnx"))) dir = dir.Parent!;
        return dir.FullName;
    }

    [GeneratedRegex("""\bname\s*=\s*"(?<name>\w+)",?\s*type\s*=\s*"(?<type>\w+)",?\s*mode\s*=\s*"(?<mode>\w+)"(?<fields>,?\s*fields\s*=\s*\[)?|\]""")]
    private static partial Regex ColumnOrClose();
}
