using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;

namespace Aml.Tests.Integration.Cases;

internal static class EditedCaseAnalysis
{
    public static (CaseInput Input, CaseAnalysis Analysis) Analyse(EditedCase edited, Func<ScreenedSubject, ScreenedSubject>? subject = null)
    {
        var input = edited.Read();
        if (subject is not null) input = input with { Subject = subject(input.Subject) };
        var analysis = CaseAnalyzer.Analyze(input, TestDates.AsOf);
        CodeCatalogAssert.AssertKnown(input, analysis);
        return (input, analysis);
    }

    public static Alert Alert(EditedCase edited) => Assert.Single(Analyse(edited).Analysis.Alerts);
}
