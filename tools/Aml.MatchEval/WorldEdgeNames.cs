using System.Text;

namespace Aml.MatchEval;

internal sealed partial class WorldEdge
{
    private WorldCase NamePair(string bankName, string listName) =>
        new(bank with { Names = [bankName] }, [record with { Names = [listName] }], [true]);

    private WorldCase? PopulationName(string kind)
    {
        string glyph = ((char)rng.Next(0x4e00, 0x7000)).ToString();
        string latin = WorldOrdinary.Syllables(rng);
        string same = kind switch
        {
            "unknown-word" => Placeholders[glyph[0] % Placeholders.Length],
            "single-character" => glyph,
            "fifteen-characters" => string.Concat(Enumerable.Range(0, 15).Select(_ => (char)rng.Next(0x4e00, 0x7000))),
            "supplementary-character" => glyph + "𠮷" + glyph,
            "mask-like-name" => glyph + "某",
            "name-digit" => "R2 " + latin,
            _ => ""
        };
        if (same.Length > 0) return NamePair(same, same);
        return PopulationSpelling(kind, glyph, latin) ?? PopulationEncoding(kind, glyph, latin);
    }

    private WorldCase? PopulationSpelling(string kind, string glyph, string latin)
    {
        var left = Name + glyph;
        switch (kind)
        {
            case "twins-near-name":
                return new(bank with { Names = [left + "澄"] }, [SameBirthdayNamesake(left + "橙") with { Address = bank.Address }], [false]);
            case "person-company-name":
                return new(bank with { Names = [left] }, [new WorldFields { Names = [left], Entity = true, RegistrationNumbers = [EntityWorld.EdgeNumber(birthday)] }], [false]);
            case "name-middle-dot": return NamePair(Name + "·" + glyph, Name + glyph);
            case "fullwidth-latin": return NamePair(latin, string.Concat(latin.Select(c => (char)(c + 0xfee0))));
            case "cyrillic-lookalike": return NamePair("P" + latin, "Р" + latin);
            case "greek-lookalike": return NamePair("O" + latin, "Ο" + latin);
            default: return null;
        }
    }

    private WorldCase? PopulationEncoding(string kind, string glyph, string latin)
    {
        switch (kind)
        {
            case "right-to-left":
                string arabic = string.Concat(Enumerable.Range(0, 6).Select(_ => (char)rng.Next(0x628, 0x63a)));
                return new(bank with { Names = [latin] }, [record with { Names = [arabic, latin] }], [true]);
            case "mojibake": return NamePair("É" + latin, Encoding.Latin1.GetString(Encoding.UTF8.GetBytes("É" + latin)));
            case "swapped-name-columns": return NamePair(latin[..2] + " " + latin[2..], latin[2..] + " " + latin[..2]);
            case "byte-truncated":
                string multi = glyph + glyph + glyph + glyph + glyph;
                return NamePair(multi, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(multi), 0, 10));
            case "unrelated-aliases":
                var aliasPerson = OtherPerson();
                return new(bank, [record with { Names = [latin, aliasPerson.Names[0]], HanStyle = aliasPerson.HanStyle, DocNumber = null }], [true]);
            default: return null;
        }
    }

    private WorldCase? WrittenName(string kind)
    {
        switch (kind)
        {
            case "single-character":
                return NamePair("昀", "昀");
            case "fifteen-characters":
                const string longName = "阿露依莎雅琳納莫妮可薇娜菲雅蕾";
                return NamePair(longName, longName);
            case "supplementary-character":
                return NamePair("林𠮷澄", "林𠮷澄");
            case "unknown-word":
                return NamePair("Unknown", "Unknown");
            case "mask-like-name":
                return NamePair("林某", "林某");
            case "name-digit":
                return NamePair("R2 Dalen", "R2 Dalen");
            default: return null;
        }
    }

    private WorldCase? ScriptCase(string kind)
    {
        switch (kind)
        {
            case "name-middle-dot":
                return NamePair("岑玥·伊蘿", "岑玥伊蘿");
            case "fullwidth-latin":
                return NamePair("Leona Varel", "Ｌｅｏｎａ　Ｖａｒｅｌ");
            case "cyrillic-lookalike":
                return NamePair("Petra Varel", "Рetra Varel");
            case "greek-lookalike":
                return NamePair("Olia Varel", "Οlia Varel");
            case "right-to-left":
                return new(bank with { Names = ["Nura Sahl"] }, [record with { Names = ["نورة سهل", "Nura Sahl"] }], [true]);
            case "mojibake":
                const string accented = "Nélia Tiên";
                return NamePair(accented, Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(accented)));
            default: return null;
        }
    }

    private WorldCase? MixedFields(string kind)
    {
        switch (kind)
        {
            case "id-in-name":
                return new(bank, [record with { Names = [bank.DocNumber!], DocNumber = null }], [true]);
            case "name-in-address":
                return new(bank, [record with { Address = Name, Names = ["–"] }], [true]);
            case "swapped-name-columns":
                return NamePair("Orla Naven", "Naven Orla");
            case "two-people-name":
                return new(bank, [new WorldFields { Names = [Name + "、" + OtherPerson().Names[0]] }], [null]);
            default: return null;
        }
    }

    private WorldCase? AliasCase(string kind)
    {
        switch (kind)
        {
            case "byte-truncated":
                const string full = "林若安洛蘭";
                return NamePair(full, Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(full), 0, 10));
            case "unrelated-aliases":
                return new(bank, [record with { Names = ["Velia Naro", "青榆", "茉禾"], DocNumber = null }], [true]);
            default: return null;
        }
    }
}
