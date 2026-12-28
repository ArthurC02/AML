using Aml.Core.Cases;

namespace Aml.Services.Ports;

public interface ICaseInputFiles
{
    CaseInput Read(IReadOnlyDictionary<string, string> files);

    CaseInput Read(IReadOnlyDictionary<string, byte[]> files);

    IReadOnlyDictionary<string, string> Texts(IReadOnlyDictionary<string, byte[]> files);

    void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames);
}
