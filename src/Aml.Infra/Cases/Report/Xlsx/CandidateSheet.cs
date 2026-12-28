using System.Globalization;
using Aml.Core.Cases.Report;
using static Aml.Infra.Cases.Report.Xlsx.ReviewSheetWords;

namespace Aml.Infra.Cases.Report.Xlsx;

internal sealed class CandidateSheet(CandidatePage page, int number)
{
    private const int FirstSubtotalRow = 2;

    private readonly IReadOnlyList<QuestionBlock> blocks = QuestionBlock.Stacked(page.Blocks);

    public ReviewSheet Sheet() => new(ReviewSheetWords.CandidateSheet(number),
    [
        new(1, [new("A", SheetStyle.Note, CandidateTitle(number))]),
        new(2, [new("A", SheetStyle.Body, CandidateNote), .. Subtotals(1)], Merged: true),
        new(3, [new("A", SheetStyle.Plain, ReviewSheetWords.Identification), new("C", SheetStyle.Given, page.Identification), .. Subtotals(2)]),
        new(4, [new("A", SheetStyle.Plain, Progress), new("C", SheetStyle.Plain, State()), .. Subtotals(3)]),
        .. blocks.SelectMany(block => block.Rows()),
    ])
    { Rules = blocks.Count == 0 ? [] : [QuestionBlock.MarkRule(blocks)] };

    public int Questions(int measure) => blocks.Where(b => b.Block.ScoreGroup.StartsWith(Digit(measure), StringComparison.Ordinal)).Sum(b => b.Block.Answers.Count);

    public static string Subtotal(string column, int measure) => $"${column}${FirstSubtotalRow + measure - 1}";

    private Formula State() =>
        new($"IF(COUNTIF(H:H,\"{ToMark}\")+COUNTIF(H:H,\"{ToCorrect}\")>0,\"{Unfinished}\",\"{Finished}\")", blocks.Count == 0 ? Finished : Unfinished);

    private IEnumerable<SheetCell> Subtotals(int measure) =>
    [
        new("F", SheetStyle.Plain, Digit(measure)),
        new("G", SheetStyle.Plain, new Formula(Count(measure, "E", Correct), 0)),
        new("H", SheetStyle.Plain, new Formula(Count(measure, "E", Correct, Wrong, Omitted), 0)),
        new("I", SheetStyle.Plain, new Formula(Count(measure, "H", ToMark, ToCorrect), Questions(measure))),
    ];

    private string Count(int measure, string column, params string[] values)
    {
        var last = blocks.Count == 0 ? QuestionBlock.FirstRow : blocks[^1].Last;
        var group = measure == 1 ? "1?" : Digit(measure);
        return string.Join('+', values.Select(value => $"COUNTIFS($F${QuestionBlock.FirstRow}:$F${last},\"{group}\",${column}${QuestionBlock.FirstRow}:${column}${last},\"{value}\")"));
    }

    private static string Digit(int measure) => measure.ToString(CultureInfo.InvariantCulture);
}
