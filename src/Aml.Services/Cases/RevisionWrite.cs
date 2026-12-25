namespace Aml.Services.Cases;

public sealed record RevisionWrite(Func<Task>? BeforeWrite, bool IfStageAnswerMissing)
{
    public static readonly RevisionWrite Unguarded = new(null, true);
}
