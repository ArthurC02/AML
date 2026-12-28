using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Identifiers;

internal sealed class CollectedIdentifiers(Action? bounded)
{
    private const int MaxFound = 20;

    private readonly HashSet<(NewsIdentifierKind, string)> _read = [];

    private readonly List<NewsIdentifier> _items = [];
    private bool _birthDateOpen;

    public List<NewsIdentifier> Items => _birthDateOpen ? _items.FindAll(i => i.Kind != NewsIdentifierKind.BirthDate) : _items;
    public bool Full => _items.Count >= MaxFound;
    public bool TakesBirthDates { get; set; } = true;

    public void Add(NewsIdentifierKind kind, WrittenText text)
    {
        _birthDateOpen |= kind == NewsIdentifierKind.BirthDate && !TakesBirthDates;
        var item = text.Trim();
        var value = item.Read;
        if (kind == NewsIdentifierKind.IdNumber) value = CjkText.Mask(IdentifierItem.IdCore().Match(value).Value);
        else if (IdentifierItem.IdCore().IsMatch(value)) return;
        if (value.Length == 0 || _read.Contains((kind, value))) return;
        if (Full) { Bound(); return; }
        _read.Add((kind, value));
        _items.Add(kind == NewsIdentifierKind.IdNumber ? new(kind, null, value) : new(kind, item.Written));
    }

    public void Bound() => bounded?.Invoke();
}
