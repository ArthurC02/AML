namespace Aml.Infra.GoogleCloud;

public interface IGoogleTokens
{
    Task<string> AccessAsync(CancellationToken ct);

    Task<string> IdentityAsync(string audience, CancellationToken ct);
}
