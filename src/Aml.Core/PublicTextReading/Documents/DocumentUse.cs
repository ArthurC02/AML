using System.ComponentModel;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.SharedKernel.Ids;

namespace Aml.Core.PublicTextReading.Documents;

public sealed record DocumentUse(
    [property: Description("文件編號")] DocumentId DocumentId,
    [property: Description("網頁的正規化網址，或裁判書的公開網址")] string Url,
    [property: Description("取得時間")] DateTimeOffset? FetchedAt,
    [property: Description("回應內容的 SHA-256")] string? ContentHash,
    [property: Description("內文（UTF-8）的 SHA-256：此 revision 所用的內文版本")] string TextHash,
    [property: Description("讀取此文件的新聞模型版本；讀取時沒有新聞模型時省略")] string? NewsModelVersion = null,
    [property: Description("分析當時該版本是否為目前版本：CURRENT 與本機新聞模型的版本相同，NOT_CURRENT 本機已停用新聞模型或版本不同（模型讀出的人物仍為候選人，請以原文為準），UNKNOWN 文件由公開資料平台讀取，本機不知道其目前版本；沒有新聞模型版本時省略")] ModelStanding? NewsModelStanding = null);
