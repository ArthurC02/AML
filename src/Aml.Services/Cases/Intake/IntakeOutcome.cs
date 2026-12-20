namespace Aml.Services.Cases.Intake;

/// <summary>Why a request's input was not taken; nothing was written or queued.</summary>
public abstract record IntakeRefusal;

/// <summary>The upload's own files, refused by the caller's reading of them, which holds the reason.</summary>
public sealed record UploadRefused : IntakeRefusal;

/// <summary>A request's input taken, or its refusal: <typeparamref name="TRefusal"/> names the refusals the operation can give.</summary>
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
