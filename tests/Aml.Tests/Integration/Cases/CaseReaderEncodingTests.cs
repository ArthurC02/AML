using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;
using static Aml.Tests.EditedCase;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(TxtCaseReader))]
public class CaseReaderEncodingTests
{
    static CaseReaderEncodingTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    internal static Encoding Big5 => Encoding.GetEncoding(950, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    private static CaseInput CustomerAs(Func<string, byte[]> bytes)
    {
        var edited = new EditedCase("GC-11");
        return edited.With(Customer, bytes(edited.Text(Customer))).Read();
    }

    private static bool FellBack(CaseInput input) => input.Subject.Findings.Written().Any(f => f.StartsWith("ENCODING_FALLBACK", StringComparison.Ordinal));

    [Fact]
    public void Big5_file_is_read_with_an_encoding_fallback_finding()
    {
        var input = CustomerAs(Big5.GetBytes);
        Assert.Contains("鐘仁聲", input.Subject.Names);
        Assert.Contains("ENCODING_FALLBACK:客戶-背景資料.txt", input.Subject.Findings.Written());
    }

    [Fact]
    public void A_byte_order_mark_is_dropped_and_names_the_encoding()
    {
        var files = new EditedCase("GC-11").Files.ToDictionary(f => f.Key, f => (byte[])[.. Encoding.UTF8.Preamble, .. f.Value]);
        var utf8 = TxtCaseReader.ReadFiles(files);
        Assert.Equal(("DJ:90000011", 2), (utf8.Profiles[new("90000011")].ProfileKey.ToString(), utf8.Rows.Count));
        CaseInput[] marked = [utf8, .. new[] { Encoding.Unicode, Encoding.BigEndianUnicode }.Select(e => CustomerAs(text => [.. e.Preamble, .. e.GetBytes(text)]))];
        Assert.All(marked, input => Assert.False(FellBack(input)));
        Assert.All(marked, input => Assert.Equal(["鐘仁聲", "JONG JENN SHENG"], input.Subject.Names));
        Assert.Equal(("基本資料\n", false), (TextFiles.Decode([.. Encoding.UTF8.Preamble, .. "基本資料\n"u8], out var fallback), fallback));
    }

    [Fact]
    public void Source_hashes_are_taken_on_the_uploaded_bytes()
    {
        var lf = new EditedCase("GC-11").Files;
        var hashes = TxtCaseReader.ReadFiles(lf).SourceHashes!;
        Assert.All(lf, f => Assert.Equal(Convert.ToHexString(SHA256.HashData(f.Value)), hashes[f.Key]));
        var crlf = lf.ToDictionary(f => f.Key, f => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(f.Value).ReplaceLineEndings("\r\n")));
        Assert.NotEqual(hashes[Table], TxtCaseReader.ReadFiles(crlf).SourceHashes![Table]);
    }

    private static (string File, string Problem) Refused(EditedCase edited) => Assert.Throws<CaseInputException>(edited.Read) is var e ? (e.File!, e.Problem) : default;

    [Fact]
    public void Two_files_of_one_name_or_of_one_export_file_are_refused()
    {
        Assert.Equal(("名單資料_90000011.txt", CaseInputException.Duplicate),
            Refused(new EditedCase("GC-11").With("名單資料_90000011.html", "<table><tr><th>Profile_ID</th><td>90000011</td></tr></table>")));
        Assert.Equal(CaseInputException.Duplicate, Refused(new EditedCase("GC-11").With("note.pdf", "1").With("NOTE.PDF", "2")).Problem);
        Assert.Equal(CaseInputException.Duplicate, Refused(new EditedCase("GC-11").With("note.pdf", "1").With("other/note.pdf", "2")).Problem);
    }

    [Fact]
    public void A_file_the_reader_cannot_parse_is_malformed_against_that_file_with_a_fixed_message()
    {
        var e = Assert.Throws<CaseInputException>(new EditedCase("GC-11").With(Contact, "戶籍(國家)\n地址\n通訊(國家)\n").Read);
        Assert.Equal((Contact, CaseInputException.Malformed, "客戶-聯絡資料.txt is not in the export layout."), (e.File, e.Problem, e.Message));
        Assert.NotNull(e.InnerException);
    }

    [Fact]
    public void AUG_11_09_unread_attachments_are_disclosed()
    {
        var findings = new EditedCase("GC-11").With("截圖.png", "not really an image").With("附件.txt", "<html><body>page source</body></html>").Read().Subject.Findings.Written();
        Assert.Contains("UNSUPPORTED_ATTACHMENT:截圖.png", findings);
        Assert.Contains("UNSUPPORTED_ATTACHMENT:附件.txt", findings);
    }

    [Fact]
    public void An_uploaded_expected_yaml_is_an_unread_attachment_like_any_other() =>
        Assert.Contains("UNSUPPORTED_ATTACHMENT:expected.yaml", new EditedCase("GC-11").With("expected.yaml", "case: GC-11").Read().Subject.Findings.Written());

    [Fact]
    public void A_case_table_naming_a_file_outside_the_export_layout_still_reads_it()
    {
        var edited = new EditedCase("GC-11");
        var profile = Regex.Replace(edited.Text(Profile("90000011")), @"(Profile_ID:\s*)", "${1}A");
        var table = edited.Text(Table).Replace("\t90000011", "\tA90000011", StringComparison.Ordinal);

        var input = edited.Without(Profile("90000011")).With(Profile("A90000011"), profile).With(Table, table).Read();

        Assert.Contains(new ProfileId("A90000011"), input.Profiles.Keys);
        Assert.Contains($"{CaseExport.UnsupportedAttachment}:名單資料_A90000011.txt", input.Subject.Findings.Written());
    }
}
