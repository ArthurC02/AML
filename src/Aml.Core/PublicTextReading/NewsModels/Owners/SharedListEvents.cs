using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

namespace Aml.Core.PublicTextReading.NewsModels.Owners;

internal static class SharedListEvents
{
    private sealed record Support(ListSite Site, HashSet<string> Full, HashSet<string> Part);

    internal static HashSet<string>[]? Of(string text, OwnerVote vote, PairedModels models)
    {
        var options = vote.Options;
        var roster = options.Select((o, s) => (o, s)).Where(x => x.o.Target || (x.o.Who.Suspect && !x.o.Who.People[0].Organisation)).Select(x => x.s).ToArray();
        var qs = NameLists.Sites(text, [.. roster.Select(s => options[s].Who.Forms)], models.Fits).ToArray();
        var pairs = qs.SelectMany(q => new[] { (q.Name, q.Whole), (q.Name, q.Local) }).Distinct().ToArray();
        if (pairs.Length > models.Bounds.ScopeQuestions) return null;
        var answers = pairs.Length > 0 ? models.Events.Events(text, pairs) : [];
        if (answers.Count != pairs.Length) return null;
        var votes = pairs.Zip(answers).ToDictionary(t => t.First, t => t.Second.Where(kv => kv.Value >= EventAnswers.EventThreshold).Select(kv => kv.Key).ToHashSet());
        var info = qs.Select(q => new Support(q, votes[(q.Name, q.Whole)], votes[(q.Name, q.Local)])).ToArray();
        var at = info.ToLookup(q => (q.Site.J, q.Site.Who));
        var held = vote.Kept;
        bool Enabled(ListSite q) => q.Members.Concat(q.Peers).Any(i => held[roster[i]].Count > 0);
        bool Joined(Support row, string h) => row.Site.Members.Any(a => a != row.Site.Who && held[roster[a]].Contains(h)
            && at[(row.Site.J, a)].Any(t => Enabled(t.Site) && (t.Part.Contains(h) || t.Full.Contains(h))));
        bool Separate(Support row, int b, string h) => row.Site.Peers.Length > 0 && vote.Confident[b].Contains(h) && row.Full.Contains(h);
        return [.. options.Select((o, b) => held[b].Concat(!o.Target ? [] : info.Where(v => roster[v.Site.Who] == b && Enabled(v.Site))
            .SelectMany(row => row.Part.Where(h => Joined(row, h) || Separate(row, b, h)))).ToHashSet())];
    }
}
