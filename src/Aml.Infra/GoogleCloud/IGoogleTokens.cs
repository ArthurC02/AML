namespace Aml.Infra.GoogleCloud;

/// <summary>This process's own Google identity, never a stored key. A token is never logged nor put in an exception's text.</summary>
public interface IGoogleTokens
{
    /// <summary>For Google's own APIs.</summary>
    Task<string> AccessAsync(CancellationToken ct);

    /// <summary>For a service of ours that checks its caller; <paramref name="audience"/> names that service.</summary>
    Task<string> IdentityAsync(string audience, CancellationToken ct);
}
