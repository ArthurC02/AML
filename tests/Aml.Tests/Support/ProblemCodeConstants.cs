using System.Reflection;
using System.Text.RegularExpressions;

namespace Aml.Tests;

public static partial class ProblemCodeConstants
{
    public static IEnumerable<string> Of(params Assembly[] assemblies) =>
        assemblies.SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Where(v => Code().IsMatch(v));

    [GeneratedRegex("^[A-Z][A-Z_]+$")]
    private static partial Regex Code();
}
