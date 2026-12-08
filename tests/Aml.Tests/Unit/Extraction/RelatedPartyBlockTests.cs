using Aml.Core.Cases;
using Aml.Core.Identity;
using Aml.Core.Retrieval;
using Aml.Infra.Txt;

namespace Aml.Tests.Unit.Extraction;

/// <summary>
/// The related-party file can hold several parties, each a block opened by its 參考號碼: only the block whose 參考號碼 is the
/// case table's 關聯方參考號碼 is the subject's, and no value of another party is ever read as the subject's
/// (extraction-and-normalization.md#file-layouts). A Profile file is likewise one record. Invented parties only.
/// </summary>
public class RelatedPartyBlockTests
{
    private const string RefA = "R0000001";
    private const string RefB = "R0000002";
    private const string PersonPid = "79000101";
    private const string FirmPid = "79000102";

    // Party A: the listed person (張文華) or firm (鼎盛資產管理股份有限公司); party B: someone else.
    private static string PersonA(string reference = RefA) => Block(reference, "張文華", "男", "1970/3/5", "Taiwan", "身分證統一編號", "F131104093", "個人", "台北市中正區重慶南路一段100號");
    private static string PersonB(string reference = RefB, string name = "林美玲") => Block(reference, name, "女", "1982/11/20", "Japan", "身分證統一編號", "A223456781", "個人", "高雄市苓雅區四維三路2號");
    private static string FirmA(string reference = RefA, string docType = "統一編號", string doc = "53917462", string issuing = "[TW] Taiwan", string type = "法人") =>
        Block(reference, "鼎盛資產管理股份有限公司", "-", "1998/4/1", "Taiwan", docType, doc, type, "台北市信義區松仁路1號", issuing);
    private static string FirmB(string reference = RefB) => Block(reference, "宏遠投資股份有限公司", "-", "2005/6/7", "Taiwan", "統一編號", "24536817", "法人", "台中市西屯區台灣大道三段99號");

    private static string Block(string reference, string name, string gender, string dob, string nationality, string docType, string doc, string type, string address, string issuing = "[TW] Taiwan") =>
        $"參考號碼 ：\n{reference}\n姓名/名稱 ：\n{name}\n性別 ：\n{gender}\n出生日期 ：\n{dob}\n國籍 ：\n{nationality}\n"
        + $"證件種類 ：\n{docType}\n證件號碼 ：\n{doc}\n發照地 ：\n{issuing}\n類型 ：\n{type}\n永久地址 1 ：\n{address}\n";

    private static string CaseTable(string subjectName, string? reference, string pid) =>
        "編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n"
        + $"1\t{subjectName}\t配偶\t{reference ?? "-"}\t姓名/名稱\t-\n\n疑似符合的名單資料\n"
        + "編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n"
        + "全不符合\t全符合\tPEP\t黑名單\t負面新聞\n"
        + $"1\t{subjectName}\t100\tDJ PRIMARY\t{pid}\t-\t-\t-\t是\t\t\t\n";

    // Party A's Profile: the same national ID, name and birth date as A's block.
    private const string PersonProfileA =
        "Profile_ID:\t" + PersonPid + "\n記錄類型:\tPerson\n性別:\tMale\n已故?:\tFalse\n狀態:\tActive\n"
        + "主要名稱:\n編號\t名字\t姓\n1\tWen-hua\tChang\nOSN\t張文華\n"
        + "日期:\n編號\t類型\t日期\n1\tDate of Birth\t05-Mar-1970\n"
        + "國家資料:\n編號\t類型\t國家\n1\tCitizenship\tTaiwan\n"
        + "身分證明:\n編號\t類型\t號碼\t國家\n1\tNational ID\tF131104093\tTaiwan\n"
        + "類別:\n編號\t描述1\t描述2\n1\tRelative or Close Associate (RCA)\t-\n";

    private static CaseInput Read(string relatedFile, string? reference = RefB, string subjectName = "林美玲", string pid = PersonPid, string? profile = null) =>
        TxtCaseReader.ReadFiles(new Dictionary<string, string>
        {
            ["案件資訊.txt"] = CaseTable(subjectName, reference, pid),
            ["客戶-關聯人背景資料.txt"] = relatedFile,
            [$"名單資料_{pid}.txt"] = profile ?? (pid == PersonPid ? PersonProfileA : ListSearchFiles.EntityProfile(FirmPid, "鼎盛資產管理股份有限公司", "53917462")),
        });

