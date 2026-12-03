namespace Aml.MatchEval;

// Invented character and reading pools of the retrieval069 experiment.
internal sealed record NameCharacter(string Hant, string Hans, string Wg, string Py)
{
    public string Ty => Tongyong(Py);
    static string Tongyong(string py)
    {
        var s = py.ToUpperInvariant();
        if (s.StartsWith("ZH", StringComparison.Ordinal)) s = "JH" + s[2..];
        else if (s.StartsWith('Q')) s = "C" + s[1..];
        else if (s.StartsWith('X')) s = "S" + s[1..];
        if ((py.StartsWith('J') || py.StartsWith('Q') || py.StartsWith('X')) && (py.Length >= 2 && py[1] == 'U')) s = s[0] + "Y" + s[1..];
        return s;
    }
}
internal static class SearchNameTables
{
    public static readonly NameCharacter[] SurnamesA = [
        new("陳","陈","CHEN","CHEN"),new("林","林","LIN","LIN"),new("黃","黄","HUANG","HUANG"),new("張","张","CHANG","ZHANG"),
        new("吳","吴","WU","WU"),new("劉","刘","LIU","LIU"),new("蔡","蔡","TSAI","CAI"),new("楊","杨","YANG","YANG"),
        new("許","许","HSU","XU"),new("謝","谢","HSIEH","XIE"),new("郭","郭","KUO","GUO"),new("曾","曾","TSENG","ZENG")];
    public static readonly NameCharacter[] SurnamesExtra = [
        new("李","李","LI","LI"),new("王","王","WANG","WANG"),new("鄭","郑","CHENG","ZHENG"),new("洪","洪","HUNG","HONG"),new("邱","邱","CHIU","QIU"),
        new("廖","廖","LIAO","LIAO"),new("賴","赖","LAI","LAI"),new("徐","徐","HSU","XU"),new("周","周","CHOU","ZHOU"),new("葉","叶","YEH","YE"),
        new("蘇","苏","SU","SU"),new("莊","庄","CHUANG","ZHUANG"),new("呂","吕","LU","LU"),new("江","江","CHIANG","JIANG"),new("何","何","HO","HE"),
        new("蕭","萧","HSIAO","XIAO"),new("羅","罗","LO","LUO"),new("高","高","KAO","GAO"),new("潘","潘","PAN","PAN"),new("簡","简","CHIEN","JIAN"),
        new("朱","朱","CHU","ZHU"),new("鍾","钟","CHUNG","ZHONG"),new("彭","彭","PENG","PENG"),new("游","游","YU","YOU"),new("詹","詹","CHAN","ZHAN"),
        new("胡","胡","HU","HU"),new("施","施","SHIH","SHI"),new("沈","沈","SHEN","SHEN"),new("余","余","YU","YU"),new("白","白","PAI","BAI"),
        new("方","方","FANG","FANG"),new("杜","杜","TU","DU")];
    public static readonly NameCharacter[] MaleA = [
        new("建","建","CHIEN","JIAN"),new("宏","宏","HUNG","HONG"),new("俊","俊","CHUN","JUN"),new("傑","杰","CHIEH","JIE"),new("冠","冠","KUAN","GUAN"),
        new("宇","宇","YU","YU"),new("偉","伟","WEI","WEI"),new("誠","诚","CHENG","CHENG"),new("豪","豪","HAO","HAO"),new("國","国","KUO","GUO")];
    public static readonly NameCharacter[] FemaleA = [
        new("淑","淑","SHU","SHU"),new("芬","芬","FEN","FEN"),new("怡","怡","YI","YI"),new("君","君","CHUN","JUN"),new("佳","佳","CHIA","JIA"),
        new("穎","颖","YING","YING"),new("雅","雅","YA","YA"),new("婷","婷","TING","TING"),new("惠","惠","HUI","HUI"),new("萍","萍","PING","PING")];
    public static readonly NameCharacter[] GivenExtra = [
        new("志","志","CHIH","ZHI"),new("智","智","CHIH","ZHI"),new("明","明","MING","MING"),new("銘","铭","MING","MING"),new("文","文","WEN","WEN"),new("雯","雯","WEN","WEN"),
        new("華","华","HUA","HUA"),new("美","美","MEI","MEI"),new("玲","玲","LING","LING"),new("秀","秀","HSIU","XIU"),new("英","英","YING","YING"),new("家","家","CHIA","JIA"),
        new("嘉","嘉","CHIA","JIA"),new("彥","彦","YEN","YAN"),new("柏","柏","PO","BAI"),new("翔","翔","HSIANG","XIANG"),new("欣","欣","HSIN","XIN"),new("心","心","HSIN","XIN"),
        new("玉","玉","YU","YU"),new("瑜","瑜","YU","YU"),new("慧","慧","HUI","HUI"),new("敏","敏","MIN","MIN"),new("靜","静","CHING","JING"),new("宗","宗","TSUNG","ZONG"),
        new("憲","宪","HSIEN","XIAN"),new("軒","轩","HSUAN","XUAN"),new("哲","哲","CHE","ZHE"),new("政","政","CHENG","ZHENG"),new("達","达","TA","DA"),new("勇","勇","YUNG","YONG"),
        new("凱","凯","KAI","KAI"),new("振","振","CHEN","ZHEN"),new("昌","昌","CHANG","CHANG"),new("正","正","CHENG","ZHENG"),new("蓉","蓉","JUNG","RONG"),new("琪","琪","CHI","QI"),
        new("如","如","JU","RU"),new("薇","薇","WEI","WEI"),new("涵","涵","HAN","HAN"),new("舒","舒","SHU","SHU"),new("瑋","玮","WEI","WEI"),new("峰","峰","FENG","FENG"),
        new("鴻","鸿","HUNG","HONG"),new("立","立","LI","LI"),new("安","安","AN","AN"),new("平","平","PING","PING"),new("仁","仁","JEN","REN"),new("孝","孝","HSIAO","XIAO")];
}

