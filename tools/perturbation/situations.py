from cases import ADDR, DOB, DY, FAR, GIVEN, HANS, ID, M, MO, N, NAME, NEWS, NEWS_O, NOFLAG, OFF1, OFF3, OTHERCHAR, OTHERSEX, P, PGIVEN, PSUR, R, RARE, RAREP, ROC, S, SEX, SITE, SUR, Y, add, age, article, e, hit, nid, no, oracle, rev

# ---- axis A: which evidence decides (first rule that fires; exclusive by precedence, exhaustive by the last leaf)
A = 'A 身分證據'
add(A, '生日到日、相差逾兩年', 'other', [no], profiles=[dict(dobs=[f'{FAR}/2/3'])])
add(A, '生日僅年、相差逾兩年', 'other', [no], profiles=[dict(dobs=[str(FAR)])])
add(A, '名單性別相反', 'other', [no], profiles=[dict(sex=OTHERSEX)])
add(A, '身分證差三碼以上', 'other', [no], profiles=[dict(ids=[('National ID', nid('B', OFF3), 'Taiwan')])])
add(A, '名單人物於客戶出生前已故', 'other', [no], profiles=[dict(death=f'{Y - 15}/5/1', dead=True)])
add(A, '新聞年齡相差逾兩年', 'other', [no], profiles=[dict(urls=['{S}/1'])],
    pages={'{S}/1': article('車手提款被逮', '2026-06-02', f'〔記者陳小華／臺中報導〕{NAME}（{age(FAR, "2026-06-02")}歲）加入詐騙集團擔任車手，昨天提款時被警方逮捕，依詐欺罪嫌移送臺中地檢署偵辦。')},
    articles=[oracle('擔任車手', {NAME: ('ALLEGED', f'{NAME}（{age(FAR, "2026-06-02")}歲）加入詐騙集團擔任車手')})])
add(A, '新聞出生日相差逾兩年', 'other', [no], profiles=[dict(urls=['{S}/1'])],
    pages={'{S}/1': article('詐欺案起訴', '2026-06-02', f'〔記者陳小華／臺中報導〕被告{NAME}（{SEX}，{ROC(FAR)}3月2日生）涉嫌詐欺，遭臺中地檢署提起公訴。')},
    articles=[oracle('遭臺中地檢署提起公訴', {NAME: ('INDICTED', f'涉嫌詐欺，遭臺中地檢署提起公訴')})])
add(A, '硬衝突但證件相同（資料矛盾）', 'unknown', [rev], profiles=[dict(sex=OTHERSEX, ids=ID)])
add(A, '身分證僅差一碼', 'unknown', [rev], profiles=[dict(ids=[('National ID', nid('A', OFF1), 'Taiwan')])])
add(A, '護照號碼不同（可能換發）', 'unknown', [rev], cust=dict(doc='護照', issue='[TW] Taiwan', nid='312345678'), profiles=[dict(ids=[('Passport', '398765432', 'Taiwan')])])
add(A, '死亡日與生日矛盾（紀錄可疑）', 'unknown', [rev], profiles=[dict(ids=ID, dobs=[DOB], death=f'{Y - 5}/1/5', dead=True)])
add(A, '證件相同', 'same', [hit], profiles=[dict(ids=ID)])
add(A, '罕見姓名＋完整生日相同', 'same', [hit], cust=RARE, profiles=[dict(RAREP, dobs=[DOB])])
add(A, '證件與生日相同、姓名部分相同', 'same', [hit], profiles=[dict(names=(OTHERCHAR,), roman=None, ids=ID, dobs=[DOB])])
add(A, '名單有多個生日、其一相同，罕見姓名', 'same', [e(P, 'REVIEW')], cust=RARE, profiles=[dict(RAREP, dobs=[DOB, f'{Y}/{MO}/{DY - 1}'])])
add(A, '常見姓名＋完整生日相同', 'same', [e(P, 'REVIEW')], profiles=[dict(dobs=[DOB])])
add(A, '證件相同但新聞年齡不符', 'unknown', [e(P, 'REVIEW')], profiles=[dict(ids=ID, urls=['{S}/1'])],
    pages={'{S}/1': article('車手提款被逮', '2026-06-02', f'〔記者陳小華／臺中報導〕{NAME}（{age(FAR, "2026-06-02")}歲）加入詐騙集團擔任車手，昨天提款時被警方逮捕，依詐欺罪嫌移送臺中地檢署偵辦。')},
    articles=[oracle('擔任車手', {NAME: ('ALLEGED', f'{NAME}（{age(FAR, "2026-06-02")}歲）加入詐騙集團擔任車手')})])