    private static string Fields(CaseInput input)
    {
        var s = input.Subject;
        return string.Join(" | ", string.Join(",", s.Names), s.Gender, s.DateOfBirth, string.Join(",", s.Nationalities),
            $"{s.Document?.Type} {s.Document?.Number}", s.ReferenceNumber, s.PartyType, string.Join(",", s.Addresses.Select(a => a.Raw)));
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
        // Each "key ：\nvalue\n" pair as one table row of the page.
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

        // The case table's reference is kept as written (export fields are stored as written).
        Assert.Equal(FieldsB.Replace(RefB, written, StringComparison.Ordinal), Fields(input));
    }

    // The binding key is required: a subject that cannot be bound to exactly one block gets no field of the file; only the case
    // table's own reference of the subject is kept.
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
        var noBirthDate = PersonB().Replace("出生日期 ：\n1982/11/20\n", "", StringComparison.Ordinal);
        var namelessA = PersonA()[PersonA().IndexOf("性別", StringComparison.Ordinal)..];
        var beforeType = PersonB().IndexOf("類型", StringComparison.Ordinal);
        var (file, reference) = layout switch
        {
            "no birth date, then another party's lines without name or reference" => (noBirthDate + namelessA, RefB),
            "no birth date, then another party's lines under a misspelled reference key" => (noBirthDate + "參考號碼2 ：\nR0000001\n" + namelessA, RefB),
            "a reference and its value on one line inside the block" => (PersonB().Insert(beforeType, "參考號碼：R0000001\n"), RefB),
            "a reference with a half-width colon and its value on one line inside the block" => (PersonB().Insert(beforeType, "參考號碼:R0000001\n"), RefB),
            "only another party" => (PersonA(), RefB),
            "one party, no reference in the file" => (Unreferenced(PersonB()), RefB),
            "one party, no reference in the table" => (PersonB(), (string?)null),
            "no reference in the table, two parties" => (PersonA() + PersonB(), null),
            "no reference in the file, two parties" => (Unreferenced(PersonA()) + Unreferenced(PersonB()), RefB),
            "twice, different values" => (PersonB() + PersonA() + PersonB(name: "林美鈴"), RefB),
            _ => (PersonB() + Unreferenced(PersonA()), RefB),
        };

        var input = Read(file, reference);

