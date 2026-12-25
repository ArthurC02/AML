namespace Aml.Infra.PublicTextReading.JudicialYuan;

public sealed class JudgmentApiSettings
{
    private JudgmentApiSettings(string user, string password) => (User, Password) = (user, password);

    internal string User { get; }

    internal string Password { get; }

    public static JudgmentApiSettings? Read(string? user, string? password) => (string.IsNullOrWhiteSpace(user), string.IsNullOrWhiteSpace(password)) switch
    {
        (true, true) => null,
        (false, false) => new(user!, password!),
        _ => throw new InvalidOperationException("Judgments:User and Judgments:Password are set together or not at all."),
    };
}
