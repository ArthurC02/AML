namespace Aml.Core.PublicTextReading.Ages;

public sealed record StatedAge(int Age, bool StatedAtEventTime, bool Uncertain, int? Upper = null);
