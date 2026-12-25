namespace Aml.Core.PublicTextReading.Pages;

/// <summary>Kind JUDGMENT_PROBLEM in /api/v1/codes: what the source of court judgments answers beside a fetch's page problems.</summary>
public static class JudgmentProblems
{
    public const string NotConfigured = "JUDGMENT_SOURCE_NOT_CONFIGURED";

    /// <summary>Outside the source's hours: nothing was asked, and no attempt was spent on the judgment.</summary>
    public const string SourceClosed = "JUDGMENT_SOURCE_CLOSED";

    public const string AccountRefused = "JUDGMENT_ACCOUNT_REFUSED";
    public const string AnswerUnreadable = "JUDGMENT_ANSWER_UNREADABLE";

    /// <summary>The source holds the judgment no longer or not publicly: whatever was kept of it goes.</summary>
    public const string Withdrawn = "JUDGMENT_WITHDRAWN";
}
