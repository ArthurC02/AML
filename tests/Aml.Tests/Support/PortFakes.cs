using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.GoogleCloud;
using Aml.Services.Ports;

namespace Aml.Tests;

public sealed class FakeCaseInputFiles(Func<IReadOnlyDictionary<string, string>, CaseInput> read) : ICaseInputFiles
{
    public static FakeCaseInputFiles Unusable { get; } = new(_ => throw new CaseInputException("案件資訊.txt", CaseInputException.Missing, "unusable"));

    public CaseInput Read(IReadOnlyDictionary<string, string> files) => read(files);

    public CaseInput Read(IReadOnlyDictionary<string, byte[]> files) => read(files.ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetString(f.Value)));

    public IReadOnlyDictionary<string, string> Texts(IReadOnlyDictionary<string, byte[]> files) => files.ToDictionary(f => f.Key, f => System.Text.Encoding.UTF8.GetString(f.Value));

    public void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames) { }
}

public sealed class FakeProfileExports(Func<string, SourceProfile> read) : IProfileExports
{
    public static FakeProfileExports AsIs { get; } = new(_ => throw new NotSupportedException("not read"));

    public SourceProfile Read(string export) => read(export);

    public ProfileKey? KeyIfReadable(string export) => read(export).ProfileKey;

    public string ExportText(string content) => content;
}

public sealed class FakeGoogleTokens(string access) : IGoogleTokens
{
    public Task<string> AccessAsync(CancellationToken ct) => Task.FromResult(access);

    public Task<string> IdentityAsync(string audience, CancellationToken ct) => throw new NotSupportedException();
}

public sealed class FakeWebPages(Func<Uri, CancellationToken, Task<PageFetch>> fetch) : IWebPages
{
    public Task<PageFetch> FetchAsync(Uri url, CancellationToken ct) => fetch(url, ct);
}
