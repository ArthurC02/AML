namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal static class MentionMeans
{
    // Over tokens a to b, the means of the first `size` hidden states, of the O probability and of each role's B- plus I-
    // probability, followed by `extra` zeros.
    internal static float[] Over(float[,] hidden, float[,] probabilities, int a, int b, int size, int roleCount, int extra)
    {
        var values = new float[size + 1 + roleCount + extra];
        for (var i = a; i < b; i++) AddTokenShare(values, hidden, probabilities, i, b - a, size, roleCount);
        return values;
    }

    private static void AddTokenShare(float[] values, float[,] hidden, float[,] probabilities, int i, int count, int size, int roleCount)
    {
        for (var j = 0; j < size; j++) values[j] += hidden[i, j] / count;
        values[size] += probabilities[i, 0] / count;
        for (var j = 0; j < roleCount; j++) values[size + j + 1] += (probabilities[i, 2 * j + 1] + probabilities[i, 2 * j + 2]) / count;
    }
}
