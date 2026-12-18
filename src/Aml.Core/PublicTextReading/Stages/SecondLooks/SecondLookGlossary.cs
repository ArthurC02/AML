namespace Aml.Core.PublicTextReading.Stages.SecondLooks;

internal sealed record StageFact(string FirstQuery, string SecondQuery, string Question, string Verification);

internal static class SecondLookGlossary
{
    // The measured retrieval and verification sizes; lengths count code points.
    public const int TopPassages = 6;
    /// <summary>Retrieved sentences near a name needed to keep only those; with fewer, the best ranked of all are kept.</summary>
    public const int MinNearName = 2;
    public const int MaxPassageChars = 1500;
    public const int ContextSentences = 4;
    public const int MaxContextChars = 1400;
    /// <summary>Where the quote's midpoint sits in a context cropped to <see cref="MaxContextChars"/>.</summary>
    public const int ContextCentre = 700;

    // The embedding model's measured prompt forms, the question's person line and how name forms are joined.
    public const string QueryPrompt = "task: search result | query: ";
    public const string PassagePrompt = "title: none | text: ";
    public const string NamePlaceholder = "{n}";
    public const string PersonLabel = "1：";
    public const char NameSeparator = '、';

    public static StageFact? Fact(LegalStage stage) => stage switch
    {
        LegalStage.Wanted => new("{n} 遭通緝、通緝在案", "檢察官發布通緝 {n} 逃亡未到案",
            "這段文字是否記載此人已遭通緝（已發布通緝）？", "這段文字是否寫出此人已遭通緝（已發布通緝）？"),
        LegalStage.Indicted => new("檢察官起訴 {n}、提起公訴、聲請簡易判決處刑", "{n} 被依罪名提起公訴，起訴書",
            "這段文字是否記載檢察官已對此人提起公訴，或聲請簡易判決處刑？",
            "這段文字是否寫出檢察官已對此人提起公訴或聲請簡易判決處刑？只寫移送、偵辦中、聲請羈押或交保，答 no。"),
        LegalStage.Dismissed => new("{n} 獲不起訴處分、緩起訴處分或撤回起訴", "檢察官對 {n} 為不起訴、緩起訴的處分",
            "這段文字是否記載檢察官已對此人為不起訴處分、緩起訴處分，或撤回起訴？",
            "這段文字是否寫出檢察官對此人為不起訴處分、緩起訴處分或撤回起訴？"),
        LegalStage.Convicted => new("法院判決 {n} 有罪，判處有期徒刑、拘役或罰金", "{n} 被判刑、宣告緩刑、駁回上訴判決確定",
            "這段文字是否記載法院已判決此人有罪（判處徒刑、拘役、罰金，或宣告緩刑，或駁回上訴而維持有罪判決）？",
            "這段文字是否直接寫出法院對此人的有罪結論或刑罰（例如判處有期徒刑、拘役、罰金、宣告緩刑、應執行刑）？只寫「上訴駁回」而沒有寫出原判決對此人的結果，答 no；檢察官求刑或起訴，答 no。"),
        LegalStage.Acquitted => new("法院判決 {n} 無罪", "{n} 獲判無罪，諭知無罪判決",
            "這段文字是否記載法院已判決此人無罪？",
            "這段文字是否寫出法院判決此人無罪，而且沒有寫此人另有其他罪名被判有罪？此人若部分有罪、部分無罪，答 no。"),
        _ => null,
    };
}
