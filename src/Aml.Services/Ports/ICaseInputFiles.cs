using Aml.Core.Cases;

namespace Aml.Services.Ports;

public interface ICaseInputFiles
{
    CaseInput Read(IReadOnlyDictionary<string, string> files);

    CaseInput Read(IReadOnlyDictionary<string, byte[]> files);

    CaseInput? ReadOrNull(IReadOnlyDictionary<string, string> files)
    {
        try
        {
            return Read(files);
        }
        catch (CaseInputException)
        {
            return null;
        }
    }

    void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames);
}
