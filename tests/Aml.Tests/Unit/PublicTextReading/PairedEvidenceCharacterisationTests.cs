using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PairedEvidenceReading), typeof(OccurrenceRow), typeof(EventFrames), typeof(OwnerFeatures), typeof(AdditionFeatures), typeof(EventSettlement),
    typeof(DecidedEvents), typeof(SentenceMarks), typeof(SubjectMarkedInput), typeof(CastMarkedInput), typeof(BagScore))]
public sealed class PairedEvidenceCharacterisationTests
{
    private const string Text = "張文華與李大明共同涉嫌詐欺，遭檢方起訴。張文華曾因詐欺遭判刑，前科累累。法院裁定張文華羈押，李大明以十萬元交保。"
        + "至於王小明，警方另案逮捕王小明。被害人陳美玲報案後，李大明否認犯行，檢察官求處罰金。隨後遭通緝。";

    private static readonly (string, string, string, float)[] Answers =
    [
        ("張文華", "起訴", "Indictment", .85f), ("李大明", "起訴", "Indictment", .55f), ("張文華", "前科", "prior", .7f),
        ("張文華", "判刑", "Conviction", .5f), ("張文華", "羈押", "Detention", .9f), ("李大明", "羈押", "Detention", .3f),
        ("李大明", "交保", "Bail", .8f), ("王小明", "逮捕", "Arrest", .6f), ("李大明", "罰金", "Fine", .35f),
        ("李大明", "否認", "Conviction-Negated", .2f), ("張文華", "通緝", "WantedNotice", .25f), ("李大明", "詐欺", "Investigation", .02f),
    ];

    private sealed class Recorder(IReadOnlyDictionary<string, string> roles) : INewsModel
    {
        private readonly FakeNewsModel inner = new(roles, Answers);

        internal List<(string Member, string Entry)> Log { get; } = [];

        internal FakeEventEvidence Evidence { get; } = new();

        public string Version => inner.Version;

        public Func<string, string, bool>? EventInputFits => (form, s) => s.Length < 60 || form == "張文華";

        public IEventEvidenceModels? EventEvidence => Evidence;

        public IReadOnlyList<TaggedSpan> Tag(string text) => inner.Tag(text);

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
        {
            Log.Add(("Events", string.Join('|', pairs.Select(p => p.Mention + "@" + p.Sentence))));
            return inner.Events(text, pairs);
        }
    }

    private static float Frac(double v) => (float)(v - Math.Floor(v));

