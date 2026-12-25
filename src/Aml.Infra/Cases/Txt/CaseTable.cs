using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Normalization;
using Aml.Services.Ports;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.Cases.Txt;

internal sealed record CaseTable(CaseTable.SubjectRow Subject, List<CandidateRow> Rows, List<int> UnreadRows, List<string> Records, List<string> Findings)
{
    internal const string FilePrefix = "案件資訊";
    internal const string FileName = "案件資訊.txt";

    private const string LegacyRecordBoundaryUnclear = "LEGACY_RECORD_BOUNDARY_UNCLEAR";
    private const string ProcessingRecord = "客戶檢核處理紀錄";
    private const string ListMatchField = "是否符合名單";

    internal sealed record SubjectRow(string Category, string? ReferenceNumber, string? ListMatch);

    private static readonly Dictionary<string, string[]> SubHeaders = new()
    {
        ["是否符合名單？"] = ["全不符合", "全符合"],
        ["Name Property"] = ["PEP", "黑名單", "負面新聞"],
    };

    private const string RowNumberColumn = "編號";
    private static readonly string[] RequiredCandidateColumns = [RowNumberColumn, "姓名/名稱", "名單資料編號", "理由", "Is RCA?"];

    private const int SubjectRowLine = 1;
    private const int SubjectCategoryColumn = 2;
    private const int ReferenceNumberColumn = 3;
    private const int ListMatchColumn = 5;
    private const string CandidateSection = "疑似符合的名單資料";

    private sealed record CandidateHeader(string[] Columns, bool FlagsReadable, int FirstRowLine, int MinCells);

    internal static bool IsFile(string name) => name.StartsWith(FilePrefix, StringComparison.Ordinal) && name.EndsWith(".txt", StringComparison.Ordinal);

    internal static CaseTable Read(string[] lines)
    {
        var subject = ReadSubjectRow(lines[SubjectRowLine]);

        var sectionStart = Array.FindIndex(lines, l => l.StartsWith(CandidateSection, StringComparison.Ordinal));
        if (sectionStart < 0 || sectionStart + 1 >= lines.Length)
            throw new CaseInputException(FileName, CandidateSection, CaseInputException.MissingSection, "案件資訊 has no 疑似符合的名單資料 section");
        var recordStart = Array.FindIndex(lines, sectionStart, l => l.Trim() is var heading && heading.StartsWith(ProcessingRecord, StringComparison.Ordinal) && !heading.Contains('\t'));
        var sectionEnd = recordStart < 0 ? lines.Length : recordStart;

        var findings = new List<string>();
        var header = ReadCandidateHeader(lines, sectionStart, sectionEnd, findings);
        var read = Enumerable.Range(header.FirstRowLine, Math.Max(0, sectionEnd - header.FirstRowLine))
            .Where(i => !string.IsNullOrWhiteSpace(lines[i]))
            .Select(i => (Line: i + 1, Row: ReadCandidateRow(Cells(lines[i]), header, lineNumber: i + 1, findings)))
            .ToList();
        var rows = read.Select(r => r.Row).OfType<CandidateRow>().ToList();
        var misplaced = Enumerable.Range(sectionEnd, lines.Length - sectionEnd).Where(i => IsCandidate(Cells(lines[i]), header)).Select(i => i + 1).ToList();
        findings.AddRange(misplaced.Select(line => $"{Unparseable}:candidate_row:{line}"));
        List<int> unread = [.. read.Where(r => r.Row is null).Select(r => r.Line), .. misplaced];

        var (records, recordFindings) = recordStart < 0 ? (new List<string>(), new List<string>()) : ReadProcessingRecord(lines[(recordStart + 1)..]);
        return new CaseTable(subject, rows, unread, records, [.. findings, .. recordFindings]);
    }

    internal List<ImportedDecision> ImportedDecisions()
    {
        var imported = new List<ImportedDecision>();
        if (Subject.ListMatch is { } listMatch) imported.Add(new(ListMatchField, listMatch));
        imported.AddRange(Rows
            .SelectMany(r => new[] { (Field: ListMatchField, Value: r.LegacyDecision, r.ProfileId), (Field: "理由", Value: r.LegacyReason, r.ProfileId) })
            .Where(x => x.Value is not null)
            .Distinct()
            .Select(x => new ImportedDecision(x.Field, x.Value!, ProfileId: x.ProfileId)));
        imported.AddRange(Records.Select(r => new ImportedDecision(ProcessingRecord, r)));
        return imported;
    }

