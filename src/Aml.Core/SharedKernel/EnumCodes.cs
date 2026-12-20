using System.Text;

namespace Aml.Core.SharedKernel;

public static class EnumCodes
{
    public static string Code<T>(T value) where T : struct, Enum =>
        Codes<T>.ByValue.TryGetValue(value, out var code) ? code : Build(value.ToString());

    private static class Codes<T> where T : struct, Enum
    {
        public static readonly Dictionary<T, string> ByValue = Enum.GetValues<T>().Distinct().ToDictionary(v => v, v => Build(v.ToString()));
    }

    private static string Build(string name)
    {
        var code = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
            code.Append(StartsWord(name, i) ? "_" : "").Append(char.ToUpperInvariant(name[i]));
        return code.ToString();
    }

    private static bool StartsWord(string name, int i) =>
        i > 0 && char.IsUpper(name[i])
        && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]) || (char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1])));

    /// <summary>Accepts IN_REVIEW or InReview in any case; unlike Enum.TryParse, never a number.</summary>
    public static bool TryParseCode<T>(string code, out T value) where T : struct, Enum
    {
        var nameWithoutUnderscores = code.Replace("_", "", StringComparison.Ordinal);
        var name = Enum.GetNames<T>().FirstOrDefault(n => n.Equals(nameWithoutUnderscores, StringComparison.OrdinalIgnoreCase));
        value = name is null ? default : Enum.Parse<T>(name);
        return name is not null;
    }

    public static T ParseCode<T>(string code) where T : struct, Enum =>
        TryParseCode<T>(code, out var value) ? value : throw new FormatException($"'{code}' is not a {typeof(T).Name} code.");
}
