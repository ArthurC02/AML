using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Identifiers;

internal sealed class CollectedIdentifiers(Action? bounded)
{
    private const int MaxFound = 20;

    public List<NewsIdentifier> Items { get; } = [];
    public bool Full => Items.Count >= MaxFound;

    public void Add(NewsIdentifierKind kind, string value)
    {
        value = value.Trim();
        if (kind == NewsIdentifierKind.IdNumber) value = CjkText.Mask(IdentifierItem.IdCore().Match(value).Value);
        else if (IdentifierItem.IdCore().IsMatch(value)) return;
        if (value.Length == 0 || Items.Exists(f => f.Kind == kind && (f.Text ?? f.Number) == value)) return;
        if (Full) { Bound(); return; }
        Items.Add(kind == NewsIdentifierKind.IdNumber ? new(kind, null, value) : new(kind, value));
    }

    public void Bound() => bounded?.Invoke();

    public void AddItem(string item)
    {
        if (IdentifierItem.Kind(item) is { } kind) Add(kind, item);
    }
}
