using Aml.Core.PublicTextReading.NewsModels.Participants.Frames;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(SupportedEvents))]
public sealed class SupportedEventsTests
{
    [Theory]
    [InlineData(.40f, 0f, 0f, false, false, false, false, false, false, false, true)]
    [InlineData(.39999998f, .5f, .5f, false, false, true, false, false, false, false, true)]
    [InlineData(0f, .69f, .9f, false, false, false, false, false, false, false, false)]
    [InlineData(0f, .70f, .9f, false, false, false, false, false, false, false, true)]
    [InlineData(.9f, 0f, 0f, true, false, false, false, false, false, false, false)]
    [InlineData(.9f, 0f, 0f, true, true, false, false, false, false, false, true)]
    [InlineData(.9f, 0f, 0f, true, false, true, false, false, false, false, true)]
    [InlineData(.3f, .5f, .3f, false, false, false, true, true, false, false, true)]
    [InlineData(.3f, .5f, .3f, false, false, false, true, false, false, false, false)]
    [InlineData(.3f, .5f, .3f, false, false, false, false, true, false, false, false)]
    [InlineData(.3f, .5f, .3f, false, false, false, true, true, true, false, false)]
    [InlineData(.3f, .5f, .3f, false, false, false, true, true, false, true, false)]
    [InlineData(.3f, .5f, .5f, false, false, false, true, true, false, true, true)]
    public void A_label_is_supported_by_the_answer_both_models_or_the_frame(float answer, float earlier, float current, bool lost, bool shared, bool same,
        bool inside, bool local, bool cross, bool multi, bool supported)
    {
        var site = new ParticipantEvidence(0, "Detention", 0, 3, same, shared, lost, answer, earlier, current);
        var evidence = new FramedEvidence(site, inside, cross, multi, local);

        Assert.Equal(supported, SupportedEvents.Supported(evidence));
        Assert.Equal(supported, SupportedEvents.Of([evidence], 1)[0].Contains("Detention"));
    }
}