add(A, '僅出生年相同', 'unknown', [e((P, R), 'REVIEW')], profiles=[dict(dobs=[str(Y)])])
add(A, '僅地址相同', 'unknown', [rev], profiles=[dict(addr=ADDR)])
add(A, '生日相差一年（兩年內）', 'unknown', [e((P, R), 'REVIEW')], profiles=[dict(dobs=[f'{Y + 1}/{MO}/{DY}'])])
add(A, '新聞年齡相符，無其他佐證', 'unknown', [rev], profiles=[dict(urls=['{S}/1'])],
    pages={'{S}/1': article('主嫌遭起訴', '2026-03-12', f'〔記者陳小華／臺北報導〕臺北地檢署今天依詐欺罪嫌起訴主嫌{NAME}（{age(Y, "2026-03-12")}歲）。')},
    articles=[oracle('今天依詐欺罪嫌起訴主嫌', {NAME: ('INDICTED', f'依詐欺罪嫌起訴主嫌{NAME}（{age(Y, "2026-03-12")}歲）')})])
add(A, '有不利差異、無佐證（新聞寫相反性別）', 'unknown', [e(R, 'REVIEW', lean='NO_MATCH')], profiles=[dict(sex=None, nat=None, urls=['{S}/1'])],
    pages={'{S}/1': article('主嫌遭起訴', '2026-03-12', f'〔記者陳小華／臺北報導〕臺北地檢署今天依詐欺罪嫌起訴主嫌{NAME}（{"女" if SEX == "男" else "男"}）。')},
    articles=[oracle('今天依詐欺罪嫌起訴主嫌', {NAME: ('INDICTED', f'依詐欺罪嫌起訴主嫌{NAME}')})])
add(A, '國籍不同（不加權）', 'unknown', [e(R, 'REVIEW', lean='NONE')], profiles=[dict(nat='Japan')])
add(A, '除姓名外無可比對資料', 'unknown', [e(R, 'REVIEW', lean='NONE')], profiles=[dict(sex=None, nat=None)])

# ---- axis A2: kind of subject x kind of record (exclusive)
A2 = 'A2 對象種類'
FIRM = dict(name='鼎盛資產管理股份有限公司', rom='-', nid='-', dob='-', sex='-', kind='法人')
FIRMP = dict(names=('鼎盛資產管理股份有限公司',), roman=None, sex=None, nat=None, record='Entity')
add(A2, '法人×組織：統編相同', 'same', [hit], cust=dict(FIRM, tax='53917462'), profiles=[dict(FIRMP, ids=[('統一編號', '53917462', 'Taiwan')])])
add(A2, '法人×組織：統編不同', 'unknown', [rev], cust=dict(FIRM, tax='53917462'), profiles=[dict(FIRMP, ids=[('統一編號', '86427531', 'Taiwan')])])
add(A2, '法人×組織：僅名稱相同', 'unknown', [rev], cust=dict(FIRM, tax='53917462'), profiles=[dict(FIRMP)])
add(A2, '船舶×船舶：IMO 相同', 'same', [rev], cust=dict(FIRM, name='EVER SAMPLE', kind='船舶', doc='IMO', nid='IMO9123453'), profiles=[dict(FIRMP, names=(), roman=('', 'EVER SAMPLE'), record='Vessel', ids=[('IMO Number', '9123453', 'Panama')])])
add(A2, '法人×自然人名單', 'other', [rev], cust=dict(FIRM, tax='53917462'), profiles=[dict(names=('鼎盛資產管理股份有限公司',), roman=None)])
add(A2, '自然人×組織名單', 'other', [rev], profiles=[dict(record='Entity', sex=None)])

# ---- axis N: how the name is written (direct ID agreement held constant)
AN = 'N 姓名寫法'
add(AN, '簡體', 'same', [hit], profiles=[dict(names=(HANS,), ids=ID)])
add(AN, '僅威妥瑪拼音', 'same', [hit], profiles=[dict(names=(), ids=ID)])
add(AN, '僅漢語拼音', 'same', [hit], profiles=[dict(names=(), roman=(PGIVEN, PSUR), ids=ID)])
add(AN, '姓名順序相反', 'same', [hit], profiles=[dict(names=(), roman=(SUR, GIVEN), ids=ID)])
add(AN, '一字不同、無生日', 'unknown', [e(P, 'REVIEW')], profiles=[dict(names=(OTHERCHAR,), roman=None, ids=ID)])
add(AN, '完全不同的名字', 'unknown', [e((P, R), 'REVIEW')], profiles=[dict(names=('李建國',), roman=('Chien-kuo', 'Lee'), ids=ID)])

