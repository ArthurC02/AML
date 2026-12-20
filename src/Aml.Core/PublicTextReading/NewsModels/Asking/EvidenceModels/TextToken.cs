namespace Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;

/// <summary>A word-piece id with its place in the text.</summary>
public readonly record struct TextToken(int Id, int Start, int End);
