namespace Aml.Core.PublicTextReading.Stages;

/// <summary>The stage readers' names as the vote lists them (stageReaders) and the host logs them.</summary>
public static class StageReaderNames
{
    public const string Rules = "rules";
    public const string Classifier = "classifier";
    public const string LanguageModel = "llm";
    public const string SecondLook = "second-look";
}