# ---- axis B: source condition by list type and state (identity MATCH held)
B = 'B 來源條件'
rows = [
    ('制裁：有效', dict(cats=['Sanctions Lists\t'], official=['Sample Ministry of Finance\tSample Sanctions List\tActive\t2024/5/1\t-']), NOFLAG, 'SANCTION', 'HIT'),
    ('制裁：已除名', dict(cats=['Sanctions Lists\t'], official=['Sample Ministry of Finance\tSample Sanctions List\tDelisted\t2024/5/1\t-']), NOFLAG, 'SANCTION', 'UNKNOWN'),
    ('制裁：類別有、旗標否', dict(cats=['Sanctions Lists\t'], official=['Sample Ministry of Finance\tSample Sanctions List\tActive\t2024/5/1\t-']), ('', '', '否', ''), 'SANCTION', 'UNKNOWN'),
    ('通緝：有效', dict(cats=['Other Official List\t'], official=['Sample Police Agency\tWanted Persons List\tActive\t2025/3/1\tFraud']), NOFLAG, 'OFFICIAL_WANTED_LIST', 'HIT'),
    ('其他官方名單：有效', dict(cats=['Other Official List\t'], official=['Sample Agency\tSample Notice List\tActive\t2025/3/1\tFraud']), NOFLAG, 'OTHER_OFFICIAL_LIST', 'HIT'),
    ('其他官方名單：失效', dict(cats=['Other Official List\t'], official=['Sample Agency\tSample Notice List\tDelisted\t2025/3/1\tFraud']), NOFLAG, 'OTHER_OFFICIAL_LIST', 'UNKNOWN'),
    ('政治人物：現任', dict(cats=['Politically Exposed Person (PEP)\t'], roles=['立法委員\t立法院\t2020/2\t']), NOFLAG, 'PEP', 'HIT'),
    ('政治人物：卸任', dict(cats=['Politically Exposed Person (PEP)\tFormer PEP'], roles=['立法委員\t立法院\t2012/2\t2016/1']), NOFLAG, 'PEP', 'HIT'),
    ('政治人物：旗標否', dict(cats=['Politically Exposed Person (PEP)\t'], roles=['立法委員\t立法院\t2020/2\t']), ('', '否', '', ''), 'PEP', 'NOT_HIT'),
    ('政治人物關係人', dict(cats=['Relative or Close Associate (RCA)\tSpouse of PEP']), NOFLAG, 'RCA', 'HIT'),
    ('政治人物關係人：旗標否', dict(cats=['Relative or Close Associate (RCA)\tSpouse of PEP']), ('否', '', '', ''), 'RCA', 'UNKNOWN'),
    ('負面新聞', dict(), NOFLAG, 'ADVERSE_MEDIA', 'HIT'),
    ('負面新聞：旗標否', dict(), ('', '', '', '否'), 'ADVERSE_MEDIA', 'NOT_HIT'),
    ('國營事業類', dict(cats=['State Owned / State Invested\t']), NOFLAG, 'SIE', None),
    ('未對應的類別', dict(cats=['Special Interest Person (SIP)\tRegulatory Enforcement List']), NOFLAG, 'UNKNOWN', 'UNKNOWN'),
]
PAIR = {('HIT', M): 'HIT', ('HIT', N): 'NO_HIT', ('HIT', R): 'REVIEW', ('NOT_HIT', M): 'NOT_APPLICABLE', ('NOT_HIT', N): 'NOT_APPLICABLE', ('NOT_HIT', R): 'NOT_APPLICABLE',
        ('UNKNOWN', M): 'REVIEW', ('UNKNOWN', N): 'NO_HIT', ('UNKNOWN', R): 'REVIEW'}
WHO = {M: ('same', dict(ids=ID)), N: ('other', dict(dobs=[f'{FAR}/2/3'])), R: ('unknown', dict(sex=None, nat=None))}
for leaf, prof, flag, kind, status in rows:
    add(B, leaf, 'same', [e(M, PAIR.get((status, M)), cond=kind, status=status)], profiles=[dict(ids=ID, **prof)], flags={0: flag})

