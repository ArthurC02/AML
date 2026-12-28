using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    private static readonly (string Hant, string Hans, string Wg, string Py)[] Surnames =
    [
        ("陳", "陈", "CHEN", "CHEN"), ("林", "林", "LIN", "LIN"), ("黃", "黄", "HUANG", "HUANG"), ("張", "张", "CHANG", "ZHANG"),
        ("吳", "吴", "WU", "WU"), ("劉", "刘", "LIU", "LIU"), ("蔡", "蔡", "TSAI", "CAI"), ("楊", "杨", "YANG", "YANG"),
        ("許", "许", "HSU", "XU"), ("謝", "谢", "HSIEH", "XIE"), ("郭", "郭", "KUO", "GUO"), ("曾", "曾", "TSENG", "ZENG"),
    ];

    private static readonly (string Hant, string Hans, string Wg, string Py)[] MaleGiven =
    [
        ("建", "建", "CHIEN", "JIAN"), ("宏", "宏", "HUNG", "HONG"), ("俊", "俊", "CHUN", "JUN"), ("傑", "杰", "CHIEH", "JIE"),
        ("冠", "冠", "KUAN", "GUAN"), ("宇", "宇", "YU", "YU"), ("偉", "伟", "WEI", "WEI"), ("誠", "诚", "CHENG", "CHENG"),
        ("豪", "豪", "HAO", "HAO"), ("國", "国", "KUO", "GUO"),
    ];

    private static readonly (string Hant, string Hans, string Wg, string Py)[] FemaleGiven =
    [
        ("淑", "淑", "SHU", "SHU"), ("芬", "芬", "FEN", "FEN"), ("怡", "怡", "YI", "YI"), ("君", "君", "CHUN", "JUN"),
        ("佳", "佳", "CHIA", "JIA"), ("穎", "颖", "YING", "YING"), ("雅", "雅", "YA", "YA"), ("婷", "婷", "TING", "TING"),
        ("惠", "惠", "HUI", "HUI"), ("萍", "萍", "PING", "PING"),
    ];

    private static readonly HashSet<string> Reserved = ["張文華", "林美玲", "許雅婷", "王大明", "鐘仁聲", "陳建宏"];

    private static readonly (string City, string Letter, string[] Districts)[] Places =
    [
        ("臺北市", "A", ["大安區", "信義區", "中山區"]), ("新北市", "F", ["板橋區", "新莊區", "三重區"]), ("桃園市", "H", ["中壢區", "桃園區"]),
        ("臺中市", "B", ["西屯區", "北屯區"]), ("臺南市", "D", ["東區", "永康區"]), ("高雄市", "E", ["苓雅區", "左營區", "三民區"]),
    ];

    private static readonly string[] Roads = ["中正路", "民生路", "復興路", "光明路", "成功路", "和平路"];

    private sealed record Person(int Surname, int[] Given, Gender Gender, PartialDate Dob, int Place, int District, string Road, int No,
        string NationalId, string Passport)
    {
        public (string Hant, string Hans, string Wg, string Py)[] GivenChars =>
            [.. Given.Select(i => (Gender == Core.SharedKernel.Gender.Male ? MaleGiven : FemaleGiven)[i])];

        public string Hant => Surnames[Surname].Hant + string.Concat(GivenChars.Select(c => c.Hant));
        public string Hans => Surnames[Surname].Hans + string.Concat(GivenChars.Select(c => c.Hans));
        public string SurnameHant => Surnames[Surname].Hant;
        public string RomanGiven => string.Join("-", GivenChars.Select(c => Cap(c.Wg)));
        public string RomanSurname => Cap(Surnames[Surname].Wg);
        public string PinyinGiven => Cap(string.Concat(GivenChars.Select(c => c.Py)));
        public string PinyinSurname => Cap(Surnames[Surname].Py);
        public string BankEnglish => $"{Surnames[Surname].Wg} {string.Join("-", GivenChars.Select(c => c.Wg))}";
        public string City => Places[Place].City;
        public string Address => $"{City}{Places[Place].Districts[District]}{Road}{No}號";

        private static string Cap(string s) => s[..1] + s[1..].ToLowerInvariant();
    }

    private bool P(double p) => r.NextDouble() < p;
    private T Pick<T>(IReadOnlyList<T> xs) => xs[r.Next(xs.Count)];

    private Person NewPerson()
    {
        while (true)
        {
            var gender = P(0.5) ? Gender.Male : Gender.Female;
            var given = new[] { r.Next(10), r.Next(10) };
            if (given[0] == given[1]) continue;
            var place = r.Next(Places.Length);
            var p = new Person(r.Next(Surnames.Length), given, gender, RandomDob(r.Next(1955, 1999)), place, r.Next(Places[place].Districts.Length),
                Pick(Roads), r.Next(1, 300), $"{Places[place].Letter}{(gender == Gender.Male ? 1 : 2)}{r.Next(10_000_000, 99_999_999)}", $"3{r.Next(10_000_000, 99_999_999)}");
            if (!Reserved.Contains(p.Hant))
                return p with { NationalId = WithCheckDigit(p.NationalId) };
        }
    }

    private PartialDate RandomDob(int year) => new(year, r.Next(1, 13), r.Next(1, 29));

    private Person Stranger(Person c)
    {
        var other = NewPerson();
        var sameName = P(a.StrangerSameFullName);
        var gender = P(a.StrangerSameGender) ? c.Gender : Opposite(c.Gender);
        var given = sameName && gender == c.Gender ? c.Given : [c.Given[0], (c.Given[1] + 1 + r.Next(9)) % 10];
        if (given[0] == given[1]) given = [given[0], (given[1] + 1) % 10];
        return other with { Surname = c.Surname, Given = given, Gender = gender, Dob = StrangerDob(c, other) };
    }

    private PartialDate StrangerDob(Person c, Person other)
    {
        if (!P(a.StrangerSameBirthYear)) return other.Dob;
        return P(a.StrangerSameBirthDay) ? c.Dob : RandomDob(c.Dob.Year);
    }

    private static Gender Opposite(Gender gender) => gender == Gender.Male ? Gender.Female : Gender.Male;

    private static string StrangerTag(Person stranger, Person customer) => stranger.Hant == customer.Hant ? "stranger:same-name" : "stranger:near-name";
}
