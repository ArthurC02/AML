SITE = 'https://news.example.test'
NAME, HANS, GIVEN, SUR, PGIVEN, PSUR, SEX = '張文華', '张文华', 'Wen-hua', 'Chang', 'Wenhua', 'Zhang', '男'
ROM = f'{SUR} {GIVEN}'.upper()
Y, MO, DY = 1975, 8, 14
DOB, ADDR = f'{Y}/{MO}/{DY}', '臺北市中正區範例路50號'
FAR = Y + 20
MALE, OTHERSEX = 'Male', 'Female'


def age(year, on):
    y, m, d = map(int, on.split('-'))
    return y - year - ((m, d) < (MO, DY))


ROC = lambda y: f'民國{y - 1911}年'


def nid(prefix, body):
    n = 'ABCDEFGHJKLMNPQRSTUVXYWZIO'.index(prefix) + 10
    s = n // 10 + n % 10 * 9 + sum(int(d) * w for d, w in zip(body, range(8, 0, -1)))
    return prefix + body + str(-s % 10)


assert nid('A', '12345678') == 'A123456789'
SEXD = '1'
BODY = '12345678'
NID = nid('A', BODY)
OFF1 = BODY[:-1] + str((int(BODY[-1]) + 1) % 10)
OFF3 = SEXD + ''.join(str((int(c) + 5) % 10) for c in BODY[1:])
OFFX = BODY[:-3] + ''.join(str((int(c) + 5) % 10) for c in BODY[-3:])
OTHERCHAR = NAME[:2] + '驊'


def customer(name=NAME, rom=ROM, nid=NID, dob=DOB, sex=SEX, kind='個人', tax=None, addr=ADDR, doc='身分證統一編號', issue='-', job='服務業(7)', nat='Taiwan'):
    return {
        '客戶-背景資料.txt': f'基本資料\n客戶號碼\nC1234567\n性別\n{sex}\n稅號/統一編號\n{tax or "-"}\n客戶名稱\n{rom}\n出生日期\n{dob}\n證件種類\n{doc}\n國籍 1\n{nat}\n發照地\n{issue}\n'
                      f'本地名稱\n{name}\n證件號碼\n{nid}\n國籍 2\n-\n詳細資料\n客戶類型\n{kind}\n職業\n{job}\n',
        '客戶-聯絡資料.txt': f'永久地址(國家)\n地址\n{addr}\n國家\n{nat}\n'}


def table(name, rows):
    return ('編號\t被偵測到的名字\t資料類別\t關聯方參考號碼\t資料來源\t是否符合名單？\n' + f'1\t{name}\t客戶\t-\t客戶名稱\t-\n\n疑似符合的名單資料\n'
            '編號\t姓名/名稱\t相似度分數\tSDN禁制類別\t名單資料編號\t是否符合名單？\t理由\tIs RCA?\tName Property\n全不符合\t全符合\tPEP\t黑名單\t負面新聞\n'
            + ''.join(f'{i + 1}\t{name}\t100\tDJ PRIMARY\t{p}\t-\t-\t-\t{rca}\t{pep}\t{black}\t{adverse}\n' for i, (p, (rca, pep, black, adverse)) in enumerate(rows)))


FRAUD = 'Special Interest Person (SIP)\tFraud'


