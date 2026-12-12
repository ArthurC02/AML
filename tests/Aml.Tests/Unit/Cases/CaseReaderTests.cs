using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.Cases;

/// <summary>The Case reader's pure part: the files a Case requires.</summary>
[Unit(typeof(TxtCaseReader))]
public class CaseReaderTests
{
    [Theory]
    [InlineData(null, "", "案件資訊.txt", CaseInputException.Missing)]
    [InlineData(null, "案件資訊.txt|案件資訊_2.txt", "案件資訊.txt", CaseInputException.Duplicate)]
    [InlineData(null, "案件資訊.txt", null, null)]                                     // category not read yet
    [InlineData(null, "案件資訊.txt|案件資訊.bak", null, null)]                         // only a .txt is a case file
    [InlineData("客戶", "案件資訊.txt|名單資料_1.txt", "客戶-背景資料.txt", CaseInputException.Missing)]
    [InlineData("客戶", "案件資訊.txt|客戶-背景資料.txt", null, null)]                    // a missing Profile file is not a problem
    [InlineData("帳戶持有人的法定代理人", "案件資訊.txt|客戶-背景資料.txt", "客戶-關聯人背景資料.txt", CaseInputException.Missing)]
    [InlineData("帳戶持有人的法定代理人", "案件資訊.txt|客戶-關聯人背景資料.txt", null, null)] // GC-12 has no 客戶-背景資料
    public void Required_files_are_one_case_file_and_the_subjects_own_file(string? category, string names, string? file, string? problem) =>
        Assert.Equal(file is null ? null : (file, problem!), TxtCaseReader.RequiredFileProblem(names.Split('|', StringSplitOptions.RemoveEmptyEntries), category));
}
