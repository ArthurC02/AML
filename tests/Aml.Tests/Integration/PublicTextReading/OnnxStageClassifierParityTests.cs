using System.Text.Json.Nodes;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Onnx.StageModels;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(OnnxStageClassifier))]
public class OnnxStageClassifierParityTests
{
    /// <summary>
    /// The trained classifier in .NET gives what it gave in training (tokens and ONNX graph): on each dev row's name and
    /// evidence, the label of the final epoch's predictions. Set AML_STAGE_MODEL to the ONNX folder, AML_STAGE_PARITY_ROWS
    /// to the dev rows (stage-clf data/dev.jsonl) and AML_STAGE_PARITY_PRED to their predictions (out/pred-dev-e4.jsonl);
    /// skipped without them.
    /// </summary>
    [Fact]
    public void The_classifier_gives_its_training_predictions_on_the_dev_rows()
    {
        var (model, rows, predictions) = (Environment.GetEnvironmentVariable("AML_STAGE_MODEL"), Environment.GetEnvironmentVariable("AML_STAGE_PARITY_ROWS"),
            Environment.GetEnvironmentVariable("AML_STAGE_PARITY_PRED"));
        Assert.SkipWhen(string.IsNullOrEmpty(model) || string.IsNullOrEmpty(rows) || string.IsNullOrEmpty(predictions),
            "AML_STAGE_MODEL, AML_STAGE_PARITY_ROWS or AML_STAGE_PARITY_PRED is not set: the trained model and its data are outside the repository");
        using var classifier = new OnnxStageClassifier(model!);
        var pairs = File.ReadLines(rows!).Zip(File.ReadLines(predictions!), (r, p) => (Row: JsonNode.Parse(r)!, Pred: JsonNode.Parse(p)!)).ToList();
        Assert.All(pairs, x => Assert.Equal(((string?)x.Row["doc"], (string?)x.Row["person"]?.ToString()), ((string?)x.Pred["doc"], (string?)x.Pred["person"]?.ToString())));

        var same = pairs.Count(x => classifier.Classify((string)x.Row["name"]!, (string)x.Row["evidence"]!) == Enum.Parse<LegalStage>((string)x.Pred["pred"]!, ignoreCase: true));

        TestContext.Current.SendDiagnosticMessage($"same label {same} of {pairs.Count}");
        Assert.True(pairs.Count > 0 && same >= 0.99 * pairs.Count, $"same label {same} of {pairs.Count}");
        // From a whole text too: the evidence is built and read (what a one-line made-up text gives is not the point here).
        Assert.NotNull(classifier.Read("臺北地檢署今日依詐欺罪嫌起訴張文華。", ["張文華"]));
    }
}
