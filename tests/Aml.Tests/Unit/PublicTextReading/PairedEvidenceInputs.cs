using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

internal static class PairedEvidenceInputs
{
    internal const string Arrested = "張文華昨日出庭，警方隨後逮捕。";
    internal const string CarriedText = "張文華昨日出庭。警方隨後逮捕。";
    internal const string Subject = nameof(IEventEvidenceModels.SubjectReader), Cast = nameof(IEventEvidenceModels.CastReader);
    internal const float Low = -9f, High = 9f;

    internal static readonly float AtBar = LogitAt(PairedEvidenceRule.Bar);
    internal static readonly float BelowBar = MathF.BitDecrement(AtBar);
    internal static readonly (string, string, string, float) Answered = ("張文華", "逮捕", "Arrest", .3f);

    private static float[] Logits(float v) => [.. Enumerable.Repeat(v, EventLabels.All.Count)];

    private static float LogitAt(float p)
    {
        var l = MathF.Log(p / (1 - p));
        while (BagScore.Of([Logits(l)])[0] < p) l = MathF.BitIncrement(l);
        while (BagScore.Of([Logits(MathF.BitDecrement(l))])[0] >= p) l = MathF.BitDecrement(l);
        return l;
    }

    internal static FakeEventEvidence Models(float subject = Low, float cast = Low, float owner = 0, List<int[]>? bag = null) => new()
    {
        OnTokens = t => [.. t.Select((c, i) => (c, i)).Where(x => !char.IsWhiteSpace(x.c)).Select(x => new TextToken(100000 + x.c, x.i, x.i + 1))],
        OnVectors = t => new(Characters(t), new sbyte[Characters(t).Count * TokenVectors.Width]),
        OnParticipants = (rows, n, p) => ([.. Enumerable.Range(0, n * p).Select(x => rows[x * 2430] > 0 ? .45f : 0f)], new float[n]),
        OnEarlierParticipants = (rows, n, p) => [.. Enumerable.Range(0, n * p).Select(x => rows[x * 117] > 0 ? .5f : 0f)],
        OnOwner = (_, n) => [.. Enumerable.Repeat(owner, n)],
        OnSubjectReader = (ids, _) =>
        {
            bag?.Add(ids);
            return Logits(subject);
        },
        OnCastReader = (_, _) => Logits(cast),
    };

    internal static FakeEventEvidence Carried()
    {
        var models = Models(BelowBar, BelowBar);
        models.AdditionBar = .1f;
        models.OnAddition = _ => .2f;
        models.OnParticipants = (_, n, p) => (new float[n * p], new float[n]);
        models.OnEarlierParticipants = (_, n, p) => new float[n * p];
        models.OnInEarlierContext = (_, _, _) => [.. EventLabels.All.Take(25).Select(l => l == "Arrest" ? .5f : 0f)];
        return models;
    }

    internal static FakeNewsModel Model(FakeEventEvidence? evidence, params (string Mention, string Word, string Label, float P)[] events) =>
        new(new Dictionary<string, string> { ["張文華"] = "PER-Suspect", ["李大明"] = "PER-Suspect" }, events) { EventInputFits = (_, _) => true, EventEvidence = evidence };

    internal static NewsModelReadout Read(string text, INewsModel model) => NewsModelReading.Read(text, ["張文華"], model);

    internal static NewsModelEntity Entity(NewsModelReadout r, string name) => r.Entities.Single(e => e.Name == name);

    internal static string[] Steps(NewsModelReadout r, string name) => [.. Entity(r, name).Events.Select(EventLabels.Of)];

    internal static string Json(NewsModelReadout r) => JsonSerializer.Serialize(r);
}
