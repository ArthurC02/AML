using Aml.Core.Cases.Codes;

namespace Aml.Core.Cases.Report;

public sealed record ReportTable(string Name, IReadOnlyList<ReportColumn> Columns)
{
    public IReadOnlyList<IReadOnlyList<object?>> Rows { get; init; } = [];
}

public sealed record CodedText(string Text, IReadOnlyList<CodeEntry> Entries)
{
    public override string ToString() => Text;
}
