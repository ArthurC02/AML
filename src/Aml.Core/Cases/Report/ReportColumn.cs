namespace Aml.Core.Cases.Report;

public sealed record ReportColumn(string Header, string Field, string Meaning, bool Identifying = false);
