using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;

namespace Aml.Tests;

public sealed class FakeCaseInputFiles(Func<IReadOnlyDictionary<string, string>, CaseInput> read) : ICaseInputFiles
{
    /// <summary>Files read as not a Case's input.</summary>
    public static FakeCaseInputFiles Unusable { get; } = new(_ => throw new CaseInputException("案件資訊.txt", null, CaseInputException.Missing, "unusable"));

    public CaseInput Read(IReadOnlyDictionary<string, string> files) => read(files);

    public CaseInput Read(IReadOnlyDictionary<string, byte[]> files) => read(files.ToDictionary(f => f.Key, f => Text(f.Value)));

    public string Text(byte[] file) => System.Text.Encoding.UTF8.GetString(file);

    public void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames) { }
}

/// <summary>Hashes the content as it is, and takes every exception of <paramref name="read"/> for a fault.</summary>
public sealed class FakeProfileExports(Func<string, SourceProfile> read) : IProfileExports
{
    /// <summary>For a lineage without the reader: never read, the content hashed as it is.</summary>
    public static FakeProfileExports AsIs { get; } = new(_ => throw new NotSupportedException("not read"));

    public SourceProfile Read(string export) => read(export);

    public string ExportText(string content) => content;

    public bool IsUnreadable(Exception e) => false;
}

public sealed class FakePublicPages(Func<Uri, CancellationToken, Task<PageFetch>> fetch) : IPublicPages
{
    public Task<PageFetch> FetchAsync(Uri url, CancellationToken ct) => fetch(url, ct);
}
