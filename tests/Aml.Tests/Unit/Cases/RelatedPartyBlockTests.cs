using Aml.Core.Cases;
using Aml.Core.IdentityAdjudication;
using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;
using static Aml.Tests.Unit.Cases.RelatedPartyFiles;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(RelatedPartyReader))]
public class RelatedPartyBlockTests
{
    private static string Fields(CaseInput input)
    {
        var s = input.Subject;
        return string.Join(" | ", string.Join(",", s.Names), s.Gender, s.DateOfBirth, string.Join(",", s.Nationalities),
            $"{s.Identification?.Type} {s.Identification?.Number}", s.ReferenceNumber, s.PartyType, string.Join(",", s.Addresses.Select(a => a.Raw)));
    }

    private const string FieldsB = "林美玲 | Female | 1982-11-20 | JP | TW_NATIONAL_ID A223456781 | R0000002 | 個人 | 高雄市苓雅區四維三路2號";

    [Theory]
    [InlineData("A then B")]
    [InlineData("B then A")]
    public void Every_field_read_is_the_requested_partys_whatever_the_order(string order)
    {
        var input = Read(order == "A then B" ? PersonA() + PersonB() : PersonB() + PersonA());

        Assert.Equal(FieldsB, Fields(input));
        Assert.Empty(input.Subject.Findings);
    }

    [Fact]
    public void The_html_page_of_the_file_binds_the_same_block()
    {
        static string Html(string text) => "<table>" + string.Concat(text.TrimEnd('\n').Split('\n').Chunk(2)
            .Select(p => $"<tr><th>{p[0].TrimEnd(' ', '：')}</th><td>{p[1]}</td></tr>")) + "</table>";
        var input = TxtCaseReader.ReadFiles(new Dictionary<string, string>
        {
            ["案件資訊.txt"] = CaseTable("林美玲", RefB, PersonPid),
            ["客戶-關聯人背景資料.html"] = Html(PersonA() + PersonB()),
            [$"名單資料_{PersonPid}.txt"] = PersonProfileA,
        });

        Assert.Equal(FieldsB, Fields(input));
    }

    [Fact]
    public void A_full_width_reference_in_the_case_table_binds_the_same_block()
    {
        var written = "Ｒ" + new string('０', 6) + "２";
        var input = Read(PersonA() + PersonB(), reference: written);

        Assert.Equal(FieldsB.Replace(RefB, written, StringComparison.Ordinal), Fields(input));
    }

    [Theory]
    [InlineData("only another party", "RELATED_PARTY_NOT_FOUND")]
    [InlineData("one party, no reference in the file", "RELATED_PARTY_NOT_FOUND")]
    [InlineData("one party, no reference in the table", "RELATED_PARTY_NOT_FOUND")]
    [InlineData("no reference in the table, two parties", "RELATED_PARTY_NOT_FOUND")]
    [InlineData("no reference in the file, two parties", "RELATED_PARTY_NOT_FOUND")]
    [InlineData("twice, different values", "AMBIGUOUS:參考號碼")]
    [InlineData("one reference over two parties", "AMBIGUOUS:參考號碼")]
    [InlineData("no birth date, then another party's lines without name or reference", "AMBIGUOUS:參考號碼")]
    [InlineData("no birth date, then another party's lines under a misspelled reference key", "AMBIGUOUS:參考號碼")]
    [InlineData("a reference and its value on one line inside the block", "AMBIGUOUS:參考號碼")]
    [InlineData("a reference with a half-width colon and its value on one line inside the block", "AMBIGUOUS:參考號碼")]
    public void A_subject_not_bound_to_one_block_gives_no_field(string layout, string finding)
    {
        var (file, reference) = Unbound(layout);

        var input = Read(file, reference);

        Assert.Equal($" |  |  |  |   | {reference} |  | ", Fields(input));
        Assert.Equal([finding, "FIELD_ABSENT:姓名/名稱", "FIELD_ABSENT:性別", "FIELD_ABSENT:出生日期", "FIELD_ABSENT:國籍", "FIELD_ABSENT:證件號碼"],
            input.Subject.Findings.Written());
    }

