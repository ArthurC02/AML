using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Aml.Infra.Cases.Report.Xlsx;

internal sealed class XlsxPackage : IDisposable
{
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Links = "http://schemas.openxmlformats.org/package/2006/relationships";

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

    public static XElement ContentTypes(int sheetCount)
    {
        const string ml = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
        return new(Types + "Types", Default("rels", "application/vnd.openxmlformats-package.relationships+xml"), Default("xml", "application/xml"),
            Override("/xl/workbook.xml", ml + "sheet.main+xml"), Override("/xl/styles.xml", ml + "styles+xml"),
            Enumerable.Range(1, sheetCount).Select(i => Override($"/xl/worksheets/sheet{i}.xml", ml + "worksheet+xml")));
    }

    private static XElement Default(string extension, string type) => new(Types + "Default", new XAttribute("Extension", extension), new XAttribute("ContentType", type));

    private static XElement Override(string part, string type) => new(Types + "Override", new XAttribute("PartName", part), new XAttribute("ContentType", type));

    public static XElement Rels(IEnumerable<(string Type, string Target)> rels) =>
        new(Links + "Relationships", rels.Select((rel, i) => new XElement(Links + "Relationship",
            new XAttribute("Id", $"rId{i + 1}"), new XAttribute("Type", $"{OpenXml.Relationships}/{rel.Type}"), new XAttribute("Target", rel.Target))));
}
