using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport(IReadOnlyList<ReportTable> Tables, DateTimeOffset Stamp)
{
    public const string IdentityRows = "IDENTITY";

    public static CaseReport Of(CaseRecord c, AnalysisRecord r, ReportView view)
    {
        var withIdentifierValues = view == ReportView.Full;
        var alerts = r.Explanation?.Alerts ?? [];
        var tables = new[] { Alerts(alerts), Comparison(alerts), Evidence(alerts), Score(alerts), Sources(alerts), NewsPeople(alerts), NewsEvents(alerts), ModelEntities(alerts), ModelEvents(alerts), Changes(r.Explanation?.ChangesFromPreviousRevision) }
            .Select(t => Shown(t, withIdentifierValues)).ToList();
        CodeEntry?[] aboutCodes = [CodeCatalog.Find(r.CaseResult), CodeCatalog.Find("CASE_STATUS", Code(c.Status)),
            .. (r.Lineage?.Profiles ?? []).Select(p => CodeCatalog.Find("PROFILE_ORIGIN", p.Origin))];
        var codes = Codes(tables.Append(new ReportTable(new("", [new(Headers.Value, "", "")]), [], aboutCodes.Select(e => (Headers.Value, e)))));
        var about = new ReportTable(AboutTable, [.. AboutItems(c, r, withIdentifierValues), .. ColumnItems(tables.Append(codes))]);
        return new([.. new[] { about }.Concat(tables).Append(codes)], r.CreatedAt);
    }

    private static ReportTable Shown(ReportTable t, bool withIdentifierValues)
    {
        if (withIdentifierValues) return t;
        var keep = t.Columns.Select((col, i) => (col, i)).Where(x => !x.col.Identifying).Select(x => x.i).ToList();
        var shown = keep.Select(i => t.Columns[i]).ToList();
        return t with
        {
            Columns = shown,
            Rows = [.. t.Rows.Select(row => (IReadOnlyList<object?>)[.. keep.Select(i => row[i])])],
            Codes = [.. t.Codes.Where(c => shown.Any(col => col.Header == c.Column))],
        };
    }

    private static ReportTable Changes(IReadOnlyList<PairChange>? changes) => new(ChangesTable,
        (changes ?? []).Select(ch => (IReadOnlyList<object?>)
            [Code(ch.Kind), ch.ProfileId.Value, ch.ProfileKey.ToString(), Changed(ch, ch.From, ch.FromLeaning), Changed(ch, ch.To, ch.ToLeaning)]),
        (changes ?? []).SelectMany(ch => new[] { (Headers.Before, ChangedCode(ch, ch.From)), (Headers.After, ChangedCode(ch, ch.To)) }));

    private static CodeEntry? ChangedCode(PairChange ch, string? value)
    {
        if (RevisionChanges.Result(ch, value) is { } result) return CodeCatalog.Find(result);
        return ch.Kind == PairChangeKind.IdentityChanged && value is not null && TryParseCode<IdentityDecision>(value, out var d) ? CodeCatalog.Find(d) : null;
    }

    private static string? Changed(PairChange ch, string? value, Leaning leaning) =>
        RevisionChanges.Result(ch, value) is { } result ? LabelledCode(ResultLabels.Of(result, leaning), value) : value;

    private static string Worded<T>(T value) where T : struct, Enum => CodeCatalog.Worded(value);

    private static string CatalogName<T>(T value) where T : struct, Enum => CodeCatalog.Name(value);

    private static ReportTable Codes(IEnumerable<ReportTable> tables)
    {
        var used = tables.SelectMany(t => t.Rows.SelectMany(row => row).OfType<string>().SelectMany(v => v.Split(Join[0], ','))
                .Select(v => CodeCatalog.Entries(v) is [var only] ? only : null).OfType<CodeEntry>().Concat(t.Codes.Select(c => c.Entry)))
            .Distinct().OrderBy(e => e.Kind, StringComparer.Ordinal).ThenBy(e => e.Code, StringComparer.Ordinal).ToList();
        return new(CodesTable, used.Select(e => (IReadOnlyList<object?>)[e.Code, e.Kind, e.Name, e.Description]));
    }

    private static string? Joined(IEnumerable<string> values) => string.Join(Join, values) is { Length: > 0 } s ? s : null;
}
