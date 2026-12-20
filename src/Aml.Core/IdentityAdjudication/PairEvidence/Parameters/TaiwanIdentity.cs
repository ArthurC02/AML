using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Core.IdentityAdjudication.PairEvidence.Parameters;

/// <summary>Taiwan's country profile for the identity rules; another country adds a profile beside it.</summary>
internal static class TaiwanIdentity
{
    /// <summary>A TW_NATIONAL_ID without 發照地 implies it.</summary>
    internal const string NationalIdCountry = "TW";

    // ponytail: Taiwan's Minguo two-digit misreading only; other eras (Japanese ones) when another country profile is added.
    /// <summary>民國 70 = 1981 read as 1970.</summary>
    internal const int MinguoYearOffset = 11;

    // ponytail: role constraints pending business approval. Directors and supervisors need full legal capacity
    // (Company Act art. 192, 216): adulthood was 20 before 2023-01-01 and 18 since. The whole title must be listed
    // ("Director of Marketing" is not a board director); add titles as exports show them.
    internal static readonly HashSet<string> AdultOnlyTitles = new(StringComparer.OrdinalIgnoreCase)
        { "董事", "董事長", "副董事長", "常務董事", "獨立董事", "監察人", "Director", "Supervisor" };

    private const int AdultAgeChangeYear = 2023;
    private const int AdultAgeBeforeChange = 20;
    private const int AdultAgeSinceChange = 18;

    internal static int AdultAgeIn(int year) => year < AdultAgeChangeYear ? AdultAgeBeforeChange : AdultAgeSinceChange;

    internal const string RegistrationCountry = DocumentNumbers.BusinessNumberCountry;
}
