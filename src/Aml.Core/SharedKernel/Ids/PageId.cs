using System.Security.Cryptography;
using System.Text;

namespace Aml.Core.SharedKernel.Ids;

public readonly record struct PageId
{
    private const int Length = 64;

    private readonly string? text;

    private PageId(string text) => this.text = text;

    public static PageId Of(string canonicalUrl) => new(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalUrl))));

    public static bool TryParse(string? text, out PageId id)
    {
        var shaped = text is { Length: Length } && text.All(char.IsAsciiHexDigitLower);
        id = shaped ? new PageId(text!) : default;
        return shaped;
    }

    public static PageId Parse(string text) => TryParse(text, out var id) ? id : throw new FormatException("Not a page id.");

    public override string ToString() => text ?? throw new InvalidOperationException("default(PageId) names no page.");
}
