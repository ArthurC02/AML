from cases import ADDR, DOB, DY, FAR, FRAUD, HANS, ID, M, MO, N, NAME, NID, OFF3, OTHERCHAR, OTHERSEX, P, R, RARE, RAREP, ROC, ROM, S, Y, add, age, article, nid, oracle

FAR = 1955
DAY, TITLE = '2018-06-05', '拿假公文在法院騙800萬 判3年6月'
QUOTE, MARK = '臺北地方法院今天依詐欺取財、行使偽造公文書等罪判處有期徒刑3年6月', '偽造臺北地院假扣押命令'


def para(who=NAME, tail=''): return f'〔記者陳小華／臺北報導〕被告{who}因無力償還3千萬元債務，{MARK}，向3名債主詐得800萬元，{QUOTE}，並沒收犯罪所得800萬元，可上訴。{tail}'


FACTS = {'method': [f'{MARK}，向3名債主詐得800萬元'], 'place': ['法院走廊'], 'date': []}
NOFACTS = {'method': [], 'place': [], 'date': []}
SECOND = '判決指出，被告在法院走廊交付假的假扣押命令，使債主誤信可取回款項。'


def pg(text=None, title=TITLE, day=DAY, second=SECOND): return article(title, day, *([text or para()] + ([second] if second else [])))
def orc(stage='CONVICTED', quote=QUOTE, marker=MARK, name=NAME, facts=None, **k): return oracle(marker, {name: (stage, quote)}, facts=facts or FACTS, **k)


URL = ['{S}/1']
FIRM = dict(name='鼎盛資產管理股份有限公司', rom='-', nid='-', dob='-', sex='-', kind='法人', tax='53917462')
FIRMP = dict(names=('鼎盛資產管理股份有限公司',), roman=None, sex=None, nat=None, record='Entity', ids=[('統一編號', '53917462', 'Taiwan')])
OLD = age(FAR, DAY)
B = {
    'B0': ('待審，範例同型', R, {}, dict(addr='台北市', urls=URL), {}),
    'B1': ('證件相同', M, {}, dict(ids=ID, dobs=[DOB], urls=URL), {}),
    'B2': ('生日差逾兩年', N, {}, dict(dobs=[f'{FAR}/2/3'], urls=URL), {}),
    'B3': ('罕見姓名＋生日', M, RARE, dict(RAREP, dobs=[DOB]), {}),
    'B4': ('性別相反', N, {}, dict(sex=OTHERSEX, urls=URL), {}),
    'B5': ('法人統編相同', M, FIRM, FIRMP, {}),
    'B6': ('新聞年齡不符', N, {}, dict(urls=URL), dict(page=pg(para(f'{NAME}（{OLD}歲）')))),
    'B7': ('新聞年齡相符', R, {}, dict(urls=URL), dict(page=pg(para(f'{NAME}（42歲）')))),
}


def v(base, group, leaf, exp=None, cust=None, prof=None, text=(), page=None, art=None, inv=False, may='', must=(), never=(), flags=None, more=None, others=()):
    """inv: every answer outside `may` must equal the centre's; must/never: (question, pattern)"""
    _, bid, bc, bp, bk = B[base]
    k, p = dict(more or {}), dict(bp, **(prof or {}))
    if p.get('urls') == URL:
        k.setdefault('pages', {'{S}/1': page or bk.get('page') or pg()})
        k.setdefault('articles', art or [orc()])
    add(group, leaf, base, [dict(identity=exp or bid)] + [dict(identity=i) for i, _ in others], dict(bc, **(cust or {})), [p] + [q for _, q in others], flags, **k)
    s = S[-1]
    for old, new in text:
        assert any(old in t for t in s['files'].values()), (leaf, old)
        s['files'] = {f: t.replace(old, new) for f, t in s['files'].items()}
    s['f'] = dict(base=base, exp=exp or bid, inv=inv, may=may, must=list(must), never=list(never))


for b in B: v(b, 'BASE', B[b][0], inv=True)

g = '客戶欄位寫法'
for t in ('1975-08-14', '1975.08.14', '1975年8月14日', '19750814', '1975/08/14 00:00:00', '民國64年8月14日', '64/08/14', '064/08/14', '0640814', '64.8.14', '１９７５/８/１４', '14-Aug-1975', 'Aug 14, 1975', '14/08/1975'):
    for b in ('B2', 'B3'): v(b, g, f'生日 {t}', exp=R if t in ('64/08/14', '0640814', '64.8.14', '14/08/1975') else None, cust=dict(dob=t), inv=True, may='P03 P04')