        Assert.Equal($" |  |  |  |   | {reference} |  | ", Fields(input));
        Assert.Equal([finding, "FIELD_ABSENT:姓名/名稱", "FIELD_ABSENT:性別", "FIELD_ABSENT:出生日期", "FIELD_ABSENT:國籍", "FIELD_ABSENT:證件號碼"],
            input.Subject.Findings);
    }

    private static string Unreferenced(string block) => block[(block.IndexOf("姓名/名稱", StringComparison.Ordinal))..];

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

        var hit = Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Hits);

        Assert.NotEqual(IdentityDecision.Match, hit.Identity.Decision);
        Assert.DoesNotContain("DIRECT_DOCUMENT_MATCH", hit.Identity.ReasonCodes);
        Assert.DoesNotContain("DIRECT_ENTITY_IDENTIFIER_MATCH", hit.Identity.ReasonCodes);
    }

    [Theory]
    [InlineData("79000999", PersonPid, true)]  // another Profile's record first: its document table would be read as this Profile's
    [InlineData(PersonPid, "", true)]          // a second record with an empty Profile_ID: its tables would be read as this Profile's
    [InlineData(PersonPid, PersonPid, false)]  // the same Profile_ID written twice is one record
    public void A_profile_file_declaring_two_profile_ids_is_unreadable(string firstId, string secondId, bool unreadable)
    {
        var file = PersonProfileA.Replace(PersonPid, firstId, StringComparison.Ordinal)
            + $"Profile_ID:{(secondId.Length > 0 ? "\t" + secondId : "")}\n記錄類型:\tPerson\n主要名稱:\n編號\t名字\t姓\nOSN\t林美玲\n";

        var read = () => Read(PersonB(), profile: file);

        if (!unreadable)
        {
            Assert.Contains("林美玲", read().Profiles[PersonPid].Names);
            return;
        }
        var e = Assert.Throws<CaseInputException>(read);
        Assert.Equal((CaseInputException.Malformed, $"名單資料_{PersonPid}.txt"), (e.Problem, e.File));
    }

    // The binding: the listed party's block is found behind another party's, so its own document (A's, not B's) is read and
    // decides. What each direct rule concludes on is the business of the decision theories, not this one.
    [Theory]
    [InlineData("person", "F131104093")]
    [InlineData("firm", "53917462")]
    public void The_listed_partys_own_case_still_matches_from_a_file_listing_both(string kind, string ownDocument)
    {
        var input = kind == "person"
            ? Read(PersonB() + PersonA(), RefA, "張文華")
            : Read(FirmB() + FirmA(), RefA, "鼎盛資產管理股份有限公司", FirmPid);

        var hit = Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Hits);

        Assert.Equal((ownDocument, IdentityDecision.Match), (input.Subject.Document!.Number, hit.Identity.Decision));
    }

    // A legal person's registration label (extraction-and-normalization.md#documents), folded for width, case and spaces, is a
    // REGISTRATION_NUMBER of the country 發照地 names (read strictly), else of none, keeping the label as written; any other
    // wording, and any wording for a party not affirmatively a legal person, stays the type as written.
    [Theory]
    [InlineData("統一編號", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 統一編號")]
    [InlineData("營利事業統一編號", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 營利事業統一編號")]
    [InlineData("公司統一編號", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 公司統一編號")]
    [InlineData("公司登記", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 公司登記")]
    [InlineData("商業登記", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW 商業登記")]
    [InlineData("Registration Number", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW Registration Number")]
    [InlineData("Company Registration", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW Company Registration")]
    [InlineData("Company Registration Number", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW Company Registration Number")]
    [InlineData("Company Identification Number", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW Company Identification Number")]
    [InlineData("ｒｅｇｉｓｔｒａｔｉｏｎ　ｎｕｍｂｅｒ", "法人", "[TW] Taiwan", "REGISTRATION_NUMBER TW ｒｅｇｉｓｔｒａｔｉｏｎ　ｎｕｍｂｅｒ")]
    [InlineData("統一 編號", "Company", "[TW] Taiwan", "REGISTRATION_NUMBER TW 統一 編號")]
    [InlineData("統一編號", "法人", "-", "REGISTRATION_NUMBER  統一編號")]
    [InlineData("統一編號", "法人", "Atlantis", "REGISTRATION_NUMBER  統一編號")]
    [InlineData("統一編號", "法人", "[TW] Japanese registry", "REGISTRATION_NUMBER  統一編號")]
    [InlineData("營業登記證", "法人", "[TW] Taiwan", "營業登記證 TW ")]
    [InlineData("Tax ID", "法人", "[TW] Taiwan", "Tax ID TW ")]
    [InlineData("統一編號", "個人", "[TW] Taiwan", "統一編號 TW ")]
    [InlineData("統一編號", "-", "[TW] Taiwan", "統一編號 TW ")]
    [InlineData("統一編號", "Natural Person (sole proprietor)", "[TW] Taiwan", "統一編號 TW ")]
    [InlineData("統一編號", "工作室", "[TW] Taiwan", "統一編號 TW ")]
    public void A_legal_persons_registration_wording_is_a_registration_number_of_the_stated_country(string docType, string type, string issuing, string expected)
    {
        var input = Read(FirmA(docType: docType, issuing: issuing, type: type), RefA, "鼎盛資產管理股份有限公司", FirmPid);

        var d = input.Subject.Document!;
        Assert.Equal(expected, $"{d.Type} {d.IssuingCountry} {d.TypeAsWritten}");
    }

    // Through the analyzer against the organisation Profile holding 53917462 labelled 統一編號 (TW,
    // identity-adjudication.md#direct-entity-identifier-match): an equal valid uniform number concludes, with exactly its two
    // codes; an equal invalid one, or one under a generic label, is UNIQUE support only; another number is a conflict; a
    // number without a country read from 發照地 compares with nothing; a party typed neither person nor legal person gives no
    // registration number at all.
    [Theory]
    [InlineData("53917462", "53917462", "[TW] Taiwan", IdentityDecision.Match, "DIRECT_ENTITY_IDENTIFIER_MATCH,ENTITY_IDENTIFIER_AGREEMENT")]
    [InlineData("53917463", "53917463", "[TW] Taiwan", IdentityDecision.ProbableMatch, "ENTITY_IDENTIFIER_AGREEMENT")]
    [InlineData("24536817", "53917462", "[TW] Taiwan", IdentityDecision.Review, "ENTITY_IDENTIFIER_CONFLICT")]
    [InlineData("53917462", "53917462", "-", IdentityDecision.Review, "NON_PERSON_SUBJECT_REVIEW")]
    [InlineData("53917462", "53917462", "[TW] Japanese registry", IdentityDecision.Review, "NON_PERSON_SUBJECT_REVIEW")]
    [InlineData("53917462", "53917462", "[TW] Taiwan", IdentityDecision.ProbableMatch, "ENTITY_IDENTIFIER_AGREEMENT", "公司登記")]
    [InlineData("53917462", "53917462", "[TW] Taiwan", IdentityDecision.ProbableMatch, "ENTITY_IDENTIFIER_AGREEMENT", "商業登記")]
    [InlineData("53917462", "53917462", "[TW] Taiwan", IdentityDecision.ProbableMatch, "ENTITY_IDENTIFIER_AGREEMENT", "Registration Number")]
    [InlineData("53917462", "53917462", "[TW] Taiwan", IdentityDecision.ProbableMatch, "ENTITY_IDENTIFIER_AGREEMENT", "Company Registration")]
    [InlineData("53917462", "53917462", "[TW] Taiwan", IdentityDecision.ProbableMatch, "ENTITY_IDENTIFIER_AGREEMENT", "Company Registration Number")]
    [InlineData("53917462", "53917462", "[TW] Taiwan", IdentityDecision.ProbableMatch, "ENTITY_IDENTIFIER_AGREEMENT", "Company Identification Number")]
    [InlineData("53917462", "53917462", "[TW] Taiwan", IdentityDecision.Review, "NON_PERSON_SUBJECT_REVIEW", "統一編號", "Natural Person (sole proprietor)")]
    public void A_legal_person_related_partys_registration_number_takes_the_entity_decision(string doc, string listed, string issuing, IdentityDecision decision, string codes,
        string docType = "統一編號", string type = "法人")
    {
        var input = Read(FirmA(doc: doc, issuing: issuing, docType: docType, type: type), RefA, "鼎盛資產管理股份有限公司", FirmPid,
            ListSearchFiles.EntityProfile(FirmPid, "鼎盛資產管理股份有限公司", listed));

        var hit = Assert.Single(CaseAnalyzer.Analyze(input, TestDates.AsOf).Hits);

        Assert.Equal((decision, codes), (hit.Identity.Decision, string.Join(",", hit.Identity.ReasonCodes)));
    }

    // The Profile's 身分證明 table reads the same labels, whatever the record type, keeps the label as written and reads the
    // issuing country strictly.
    [Theory]
    [InlineData("Registration Number", "Taiwan", "REGISTRATION_NUMBER TW Registration Number")]
    [InlineData("營利事業統一編號", "Taiwan", "REGISTRATION_NUMBER TW 營利事業統一編號")]
    [InlineData("ＣＯＭＰＡＮＹ　ＲＥＧＩＳＴＲＡＴＩＯＮ", "Taiwan", "REGISTRATION_NUMBER TW ＣＯＭＰＡＮＹ　ＲＥＧＩＳＴＲＡＴＩＯＮ")]
    [InlineData("統一編號", "[TW] Taiwan", "REGISTRATION_NUMBER TW 統一編號")]
    [InlineData("統一編號", "[TW] Japanese registry", "REGISTRATION_NUMBER  統一編號")]
    [InlineData("Tax ID", "Taiwan", "TAX ID TW ")]
    public void A_profiles_registration_wording_is_a_registration_number(string listedType, string country, string expected)
    {
        var profile = ListSearchFiles.EntityProfile(FirmPid, "鼎盛資產管理股份有限公司", "53917462", listedType, country);

        var d = Assert.Single(Read(FirmA(), RefA, "鼎盛資產管理股份有限公司", FirmPid, profile).Profiles[FirmPid].Documents!);

        Assert.Equal(expected, $"{d.Type} {d.IssuingCountry} {d.TypeAsWritten}");
    }

    [Fact]
    public void A_legal_person_related_party_is_searched_by_its_registration_number()
    {
        var input = Read(FirmA(), RefA, "鼎盛資產管理股份有限公司", FirmPid);

        var found = Assert.Single(new ProfileIndex(input.Profiles.Values).Candidates([], IdentityDecisionPolicy.SearchDocuments(input.Subject)));
        Assert.Equal(($"DJ:{FirmPid}", ProfileIndex.Document), (found.ProfileKey, found.Route));
    }
}
