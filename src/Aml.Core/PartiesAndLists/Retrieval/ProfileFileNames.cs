using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PartiesAndLists.Retrieval;

public static partial class ProfileFileNames
{
    public sealed record Parsed(ProfileId ProfileId, string? NewsNumber)
    {
        public bool IsNews => NewsNumber is not null;

        public string TxtName => IsNews ? $"新聞資訊{NewsNumber}_{ProfileId}.txt" : $"名單資料_{ProfileId}.txt";
    }

    public static string LastSegment(string name) => name[(name.LastIndexOfAny(['/', '\\']) + 1)..];

    public static Parsed? Parse(string fileName)
    {
        var m = Name().Match(TextFolding.HalfWidthDigits(LastSegment(fileName)));
        if (!m.Success) return null;
        return new(new(m.Groups["id"].Value), m.Groups["news"].Success ? m.Groups["n"].Value : null);
    }

    [GeneratedRegex(@"^(?:名單資料|(?<news>新聞資訊)(?<n>[0-9]{0,6}))_(?<id>[0-9]+)\.(?:txt|html?)$", RegexOptions.IgnoreCase)]
    private static partial Regex Name();
}
