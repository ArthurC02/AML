using Aml.Core.PublicTextReading.Sentences;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class LegalStageReading
{
    internal static StageReading FromNews(WrittenText news, IReadOnlyList<string> names)
    {
        var searched = SearchedText.Of(news, names);
        var ruling = RulingText.Parse(searched);
        var bystander = ruling is { Defendant: false };
        return ruling?.Stage() ?? new ReportText(searched.Text.Read, searched.Names, bystander).Stage();
    }
}
