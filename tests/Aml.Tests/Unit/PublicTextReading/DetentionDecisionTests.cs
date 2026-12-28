using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.NewsDigestInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsDigest))]
public class DetentionDecisionTests
{
    private const string Joint = "王大明、陳小華涉嫌詐欺，遭檢方聲請羈押。";
    private const string Asked = "陳小華：聲請羈押（僅聲請，非裁定）";

    [Theory]
    [InlineData(Joint, "", Asked)]
    [InlineData(Joint + "法院裁定王大明羈押禁見，陳小華不予羈押，以10萬元交保。", "王大明：羈押", Asked + "；未羈押；交保或釋放")]
    [InlineData(Joint + "法院裁定陳小華不予羈押，以10萬元交保，王大明羈押禁見。", "王大明：羈押", Asked + "；未羈押；交保或釋放")]
    [InlineData(Joint + "法院裁定王大明羈押禁見，陳小華以10萬元交保。", "王大明：羈押", Asked + "；交保或釋放")]
    [InlineData("法院裁定王大明羈押禁見。另案被告陳小華遭聲請羈押，法院駁回聲請，陳小華不予羈押。", "王大明：羈押", Asked + "；未羈押")]
    public void Each_decision_stays_with_the_person_of_its_clause(string news, string detained, string other)
    {
        var digest = Digest(news);
        Assert.Equal([detained, other], [Decisions(digest, "王大明"), Decisions(digest, "陳小華")]);
    }

    private static string Decisions(NewsDigest digest, string person)
    {
        var line = digest.Summary.SingleOrDefault(l => l.StartsWith(person + "：", StringComparison.Ordinal)) ?? "";
        Assert.Equal(line.Length > 0, digest.Events.Any(e => e.Actor == person));
        return line.Replace("[S2]。", "").Replace("（詐欺）", "").Replace("（10萬元）", "");
    }

    [Theory]
    [InlineData("王大明、陳小華遭檢方聲請羈押。", "陳小華")]
    [InlineData("檢方聲請羈押王大明、陳小華。", "王大明")]
    public void A_joint_request_is_kept_for_the_person_nearest_to_it_and_is_no_grant(string news, string person)
    {
        var request = Assert.Single(Digest(news).Events);
        Assert.Equal((NewsEventType.Detention, NewsCertainty.Requested, person), (request.Type, request.Certainty, request.Actor));
    }
}
