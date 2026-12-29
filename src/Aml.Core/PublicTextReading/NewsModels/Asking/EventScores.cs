using System.Security.Cryptography;
using System.Text;

namespace Aml.Core.PublicTextReading.NewsModels.Asking;

public sealed record EventScores(string Version, IReadOnlyDictionary<string, IReadOnlyDictionary<string, float>> Answers)
{
    public static string Key(string mention, string sentence) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{mention.Length}:{mention}{sentence}")));
}
