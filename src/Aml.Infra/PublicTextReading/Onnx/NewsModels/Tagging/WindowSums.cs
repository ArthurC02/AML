namespace Aml.Infra.PublicTextReading.Onnx.NewsModels.Tagging;

internal sealed class WindowSums(int tokens, int tagCount, int hiddenSize)
{
    private readonly int[] windows = new int[tokens];

    internal float[,] Probabilities { get; } = new float[tokens, tagCount];

    internal float[,] Hidden { get; } = new float[tokens, hiddenSize];

    internal void Add((int Start, int End) window, float[] logits, float[]? states)
    {
        for (var i = window.Start; i < window.End; i++)
        {
            AddSoftmax(Probabilities, i, logits.AsSpan((i - window.Start + 1) * tagCount, tagCount));
            windows[i]++;
        }
        if (hiddenSize > 0) AddStates(window, states);
    }

    internal void Average()
    {
        for (var i = 0; i < windows.Length; i++) DivideRow(Probabilities, i, windows[i]);
        for (var i = 0; i < windows.Length; i++) DivideRow(Hidden, i, windows[i]);
    }

    private void AddStates((int Start, int End) window, float[]? states)
    {
        if (states is null || states.Length != (window.End - window.Start + 2) * hiddenSize) throw new InvalidDataException("Invalid encoder hidden states");
        for (var i = window.Start; i < window.End; i++) AddRow(Hidden, i, states.AsSpan((i - window.Start + 1) * hiddenSize, hiddenSize));
    }

    private static void AddRow(float[,] sums, int row, ReadOnlySpan<float> values)
    {
        for (var j = 0; j < values.Length; j++) sums[row, j] += values[j];
    }

    private static void AddSoftmax(float[,] sums, int row, ReadOnlySpan<float> logits)
    {
        var max = float.MinValue;
        foreach (var logit in logits) max = Math.Max(max, logit);
        var total = 0f;
        foreach (var logit in logits) total += MathF.Exp(logit - max);
        for (var j = 0; j < logits.Length; j++) sums[row, j] += MathF.Exp(logits[j] - max) / total;
    }

    private static void DivideRow(float[,] sums, int row, int count)
    {
        for (var j = 0; j < sums.GetLength(1); j++) sums[row, j] /= count;
    }
}
