using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(EvidenceBounds))]
public sealed class PairedEvidenceBudgetTests
{
    private static FakeEventEvidence Pairing() => new()
    {
        OnVectors = text => new([.. text.Select((_, i) => new TextToken(0, i, i + 1))], new sbyte[text.Length * TokenVectors.Width]),
        OnTokens = text => [.. text.Select((_, i) => new TextToken(0, i, i + 1))],
        OnParticipants = (rows, n, p) => ([.. Enumerable.Range(0, n * p).Select(x => rows[x * 2430] > 0 ? .45f : 0f)], new float[n]),
        OnEarlierParticipants = (rows, n, p) => [.. Enumerable.Range(0, n * p).Select(x => rows[x * 117] > 0 ? .5f : 0f)],
    };

    [Theory]
    [InlineData(2, true)]
    [InlineData(2_001, false)]
    public void A_person_named_in_over_2000_sentences_is_not_put_to_the_subject_reader(int sentences, bool asked)
    {
        var evidence = Pairing();
        var roles = new Dictionary<string, string> { ["張文華"] = "PER-Suspect" };
        var model = new FakeNewsModel(roles, ("張文華", "逮捕", "Arrest", .3f)) { EventEvidence = evidence };
        var text = "張文華昨日出庭，警方隨後逮捕。" + string.Concat(Enumerable.Range(1, sentences - 1).Select(i => $"張文華第{i}次遭起訴。"));

        NewsModelReading.Read(text, ["張文華"], model);

        Assert.Equal((true, asked), (evidence.CallsTo("Participants") > 0, evidence.CallsTo("SubjectReader") > 0));
    }
}