    private static (string File, string? Reference) Unbound(string layout)
    {
        var noBirthDate = PersonB().Replace("出生日期 ：\n1982/11/20\n", "", StringComparison.Ordinal);
        var namelessA = PersonA()[PersonA().IndexOf("性別", StringComparison.Ordinal)..];
        var beforeType = PersonB().IndexOf("類型", StringComparison.Ordinal);
        return layout switch
        {
            "no birth date, then another party's lines without name or reference" => (noBirthDate + namelessA, RefB),
            "no birth date, then another party's lines under a misspelled reference key" => (noBirthDate + "參考號碼2 ：\nR0000001\n" + namelessA, RefB),
            "a reference and its value on one line inside the block" => (PersonB().Insert(beforeType, "參考號碼：R0000001\n"), RefB),
            "a reference with a half-width colon and its value on one line inside the block" => (PersonB().Insert(beforeType, "參考號碼:R0000001\n"), RefB),
            "only another party" => (PersonA(), RefB),
            "one party, no reference in the file" => (Unreferenced(PersonB()), RefB),
            "one party, no reference in the table" => (PersonB(), null),
            "no reference in the table, two parties" => (PersonA() + PersonB(), null),
            "no reference in the file, two parties" => (Unreferenced(PersonA()) + Unreferenced(PersonB()), RefB),
            "twice, different values" => (PersonB() + PersonA() + PersonB(name: "林美鈴"), RefB),
            _ => (PersonB() + Unreferenced(PersonA()), RefB),
        };
    }

    [Fact]
    public void A_block_repeated_unchanged_is_read_once()
    {
        var input = Read(PersonB() + PersonA() + PersonB());

        Assert.Equal(FieldsB, Fields(input));
        Assert.Empty(input.Subject.Findings);
    }

    [Theory]
    [InlineData("person, A then B")]
    [InlineData("person, only A")]
    [InlineData("firm, A then B")]
    [InlineData("firm, only A")]
    public void Another_partys_fields_never_make_the_subject_a_match_with_that_partys_profile(string layout)
    {
        var input = layout switch
        {
            "person, A then B" => Read(PersonA() + PersonB()),
            "person, only A" => Read(PersonA()),
            "firm, A then B" => Read(FirmA() + FirmB(), subjectName: "宏遠投資股份有限公司", pid: FirmPid),
            _ => Read(FirmA(), subjectName: "宏遠投資股份有限公司", pid: FirmPid),
        };

        var alert = Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Alerts);

        Assert.NotEqual(IdentityDecision.Match, alert.Identity.Decision);
        Assert.DoesNotContain("DIRECT_DOCUMENT_MATCH", alert.Identity.ReasonCodes);
        Assert.DoesNotContain("DIRECT_ENTITY_IDENTIFIER_MATCH", alert.Identity.ReasonCodes);
    }

    [Theory]
    [InlineData("79000999", PersonPid, true)]
    [InlineData(PersonPid, "", true)]
    [InlineData(PersonPid, PersonPid, false)]
    public void A_profile_file_declaring_two_profile_ids_is_unreadable(string firstId, string secondId, bool unreadable)
    {
        var file = PersonProfileA.Replace(PersonPid, firstId, StringComparison.Ordinal)
            + $"Profile_ID:{(secondId.Length > 0 ? "\t" + secondId : "")}\n記錄類型:\tPerson\n主要名稱:\n編號\t名字\t姓\nOSN\t林美玲\n";

        var read = () => Read(PersonB(), profile: file);

        if (!unreadable)
        {
            Assert.Contains("林美玲", read().Profiles[new(PersonPid)].Names);
            return;
        }
        var e = Assert.Throws<CaseInputException>(read);
        Assert.Equal((CaseInputException.Malformed, $"名單資料_{PersonPid}.txt"), (e.Problem, e.File));
    }

    [Theory]
    [InlineData("person", "F131104093")]
    [InlineData("firm", "53917462")]
    public void The_listed_partys_own_case_still_matches_from_a_file_listing_both(string kind, string ownIdentification)
    {
        var input = kind == "person"
            ? Read(PersonB() + PersonA(), RefA, "張文華")
            : Read(FirmB() + FirmA(), RefA, "鼎盛資產管理股份有限公司", FirmPid);

        var alert = Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Alerts);

        Assert.Equal((ownIdentification, IdentityDecision.Match), (input.Subject.Identification!.Number, alert.Identity.Decision));
    }
}