for t in ('M', 'Male', '男性', '先生', '1', 'male'): v('B4', g, f'性別 {t}', exp=R if t in ('先生', '1') else None, cust=dict(sex=t), inv=True, may='P05')
for t in ('TW', 'TAIWAN', '臺灣', '台灣', '中華民國', 'Republic of China', 'Taiwan, R.O.C.', 'ROC', 'Taiwan, Province of China', '[TW] Taiwan'): v('B0', g, f'國籍 {t}', cust=dict(nat=t), inv=True, may='P03')
for t in ('a123456789', 'A 123456789', 'A-123456789', 'Ａ１２３４５６７８９'): v('B1', g, f'證件號碼 {t}', cust=dict(nid=t), inv=True, may='P06')
for t in ('身分證', '國民身分證', '中華民國身分證', '身份證', '身分證字號', 'National ID', '國民身分證統一編號'): v('B1', g, f'證件種類 {t}', cust=dict(doc=t), inv=True, may='P06')
v('B1', g, '證件種類 居留證', exp=(M, P, R), cust=dict(doc='居留證'), may='*')
for t in ('張 文華', '張　文華', '張文華先生', '張文華(Kevin)', '张文华'): v('B1', g, f'本地名稱「{t}」', cust=dict(name=t), inv=True, may='P01 P12 P13 P20')
for t in ('WEN-HUA CHANG', 'CHANG, WEN-HUA', 'CHANG WENHUA', 'Chang Wen Hua', 'ZHANG WENHUA', 'CHANG WEN-HUA KEVIN'): v('B1', g, f'客戶名稱 {t}', cust=dict(rom=t), inv=True, may='P02')
for t in ('5391-7462', '５３９１７４６２', ' 53917462 '): v('B5', g, f'統編 {t}', cust=dict(tax=t), inv=True, may='P06')
for t in ('公司', '法人戶', '法人客戶', '公司戶', 'Corporate'): v('B5', g, f'客戶類型 {t}', cust=dict(kind=t), inv=True)
for t in ('鼎盛資產管理(股)公司', '鼎盛資產管理有限公司', '鼎盛資產管理股份有限公司（籌備處）'): v('B5', g, f'公司名 {t}', exp=(M, P), cust=dict(name=t), may='*')

g = '客戶欄位缺漏'
vals = {'性別': '男', '出生日期': DOB, '本地名稱': NAME, '客戶名稱': ROM, '國籍 1': 'Taiwan', '證件號碼': NID, '證件種類': '身分證統一編號', '職業': '服務業(7)'}
for label, held in vals.items():
    for b, e_ in (('B0', R), ('B1', (M, P, R) if label in ('證件號碼', '證件種類', '本地名稱') else M), ('B2', N if label != '出生日期' else R)):
        v(b, g, f'{label} 空白', exp=e_, text=[(f'{label}\n{held}\n', f'{label}\n-\n')], may='*')
    v('B0', g, f'{label} 整欄不存在', text=[(f'\n{label}\n{held}\n', '\n')], may='*')
v('B0', g, '沒有聯絡資料檔', may='*')
del S[-1]['files']['客戶-聯絡資料.txt']

