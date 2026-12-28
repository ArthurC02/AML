internal static partial class NewsGate
{
    internal static void Wi07(string[] args)
    {
        try
        {
            if (args is ["wi07", "selftest"]) SelfTest();
            else if (args is ["wi07", "order", var file]) EvidenceOrderReport.Read(file);
            else if (args is ["wi07", "paired"]) EvidenceParity();
            else if (args is ["wi07", "diversity", ..]) Diversity(args);
            else Run(Option(args[1..], Mode.Standard));
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"WI-07 failed ({error.GetType().Name})");
            Environment.ExitCode = 64;
        }
    }
    private static T Option<T>(string[] names, T defaultValue) where T : struct, Enum
    {
        if (names.Length == 0) return defaultValue;
        var choices = Enum.GetValues<T>().Where(v => !v.Equals(defaultValue)).ToDictionary(v => v.ToString().ToLowerInvariant());
        if (names.Length == 1 && choices.TryGetValue(names[0], out var value)) return value;
        throw new ArgumentException("Invalid WI-07 mode.");
    }
}
