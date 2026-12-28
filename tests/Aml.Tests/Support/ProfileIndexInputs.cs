using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;

namespace Aml.Tests;

internal static class ProfileIndexInputs
{
    internal static readonly PartyIdentification TaiwanId = new("TW_NATIONAL_ID", "A123456789", "TW");
    internal static readonly PartyIdentification Passport = new("PASSPORT", "P12345678", "TW");

    internal static SourceProfile Keyed(string key, params string[] names) => PairInputs.Listed(names) with { ProfileKey = ProfileKey.Of("DJ:" + key) };

    internal static SourceProfile Holding(this SourceProfile p, params PartyIdentification[] identifications) => p with { Identifications = identifications };

    internal static ProfileIndex Index(params string[] names) => new(names.Select((n, i) => Keyed($"{i + 1}", n)));

    internal static IEnumerable<string> Keys(this IEnumerable<RetrievedCandidate> hits) => hits.Select(h => h.ProfileKey.ToString());

    internal static IEnumerable<(string Key, string Route)> Routes(this IEnumerable<RetrievedCandidate> hits) => hits.Select(h => (h.ProfileKey.ToString(), h.Route));

    internal static IEnumerable<(string Key, string Route, string Name)> Named(this IEnumerable<RetrievedCandidate> hits) =>
        hits.Select(h => (h.ProfileKey.ToString(), h.Route, h.MatchedName));

    internal static IEnumerable<SourceProfile> SameSurnameCrowd()
    {
        string[] chinese = ["文成", "文強", "文民", "文德", "文明", "文宏", "偉華", "振華", "建華", "中華", "國華", "明華", "家豪", "志明", "建宏", "美玲"];
        string[] latin = ["Wen-cheng", "Wen-chiang", "Wen-min", "Wen-te", "Wen-ming", "Wen-hung", "Wei-hua", "Chen-hua", "Chien-hua",
            "Chung-hua", "Kuo-hua", "Ming-hua", "Chia-hao", "Chih-ming", "Chien-hung", "Mei-ling"];
        return chinese.Select((g, i) => Keyed($"C{i:D2}", "張" + g)).Concat(latin.Select((g, i) => Keyed($"L{i:D2}", "Chang " + g)));
    }
}
