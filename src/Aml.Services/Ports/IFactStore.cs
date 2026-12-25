using Aml.Core.PublicTextReading.Pages;

namespace Aml.Services.Ports;

public interface IFactStore
{
    // Readings only added, of kept pages only. The same page and readAt name the same reading: a repeat adds no second one.
    Task AppendAsync(PageRecord page, DateTimeOffset readAt, CancellationToken ct);

    /// <summary>Every fact of the document gone, and a tombstone left by which every reader of the store leaves it out. In whatever
    /// order they come, only a reading made after <paramref name="removedAt"/> is taken again, and one such is not removed.</summary>
    Task RemoveAsync(PageRecord page, DateTimeOffset removedAt, CancellationToken ct);
}
