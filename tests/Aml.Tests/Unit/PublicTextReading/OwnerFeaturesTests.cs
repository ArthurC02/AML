using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.OwnerInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(OwnerFeatures), typeof(OwnerSentenceFeatures), typeof(OwnerRivalFeatures), typeof(EventSubject))]
public sealed class OwnerFeaturesTests
{
    private static readonly EventRoster Roster = ParticipantInputs.Roster("張文華遭羈押。李大明到庭。", []);
    private static readonly float One = Participants(1);

    private static float Participants(int n) => Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales.Count(n);

    [Theory]
    [InlineData(.40, 0f, 0, 0f, true)]
    [InlineData(.39, 0f, 0, 0f, false)]
    [InlineData(0, .015f, 0, 0f, true)]
    [InlineData(0, .0149f, 0, 0f, false)]
    [InlineData(0, 0f, .40, 0f, true)]
    [InlineData(0, 0f, .39, 0f, false)]
    [InlineData(0, 0f, 0, .05f, true)]
    [InlineData(0, 0f, 0, .0499f, false)]
    public void A_label_is_active_when_listed_answered_first_held_by_a_rival_or_checked_again(double own, float first, double rival, float check, bool active)
    {
        var options = Options(Roster, [Suspect("張文華", (NewsEventType.Fine, own)), Suspect("李大明", (NewsEventType.Fine, rival))],
            [Asked("李大明", "李大明到庭。", true, "Fine", first), Asked("張文華", "李大明到庭。", false, "Fine", check)]);

        Assert.Equal(active, options[0].Active(ParticipantInputs.Label("Fine")));
        Assert.Equal(active ? 122 : 0, options[0].Rows[ParticipantInputs.Label("Fine")].Length);
    }

    [Fact]
    public void The_chosen_features_of_a_suspect_listed_in_the_sentence_asked()
    {
        var options = Options(Roster, [Suspect("張文華", (NewsEventType.Detention, .9)), Suspect("李大明")],
            [Asked("張文華", "張文華遭羈押。", true, "Detention", .9f), Asked("李大明", "張文華遭羈押。", true, "Detention", .2f),
                Asked("張文華", "李大明到庭。", false, "Detention", .1f)]);
        var x = options[0].Rows[ParticipantInputs.Label("Detention")];

        Assert.Equal([1f, .9f, 1f, 1f, One, One, Participants(2), 1f], new[] { x[0], x[1], x[2], x[3], x[7], x[13], x[14], x[20 + ParticipantInputs.Label("Detention")] });
        Assert.Equal([One, .9f, .9f, (float)(1 - (1d * (1 - .1f)))], new[] { x[49], x[50], x[54], x[68] });
        Assert.Equal([1f, .2f, .9f - .2f, One, 1f, 1f, 1f, 1f], new[] { x[69], x[73], x[74], x[75], x[76], x[77], x[78], x[79] });
        Assert.Equal([0f, One, 1f, 0f, 0f], new[] { x[114], x[115], x[119], x[120], x[121] });
        Assert.True(options[1].Target);
    }

    [Fact]
    public void Two_direct_answers_one_carried_and_a_rival_named_in_one_of_two_lines()
    {
        const string both = "張文華、李大明遭羈押。", alone = "張文華另遭羈押。", neither = "全案移送。";
        var options = Options(ParticipantInputs.Roster(both + alone + neither, []),
            [Suspect("張文華", (NewsEventType.Detention, .5), (NewsEventType.Fine, .5)), Suspect("李大明", (NewsEventType.Detention, .5), (NewsEventType.Fine, .5))],
            [Asked("張文華", both, true, "Detention", .5f), Asked("張文華", alone, true, "Detention", .3f), Asked("張文華", neither, true, "Detention", .2f)]);
        var x = options[0].Rows[ParticipantInputs.Label("Detention")];

        Assert.Equal([.5f, .3f, One, Participants(2), (float)(1 - .5 * (1 - .3f))], x[54..59]);
        Assert.Equal([.2f, 0f, 0f, One, (float)(1 - (1d * (1 - .2f)))], x[59..64]);
        Assert.Equal([One, 1f, .5f, 0f, .5f, .5f], x[95..101]);
    }

    [Fact]
    public void With_Profile_names_the_Profiles_subject_is_the_only_target_even_without_an_entity()
    {
        var options = Options(Roster with { ProfileMode = true }, [Suspect("張文華"), Suspect("李大明")], [Asked("李大明", "李大明到庭。", true, "Fine", .5f)]);
        var x = options[0].Rows[ParticipantInputs.Label("Fine")];

        Assert.Equal([true, false, false], options.Select(o => o.Target));
        Assert.Equal((0f, 0f, 1f), (x[2], x[3], x[19]));
    }
}