    private static double Sum(float[] rows, int from, int width) => rows.Skip(from).Take(width).Aggregate(0d, (s, v) => s + v);

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];

    private static string Hash(float[] values) => Hash(MemoryMarshal.AsBytes(values.AsSpan()));

    private static string Hash(int[] values) => Hash(MemoryMarshal.AsBytes(values.AsSpan()));

    private static string Hash(string text) => Hash(Encoding.UTF8.GetBytes(text));

    private static Recorder Model()
    {
        var model = new Recorder(new Dictionary<string, string>
        {
            ["張文華"] = "PER-Suspect",
            ["李大明"] = "PER-Suspect",
            ["王小明"] = "PER-Suspect",
            ["陳美玲"] = "PER-Victim",
            ["檢方"] = "ORG-Other",
        });
        AnswerTexts(model.Evidence, model.Log);
        AnswerRows(model.Evidence, model.Log);
        AnswerReaders(model.Evidence, model.Log);
        return model;
    }

    private static void AnswerTexts(FakeEventEvidence e, List<(string Member, string Entry)> log)
    {
        e.OnTokens = t => [.. t.Select((c, i) => (c, i)).Where(x => !char.IsWhiteSpace(x.c)).Select(x => new TextToken(100000 + x.c, x.i, x.i + 1))];
        e.OnVectors = t =>
        {
            var tokens = Characters(t);
            return new(tokens, [.. Enumerable.Range(0, tokens.Count * TokenVectors.Width).Select(i => (sbyte)((i / TokenVectors.Width * 31 + i % TokenVectors.Width) % 101 - 50))]);
        };
        e.OnInEarlierContext = (form, s, earlier) =>
        {
            log.Add(("InEarlierContext", form + "@" + s + "@" + earlier));
            return [.. Enumerable.Range(0, 25).Select(k => Frac((form.Length * 13 + s.Length * 7 + earlier.Length * 3 + k * 17) / 97.0))];
        };
    }

    private static void AnswerRows(FakeEventEvidence e, List<(string Member, string Entry)> log)
    {
        e.OnParticipants = (rows, n, p) =>
        {
            log.Add(("Participants", $"{n}x{p}:{Hash(rows)}"));
            return ([.. Enumerable.Range(0, n * p).Select(x => Frac(Sum(rows, x * ParticipantReading.Width, ParticipantReading.Width) * .0137))], new float[n]);
        };
        e.OnEarlierParticipants = (rows, n, p) =>
        {
            log.Add(("EarlierParticipants", $"{n}x{p}:{Hash(rows)}"));
            return [.. Enumerable.Range(0, n * p).Select(x => Frac(Sum(rows, x * OccurrenceRow.Width, OccurrenceRow.Width) * .0191 + .3))];
        };
        e.OnOwner = (rows, n) =>
        {
            log.Add(("Owner", $"{n}:{Hash(rows)}"));
            return [.. Enumerable.Range(0, n).Select(x => Frac(Sum(rows, x * OwnerFeatures.Width, OwnerFeatures.Width) * .023))];
        };
    }

    private static void AnswerReaders(FakeEventEvidence e, List<(string Member, string Entry)> log)
    {
        e.OnAddition = x =>
        {
            log.Add(("Addition", Hash(x)));
            return Frac(Sum(x, 0, x.Length) * .031);
        };
        e.OnSubjectReader = (ids, seg) =>
        {
            log.Add(("SubjectReader", $"{seg}:{Hash(ids)}"));
            return [.. Enumerable.Range(0, 26).Select(k => (float)((ids.Sum() + seg + k * 37) % 200 / 20.0 - 5))];
        };
        e.OnCastReader = (ids, seg) =>
        {
            log.Add(("CastReader", $"{seg}:{Hash(ids)}"));
            return [.. Enumerable.Range(0, 26).Select(k => (float)((ids.Sum() * 3 + seg + k * 41) % 200 / 20.0 - 5))];
        };
    }

    private static (string Member, int Calls, string Hash)[] Calls(Recorder model) =>
        [.. model.Log.GroupBy(x => x.Member).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Count(), Hash(string.Join('\n', g.Select(x => x.Entry)))))];

    private static string[] Listed(NewsModelReadout r) =>
        [.. r.Entities.SelectMany(x => x.Events.Select(v => $"{x.Name} {EventLabels.Of(v)} {v.Probability}"))];

    [Fact]
    public void With_a_profile_name_the_models_inputs_and_the_decision_stay_as_recorded()
    {
        var model = Model();

        var r = NewsModelReading.Read(Text, ["張文華"], model);

        Assert.Equal(
        [
            ("Addition", 25, "25EB9CE4DA9BD4E8"), ("EarlierParticipants", 1, "F7599929DE1FAF8C"), ("Events", 4, "348D7BA88EA6B9A2"),
            ("InEarlierContext", 10, "D390BA886C541095"), ("Owner", 1, "1488E19EA7891563"), ("Participants", 1, "2DBE551C338D85A9"),
        ], Calls(model));
        Assert.Equal(
        [
            "張文華 Detention 0.9", "張文華 Indictment 0.85", "張文華 prior 0.7", "張文華 Conviction 0.5", "李大明 Bail 0.8", "李大明 Indictment 0.55",
            "王小明 Arrest 0.6",
        ], Listed(r));
        Assert.Equal("370BCFD604D2ED5A", Hash(JsonSerializer.Serialize(r)));
    }

    [Fact]
    public void Without_profile_names_the_models_inputs_and_the_decision_stay_as_recorded()
    {
        var model = Model();

        var r = NewsModelReading.Read(Text, [], model);

        Assert.Equal(
        [
            ("Addition", 101, "FEABED94B51C505E"), ("CastReader", 2, "B1C45EFFCA02FCEC"), ("EarlierParticipants", 1, "F7599929DE1FAF8C"),
            ("Events", 4, "348D7BA88EA6B9A2"), ("InEarlierContext", 10, "D390BA886C541095"), ("Owner", 1, "7CE777DF3CE70FD4"),
            ("Participants", 1, "2DBE551C338D85A9"), ("SubjectReader", 8, "4367CDBF6DD4C8A8"),
        ], Calls(model));
        Assert.Equal(
        [
            "張文華 Detention 0.9", "張文華 Indictment 0.85", "張文華 prior 0.7", "張文華 Conviction 0.5", "李大明 Bail 0.8", "李大明 Fine 0.65",
            "李大明 Fine-Negated 0.65", "李大明 Indictment 0.55", "王小明 WantedNotice 0.99", "王小明 Detention-Negated 0.99",
            "王小明 Detention-Requested 0.96", "王小明 Detention 0.92", "王小明 Indictment 0.74", "王小明 Arrest 0.6", "檢方 Bail 0.85",
            "檢方 Fine-Negated 0.78", "檢方 Fine 0.76", "檢方 Indictment 0.68", "檢方 Bail-Negated 0.55", "陳美玲 Detention-Requested 0.99",
            "陳美玲 WantedNotice 0.96", "陳美玲 Detention-Negated 0.95", "陳美玲 Bail-Negated 0.86", "陳美玲 Detention 0.75", "陳美玲 Fine-Negated 0.72",
            "陳美玲 Fine 0.71", "陳美玲 Bail 0.5",
        ], Listed(r));
        Assert.Equal("9BC59A8042A9334C", Hash(JsonSerializer.Serialize(r)));
    }

    [Fact]
    public void A_bag_of_three_scores_every_label_as_recorded()
    {
        float[] Logits(int seed) => [.. Enumerable.Range(0, 26).Select(k => (float)((seed * 7 + k * 13) % 23 / 2.5 - 4))];

        Assert.Equal("2C1025F85C8A9AE2", Hash(BagScore.Of([Logits(1), Logits(2), Logits(5)])));
    }
}
