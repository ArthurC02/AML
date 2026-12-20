namespace Aml.Core.SharedKernel.Normalization;

internal static class GenderValues
{
    private static readonly (Gender Gender, string[] Words)[] Written =
    [
        (Gender.Male, ["男", "男性", "M", "MALE"]),
        (Gender.Female, ["女", "女性", "F", "FEMALE"]),
    ];

    public static readonly Dictionary<string, Gender> WrittenUpperCase =
        Written.SelectMany(g => g.Words.Select(w => (Word: w, g.Gender))).ToDictionary(x => x.Word, x => x.Gender, StringComparer.Ordinal);
}