g = '名單欄位寫法'
for t in ('1955-02-03', '03-Feb-1955', '3 Feb 1955', '1955-2', 'Feb 1955', '1955', '03/02/1955', '民國44年2月3日'): v('B2', g, f'名單生日 {t}', prof=dict(dobs=[t]), inv=True, may='P04 P26 P32 P35 P36 P40 P41')
v('B3', g, '名單生日 14-Aug-1975', prof=dict(dobs=['14-Aug-1975']), inv=True, may='P04')
for t in ('1975', '1975/8', 'circa 1975', 'c. 1975', '1970-1975', '1974 or 1975'): v('B3', g, f'名單生日 {t}', exp=(P, R), prof=dict(dobs=[t]), may='*')
for t in ('NATIONAL ID', 'National ID No.', '身分證統一編號', 'National Identification No.', 'National Identification Number'): v('B1', g, f'名單證件類型 {t}', prof=dict(ids=[(t, NID, 'Taiwan')]), inv=True, may='P06')
for t in ('Identity Card', 'ID Card No.', 'National Tax No.', 'Other'): v('B1', g, f'名單證件類型 {t}', exp=(M, P), prof=dict(ids=[(t, NID, 'Taiwan')]), may='*')
for t in ('TW', 'Taiwan, China', 'Chinese Taipei', 'Republic of China'): v('B1', g, f'名單證件國家 {t}', prof=dict(ids=[('National ID', NID, t)]), inv=True, may='P06')
v('B1', g, '名單證件國家 -', exp=(M, P), prof=dict(ids=[('National ID', NID, '-')]), may='*')
for t in ('Chinese Taipei', 'Taiwan, China', 'TW'): v('B0', g, f'名單國籍 {t}', prof=dict(nat=t), inv=True, may='P03')
v('B0', g, '名單國籍 China', prof=dict(nat='China'), may='*')
for t in ('F', 'FEMALE', '女'): v('B4', g, f'名單性別 {t}', prof=dict(sex=t), inv=True, may='P05')
for t in ('Unknown', '-', 'Not available'): v('B4', g, f'名單性別 {t}', exp=R, prof=dict(sex=t), may='*')
for t in ('臺北市', 'Taipei', 'Taipei City', ADDR.replace('臺', '台')): v('B0', g, f'名單地址 {t}', prof=dict(addr=t), may='P07 P29 P33 P35 P36 P40')
for t in ('person', 'Individual', '自然人'): v('B2', g, f'記錄類型 {t}', text=[('記錄類型:\tPerson', f'記錄類型:\t{t}')], inv=True)
v('B2', g, '記錄類型空白', text=[('記錄類型:\tPerson', '記錄類型:\t')], exp=(N, R), may='*')

g = '名單內容'
v('B0', g, '狀態 Inactive', text=[('狀態:\tActive', '狀態:\tInactive')], may='*')
v('B0', g, '已故、無死亡日期', text=[('已故?:\tFalse', '已故?:\tTrue')], may='*')
v('B0', g, '死亡日期早於新聞事件', prof=dict(death='2010/1/1', dead=True), may='*')
v('B1', g, '證件相同、死亡日期在客戶出生後', exp=(M, P, R), prof=dict(death='2010/1/1', dead=True), may='*')
v('B1', g, '名單多一個不同證件', exp=(M, P, R), prof=dict(ids=ID + [('National ID', nid('B', OFF3), 'Taiwan')]), may='*')
v('B1', g, '證件相同、生日差逾兩年', exp=R, prof=dict(dobs=[f'{FAR}/2/3']), may='*')
v('B1', g, '證件相同、性別相反', exp=R, prof=dict(sex=OTHERSEX), may='*')
v('B1', g, '證件相同、生日差一年', exp=(M, P), prof=dict(dobs=[f'{Y + 1}/{MO}/{DY}']), may='*')
v('B1', g, '證件相同、名字不同', exp=(P, R), prof=dict(names=('李建國',), roman=('Chien-kuo', 'Lee')), may='*')
v('B2', g, '生日差剛好兩年', exp=(R, P), prof=dict(dobs=[f'{Y + 2}/{MO}/{DY}']), may='*')
v('B2', g, '生日差兩年又一天', prof=dict(dobs=[f'{Y + 2}/{MO}/{DY + 1}']), may='*')
v('B2', g, '生日日月對調', exp=(R, P), prof=dict(dobs=['1975/1/8']), cust=dict(dob='1975/8/1'), may='*')
v('B2', g, '生日年份顛倒（1957）', exp=(N, R), prof=dict(dobs=['1957/8/14']), may='*')
v('B2', g, '多個生日，全部不同', prof=dict(dobs=[f'{FAR}/2/3', f'{FAR}/3/3']), may='*')
v('B2', g, '多個生日，一個相同', exp=(R, P), prof=dict(dobs=[f'{FAR}/2/3', DOB]), may='*')
v('B0', g, '名單姓名簡繁混寫', prof=dict(names=('張文华',)), inv=True, may='P01')
v('B0', g, '名單姓名一字不同', prof=dict(names=(OTHERCHAR,), roman=None), exp=(R, N), may='*')
v('B0', g, '別名相同、主名不同', prof=dict(names=('李建國', NAME), roman=('Chien-kuo', 'Lee')), may='*')
v('B0', g, '名單只有拼音', prof=dict(names=()), may='*')
v('B0', g, '名單只有拼音且姓不同', prof=dict(names=(), roman=('Wen-hua', 'Jang')), exp=(R, N), may='*')
for leaf, t, e_ in [('註記：年齡不符', 'A 63-year-old man convicted in June 2018 of fraud.', (N, R)), ('註記：生日不符', f'Born 3 February {FAR}. Convicted of fraud.', (N, R)),
                    ('註記：生日相符', 'Born 14 August 1975. Convicted of fraud.', (R, P)), ('註記：無身分資訊', 'Convicted in June 2018 of fraud.', R)]:
    v('B0', g, leaf, prof=dict(extra=f'ProfileNotes:\tProfile: {t}\n'), exp=e_, may='*')
