using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Infra.PublicTextReading.Web.Html;

public sealed record PageText(string? Title, string Text, PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing,
    IReadOnlyList<DefendantRow>? TableRows = null);
