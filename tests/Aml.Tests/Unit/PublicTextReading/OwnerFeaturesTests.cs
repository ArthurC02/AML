using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.OwnerInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The owner model's 122 features and which labels are active (watchlist-and-adverse-information.md#owners).</summary>
[Unit(typeof(OwnerFeatures), typeof(OwnerSentenceFeatures), typeof(OwnerRivalFeatures), typeof(EventSubject))]
public sealed class OwnerFeaturesTests
{
    private const string Text = "張文華遭羈押。李大明到庭。";
    private static readonly float One = Participants(1);

    private static float Participants(int n) => Aml.Core.PublicTextReading.NewsModels.EvidenceTerms.FeatureScales.Count(n);

    [Theory]
    [InlineData(.40, 0f, 0, 0f, true)]          // listed by the reading
    [InlineData(.39, 0f, 0, 0f, false)]
    [InlineData(0, .015f, 0, 0f, true)]         // a first answer reached .015
    [InlineData(0, .0149f, 0, 0f, false)]
    [InlineData(0, 0f, .40, 0f, true)]          // a rival has it listed
    [InlineData(0, 0f, .39, 0f, false)]
    [InlineData(0, 0f, 0, .05f, true)]          // a later asking gave .05
    [InlineData(0, 0f, 0, .0499f, false)]
    public void A_label_is_active_when_listed_answered_first_held_by_a_rival_or_checked_again(double own, float first, double rival, float check, bool active)
    {
        var options = OwnerFeatures.Of(Text, [Suspect("張文華", (NewsEventType.Fine, own)), Suspect("李大明", (NewsEventType.Fine, rival))], false,
            [Asked("李大明", "李大明到庭。", true, "Fine", first), Asked("張文華", "李大明到庭。", false, "Fine", check)], false);

        Assert.Equal(active, options[0].Active(Label("Fine")));
        Assert.Equal(active ? 122 : 0, options[0].Rows[Label("Fine")].Length);
    }

    [Fact]
    public void The_chosen_features_of_a_suspect_listed_in_the_sentence_asked()
    {
        var options = OwnerFeatures.Of(Text, [Suspect("張文華", (NewsEventType.Detention, .9)), Suspect("李大明")], false,
            [Asked("張文華", "張文華遭羈押。", true, "Detention", .9f), Asked("李大明", "張文華遭羈押。", true, "Detention", .2f),
                Asked("張文華", "李大明到庭。", false, "Detention", .1f)], false);
        var x = options[0].Rows[Label("Detention")];

        // 0-1 listed and its probability; 2 no Profile names; 3 suspect; 7 one form; 13 one later asking; 14 two subjects; 31 the one-hot.
        Assert.Equal([1f, .9f, 1f, 1f, One, One, Participants(2), 1f], new[] { x[0], x[1], x[2], x[3], x[7], x[13], x[14], x[20 + Label("Detention")] });
        // 49 one peer; 50 the highest first answer; 54 the best direct answer; 68 1 − (1 − .1) over the later askings.
        Assert.Equal([One, .9f, .9f, (float)(1 - (1d * (1 - .1f)))], new[] { x[49], x[50], x[54], x[68] });
        // The best direct sentence: 69 found, 73 another's first answer there .2, 74 .9 − .2, 75 one Detention trigger, 76-79 four characters from it, in it.
        Assert.Equal([1f, .2f, .9f - .2f, One, 1f, 1f, 1f, 1f], new[] { x[69], x[73], x[74], x[75], x[76], x[77], x[78], x[79] });
        // 114: .9f is below the double .90; 115 one above .40 in a sentence naming only it; 119 no other label listed.
        Assert.Equal([0f, One, 1f, 0f, 0f], new[] { x[114], x[115], x[119], x[120], x[121] });
        Assert.True(options[1].Target);
    }

    [Fact]
    public void With_Profile_names_the_Profiles_subject_is_the_only_target_even_without_an_entity()
    {
        var options = OwnerFeatures.Of(Text, [Suspect("張文華"), Suspect("李大明")], true, [Asked("李大明", "李大明到庭。", true, "Fine", .5f)], false);
        var x = options[0].Rows[Label("Fine")];

        Assert.Equal([true, false, false], options.Select(o => o.Target));
        Assert.Equal((0f, 0f, 1f), (x[2], x[3], x[19]));
    }
}
