using Aml.Core.Cases.Report;
using static Aml.Infra.Cases.Report.Xlsx.ReviewSheetWords;

namespace Aml.Infra.Cases.Report.Xlsx;

internal sealed class OverviewSheet(CaseReport report, IReadOnlyList<CandidateSheet> candidates)
{
    private const double ResultHeight = 15.75;

    private readonly QuestionBlock overall = new(report.Overall, QuestionBlock.FirstRow, SheetStyle.NavyBand);

    private int ManagerRow => overall.Last + 4;

    private int ResultsRow => overall.Last + 10;

    public ReviewSheet Sheet() => new(ReviewSheetWords.OverviewSheet,
    [
        new(1, [new("A", SheetStyle.Note, OverviewTitle)]),
        SheetRow.Line(2, new("A", SheetStyle.Body, OverviewNote)),
        new(3, [new("A", SheetStyle.Plain, CaseNumber), new("C", SheetStyle.Given, report.CaseNumber)]),
        new(4, [new("A", SheetStyle.Plain, CaseName), new("C", SheetStyle.Given, report.CaseName)]),
        .. overall.Rows(),
        SheetRow.Line(ManagerRow - 1, new("A", SheetStyle.NavyBand, ManagerBand), QuestionBlock.BandHeight),
        new(ManagerRow, [new("A", SheetStyle.Plain, ReviewSheetWords.ManagerMark), new("B", SheetStyle.ManagerMark), new("C", SheetStyle.ManagerMark), new("D", SheetStyle.Body, ManagerScale)]),
        SheetRow.Line(ResultsRow - 2, new("A", SheetStyle.NavyBand, ResultsBand), QuestionBlock.BandHeight),
        new(ResultsRow - 1, QuestionBlock.Across(SheetStyle.Plain, ResultHeaders), ResultHeight),
        .. CandidateMeasures.Select((name, i) => CandidateMeasure(name, i + 1)),
        OverallRow(ResultsRow + 3),
        new(ResultsRow + 4, [new("A", SheetStyle.Plain, ManagerMeasure), new("E", SheetStyle.Plain, new Formula($"IF(B{ManagerRow}=\"\",\"{ToMark}\",B{ManagerRow})", ToMark))], ResultHeight),
        new(ResultsRow + 5, [new("A", SheetStyle.Feedback, ReviewSheetWords.Feedback)], ResultHeight),
        SheetRow.Line(ResultsRow + 7, new("A", SheetStyle.Note, CoverageNote), ResultHeight),
    ])
    { Rules = [QuestionBlock.MarkRule([overall]), new("decimal", $"B{ManagerRow}", "1.0", "5.0")] };

    private SheetRow CandidateMeasure(string name, int measure)
    {
        var row = ResultsRow + measure - 1;
        var toMark = candidates.Sum(candidate => candidate.Questions(measure));
        return new(row, [new("A", SheetStyle.Plain, name), Total("B", "G", 0), Total("C", "H", 0), Total("D", "I", toMark), Rate(row, toMark)], ResultHeight);

        SheetCell Total(string column, string subtotal, int cached) => new(column, SheetStyle.Plain, new Formula(Sum(CandidateSheet.Subtotal(subtotal, measure)), cached));
    }

    private string Sum(string cell) => candidates.Count switch
    {
        0 => "SUM(0)",
        1 => $"SUM('{ReviewSheetWords.CandidateSheet(1)}'!{cell})",
        _ => $"SUM('{ReviewSheetWords.CandidateSheet(1)}:{ReviewSheetWords.CandidateSheet(candidates.Count)}'!{cell})",
    };

    private SheetRow OverallRow(int row)
    {
        var questions = report.Overall.Answers.Count;
        return new(row,
        [
            new("A", SheetStyle.Plain, OverallMeasure),
            new("B", SheetStyle.Plain, new Formula(Count("E", Correct), 0)),
            new("C", SheetStyle.Plain, new Formula(Count("E", Correct, Wrong, Omitted), 0)),
            new("D", SheetStyle.Plain, new Formula(Count("H", ToMark, ToCorrect), questions)),
            Rate(row, questions),
        ], ResultHeight);
    }

    private string Count(string column, params string[] values) => string.Join('+', values.Select(value => $"COUNTIF({column}{overall.FirstAnswer}:{column}{overall.Last},\"{value}\")"));

    private static SheetCell Rate(int row, int toMark) =>
        new("E", SheetStyle.Rate, new Formula($"IF(D{row}>0,\"{Unfinished}\",IF(C{row}=0,\"{NothingToMark}\",B{row}/C{row}))", toMark > 0 ? Unfinished : NothingToMark));
}
