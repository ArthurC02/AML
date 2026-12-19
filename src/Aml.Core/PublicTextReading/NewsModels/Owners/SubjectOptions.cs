namespace Aml.Core.PublicTextReading.NewsModels.Owners;

/// <summary>A subject with, for a target, each label's owner features: an empty row when the label is not active.</summary>
internal sealed record SubjectOptions(EventSubject Who, bool Target, float[][] Rows)
{
    internal bool Active(int label) => Rows[label].Length > 0;
}
