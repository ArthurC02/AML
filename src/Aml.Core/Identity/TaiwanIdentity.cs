namespace Aml.Core.Identity;

/// <summary>
/// Taiwan's values for the identity rules, one country profile apart from the logic: the national ID, the Minguo calendar,
/// the age of full legal capacity and the tax registration's country. Another country's rules add a profile beside it.
/// </summary>
internal static class TaiwanIdentity
{
    /// <summary>The country the national-ID rules compare (a TW_NATIONAL_ID without 發照地 implies it).</summary>
    public const string NationalIdCountry = "TW";

    /// <summary>Two valid national IDs at least this many positions apart are materially different (NATIONAL_ID_CONFLICT).</summary>
    public const int MinimumDifferentIdCharacters = 3;

    /// <summary>The national ID's second character: 1 for a man, 2 for a woman.</summary>
    public const char MaleIdDigit = '1';
    public const char FemaleIdDigit = '2';

    // ponytail: Taiwan's Minguo two-digit misreading only; other eras (Japanese ones) and per-country settings when another country profile is added.
    /// <summary>A two-digit Minguo year read as a Western 19yy year lands this many years off (民國 70 = 1981 read as 1970).</summary>
    public const int MinguoYearOffset = 11;

    // ponytail: role constraints pending business approval. Directors and supervisors need full legal capacity
    // (Company Act art. 192, 216): adulthood was 20 before 2023-01-01 and 18 since. The whole title must be listed
    // ("Director of Marketing" is not a board director); add titles as exports show them.
    public static readonly HashSet<string> AdultOnlyTitles = new(StringComparer.OrdinalIgnoreCase)
        { "董事", "董事長", "副董事長", "常務董事", "獨立董事", "監察人", "Director", "Supervisor" };

    private const int AdultAgeChangeYear = 2023;
    private const int AdultAgeBeforeChange = 20;
    private const int AdultAgeSinceChange = 18;

    public static int AdultAgeIn(int year) => year < AdultAgeChangeYear ? AdultAgeBeforeChange : AdultAgeSinceChange;

    /// <summary>The country a customer's tax registration number is read under (REGISTRATION_NUMBER, TW) when the customer names no other.</summary>
    public const string RegistrationCountry = "TW";

    private static readonly int[] BusinessNumberWeights = [1, 2, 1, 2, 1, 2, 4, 1];

    /// <summary>
    /// A valid 統一編號 (the Ministry of Finance's check, in force since 2023): exactly 8 digits; each digit times its weight
    /// 1,2,1,2,1,2,4,1, the digits of each product summed; valid when the total is divisible by 5, or, when the 7th digit
    /// is 7 (its product 28 counts as 10, read as 1 or 0), when the total or the total + 1 is.
    /// </summary>
    public static bool IsValidBusinessNumber(string key)
    {
        if (key.Length != BusinessNumberWeights.Length || !key.All(char.IsAsciiDigit)) return false;
        var total = key.Select((c, i) => (c - '0') * BusinessNumberWeights[i]).Sum(product => product / 10 + product % 10);
        return total % 5 == 0 || key[6] == '7' && (total + 1) % 5 == 0;
    }
}
