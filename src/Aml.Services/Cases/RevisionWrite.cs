namespace Aml.Services.Cases;

/// <summary>How an analysis writes its revision: <see cref="BeforeWrite"/> runs right before the write (a job checks its lease
/// there), and <see cref="IfStageAnswerMissing"/> writes even when a stage answer is missing (a job's last attempt).</summary>
public sealed record RevisionWrite(Func<Task>? BeforeWrite, bool IfStageAnswerMissing)
{
    /// <summary>Nothing before the write, and written whatever answer is missing.</summary>
    public static readonly RevisionWrite Unguarded = new(null, true);
}
