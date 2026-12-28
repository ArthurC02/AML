using Aml.Core.PartiesAndLists.Retrieval.Terms;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Unit.PartiesAndLists;

internal static class RetrievalMeasures
{
    public static double NGramScore(string a, string b)
    {
        var x = NameTerms.Grams(NameComparison.NameKey(a, foldVariants: true));
        var y = NameTerms.Grams(NameComparison.NameKey(b, foldVariants: true));
        return TermOverlap.Dice(x.Count, y.Count, y.Count(x.Contains));
    }
}