    private static SubjectRow ReadSubjectRow(string line)
    {
        var cells = line.Split('\t');
        return new SubjectRow(
            cells[SubjectCategoryColumn].Trim(),
            SourceValues.NullIfPlaceholder(cells.ElementAtOrDefault(ReferenceNumberColumn)),
            SourceValues.NullIfPlaceholder(cells.ElementAtOrDefault(ListMatchColumn)));
    }

    private static CandidateHeader ReadCandidateHeader(string[] lines, int sectionStart, int sectionEnd, List<string> findings)
    {
        var header = Cells(lines[sectionStart + 1]);
        var secondLine = sectionStart + 2;
        var second = secondLine < sectionEnd ? Cells(lines[secondLine]) : [];
        var written = second.Where(c => c.Length > 0).ToArray();
        var expected = header.Distinct().Where(SubHeaders.ContainsKey).SelectMany(h => SubHeaders[h]).ToArray();
        var parentsOnce = header.Count(SubHeaders.ContainsKey) == header.Distinct().Count(SubHeaders.ContainsKey);
        var subLabels = parentsOnce && written.Length > 0 && written.Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal));
        var carriedDown = second.Length == header.Length && RequiredCandidateColumns.All(second.Contains);
        var columns = carriedDown ? second
            : subLabels ? header.SelectMany(h => SubHeaders.TryGetValue(h, out var kids) ? kids : [h]).ToArray()
            : header;
        var flagsReadable = !(subLabels || carriedDown) || written.Where(c => !header.Contains(c)).SequenceEqual(expected);
        if (!flagsReadable) findings.Add($"{Unparseable}:candidate_header");
        if (RequiredCandidateColumns.FirstOrDefault(r => !columns.Contains(r)) is { } absent)
            throw new CaseInputException(FileName, CandidateSection, CaseInputException.MissingColumn, $"疑似符合的名單資料 has no {absent} column");
        var columnsKnown = subLabels || carriedDown || expected.Length == 0 || written.Length == 0
            || IsRowNumber(second.ElementAtOrDefault(Array.IndexOf(header, RowNumberColumn)));
        var minCells = columnsKnown ? RequiredCandidateColumns.Max(r => Array.IndexOf(columns, r)) + 1 : int.MaxValue;
        return new CandidateHeader(columns, flagsReadable, subLabels || carriedDown ? secondLine + 1 : secondLine, minCells);
    }

    private static bool IsCandidate(string[] cells, CandidateHeader header) =>
        cells.Length >= header.MinCells && IsRowNumber(cells[Array.IndexOf(header.Columns, RowNumberColumn)]);

    private static CandidateRow? ReadCandidateRow(string[] cells, CandidateHeader header, int lineNumber, List<string> findings)
    {
        string? Column(string name) => Array.IndexOf(header.Columns, name) is var k and >= 0 ? cells.ElementAtOrDefault(k) : null;
        if (!IsCandidate(cells, header))
        {
            findings.Add($"{Unparseable}:candidate_row:{lineNumber}");
            return null;
        }
        var wider = cells.Length > header.Columns.Length;
        if (wider) findings.Add($"{Unparseable}:candidate_row:{lineNumber}");
        var rca = wider ? FlagValue.Unparseable : SourceValues.Flag(Column("Is RCA?"));
        var flags = wider || !header.FlagsReadable ? new ListFlags(FlagValue.Unparseable, FlagValue.Unparseable, FlagValue.Unparseable, rca)
            : new ListFlags(SourceValues.Flag(Column("PEP")), SourceValues.Flag(Column("黑名單")), SourceValues.Flag(Column("負面新聞")), rca);
        var decision = string.Join(" | ", ListMatchColumns.Select(Column).Select(SourceValues.NullIfPlaceholder).OfType<string>());
        return new CandidateRow(Column("姓名/名稱")!, new(CjkText.HalfWidth(Column("名單資料編號")!)), SourceValues.NullIfPlaceholder(Column("理由")), rca == FlagValue.Yes, flags,
            decision.Length > 0 ? decision : null);
    }

    private static readonly string[] ListMatchColumns = ["是否符合名單？", "全不符合", "全符合"];

    private static (List<string>, List<string>) ReadProcessingRecord(string[] lines)
    {
        var body = lines.SkipWhile(string.IsNullOrWhiteSpace).ToList();
        var table = body.TakeWhile(l => l.Contains('\t', StringComparison.Ordinal)).ToList();
        var textAfterTable = body.Skip(table.Count).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var records = table.Skip(1).Select(l => string.Join(" | ", l.Split('\t').Select(c => c.Trim()).Where(c => c.Length > 0))).ToList();
        var headingWithoutRows = table.Count < 2;
        var boundaryUnclear = headingWithoutRows || textAfterTable.Count > 0;
        return (records, boundaryUnclear ? [LegacyRecordBoundaryUnclear] : []);
    }
}
