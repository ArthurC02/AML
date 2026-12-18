using System.Text;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Infra.PublicTextReading.Web.Html;

namespace Aml.Tests;

internal static class ProductShortcuts
{
    extension(ProfileMerge)
    {
        public static IReadOnlyList<MergedProfile> Group(IEnumerable<SourceProfile> profiles) => ProfileMerge.Resolve(profiles).Groups;
    }

    extension(MainText)
    {
        /// <summary>Through the bytes a fetch reads, as UTF-8.</summary>
        public static PageText FromHtml(string html) => MainText.FromHtml(Encoding.UTF8.GetBytes(html));
    }
}
