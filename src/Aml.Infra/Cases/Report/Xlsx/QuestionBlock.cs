using Aml.Core.Cases.Report;
using static Aml.Infra.Cases.Report.Xlsx.ReviewSheetWords;

namespace Aml.Infra.Cases.Report.Xlsx;

internal sealed record QuestionBlock(ReviewBlock Block, int First, SheetStyle Band)
{
    public const int FirstRow = 6;
    public const double BandHeight = 27;

    private const int AnswerColumnWidth = 48;
    private const double HeaderHeight = 24.75, LeastHeight = 33.75, LineHeight = 13.5, Margin = 6.75, MostHeight = 409.5;

    public int FirstAnswer => First + 2;

    public int Last => First + 1 + Block.Answers.Count;

    public static IReadOnlyList<QuestionBlock> Stacked(IEnumerable<ReviewBlock> blocks)
    {
        var placed = new List<QuestionBlock>();
        foreach (var block in blocks.Where(b => b.Answers.Count > 0)) placed.Add(new(block, placed.Count == 0 ? FirstRow : placed[^1].Last + 1, SheetStyle.TealBand));
        return placed;
    }

    public static CellRule MarkRule(IReadOnlyList<QuestionBlock> blocks) =>
        new("list", string.Join(' ', blocks.Select(b => $"E{b.FirstAnswer}:E{b.Last}")), $"\"{Correct},{Wrong},{Omitted},{NotApplicable}\"");

    public static IReadOnlyList<SheetCell> Across(SheetStyle style, IReadOnlyList<string> texts) => [.. texts.Select((text, i) => new SheetCell(SheetCell.Letter(i), style, text))];

    public IEnumerable<SheetRow> Rows() =>
    [
        SheetRow.Line(First, new("A", Band, Block.Title), BandHeight),
        new(First + 1, Across(SheetStyle.ColumnHeader, QuestionHeaders), HeaderHeight),
        .. Block.Answers.Select((answer, i) => Row(answer, FirstAnswer + i)),
    ];

    private SheetRow Row(ReviewAnswer answer, int row) => new(row,
    [
        new("A", SheetStyle.Question, answer.Number),
        new("B", SheetStyle.Question, answer.Item),
        new("C", SheetStyle.Answer, answer.Answer),
        new("D", SheetStyle.Correction),
        new("E", SheetStyle.Answer),
        new("F", SheetStyle.Plain, Block.ScoreGroup),
        new("G", SheetStyle.Plain, Score(row)),
        new("H", SheetStyle.Plain, State(row)),
        new("I", SheetStyle.Plain, 1),
    ], Height(answer.Answer ?? ""));

    private static Formula Score(int row) => new($"IF(E{row}=\"\",\"\",IF(E{row}=\"{Correct}\",1,IF({Failed(row)},0,\"\")))", "");

    private static Formula State(int row) => new($"IF({Failed(row)},IF(LEN(TRIM(D{row}))=0,\"{ToCorrect}\",\"{Marked}\"),IF(OR(E{row}=\"{Correct}\",E{row}=\"{NotApplicable}\"),\"{Marked}\",\"{ToMark}\"))", ToMark);

    private static string Failed(int row) => $"OR(E{row}=\"{Wrong}\",E{row}=\"{Omitted}\")";

    internal static double Height(string answer) =>
        Math.Clamp(answer.Split('\n').Sum(line => Math.Max(1, (int)Math.Ceiling(line.Sum(ch => ch >= 0x1100 ? 2 : 1) / (double)AnswerColumnWidth))) * LineHeight + Margin, LeastHeight, MostHeight);
}