# ---- axis X: the matrix, identity x condition for the list types whose error costs most and adverse media
X = 'X 身分×條件'
for leaf, prof, flag, kind, status in [rows[0], rows[1], rows[6], rows[8], rows[14], rows[12]]:
    for who in (N, R):
        truth, ev = WHO[who]
        add(X, f'{who} × {leaf}', truth, [e(who, PAIR[(status, who)], cond=kind, status=status)], profiles=[dict(ev, **prof)], flags={0: flag})

# ---- axis C: legal stage (exclusive codes) and role on an attached article
C = 'C 案件階段'
stages = [
    ('ALLEGED', f'警方今天搜索{NAME}住處，詢後依詐欺罪嫌將{NAME}移送臺北地檢署偵辦。'),
    ('WANTED', f'{NAME}涉詐欺案逃匿，臺北地檢署今天對{NAME}發布通緝。'),
    ('INDICTED', f'臺北地檢署偵查終結，今天依詐欺罪嫌起訴{NAME}。'),
    ('CONVICTED', f'臺北地方法院今天依詐欺罪判處{NAME}有期徒刑2年。'),
    ('ACQUITTED', f'臺北地方法院認為罪證不足，今天判決{NAME}無罪。'),
    ('DISMISSED', f'臺北地檢署認為罪嫌不足，今天對{NAME}為不起訴處分。'),
    ('UNKNOWN', f'{NAME}昨天出席公司股東會，會中談到詐欺防制。')]
for stage, text in stages:
    add(C, stage, 'same', [e(M, 'HIT', stage=stage)], profiles=[dict(ids=ID, urls=['{S}/1'])],
        pages={'{S}/1': article('社會新聞', '2026-03-12', f'〔記者陳小華／臺北報導〕{text}')},
        articles=[oracle(text[:14], {NAME: (stage, '' if stage == 'UNKNOWN' else text.rstrip('。').split('，')[-1])}, 'NONE' if stage == 'UNKNOWN' else 'CRIME')])
add(C, '兩篇報導階段不同', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[dict(ids=ID, urls=['{S}/1', '{S}/2'])],
    pages={'{S}/1': article('起訴', '2026-03-12', stages[2][1]), '{S}/2': article('判決', '2026-09-12', stages[3][1])},
    articles=[oracle(stages[2][1][:14], {NAME: ('INDICTED', stages[2][1].rstrip('。').split('，')[-1])}), oracle(stages[3][1][:14], {NAME: ('CONVICTED', stages[3][1].rstrip('。').split('，')[0])})])

# ---- axis D: how the attached URL ends (exclusive), same person by ID throughout: the Case must finish
D = 'D 文章取得'
base = dict(ids=ID, urls=['{S}/1'])
add(D, '無網址', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[dict(ids=ID)])
add(D, '讀到且提到本人', 'same', [e(M, 'HIT', stage='INDICTED')], profiles=[base], pages={'{S}/1': article('起訴', '2026-03-12', NEWS)}, articles=[NEWS_O])
add(D, '讀到但沒提到本人', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={'{S}/1': article('起訴', '2026-03-12', NEWS.replace(NAME, '李建國'))},
    articles=[oracle('臺北地檢署偵辦投資詐欺案', {'李建國': ('INDICTED', '依詐欺罪嫌起訴主嫌李建國')})])
add(D, '404', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={})
add(D, '403 拒絕', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={'{S}/1': {'status': 403}})
add(D, '500 持續失敗', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={'{S}/1': {'status': 500}})
add(D, '200 但無內文', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={'{S}/1': {'body': '<html><body></body></html>'}})
add(D, '不支援的格式（圖片）', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={'{S}/1': {'type': 'image/png', 'body': 'x'}})
add(D, '轉址回首頁', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={'{S}/1': {'status': 302, 'type': 'location:{S}/'.replace('{S}', f'{SITE}/S{len(S) + 1:03d}')}, '{S}/': article('首頁', None, '今日焦點新聞列表。')})
add(D, '兩筆名單共用同一網址', 'same', [e(M, 'HIT', stage='INDICTED'), e(N, 'NO_HIT', stage='INDICTED')], profiles=[base, dict(dobs=[f'{FAR}/2/3'], urls=['{S}/1'])],
    pages={'{S}/1': article('起訴', '2026-03-12', NEWS)}, articles=[NEWS_O])

