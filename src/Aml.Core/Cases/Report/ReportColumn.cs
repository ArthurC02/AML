namespace Aml.Core.Cases.Report;

/// <summary>A column of a report table: its header, the record field it restates and what it means (for the data
/// dictionary). An identifying column is left out of the summary view.</summary>
public sealed record ReportColumn(string Header, string Field, string Meaning, bool Identifying = false);
