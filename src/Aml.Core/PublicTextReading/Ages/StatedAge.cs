namespace Aml.Core.PublicTextReading.Ages;

/// <summary>An age read next to a name, at the event (時年) or at the report date; uncertain when the mention is not whole or no closed form read it, then spanning Age to Upper.</summary>
public sealed record StatedAge(int Age, bool StatedAtEventTime, bool Uncertain, int? Upper = null);