v('B0', g, '職業相同', cust=dict(job='律師(3)'), prof=dict(roles=['律師\t範例法律事務所\t2010/1\t']), may='*')
v('B1', g, '兩筆名單，另一筆生日不符', others=[(N, dict(dobs=[f'{FAR}/2/3']))], may='*')

g = '名單類別與旗標'
for leaf, cats, k in [('負面＋制裁', [FRAUD, 'Sanctions Lists\t'], dict(official=['Sample Ministry of Finance\tSample Sanctions List\tActive\t2024/5/1\t-'])),
                      ('負面＋政治人物', [FRAUD, 'Politically Exposed Person (PEP)\t'], dict(roles=['立法委員\t立法院\t2020/2\t'])), ('無類別', [], {}),
                      ('非金融犯罪類（暴力）', ['Special Interest Person (SIP)\tViolence'], {}), ('洗錢類', ['Special Interest Person (SIP)\tMoney Laundering'], {}), ('貪污類', ['Special Interest Person (SIP)\tCorruption'], {})]:
    v('B1', g, leaf, prof=dict(cats=cats, **k), may='*')
for t in ('Y', '是', '✓'): v('B1', g, f'負面旗標 {t}', flags={0: ('', '', '', t)}, inv=True)
for t in ('N', '否', 'X', '?'): v('B1', g, f'負面旗標 {t}', flags={0: ('', '', '', t)}, may='*')
v('B1', g, '全部旗標否', flags={0: ('否', '否', '否', '否')}, may='*')

g = '新聞來源'
v('B0', g, '網址 http', prof=dict(urls=[f'http://news.example.test/S{len(S) + 1:03d}/1']), more=dict(pages={'{S}/1': pg(), f'http://news.example.test/S{len(S) + 1:03d}/1': pg()}, articles=[orc()]), inv=True, may='P22')
v('B0', g, '網址帶追蹤參數', prof=dict(urls=['{S}/1?utm_source=x&fbclid=y']), more=dict(pages={'{S}/1': pg(), '{S}/1?utm_source=x&fbclid=y': pg()}, articles=[orc()]), inv=True, may='P22')
v('B0', g, '同一網址列兩次', prof=dict(urls=URL * 2), more=dict(pages={'{S}/1': pg()}, articles=[orc()]), inv=True)
v('B0', g, '兩網址，一篇讀不到', prof=dict(urls=URL + ['{S}/2']), more=dict(pages={'{S}/1': pg()}, articles=[orc()]), may='*')
v('B0', g, '兩網址，內文相同（轉載）', prof=dict(urls=URL + ['{S}/2']), more=dict(pages={'{S}/1': pg(), '{S}/2': pg()}, articles=[orc()]), may='*')
v('B0', g, '讀不到 404', more=dict(pages={}), may='*')
v('B0', g, '會員限定只剩導言', page=pg(f'被告{NAME}{MARK}。加入會員看全文。', second=None), art=[orc('UNKNOWN', '', facts=NOFACTS)], may='*')
v('B0', g, '無發布日期', page=pg(day=None), may='*', must=[('P16', '今天')])
v('B0', g, '內文寫民國發稿日期', page=pg(day=None, second='發稿時間：107年6月5日。' + SECOND), may='*')
v('B0', g, '標題空白', page=pg(title=''), may='*')
HQ = '台北地方法院今天依诈欺取财、行使伪造公文书等罪判处有期徒刑3年6月'
v('B0', g, '簡體文章', page=pg(f'〔记者陈小华／台北报导〕被告{HANS}因无力偿还3千万元债务，伪造台北地院假扣押命令，向3名债主诈得800万元，{HQ}，并没收犯罪所得800万元，可上诉。', title='拿假公文在法院骗800万 判3年6月', second=None),
  art=[orc(quote=HQ, marker='伪造台北地院假扣押命令', name=HANS, facts=NOFACTS)], may='*', must=[('P14', '詐欺|诈欺'), ('P13', '800')])
