namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

// The source document as the NER encoder read it once, and each mention's contexts in it.
internal sealed class EncodedDocument(string normalized, List<BertWordPiece.Token> tokens, float[,] probabilities, float[,] hidden)
{
    private readonly Dictionary<string, float[,]> contexts = new(StringComparer.Ordinal);

    public string Normalized => normalized;

    public float[,] ContextsOf(string mention)
    {
        if (contexts.TryGetValue(mention, out var values)) return values;
        values = MentionContexts.EventContexts(normalized, mention, tokens, probabilities, hidden);
        contexts.Add(mention, values);
        return values;
    }
}
