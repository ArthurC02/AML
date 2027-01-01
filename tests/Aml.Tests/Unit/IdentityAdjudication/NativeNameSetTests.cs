using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(IdentityDecisionPolicy), Rule = "comparison-rules.md#native-script-name-conflict")]
public class NativeNameSetTests
{
    private sealed record Probe(string Kind, bool Same, bool Folded, string Customer, string Profile);

    private static readonly Probe[] Probes =
    [
        new("surname, same reading", false, true, "張文華/Chang Wen-Hua", "Chang Wen-Hua/章文華"),
        new("surname, same Wade-Giles", false, true, "徐家豪/Hsu Chia-Hao", "Hsu Chia-Hao/許家豪"),
        new("surname, same reading", false, true, "林志明/Lin Chih-Ming", "Lin Chih-Ming/藺志明"),
        new("one given character", false, true, "張文華/Chang Wen-Hua", "Chang Wen-Hua/張文樺"),
        new("one given character", false, true, "王小明/Wang Hsiao-Ming", "Wang Hsiao-Ming/王曉明"),
        new("one given character", false, true, "陳美玲/Chen Mei-Ling", "Chen Mei-Ling/陳美齡"),
        new("all given characters", false, true, "張文華/Chang Wen-Hua", "Chang Wen-Hua/張雯樺"),
        new("all given characters", false, true, "林志明/Lin Chih-Ming", "Lin Chih-Ming/林智銘"),
        new("Wade-Giles against Pinyin", false, true, "張志宏/Chang Chih-Hung", "Zhang Zhihong/章志鴻"),
        new("Wade-Giles against Pinyin", false, true, "徐家豪/Hsu Chia-Hao", "Xu Jiahao/許家豪"),
        new("traditional against simplified", true, true, "張文華/Chang Wen-Hua", "Chang Wen-Hua/张文华"),
        new("controlled variant", true, true, "鍾文華/Chung Wen-Hua", "Chung Wen-Hua/鐘文華"),
        new("table variant 峰/峯", true, true, "林志峰/Lin Chih-Feng", "Lin Chih-Feng/林志峯"),
        new("table variant 恆/恒", true, true, "陳恆毅/Chen Heng-Yi", "Chen Heng-Yi/陈恒毅"),
        new("several native forms, one equal", true, true, "張文華/Chang Wen-Hua", "Chang Wen-Hua/章文華/張文華"),
        new("space in the local name", true, true, "張 文華/Chang Wen-Hua", "Chang Wen-Hua/張文華"),
        new("middle dot in the local name", true, true, "張·文華/Chang Wen-Hua", "Chang Wen-Hua/張文華"),
        new("name order reversed", true, true, "文華 張/Chang Wen-Hua", "Chang Wen-Hua/張文華"),
        new("masked list form", true, true, "張文華/Chang Wen-Hua", "Chang Wen-Hua/張○華"),
        new("masked customer form", true, true, "張○華/Chang Wen-Hua", "Chang Wen-Hua/張文華"),
        new("list form in kana", true, true, "山田花子/Yamada Hanako", "Yamada Hanako/ヤマダハナコ"),
        new("customer alias equals the list form", true, true, "張文華/Chang Wen-Hua/章文華", "Chang Wen-Hua/章文華"),
        new("two against three characters", true, true, "張文華/Chang Wen-Hua", "Chang Wen-Hua/張華"),
        new("controlled variant 杰/傑", true, true, "張文傑/Chang Wen-Chieh", "Chang Wen-Chieh/張文杰"),
        new("controlled variant 启 folds to 啟", true, true, "李啟明/Li Chi-Ming", "Li Chi-Ming/李启明"),
        new("controlled variant 堃/坤", true, true, "李坤宏/Li Kun-Hung", "Li Kun-Hung/李堃宏"),
        new("controlled variant 珎/珍", true, true, "王美珍/Wang Mei-Chen", "Wang Mei-Chen/王美珎"),
        new("controlled variant 敍/敘", true, true, "林敘德/Lin Hsu-Te", "Lin Hsu-Te/林敍德"),
        new("Japanese shinjitai 沢/澤", true, true, "林澤民/Lin Tse-Min", "Lin Tse-Min/林沢民"),
        new("Japanese shinjitai 広/廣", true, true, "廣田一郎/Hirota Ichiro", "Hirota Ichiro/広田一郎"),
        new("variant 喆/哲 in neither table", true, false, "張文哲/Chang Wen-Che", "Chang Wen-Che/張文喆"),
    ];

    private static IdentityResult Decide(Probe x) =>
        IdentityDecisionPolicy.Decide(Customer(x.Customer.Split('/')), Listed(x.Profile.Split('/')) with { DatesOfBirth = [new(1980)] });

    [Fact]
    public void Signals_per_probe() =>
        Assert.Equal(Probes.Select(x => (x.Customer, x.Profile, !x.Same || !x.Folded)),
            Probes.Select(x => (x.Customer, x.Profile, Decide(x).ReasonCodes.Contains(ReasonCodes.NativeNameConflict))));
}
