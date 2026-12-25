using Aml.Core.PartiesAndLists.Profiles;

namespace Aml.Services.Ports;

public interface IProfileExports
{
    SourceProfile Read(string export);

    string ExportText(string content);

    bool IsUnreadable(Exception e);
}
