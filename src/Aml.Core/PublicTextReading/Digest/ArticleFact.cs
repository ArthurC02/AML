using System.ComponentModel;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Digest;

public enum ArticleFactKind { DeedMethod, DeedPlace, DeedDate }

public enum ArticleFactDrop { NotInText, PieceTooLong, SentenceTooLong, AgencyPlace }

public sealed record ArticleFact(
    [property: Description("語言模型認為該句可能寫到的事實種類，見 /api/v1/codes；未經確認")] ArticleFactKind Kind,
    [property: Description("語言模型指出的文字所在句子的原文，由規則找出，最多 200 字；有多句時為第一句；不指明是誰的行為")][property: Sensitivity(Sensitivity.Personal)] string Quote);

public sealed record DroppedFacts(
    [property: Description("未採用的原因，見 /api/v1/codes")] ArticleFactDrop Reason,
    [property: Description("筆數")] int Count);

public sealed record ArticleFactsReading(
    [property: Description("語言模型、提示與核對規則的版本")] string Version,
    [property: Description("語言模型指出、經規則在原文找到的句子，供人判讀；讀過但沒有時為空")] IReadOnlyList<ArticleFact> Facts,
    [property: Description("語言模型回答但未採用的筆數，依原因")] IReadOnlyList<DroppedFacts> Dropped);

public sealed record ArticleFactClaim(ArticleFactKind Kind, string Piece);

public sealed record ReadArticle(NewsText News, IReadOnlyList<NewsPerson> People, IReadOnlyList<NewsEvent> Events)
{
    public string Text => News.Text.Written;
}
