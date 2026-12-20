using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.Participants.Occurrences;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The adapter's model shapes are the widths Core builds (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(OnnxEventEvidence), typeof(AdditionNetwork))]
public sealed class EventEvidenceShapeTests
{
    [Theory]
    [InlineData("participant rows", OnnxEventEvidence.ParticipantWidth, ParticipantReading.Width)]
    [InlineData("earlier participant rows", OnnxEventEvidence.EarlierParticipantWidth, OccurrenceRow.Width)]
    [InlineData("owner rows", OnnxEventEvidence.OwnerWidth, OwnerFeatures.Width)]
    [InlineData("occurrence labels", OnnxEventEvidence.Probabilities, OccurrenceSentence.Labels)]
    [InlineData("context answers", OnnxEventEvidence.Probabilities, EarlierContext.Labels)]
    [InlineData("reader logits", OnnxEventEvidence.Logits, BagScore.Labels)]
    [InlineData("addition features", AdditionNetwork.Features, AdditionFeatures.Width)]
    public void The_adapters_width_is_cores(string shape, int adapter, int core) => Assert.True(adapter == core, $"{shape}: {adapter} against {core}");
}
