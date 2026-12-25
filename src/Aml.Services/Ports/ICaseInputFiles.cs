using Aml.Core.Cases;

namespace Aml.Services.Ports;

public interface ICaseInputFiles
{
    CaseInput Read(IReadOnlyDictionary<string, string> files);

    CaseInput Read(IReadOnlyDictionary<string, byte[]> files);

    string Text(byte[] file);

    void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames);
}
