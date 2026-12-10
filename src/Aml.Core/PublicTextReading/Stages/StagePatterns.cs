using System.Text.RegularExpressions;
using Aml.Core.SharedKernel;

namespace Aml.Core.PublicTextReading.Stages;

/// <summary>The structure of a wording; its words come from <see cref="StageGlossary"/>.</summary>
internal static partial class StagePatterns
{
    // Non-backtracking: a backtracking engine rescans to the end from every unclosed opening quote (1M 「 is quadratic).
    [GeneratedRegex("「[^」]*」|『[^』]*』|“[^”]*”", RegexOptions.NonBacktracking)]
    internal static partial Regex Quoted();

    [GeneratedRegex(StageGlossary.DismissalWords)]
    internal static partial Regex Dismissal();

    [GeneratedRegex("(?<!" + StageGlossary.NotProsecutedBefore + ")提起公訴")]
    internal static partial Regex PublicProsecution();

    // 聲請簡易判決處刑 is the summary form of an indictment.
    [GeneratedRegex("(?<!" + StageGlossary.NotIndictedBefore + ")起訴(?!" + StageGlossary.IndictmentNouns + ")|聲請簡易判決處刑")]
    internal static partial Regex Indictment();

    // 判 with the penalty itself (判張文華有期徒刑三年, 判1年6月); between them only 決 / 處 and a name fit, and 審判, 裁判,
    // 談判, 判斷 … are other words.
    [GeneratedRegex(StageGlossary.ConvictionWords + @"|(?<!(?<![一二三更初原])審|[裁談批評誤研預])判(?>[決處]?)(?![前後時斷期])(?:[他她]|\p{IsCJKUnifiedIdeographs}{2,4}?)??(?:" + StageGlossary.Penalties + "|[0-9一二三四五六七八九十兩]+(?:" + StageGlossary.TermUnits + "))")]
    internal static partial Regex Conviction();

    [GeneratedRegex("(?<!無罪)定讞(?!前)")]
    internal static partial Regex Final();

    // After 判決 / 改判 / 宣判 / 獲判 anything short may stand before 無罪; after a bare 判 only a name. 堅稱無罪 is a claim.
    [GeneratedRegex("(?:" + StageGlossary.AcquittalRulingVerbs + ")[^，,、]{0,10}?無罪(?!" + StageGlossary.NotAcquittalAfter + @")|(?<!(?<![一二三更初原])審|[裁談批評誤研預應])判(?![斷決])\p{IsCJKUnifiedIdeographs}{0,4}?無罪(?!" + StageGlossary.NotAcquittalAfter + ")|(?:[一二三]審|更[一二三]?審|逆轉)[^，,、判]{0,6}?無罪(?!" + StageGlossary.NotAcquittalAfter + ")|無罪(?:" + StageGlossary.Settled + ")")]
    internal static partial Regex Acquittal();

    [GeneratedRegex("[的之](?:[妻夫女父母兄弟姊姐妹哥岳媳婿姪甥胞兒孫叔伯舅姑嬸]|子(?!公司)|" + StageGlossary.RelationWords + ")")]
    internal static partial Regex Relation();

    // Every reader of these patterns reads the reading fold of its text: a digit is ASCII.
    [GeneratedRegex("(?<![平同相對])等共?[0-9一二兩三四五六七八九十百餘多數]*(?:" + StageGlossary.GroupCounters + ")")]
    internal static partial Regex Group();

    [GeneratedRegex(StageGlossary.SuspicionWords)]
    internal static partial Regex Suspicion();

    // 主文 alone on its line, or a release's heading for it (壹、判決主文：); 判決結論 / 判決結果 only with its item number,
    // as a news report may set 判決結果 on a line too.
    [GeneratedRegex("^(?:(?:[壹貳參一二三]、)?(?:本院)?(?:判決)?主文|[壹貳參一二三]、判決結[論果])(?:" + StageGlossary.OrderHeadingQualifiers + ")?(?:說明)?(?:[（(][^（）()]*[）)])?[:：]?(?:[（(][^（）()]*[）)])?$")]
    internal static partial Regex OrderHeading();

    // The court speaking of itself (本院) with its case number: a news report may cite a case number but never says 本院.
    [GeneratedRegex(@"本院(?:審理)?[0-9]{2,3}年度?[^，,。]{1,12}字第[0-9]+號.{0,160}(?:" + StageGlossary.ReleaseRuledWords + ")|^(?:" + StageGlossary.CourtRegions + @")[\p{IsCJKUnifiedIdeographs}]{2,12}法院[0-9]{2,3}年度[^，,。]{1,12}字第[0-9]+號[^。]{0,160}宣判")]
    internal static partial Regex CourtRelease();

