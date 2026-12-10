namespace Aml.Core.Search;

/// <summary>What a page a job waited for gave the Case: a search's kept result or a URL of the Case's own.</summary>
public enum PageOutcome { Pinned, JudgedNotNegative, PageNotRead, PageOffAllowlist, PageNotSettled }
