using Aml.Core.Cases;
using Aml.Core.Cases.Explanation;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Txt;
using static Aml.Tests.RealShapeFiles;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(TxtCaseReader))]
public class ProfileNotesReaderTests
{
    [Fact]
    public void Notes_on_one_line_are_read_whole_and_split_by_their_labels()
    {
        var p = Of(Profile());
        Assert.Equal((NotesLine["Watchlist ProfileNotes: ".Length..], $"名單資料_{Pid}.txt:18"), (p.Notes!.Raw, p.Notes.Location));
        Assert.Equal(
        [
            ("Last Reviewed Date", "14-Sep-2026"), ("Record Status", "Updated"), ("Keywords", "breach of trust, forgery"), ("People mentioned", "Wang Da-wei"),
            ("Companies mentioned", "Sample Land Co.; Sample Holdings Co."),
            ("Profile", "Chung Yu-lan was one of eight individuals charged by the Sample District Prosecutors Office on September 11, 2026."),
            ("Associated Entity Details", "Sample Land Co. (Chairman)"),
        ], p.Notes.Parts.Select(x => (x.Label!, x.Text)));
        Assert.Equal((0, 0, 0), (p.Findings.Count, p.Roles.Count, p.Keywords.Count));
    }

    private const string NotesSectionText = "Last Reviewed Date: 14-Sep-2026\nKeywords: breach of trust\nProfile: Chung Yu-lan was charged\non September 11, 2026.",
        NotesSection = "ProfileNotes:\n" + NotesSectionText;

    [Theory]
    [InlineData(NotesSection, NotesSectionText)]
    [InlineData("Watchlist ProfileNotes: Profile: Chung Yu-lan was charged.\nhttps://example.test/a\nCharges: fraud\n名單資訊:", "Profile: Chung Yu-lan was charged.\nhttps://example.test/a\nCharges: fraud")]
    [InlineData("ProfileNotes:\nProfile: Chung Yu-lan was charged.\nCharges: fraud\nhttps://example.test/a\n來源:\n編號\t來源\t日期", "Profile: Chung Yu-lan was charged.\nCharges: fraud\nhttps://example.test/a")]
    [InlineData("Watchlist ProfileNotes: Comments: first part\n備註：後續敘述\n仍是敘述第三行\nKeywords: fraud", "Comments: first part\n備註：後續敘述\n仍是敘述第三行\nKeywords: fraud")]
    [InlineData("Watchlist ProfileNotes: Comments: The year in the legacy note was rescinded. His passport gives 20 May 1975.\nWatchlist ProfileNotes: Profile: Chung Yu-lan was born in 1950.",
        "Comments: The year in the legacy note was rescinded. His passport gives 20 May 1975.\nProfile: Chung Yu-lan was born in 1950.")]
    [InlineData("Watchlist ProfileNotes: Profile: His passport gives 20 May 1975.\nProfileNotes: Profile: Chung Yu-lan was born in 1950.",
        "Profile: His passport gives 20 May 1975.\nProfile: Chung Yu-lan was born in 1950.")]
    [InlineData("Watchlist ProfileNotes: Profile: Chung Yu-lan was born in 1950.\nErratum:\nField\tRecorded\tCorrect\nDOB\t1950\t1975", "Profile: Chung Yu-lan was born in 1950.")]
    public void A_wrapped_line_that_looks_like_a_key_continues_the_notes(string notes, string raw) => Assert.Equal(raw, Of(Profile(notes)).Notes!.Raw);

    [Theory]
    [InlineData("Watchlist ProfileNotes: Reviewed by the vendor. Keywords: fraud\n名單資訊:", ":Reviewed by the vendor.|Keywords:fraud")]
    [InlineData(NotesSection, "Last Reviewed Date:14-Sep-2026|Keywords:breach of trust|Profile:Chung Yu-lan was charged on September 11, 2026.")]
    public void A_part_of_the_notes_is_one_text_and_text_before_a_label_has_none(string notes, string parts) =>
        Assert.Equal(parts, string.Join('|', Of(Profile(notes)).Notes!.Parts.Select(x => $"{x.Label}:{x.Text}")));

    [Fact]
    public void Notes_over_the_cap_are_cut_with_a_finding()
    {
        var p = Of(Profile("Watchlist ProfileNotes: Profile: " + new string('x', ProfileExportReader.MaxNotesCharacters)));
        Assert.Equal(ProfileExportReader.MaxNotesCharacters, p.Notes!.Raw.Length);
        Assert.Equal(["FIELD_TRUNCATED:ProfileNotes"], p.Findings.Written());
    }

    [Fact]
    public void Notes_are_a_source_of_the_explanation_and_a_profile_without_them_has_none()
    {
        var input = Read();
        var source = Assert.Single(Assert.Single(ExplanationBuilder.Build(input, CaseAnalyzer.Analyze(input, TestDates.AsOf)).Alerts).Sources);
        Assert.Equal(($"DJ:{Pid}#notes", "PROFILE_RECORD"), (source.Id, source.UsedFor));
        Assert.Null(Of(Profile(notes: "")).Notes);
    }
}
