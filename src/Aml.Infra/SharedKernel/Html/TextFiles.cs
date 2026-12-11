using System.Text;

namespace Aml.Infra.SharedKernel.Html;

/// <summary>An uploaded or supplied text file's bytes as text, the same for a Case's files and a list import
/// (extraction-and-normalization.md#encoding).</summary>
public static class TextFiles
{
    static TextFiles() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // Big5 fallback

    private const char ByteOrderMark = (char)0xFEFF;
    private const int Big5CodePage = 950;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>UTF-16 after its byte order mark, else strict UTF-8 without a leading byte order mark, else Big5 with
    /// <paramref name="fallback"/> set.</summary>
    public static string Decode(byte[] bytes, out bool fallback)
    {
        fallback = false;
        if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return StrictUtf8.GetString(bytes).TrimStart(ByteOrderMark);
        }
        catch (DecoderFallbackException)
        {
            fallback = true;
            return Encoding.GetEncoding(Big5CodePage).GetString(bytes);
        }
    }
}
