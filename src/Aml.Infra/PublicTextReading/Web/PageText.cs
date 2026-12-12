using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel;

namespace Aml.Infra.PublicTextReading.Web;

public sealed record PageText(string? Title, string Text, PartialDate? PublishedOn = null, PublicationSource PublishedOnSource = PublicationSource.Missing,
    IReadOnlyList<DefendantRow>? TableRows = null);
