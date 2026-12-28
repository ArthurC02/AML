using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Normalization.Identifications;

namespace Aml.Tests.Synthetic;

public sealed partial class SyntheticCaseGenerator
{
    private sealed record ListSide(List<string> Chinese, List<(string Given, string Surname)> Roman, Gender? Gender, List<PartialDate> Dobs,
        bool Citizenship, string? Address, List<(string Type, string Number, string Country)> Identifications)
    {
        public List<string> Names => [.. Chinese, .. Roman.Select(x => $"{x.Surname} {x.Given}")];

        public ListSide WithNationalId(string number) => this with { Identifications = [("National ID", number, "Taiwan")] };

        public ListSide WithPassport(string number, string country = "Taiwan") => this with { Identifications = [("Passport", number, country)] };
    }

    private static ListSide SameOnList(Person c) => new([c.Hant], [(c.RomanGiven, c.RomanSurname)], c.Gender, [], true, null, []);

    private ListSide ListSideOf(AdversarialKind kind, Person c, int i)
    {
        if (kind.SamePerson) return CustomerOnList(kind.Code, c, i);
        var withNumber = kind.Code.StartsWith("NUMBER_", StringComparison.Ordinal) || kind.Code.StartsWith("RECYCLED_", StringComparison.Ordinal);
        return withNumber ? StrangerWithNumber(kind.Code, c) : StrangerOnList(kind.Code, c);
    }

    private ListSide StrangerOnList(string code, Person c)
    {
        var list = SameOnList(c);
        return code switch
        {
            "SAME_NAME_FULL_DOB" => list with { Dobs = [c.Dob] },
            "SAME_NAME_BIRTH_YEAR" => list with { Dobs = [new(c.Dob.Year)] },
            "JAN1_LIST_SIDE" or "JAN1_BOTH_SIDES" => list with { Dobs = [new(c.Dob.Year, 1, 1)] },
            "RELATIVE_FAR" => RelativeOnList(c, new(c.Dob.Year + (P(0.5) ? -r.Next(20, 36) : Sign() * r.Next(3, 9)), r.Next(1, 13), r.Next(1, 29))),
            "RELATIVE_NEAR" => RelativeOnList(c, new(c.Dob.Year + Sign(), r.Next(1, 13), r.Next(1, 29))),
            "TWIN" => RelativeOnList(c, c.Dob),
            "SAME_NAME_DOB_ADDRESS" => list with { Dobs = [c.Dob], Address = c.Address },
            "SAME_NAME_ADDRESS" => list with { Address = c.Address },
            _ => throw new InvalidOperationException(code),
        };
    }

    private ListSide StrangerWithNumber(string code, Person c)
    {
        var list = SameOnList(c);
        return code switch
        {
            "NUMBER_OTHER_TYPE" => list.WithNationalId(c.Passport),
            "NUMBER_OTHER_COUNTRY" => list.WithPassport(c.Passport, "Japan") with { Citizenship = false },
            "NUMBER_ONE_OFF" => list.WithNationalId(WithCheckDigit(OneOff(c.NationalId, 2, 8))),
            "NUMBER_TRANSPOSED" => list.WithNationalId(WithCheckDigit(Transposed(c.NationalId, 2, 8))),
            "NUMBER_NO_COUNTRY" => list.WithPassport(c.Passport, "-"),
            "RECYCLED_WITH_DOB_GENDER" => list.WithPassport(c.Passport) with { Gender = Opposite(c.Gender), Dobs = [Shifted(c.Dob, Sign() * r.Next(3, 16))] },
            "RECYCLED_BARE" => list.WithPassport(c.Passport) with { Gender = null },
            "RECYCLED_SAME_YEAR" => list.WithPassport(c.Passport) with { Dobs = [new(c.Dob.Year)] },
            _ => throw new InvalidOperationException(code),
        };
    }

