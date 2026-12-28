using System.ComponentModel;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Conditions;
using Aml.Core.Cases.Scoring;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.Cases;

public sealed record InputFile(
    [property: Description("輸入檔名")] string Name,
    [property: Description("檔案內容的 SHA-256（multipart 為上傳位元組；JSON 輸入與重新分析為文字的 UTF-8）")] string Sha256);

public sealed record ProfileUse(
    [property: Description("名單編號（不含 DJ: 前綴）")] ProfileId ProfileId,
    [property: Description("LIST_DATABASE：內容與名單庫某一版相同；CASE_FILES：只來自案件檔")] string Origin,
    [property: Description("相同內容的名單庫版本；只來自案件檔時為 null")] int? ListVersion,
    [property: Description("正規化匯出文字的 SHA-256，與名單庫的內容雜湊同一算法")] string? ContentHash);

public sealed record DocumentUse(
    [property: Description("文件編號")] DocumentId DocumentId,
    [property: Description("網頁的正規化網址，或裁判書的公開網址")] string Url,
    [property: Description("取得時間")] DateTimeOffset? FetchedAt,
    [property: Description("回應內容的 SHA-256")] string? ContentHash,
    [property: Description("內文（UTF-8）的 SHA-256：此 revision 所用的內文版本")] string TextHash,
    [property: Description("讀取此文件的新聞模型版本；讀取時沒有新聞模型時省略")] string? NewsModelVersion = null,
    [property: Description("分析當時該版本是否為目前版本：CURRENT 與本機新聞模型的版本相同，NOT_CURRENT 本機已停用新聞模型或版本不同（模型讀出的人物仍為候選人，請以原文為準），UNKNOWN 文件由公開資料平台讀取，本機不知道其目前版本；沒有新聞模型版本時省略")] ModelStanding? NewsModelStanding = null)
{
    public static DocumentUse Of(DocumentRecord document, ModelInUse inUse)
    {
        var readBy = document.Model?.Version;
        return new(document.DocumentId, document.Url, document.FetchedAt, document.ContentHash, DocumentSnapshots.TextHash(document.Text!), readBy, readBy is null ? null : inUse.StandingOf(readBy));
    }
}

public sealed record NameFrequencyUse(
    [property: Description("國家（ISO 3166-1 alpha-2）")] string Country,
    [property: Description("姓名統計資料檔")] string Source,
    [property: Description("姓與名不獨立的倍數（NameFrequency:<國家>:DependenceFactor）")] double DependenceFactor,
    [property: Description("估計同名同姓人數上限（整數），超過即為常見姓名（NameFrequency:<國家>:MaxNamesakes）")] int MaxNamesakes)
{
    public static List<NameFrequencyUse> Of(NameFrequencyPolicy policy) =>
        [.. policy.Countries.OrderBy(c => c.Profile.Country.Alpha2, StringComparer.Ordinal)
            .Select(c => new NameFrequencyUse(c.Profile.Country.Alpha2, c.Profile.Source, c.Settings.DependenceFactor, c.Settings.MaxNamesakes))];
}

public sealed record AnalysisLineage(
    [property: Description("輸入檔與其雜湊")] IReadOnlyList<InputFile> InputFiles,
    [property: Description("分析用到的每一筆名單與其來源版本")] IReadOnlyList<ProfileUse> Profiles,
    [property: Description("名單條件規則版本")] string SourcePolicyVersion,
    [property: Description("代碼字典版本")] string CodeCatalogVersion,
    [property: Description("儲存格式（JSON Schema）版本")] int SchemaVersion,
    [property: Description("應用程式版本（組件 informational version）")] string AppVersion,
    [property: Description("分析基準日（銀行時區 Analysis:TimeZone 的當地日期，預設 Asia/Taipei）：PEP 職務是否都已結束、日期是否晚於分析日以此日判斷")] DateOnly AsOf,
    [property: Description("姓名與出生日期直接相符所用的各國姓名統計與當時生效的設定值")] IReadOnlyList<NameFrequencyUse> NameFrequency,
    [property: Description("比對權重（Fellegi-Sunter）參數集版本（Identity:FellegiSunterParameters）")] string MatchWeightParameters,
    [property: Description("說明中證據分數所用的評分規則版本（提案，未核准；只說明證據，不判定）")] string ScorePolicyVersion,
    [property: Description("讀了附加新聞的新聞模型版本；未設定模型或沒有警示附有新聞時為 null")] string? NewsModelVersion = null,
    [property: Description("分析所用的網頁與裁判書及其內文版本；固定在案件輸入檔中，重新分析讀同一版本；都沒有時省略")] IReadOnlyList<DocumentUse>? Documents = null)
{
    public const string ListDatabase = "LIST_DATABASE";
    public const string CaseFiles = "CASE_FILES";

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "AML0023", Justification = "Six separate origins that the lineage records")]
    public static AnalysisLineage Of(CaseInput input, IReadOnlyList<ProfileUse> profiles, DateOnly asOf, string appVersion, IdentityRules rules, ModelInUse newsModel)
    {
        var inputFiles = (input.SourceHashes ?? new Dictionary<string, string>()).OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => new InputFile(f.Key, f.Value)).ToList();
        var documents = input.Documents?.Select(d => DocumentUse.Of(d, newsModel)).ToList();
        return new(inputFiles, profiles, SourceConditions.PolicyVersion, CodeCatalog.Version, StoredFormat.Version, appVersion, asOf,
            NameFrequencyUse.Of(rules.NameFrequency), rules.MatchWeight.Version, ScoringPolicy.Version, Documents: documents);
    }
}