internal enum GivenFormat { Hyphen, Joined, Spaced }
internal static class SearchNameText { public static string ToTitle(this string s) => s[..1] + s[1..].ToLowerInvariant(); }
internal sealed record ProbeName(NameCharacter Surname, NameCharacter[] Given)
{
    public string Hant => Surname.Hant + string.Concat(Given.Select(g => g.Hant));
    public string Hans => Surname.Hans + string.Concat(Given.Select(g => g.Hans));
    private static string Spelling(NameCharacter character, int system) =>
        system switch { 0 => character.Wg, 1 => character.Py, _ => character.Ty };

    public string Latin(int system, GivenFormat style)
    {
        var surname = Spelling(Surname, system).ToTitle();
        var given = Given.Select(c => Spelling(c, system).ToTitle()).ToArray();
        var formatted = style switch
        {
            GivenFormat.Hyphen => string.Join("-", given),
            GivenFormat.Spaced => string.Join(" ", given),
            _ => given[0] + string.Concat(given.Skip(1).Select(x => x.ToLowerInvariant())),
        };
        return surname + " " + formatted;
    }

    public string LatinGivenFirst(int system)
    {
        var name = Latin(system, GivenFormat.Hyphen);
        var separator = name.IndexOf(' ', StringComparison.Ordinal);
        return name[(separator + 1)..] + " " + name[..separator];
    }

    public static NameCharacter[] GivenPair(NameCharacter[] pool, Random random)
    {
        var first = pool[random.Next(pool.Length)];
        NameCharacter second;
        do second = pool[random.Next(pool.Length)]; while (first == second);
        return [first, second];
    }

    public ProbeName Other(Random random)
    {
        var pool = random.Next(2) == 0 ? SearchNameTables.MaleA : SearchNameTables.FemaleA;
        return new(Surname, GivenPair(pool, random));
    }
}
