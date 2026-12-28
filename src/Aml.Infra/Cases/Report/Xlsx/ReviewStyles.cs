using System.Xml.Linq;
using static Aml.Infra.Cases.Report.Xlsx.OpenXml;

namespace Aml.Infra.Cases.Report.Xlsx;

internal enum SheetStyle
{
    Plain,
    Given,
    Title,
    Note,
    Body,
    NavyBand,
    TealBand,
    FlowHeader,
    FlowRow,
    FlowTintedRow,
    ColumnHeader,
    Question,
    Answer,
    Correction,
    ManagerMark,
    Rate,
    Feedback,
}

internal static class ReviewStyles
{
    private const string Chinese = "Microsoft JhengHei", Latin = "Calibri", Black = "00000000", Navy = "FF183153", White = "FFFFFFFF";
    private const int RateFormat = 164, FixedFills = 2;

    private static readonly SheetStyle[] All = Enum.GetValues<SheetStyle>();

    private sealed record Look(string Font, double Size, string? Color)
    {
        public bool Bold { get; init; }
        public string? Fill { get; init; }
        public string? Horizontal { get; init; }
        public string? Vertical { get; init; }
        public bool Wrap { get; init; }
        public bool Quoted { get; init; }
        public int Format { get; init; }
    }

    private static Look LookOf(SheetStyle style) => style switch
    {
        SheetStyle.Plain => new("Arial", 11, Black) { Vertical = "bottom" },
        SheetStyle.Given => LookOf(SheetStyle.Plain) with { Quoted = true },
        SheetStyle.Title => new(Chinese, 17, Navy) { Bold = true },
        SheetStyle.Note => new(Chinese, 10, null),
        SheetStyle.NavyBand => new(Chinese, 12, White) { Bold = true, Fill = Navy, Vertical = "center" },
        SheetStyle.TealBand => LookOf(SheetStyle.NavyBand) with { Fill = "FF087E8B" },
        SheetStyle.FlowHeader => LookOf(SheetStyle.FlowRow) with { Fill = "FFEAF5F6" },
        SheetStyle.FlowRow => new(Latin, 11, Black) { Fill = White, Vertical = "center", Wrap = true },
        SheetStyle.FlowTintedRow => LookOf(SheetStyle.FlowRow) with { Fill = "FFF3F7FA" },
        SheetStyle.ColumnHeader => new(Chinese, 11, Navy) { Bold = true, Fill = "FFDCEAF1", Horizontal = "center" },
        SheetStyle.Question => new(Chinese, 10, "FF243247") { Vertical = "center", Wrap = true },
        SheetStyle.Answer => LookOf(SheetStyle.Question) with { Fill = "FFF2FAFD", Quoted = true },
        SheetStyle.Correction => LookOf(SheetStyle.Question) with { Fill = "FFFFF7E8" },
        SheetStyle.ManagerMark => LookOf(SheetStyle.Body) with { Horizontal = "center" },
        SheetStyle.Rate => LookOf(SheetStyle.Body) with { Format = RateFormat },
        SheetStyle.Feedback => LookOf(SheetStyle.Body) with { Fill = "FFFFFF00" },
        _ => new(Latin, 11, Black),
    };

    public static XElement Part() => Element("styleSheet",
        Counted("numFmts", Element("numFmt", Value("numFmtId", RateFormat), Value("formatCode", "0.0%"))),
        Counted("fonts", [.. All.Select(style => Font(LookOf(style)))]),
        Counted("fills", [Fill("none"), Fill("gray125"), .. All.Select(style => Solid(LookOf(style).Fill))]),
        Counted("borders", Element("border", Element("left"), Element("right"), Element("top"), Element("bottom"), Element("diagonal"))),
        Counted("cellStyleXfs", Element("xf", Value("numFmtId", 0), Value("fontId", 0), Value("fillId", 0), Value("borderId", 0))),
        Counted("cellXfs", [.. All.Select((style, index) => Format(LookOf(style), index))]),
        Counted("cellStyles", Element("cellStyle", Value("name", "Normal"), Value("xfId", 0), Value("builtinId", 0))));

    private static XElement Counted(string name, params XElement[] items) => Element(name, [Value("count", items.Length), .. items]);

    private static XElement Font(Look look) => Element("font",
        [.. look.Bold ? [Element("b")] : Array.Empty<XObject>(),
         Element("sz", Value("val", look.Size)),
         .. look.Color is { } color ? [Element("color", Value("rgb", color))] : Array.Empty<XObject>(),
         Element("name", Value("val", look.Font))]);

    private static XElement Fill(string pattern) => Element("fill", Element("patternFill", Value("patternType", pattern)));

    private static XElement Solid(string? color) => color is null
        ? Fill("none")
        : Element("fill", Element("patternFill", Value("patternType", "solid"), Element("fgColor", Value("rgb", color)), Element("bgColor", Value("indexed", 64))));

    private static XElement Format(Look look, int index) => Element("xf",
        Value("numFmtId", look.Format), Value("fontId", index), Value("fillId", look.Fill is null ? 0 : index + FixedFills), Value("borderId", 0), Value("xfId", 0),
        Value("quotePrefix", look.Quoted ? 1 : 0), Value("applyNumberFormat", 1), Value("applyFont", 1), Value("applyFill", 1), Value("applyAlignment", 1),
        Element("alignment",
            [.. look.Horizontal is { } horizontal ? [Value("horizontal", horizontal)] : Array.Empty<XObject>(),
             .. look.Vertical is { } vertical ? [Value("vertical", vertical)] : Array.Empty<XObject>(),
             Value("wrapText", look.Wrap ? 1 : 0)]));
}
