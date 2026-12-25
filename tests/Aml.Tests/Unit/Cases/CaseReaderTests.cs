using Aml.Infra.Cases.Txt;
using Aml.Services.Ports;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(TxtCaseReader))]
public class CaseReaderTests
{
    [Theory]
    [InlineData(null, "", "案件資訊.txt", CaseInputException.Missing)]
    [InlineData(null, "案件資訊.txt|案件資訊_2.txt", "案件資訊.txt", CaseInputException.Duplicate)]
    [InlineData(null, "案件資訊.txt", null, null)]
    [InlineData(null, "案件資訊.txt|案件資訊.bak", null, null)]
    [InlineData("客戶", "案件資訊.txt|名單資料_1.txt", "客戶-背景資料.txt", CaseInputException.Missing)]
    [InlineData("客戶", "案件資訊.txt|客戶-背景資料.txt", null, null)]
    [InlineData("帳戶持有人的法定代理人", "案件資訊.txt|客戶-背景資料.txt", "客戶-關聯人背景資料.txt", CaseInputException.Missing)]
    [InlineData("帳戶持有人的法定代理人", "案件資訊.txt|客戶-關聯人背景資料.txt", null, null)]
    public void Required_files_are_one_case_file_and_the_subjects_own_file(string? category, string names, string? file, string? problem) =>
        Assert.Equal(file is null ? null : (file, problem!), TxtCaseReader.RequiredFileProblem(names.Split('|', StringSplitOptions.RemoveEmptyEntries), category));
}
