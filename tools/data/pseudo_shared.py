import pathlib
import re
import sys

HERE = pathlib.Path(__file__).resolve().parent
REPO = HERE.parents[1]
RAW_DIRS = ("aml-data/court/raw/", "aml-data/judgments/", "aml-data/press/", "aml-data/news/")
TEXT_SUFFIXES = {".txt", ".json", ".jsonl", ".tsv", ".md", ".csv"}
STR = re.compile(r'"(?:[^"\\\n]|\\.)*"')
CJK = re.compile(r"[㐀-䶿一-鿿豈-﫿]")
RARE_CHARS = "闕凌崔尹孔辛武辜陶段龍韋葛池孟褚殷麥賀賈莫文管關向包丘梅華利裴樊房全佘左花魯安鮑郝穆塗邢蒲成谷常閻練盛鄔耿聶符申祝繆陽解曲岳齊籃應單舒畢喬龎翟牛鄞留季覃卜項凃喻商滕焦車虞苗戚牟雲巴艾樂臧封豐景尚靳路易蘭鄺冉宗談楚匡柴鞠鞏桂温黄郁竺栗屈晏邴計伏湛鄢冷寇卞蒙査荊幸冼"
COMPOUND = [
    "歐陽",
    "司馬",
    "諸葛",
    "上官",
    "東方",
    "夏侯",
    "司徒",
    "皇甫",
    "公孫",
    "端木",
    "張簡",
    "范姜",
    "鍾離",
    "慕容",
    "長孫",
    "宇文",
    "令狐",
    "西門",
    "南宮",
    "呼延",
    "澹臺",
    "左丘",
]
GIVEN_POOL = "".join(
    dict.fromkeys(
        "志明俊傑宏偉家豪建華文雄淑芬美玲惠君怡婷雅佳穎冠宇承恩柏翰軒子涵詠晴品妤宜蓁欣德仁義忠信和平安康寧靜秀英珍珠蘭菊梅桂鳳麗娟萍琪瑜瑩瑋璇琳慧敏嘉凱翔鴻鵬飛龍虎彥昌盛興隆旺福祿壽喜春夏秋冬晨曦光輝煌耀榮富貴金銀玉石山川河海松柏樺楓宗祖孟仲叔季世維崇哲誠勇毅剛強立廷堯舜禹湯昇恆永泰晉逸皓澤霖雨雲霞虹雪霜竹蓮荷芳蕙茹萱"
    )
)
MASKS = "○〇Ｏ◯●＊*□ＸX"
GENERIC_MASK = "○〇Ｏ◯Ｘ某姓"
SUFFIX = set(MASKS) | set("某姓男女嫌君員婦翁氏童伯叔姨嫂哥姐弟妹父母妻夫子")
GENERIC = (
    "被告",
    "嫌",
    "犯",
    "男",
    "女",
    "先生",
    "小姐",
    "該",
    "警",
    "法官",
    "檢察",
    "律師",
    "車手",
    "人頭",
    "負責人",
    "董事",
    "老闆",
    "主任",
    "經理",
    "院長",
    "部長",
    "局長",
    "少年",
    "證人",
    "告訴",
    "被害",
    "民眾",
    "網友",
    "某",
    "甲",
    "乙",
    "丙",
    "丁",
    "己",
    "庚",
)
LATIN_STOP = {
    "mr",
    "mrs",
    "ms",
    "dr",
    "jr",
    "sr",
    "ltd",
    "co",
    "inc",
    "the",
    "and",
    "of",
    "limited",
    "company",
    "corp",
    "per",
    "org",
    "suspect",
    "victim",
    "official",
    "other",
    "witness",
    "conviction",
    "acquittal",
    "nonindictment",
    "indictment",
    "wantednotice",
    "investigation",
    "prior",
    "stated",
    "unknown",
    "alleged",
    "wanted",
    "indicted",
    "dismissed",
    "convicted",
    "acquitted",
    "missing",
    "true",
    "false",
    "null",
    "http",
    "https",
    "www",
    "com",
    "gov",
}
PSEUDO = """PSEUDONYMISED, NOT ANONYMOUS. Every person name the labels know is replaced by a generated name (consistently, same
length), but the texts are public reports: case numbers, dates, places, courts, amounts and quotes can still identify
the people, and people the labels do not list keep their names. An NER sample of 120 texts still found person spans in
24 (an upper bound: NER also flags non-names), so this copy is not name-free. Treat this copy as personal data too: keep it
encrypted at rest, record every copy, and delete a removed judgment from it as well (bundle.py remove). The map back to
the real names exists only inside the encrypted original (PSEUDONYM-MAP.json) and must never be copied here. The models
are copied unchanged: they were trained on the real texts. The labelling guideline, checker and prompts
(aml-data/labels/tools) are in the original only."""
_SURNAME_TOKEN = re.compile(
    r'//[^\n]*|/\*[\s\S]*?\*/|"""[\s\S]*?"""|@"(?:""|[^"])*"|'
    r""""(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])+'|"""
    r'\bstring\s+CommonSurnames\s*=\s*"([^"\r\n]+)"\s*;'
)


def common_surnames(root=REPO):
    folder = root / "src/Aml.Core/PublicTextReading"
    matches = [
        (p, m[1])
        for p in sorted(folder.rglob("*.cs"))
        if p.is_file()
        for m in _SURNAME_TOKEN.finditer(p.read_text(encoding="utf-8-sig"))
        if m[1] is not None
    ]
    if not matches:
        sys.exit(f"missing CommonSurnames under {folder}")
    if len(matches) != 1:
        sys.exit("ambiguous CommonSurnames: " + ", ".join(str(p) for p, _ in matches))
    return matches[0][1]


COMMON = common_surnames()
RARE = "".join(dict.fromkeys(c for c in RARE_CHARS if c not in COMMON))
CUE = re.compile(
    r"(?:被告|嫌犯|犯嫌|嫌疑人|嫌疑犯|證人|告訴人|被害人|法官|檢察官|書記官|律師|辯護人|負責人|董事長|總經理|"
    r"議員|委員|上訴人|聲請人|抗告人|共犯|同案被告)\s*(?:即\s*)?(["
    + re.escape(COMMON + RARE)
    + r"][一-鿿]{2})(?=[、，。；：（(等涉於因與及和之的係為則並亦均\s]|$)"
)


def _trie_node(node):
    alts = [re.escape(c) + _trie_node(node[c]) for c in sorted(k for k in node if k)]
    if not alts:
        return ""
    body = alts[0] if len(alts) == 1 else "(?:" + "|".join(alts) + ")"
    return "(?:" + body + ")?" if "" in node else body


def trie_regex(words):
    trie = {}
    for w in words:
        node = trie
        for c in w:
            node = node.setdefault(c, {})
        node[""] = True
    return re.compile(_trie_node(trie)) if trie else re.compile(r"(?!x)x")


def p_doc(p):
    return p.name.split(".")[0]


def raw_files(root, m):
    return [root / f["path"] for f in m["files"] if f["path"].startswith(RAW_DIRS) and f["path"].endswith(".txt")]


def raw_index(root, m):
    out = {}
    for f in sorted(raw_files(root, m), key=lambda p: not p.name.endswith(".para.txt")):
        out.setdefault(p_doc(f), f)
    return out