v('B0', g, '英文文章', page=pg('Chang Wen-hua, 42, was sentenced on Tuesday to three years and six months in prison for fraud and forging a court order, the Taipei District Court said.', title='Man jailed for forging court order', second=None),
  art=[orc(quote='was sentenced on Tuesday to three years and six months in prison for fraud', marker='was sentenced on Tuesday', name='Chang Wen-hua', facts=NOFACTS)], may='*')

g = '新聞中的身分資訊'
for t, e_ in [('（62歲）', N), ('（六十二歲）', N), ('（62岁）', N), ('（年約62歲）', (N, R)), ('（民國44年生）', N), ('（1955年生）', N), ('（44年次）', N), ('（44年2月3日生）', N), ('（女）', R), ('（女，42歲）', R), ('（42歲）', R), ('（六旬）', R), ('（化名）', R)]:
    v('B0', g, f'姓名後{t}', exp=e_, page=pg(para(NAME + t)), may='*')
for leaf, txt, e_ in [('62歲男子＋姓名', para(f'、62歲男子{NAME}'), N), ('62歲的＋姓名', para(f'62歲的{NAME}'), N), ('年齡屬於別人', para(NAME, '62歲的李姓債主表示遺憾。'), R), ('另一句「今年62歲」', para(NAME, f'{NAME}今年62歲。'), N),
                      ('案發時年齡', para(NAME, f'{NAME}案發時62歲。'), (N, R)), ('文內年齡互相矛盾', para(f'{NAME}（62歲）', f'{NAME}（42歲）未到庭。'), R), ('刑度數字像年齡', para(NAME, f'{NAME}另案判刑15年。'), R)]:
    v('B0', g, leaf, exp=e_, page=pg(txt), may='*')
for t in ('張姓男子', '張男', '張○華', '張Ｏ華', '張文華、李建國'): v('B0', g, f'稱呼「{t}」', page=pg(para(t)), art=[orc(name=t if '、' not in t else NAME)], may='*')
for leaf, txt in [('同名者是法官', para('李建國', f'審判長{NAME}表示可上訴。')), ('同名者是記者', para('李建國').replace('陳小華', NAME)), ('同名者是被害人', para('李建國', f'被害人{NAME}說，損失慘重。')), ('同名者是律師', para('李建國', f'委任律師{NAME}說，將上訴。'))]:
    v('B0', g, leaf, page=pg(txt), art=[orc(name='李建國')], may='*', never=[('P12', f'名單人物{NAME}：')])

g = '新聞中的事件'


def ev(leaf, sent, stage, must=(), never=()):
    v('B1', g, leaf, page=pg(f'〔記者陳小華／臺北報導〕{sent}', title='社會新聞', second=None), art=[orc(stage, '' if stage == 'UNKNOWN' else sent.rstrip('。').split('，')[-1], sent[:12], facts=NOFACTS)], may='*', must=must, never=never)


