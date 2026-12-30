namespace Aml.Core.SharedKernel.TextCleaning;

public static class WordPlaces
{
    public static IEnumerable<int> Every(string text, string word, StringComparison how)
    {
        for (var at = word.Length == 0 ? -1 : text.IndexOf(word, how); at >= 0; at = text.IndexOf(word, at + 1, how)) yield return at;
    }

    public static IEnumerable<int> Apart(string text, string word, StringComparison how)
    {
        for (var at = word.Length == 0 ? -1 : text.IndexOf(word, how); at >= 0; at = text.IndexOf(word, at + word.Length, how)) yield return at;
    }
}
