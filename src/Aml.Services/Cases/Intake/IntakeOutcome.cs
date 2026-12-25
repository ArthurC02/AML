namespace Aml.Services.Cases.Intake;

public abstract record IntakeRefusal;

public sealed record UploadRefused : IntakeRefusal;

public abstract record IntakeOutcome<T, TRefusal> where TRefusal : IntakeRefusal
{
    private IntakeOutcome() { }

    public sealed record Taken(T Value) : IntakeOutcome<T, TRefusal>;

    public sealed record Refused(TRefusal Refusal) : IntakeOutcome<T, TRefusal>;

    public TResult Match<TResult>(Func<T, TResult> taken, Func<TRefusal, TResult> refused) =>
        this is Refused r ? refused(r.Refusal) : taken(((Taken)this).Value);

    public async Task<IntakeOutcome<TNext, TRefusal>> ThenAsync<TNext>(Func<T, Task<TNext>> next) =>
        this is Refused r ? new IntakeOutcome<TNext, TRefusal>.Refused(r.Refusal) : new IntakeOutcome<TNext, TRefusal>.Taken(await next(((Taken)this).Value).ConfigureAwait(false));
}
