using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Identifiers;

internal static class NewsGenders
{
    internal static Gender? OnlyStated(IEnumerable<NewsIdentifier> identifiers) =>
        Stated(identifiers).Distinct().ToList() is [var gender] ? gender : null;

    internal static IEnumerable<Gender> Stated(IEnumerable<NewsIdentifier> identifiers) =>
        identifiers.Where(i => i.Kind == NewsIdentifierKind.Gender && i.Text is [IdentifierWords.Male or IdentifierWords.Female, ..])
            .Select(i => i.Text![0] == IdentifierWords.Male ? Gender.Male : Gender.Female);
}
