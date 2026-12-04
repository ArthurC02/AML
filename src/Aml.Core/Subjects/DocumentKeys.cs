using Aml.Core.Normalization;
using static Aml.Core.Normalization.DocumentNumbers;

namespace Aml.Core.Subjects;

/// <summary>A <see cref="Document"/>'s comparable number and key, by the document number rules of <see cref="DocumentNumbers"/>.</summary>
internal static class DocumentKeys
{
    internal static string? ComparableNumber(Document d, bool person) =>
        TypeKey(d.Type) is not { } type || person && IsEntityType(type) || type != ImoNumberType && d.ComparedCountry() is null
            ? null : ComparableKey(d.Number, type);

    /// <summary>
    /// One string two documents share exactly when <see cref="SameKind"/> holds and their <see cref="ComparableNumber"/>s
    /// are equal: type, compared issuing country (none for an IMO number) and number; null when the document gives no
    /// comparable number. Profile merging and the index's document route post Profiles by it.
    /// </summary>
    internal static string? ComparableDocumentKey(Document d, bool person) =>
        ComparableNumber(d, person) is { } number && TypeKey(d.Type) is { } type
            ? $"{type}|{(type == ImoNumberType ? "" : d.ComparedCountry())}|{number}" : null;

    internal static bool SameKind(Document a, Document b, bool person) =>
        TypeKey(a.Type) is { } type && type == TypeKey(b.Type) && (!person || !IsEntityType(type))
        && (type == ImoNumberType || a.ComparedCountry() is { } country && country == b.ComparedCountry());
}
