using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(DocumentRoles))]
public sealed class DocumentRolesTests
{
    private static readonly string[] Seven = ["PER-Suspect", "PER-Victim", "PER-Official", "PER-Other", "ORG-Suspect", "ORG-Victim", "ORG-Other"];
    private static readonly string[] Eight = [.. Seven, "PER-Witness"];

    private static string[] Labels(string[] roles) => ["O", .. roles.SelectMany(r => new[] { "B-" + r, "I-" + r })];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Document_roles_share_source_forms_and_adjust_B_and_I_without_changing_other_tokens(bool includeWitness)
    {
        var roles = includeWitness ? Eight : Seven;
        var labels = Labels(roles);
        var tokens = new List<TextToken> { new(1, 0, 1), new(1, 2, 3), new(1, 4, 5) };
        var probabilities = new float[3, labels.Length];
        probabilities[0, 1] = 0.8f; probabilities[0, 3] = 0.2f;
        probabilities[1, 1] = 0.2f; probabilities[1, 3] = 0.8f;
        probabilities[2, 0] = 1;
        var states = new TokenStates(tokens, probabilities, new float[,] { { 2 }, { 6 }, { 9 } });
        var groups = DocumentRoles.Groups("A A B", states, labels);
        Assert.Single(groups);
        Assert.Equal([(0, 1), (1, 2)], groups[0]);
        AssertShared(groups, states, roles.Length);
        var original = (float[,])probabilities.Clone();
        DocumentRoles.ApplyRoleBiases(probabilities, groups, new float[roles.Length + 1]);
        Assert.True(Math.Abs(probabilities[0, 1] - original[0, 1]) < 1e-6);
        float[] bias = [0, 3, .. new float[roles.Length - 1]];
        DocumentRoles.ApplyRoleBiases(probabilities, groups, bias);
        Assert.True(probabilities[1, 1] > probabilities[1, 3]);
        Assert.Equal(1, probabilities[2, 0]);
    }

    private static void AssertShared(List<List<(int, int)>> groups, TokenStates states, int roles)
    {
        var (features, mask) = DocumentRoles.Inputs(groups, states);
        Assert.Equal(2, features[0, 0, 0]); Assert.Equal(6, features[0, 1, 0]);
        Assert.Equal(0.8f, features[0, 0, 2]); Assert.Equal(0.8f, features[0, 1, 3]);
        Assert.Equal(roles + 2, features.Dimensions[2]);
        Assert.Equal(1, mask[0, 0]); Assert.Equal(1, mask[0, 1]);
    }

    [Fact]
    public void An_eighth_document_role_has_its_own_feature()
    {
        var labels = Labels(Eight);
        var probabilities = new float[1, labels.Length];
        probabilities[0, 0] = 0.2f;
        probabilities[0, 15] = 0.8f;

        var states = new TokenStates([new(1, 0, 1)], probabilities, new float[,] { { 1 } });
        var (features, _) = DocumentRoles.Inputs(DocumentRoles.Groups("A", states, labels), states);

        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0.8f], Enumerable.Range(2, Eight.Length).Select(f => features[0, 0, f]));
    }

    [Fact]
    public void Eight_role_biases_use_the_full_stride_for_each_mention_group()
    {
        var labels = Labels(Eight);
        var tokens = new List<TextToken> { new(1, 0, 1), new(1, 2, 3), new(1, 4, 5) };
        var probabilities = new float[3, labels.Length];
        probabilities[0, 0] = 0.4f; probabilities[0, 15] = 0.6f;
        probabilities[1, 0] = 0.4f; probabilities[1, 1] = 0.6f;
        probabilities[2, 0] = 1;
        var groups = DocumentRoles.Groups("A B C", new(tokens, probabilities, new float[,] { { 1 }, { 2 }, { 3 } }), labels);
        Assert.Equal(2, groups.Count);

        var biases = new float[groups.Count * (Eight.Length + 1)];
        biases[8] = 4;
        biases[Eight.Length + 2] = 4;
        DocumentRoles.ApplyRoleBiases(probabilities, groups, biases);

        Assert.True(probabilities[0, 15] > 0.6f);
        Assert.True(probabilities[1, 1] > 0.6f);
        Assert.Equal(1, probabilities[2, 0]);
    }

    [Fact]
    public void A_mentions_features_are_the_means_of_its_tokens_hidden_states_O_and_role_probabilities()
    {
        var hidden = new float[,] { { 2 }, { 4 }, { 8 } };
        var probabilities = new float[,] { { 0.5f, 0.25f, 0.25f }, { 1, 0, 0 }, { 0, 1, 0 } };

        var (features, mask) = DocumentRoles.Inputs([[(2, 3), (1, 2)], [(0, 2)]], new([], probabilities, hidden));

        Assert.Equal(new float[] { 8, 0, 1, 4, 1, 0, 3, 0.75f, 0.25f, 0, 0, 0 }, features.ToArray());
        Assert.Equal(new float[] { 1, 1, 1, 0 }, mask.ToArray());
    }

    [Fact]
    public void A_role_bias_reweights_the_mentions_tokens_B_and_I_and_leaves_the_others()
    {
        var probabilities = new float[,] { { 0.5f, 0.25f, 0.25f }, { 0.2f, 0.3f, 0.5f } };
        float[] bias = [0, MathF.Log(2)];

        DocumentRoles.ApplyRoleBias(probabilities, (0, 1), bias);

        Assert.All(new[] { probabilities[0, 0], probabilities[0, 1], probabilities[0, 2] }, p => Assert.Equal(1 / 3f, p, 6));
        Assert.Equal((0.2f, 0.3f, 0.5f), (probabilities[1, 0], probabilities[1, 1], probabilities[1, 2]));
    }
}
