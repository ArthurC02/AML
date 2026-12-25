namespace Aml.Core.PublicTextReading.Stages.Forms;

internal sealed class RulingText
{
    public bool Release { get; init; }

    public bool HasHeading { get; init; }

    public string[] Block { get; init; } = [];

    public string[] All { get; init; } = [];

    public List<string> Own { get; init; } = [];

    public bool Defendant { get; init; }

    private string? orderText, wholeText;

    public string OrderText => orderText ??= RulingForm.Text(this, Block);

    public string WholeText => wholeText ??= RulingForm.Text(this, All);
}
