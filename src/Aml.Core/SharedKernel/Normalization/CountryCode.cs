namespace Aml.Core.SharedKernel.Normalization;

public sealed class CountryCode
{
    internal static readonly IReadOnlyList<(CountryCode Country, string Alpha3, string Name)> Iso =
        [.. EmbeddedTables.Lines("iso-3166-1.txt").Select(line => line.Split('|')).Select(c => (new CountryCode(c[0]), c[1], c[2]))];

    private static readonly Dictionary<string, CountryCode> ByAlpha2 = Iso.Select(c => c.Country).ToDictionary(c => c.Alpha2, StringComparer.Ordinal);

    public static readonly CountryCode Taiwan = ByAlpha2["TW"];

    private CountryCode(string alpha2) => Alpha2 = alpha2;

    public string Alpha2 { get; }

    public static CountryCode? Of(string alpha2) => ByAlpha2.GetValueOrDefault(alpha2);

    public override string ToString() => Alpha2;
}
