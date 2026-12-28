using System.Xml.Linq;
using static Aml.Infra.Cases.Report.Xlsx.OpenXml;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class StylesPart
{
    public const int HeaderStyle = 1, TimeStyle = 2, TextStyle = 3;

    private const int GeneralFormat = 0, TextFormat = 49, TimeFormat = 164;

    public static XElement Styles() => Element("styleSheet", NumberFormats(), Fonts(), Fills(), Borders(), BaseFormats(), CellFormats(), CellStyles());

    private static XElement NumberFormats() => Counted("numFmts", Element("numFmt", Value("numFmtId", TimeFormat), Value("formatCode", "yyyy-mm-dd hh:mm:ss")));

    private static XElement Fonts() => Counted("fonts", Element("font", FontSize(), FontName()), Element("font", Element("b"), FontSize(), FontName()));

    private static XElement FontSize() => Element("sz", Value("val", 11));

    private static XElement FontName() => Element("name", Value("val", "Microsoft JhengHei"));

    private static XElement Fills() => Counted("fills", Fill("none"), Fill("gray125"));

    private static XElement Fill(string pattern) => Element("fill", Element("patternFill", Value("patternType", pattern)));

    private static XElement Borders() => Counted("borders", Element("border", Element("left"), Element("right"), Element("top"), Element("bottom"), Element("diagonal")));

    private static XElement BaseFormats() => Counted("cellStyleXfs", Format(GeneralFormat, 0));

    private static XElement CellFormats() => Counted("cellXfs",
        Format(GeneralFormat, 0, Value("xfId", 0)),
        Format(TextFormat, 1, Value("xfId", 0), Value("applyFont", 1), Value("applyNumberFormat", 1)),
        Format(TimeFormat, 0, Value("xfId", 0), Value("applyNumberFormat", 1)),
        Format(TextFormat, 0, Value("xfId", 0), Value("applyNumberFormat", 1)));

    private static XElement CellStyles() => Counted("cellStyles", Element("cellStyle", Value("name", "Normal"), Value("xfId", 0), Value("builtinId", 0)));

    private static XElement Format(int numberFormat, int font, params XAttribute[] rest) =>
        Element("xf", [Value("numFmtId", numberFormat), Value("fontId", font), Value("fillId", 0), Value("borderId", 0), .. rest]);

    private static XElement Counted(string name, params XElement[] items) => Element(name, [Value("count", items.Length), .. items]);
}
