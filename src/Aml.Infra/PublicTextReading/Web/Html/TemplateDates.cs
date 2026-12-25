using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Dates;
using AngleSharp.Html.Dom;

namespace Aml.Infra.PublicTextReading.Web.Html;

/// <summary>The dates a page's template states, read before its boilerplate is removed, then agreed with the main text's
/// (external-sources.md#publication-date).</summary>
internal sealed record TemplateDates(List<PartialDate>? Metadata, List<PartialDate>? Labelled, List<PartialDate>? UpdatedMeta,
    List<PartialDate>? UpdatedLabel)
{
    public static TemplateDates Of(IHtmlDocument doc)
    {
        var others = new OtherArticles(doc.Body);
        return new(PublishedDates.Metadata(doc, others), PublishedDates.Labelled(doc, others),
            PublishedDates.Updated(doc), PublishedDates.Labelled(doc, others, update: true));
    }

    public (PartialDate? On, PublicationSource Source) Agreed(string text) =>
        PublishedDates.Agreed(Metadata, Both(Labelled, PublishedDates.FromText(text)),
            Both(UpdatedMeta, Both(UpdatedLabel, PublishedDates.FromText(text, update: true))));

    // Either reader gave up (null): MISSING for both.
    private static List<PartialDate>? Both(List<PartialDate>? a, List<PartialDate>? b) => a is null || b is null ? null : [.. a, .. b];
}
