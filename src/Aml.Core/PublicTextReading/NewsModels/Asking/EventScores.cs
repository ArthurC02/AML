using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

public sealed record EventScores(string Version, IReadOnlyDictionary<string, IReadOnlyDictionary<string, float>> Answers)
{
    public static string Key(string mention, string sentence) => TextDigest.InUpperCase($"{mention.Length}:{mention}{sentence}");
}
