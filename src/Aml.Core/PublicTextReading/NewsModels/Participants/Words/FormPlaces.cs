namespace Aml.Core.PublicTextReading.NewsModels.Participants.Words;

internal static class FormPlaces
{
    internal static IEnumerable<int> Apart(string s, string form)
    {
        for (var i = s.IndexOf(form, StringComparison.OrdinalIgnoreCase); i >= 0; i = s.IndexOf(form, i + form.Length, StringComparison.OrdinalIgnoreCase)) yield return i;
    }
}
