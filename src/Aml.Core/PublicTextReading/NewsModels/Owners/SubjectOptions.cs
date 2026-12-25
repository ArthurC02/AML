namespace Aml.Core.PublicTextReading.NewsModels.Owners;

internal sealed record SubjectOptions(EventSubject Who, bool Target, float[][] Rows)
{
    internal bool Active(int label) => Rows[label].Length > 0;
}
