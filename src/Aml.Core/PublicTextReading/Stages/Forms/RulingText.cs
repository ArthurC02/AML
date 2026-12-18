namespace Aml.Core.PublicTextReading.Stages.Forms;

/// <summary>A judgment or a court's release of its ruling, read once (<see cref="RulingForm.Parse"/>).</summary>
internal sealed class RulingText
{
    /// <summary>A court's press release (no party lines); else a judgment with 主文.</summary>
    public bool Release { get; init; }

    public bool HasHeading { get; init; }

    /// <summary>The lines under the heading to the order's end; of a release with no heading, all its lines.</summary>
    public string[] Block { get; init; } = [];

    public string[] All { get; init; } = [];

    /// <summary>The person's names; with 被告 when they are the only defendant.</summary>
    public List<string> Own { get; init; } = [];

    public bool Defendant { get; init; }

    private string? orderText, wholeText;

    public string OrderText => orderText ??= RulingForm.Text(this, Block);

    public string WholeText => wholeText ??= RulingForm.Text(this, All);
}
