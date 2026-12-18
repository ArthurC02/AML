using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;

namespace Aml.Infra.PublicTextReading.Web.Html;

public sealed record PageText(string? Title, string Text, PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing,
    IReadOnlyList<DefendantRow>? TableRows = null);
