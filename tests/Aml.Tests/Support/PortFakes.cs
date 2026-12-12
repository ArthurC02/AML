using Aml.Core.Cases;
using Aml.Core.PartiesAndLists;
using Aml.Core.PublicTextReading.Pages;
using Aml.Services.Ports;

namespace Aml.Tests;

public sealed class FakeCaseInputFiles(Func<IReadOnlyDictionary<string, string>, CaseInput> read) : ICaseInputFiles
{
    /// <summary>Files read as not a Case's input.</summary>
    public static FakeCaseInputFiles Unusable { get; } = new(_ => throw new CaseInputException("案件資訊.txt", null, CaseInputException.Missing, "unusable"));

    public CaseInput Read(IReadOnlyDictionary<string, string> files) => read(files);
}

public sealed class FakeProfileExports(Func<string, SourceProfile> read) : IProfileExports
{
    public SourceProfile Read(string export) => read(export);
}

public sealed class FakePublicPages(Func<Uri, CancellationToken, Task<PageFetch>> fetch) : IPublicPages
{
    public Task<PageFetch> FetchAsync(Uri url, CancellationToken ct) => fetch(url, ct);
}
