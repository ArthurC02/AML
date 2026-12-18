using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Aml.Infra.PublicTextReading.Web.Fetch;

/// <summary>
/// A site's robots.txt rules for one crawler (RFC 9309): the groups naming the crawler's product token, else the * groups;
/// the longest matching Allow or Disallow wins, Allow on a tie; * matches any characters and a final $ ends the path.
/// Paths are compared percent-encoded (UTF-8, upper-case hex), as a URL's path is sent.
/// </summary>
public sealed partial class Robots
{
    /// <summary>The most of a robots.txt read (RFC 9309 asks for at least 500 KiB).</summary>
    public const int MaxBytes = 512 * 1024;

    public static readonly Robots AllowAll = new([], null);

    private sealed record Rule(string Path, bool Allow)
    {
        private Regex? _pattern;

        // Longer than the best match so far, or as long and Allow; only then is the pattern run.
        public bool Beats((int Length, bool Allow) best, string path) =>
            (Path.Length > best.Length || Path.Length == best.Length && Allow) && Matches(path);

        private bool Matches(string path) => (_pattern ??= new Regex(
            "^" + Regex.Escape(Encoded(Path.TrimEnd('$'))).Replace(@"\*", ".*", StringComparison.Ordinal) + (Path.EndsWith('$') ? "$" : ""),
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)).IsMatch(path);
    }

    private sealed class Group
    {
        public List<string> Agents { get; } = [];
        public List<Rule> Rules { get; } = [];
        public TimeSpan? Delay { get; set; }
    }

    // The groups of a robots.txt as its lines are read: user-agent lines in a row open one group, a rule or delay ends the
    // run; a rule or delay before any user-agent belongs to no group.
    private sealed class GroupsRead
    {
        private Group? _current;
        private bool _lastWasAgent;

        public List<Group> Groups { get; } = [];

        public void Line(string raw)
        {
            var line = raw.Split('#')[0].Trim();
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) return;
            Field(line[..colon].Trim().ToLowerInvariant(), line[(colon + 1)..].Trim());
        }

        private void Field(string key, string value)
        {
            switch (key)
            {
                case "user-agent":
                    Agent(value);
                    break;
                case "allow" or "disallow":
                    _lastWasAgent = false;
                    AddRule(value, key == "allow");
                    break;
                case "crawl-delay":
                    _lastWasAgent = false;
                    Delay(value);
                    break;
                default:
                    // Sitemap, Host and the like belong to no group and do not end one.
                    break;
            }
        }

        private void Agent(string value)
        {
            if (value.Length == 0) return;
            if (!_lastWasAgent || _current is null) Groups.Add(_current = new Group());
            _current.Agents.Add(value.ToLowerInvariant());
            _lastWasAgent = true;
        }

        private void AddRule(string value, bool allow)
        {
            if (_current is not null && value.Length > 0 && _current.Rules.Count < 1_000) _current.Rules.Add(new Rule(value, allow));
        }

        private void Delay(string value)
        {
            if (_current is not null && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s >= 0)
                _current.Delay = TimeSpan.FromSeconds(Math.Min(s, 60));
        }
    }

    private readonly List<Rule> _rules;

    private Robots(List<Rule> rules, TimeSpan? crawlDelay) => (_rules, CrawlDelay) = (rules, crawlDelay);

    /// <summary>The site's Crawl-delay, at most a minute.</summary>
    public TimeSpan? CrawlDelay { get; }

    /// <param name="agent">The crawler's User-Agent; its product tokens (AmlPoC-research in "Mozilla/5.0 (compatible; AmlPoC-research/0.1)") name it.</param>
    public static Robots Parse(string text, string agent)
    {
        var read = new GroupsRead();
        // A byte order mark before the first line is not part of it (RFC 9309 §2.2: UTF-8).
        foreach (var raw in text.TrimStart((char)0xFEFF).Split('\n').Take(10_000)) read.Line(raw);
        var groups = read.Groups;
        var tokens = ProductToken().Matches(agent).Select(m => m.Value.ToLowerInvariant()).Where(t => t is not ("mozilla" or "compatible")).ToHashSet();
        var chosen = groups.Where(g => g.Agents.Exists(tokens.Contains)).ToList();
        if (chosen.Count == 0) chosen = groups.Where(g => g.Agents.Contains("*")).ToList();
        return new Robots(chosen.SelectMany(g => g.Rules).ToList(), chosen.Select(g => g.Delay).FirstOrDefault(d => d is not null));
    }

    /// <param name="pathAndQuery">As sent: percent-encoded (Uri.PathAndQuery).</param>
    public bool Allows(string pathAndQuery)
    {
        var path = UpperHex(pathAndQuery);
        (int Length, bool Allow) best = (-1, true);
        foreach (var rule in _rules) best = rule.Beats(best, path) ? (rule.Path.Length, rule.Allow) : best;
        return best.Allow;
    }

    // A rule written with non-ASCII characters (Disallow: /政策/) matches the percent-encoded path the URL sends.
    private static string Encoded(string rule)
    {
        var sb = new StringBuilder();
        Span<byte> bytes = stackalloc byte[4];
        foreach (var rune in rule.EnumerateRunes()) AppendEncoded(sb, rune, bytes);
        return UpperHex(sb.ToString());
    }

    // An ASCII character as it is, any other as its UTF-8 bytes, each %XX; `bytes` holds the encoding (four bytes).
    private static void AppendEncoded(StringBuilder sb, Rune rune, Span<byte> bytes)
    {
        if (rune.IsAscii)
        {
            sb.Append((char)rune.Value);
            return;
        }
        var n = rune.EncodeToUtf8(bytes);
        foreach (var b in bytes[..n]) sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
    }

    private static string UpperHex(string s) => Escape().Replace(s, m => m.Value.ToUpperInvariant());

    [GeneratedRegex("%[0-9a-fA-F]{2}")]
    private static partial Regex Escape();

    [GeneratedRegex(@"[A-Za-z_\-]+")]
    private static partial Regex ProductToken();
}
