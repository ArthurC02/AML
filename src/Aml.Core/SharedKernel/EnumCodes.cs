using System.Text.Json;

namespace Aml.Core.SharedKernel;

public static class EnumCodes
{
    public static string Code<T>(T value) where T : struct, Enum => JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString());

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
