# News events

Decided here: which steps of procedure the rules read in a news text, how certain each is, whose it is, what is known of a custody's state, and its date, amount and penalty.
Code: `Core/PublicTextReading/ProcedureEvents/` (`EventTriggers`, `NewsClause`, `EventOwners`, `OwnerForms`, `EventSlots`, the words `EventWords`), and in `Digest/` `SaidStep`, `SaidState`, `StateForms` (the closed forms of a state), `JudgmentOrder`.
Beside it: the digest that carries the events is [news digest](news-digest.md); the models' events are [news model reading](news-model-reading.md).

## Which steps

- The types are the codes of kind `NEWS_EVENT`, after the ACE / Rich ERE Justice events, narrowed to Taiwanese procedure. Indictment, dismissal, conviction and acquittal use the [stage's own patterns](legal-stage-reading.md).
- They are read clause by clause, outside quoted speech. A clause ends at a comma outside brackets, and at a 、 between two steps. A comma between digits (1,000萬元) ends none, here and in the stage rules.
- Boundaries: 刑事拘留 is an arrest, 拘留 alone is not (it can be administrative); 易科罰金 is no fine; 起訴書 is a document; 交保金 is a sum, while 交保金額 is part of a bail; 可上訴 and 得抗告 are no appeal, and 不得上訴 is a `NEGATED` one.
- **An everyday word that holds a keyword** is no event only where the characters around it cannot be the verb and its object (簡訊問候, 沒收到; the patterns of `EventTriggers`). Elsewhere it is read as the event, since a missed event costs more. Known limit: so are 房東收押金, 搜索引擎, 釋放善意 and 問卷調查.
- **Bail as a pretext** is no event: arranging it for somebody followed by 為由, 為名 or the like, or after a verb of lying (謊稱可代辦交保; `EventTriggers.BailAsPretext`). Those words are blanked as quoted speech is, so no step in them counts. Arranged without either sign (家屬為王大明辦理交保), or merely claimed (聲稱可代辦交保), it stays a bail.

## Certainty and source

- `NEGATED`: after a negation or denial (尚未被起訴, 無羈押必要), or a request the court refused (駁回, 未獲准, 無保請回), but not where the refusal is itself denied, asked about or hoped for (並未駁回, 盼法院駁回). An arrest or detention `STATED` by these words whose [state](#the-state-of-custody) is `REFUSED` (不批准逮捕) is `NEGATED` too, and an event apart from an arrest the same sentence tells.
- `HEDGED`: after a modal, plan, question or open possibility, under a condition, or where the step is denied, rumoured falsely or set for later (否認遭羈押, 警方否認王大明已獲釋, 獲釋的傳聞不實, 將於下週釋放; not 否認犯行已遭起訴). A clause opening with 若, 如果 or the like hedges itself and those after it in its sentence, until one opens with a contrast (但, 不過, 惟 …).
- `REQUESTED`: 聲請 near the keyword in its clause (for an arrest or detention, a request that [asks for that step](#the-state-of-custody)), unless one of the above applies or a grant follows the keyword (獲准, 准予), which gives `STATED`. 聲請簡易判決處刑 is an indictment and skips this check.
- **An acquittal asked for is not one given**: 請求撤銷原判，改判王大明無罪 is `REQUESTED` (`AskedToOverturn`).
- **A sentence proposed is not one passed.** A conviction right after 建議, 要求, 主張 or 訴請 (檢方建議法院判處…) is `REQUESTED` (請求 hedges it, as a modal), and right after 駁回 or 撤銷 (駁回檢方建議判處…, 撤銷原判處…) `NEGATED`, unless that is itself denied, hedged or only asked for. What the court adopts (依檢方建議判處…) is passed, what it does not (未採納檢方建議判處…) is not. A fine added to it (併科, 並處) is as certain as the sentence, unless it is imposed anew (改, 判) after one revoked, and `REQUESTED` after a clause that only asks for one (求刑, 求處, 建議處…).
- `STATED` otherwise. 涉嫌 hedges nothing: it is how every report names a charge.
- `source` is the nearest attribution cue before the keyword in its sentence, unless a contrast follows the cue. A defence cue counts only in its own clause, and not right after an authority that opens its clause (警方否認).
- Known limits:
  - Decision words are looked for without resolving what they govern. A grant before the keyword is not read, so 法院裁准檢方羈押聲請 is understated.
  - A decision on another step overstates: 檢方聲請羈押後法院另准予搜索 gives a `STATED` detention.
  - Repairing the scope of a grant or refusal was measured and lost more than it corrected.
  - A name that holds 可 before a keyword reads as a modal and gives `HEDGED`.

## Whose step it is

**Only a closed form gives an event a person; every other event has none.** Clauses get their person or a blank first, and only then are outcome and money read. A wrong person is worse than none, so most events of a long report have none.

The forms (`OwnerForms`):

1. The object after the verb, after any title: 起訴建商王大明等人. For a conviction the name, or the list, must be followed at once by the end of the clause or by its punishment or offence (`Sentenced`: 各, 應執行, 犯…罪, 有期徒刑, 3年 …), so that 判處王大明委任的律師有期徒刑 gives 王大明 nothing.
2. The subject of what a person undergoes: a name, anything but another person, then 遭, 被, 獲, 經, 接受, 涉嫌, 涉犯, 併科 or 並處; or a name right after 對, 將, 判處, 駁回 or a ruling's verb.
3. The subject of a step that is a state of the person (questioning, detention, bail, conviction, acquittal, fine, wanted notice, appeal): 王大明當庭以十萬元交保. For any other step the name may be who takes it, so form 2 is needed.
4. A clause without a subject: the person of the step before it in the sentence, else the only person named before it. None when a word of another case stands between (另案, 他案 …), when two are named, when somebody without a name stands between, when the step before was done to somebody the reader does not know, or when words stand in the subject's or object's place.
5. A sentence shared by a list (`Jointly`), which opens the sentence or follows clauses that name nobody: names, each with or without a title, joined by 、, 及, 與, 和, 以及 or 跟, perhaps 等N人, then at most one cause (因, 涉嫌, 犯 or 違反), then 都, 均 or 皆 right before the conviction, arrest or detention (without a cause between, 對 before the list or 兩人 after it will do), with at most the instance, 被 and the court between. A court, 檢察院 or 公安機關 may stand before the list (法院判決, 檢察院以涉嫌詐欺罪對), a ruling word after it (裁定). 二人均 or 二被告人均 holds when the number is not smaller than the list. Without a title the first person must be one the reader knows, unless the number or 對 is told. A word of two or three characters in a name's place, or 李姓經理, is taken for a person the reader does not know, and gets nothing: 董事長王大明，跟副總李小文因詐欺罪，都被重判七年有期徒刑 convicts both. Anything else between, or another case, and the form does not hold.
6. A name or list inside the ruling itself (`Ruled`): 改判王大明無罪, 諭知 or 宣告王大明無罪, 判王大明三年.

**A sentence ends before the next defendant** (`NewsText.NextDefendant`): 被告李小文犯詐欺罪，判處有期徒刑一年，被告王大明犯竊盜罪，判處有期徒刑兩年 is read as two sentences, so term, fine, offence and quote stay with their defendant. Only where the first one's term stands before, and nothing frames the whole sentence (a condition, a request, another case). Known limits: the court and the date of the first part are not carried over, and what is told of both at the end (均緩刑三年) is read with the last. 夫婦均 and the like count as two; a fine without a currency (罰金二萬) has its person and no amount.

Then:

- In a list every person who can be read gets the step, and a shared sum goes to none. A fine added to the sentence of several is each one's only where it says 各, 均 or 皆 (各併科罰金), else nobody's. Added to anything but a sentence (遭起訴，依法並處罰金) it is nobody's. A bare sum right after the stated sentence of one person (`BareFine`: 王大明獲刑五年，罰金人民幣十萬元) is that person's; with a word before the fine or after the sum it is not. 王大明等3人 and a name joined by 跟 are several.
- A person introduced as a prosecutor, judge, clerk, lawyer, police officer, witness or victim is never an event's person, nor is one who speaks in that place (表示, 指出 …), nor one a sentence is told of as the injured party (詐騙王大明遭判刑). A former official can be.
- Somebody without a name (友人, 嫌犯, 男子, 3人, a pronoun) is another person, and no form reaches over one: 王大明目睹友人遭逮捕 gives 王大明 nothing. Between two clauses a number of people counts only where it opens a clause; a pronoun always does.
- A name followed by a firm's form, with or without a space between (`NamesFirm`: 公司, 有限公司, 事務所, 診所 …) is the firm, not the person: 王大明公司被判罰金 and 王大明公司負責人被判處有期徒刑 give 王大明 nothing, 王大明公司負責人李小文遭起訴 gives it to 李小文. Elsewhere the name is still the person.
- What belongs to a person is not the person (王大明的帳戶, 王大明之妻, 王大明任職公司遭搜索). A search, a seizure and an appeal take no person from the object after the verb.
- A three-character name is an event's person only where it surely ends: at a mark, before 及, 與 or 和, between 被告 and an offence (被告林春樹犯詐欺罪), or on a character that ends one of the published given names (`EndsGivenName`). Else it stays a person of the page, so that no candidate is lost, and its events are unresolved.
- **A bail that names nobody** has no person after the steps of two persons in its sentence, nor after a step done to somebody unknown, nor unless everything between the person's last step or naming and the bail is surely the same matter: the closed word list `OwnerForms.SameMatter`. A clause that list does not hold leaves the bail blank, though it is often the same person's. Of the steps of two persons only a detention refused just before keeps it (陳小華不予羈押，以10萬元交保).
- **An event without a person** says why in `actorBlank`: `NOT_NAMED` when the whole sentence is an authority and its step, `UNRESOLVED` for all else. No candidate is named, two such events are never made one, and no stage, condition, identity or score reads a blank.

Known limits:

- After the steps of two persons a clause without a subject, other than a bail, goes to the nearer one.
- A name that only describes who follows gets the step (逮捕冒用王大明身分的李小文, 冒用王大明身分的李小文遭逮捕).
- A person named beside another whom the reader does not find takes the next step alone (王大明與余采潔合夥，一審遭判刑).
- Two people sentenced in one sentence share its penalties, and several cases in one article are not told apart.
- A firm with a word between the name and its form (王大明建設公司) is not told from the person, since 王大明任職公司 and 王大明掏空公司 are written the same way.
- The [legal stage](legal-stage-reading.md) the rules read does not tell a firm from the person it is named after.
- So a link these forms give alone neither clears nor implicates a person.

## The state of custody

Whether an arrest or detention was asked for, granted, refused or carried out (`procedureStates`, `SaidStep`). `EventOwners` says whose the step is, `SaidState` what the clause says of it.

- `GRANTED` and `EXECUTED` are said only where the whole clause has one of the closed forms of `StateForms`: an authority or a person who undergoes it, the ruling or 執行, the step, and nothing else but names, times and the words the forms list. Only a reason that ends in 遭, 被, 獲 or 經 may stand free (因涉嫌詐欺遭). Names listed with a person who is read (`WithCoListed`) count as names, 李姓經理 too, not where one holds a negation (林明不批准).
- **An arrest** is `EXECUTED` too in the closed forms of `ArrestInSentence` (當場逮捕, 將王大明逮捕到案, 被執行逮捕). After a clause only a passive is (被刑事拘留，次日被執行逮捕), each clause before it a date, approval or told step of that one person. For these and the older forms the quote has one place, each later clause is a step or follow-up (查扣現金); none before ends in an order (令, 求) or tells a script, plan or denial. Each grant, execution or dated arrest in its own clause is an event of its own.
- **A grant is no execution**, and an execution told of nobody stays `UNRESOLVED` (警方已執行逮捕). A time inside an approval (核准警方當晚執行逮捕) is no performance; 獲准後執行逮捕 is one.
- A ruling on the request itself counts with 裁准, 准予, 批准 or 核准, not with 裁定, whose outcome is open. In 法院裁准檢方聲請羈押王大明 only `REQUESTED` is told.
- **A request is told of the step it asks for alone** (`RequestedSteps`): the next one after it (聲請交保), or the one before where the request is its noun or a ruling follows (羈押王大明之聲請並諭令交保), and the steps joined to that one (聲請拘提並羈押). So 羈押期間聲請交保 says nothing of a request for detention, and the refusal of that request is no refusal of detention. Nor does a request to end, change or review a detention (聲請解除羈押, 聲請羈押審查). Known limit: of steps joined by 、 (聲請逮捕、羈押) only the arrest is told as requested.
- 禁見 and 禁止接見 belong to the detention they follow: 聲請羈押禁見獲准 is `GRANTED`. A grant with another step right behind it is of that step: 羈押禁見獲准交保 grants the bail.
- The outcome of an appeal is not told, and changes nothing of the detention: 遭裁定羈押，抗告駁回 leaves it granted.
- Only the event's own clause and person count. A clause that names nobody carries an execution (an arrest: only as above) only after a `GRANTED` or `EXECUTED` step of the same person in its sentence, never after a request, a refusal, a plain arrest or a bail (檢方聲請羈押王大明，當晚送押); one that names the person, not after a refused, denied or uncertain step nor under 如.
- **A ruling set aside** (`VacatedRuling`: 撤銷原裁定, 原裁定撤銷, 撤銷羈押裁定, 廢棄 … told later, in its sentence or another) keeps its state and says so beside it, for the last ruling before of a settled person, unless somebody else, a part or another case is named.
- 送押 and 解送看守所 are an event only where they are `EXECUTED` of a settled person; 裁押 is never one.
- A state is `UNCERTAIN` where the next clause denies it (但家屬否認, not 仍否認犯行). The news models' events have none.
- **A refusal or grant right after a request** (檢方聲押王大明，法院裁定駁回; 法院裁准) makes its state `REFUSED` or `GRANTED`, where the request names its one person and is the only step of its clause and its sentence's first request, and the next clause is a court, 駁回 or 裁准 and nothing else but a time or 聲請 (`RefusesTheRequest`, `GrantsTheRequest`). The event stays a `REQUESTED` one. 駁回抗告, another case, two persons, a clause in between or a later arrest or detention in the sentence leave the state `REQUESTED`.
- Known limits: a true ruling or execution in a wording outside the forms is `UNSTATED`, or not read (核准警方到場並執行逮捕, 移送看守所, 遭羈押，當晚送押); a denial in another sentence withdraws nothing.

## A judgment's order

- In a text with a 主文 line each defendant's outcome is the [stage's reading of the order](legal-stage-reading.md#a-judgments-order) (`RulingText`), made once for all persons; there is no other reader of 主文 here. A court's press release is not read so.
- An outcome goes to a listed defendant who is the clause's subject, or to the only listed one where the order says 被告. It stays theirs until another person is the subject, or until an offence or penalty is told in words that do not continue the sentence. So 張文華無罪，李志強犯詐欺取財罪，處有期徒刑一年 gives each their own outcome, where the stage reads to the sentence's end.
- What is said of anyone else (a name not listed, 被告 among several) is `UNRESOLVED`. A sentence on the 原判決 gives an unnamed person nothing. An order that decides neither gives no event.
- The order wins over the clause reader for the same text. Once it settles somebody's outcome, the `UNRESOLVED` indictment before 主文 is dropped, being the formula every judgment opens with; for an only defendant acquitted of everything its offence is kept. Where the order settles nobody's outcome the indictment stays.
- `final` is never set from an order.

## Dates

- A date comes from the event's own clause. One exception: a ruling that opens its clause takes the date of the clause right before it when that ends in the date and 宣判 (今日宣判，判處王大明…).
- `dateValue` resolves it against the publication date; the machine's clock is never read.
- 民國 and years of two or three digits add 1911. A year more than one after the publication year (without one, the analysis year, or for a received page the fetch year) is a misreading and stays null.
- 5月6日, 6日 and 昨（6）日 are the latest such day that exists, not after publication.
- A term is no date (羈押2月, 求處10年6月). 日前 and 上週 name no day, and no relative date resolves without a publication date.

## Agency, offence, penalty, finality

- Agency and requested penalty come from the clause, else the sentence (for an arrest, detention or bail only up to its clause, so that the court that sets it aside is not its court); offences, penalty and finality from the sentence.
- A penalty is read for convictions only, a requested one for indictments only: 求處有期徒刑10年 is never a sentence. 死刑緩期二年執行 is one penalty, never 死刑.
- `final` needs a stated judgment or non-indictment whose sentence says 判決確定, 定讞, 全案確定 or 確定在案, and not 可上訴, 未定讞 or 未確定.
- `OffenceWords.Table` maps offences to risk categories after the FATF designated categories and 洗錢防制法 第 3 條. The same table weighs [AML relevance](../../domain/list-conditions.md#aml-relevance-of-adverse-news), so a change here changes a condition.

## Amounts

- An amount belongs to the person and the procedure of its own clause: 裁定羈押王大明，裁定陳小華以十萬元交保 gives the detention nothing. An event of several people has none.
- An amount in a clause without a procedure is given only when it is clear whose it is:
  - a clause naming one person gives it to that person's procedure before it, else the first after it;
  - a clause naming two, or an unnamed other (被害人, 某人, 3人, 男子), gives nothing;
  - a clause naming nobody gives it to the procedure before it unless another person was named in between; to a later one only when it is money paid for a bail and nobody else is named before that.
- Bail money goes to a bail or to nothing, and a bail takes only bail money or a clause that is the amount alone: never 涉款300萬元.
- Known limits:
  - An outcome without its procedure is not told (聲請羈押王大明獲准、陳小華遭駁回 says nothing of 陳小華's detention).
  - Two penalties told after one 判處 are one conviction, of the first person.
  - A second procedure that shares an amount is left without it.
  - Money raised for somebody else's bail is left out where another person is named before the bail.
  - An unnamed person the list does not hold (友人, 共犯) is not seen, nor one beside a name.
  - The number of a person's own victims reads as another person (詐騙30人300萬元 gives nothing).
  - Bail money in other words is not read (交保，並繳交十萬元).