    private ListSide CustomerOnList(string code, Person c, int i)
    {
        var list = SameOnList(c);
        var numbered = list.WithNationalId(c.NationalId);
        return code switch
        {
            "C_NUMBER_TYPO" => list.WithNationalId(MistypedNationalId(c, oneOff: i % 2 == 0)) with { Dobs = [c.Dob] },
            "C_NAME_FORM" => InNameForm(numbered, c, i % 3) with { Dobs = [c.Dob] },
            "C_NO_LIST_DOB" => numbered,
            "C_LIST_DOB_YEAR" => numbered with { Dobs = [new(c.Dob.Year)] },
            "C_PASSPORT_RENEWED" => list.WithPassport(OldPassport(c)) with { Dobs = [c.Dob] },
            "C_DOB_WITHIN_TWO" => numbered with { Dobs = [i % 2 == 0 ? Shifted(c.Dob, Sign()) : DaysOff(c.Dob)] },
            "C_DOB_BEYOND_TWO" => numbered with { Dobs = [Shifted(c.Dob, Sign() * r.Next(3, 16))] },
            "C_NUMBER_NO_COUNTRY" => list.WithPassport(c.Passport, "-") with { Dobs = [c.Dob] },
            _ => throw new InvalidOperationException(code),
        };
    }

    private static string? VariationTag(string code, int i) => code switch
    {
        "C_NUMBER_TYPO" => i % 2 == 0 ? "typo:one-off" : "typo:transposed",
        "C_NAME_FORM" => (i % 3) switch { 0 => "name:wade-giles-only", 1 => "name:pinyin-only", _ => "name:simplified-only" },
        "C_DOB_WITHIN_TWO" => i % 2 == 0 ? "dob:year-off" : "dob:days-off",
        _ => null,
    };

    private static ListSide InNameForm(ListSide list, Person c, int form) => list with
    {
        Chinese = form == 2 ? [c.Hans] : [],
        Roman = form switch { 0 => [(c.RomanGiven.Replace('-', ' '), c.RomanSurname)], 1 => [(c.PinyinGiven, c.PinyinSurname)], _ => [] },
    };

    private ListSide RelativeOnList(Person c, PartialDate dob) => SameOnList(c) with { Chinese = [Relative(c).Hant], Roman = [], Dobs = [dob], Address = c.Address };

    private Person Relative(Person c)
    {
        while (true)
        {
            var p = c with { Given = [c.Given[0], r.Next(10)] };
            if (p.Given[0] != p.Given[1] && p.Hant != c.Hant) return p;
        }
    }

    private int Sign() => P(0.5) ? 1 : -1;

    private static PartialDate Shifted(PartialDate dob, int years) => new(dob.Year + years, dob.Month, dob.Day);

    private PartialDate DaysOff(PartialDate dob) =>
        new(dob.Year, dob.Month, dob.Day!.Value is var day && day > 5 ? day - r.Next(1, 6) : day + r.Next(1, 6));

    private string OldPassport(Person c)
    {
        var old = c.Passport;
        while (old == c.Passport) old = $"3{r.Next(10_000_000, 99_999_999)}";
        return old;
    }

    private string MistypedNationalId(Person c, bool oneOff)
    {
        var typo = c.NationalId;
        while (TaiwanIds.IsNationalId(typo)) typo = oneOff ? OneOff(c.NationalId, 2, 9) : Transposed(c.NationalId, 2, 9);
        return typo;
    }

    private static string WithCheckDigit(string id) => id[..9] + TaiwanNationalId.CheckDigit(id);

    private string OneOff(string n, int from, int to)
    {
        var i = r.Next(from, to + 1);
        return n[..i] + (char)('0' + (n[i] - '0' + 1 + r.Next(9)) % 10) + n[(i + 1)..];
    }

    private string Transposed(string n, int from, int to)
    {
        while (true)
        {
            var i = r.Next(from, to);
            if (n[i] != n[i + 1]) return n[..i] + n[i + 1] + n[i] + n[(i + 2)..];
        }
    }
}
