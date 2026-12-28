using System.Text.Json;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Services.Ports;
using Microsoft.ML.OnnxRuntime;

namespace Aml.Infra.PublicTextReading.Onnx.StageModels;

public sealed partial class OnnxStageClassifier : IStageReader, IDisposable
{
    private const int MaxNameTokens = 32, MinFormChars = 2;
    private const long OpenMark = 1, CloseMark = 2;
    private readonly InferenceSession session;
    private readonly BertWordPiece tokenizer;
    private readonly LegalStage[] labels;
    private readonly int maxLength;

    public OnnxStageClassifier(string directory)
    {
        using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "labels.json")));
        labels = [.. config.RootElement.GetProperty("labels").EnumerateArray().Select(l => Enum.Parse<LegalStage>(l.GetString()!, ignoreCase: true))];
        maxLength = config.RootElement.GetProperty("max_length").GetInt32();
        tokenizer = new BertWordPiece(Path.Combine(directory, "vocab.txt"));
        using var options = EncoderSession.Options();
        session = new InferenceSession(Path.Combine(directory, "model.onnx"), options);
    }

    public string Name => StageReaderNames.Classifier;

    public Task<StageAnswer?> ReadAsync(string text, IReadOnlyList<string> names, TimeSpan timeout, CancellationToken ct)
    {
        var searched = SearchedText.Of(text, names);
        var normalized = TextFolding.NfkcKeepingLength(searched.Text.Read, false);
        var forms = searched.Names.Select(n => TextFolding.NfkcKeepingLength(n, false)).Where(f => f.EnumerateRunes().Count() >= MinFormChars).Distinct(StringComparer.Ordinal).ToList();
        var name = AskedName(forms, searched.Names);
        var budget = maxLength - 3 - Math.Min(MaxNameTokens, Encode(name).Count);
        var evidence = new StageEvidence(normalized, forms).Within(budget, s => Encode(s).Count);
        return Task.FromResult<StageAnswer?>(new(Classify(name, evidence)));
    }

    private static string AskedName(List<string> forms, IReadOnlyList<string> names)
    {
        if (forms.Count > 0) return forms[0];
        return names.Count > 0 ? TextFolding.NfkcKeepingLength(names[0], false) : "";
    }

    internal LegalStage Classify(string name, string evidence)
    {
        var logits = EncoderSession.Run(session, Input(name, evidence));
        if (logits.Length != labels.Length) throw new InvalidDataException("Stage logits differ from labels.json");
        var best = 0;
        for (var i = 1; i < logits.Length; i++) best = logits[i] > logits[best] ? i : best;
        return labels[best];
    }

    internal EncoderInput Input(string name, string evidence)
    {
        var nameIds = Encode(name).Take(MaxNameTokens).ToList();
        var evidenceIds = Encode(evidence).Take(maxLength - 3 - nameIds.Count);
        long[] ids = [tokenizer.Classification, .. nameIds, tokenizer.Separator, .. evidenceIds, tokenizer.Separator];
        var types = new long[ids.Length];
        for (var i = nameIds.Count + 2; i < ids.Length; i++) types[i] = 1;
        return new(ids, types);
    }

    internal List<long> Encode(string s)
    {
        var ids = new List<long>();
        foreach (var piece in Marker().Split(s)) AddPiece(ids, piece);
        return ids;
    }

    private void AddPiece(List<long> ids, string piece)
    {
        if (piece == StageEvidence.Open) ids.Add(OpenMark);
        else if (piece == StageEvidence.Close) ids.Add(CloseMark);
        else if (piece.Length > 0) ids.AddRange(tokenizer.Encode(piece).Select(t => (long)t.Id));
    }

    [GeneratedRegex(@"(\[unused[12]\])")]
    private static partial Regex Marker();

    public void Dispose() => session.Dispose();
}
