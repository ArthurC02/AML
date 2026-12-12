using Aml.Core.Cases;

namespace Aml.Services.Ports;

public interface ICaseInputFiles
{
    /// <summary>The Case input the files (by name, their text) hold; throws <see cref="CaseInputException"/> when they are not a Case's input.</summary>
    CaseInput Read(IReadOnlyDictionary<string, string> files);
}
