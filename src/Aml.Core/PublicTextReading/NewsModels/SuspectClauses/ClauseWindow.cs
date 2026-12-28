using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

internal sealed record ClauseWindow(int Person, int SentenceIndex, string Form, string Span, bool Solo, bool Local, HashSet<string> Types)
{
    private static readonly Regex Past = new(@"前科|前案|他案|另案|刑滿|服刑|出獄|累犯|假釋|曾犯|曾因|曾遭|曾經|曾被|前曾|先前曾");

    internal bool Cues(EventLabel label) => label.IsPrior ? Past.IsMatch(Span) : Types.Contains(label.Kind);
}