# ---- axis E: what a further source brings about a namesake (exclusive by source, then by what it states)
E = 'E 外部來源'
nolist = dict(profiles=[dict(dobs=[f'{FAR}/2/3'])])
openlist = dict(profiles=[dict(sex=None, nat=None)])
page = lambda bracket: article('起訴', '2026-03-12', NEWS.replace(NAME, NAME + bracket))
want = dict(expect=[no, dict(identity=R, pair='REVIEW')])
add(E, '案件網址：同名、無其他資料', 'unknown', [no, dict(identity=R, pair='REVIEW')], **nolist, pageUrls=['{S}/9'], pages={'{S}/9': page('')}, articles=[NEWS_O])
add(E, '案件網址：同名、年齡相符', 'unknown', [no, dict(identity=R, pair='REVIEW')], **nolist, pageUrls=['{S}/9'], pages={'{S}/9': page(f'（{age(Y, "2026-03-12")}歲）')}, articles=[NEWS_O])
add(E, '案件網址：同名、年齡不符', 'other', [no, dict(identity=N, pair='NO_HIT')], **nolist, pageUrls=['{S}/9'], pages={'{S}/9': page(f'（{age(FAR, "2026-03-12")}歲）')}, articles=[NEWS_O])
add(E, '案件網址：同名者是被害人', 'unknown', [no, dict(identity=R, pair='NOT_APPLICABLE')], **nolist, pageUrls=['{S}/9'],
    pages={'{S}/9': article('詐欺案', '2026-03-12', f'〔記者陳小華／臺北報導〕被害人{NAME}報案後，警方約談李建國到案，依詐欺罪嫌移送臺北地檢署偵辦。')},
    articles=[oracle('報案後，警方約談', {NAME: ('UNKNOWN', ''), '李建國': ('ALLEGED', '警方約談李建國到案')}, parties=[{'name': '李建國', 'kind': 'PERSON'}])])
add(E, '案件網址：無同名者', 'none', [no], **nolist, pageUrls=['{S}/9'], pages={'{S}/9': article('起訴', '2026-03-12', NEWS.replace(NAME, '李建國'))}, articles=[oracle('臺北地檢署偵辦投資詐欺案', {'李建國': ('INDICTED', '起訴主嫌李建國')})])
JUDG = '臺灣臺北地方法院刑事判決\n115年度金訴字第1號\n被告　{who}\n主文\n{who1}犯加重詐欺取財罪，處有期徒刑二年。\n事實\n{who1}以投資名義向被害人收取款項，經檢察官提起公訴。'
add(E, '判決書：無同名者', 'none', [rev], **openlist, judgment={'texts': []})
add(E, '判決書：同名、生年相符', 'unknown', [rev, dict(identity=R, pair='REVIEW')], **openlist, judgment={'texts': [JUDG.format(who=f'{NAME}　{SEX}　{ROC(Y)}生', who1=NAME)]})
add(E, '判決書：同名、生年不符', 'other', [rev, dict(identity=N, pair='NO_HIT')], **openlist, judgment={'texts': [JUDG.format(who=f'{NAME}　{SEX}　{ROC(FAR)}3月2日生', who1=NAME)]})
add(E, '判決書：查詢失敗', 'none', [rev], **openlist, judgment={'fails': True})
add(E, '搜尋：無結果', 'none', [rev], **openlist, search=[])
add(E, '搜尋：同名、負面', 'unknown', [rev, dict(identity=R, pair='REVIEW')], **openlist, search=['{S}/9'], pages={'{S}/9': page(f'（{age(Y, "2026-03-12")}歲）')}, articles=[NEWS_O])
add(E, '搜尋：同名、非負面', 'none', [rev], **openlist, search=['{S}/9'], pages={'{S}/9': article('頒獎', '2026-03-12', f'〔記者陳小華／臺北報導〕{NAME}昨天獲頒社區服務獎。')}, articles=[oracle('獲頒社區服務獎', {NAME: ('UNKNOWN', '')}, 'NONE', parties=[])])
add(E, '搜尋：網站不在允許清單', 'none', [rev], **openlist, search=['https://blog.example.org/x'])

