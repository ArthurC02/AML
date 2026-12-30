namespace Aml.Core.SharedKernel.Normalization.NameForms;

internal static class CharacterVariants
{
    private static readonly HashSet<int> DistinctSurnamesNeverFolded = ['涂', '塗', '云', '雲', '余', '餘', '后', '後'];

    private static readonly Dictionary<int, int> Controlled = new()
    {
        ['鍾'] = '鐘',
        ['钟'] = '鐘',
        ['声'] = '聲',
        ['陈'] = '陳',
        ['张'] = '張',
        ['刘'] = '劉',
        ['杨'] = '楊',
        ['黄'] = '黃',
        ['吴'] = '吳',
        ['赵'] = '趙',
        ['郑'] = '鄭',
        ['许'] = '許',
        ['邓'] = '鄧',
        ['冯'] = '馮',
        ['韩'] = '韓',
        ['萧'] = '蕭',
        ['叶'] = '葉',
        ['苏'] = '蘇',
        ['卢'] = '盧',
        ['罗'] = '羅',
        ['谢'] = '謝',
        ['钱'] = '錢',
        ['孙'] = '孫',
        ['马'] = '馬',
        ['龙'] = '龍',
        ['东'] = '東',
        ['国'] = '國',
        ['华'] = '華',
        ['伟'] = '偉',
        ['丽'] = '麗',
        ['庄'] = '莊',
        ['荣'] = '榮',
        ['宁'] = '寧',
        ['台'] = '臺',
        ['阳'] = '陽',
        ['贵'] = '貴',
        ['宝'] = '寶',
        ['凤'] = '鳳',
        ['兰'] = '蘭',
        ['颖'] = '穎',
        ['杰'] = '傑',
        ['啓'] = '啟',
        ['启'] = '啟',
        ['衆'] = '眾',
        ['众'] = '眾',
        ['凃'] = '涂',
        ['眞'] = '真',
        ['衞'] = '衛',
        ['靑'] = '青',
        ['淸'] = '清',
        ['爲'] = '為',
        ['髙'] = '高',
        ['寳'] = '寶',
        ['栢'] = '柏',
        ['姸'] = '妍',
        ['嫺'] = '嫻',
        ['敍'] = '敘',
        ['珎'] = '珍',
        ['裡'] = '裏',
        ['麪'] = '麵',
        ['滙'] = '匯',
        ['産'] = '產',
        ['敎'] = '教',
        ['綫'] = '線',
        ['玅'] = '妙',
        ['栁'] = '柳',
        ['勛'] = '勳',
        ['堃'] = '坤',
        ['广'] = '廣',
        ['万'] = '萬',
        ['党'] = '黨',
        ['须'] = '須',
    };

    public static readonly Dictionary<int, int> Canonical = SimplifiedToTraditional().Concat(Controlled)
        .ToDictionary(v => v.Key, v => Controlled.GetValueOrDefault(v.Value, v.Value));

    internal static IEnumerable<KeyValuePair<int, int>> HansHant() =>
        EmbeddedTables.Lines("hans-hant.txt").Select(line => line.EnumerateRunes().ToArray()).Select(pair => KeyValuePair.Create(pair[0].Value, pair[1].Value));

    private static IEnumerable<KeyValuePair<int, int>> SimplifiedToTraditional() =>
        HansHant().Where(v => !DistinctSurnamesNeverFolded.Contains(v.Key) && !DistinctSurnamesNeverFolded.Contains(v.Value) && !Controlled.ContainsKey(v.Key));
}
