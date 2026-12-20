namespace Aml.Services.Cases;

/// <summary>Why a request's input was not taken; nothing was written or queued.</summary>
public abstract record IntakeRefusal;

/// <summary>The upload's own files, refused by the caller's reading of them, which holds the reason.</summary>
public sealed record UploadRefused : IntakeRefusal;

/// <summary>A request's input taken, or its refusal: <typeparamref name="TRefusal"/> names the refusals the operation can give.</summary>
public abstract record Intake<T, TRefusal> where TRefusal : IntakeRefusal
{
    private Intake() { }

    public sealed record Taken(T Value) : Intake<T, TRefusal>;

    public sealed record Refused(TRefusal Refusal) : Intake<T, TRefusal>;

    public TResult Match<TResult>(Func<T, TResult> taken, Func<TRefusal, TResult> refused) =>
        this is Refused r ? refused(r.Refusal) : taken(((Taken)this).Value);

    public async Task<Intake<TNext, TRefusal>> ThenAsync<TNext>(Func<T, Task<TNext>> next) =>
        this is Refused r ? new Intake<TNext, TRefusal>.Refused(r.Refusal) : new Intake<TNext, TRefusal>.Taken(await next(((Taken)this).Value).ConfigureAwait(false));
}
