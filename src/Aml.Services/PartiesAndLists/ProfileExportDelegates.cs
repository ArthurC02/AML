namespace Aml.Services.PartiesAndLists;

// Named, not a bare Func<string, string> or Func<Exception, bool>, so a DI registration resolves only the function it was meant for.

/// <summary>A Profile's hash is taken over this text (Infra ProfileExportReader.ProfileExportText).</summary>
public delegate string ProfileExportText(string content);

/// <summary>True when the content is no readable Profile, not a fault of the reader.</summary>
public delegate bool UnreadableInput(Exception e);
