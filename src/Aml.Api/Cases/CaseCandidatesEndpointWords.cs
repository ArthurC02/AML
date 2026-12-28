namespace Aml.Api.Cases;

internal static class CaseCandidatesEndpointWords
{
    public const string ListSummary =
        "A Case's candidate Profiles: source=table (CONTROLLED_SET, its own candidate table, the default) or source=search (INDEX_SEARCH, the list search kept with its latest input; "
        + "empty when it asked for none)";

    public const string ListDescription =
        "The Profiles a Case was screened against. truncated marks a list cut by top, or an ORG_STEM route cut at 100.";

    public const string SourceFix = "Send source=table (the Case's candidate table) or source=search (the list search kept with its latest input).";
}
