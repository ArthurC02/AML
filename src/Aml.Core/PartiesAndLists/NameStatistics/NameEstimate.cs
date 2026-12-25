namespace Aml.Core.PartiesAndLists.NameStatistics;

public sealed record NameEstimate(string Surname, string Given, int SurnameHolders, bool SurnameListed, int SurnameTableRows, int GivenHolders, bool GivenListed,
    int GivenTableRows, string? FullTableName, double Namesakes)
{
    public string Note() => FullTableName is { } full ? NameEstimateWords.FullNameListed(full) : NameEstimateWords.Reading(this);
}
