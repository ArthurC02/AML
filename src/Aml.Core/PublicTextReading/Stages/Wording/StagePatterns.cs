using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Stages.Wording;

internal static partial class StagePatterns
{
    [GeneratedRegex(StageGlossary.DismissalWords)]
    internal static partial Regex Dismissal();

    [GeneratedRegex("(?<!" + StageGlossary.NotProsecutedBefore + ")提起公訴")]
    internal static partial Regex PublicProsecution();

    [GeneratedRegex("(?<!" + StageGlossary.NotIndictedBefore + ")起訴(?!" + StageGlossary.IndictmentNouns + ")(?<![提發引一這該]起訴(?=[訟願求]))|聲請簡易判決處刑")]
    internal static partial Regex Indictment();

    [GeneratedRegex(StageGlossary.ConvictionWords + @"|獲刑(?!事(?![隔後實]))|(?<!(?<![一二三更初原])審|[裁談批評誤研預])判(?>[決處]?)(?![前後時斷期])(?:[他她]|\p{IsCJKUnifiedIdeographs}{2,4}?)??(?:" + StageGlossary.Penalties + "|[0-9一二三四五六七八九十兩]+(?:" + StageGlossary.TermUnits + "))")]
    internal static partial Regex Conviction();

    [GeneratedRegex("(?<!無罪)定讞(?!前)")]
    internal static partial Regex Final();

    [GeneratedRegex("(?:" + StageGlossary.AcquittalRulingVerbs + ")[^，,、]{0,10}?無罪(?!" + StageGlossary.NotAcquittalAfter + @")|(?<!(?<![一二三更初原])審|[裁談批評誤研預應])判(?![斷決])\p{IsCJKUnifiedIdeographs}{0,4}?無罪(?!" + StageGlossary.NotAcquittalAfter + ")|(?:[一二三]審|更[一二三]?審|逆轉)[^，,、判]{0,6}?無罪(?!" + StageGlossary.NotAcquittalAfter + ")|無罪(?:" + StageGlossary.Settled + ")")]
    internal static partial Regex Acquittal();

    [GeneratedRegex("(?<![平同相對])等共?[0-9一二兩三四五六七八九十百餘多數]*(?:" + StageGlossary.GroupCounters + ")(?<!位(?=[於置]))")]
    internal static partial Regex Group();

    [GeneratedRegex(StageGlossary.SuspicionWords)]
    internal static partial Regex Suspicion();

    [GeneratedRegex("^(?:(?:[壹貳參一二三]、)?(?:本院)?(?:判決)?主文|[壹貳參一二三]、判決結[論果])(?:" + StageGlossary.OrderHeadingQualifiers + ")?(?:說明)?(?:[（(][^（）()]*[）)])?[:：]?(?:[（(][^（）()]*[）)])?$")]
    internal static partial Regex OrderHeading();

    [GeneratedRegex(@"本院(?:審理)?[0-9]{2,3}年度?[^，,。]{1,12}字第[0-9]+號.{0,160}(?:" + StageGlossary.ReleaseRuledWords + ")|^(?:" + StageGlossary.CourtRegions + @")[\p{IsCJKUnifiedIdeographs}]{2,12}法院[0-9]{2,3}年度[^，,。]{1,12}字第[0-9]+號[^。]{0,160}宣判")]
    internal static partial Regex CourtRelease();

    [GeneratedRegex("^(?:[一二三四五壹貳參]、)?(?:犯罪)?(?:" + StageGlossary.OrderEndHeadings + ").{0,12}$")]
    internal static partial Regex OrderEnd();

    [GeneratedRegex(@"^(?:[壹貳參叁肆伍陸柒捌玖拾一二三四五六七八九十]+、|[（(][一二三四五六七八九十]+[）)])[^，,。；]{1,24}$")]
    internal static partial Regex ReleaseHeading();

    [GeneratedRegex(@"(?<![。；：:;！？\n]|。[（(][^（）()\n]{0,40}[）)])\n(?!\s*(?:[一二三四五六七八九十]+、|[㈠-㈩]|[（(][一二三四五六七八九十]+[）)]|[0-9]{1,2}[.．、]))")]
    internal static partial Regex WrappedLine();

    [GeneratedRegex(@"^[\p{IsCJKUnifiedIdeographs}" + TextCharacters.StageNameMasks + "A-Za-z0-9]{1,6}$")]
    internal static partial Regex TableCell();

    [GeneratedRegex("^(?:" + StageGlossary.DefendantLinePrefixes + ")*被告", RegexOptions.NonBacktracking)]
    internal static partial Regex DefendantLine();

    [GeneratedRegex("^(?:(?:" + StageGlossary.CounselKinds + ")?辯護人|" + StageGlossary.OtherPartyHeads + "|(?:" + StageGlossary.AgentKinds + ")?代理人|" + StageGlossary.OtherPartyRoles + ")")]
    internal static partial Regex OtherPartyLine();

    [GeneratedRegex("處(?:" + StageGlossary.Penalties + "|如?(?:本院)?附[表件]|如[^，,。\n]{0,20}所示之刑)|應執行(?:" + StageGlossary.CombinedPenalties + ")|免刑")]
    internal static partial Regex OrderSentence();

    [GeneratedRegex("無罪部分(?=[^。]{0,40}撤銷)")]
    internal static partial Regex RevokedAcquittal();

    [GeneratedRegex(@"^\s*[另及]?(?:[一二三四五六七八九十]+、|[㈠-㈩]、?|[①-⑳]|[（(][一二三四五六七八九十0-9]+[）)]|[0-9]{1,2}(?:[.．、]|\s))?\s*(?:(?:於[^，,。]{0,14}日)?經?(?:" + StageGlossary.CourtBenches + ")?(?:(?:" + StageGlossary.OrderRulingVerbs + @")(?:主文)?[:：]?[「『]?[①-⑳]?|認))?與?(?:(?:上訴人即)?被告)?(?:(?:[\p{IsCJKUnifiedIdeographs}" + TextCharacters.StageNameMasks + @"A-Za-z0-9]{2,4}|[A-Za-z][A-Za-z .\-]{1,40})[、及與]\s*)*$", RegexOptions.NonBacktracking)]
    internal static partial Regex OrderSubject();

    [GeneratedRegex(StageGlossary.NotTheirProceedsWords)]
    internal static partial Regex NotTheirProceeds();

    [GeneratedRegex(StageGlossary.NotThisOrderWords)]
    internal static partial Regex NotThisOrder();

    [GeneratedRegex(@"\G[（(][^（）()]{0,16}(?:" + StageGlossary.TriedElsewhereNotes + "|另行審[理結])[^（）()]{0,8}[）)]")]
    internal static partial Regex TriedElsewhere();

    [GeneratedRegex("[（(]編號([0-9]{1,3})(?:至([0-9]{1,3}))?[）)]")]
    internal static partial Regex NumberedRows();

    [GeneratedRegex(@"\G[（(]編號([0-9]{1,3})[）)]")]
    internal static partial Regex RowNumber();
}
