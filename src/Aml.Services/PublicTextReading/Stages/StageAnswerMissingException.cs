namespace Aml.Services.PublicTextReading.Stages;

public sealed class StageAnswerMissingException : Exception
{
    public const string Code = "STAGE_NO_ANSWER";

    public StageAnswerMissingException() : base("A configured stage model's answer is missing; the analysis was not written") { }
}
