namespace Aml.Services.PublicTextReading;

/// <summary>A stage model's or the page judgment's answer is missing; never thrown on the last attempt, which writes.</summary>
public sealed class StageAnswerMissingException : Exception
{
    public const string Code = "STAGE_NO_ANSWER";

    public StageAnswerMissingException() : base("A configured stage model's answer is missing; the analysis was not written") { }

    public StageAnswerMissingException(string message) : base(message) { }

    public StageAnswerMissingException(string message, Exception inner) : base(message, inner) { }
}
