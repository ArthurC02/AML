namespace Aml.Infra.PublicTextReading.JudicialYuan;

/// <summary>The account the Judicial Yuan gives for its judgment API. Never logged, never in a message.</summary>
public sealed class JudgmentApiSettings
{
    private JudgmentApiSettings(string user, string password) => (User, Password) = (user, password);

    internal string User { get; }

    internal string Password { get; }

    /// <summary>Null when neither is set: this deployment has no account. One without the other stops the start.</summary>
    public static JudgmentApiSettings? Read(string? user, string? password) => (string.IsNullOrWhiteSpace(user), string.IsNullOrWhiteSpace(password)) switch
    {
        (true, true) => null,
        (false, false) => new(user!, password!),
        _ => throw new InvalidOperationException("Judgments:User and Judgments:Password are set together or not at all."),
    };
}
