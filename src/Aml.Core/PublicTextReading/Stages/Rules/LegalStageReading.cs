using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.Rules;

internal static class LegalStageReading
{
    internal static StageReading FromNews(string news, IReadOnlyList<string> names)
    {
        news = TextFolding.ForReading(news);
        names = [.. names.Select(TextFolding.ForReading)];
        var ruling = RulingText.Parse(news, names);
        var bystander = ruling is { Defendant: false };
        return ruling?.Stage() ?? new ReportText(news, names, bystander).Stage();
    }
}
