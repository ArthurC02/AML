using static Aml.Infra.Cases.Report.Xlsx.ReviewSheetWords;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class FlowSheet
{
    public static ReviewSheet Of() => new(ReviewSheetWords.FlowSheet,
    [
        SheetRow.Line(1, new("A", SheetStyle.Title, FlowTitle), 37.5),
        SheetRow.Line(3, new("A", SheetStyle.Note, FlowNote)),
        SheetRow.Line(5, new("A", SheetStyle.NavyBand, FlowQuestions), QuestionBlock.BandHeight),
        new(6, QuestionBlock.Across(SheetStyle.FlowHeader, FlowHeaders)),
        .. FlowBlocks.Select((block, i) => new SheetRow(7 + i, QuestionBlock.Across(i % 2 == 0 ? SheetStyle.FlowRow : SheetStyle.FlowTintedRow, block), 28.5)),
        SheetRow.Line(16, new("A", SheetStyle.NavyBand, FlowDuties), QuestionBlock.BandHeight),
        .. Duties.Select((duty, i) => SheetRow.Line(18 + i, new("A", SheetStyle.Body, duty), 27.75)),
        SheetRow.Line(26, new("A", SheetStyle.NavyBand, FlowMarking), QuestionBlock.BandHeight),
        .. MarkingRules.Select((rule, i) => SheetRow.Line(28 + i, new("A", SheetStyle.Body, rule), 25.5)),
    ])
    { Columns = ReviewSheet.FlowColumns, FrozenColumns = 0, FrozenRows = 4 };
}
