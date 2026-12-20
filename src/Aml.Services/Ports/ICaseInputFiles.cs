using Aml.Core.Cases;

namespace Aml.Services.Ports;

public interface ICaseInputFiles
{
    /// <summary>The Case input the files (by name, their text) hold; throws <see cref="CaseInputException"/> when they are not a Case's input.</summary>
    CaseInput Read(IReadOnlyDictionary<string, string> files);

    /// <summary>The files as uploaded: each hashed as its bytes, decoded as <see cref="Text"/> decodes it.</summary>
    CaseInput Read(IReadOnlyDictionary<string, byte[]> files);

    /// <summary>An uploaded file's text, in whichever encoding the export layout allows it.</summary>
    string Text(byte[] file);

    /// <summary>With the list search, a request's file for a Profile outside the candidate table throws (NOT_IN_CASE_TABLE).</summary>
    void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames);
}
