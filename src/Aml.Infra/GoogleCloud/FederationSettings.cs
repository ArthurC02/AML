namespace Aml.Infra.GoogleCloud;

public sealed record FederationSettings(string Audience, string TokenFile, string ServiceAccount)
{
    private const string Section = "GoogleCloud:Federation:";

    public static FederationSettings? Read(string? audience, string? tokenFile, string? serviceAccount)
    {
        if (string.IsNullOrEmpty(audience) && string.IsNullOrEmpty(tokenFile) && string.IsNullOrEmpty(serviceAccount)) return null;
        if (audience is null || !audience.StartsWith("//iam.googleapis.com/projects/", StringComparison.Ordinal) || !audience.All(IsVisible))
            throw new InvalidOperationException($"{Section}Audience must be the workload identity provider's full name, starting //iam.googleapis.com/projects/.");
        if (string.IsNullOrWhiteSpace(tokenFile)) throw new InvalidOperationException($"{Section}Audience is set but {Section}TokenFile is not.");
        if (serviceAccount is null || !serviceAccount.Contains('@') || !serviceAccount.All(c => char.IsAsciiLetterOrDigit(c) || c is '@' or '.' or '-'))
            throw new InvalidOperationException($"{Section}ServiceAccount must be a service account's email address.");
        return new FederationSettings(audience, tokenFile, serviceAccount);
    }

    private static bool IsVisible(char c) => c is > ' ' and < '\u007f';
}
