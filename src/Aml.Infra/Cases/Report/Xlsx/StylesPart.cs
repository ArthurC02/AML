using System.Xml;
using static Aml.Infra.Cases.Report.Xlsx.OpenXmlNamespaces;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class StylesPart
{
    public const int HeaderStyle = 1, TimeStyle = 2, TextStyle = 3;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "S138", Justification = "One style table, its elements in the schema's order")]
    public static void Write(XmlWriter x)
    {
        x.WriteStartElement("styleSheet", Main);
        Element("numFmts", ("count", "1"), () => Empty("numFmt", ("numFmtId", "164"), ("formatCode", "yyyy-mm-dd hh:mm:ss")));
        Element("fonts", ("count", "2"), () =>
        {
            Element("font", null, () => { Empty("sz", ("val", "11")); Empty("name", ("val", "Microsoft JhengHei")); });
            Element("font", null, () => { Empty("b"); Empty("sz", ("val", "11")); Empty("name", ("val", "Microsoft JhengHei")); });
        });
        Element("fills", ("count", "2"), () =>
        {
            Element("fill", null, () => Empty("patternFill", ("patternType", "none")));
            Element("fill", null, () => Empty("patternFill", ("patternType", "gray125")));
        });
        Element("borders", ("count", "1"), () => Element("border", null, () => { Empty("left"); Empty("right"); Empty("top"); Empty("bottom"); Empty("diagonal"); }));
        Element("cellStyleXfs", ("count", "1"), () => Empty("xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0")));
        Element("cellXfs", ("count", "4"), () =>
        {
            Empty("xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0"), ("xfId", "0"));
            Empty("xf", ("numFmtId", "49"), ("fontId", "1"), ("fillId", "0"), ("borderId", "0"), ("xfId", "0"), ("applyFont", "1"), ("applyNumberFormat", "1"));
            Empty("xf", ("numFmtId", "164"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0"), ("xfId", "0"), ("applyNumberFormat", "1"));
            Empty("xf", ("numFmtId", "49"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0"), ("xfId", "0"), ("applyNumberFormat", "1"));
        });
        Element("cellStyles", ("count", "1"), () => Empty("cellStyle", ("name", "Normal"), ("xfId", "0"), ("builtinId", "0")));
        x.WriteEndElement();

        void Element(string name, (string, string)? attribute, Action content)
        {
            x.WriteStartElement(name, Main);
            if (attribute is var (k, v)) x.WriteAttributeString(k, v);
            content();
            x.WriteEndElement();
        }

        void Empty(string name, params (string Name, string Value)[] attributes)
        {
            x.WriteStartElement(name, Main);
            foreach (var (k, v) in attributes) x.WriteAttributeString(k, v);
            x.WriteEndElement();
        }
    }
}
