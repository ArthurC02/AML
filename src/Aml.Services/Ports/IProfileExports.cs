using Aml.Core.PartiesAndLists.Profiles;

namespace Aml.Services.Ports;

public interface IProfileExports
{
    /// <summary>The list Profile one export's text holds.</summary>
    SourceProfile Read(string export);

    /// <summary>The export text a Profile file's content hash is taken over: an HTML page converted to it, an export as it is.</summary>
    string ExportText(string content);

    /// <summary>Whether an exception <see cref="Read"/> threw means the content is no readable Profile, not a fault of the reader.</summary>
    bool IsUnreadable(Exception e);
}
