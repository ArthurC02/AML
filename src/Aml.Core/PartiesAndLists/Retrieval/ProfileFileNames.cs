using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists.Retrieval;

/// <summary>Full-width digits are read as half-width; digits of any other script are no digits here.</summary>
public static partial class ProfileFileNames
{
    /// <param name="NewsNumber">"" for the unnumbered news file; null for a Profile file.</param>
    public sealed record Parsed(ProfileId ProfileId, string? NewsNumber)
    {
        public bool IsNews => NewsNumber is not null;

        /// <summary>The name the case export reads the file under.</summary>
        public string TxtName => IsNews ? $"新聞資訊{NewsNumber}_{ProfileId}.txt" : $"名單資料_{ProfileId}.txt";
    }

    /// <summary>After the last / or \, on every operating system.</summary>
    public static string LastSegment(string name) => name[(name.LastIndexOfAny(['/', '\\']) + 1)..];

    public static Parsed? Parse(string fileName) =>
        Name().Match(CjkText.HalfWidth(LastSegment(fileName))) is { Success: true } m
            ? new Parsed(new(m.Groups["id"].Value), m.Groups["news"].Success ? m.Groups["n"].Value : null)
            : null;

    [GeneratedRegex(@"^(?:名單資料|(?<news>新聞資訊)(?<n>[0-9]{0,6}))_(?<id>[0-9]+)\.(?:txt|html?)$", RegexOptions.IgnoreCase)]
    private static partial Regex Name();
}
