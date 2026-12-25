using Aml.Core.SharedKernel.Normalization.Documents;

namespace Aml.Core.IdentityAdjudication.PairEvidence.Parameters;

internal static class TaiwanIdentity
{
    internal const string NationalIdCountry = "TW";

    internal const int MinguoYearOffset = 11;

    internal static readonly HashSet<string> AdultOnlyTitles = new(StringComparer.OrdinalIgnoreCase)
        { "董事", "董事長", "副董事長", "常務董事", "獨立董事", "監察人", "Director", "Supervisor" };

    private const int AdultAgeChangeYear = 2023;
    private const int AdultAgeBeforeChange = 20;
    private const int AdultAgeSinceChange = 18;

    internal static int AdultAgeIn(int year) => year < AdultAgeChangeYear ? AdultAgeBeforeChange : AdultAgeSinceChange;

    internal const string RegistrationCountry = DocumentNumbers.BusinessNumberCountry;
}
