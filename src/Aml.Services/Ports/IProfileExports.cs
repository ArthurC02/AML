using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Services.Ports;

public interface IProfileExports
{
    SourceProfile Read(string export);

    ProfileKey? KeyIfReadable(string export);

    string ExportText(string content);
}
