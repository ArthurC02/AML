using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading.Identifiers;

/// <summary>What one read keeps: distinct values, an ID number masked, at most MaxFound.</summary>
internal sealed class CollectedIdentifiers(Action? bounded)
{
    private const int MaxFound = 20;

    public List<NewsIdentifier> Items { get; } = [];
    public bool Full => Items.Count >= MaxFound;

    public void Add(NewsIdentifierKind kind, string value)
    {
        value = value.Trim();
        if (kind == NewsIdentifierKind.IdNumber) value = CjkText.Mask(IdentifierItem.IdCore().Match(value).Value);
        // An ID number is only ever kept masked, in its own field: any other item holding one is dropped.
        else if (IdentifierItem.IdCore().IsMatch(value)) return;
        if (value.Length == 0 || Items.Exists(f => f.Kind == kind && (f.Text ?? f.Number) == value)) return;
        if (Full) { bounded?.Invoke(); return; }
        Items.Add(kind == NewsIdentifierKind.IdNumber ? new(kind, null, value) : new(kind, value));
    }

    /// <summary>An item kept only when it is an identifier by itself.</summary>
    public void AddItem(string item)
    {
        if (IdentifierItem.Kind(item) is { } kind) Add(kind, item);
    }
}
