using System.Text.Json;

internal static partial class NewsGate
{
    internal static void SelfTest()
    {
        CheckProfiles();
        FamilyComparison.SelfTest();
        DiversitySelfTest();
        FreshAnswers.SelfTest();
        EvidenceSelfTest();
        ContextProbe.SelfTest();
        EvidenceOrderCheck.Run();
        EvidenceProbe.SelfTest();
        AnswerCoverage.SelfTest();
        MissTrace.SelfTest();
        CheckMissingKeys();
        Console.WriteLine("WI-07 selftest OK");
    }
    private const string ProfileFixture = """
            {
              "persons":[{"id":"a","party":"Suspect"},{"id":"b","party":"Victim"},{"id":"c","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"prior":true},
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[]},
                {"type":"Bail","certainty":"Negated","persons":["a"],"orgs":[],"prior":true},
                {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"undetermined":true},
                {"type":"Fine","certainty":"Stated","persons":["a"],"orgs":[],"prior":true,"undetermined":true}
              ]
            }
            """;
    private static void CheckProfiles()
    {
        using var fixture = JsonDocument.Parse(ProfileFixture);
        var reference = new Reference(fixture.RootElement);
        var doc = new Doc("", "aa", [], [
            new("a", "PER-Suspect", ["aa"]), new("c", "PER-Suspect", ["bb"]),
            new("b", "PER-Victim", ["aa", "bb"]), new("d", "PER-Suspect", ["cc"])], []);
        var group = Profiles(doc).Single();
        if (!group.Ids.SetEquals(["a", "b", "c"]) || group.Anchor.Id != "a" ||
            !reference.Historical.SetEquals([new("a", "Suspect", "Bail-Negated")]) ||
            !reference.Markers.SetEquals([new("a", "Suspect", "prior")]) ||
            reference.Profile(group.Ids, ["Arrest", "prior", "Fine", "Bail"]) != new Counts(2, 1, 1) ||
            Count(reference.Gold, [new("a", "Victim", "Arrest")]) != new Counts(0, 1, 3) ||
            new Counts(19, 1, 1).Pass || !new Counts(20, 1, 1).Pass)
            throw new InvalidDataException();
    }
    private static void CheckMissingKeys()
    {
        using var fixture = JsonDocument.Parse("""
            {
              "persons":[{"id":"a","party":"Suspect"},{"id":"b","party":"Suspect"}],
              "events":[
                {"type":"Arrest","certainty":"Stated","persons":["a"],"orgs":[],"sentence":"aa x","trigger":"x","prior":true},
                {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"bb y","trigger":"y"},
                {"type":"Arrest","certainty":"Stated","persons":["b"],"orgs":[],"sentence":"cc z","trigger":"z","undetermined":true},
                {"type":"Bail","certainty":"Requested","persons":["a"],"orgs":[],"sentence":"dd w","trigger":"w","prior":true}
              ]
            }
            """);
        var reference = new Reference(fixture.RootElement, new TriggerIndex("aa x。bb y。cc z。dd w。"));
        var missing = reference.Missing(["a", "b"], ["Bail-Requested"]).ToDictionary(x => x.Label);
        if (missing.Count != 2 || missing["Arrest"].Historical || !missing["prior"].Historical ||
            !missing["Arrest"].Sentences.SequenceEqual(["aa x。", "bb y。"]) ||
            !missing["prior"].Sentences.SequenceEqual(["aa x。", "dd w。"])) throw new InvalidDataException();
    }
}
