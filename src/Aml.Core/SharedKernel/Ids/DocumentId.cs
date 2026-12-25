using System.Security.Cryptography;
using System.Text;

namespace Aml.Core.SharedKernel.Ids;

public readonly record struct DocumentId
{
    private const int Length = 64;

    private readonly string? text;

    private DocumentId(string text) => this.text = text;

    public static DocumentId Of(string canonicalUrl) => new(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalUrl))));

    public static bool TryParse(string? text, out DocumentId id)
    {
        var shaped = text is { Length: Length } && text.All(char.IsAsciiHexDigitLower);
        id = shaped ? new DocumentId(text!) : default;
        return shaped;
    }

    public static DocumentId Parse(string text) => TryParse(text, out var id) ? id : throw new FormatException("Not a document id.");

    public override string ToString() => text ?? throw new InvalidOperationException("default(DocumentId) names no document.");
}
