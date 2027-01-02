using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Digest.Statements;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(RefusalToCheck))]
public sealed class RefusalToCheckTests
{
    private const string Heading = "請優先核對原文（同一程序另載駁回或不准，是否已執行未載明）：";
    private const string Alleged = "逮捕或拘提（是否已執行，請核對原文）", Refused = "未逮捕或拘提（報導載明駁回或不准）", NotApproved = "檢察院不批准逮捕王大明。";

    private static string Gist(NewsDigest digest) => new ArticleStatement(digest).Gist("", "[S2]");

    private static string[] ToCheck(string text) => [.. Digest(text).Summary.Where(line => line.StartsWith(Heading, StringComparison.Ordinal))];

    [Theory]
    [InlineData("王大明遭逮捕。", NotApproved)]
    [InlineData(NotApproved, "王大明遭逮捕。")]
    public void An_arrest_told_without_its_execution_stands_with_its_refusal_to_be_checked_first(string first, string second)
    {
        var digest = Digest(first + second);
        const string line = $"{Alleged}「王大明遭逮捕」；{Refused}「檢察院不批准逮捕王大明」[S2]。";

        Assert.Equal([$"{Heading}王大明：{line}"], ToCheck(first + second));
        Assert.Contains($"\n{Heading}名單人物王大明：{line}\n", Gist(digest), StringComparison.Ordinal);
        Assert.Contains(Alleged, Gist(digest).Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains(Refused, Gist(digest).Split('\n')[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("法院駁回羈押王大明的聲請。王大明遭羈押。", 1)]
    [InlineData("警方逮捕王大明，檢察院不批准逮捕王大明。", 1)]
    [InlineData("王大明2026年5月遭逮捕。2026年5月" + NotApproved, 1)]
    [InlineData("王大明2019年3月遭逮捕。2026年5月" + NotApproved, 0)]
    [InlineData("王大明2019年3月遭逮捕。王大明遭逮捕。2026年5月" + NotApproved, 1)]
    [InlineData("王大明2026年5月遭逮捕。2026年5月" + NotApproved + "2023年3月警方執行逮捕王大明。", 1)]
    [InlineData("王大明2026年5月遭逮捕。2026年5月" + NotApproved + "2026年5月警方執行逮捕王大明。", 0)]
    [InlineData("王大明遭逮捕。" + NotApproved + "警方執行逮捕王大明。", 0)]
    [InlineData("王大明2026年5月遭逮捕。2026年5月" + NotApproved + "王大明2019年3月遭逮捕。2019年3月" + NotApproved, 2)]
    [InlineData("警方逮捕王大明。以下為另一起案件。" + NotApproved, 0)]
    [InlineData("警方逮捕王大明。本件是特別案件，日前案發，目前案情不明。" + NotApproved, 1)]
    [InlineData("檢察院不批准逮捕王大明。以下為他案。警方逮捕王大明。", 0)]
    [InlineData("王大明遭逮捕。另案李小文遭起訴。王大明遭逮捕。" + NotApproved, 1)]
    [InlineData("以下為另一起案件。警方逮捕王大明。" + NotApproved, 1)]
    [InlineData("李小文遭逮捕。" + NotApproved, 0)]
    [InlineData("檢察院批准逮捕李小文，不批准逮捕王大明。", 0)]
    [InlineData("王大明遭逮捕。另案" + NotApproved, 0)]
    [InlineData("王大明遭逮捕。法院駁回羈押王大明的聲請。", 0)]
    [InlineData("檢察院批准逮捕王大明。" + NotApproved, 0)]
    [InlineData("公安機關提請批准逮捕王大明。" + NotApproved, 0)]
    public void Only_the_same_step_of_the_same_person_in_the_same_case_conflicts(string text, int lines) => Assert.Equal(lines, ToCheck(text).Length);

    [Fact]
    public void A_digest_stored_without_passages_tells_the_events_of_each_sentence_together()
    {
        var stored = Digest("負責人遭逮捕，並遭移送。友人遭起訴。") with { UnresolvedPassages = null };

        Assert.Equal(["對象待核，請看原文：起訴「友人遭起訴」[S2]。", $"對象待核，請看原文：{Alleged}；移送「負責人遭逮捕，並遭移送」[S2]。"],
            Gist(stored).Split('\n').Where(line => line.StartsWith("對象待核", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("檢察院認為王大明證據不足不批准逮捕。", 1)]
    [InlineData("檢察院認為王大明證據不足，不批准逮捕李小文。", 0)]
    [InlineData("檢察院認為王大明尚不構成犯罪不批准逮捕。", 1)]
    [InlineData("檢察院認為王大明華證據不足不批准逮捕。", 0)]
    [InlineData("檢察院認為負責人證據不足不批准逮捕。", 0)]
    public void A_refusal_left_open_is_shown_beside_the_arrest_where_its_clause_names_the_person(string refusal, int lines)
    {
        var digest = Digest("王大明遭逮捕。" + refusal);

        Assert.Equal(lines == 1 ? [$"{Heading}王大明：{Alleged}「王大明遭逮捕」；{Refused}（對象待核）「{refusal.TrimEnd('。')}」[S2]。"] : [], ToCheck("王大明遭逮捕。" + refusal));
        Assert.NotEqual("王大明", digest.Events[1].Actor);
    }

    [Fact]
    public void A_later_execution_told_apart_keeps_its_own_date_and_state_beside_the_refusal()
    {
        const string text = $"{NotApproved}5月6日警方執行逮捕王大明。";

        Assert.Empty(ToCheck(text));
        Assert.StartsWith($"名單人物王大明：{Refused}；5月6日 逮捕或拘提（報導載明已執行）[S2]。\n", Gist(Digest(text)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("檢察院批准逮捕王大明。", "逮捕或拘提（報導載明准許，非執行）")]
    [InlineData("公安機關提請批准逮捕王大明。", "聲請逮捕或拘提（僅聲請，非裁定）")]
    [InlineData("另案" + NotApproved, Refused)]
    public void Another_state_never_takes_the_place_of_an_arrest_told_without_its_execution(string told, string phrase) =>
        Assert.StartsWith($"名單人物王大明：{Alleged}；{phrase}[S2]。\n", Gist(Digest("王大明遭逮捕。" + told)), StringComparison.Ordinal);

    [Theory]
    [InlineData(NotApproved, "王大明 Arrest Negated ")]
    [InlineData("檢察院批准逮捕王大明。", "王大明 Arrest Stated ")]
    public void An_approval_refused_is_a_negated_step(string text, string row) => Assert.Equal([row], Digest(text).Events.Select(Row));

    [Fact]
    public void A_denial_of_the_offence_takes_nothing_from_the_referral_after_it() =>
        Assert.StartsWith("名單人物王大明：移送；", Gist(Digest("王大明否認犯行，警方仍將王大明移送偵辦。")), StringComparison.Ordinal);
}