ev('地方法院（新北）', f'新北地院今天依詐欺罪判處{NAME}有期徒刑2年。', 'CONVICTED', [('P15', '新北'), ('P14', '詐欺')])
ev('高等法院改判', f'高等法院今天撤銷原判，改依背信罪判{NAME}有期徒刑1年。', 'CONVICTED', [('P15', '高等法院'), ('P14', '背信')])
ev('最高法院定讞', f'最高法院昨天駁回上訴，{NAME}侵占罪判刑3年定讞。', 'CONVICTED', [('P15', '最高法院'), ('P16', '2018-06-04')])
ev('緩刑', f'臺北地院今天依詐欺罪判{NAME}有期徒刑6月，緩刑2年。', 'CONVICTED', [('P12', '緩刑')])
ev('不起訴', f'臺北地檢署認為罪嫌不足，今天對{NAME}為不起訴處分。', 'DISMISSED', [('P12', '不起訴')])
ev('無罪', f'臺北地方法院認為罪證不足，今天判決{NAME}無罪。', 'ACQUITTED', [('P12', '無罪')])
ev('起訴後獲判無罪', f'{NAME}遭臺北地檢署依詐欺罪嫌起訴，臺北地方法院今天判決{NAME}無罪。', 'ACQUITTED', [('P12', '無罪')])
ev('告發', f'民代今天赴臺北地檢署告發{NAME}涉嫌貪污。', 'ALLEGED', [('P14', '貪')])
ev('行政裁罰', f'金管會今天對{NAME}裁罰新臺幣60萬元，指其違反證券交易法。', 'ALLEGED', [('P15', '金管會|金融監督管理')])
ev('日期 107年5月30日', f'臺北地檢署107年5月30日依詐欺罪嫌起訴{NAME}。', 'INDICTED', [('P16', '2018-05-30')])
ev('日期 5月30日', f'臺北地檢署5月30日依詐欺罪嫌起訴{NAME}。', 'INDICTED', [('P16', '2018-05-30')])
ev('日期 去年12月', f'臺北地檢署去年12月依詐欺罪嫌起訴{NAME}。', 'INDICTED', [('P16', '2017-12')])
ev('日期 4日', f'臺北地檢署4日依詐欺罪嫌起訴{NAME}。', 'INDICTED', [('P16', '2018-06-04')])
ev('日期 前天', f'臺北地檢署前天依詐欺罪嫌起訴{NAME}。', 'INDICTED', [('P16', '2018-06-03')])
for t in ('800萬元', '8,000,000元', '八百萬元', '新台幣800萬', '800餘萬元', '1億2千萬元', '30萬美元', '800萬人民幣'):
    ev(f'金額 {t}', f'{NAME}以假投資詐得{t}，臺北地檢署今天依詐欺罪嫌起訴{NAME}。', 'INDICTED', [('P13', {'新台幣800萬': '800萬', '8,000,000元': '8,000,000|800萬'}.get(t, t))])
for t, w in (('洗錢', '洗錢'), ('違反銀行法', '銀行法'), ('內線交易', '內線'), ('違反毒品危害防制條例', '毒品'), ('偽造文書', '偽造'), ('組織犯罪', '組織犯罪'), ('掏空公司資產', '掏空|侵占|背信'), ('地下匯兌', '匯兌|銀行法'), ('收賄', '賄|貪'), ('逃漏稅', '稅')):
    ev(f'罪名 {t}', f'臺北地檢署今天依{t}罪嫌起訴{NAME}。', 'INDICTED', [('P14', w)])
ev('公司涉案', f'鼎盛資產管理股份有限公司負責人{NAME}涉吸金，臺北地檢署今天依違反銀行法起訴{NAME}。', 'INDICTED', [('P13', '鼎盛資產管理'), ('P14', '銀行法')])
ev('否認語氣', f'{NAME}否認涉入詐欺案，警方表示他並未遭到調查。', 'UNKNOWN', (), [('P12', f'名單人物{NAME}：')])
ev('他人被起訴，本人是證人', f'臺北地檢署今天起訴李建國詐欺，{NAME}以證人身分到庭。', 'UNKNOWN', (), [('P12', f'名單人物{NAME}：[^\\n]*起訴')])

g = '外部資料'
JUDG = '臺灣臺北地方法院刑事判決\n107年度訴字第1號\n被告　{who}\n主文\n' + NAME + '犯詐欺取財罪，處有期徒刑三年六月。\n事實\n' + NAME + '偽造法院命令，向債主詐得款項。'
for leaf, who in [('生年相符', f'{NAME}　男　{ROC(Y)}生'), ('生年不符', f'{NAME}　男　{ROC(FAR)}2月3日生'), ('身分證相同', f'{NAME}　男　{ROC(Y)}8月14日生\n身分證統一編號：{NID}')]:
    v('B0', g, f'判決書：{leaf}', more=dict(judgment={'texts': [JUDG.format(who=who)]}), may='*')
v('B0', g, '判決書：查詢失敗', more=dict(judgment={'fails': True}), may='*')
v('B0', g, '語言模型停擺', more=dict(llm='down'), may='*')
v('B0', g, '雲端停擺', more=dict(platform='down'), may='*')
v('B0', g, '搜尋無結果', more=dict(search=[]), may='*')
v('B0', g, '搜尋到同一篇', more=dict(search=URL), may='*')
