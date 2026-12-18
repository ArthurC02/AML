namespace Aml.Core.PublicTextReading.NamedPersons;

/// <summary>
/// The common surnames the name readers check. Public for the stage classifier in Infra, which reads an accused's name as the
/// trained model's script did.
/// </summary>
public static class Surnames
{
    /// <summary>ponytail: a person with a rarer surname is not told apart.</summary>
    private const string CommonSurnames =
        "陳林黃張李王吳劉蔡楊許鄭謝郭洪曾邱廖賴周徐蘇葉莊呂江何蕭羅高潘簡朱鍾鐘游彭詹胡施沈余盧梁趙顏柯翁魏孫戴范方宋鄧杜傅侯曹薛丁卓阮馬董溫唐藍蔣石古紀姚連馮歐程湯田康姜白汪鄒尤巫黎涂龔嚴韓袁金童陸夏柳邵錢伍倪于譚駱熊任甘秦顧毛章史官萬俞雷粘饒";

    public static bool IsCommonSurname(char c) => CommonSurnames.Contains(c, StringComparison.Ordinal);
}
