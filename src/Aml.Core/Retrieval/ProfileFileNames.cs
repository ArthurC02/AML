using System.Text.RegularExpressions;
using Aml.Core.Normalization;

namespace Aml.Core.Retrieval;

/// <summary>
/// The one reading of a per-Profile input file name: 名單資料_&lt;id&gt;, 新聞資訊_&lt;id&gt; or 新聞資訊&lt;n&gt;_&lt;id&gt;, as .txt, .html or
/// .htm in any case. Full-width digits are read as half-width (名單資料_１２３.txt is Profile 123); digits of any other script
/// are no digits here, so such a name is no per-Profile file.
/// </summary>
public static partial class ProfileFileNames
{
    /// <param name="NewsNumber">For a news file the digits after 新聞資訊 ("" for the unnumbered one); null for a Profile file.</param>
    public sealed record Parsed(string ProfileId, string? NewsNumber)
    {
        public bool IsNews => NewsNumber is not null;

        /// <summary>The .txt name with half-width digits, the name the case export reads the file under.</summary>
        public string TxtName => IsNews ? $"新聞資訊{NewsNumber}_{ProfileId}.txt" : $"名單資料_{ProfileId}.txt";
    }

    /// <summary>The last segment of a Case input file name: what follows the last / or \, on every operating system; the
    /// name itself when it has neither, "" when it ends in one.</summary>
    public static string LastSegment(string name) => name[(name.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>Null when the name is no per-Profile file name.</summary>
    public static Parsed? Parse(string fileName) =>
        Name().Match(CjkText.HalfWidth(LastSegment(fileName))) is { Success: true } m
            ? new Parsed(m.Groups["id"].Value, m.Groups["news"].Success ? m.Groups["n"].Value : null)
            : null;

    [GeneratedRegex(@"^(?:名單資料|(?<news>新聞資訊)(?<n>[0-9]{0,6}))_(?<id>[0-9]+)\.(?:txt|html?)$", RegexOptions.IgnoreCase)]
    private static partial Regex Name();
}
