namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

public sealed record DefendantRow(string Name, int At, int Length);

public sealed record DocumentText(string Text, IReadOnlyList<DefendantRow>? DefendantRows = null);