def profile(pid, names=(NAME,), roman=(GIVEN, SUR), sex=MALE, dobs=(), ids=(), nat='Taiwan', addr=None, cats=(FRAUD,), official=(), roles=(), urls=(), death=None, dead=False, record='Person', extra=''):
    t = f'Profile_ID:\t{pid}\n記錄類型:\t{record}\n' + (f'性別:\t{sex}\n' if sex else '') + (f'已故?:\t{dead}\n' if record == 'Person' else '') + '狀態:\tActive\n主要名稱:\n編號\t名字\t姓\n'
    t += (f'1\t{roman[0]}\t{roman[1]}\n' if roman else '') + ''.join(f'OSN\t{n}\n' for n in names)
    if nat: t += f'國家資料:\n編號\t類型\t國家\n1\tCitizenship\t{nat}\n'
    if addr: t += f'地址:\n編號\t地址\t城市\t國家\n1\t{addr}\t-\tTaiwan\n'
    dates = [('Date of Birth', d) for d in dobs] + ([('Date of Death', death)] if death else [])
    if dates: t += '日期:\n編號\t類型\t日期\n' + ''.join(f'{i + 1}\t{k}\t{d}\n' for i, (k, d) in enumerate(dates))
    if ids: t += '身分證明:\n編號\t類型\t號碼\t國家\n' + ''.join(f'{i + 1}\t{k}\t{n}\t{c}\n' for i, (k, n, c) in enumerate(ids))
    if roles: t += '職位:\n編號\t職位\t組織\t起始日期\t結束日期\n' + ''.join(f'{i + 1}\t{r}\n' for i, r in enumerate(roles))
    if cats: t += '類別:\n編號\t描述1\t描述2\n' + ''.join(f'{i + 1}\t{c}\n' for i, c in enumerate(cats))
    if official: t += '名單資訊:\n機關\t名單\t狀態\t決定日期\t罪名\n' + ''.join(o + '\n' for o in official)
    if urls: t += '來源:\n編號\t來源\t擷取日期\n' + ''.join(f'{i + 1}\tSample Daily, 12-Mar-2026, ({u})\t2026/3/13\n' for i, u in enumerate(urls))
    return t + extra


NOFLAG = ('', '', '', '')
S = []


def article(title, day, *paras):
    meta = f"<meta property='article:published_time' content='{day}T08:00:00+08:00'>" if day else ''
    return {'body': f'<html><head><title>{title}</title>{meta}</head><body><article><h1>{title}</h1>' + ''.join(f'<p>{p}</p>' for p in paras) + '</article></body></html>'}


def oracle(marker, persons, category='CRIME', facts=None, parties=None):
    return {'marker': marker, 'category': category, 'persons': {n: {'stage': s, 'quote': q} for n, (s, q) in persons.items()},
            'parties': parties if parties is not None else [{'name': n, 'kind': 'PERSON'} for n in persons], 'facts': facts or {'method': [], 'place': [], 'date': []}}


def add(axis, leaf, truth, expect, cust=None, profiles=None, flags=None, **more):
    """profiles: list of dict(profile kwargs) ; expect: list aligned with profiles, then extra dicts for page persons"""
    n = len(S) + 1
    sid = f'S{n:03d}'
    cust = cust or {}
    name = cust.get('name', NAME)
    files = customer(**cust)
    pages, ids = {}, []
    for i, p in enumerate(profiles or []):
        pid = f'71{n:04d}{i + 1:02d}'
        ids.append(pid)
        files[f'名單資料_{pid}.txt'] = profile(pid, **p).replace('{S}', f'{SITE}/{sid}')
    files['案件資訊.txt'] = table(name, [(pid, (flags or {}).get(i, NOFLAG)) for i, pid in enumerate(ids)])
    fix = lambda u: u.replace('{S}', f'{SITE}/{sid}')
    s = {'id': sid, 'axis': axis, 'leaf': leaf, 'truth': truth, 'expect': [dict(e, key=f'DJ:{ids[i]}' if i < len(ids) else 'other') for i, e in enumerate(expect)], 'files': files}
    if 'pages' in more: s['pages'] = {fix(u): p for u, p in more.pop('pages').items()}
    for k in ('pageUrls', 'search'):
        if k in more: s[k] = [fix(u) for u in more.pop(k)]
    s.update(more)
    S.append(s)


NEWS = f'〔記者陳小華／臺北報導〕臺北地檢署偵辦投資詐欺案，今天偵查終結，依詐欺罪嫌起訴主嫌{NAME}。'
NEWS_O = oracle('臺北地檢署偵辦投資詐欺案', {NAME: ('INDICTED', f'依詐欺罪嫌起訴主嫌{NAME}')})
M, N, R, P = 'MATCH', 'NO_MATCH', 'REVIEW', 'PROBABLE_MATCH'
e = lambda identity, pair, **k: dict(identity=identity, pair=pair, **k)
hit, no, rev = e(M, 'HIT'), e(N, 'NO_HIT'), e(R, 'REVIEW')
ID = [('National ID', NID, 'Taiwan')]
RARE = dict(name='褚璟堯', rom='CHU CHING-YAO')
RAREP = dict(names=('褚璟堯',), roman=('Ching-yao', 'Chu'))
