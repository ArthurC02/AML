using System.Globalization;
using Aml.Core.PublicTextReading.Digest;

namespace Aml.Core.Cases.Report;

internal static class NewsAnswerWords
{
    public const string Medium = "新聞來源";
    public const string PublishedOn = "新聞發布日期";
    public const string Gist = "事件核心摘要";
    public const string Parties = "涉案實體資訊";
    public const string Offences = "犯罪類型與手法描述";
    public const string Place = "事件地點與背景資訊";
    public const string Happened = "事件發生日期";

    public static string Block(int number) => string.Create(CultureInfo.InvariantCulture, $"B｜新聞 {number}　P10–P16");

    public const string NoPublicationDate = "發布日期：未讀出，請看原文";

    public static string Published(string date) => date.Count(c => c == '-') switch
    {
        0 => date + "（只載到年）",
        1 => date + "（只載到月）",
        _ => date,
    };

    public const string FirmNotRead = "此來源只用於比對公司名稱，未讀取事件，請看原文";

    public static string? NewsNotRead(UnreadNews? news) => news is { } unread ? NewsSummaryWords.NotRead(unread) + "，請看原文" : null;

    public static string FirmOfTheList(string? name) => $"公司「{name}」（只比對名稱，未確認事件屬於此公司）";
}
