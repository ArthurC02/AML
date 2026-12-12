using Aml.Core.PartiesAndLists;

namespace Aml.Services.Ports;

public interface IProfileExports
{
    /// <summary>The list Profile one export's text holds.</summary>
    SourceProfile Read(string export);
}