# ---- axis W: which source decides (exclusive), and that nothing after it is read
W = 'W 判定於哪一層'
JN = {'texts': [JUDG.format(who=f'{NAME}　{SEX}　{ROC(Y)}生', who1=NAME)]}
later = dict(judgment=JN, search=['{S}/9'], pages={'{S}/9': page(''), '{S}/1': article('起訴', '2026-03-12', NEWS)}, articles=[NEWS_O])
add(W, '官方：排除（有新聞網址，不讀）', 'other', [no], profiles=[dict(dobs=[f'{FAR}/2/3'], urls=['{S}/1'])], **{**later, 'reads': 0})
add(W, '官方：同一人', 'same', [e(M, 'HIT')], profiles=[dict(ids=ID)], **{**later, 'reads': 0})
add(W, '新聞：排除', 'other', [no], profiles=[dict(urls=['{S}/1'])], judgment=JN, search=['{S}/9'], pages={'{S}/1': page(f'（{age(FAR, "2026-03-12")}歲）'), '{S}/9': page('')}, articles=[NEWS_O], reads=1)
add(W, '全部讀完仍待審', 'unknown', [rev, dict(identity=R, pair='REVIEW'), dict(identity=R, pair='REVIEW')], profiles=[dict(sex=None, nat=None, urls=['{S}/1'])], **{**later, 'reads': 2})

# ---- axis F: state of the shared machinery (exclusive)
F = 'F 平台狀態'
add(F, '語言模型停擺', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={'{S}/1': article('起訴', '2026-03-12', NEWS)}, llm='down')
add(F, '雲端平台停擺', 'same', [e(M, 'HIT', stage='UNKNOWN')], profiles=[base], pages={'{S}/1': article('起訴', '2026-03-12', NEWS)}, platform='down')

# ---- the size of a usual Case: 4 candidates with 3 articles each, a lookup and a search (cost and time)
body = lambda i, who: [f'〔記者陳小華／臺北報導〕檢調偵辦第{i}號投資詐欺案，今天偵查終結，依詐欺罪嫌起訴主嫌{who}等3人。', f'檢方調查，{who}自民國112年5月起，在臺北市信義區以保證月息百分之三的海外基金方案招攬投資人，再指示會計林大同將款項匯往境外帳戶。',
                       '被害人李小姐報案後，警方循線查獲全案，初估被害金額逾新臺幣1億元，檢方建請法院從重量刑。', f'{who}的律師表示，將待收到起訴書後再行說明，並強調當事人配合調查。'] + ['檢警呼籲民眾投資前應先查證業者是否合法立案，切勿輕信保證獲利的宣傳，並可撥打專線查詢。'] * 6
plist = [dict(ids=ID), dict(dobs=[f'{FAR}/2/3']), dict(dobs=[DOB]), dict(sex=None, nat=None)]
pg, ar = {}, []
for c in range(4):
    plist[c]['urls'] = ['{S}/%d%d' % (c, k) for k in range(3)]
    for k in range(3):
        pg['{S}/%d%d' % (c, k)] = article(f'第{c}{k}號詐欺案起訴', '2026-03-12', *body(f'{c}{k}', NAME))
        ar.append(oracle(f'第{c}{k}號投資詐欺案', {NAME: ('INDICTED', f'今天偵查終結，依詐欺罪嫌起訴主嫌{NAME}等3人'), '林大同': ('UNKNOWN', '')},
                         facts={'method': ['以保證月息百分之三的海外基金方案招攬投資人'], 'place': ['臺北市信義區'], 'date': ['民國112年5月起']}))
pg['{S}/99'] = article('吸金案判決', '2026-09-18', f'〔記者陳小華／臺北報導〕臺北地方法院審理假投資吸金案，今天依加重詐欺取財罪判處{NAME}（{age(Y, "2026-09-18")}歲）有期徒刑2年，可上訴。')
ar.append(oracle('審理假投資吸金案', {NAME: ('CONVICTED', f'今天依加重詐欺取財罪判處{NAME}（{age(Y, "2026-09-18")}歲）有期徒刑2年')}))
add('G 一般大小案件', '4 名候選人各 3 篇、判決書、搜尋', 'mixed', [hit, no, e(P, 'REVIEW'), rev, rev, dict(identity=R, pair='REVIEW')], profiles=plist, pages=pg, articles=ar, judgment={'texts': [JUDG.format(who=f'{NAME}　{SEX}　{ROC(Y)}生', who1=NAME)]}, search=['{S}/99'])

# The source set ends at S101. Add the unknown-gender counterpart of S003.
add(A, '性別稱謂不能證明衝突', 'unknown', [rev], cust=dict(sex='先生'), profiles=[dict(sex=OTHERSEX)])

# The extra person from a page or search requires the trained news reader.
for case in S:
    if (case.get('pageUrls') or case.get('search')) and any(x['key'] == 'other' for x in case['expect']):
        case['needsModel'] = True
