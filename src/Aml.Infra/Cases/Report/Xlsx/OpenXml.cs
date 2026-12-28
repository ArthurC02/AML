using System.Xml.Linq;

namespace Aml.Infra.Cases.Report.Xlsx;

internal static class OpenXml
{
    public const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static XElement Element(string name, params XObject[] content) => new(XName.Get(name, Main), content);

    public static XAttribute Value(string name, object value) => new(name, value);
}
