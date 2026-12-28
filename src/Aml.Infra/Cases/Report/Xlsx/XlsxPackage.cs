using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Aml.Infra.Cases.Report.Xlsx;

internal sealed class XlsxPackage : IDisposable
{
    private readonly DateTimeOffset entryTime;
    private readonly ZipArchive zip;

    public XlsxPackage(Stream output, DateTimeOffset stamp)
    {
        entryTime = new DateTimeOffset(Math.Clamp(stamp.UtcDateTime.Ticks, new DateTime(1980, 1, 2).Ticks, new DateTime(2107, 12, 31).Ticks), TimeSpan.Zero);
        zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
    }

    public void Part(string name, Action<XmlWriter> write)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = entryTime;
        using var stream = entry.Open();
        using var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.None });
        write(xml);
    }

    public void Dispose() => zip.Dispose();

    private const string ContentTypesNamespace = "http://schemas.openxmlformats.org/package/2006/content-types";

    public static void ContentTypes(XmlWriter x, int sheetCount)
    {
        const string ml = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        x.WriteStartElement("Types", ContentTypesNamespace);
        Default(x, "rels", "application/vnd.openxmlformats-package.relationships+xml");
        Default(x, "xml", "application/xml");
        Override(x, "/xl/workbook.xml", ml + "sheet.main+xml");
        Override(x, "/xl/styles.xml", ml + "styles+xml");
        for (var i = 1; i <= sheetCount; i++) Override(x, $"/xl/worksheets/sheet{i}.xml", ml + "worksheet+xml");
        x.WriteEndElement();
    }

    private static void Default(XmlWriter x, string extension, string type)
    {
        x.WriteStartElement("Default", ContentTypesNamespace);
        x.WriteAttributeString("Extension", extension);
        x.WriteAttributeString("ContentType", type);
        x.WriteEndElement();
    }

    private static void Override(XmlWriter x, string part, string type)
    {
        x.WriteStartElement("Override", ContentTypesNamespace);
        x.WriteAttributeString("PartName", part);
        x.WriteAttributeString("ContentType", type);
        x.WriteEndElement();
    }

    public static void Rels(XmlWriter x, string ns, IEnumerable<(string Id, string Type, string Target)> rels)
    {
        x.WriteStartElement("Relationships", ns);
        foreach (var (id, type, target) in rels)
        {
            x.WriteStartElement("Relationship", ns);
            x.WriteAttributeString("Id", id);
            x.WriteAttributeString("Type", type);
            x.WriteAttributeString("Target", target);
            x.WriteEndElement();
        }
        x.WriteEndElement();
    }
}
