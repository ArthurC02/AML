using System.Buffers;

namespace Aml.Core.PartiesAndLists.Retrieval.Pooling;

/// <summary>A rented array's tail holds another search's values; slots start stale unless rented with <c>clear: true</c>.</summary>
internal sealed class PooledArray<T> : IDisposable
{
    private T[]? _rented;

    public int Length { get; }

    public PooledArray(int length, bool clear = false)
    {
        _rented = ArrayPool<T>.Shared.Rent(length);
        Length = length;
        if (clear) Array.Clear(_rented, 0, length);
    }

    public Span<T> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(_rented is null, this);
            return _rented.AsSpan(0, Length);
        }
    }

    public ref T this[int index] => ref Span[index];

    public void Dispose()
    {
        if (_rented is null) return;
        ArrayPool<T>.Shared.Return(_rented);
        _rented = null;
    }
}
