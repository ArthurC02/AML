using System.Globalization;
using System.Text.RegularExpressions;

namespace Aml.Infra.PublicTextReading.Web.Fetch;

public sealed partial class Robots
{
    public const int MaxBytes = 512 * 1024;

    public static readonly Robots AllowAll = new([], null);

    private sealed record Rule(string Path, bool Allow)
    {
        private Regex? _pattern;

        public bool Beats((int Length, bool Allow) best, string path)
        {
            if (Path.Length < best.Length || Path.Length == best.Length && !Allow) return false;
            if (_pattern is not null) return _pattern.IsMatch(path);
            var encoded = UpperHex(string.Concat(Path.TrimEnd('$').EnumerateRunes().Select(r => r.IsAscii ? r.ToString() : Uri.EscapeDataString(r.ToString()))));
            _pattern = new Regex("^" + Regex.Escape(encoded).Replace(@"\*", ".*", StringComparison.Ordinal) + (Path.EndsWith('$') ? "$" : ""),
                RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
            return _pattern.IsMatch(path);
        }
    }

    private sealed class Group
    {
        public List<string> Agents { get; } = [];
        public List<Rule> Rules { get; } = [];
        public TimeSpan? Delay { get; set; }
    }

    private sealed class GroupsRead
    {
        private Group? _current;
        private bool _lastWasAgent;

        public List<Group> Groups { get; } = [];

        public void Agent(string key, string value)
        {
            if (key != "user-agent" || value.Length == 0) return;
            if (!_lastWasAgent || _current is null) Groups.Add(_current = new Group());
            _current.Agents.Add(value.ToLowerInvariant());
            _lastWasAgent = true;
        }

        public void AddRule(string key, string value)
        {
            if (key is not ("allow" or "disallow")) return;
            _lastWasAgent = false;
            if (_current is not null && value.Length > 0 && _current.Rules.Count < 1_000) _current.Rules.Add(new Rule(value, key == "allow"));
        }

        public void Delay(string key, string value)
        {
            if (key != "crawl-delay") return;
            _lastWasAgent = false;
            if (_current is not null && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s >= 0)
                _current.Delay = TimeSpan.FromSeconds(Math.Min(s, 60));
        }
    }

    private readonly List<Rule> _rules;

    private Robots(List<Rule> rules, TimeSpan? crawlDelay) => (_rules, CrawlDelay) = (rules, crawlDelay);

    public TimeSpan? CrawlDelay { get; }

    public static Robots Parse(string text, string agent)
    {
        var read = new GroupsRead();
        foreach (var field in text.TrimStart((char)0xFEFF).Split('\n').Take(10_000).Select(line => line.Split('#')[0].Trim().Split(':', 2)).Where(f => f.Length == 2))
        {
            var (key, value) = (field[0].Trim().ToLowerInvariant(), field[1].Trim());
            read.Agent(key, value);
            read.AddRule(key, value);
            read.Delay(key, value);
        }
        var groups = read.Groups;
        var tokens = ProductToken().Matches(agent).Select(m => m.Value.ToLowerInvariant()).Where(t => t is not ("mozilla" or "compatible")).ToHashSet();
        var chosen = groups.Where(g => g.Agents.Exists(tokens.Contains)).ToList();
        if (chosen.Count == 0) chosen = groups.Where(g => g.Agents.Contains("*")).ToList();
        return new Robots(chosen.SelectMany(g => g.Rules).ToList(), chosen.Select(g => g.Delay).FirstOrDefault(d => d is not null));
    }

    public bool Allows(string pathAndQuery)
    {
        var path = UpperHex(pathAndQuery);
        (int Length, bool Allow) best = (-1, true);
        foreach (var rule in _rules) best = rule.Beats(best, path) ? (rule.Path.Length, rule.Allow) : best;
        return best.Allow;
    }

    private static string UpperHex(string s) => Escape().Replace(s, m => m.Value.ToUpperInvariant());

    [GeneratedRegex("%[0-9a-fA-F]{2}")]
    private static partial Regex Escape();

    [GeneratedRegex(@"[A-Za-z_\-]+")]
    private static partial Regex ProductToken();
}
