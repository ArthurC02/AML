namespace Aml.Infra.Net;

/// <summary>The bounds every outbound request's replies are read under, the page fetch's and the search provider's alike.</summary>
public static class Replies
{
    public const int MaxRedirects = 5;

    /// <summary>Null past <paramref name="max"/>, or cut at it with <paramref name="truncate"/>.</summary>
    internal static async Task<byte[]?> ReadAtMost(HttpResponseMessage reply, int max, CancellationToken ct, bool truncate = false)
    {
        await using var stream = await reply.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0 && copy.Length + read <= max) copy.Write(buffer, 0, read);
        if (read == 0) return copy.ToArray();
        if (!truncate) return null;
        copy.Write(buffer, 0, max - (int)copy.Length);
        return copy.ToArray();
    }
}
