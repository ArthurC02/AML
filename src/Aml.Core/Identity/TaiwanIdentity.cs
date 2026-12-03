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

    /// <summary>The country a customer's tax registration number is read under (REGISTRATION_NUMBER, TW).</summary>
    public const string RegistrationCountry = "TW";
}
