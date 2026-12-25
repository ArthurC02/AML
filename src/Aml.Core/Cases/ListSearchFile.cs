using Aml.Core.PartiesAndLists.Retrieval;

namespace Aml.Core.Cases;

public static class ListSearchFile
{
    public const string FileName = "名單搜尋.json";

    public static bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);
}
