using Aml.Core.PartiesAndLists.Retrieval;

namespace Aml.Core.Cases;

/// <summary>Kept with the input files: a re-analysis screens the same candidates, whatever the list database holds since.</summary>
public static class ListSearchFile
{
    public const string FileName = "名單搜尋.json";

    public static bool IsFile(string name) => string.Equals(ProfileFileNames.LastSegment(name), FileName, StringComparison.OrdinalIgnoreCase);
}
