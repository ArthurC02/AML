using System.ComponentModel;
using Aml.Core.SharedKernel;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record ProfileNotes(
    [property: Description("附註原文")][property: Sensitivity(Sensitivity.Personal)] string Raw,
    [property: Description("在名單檔中的位置（名單資料_<編號>.txt:<行>）")] string Location,
    [property: Description("依原文標籤分出的段落，依原文順序")] IReadOnlyList<ProfileNotePart> Parts)
{
    /// <summary>A spreadsheet cell's limit; it also bounds the cost of NotesEvents.Read.</summary>
    public const int MaxCharacters = 32_767;
}