    [GeneratedRegex("^(?:[一二三四五壹貳參]、)?(?:犯罪)?(?:" + StageGlossary.OrderEndHeadings + ").{0,12}$")]
    internal static partial Regex OrderEnd();

    [GeneratedRegex(@"^(?:[壹貳參叁肆伍陸柒捌玖拾一二三四五六七八九十]+、|[（(][一二三四五六七八九十]+[）)])[^，,。；]{1,24}$")]
    internal static partial Regex ReleaseHeading();

    // Not before a line that opens a new item (一、張文華無罪 / 二、… stay two), nor after a bracketed note after a full stop.
    [GeneratedRegex(@"(?<![。；：:;！？\n]|。[（(][^（）()\n]{0,40}[）)])\n(?!\s*(?:[一二三四五六七八九十]+、|[㈠-㈩]|[（(][一二三四五六七八九十]+[）)]|[0-9]{1,2}[.．、]))")]
    internal static partial Regex WrappedLine();

    [GeneratedRegex(@"^[\p{IsCJKUnifiedIdeographs}" + TextCharacters.StageNameMasks + "A-Za-z0-9]{1,6}$")]
    internal static partial Regex TableCell();

    // Non-backtracking: 上訴人即 is also 上訴人 + 即, so a long run of it before no 被告 was tried in every split (2^n).
    [GeneratedRegex("^(?:" + StageGlossary.DefendantLinePrefixes + ")*被告", RegexOptions.NonBacktracking)]
    internal static partial Regex DefendantLine();

    [GeneratedRegex("^(?:(?:" + StageGlossary.CounselKinds + ")?辯護人|" + StageGlossary.OtherPartyHeads + "|(?:" + StageGlossary.AgentKinds + ")?代理人|" + StageGlossary.OtherPartyRoles + ")")]
    internal static partial Regex OtherPartyLine();

    [GeneratedRegex("處(?:" + StageGlossary.Penalties + "|如?(?:本院)?附[表件]|如[^，,。\n]{0,20}所示之刑)|應執行(?:" + StageGlossary.CombinedPenalties + ")|免刑")]
    internal static partial Regex OrderSentence();

    [GeneratedRegex("無罪部分(?=[^。]{0,40}撤銷)")]
    internal static partial Regex RevokedAcquittal();

    // What may stand before the person's name as the clause's subject: an item number, a ruling verb, 被告, other names.
    // Non-backtracking: 及 and 與 are ideographs, so a name run split every way (2^n); that engine takes no lookaround, so an item number 1 takes its space itself.
    [GeneratedRegex(@"^\s*[另及]?(?:[一二三四五六七八九十]+、|[㈠-㈩]、?|[①-⑳]|[（(][一二三四五六七八九十0-9]+[）)]|[0-9]{1,2}(?:[.．、]|\s))?\s*(?:(?:於[^，,。]{0,14}日)?經?(?:" + StageGlossary.CourtBenches + ")?(?:(?:" + StageGlossary.OrderRulingVerbs + @")(?:主文)?[:：]?[「『]?[①-⑳]?|認))?與?(?:(?:上訴人即)?被告)?(?:(?:[\p{IsCJKUnifiedIdeographs}" + TextCharacters.StageNameMasks + @"A-Za-z0-9]{2,4}|[A-Za-z][A-Za-z .\-]{1,40})[、及與]\s*)*$", RegexOptions.NonBacktracking)]
    internal static partial Regex OrderSubject();

    [GeneratedRegex(StageGlossary.NotTheirProceedsWords)]
    internal static partial Regex NotTheirProceeds();

    [GeneratedRegex(StageGlossary.NotThisOrderWords)]
    internal static partial Regex NotThisOrder();

    [GeneratedRegex(@"\G[（(][^（）()]{0,16}(?:" + StageGlossary.TriedElsewhereNotes + "|另行審[理結])[^（）()]{0,8}[）)]")]
    internal static partial Regex TriedElsewhere();

    // （編號1）, （編號2至3）: the row numbers a sentence of the order covers.
    [GeneratedRegex("[（(]編號([0-9]{1,3})(?:至([0-9]{1,3}))?[）)]")]
    internal static partial Regex NumberedRows();

    [GeneratedRegex(@"\G[（(]編號([0-9]{1,3})[）)]")]
    internal static partial Regex RowNumber();
}
