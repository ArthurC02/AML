# Watchlist and Adverse Information Screening

> Module: Source Screening and Risk Assessment.

The rules (list types and their determination, the source condition of each list type, the legal stage and its vote, AML relevance, the combination with identity, the Article 22 recommendation) have their home in [screening and sources](../domain/screening-and-sources.md); this document says how they are built, with the readers of attached news: the legal stage, the news digest and the news models. Identity is decided separately ([identity adjudication](identity-adjudication.md)).

## List-type determination

The code is `Cases/Conditions/SourceConditions`; each condition is a [SourceConditionResult](pipeline-api-and-batch.md#sourceconditionresult).

### Flags and category

`SourceConditions` reads the flags per candidate row (`SourceValues.Flag`, [source flags](extraction-and-normalization.md#source-flags)) and merges them per Profile ([the rule](../domain/screening-and-sources.md#flags-and-category)).

The column order is assumed until the bank confirms it ([open questions](../plan/open-questions.md#data-and-source)): … 理由, Is RCA?, Name Property, PEP, 黑名單, 負面新聞. The samples stop at Is RCA?, so their PEP, 黑名單 and 負面新聞 flags are MISSING and the [category mapping](../domain/screening-and-sources.md#category-mapping) applies.

### Received page

[A received page's person](../domain/screening-and-sources.md#a-received-pages-person) has a condition of basis `DOCUMENT_READING` (`SourceConditions.FromDocument`, [external sources](external-sources.md#matched-against-the-customer)); one with no stage read, and no stage code saying why, is UNKNOWN with `DOCUMENT_STAGE_NOT_READ`. [A firm its assessment names](../domain/screening-and-sources.md#a-firm-named-on-a-received-page) has basis `PAGE_ASSESSMENT` (`SourceConditions.FromPageAssessment`, [external sources](external-sources.md#a-firm-named-on-a-received-page)); `PAGE_ASSESSED_NOT_NEGATIVE` is a guard there, since the assessment gives such a page no parties. The stored page person does not carry the three relevance facts, so they are read from the pinned page text when the Case is analysed (`CaseAnalyzer.DocumentAlert`), the one text read of a source condition at Case time.

## Conditions by list type

The rules: [screening and sources: conditions by list type](../domain/screening-and-sources.md#conditions-by-list-type). What the code adds:

- **Official lists.** `SourceConditions.Shape` (`SourceConditions.Sanction` for a Sanction) reads the Profile's official-list entry (`OfficialListEntry`: issuing authority, list name, status, alleged offence) and carries the list name as `program` and the authority as `jurisdiction`; no measure identifier, date or decision number is read. The wanted list's stage has basis `STAGE_OFFICIAL_WANTED_LIST` (GC-03).
- **PEP type.** `pepType` (`PepScope.PepType`) is read from the category's subcategory text, as the relation words below are: heuristics until GC-04 validates approved PEP role and relationship fields.

### Former PEP

The [rule](../domain/screening-and-sources.md#former-pep)'s analysis date is the bank's local date (`Analysis:TimeZone`, default Asia/Taipei) of the analysing service's clock when the revision is made, kept in the revision's lineage as `asOf` ([real dates](identity-adjudication.md#real-dates)).

### RCA relationship scope

The relations read beyond the statutory scope ([the rule](../domain/screening-and-sources.md#rca-relationship-scope)): cousin, uncle, aunt, nephew, niece, grandparent or grandchild, and the Chinese terms for 堂/表 relatives (堂兄, 堂弟, 堂姊, 堂姐, 堂妹, 堂哥, 堂嫂, 堂伯, 表兄, 表弟, 表姊, 表姐, 表妹, 表哥, 表嫂, 表伯, 表親; 堂 or 表 alone is not read, since 代表 holds it), 叔, 伯父, 伯母, 姑, 舅, 姨, 姪, 甥, 祖父母, 孫, matched inside longer text (舅母, 堂叔, 姑婆 …). The forms that name, or can name, the spouse's sibling (小叔, 小姑, 大姑, 小舅, 大舅, 小姨, 大姨, so also 小舅子, 大姨子 …) are removed from the subcategory text first, unless 媽, 母, 父, 丈, 公 or 婆 follows (大舅媽, 大姑丈 stay flagged); a form that can also name a parent's sibling (大舅, 大姑) is removed with them. Any other out-of-scope term in the same text still flags it.

### AML relevance of adverse news

`AmlRelevanceStated` reads the [rule](../domain/screening-and-sources.md#aml-relevance-of-adverse-news)'s three facts once, into the [stage reading](#several-news-items); `SourceConditions.Relevance` weighs them with the source's classifications, reads no text and sets `amlRelevance`. UNRELATED is a keyword heuristic on controlled conduct lists until a Golden Case validates it.

- A dateline is read in forms such as 〔記者…／台北報導〕 and 中央社台北6日電, or the Profile's `Country of Reported Allegation` stands for it.
- The non-predicate conduct words: 酒駕, 酒後駕車, 交通事故, 過失傷害, 傷害罪, 妨害名譽, 誹謗, 公然侮辱, 性騷擾, 家暴, drunk driving, defamation, traffic accident.
- Predicate words of the controlled list: grievous bodily harm as 重傷害, 重傷罪 (so a 重傷害罪 is predicate conduct though it holds 傷害罪); arson as 縱火, 放火, arson; extortion of property as 恐嚇取財, 恐嚇得利, 勒索; sexual offences as 強制性交, 強制猥褻, 性侵, sexual assault, rape.

The [one table](../domain/screening-and-sources.md#aml-relevance-of-adverse-news) with the [news digest](#news-digest) is built as `PublicTextReading/ProcedureEvents/OffenceWords.Table`, so a text whose digest reads, say, a CORRUPTION event for 圖利 is never UNRELATED, nor one that tells of an altered document (變造公文書, 變造私文書, forgery like 偽造); the list adds wider and English forms the digest does not read as offences (詐取, 恐怖, 加重妨害自由, 加重剝奪, 擄人, 凌虐, 銀行法, 不實發票, 偽造, 槍砲, 證交法, 著作權, 商標, fraud …). 恐嚇 followed in the same sentence, within 20 characters, by a property word (財, 款, 錢, 得利, 金, 元, 贖) is extortion of property (刑法 346) and so predicate conduct: 恐嚇取款, 恐嚇被害人交付財物, 以恐嚇手段取財. An offence word without a category (公共危險, 賭博, 傷害, 恐嚇, 妨害自由) is no predicate conduct otherwise. Words are matched inside longer text, so a short list of everyday words that hold an offence word but name no offence (企圖利用, 意圖利用, 自行車手, 賽車手, 情緒勒索, 道德綁架) is blanked out before both the digest and this list match: 企圖利用媒體 is no 圖利, 自行車手 no 車手. An English word of these lists (the predicate, consequence and non-predicate ones alike) must start a word, ignoring case, and may run on: skills holds no kills, scraped no rape, Carson no arson, while kidnapped and firearms count; a CJK character before it counts as a word start.

The serious-consequence markers ([the rule](../domain/screening-and-sources.md#aml-relevance-of-adverse-news)) are read as 致死, 致人於死, 致重傷, 逃逸, 撞死, 撞斃, 輾斃, 身亡, 喪命, hit-and-run, death, killed, kills.

## Legal stage

What the stages are and say: [screening and sources: legal stage](../domain/screening-and-sources.md#legal-stage). The sections below say how the stage is read.

### Stage from attached news

The ADVERSE_MEDIA stage is read from the attached news by a keyword heuristic, and from a judgment's order by its fixed form. Both await a judgment Golden Case; until then they are checked on augmented cases (AUG-02-22) and made-up reports.

**How the stage reading is built.** The code is in `Core/PublicTextReading/Stages/`, in layers that each use only those before them: the words (`Wording/StageGlossary`, plain words with no pattern syntax), the patterns built from them (`Wording/StagePatterns`), and the two kinds of text (`Rules/`), each knowing its form and what that form says of one person. A change of one kind touches one layer. The common surnames are in `NamedPersons/Surnames`, where `tools/data/pseudonymise.py` reads them too.

`LegalStageReading.FromNews` takes the stage of a ruling, and where the text is none or its order says nothing of the person, the stage of a report.

- *A ruling* (`RulingText`): `Parse` reads the text once: judgment or court's release, the lines under the order's heading, the whole text, the person's names (with 被告 when they are the only defendant), and whether they are a defendant. A text that is neither is no ruling. `Answers` holds its rules in order, each with its code: the order under its heading, the whole release, proceeds confiscated, sentenced by row number; `Stage` is the first that speaks.
- *A report* (`ReportText`) is read sentence by sentence (does it name the person) and clause by clause (may its steps be theirs); the last stage read stands. With none, ALLEGED is considered.

**Which rule gave the stage.** The condition carries the code of the rule that gave its stage as `legalStageBasis`. It is null exactly when the stage is UNKNOWN, save a vote of the [three readers](#three-readers). The explanation shows it beside the stage: `法律階段 CONVICTED（依據：主文沒收犯罪所得（STAGE_PROCEEDS_CONFISCATED））`.

| Code | The stage comes from |
|---|---|
| `STAGE_ORDER_UNDER_HEADING` | a sentence of the order, under its heading, whose subject is the person (CONVICTED or ACQUITTED) |
| `STAGE_RELEASE_WHOLE_TEXT` | a release whose order says nothing of the person, read whole in the order's form |
| `STAGE_PROCEEDS_CONFISCATED` | a court's release whose order, under its heading, confiscates the person's proceeds of crime (CONVICTED); not read in a judgment |
| `STAGE_SENTENCED_BY_ROW_NUMBER` | a sentence of the order covering the person's row number (CONVICTED) |
| `STAGE_KEYWORD` | a stage keyword in a clause of a report, the last in the clause |
| `STAGE_UNDER_INVESTIGATION` | 偵辦 / 調查 with the person under suspicion, or in a text that never writes their name, and no stage read (ALLEGED) |
| `STAGE_OFFICIAL_WANTED_LIST` | not news: an active official wanted list (WANTED) |
| `STAGE_VOTE_UNANIMOUS`, `STAGE_VOTE_MAJORITY`, `STAGE_VOTE_SPLIT` | not a rule: the vote of the rules and the two stage models ([three readers](#three-readers)) |
| `STAGE_SECOND_LOOK_CONFIRMED` | not a rule: when the two stage models agree against the rules, the second look confirmed the models' stage in the text ([three readers](#three-readers)) |

**A new form**, of a ruling or of a report, is one of four changes, in rising cost: a word of the glossary, a pattern of an existing rule, a guard, or a new rule with its place in its list and its code in `StageBasis` and the catalog. Each comes with rows of the `Legal_stage_from_news` theory (a new rule also with one of `Legal_stage_basis_from_news`), counter-examples included, and is measured on the labelled sets before and after.

**A judgment's order.**

- When the text has a 主文 line, the lines from it to the 事實 / 理由 heading are the order. A numbered heading (一、犯罪事實) ends the order too; the order is read for 40 lines at most, heading or not (a court's release under its heading: 400).
- What the order says of the Profile person is the stage: a sentence (處有期徒刑, 拘役, 罰金, 無期徒刑, 死刑, 免刑) in any part is CONVICTED, else 無罪 is ACQUITTED.
- Only a sentence where the person is the subject counts: from the clause their name opens (alone or in a list of names: 林美玲、王大明均無罪) to the end of that sentence. So these are never theirs:
  - a co-defendant's sentence or acquittal in a sentence of its own (林美玲處有期徒刑一年。王大明無罪。);
  - an offence against them (王大明對林美玲犯詐欺取財罪，處…);
  - a part of an earlier judgment being revoked (原判決關於林美玲處有期徒刑部分撤銷).
- A known limit: a co-defendant's clause after the person's in the same sentence is read as theirs (王大明無罪，林美玲處有期徒刑一年 is CONVICTED for 王大明).
- Order forms read as well: an item number before the name (一、林美玲犯…), a penalty given by reference (處如附表一所示之刑, 處如本院附表編號1所示之刑), and names written in full-width letters or digits or with a compatibility ideograph where the Profile writes them otherwise (or the reverse), or in simplified characters: every reader of news and page text meets the text and the names in [one form](extraction-and-normalization.md#simplified-and-mixed-texts).
- An order that says neither (免訴, 公訴不受理, 上訴駁回) gives no outcome, and the report rules below go on.
- Whether the person is a listed defendant is read too: named before 主文 on a 被告 line (上訴人即被告, 聲請人即被告 …), or on the lines after it up to the next party's line. A party's line is any counsel's or agent's line: 選任, 指定, 公設, 義務, 共同選任 or 共同指定 辯護人; 訴訟, 法定 or 告訴 代理人; 上列, 檢察官 …. A defence lawyer named there is no defendant. An anonymised judgment's codes for its defendants (A03犯…) are not read as anyone's name.
- 無罪部分 that the order revokes names a part of the judgment below (原判決關於林美玲沒收部分、王大明無罪部分均撤銷), not an outcome. 林美玲無罪部分，檢察官上訴駁回 upholds the acquittal and is ACQUITTED.
- **The only defendant.** When the 被告 blocks before 主文 hold one line in all and it is the person's (被告, 上訴人即被告, 聲請人即被告 or 抗告人即被告), the order's bare 被告 is that person: the order may say 被告無罪 without the name. Outside the order a bare 被告 names nobody.
- Not read: a co-defendant of the same surname, and text after the order that overturns it (the order wins over the rest of the text).

**A court's press release of its ruling** has no party lines. It gives the outcome in the order's own form, under a heading of its own, in its opening or in its reasons.

- It is known by that heading, or by an opening (its first 8 lines) in the court's own voice: 本院, a case number and 宣判 or 判決 (本院114年度訴字第1號被告…案件，於今日宣判). A text that opens with the court's name, the case number and 宣判 (臺灣士林地方法院113年度訴字第2號…案件，於…宣判) is a release too. A news report may cite a court and its case number (臺灣高等法院113年度上訴字第5號) but never says 本院, and is read as a report.
- The heading is a line of its own:
  - 主文, optionally with an item number 壹、 or 一、, 本院 and 判決 before it (壹、判決主文：, 主文要旨, 本院判決主文:);
  - or 判決結論 / 判決結果 with its item number (壹、判決結論:); without the number it may be a news report's own line and is not a heading;
  - 要旨, 摘要 or 摘要說明, a colon and a bracketed note may follow (壹、主文摘要:(一審判處有期徒刑4年));
  - the item number may be 壹、 貳、 參、 or 一、 二、 三、.
- What stands under the heading is read first, to the next heading of its series (a line opening 壹、 貳、 …; under a heading numbered 一、, the next short line numbered that way). What it says of the person is the outcome. A release with no heading, or one that says nothing of the person under it, is read whole (400 lines at most).
- Either is read as a judgment's order is, with these differences:
  - A line that ends no sentence runs on into the next, since such a page may break a line inside a sentence or a name. It does not run on into a line that opens a new item (一、, ㈠, (一), 1.), nor from a heading (the order's heading, or an item number and at most 24 characters with no comma), nor from a table cell (a line of at most six characters with no punctuation). A line closed by a bracketed note after a full stop does not run on either (…處有期徒刑2年。（刑度與原審相同）).
  - ； joins outcomes inside an item (張文華被訴…部分，公訴不受理；其餘被訴部分無罪) and is read as a comma.
  - The ruling may stand in running text. Before the name a clause may say 判決, 改判, 判決主文：「 or 認, after 經, 本院, 合議庭 or 國民法官法庭 or not, with 被告 or not (判決主文：「張文華犯傷害致死罪，處有期徒刑九年」, 判決被告張文華、李小四均犯…, 經本院認被告張文華犯殺人罪，處有期徒刑14年). Never 原判決 or 一審判決, which recall the ruling below.
  - Rulings may be numbered ①, ② after 判決, with 及 or a date before (於114年6月9日判決①被告李小四…；②被告張文華…), and a clause may open 另 (另張文華部分改判無罪).
  - A foreign name in Latin letters may stand in the list before the person's name (JOHN A. SMITH、張文華共同犯…).
  - Its defendants are the people its opening writes as 被告 and the name. The opening runs to where the release says 宣判 (within its first 8 lines), else to the heading. The person is the only defendant when every 被告 of the opening is followed by one of their names (下稱被告 aside), and the name by no 等, 、, 及 or 與. 被告提起上訴 in the opening does not name a further defendant.
  - A name followed by a bracket saying the person is tried elsewhere (（本院審理中）, （由本院另案審理）, （另行審結）) is not this ruling's subject.
  - **Sentenced by row number.** When the text writes the person with a number (張文華（編號3）) and a sentence of the order's form under the heading covers that number in brackets (各處有期徒刑7年（編號1）、5年（編號2至3）), the person is CONVICTED. Not by an unbracketed number (附表編號2 of an exhibit), and not in a sentence that also says 無罪, 原審, 第一審, 上訴 or 前經.
  - **Proceeds confiscated.** 張文華犯罪所得新臺幣五萬元…沒收 (or 追徵) under the heading is CONVICTED: proceeds of crime are taken from the person convicted of it, also where the order rules on nothing else of theirs (an appeal on the confiscation alone). Not in a sentence with 參與人, 第三人, 無罪, 不予沒收, 不另為沒收, 已發還, 駁回 or 聲請.
- These forms are read in a judgment's order as well: an order item numbered ㈠, (一) or 1.; a list of names going on after 與 and holding spaces (㈠、李小四等負責人，與王大同、 張文華等共同犯…罪，各處如附表所示之刑期); a penalty by reference 處如該欄所示之刑; and 應執行有期徒刑, 拘役 or 罰金 as a sentence (張文華犯…等罪，應執行有期徒刑7月).
- Not read in a release: an appeal (上訴駁回 says nothing of the outcome below), a table of defendants one cell a line, an item that goes on without a subject (應執行…), probation, what is asked for (檢察官請求處有期徒刑五年 under the heading is read as a sentence), outcomes joined inside one clause, a name with a bracketed alias inside a list, defendants written only as masked forms that several of them share (王○○), and a release with no heading whose text goes on to recall the indictment after the outcome (the last stage wins, below).

**Anyone else a judgment names** (a witness, a victim, an account holder, an accomplice tried elsewhere) gets a stage keyword only from the clause naming them.

- The judgment's subjectless 起訴 is its defendants': 檢察官起訴被告之上開犯行，其中張文華之陳述足以佐證 gives 張文華 nothing.
- 調查 or 偵辦 somewhere in the text does not make them ALLEGED.
- 被告依張文華指示取款，量處被告有期徒刑七年 sentences the defendant.
- 共犯張文華業經另案起訴 and 共犯張文華業經本院另案判處有期徒刑二年 are still theirs.

**A report.**

- It is split into sentences (。！？； or a line break) and clauses (，). A clause that ends with 宣判 is read with the next one, so the ruling verb and its outcome are one clause (今日宣判，張文華無罪 is ACQUITTED).
- A sentence names the Profile person when it contains one of the Profile's names of two or more characters.
- A clause that opens with 同案 and does not name the person speaks of a co-defendant. From it to the next clause of its sentence naming the person, no stage keyword is theirs: 法院判處張文華有期徒刑一年，同案的李小四則獲判無罪 is CONVICTED; 檢方起訴張文華。同案被告李小四則獲不起訴處分。 is INDICTED. A 同案 clause that names the person is theirs (同案被告李小四、張文華均獲不起訴處分). Not covered: a co-defendant written inside the person's clause or after another opening (張文華與同案被告李小四共同…, 共犯李小四則…), read as any other clause.
- Nothing else is blanked out or set aside. Quoted and reported speech, a fraudster's story, bracketed asides, a relative, a victim or witness, and another person's clause not so opened are read as the rest of the text (known limits the vote covers). So a Profile person who is only the victim, or only a relative, of someone the text says was indicted reads INDICTED by the rules alone: 檢方已起訴王大明。被害人李小四表示遭騙。 and 李小四的丈夫王大明遭檢方起訴。 both read INDICTED for 李小四.
  - Only the stage models can stop that over-reading, by a vote that is not unanimous ([three readers](#three-readers)); with the rules alone or one model it stands ([how often](../plan/model-training.md#persons-who-are-not-suspects)).
  - Such a stage is a statement for the reviewer, which changes no result ([an adverse-media condition is HIT whatever its stage](../domain/screening-and-sources.md#legal-stage)); only `legalStage` / `legalStageBasis`, the 法律階段 line and the stored alert's stage change.
- DISMISSED and INDICTED count in any clause outside a judgment's bystander: a subjectless 檢方已起訴 or a collective 起訴七人 (GC-12) is the person's.
  - DISMISSED: 不起訴, 緩起訴, 撤回起訴, 撤回公訴, 不予起訴, 免予起訴; never INDICTED.
  - INDICTED: 起訴, not right after 不, 緩, 撤回, 予 or 審查 (移送检察机关审查起诉: the mainland prosecutor still examines whether to indict), and not 起訴罪名 / 起訴法條; 聲請簡易判決處刑, the summary form.
- 提起公訴 (not after 不, 不予, 未 or 未經), a conviction and an acquittal count only in a sentence naming the Profile person: a co-defendant's sentence is not the subject's (GC-12). A text that never writes one of the Profile's names (a prosecutors' release writing 張姓男子) is about them as a whole, so its 提起公訴 counts in any sentence outside a judgment's bystander. The cost: in such a text an indictment of someone unrelated is read as the Profile person's, as the whole-text reading already does.
  - CONVICTED: 判處, 判刑, 獲刑, 判決有罪, 有罪確定, and 判 with the penalty itself, as reports write it: 判張文華有期徒刑三年, 遭判無期徒刑, 重判十五年, 判1年6月, 改判有期徒刑二年. Between 判 and the penalty (有期徒刑, 無期徒刑, 死刑, 拘役, 罰金, or a number of years or months) only 決 / 處 and a name (他, 她, or two to four characters) fit. 審判, 裁判, 談判, 誤判, 研判, 判斷, 判決前三年 and 宣判時間 are other words (一審判他五年 and 原審判張文華有期徒刑 are sentences), and 判賠 names no penalty.
  - ACQUITTED: 無罪 shortly after 判決, 改判, 宣判 or 獲判 in its clause (宣判張文華等三人均無罪), after a bare 判 and a name (判張文華無罪), after an instance or a reversal (二審逆轉無罪), or as 無罪定讞 / 無罪確定. 堅稱無罪 is a claim, 應判無罪 a plea, 無罪推定 a presumption, 撤銷無罪判決 no acquittal.
- The last stage keyword in a clause is its stage, and the last stage in the text wins.
  - A modal, request, negation or question before a keyword is not read: 尚未起訴 and 恐遭起訴 read INDICTED, 最重可判處 CONVICTED. Nor is 定讞 a stage of its own.
  - Since a dismissal or an indictment counts in a sentence not naming the person, such a sentence can replace a stage a sentence naming them told: 王大明遭判刑。檢方另起訴李小四。 reads INDICTED for 王大明 (a known limit the vote covers).
- 通緝 in a report is no stage: 棄保潛逃，檢方發布通緝 is UNKNOWN (ALLEGED by the next rule when 偵辦 or 調查 is in the text), and 起訴後棄保潛逃遭通緝 is INDICTED by its keyword. In the rules reader, WANTED comes only from an active official wanted list (`STAGE_OFFICIAL_WANTED_LIST`); a wanted notice in the news is left to the stage models and the reviewer.
- With no stage, 偵辦 or 調查 anywhere in the text give ALLEGED when a sentence naming the person says they are under suspicion or names a step or a role (涉, 嫌, 偵辦, 調查, 逮捕, 拘提, 約談, 羈押, 收押, 移送, 函送, 交保, 搜索, 查獲, 到案, 被告, 共犯, 首腦, 主謀, 成員, 車手, 起訴, 通緝), or lists them in a group (…等9名).
  - Someone the text names only as a counterpart in the facts (李小四曾將股票售予張文華) stays UNKNOWN.
  - A text that never writes one of the Profile's names is about them as a whole and keeps ALLEGED.
  - Otherwise the stage is UNKNOWN.
- The patterns `DefendantLine` and `OrderSubject` of `StagePatterns` must stay non-backtracking, because their parts overlap (上訴人即 is also 上訴人 + 即; 及 and 與 are also ideographs of a name) and a backtracking engine tries every split of a long run (2^n); that engine takes no lookaround, so `OrderSubject` lets a bare item number take its own space.
- A word added to the glossary's `ConvictionWords` must not also stand for a request or a penalty range, and one added to `AcquittalRulingVerbs` must not be a verb of claiming (堅稱), or a request reads as CONVICTED and a claim of innocence as ACQUITTED.
- The glossary words that bound a judgment's defendants each fail their own way: a counsel kind left out of `CounselKinds` lets the counsel's names run on as defendants, a role in `OtherPartyRoles` that is the defendant's own cuts their block short, and a word in `OpeningGoesOnWords` that may begin a name drops that defendant.
- No word of the glossary's `Penalties` may begin another, because some patterns use the list in another order, while in `DefendantLinePrefixes` a longer word stands before the word it begins with (上訴人即 before 上訴人).

#### Why the rules are few

A rule is kept only if removing it lowers a measured set's precision under the [vote](#three-readers) ([what is judged](../plan/model-training.md#what-is-judged)).

- By that criterion there are no rules for quotes, reported speech, a fraudster's story, asides, relatives and bystander roles, modals and negations, tables or probation, nor for the wanted notice in a report.
- The order under its heading is kept though the vote does not need it: a Golden Case does (AUG-02-22, a judgment's order giving the Profile person's own outcome).
- The consequence: **without both stage models the stage is read less well**, most of all on court releases ([stage model training](../plan/model-training.md#decisions-in-force-and-their-evidence)).

**Cost.**

- One reading takes about 1.4 ms (13 ms at worst, 2.7 ms per 10,000 characters; 1,130 person-document pairs of the annotated sets, with a fuller rule set than today's). A document is read once per Profile person it is attached to, so a Case's cost grows with its candidates.
- [LegalStageCostTests](../../tests/Aml.Tests/Performance/PublicTextReading/LegalStageCostTests.cs) catches a reading turned mostly quadratic or several times slower, not a small quadratic part. No test reads hostile shapes (a million repeated names or keywords) through the stage reading.

#### Three readers

The rules above are one of up to three readers of the stage. Two models may read it too, each optional and each behind the port `IStageReader`: the news text and the Profile's names in, a stage and an optional quote out, or nothing when it cannot answer; a reader also states its limits and whether it can be asked for a second look. `StageVote` combines what they give.

| Reader | Name on the condition | What it is | Configuration |
|---|---|---|---|
| The rules | `rules` | `LegalStageReading.FromNews`, as above | always |
| Person-stage classifier | `classifier` | `Infra/PublicTextReading/Onnx/StageModels/OnnxStageClassifier`: bert-base-chinese fine-tuned on (document, person) pairs, a 7-way head on [CLS], run with ONNX Runtime | `StageModels:ClassifierDirectory` (below) |
| Large language model | `llm` | `Infra/PublicTextReading/Llm/LlmStageReader`: OpenAI-compatible `chat/completions` (`response_format: json_schema`, temperature 0, no `seed`), Gemini 3.5 Flash-Lite in `deploy/cloud`, or a local model on Ollama, one call per document | `StageModels:Llm*` (below) |

- `StageModels:ClassifierDirectory`: a folder with `model.onnx`, `vocab.txt` and `labels.json` (label order, `max_length`).
- `StageModels:LlmUrl` (the OpenAI-compatible base URL, with `chat/completions` resolved below it regardless of a trailing slash — e.g. `http://gemma:11434/v1`, `https://generativelanguage.googleapis.com/v1beta/openai`, `https://aiplatform.googleapis.com/v1/projects/…/endpoints/openapi`; a bare server root such as `http://gemma:11434` fails at the first call) and `StageModels:LlmModel` (required with it); `StageModels:LlmApiKey` (optional Bearer token sent in `Authorization` for gateways or hosted endpoints; refused over plain `http` except on loopback); `StageModels:LlmReasoningEffort` (optional `reasoning_effort` value — `low` in `deploy/cloud/collection.tf`, as measured; `none` for local Ollama, to switch thinking off; omitted when unset or empty); `StageModels:LlmConcurrency` (8, at least 1: calls at once from one process, [below](#language-model-refusals)); `StageModels:LlmTimeoutSeconds` (60, one call); `StageModels:LlmBudgetSeconds` (90, all calls of one analysis; see cost below).
- **Context length and silent truncation.** The OpenAI-compatible endpoint has no `num_ctx` field, so a local Ollama server must be started with `OLLAMA_CONTEXT_LENGTH=24576`. For long prompts (4,000 characters or more), replies missing `usage.prompt_tokens` or falling below a conservative floor (`cjk / 2 + nonCjk / 5`) are rejected as unreadable (`InvalidDataException`), turning silent truncation into a missing answer rather than a partial reading. Known limit: with a 0.5 tokens/CJK-character floor, a 4,000–8,000 CJK-character prompt cut at 4,096 tokens can still pass until the real token ratio is measured on the target model and endpoint; the server context setting is the primary protection.
- **Data boundary.** Requests carry attached news texts or page texts and Profile names. `StageModels:LlmUrl` may point to a hosted model outside the bank: [what a call carries](../domain/contexts-and-boundaries.md#models-that-read-for-the-bank).
- `StageModels:PageAssessment` (default `true` with `StageModels:LlmUrl`): the [page assessment](external-sources.md#page-assessment) of every received page read, on the same server and model with the same per-call timeout; `false` turns it off.

**The vote.** `StageVote` applies [the vote table](../domain/screening-and-sources.md#the-vote-of-three-readers) (why two alike are not enough: [evidence](../plan/model-training.md#decisions-in-force-and-their-evidence)); the basis it gives is the condition's `legalStageBasis`.

**Second look after the vote.** With both stage models and `StageModels:EmbeddingDirectory` configured, `StageModels:SecondLook` defaults to `true`. The directory holds the measured [EmbeddingGemma export](../../THIRD-PARTY-NOTICES.md#embeddinggemma-optional-not-bundled). It follows [the second look's rule](../domain/screening-and-sources.md#the-second-look); the vote pattern it runs on is `CLASSIFIER_LLM`. Blank name forms are ignored; there must be a remaining name form and none may contain a line break.

The second look asks one factual question for the models' stage and, after a grounded yes, one for the rules' stage if it has a fact. Each uses a retrieved passage (up to 1,500 characters, ranked by sentence-neighborhood embeddings) and tries a non-overlapping passage once only after `not_stated`. The retry excludes all sentences selected for the first passage, even those cut from the displayed text, without changing how their neighbors are ranked. A yes must be grounded near a name at the quote's first occurrence in that passage.

Verification uses the winning round's quote and anchors on the first occurrence in the original text of its longest matching part. The measured window, the text around the quote in which the final answer must ground its quote, walks four sentence ends on each side and crops to at most 1,400 Unicode characters. The verification reply on the chat completion wire uses `subject`, `status`, and `quote`.

`stageReaders` then includes `second-look`, the pattern, the verification quote when present and `outcome`: `CONFIRMED`, `NOT_CONFIRMED` or `NO_ANSWER`. A readable chat completion envelope with content that fails the reply schema is unconfirmed (`NOT_CONFIRMED`). An unreadable envelope, failed call or spent budget is `NO_ANSWER`: it adds `STAGE_READER_NO_ANSWER` and follows the same retry rule as a missing stage answer. Received pages store the same result with the person; a Case uses it as pinned without asking again.

For several attached items the second look runs for eligible items in order; each entry has its `item`. The confirmation reason appears only when the second look gave the aggregate stage.

The opt-in parity tests are `SecondLookParityTests` ([their variables](../plan/model-training.md#model-enabled-tests-before-adoption)); the live one's JSONL rows have `text`, `names`, `rules`, `classifier`, `llm`, `proposed` and `standing` (`null` for a stage the second look did not produce).

**What the condition shows.**

- Whenever a model is configured, the condition carries `stageReaders`: the rules and each configured model (order rules, classifier, llm), each with its stage, the rules with their own basis, the language model with its quote and `quoteInText` (whether the quote, or each part around an ellipsis, is in the news text, whitespace removed from both). A missing answer is listed without a stage, an UNKNOWN answer with `UNKNOWN`; a model not configured is not listed. The language model's entry, and the second look's, also hold `version`: the model's name and the hash of its prompt, so a stored revision says which model read its news. The article facts and a page's assessment hold the same of theirs.
- The explanation shows it beside the stage: `法律階段 UNKNOWN（依據：兩方相同（STAGE_VOTE_MAJORITY））；各讀取者：rules INDICTED、classifier CONVICTED、llm CONVICTED（引文「…」，原文可查到）`.
- With no model configured nothing of this appears. Without attached news no model is asked.

**A missing answer** ([the rule](../domain/screening-and-sources.md#a-missing-answer)).

- These are failures, and so is a null that a reader returns:
  - `TimeoutException`: the call's timeout or what was left of the budget;
  - `HttpRequestException`: an HTTP error status or a transport error;
  - `InvalidDataException`: a reply that cannot be read (not JSON, no `persons`, or a stage outside the schema for person 1);
  - `StageBudgetSpentException`: the model not asked, the Case's budget spent (below);
  - the ONNX runtime's own exception for the classifier.
- A reply that follows the schema but has no entry for person 1, an empty `persons` included, is an answer (UNKNOWN), not a failure.
- A missing first answer gives no basis; a failed second look on a single item retains the first vote's basis. The reader is in `stageReaders` without a stage.
- The job's retry before writing: [pipeline](pipeline-api-and-batch.md#durable-batch-execution).
- The host logs each missing answer as one warning under the logger category `Aml.Hosting.PublicTextReading.ReadingLog`. It holds the reader's name, the failure kind (the exception's type name; `no answer` for a null without a reason) and the elapsed milliseconds; never the news text, the names or an exception message, which may quote the reply or the request. Every call it sees, answered or not, is also counted in `aml.stage.reader.calls`, tagged only with `reader` (the name) and `outcome` (`ANSWERED`, or the same failure kind); a call whose caller was cancelled is neither logged nor counted. The second look's failures are logged the same way under the reader name `second-look`, not counted.

**The classifier's input** is built as the training code built it (`prep_stage.py`, `train_stage.py`), so that the model sees at run time what it saw in training:

- The text is NFKC-normalised per character. The name is the Profile's first name of two characters or more.
- The evidence, in text order: the first 60 characters; every sentence holding a Profile name (sentences end on 。！？；!?; and line breaks); after each, the next sentence when it names no person. Each occurrence of a name, longest first and not overlapping, is wrapped in `[unused1]` `[unused2]`.
- Pieces are joined directly when adjacent, with one space across whitespace and "…" where text was skipped. Over the budget of 512 − 3 − the name's tokens: the head, then the pieces in order up to 60 % of the budget, then the last pieces that fit.
- Tokens `[CLS] name [SEP] evidence [SEP]`: token types 0 to the first [SEP] and 1 after, the markers as ids 1 and 2, no lower-casing (the tokenizer was saved with `do_lower_case` false and a BertNormalizer without lower-casing), the name at most 32 tokens. The stage is the label of the highest logit.
- One part differs, because at run time nobody is annotated. Training kept the next sentence when it held no form of any annotated person; here, when it holds no Profile name and no 被告, 嫌犯, 犯嫌, 嫌疑人 or 嫌疑犯 before a common surname (被告王大同). The difference matters little: on the 1,063 rows of the four report sets the classifier is right for 894 persons with the run-time evidence and 901 with the training evidence.
- Given the training rows' own name and evidence, the .NET tokenizer and ONNX graph give the final epoch's label on all 185 dev rows (`OnnxStageClassifierParityTests`, opt-in).

**The language model's input** is the measured run's:

- the fixed prompt (`Infra/PublicTextReading/Llm/stage-prompt.txt`, which holds no name), with `{{PERSONS}}` the line `1：` and the Profile's names joined by `、`, and `{{TEXT}}` the news (over 16,000 characters: the first 10,000, a line `（中間省略）`, the last 6,000); both are untrusted and cannot write the prompt's fence, here and in the second look's prompts, though text inside it can still persuade the model ([how](external-sources.md#page-assessment));
- `stream` false, `think` false, `format` the JSON schema `{persons: [{id, stage (the seven codes), quote}]}`, options temperature 0, seed 1, `num_ctx` 24576, `num_predict` 4096;
- the first answer for id 1 with one of the seven codes counts.

One part differs from the measured run. There, one call per annotated suspect listed that person by the forms the document writes them in (`tools/llm-stage`); here the call lists the Profile person by the Profile's names. That difference is measured on real-shape synthetic Cases only, not on real labelled news ([stage model training](../plan/model-training.md#decisions-in-force-and-their-evidence)). Only the news text and the Profile's names are sent ([personal data boundary: models](../domain/contexts-and-boundaries.md#models-that-read-for-the-bank)).

**Cost.**

- The classifier runs one ONNX pass of at most 512 tokens per Profile person and document, inside the analysis, on half the cores with idle threads sleeping instead of spinning: on a 12-core machine the fastest setting from one concurrent Case to 32, with outputs the same bit for bit as any other. The language model takes seconds to minutes on the bank's server, one call per news item of each alert.
- **Readings before the analysis.** For a Case, `CaseService` asks its port `PublicTextReading/INewsStageReadings` once for the readings of every list Profile with attached news (its stage only with an ADVERSE_MEDIA condition) and of every readable person of every pinned document (a judgment: its digest only), awaits them, and then runs one pure analysis (`CaseAnalyzer.Analyze`) that asks no model.
- **Questions, answers, vote.** `PersonNews` holds a person's texts and names, which are the questions; `StageModels` starts the calls of all texts together, as many at once as the server is allowed (`StageModels:LlmConcurrency`), under the timeout and budget below; the vote then reads the texts with those answers and calls nothing. No thread waits on a language model. The second look is awaited after every first answer is in (at most five calls per eligible item), from the same remaining budget. When the caller is cancelled, no further call starts and the analysis ends unwritten.
- **News models in parallel.** One reader does it on both hosts (`AttachedNewsReadings`: behind `InProcessNewsStageReadings` in the one-application mode, behind `readText` on the platform): while the stage readings are awaited, the news models read the same texts on another thread, a text asked once, and the answer holds the stage, the digests and the article facts. `Cases` asks for the news of the persons and gets that answer; it knows no model. A failing news model fails the Case.
- **No stage model reads a page at its fetch** ([why](../decisions.md#sources-and-list-types)): the rules give each person's stage there, and the models are asked at the analysis.
- **Timeout and budget**, both below `Batch:Timeout` (2 min), so a slow server leaves a Case's language-model answers missing, never its revision:
  - `StageModels:LlmTimeoutSeconds` (60) bounds one call; `StageModels:LlmBudgetSeconds` (90) all calls of one analysis of a Case, measured by the clock from the first call and not as the sum of the calls, which run side by side.
  - Each call gets the timeout or what is left of the budget, whichever is less; a re-analysis has its own budget.
<a id="language-model-refusals"></a>
  - **A server that refuses for now** (`429` or `503`) is asked again within the call's own time (`LlmChat`): after 1 s, then twice as long each time, or after the `Retry-After` it names when that is longer. When the next pause would pass the call's time, the refusal is the failure. A call that pauses keeps its place among those allowed at once, so the other calls slow down with it; the wait for a place counts in the call's time, and the calls of an analysis are asked for at once, so what the places do not serve within one call's time (60 s) is a missing answer though budget is left. The number is one process's: with four instances of `evidence-api` and three of `acquisition` it is at most 56. The default is a guess until the account's rate limit is known.
  - With less than 2 s left the model is not asked for the remaining alerts. Those alerts, like a timed-out call, have a missing answer. The job retries before it writes, and its last attempt writes that revision ([pipeline](pipeline-api-and-batch.md#durable-batch-execution)).
  - With a language model configured, the start stops (`Hosting/PublicTextReading/StageModelsConfiguration.cs`, both hosts) on a timeout ≤ 0 or ≥ the deadline, or a budget below the timeout or ≥ the deadline.
- **Time outside the model calls** (the rest of the analysis, the write) is not in the budget.
  - Without the ONNX models it is milliseconds against the 30 s between the default budget and the deadline.
  - With the classifier and the news models it is the larger part of a Case, growing with the news text and with concurrent Cases (the models share the cores; throughput stops rising at about a third of the cores in concurrent Cases). On 12 cores, one Case alone: about 0.3 s for a short item, 1.3 s for 1 KB, 8 s for 5 KB; several times that under a full batch, which on long news can pass the deadline.
- Neither model's version is recorded in the revision, only the reader names on the condition (a known limit).
- `NamedPersons/Surnames` is also an input of the stage classifier, which finds an accused's name by the same list as its training script, so a change to the list changes what the trained classifier is given.
- Every exception of a reader but running out of memory is a missing answer, unless the caller was cancelled: then it ends the reading.
- The second look's verification window is cropped as the measured run cropped it: the quote's midpoint is counted in the window before its ends are trimmed but applied to the trimmed window (700 code points before it), an offset kept on purpose, so correcting it changes the measured input.
- The second look's sizes count code points, not UTF-16 units, and its sizes (6 passages, 2 near a name to keep only those) and the embedding model's prompt forms are the measured run's, so a change to any of them needs a new measurement.
- A prompt file is read with its line ends made LF, so that a Windows checkout sends the model the prompt that was measured.

#### Several news items

A Profile may come with several news files (`新聞資訊_<id>`, `新聞資訊1_<id>`, `新聞資訊2_<id>` …, read in that order: [extraction](extraction-and-normalization.md#file-layouts)). Each item is read as one text is read above: the rules, and with models configured the vote, each model asked once per item. How the items are then set side by side has its home in [screening and sources: several news items](../domain/screening-and-sources.md#several-news-items) (the relevance read on the items together: [AML relevance](../domain/screening-and-sources.md#aml-relevance-of-adverse-news)); `PublicTextReading/NewsStages.Read` applies it, the basis being the condition's `legalStageBasis`.

- `stageReaders` lists every item's readers in item order, each with `item` (1, 2 …). With one item, `item` is left out and the item is read as a single item.
- The stage reading holds the stage, its basis, the condition reasons, `stageReaders` and the relevance facts, and is made only when the Profile has an ADVERSE_MEDIA condition. `SourceConditions.Determine` takes it and neither reads a text nor asks a model (`AML0015`), so a reading made on the platform ([platform contract](platform-contract.md#operations)) gives the same condition.
- The combination across items is not measured: no labelled set has a Profile with several items.

### News digest

What a digest is, and that it decides nothing: [case and explanation: the news digest](../domain/case-and-explanation.md#the-news-digest). The alert's explanation holds one for each news item, in item order, in `newsDigests` (`[S1]`, `[S2]` …). A digest has two parts: what is read from the text (`NewsDigests.ReadDigest`: the people, the events and the [news models](#news-models)' readout when configured, from the text, the Profile's names, the item's publication date and the analysis date), and what the Case adds (`NewsDigestReading.Cite`: the citation `S#` and the summary, which also uses the item's title and publisher). With `Platform:Url` the first comes from the platform with the stage reading in the same `readText` line ([platform contract](platform-contract.md#operations)); the second is always made on the bank host. The types, one a concern: [code map](../code-map.md).

- **People.**
  - Which mentions count:
    - the Profile's own names (of two or more characters)
    - a name right after a role word (被告王大明, 董事長李四, 前立委林大同)
    - a name after one of the titles a judgment's heading and signature lines write with white space, 被告, 檢察官, 法官, 書記官 or 辯護人 (法　官　王大明, 書記官　李四, 選任辯護人　李小華律師): up to four blanks between the title's characters and before the name, on one line, the name ending at white space, punctuation, 律師 or the end
    - a 2 or 3 character name of a common Taiwanese surname, or a 3 or 4 character name of a compound one (歐陽, 張簡, 范姜 …), that opens a clause before 遭, 遭到, 被, 獲, 涉嫌, 涉及, 坦承, 供稱 or 否認 (a clause opens after punctuation, a line start, a connective, or a dateline's closing bracket: 〔記者／臺北報導〕王大明涉嫌)
    - a 3 character name of a common surname, or a 4 character one of a compound surname, in the place of the person a decision is about: after a clause's opening mark, 裁定, 諭知, 諭令, 命, 駁回, 對 or 將 and before 交保, 具保, 羈押, 收押 or 聲押, with 以十萬元, 十萬元, 獲准, 不予, 停止 or 的 between them (裁定陳小華以十萬元交保, 駁回檢方對陳小華的聲押); or after the court's own 裁定羈押, 裁定收押 or 判處 and before punctuation, 及, 與, 和 or 有 (裁定羈押陳小華。). None begins with 于 or 於 (對于被告羈押), and a last character that goes on into another word, ends a common noun or is a numeral (許可之, 何時可, 高齡者, 古董商, 任何人, 白銀五) makes it no name
    - a dotted foreign or indigenous name (約翰·史密斯, 瓦歷斯·諾幹), its first part starting at a transliteration character
    - a name marked 化名 (小美（化名）) and a lettered party (少年A, 證人甲)
    - the anonymised forms 王姓男子, 王姓少女, 王姓業者, 王男, 王嫌, 王董, 王某, also with a compound surname (歐陽姓男子)
  - A name that runs on into the next word (被告王明涉嫌) is cut a character earlier.
  - Words that only start like a name are not names: a second character that makes a common word (許多, 高層, 林務), a third that names an organisation (局, 會, 司, 署, 院 …), or an organisation's word starting inside or right after it (王品集團, 林口分局, 國泰銀行, 媽祖廟).
  - Every other occurrence of a found name is a mention, except a 2 character name running into a longer one (王明 in 王明華).
  - An anonymised form is the person named in full with that surname when the news names exactly one (王大明 … 王男); with two or more (王大明 and 王小華) it stays a person of its own.
  - `match` is `PROFILE_NAME` for the Profile's own names, and for an anonymised form linked so to one; a name that only starts like one (王明 for 王明華) is `OTHER_PERSON`.
  - `match` is `PROFILE_SURNAME` for an unlinked anonymised form sharing the person's surname, which is left to the reviewer. Anyone else is `OTHER_PERSON`.
  - The role is the word written just before the name, and `party` follows from it: `SUSPECT` (被告, 嫌犯, 嫌疑人), `VICTIM` (被害人, 告訴人), `WITNESS` (證人) or `OFFICIAL` (檢察官, 法官, 書記官, 律師, 辯護人, 員警). The five titles above are read with the white space in them and before the name; any other word stands right against it, 律師 above all, which across a space belongs to the name before it (李四律師　張三). 選任辯護人 and the other kinds of 辯護人 end in it; 告訴代理人 and 訴訟代理人 are no role words, since no measured judgment writes one before a name ([measured](../plan/poc-delivery-plan.md#court-titles-before-a-name-measured)). A title with 前 right before it (前法官, also spaced) is kept as the role and gives no `OFFICIAL`; before a suspect's, a victim's or a witness's word 前 changes nothing. 日前 before a title reads the same way (日前檢察官張三), which costs that mention its `OFFICIAL` only. Without such a word the party is null ([the rule](../domain/case-and-explanation.md#the-news-digest)). A page person's `WITNESS` concludes nothing on the condition ([received page](#received-page)).
- **Identifiers** (`identifiers`, `Core/PublicTextReading/Identifiers/NewsIdentifiers`): what the news writes about a person right next to one of their forms, so the reviewer can set it against the customer.
  - They are shown for every person. For the Profile person the birth date and gender are also compared with the customer's as identity evidence ([birth date and gender stated in a source](identity-adjudication.md#birth-date-and-gender-stated-in-a-source)). Nationality, residence, occupation and employer are shown only, and the stated age keeps its own reading.
  - Kinds: `GENDER`, `AGE`, `BIRTH_DATE` (a date or 年次 with 生; 生於 or 出生於 before a four-digit or 民國 year), `ID_NUMBER`, `NATIONALITY`, `RESIDENCE`, `OCCUPATION` and `EMPLOYER`. Each keeps the text as read (the [reading fold](extraction-and-normalization.md#text-cleaning) of the source: a full-width digit shows as a digit, a simplified character stays simplified).
    - `AGE`: a number before the unit 歲 or 岁 with an optional 足, 周 or 週, the number at most three Arabic digits (11445歲, a case number run into an age, is none) or the Chinese numerals of the [stated age](extraction-and-normalization.md#ages-in-source-text); shown as written, not range-checked and never compared. Before the name, a number after another number or age and a range mark (至, 到, a dash, ～, 〜 or ~; the stated age's range marks, `StatedAgeWording.RangeSymbols`) is a range's second end and no age.
    - `ID_NUMBER` is in `number`, masked as everywhere else, never in `text`. An item holding an ID number is read only as one, so the number never reaches `text`.
    - `RESIDENCE`: a city or county, or an address opening with one, after 住 or 設籍 or alone; not 住院治療 or 前往臺北市.
    - `EMPLOYER`: a company, bank, office or association, alone or with the job there (某公司負責人); not a clause about one.
  - Where they are read (a name inside a reporter's byline, 〔記者張文華／臺北報導〕, gives none: the job there is the reporter's):
    - every item of a bracket right after the name, up to its end or the sentence's, within 200 characters and 12 items: 王大明（男，民國70年1月1日生，身分證統一編號：…，住…）
    - after a comma or a space right after the name, the items that are identifiers by themselves, until the first that is not, an occupation or employer, or a bracket: 王大明，男，45歲，涉嫌… and a judgment's 被告 王大明 男 45歲 (王大明，男，司機 gives the gender only: a bare job word after a comma may open the next clause); one of the 56 ethnic groups among them (男，汉族，1969年11月生) is passed over, not another 族 (李氏家族, 上班族), and beside one a two-digit year without 民國 is not read (80年5月20日生 is 1980 on the mainland)
    - a judgment's party lines: the lines right after the name's own line (at most three, the name's line at most 60 characters long), as long as each opens with an ID number or with a residence after 住, 居, 設籍 or 戶籍 (身分證統一編號：…, then 住屏東縣○○鄉○○路1號; a published judgment masks parts of an address with ○). A bare place on its own line is a heading and is not read; an empty line or another party's line ends the reading
    - a birth date after 生於 or 出生於 right after the name, up to a mark or the text's end (张文华生于1956年8月，河北人); not 生於1950年代 nor 生于1956年8月的儿子, and 生于56年8月 is not read, since a mainland text means 1956 by it
    - a birth date in any of these places only where it is the name's own (`BirthDateAfterName`), since it can conclude:
      - in a bracket every item before it is a gender, age, ID number, residence, bare occupation or nationality (not 张文华（受害人李小明，1956年8月生） nor （父親陳建業，…）): 37 of 567 distinct brackets with a birth date in our news and judgment texts are given up
      - outside a bracket no other name stands before the name with 、, 與, 及, 和, 跟, 同 or as a clause of its own (李小明，張文華生於…); a bracket belongs to the name it follows, in a list too
      - what follows the date is one of a closed set, and anything else leaves it open: the sentence's or the bracket's end, or after a comma a whole item of the same life: an identifier of this list, an origin (河北人), an ethnic group, schooling (大专学历), an office (曾任董事長), joining a party or work, or 下稱…. So 左右, （未经证实）, 或 and every other doubt need no list. After a closing bracket the sentence may go on with anything, so there a doubt that ends the first clause (左右, 不詳, 有誤, 待查證, 尚未證實) leaves the date open: 張文華（1980年5月20日生）左右. A clause that goes on about the person (前後擔任兩屆董事, 尚未接受調查, 下落不明, 一審判決尚未確定) doubts nothing. Known limit: the doubts are a list (`Doubt`), so one worded otherwise after the bracket is not seen
      - no 或 or 還是 on either side, and no date of the name left open anywhere in the text: 是張文華（生於1980年…）還是張文華（生於1956年…） settles neither
      - the sentence does not come back to the date, an age, an identity or the data after it (…的出生日期尚未經證實), whatever it says of them; an ID number is no such return
      - measured: of 209 birth dates the rule with listed doubts read in the sentence shapes of our news, releases and judgments 185 are still read, ten of the other 24 being （1995年生，真實姓名詳卷） of somebody unnamed; of 22 in mainland case articles 21. Known limit: a doubt told in a later sentence, or without naming the date, the identity or the data, is not seen
    - an age right after the name (王大明今年45歲), an occupation word (王大明檢察官), or the place of a home (王大明位於臺中市西區民生路1號之住處, also 住所, 居所, 住居所, 租屋處, 戶籍地; not when the place names a company, office, factory, bank or shop, or two places joined by 及, 與 or 和)
    - what ends the clause before the name, peeled off one by one: 臺中市45歲男子王大明 gives the gender, age and city; 越南籍阮某 the nationality; 司機王大明 the occupation. Spaces there are dropped, since judgments space out titles (法　官).
    - later in the clause naming the person (up to a comma, since one may open another person's clause), an occupation after 從事, 擔任, 現職, 任職 or 受僱, when followed by 工作 or ending in an occupation word or in 業, 工, 員 or 師 (自陳高職畢業、從事水電工作). Conduct (從事虛擬貨幣買賣), roles in the offence (車手, 收水, 取簿手) and a relative's job (之妻擔任教師) are not occupations.
    - the gender of an anonymised form: 王男, 甲女, 王姓男子
  - Not read: an approximate age or a threshold (約40歲, 未滿18歲), as for the stated age. An occupation that is one of the person's role words already listed in `roles` is not repeated.
  - The model's entities carry the same reading over all their forms.
  - Measured for suspects against the annotated descriptors: precision 0.59 on the 58 dev documents and 0.77 on the 56 test documents (many items counted wrong are occupations or genders the annotation left out), recall 0.30 and 0.44. Published judgments are de-identified, so ID numbers and birth dates are untested on real text.
  - Known limits: a place before a title is read as the person's (高雄市長 gives 高雄); an employer is read only inside a bracket or after 任職 and the like, not before the name; a name that is a prefix of a longer one (王明 in 王明華) is read at the longer one's places too.
- **Events.**
  - The event types (`/api/v1/codes`, kind `NEWS_EVENT`) follow the ACE / Rich ERE Justice events, narrowed to Taiwanese procedure: investigation, search, questioning, arrest (逮捕, 拘提, the mainland 刑事拘留 or 刑拘; not 拘留 alone, which can be administrative), referral (移送, 函送), detention, bail or release (交保, 取保候審, 停止羈押, 釋放), asset restraint (扣押, 凍結, 警示帳戶), indictment (起訴, 提起公訴, 聲請簡易判決處刑), non-indictment, conviction, acquittal, appeal or retrial (上訴, 抗告, 更一審), confiscation (沒收, 追徵), the court's fine (罰金, not 易科罰金), a regulator's penalty (罰鍰, 裁罰, 停止買賣), wanted notice, and extradition or repatriation (引渡, 遣返).
  - They are read clause by clause, outside quoted speech, with the legal stage's own keywords for indictment, dismissal, conviction and acquittal. 起訴書 is a document, not an indictment. A keyword that is part of a longer everyday word is no event where the characters around it cannot be the verb and its object (回复讯息, 簡訊問候, 提起訴訟, 沒收到, 線上訴求, 提交保證書; the list is in the patterns of `EventTriggers`); where they can, it is one, since a missed event costs more (扣押金飾, 收押金融詐欺犯, 沒收取得之財物, 傳喚起訴書所列證人). Known limit: the everyday word is then read as the event too (房東收押金, 沒收據, 搜索引擎, 成立案件, 預約談話), as is a keyword that is itself an everyday word (釋放善意, 糾正姿勢, 問卷調查, 凍結預算).
  - `certainty` (after NegEx / ConText and FactBank) is:
    - `NEGATED` after a negation or denial (尚未被起訴, 不予羈押, 不得上訴, 免予, 無羈押必要, 不具羈押必要, 欠缺羈押必要), or for a request the court refused (駁回, 未獲准, 不准, 無保請回), but not where the refusal is itself denied, asked about or only hoped for (並未駁回, 並未遭法院駁回, 是否駁回, 辯護人盼法院駁回): the rules below then decide, so that request is `REQUESTED`, or `HEDGED` after 請求
    - `HEDGED` after a modal or plan (恐遭起訴, 擬起訴), a question or open possibility (是否遭起訴, 未必, 不排除), or under a condition: a clause opening with 若, 如果, 倘若, 假如 or 一旦 hedges itself and the clauses after it in its sentence, until one opens with 但, 然而, 不過, 卻, 惟 or 只是
    - `REQUESTED` for a request to the court (聲請羈押, 羈押王大明的聲請, 聲押) unless a preceding certainty rule applies or a grant follows the keyword (獲准, 裁准, 准予, 裁定羈押). A following grant gives `STATED`. The reader looks up to 200 characters on each side of the keyword within the clause for 聲請, but only after the keyword for a grant. The indictment trigger 聲請簡易判決處刑 skips this request check even if another 聲請 occurs nearby.
      - Known limits: the rule checks for decision words without resolving what they govern. A grant before the keyword is not read, since it might be negated or concern another measure, so 法院裁准檢方羈押聲請 is understated; an unrelated 聲請 marks a granted search `REQUESTED` (法院准予搜索後檢方另聲請羈押); a decision on another step overstates (檢方聲請羈押後法院另准予搜索 gives detention `STATED`, 法院駁回搜索聲請後檢方另聲請羈押 `NEGATED`). None of these occurs in the 190 development articles, and the one repair measured lost more than it corrected ([scope of a grant or refusal](../plan/model-training.md#what-was-tried-and-left-out)).
    - `STATED` otherwise. 涉嫌 hedges nothing: it is how every report names a charge.
  - `source` is whose claim the event is: the nearest attribution cue before the keyword in its sentence, within 200 characters, unless a contrast (，但 …) follows the cue. A defence cue counts only in its own clause (王大明否認犯行，法院仍判處 … is the report's). The values: `INVESTIGATORS` (檢方指控, 起訴書指出, 警方調查 …), `COURT` (判決指出, 法院認定, 合議庭), `DEFENCE` (否認, 辯稱, 律師表示), `UNNAMED_SOURCE` (據了解, 據悉, 消息指出), else `MEDIA`.
- **Who the event is about.** Only a closed form gives an event a person; every other event has none. A sentence is cut into clauses, each clause gets its person or a blank, and only then are outcome and money read (`EventOwners`, `OwnerForms`).
  - The forms:
    1. the object after the verb, whatever title stands before the name: 起訴王大明, 起訴建商王大明等人
    2. the subject of what a person undergoes: a name, then anything but another person, then 遭, 被, 獲, 經, 接受, 涉嫌, 涉犯 or 併科 (王大明昨日遭檢方起訴); or a name right after 對, 將, 判處, 駁回 or a ruling's verb
    3. the subject of a step that is a state of the person (questioning, detention, bail, conviction, acquittal, fine, wanted notice, appeal): 王大明當庭以十萬元交保, 王大明無羈押必要. For the other steps the name may be who takes them, so form 2 is needed
    4. a clause without a subject: the person of the step before it in the sentence, else the only person named in the sentence before it, whatever those clauses say (王大明犯下強盜案，一審遭判處五年徒刑). It has none when two are named, when somebody without a name stands between him and the clause (嫌犯被捕後, 他), when the step before was done to somebody the reader does not know, or when words stand in the subject's or the object's place
  - In a list joined by 、, 及, 與, 和 or 以及 every person who can be read gets the step, and a shared sum goes to none.
  - A person introduced as a prosecutor, judge, court clerk, lawyer, police officer, witness or victim is never the person of an event, nor is one who speaks (表示, 指出, 宣布, 質疑 …) in that place; a former official (前法官) can be.
  - A person without a name is somebody else: 友人, 兒子, 嫌犯, 乘客, 男子, 3人 or a pronoun (`SentenceWords.RelationWords`, `NewsClause.AnotherPersonWords`). No form reaches over one: 王大明目睹友人遭逮捕 and 王大明替兒子繳納 give 王大明 nothing. Between two clauses a number of people counts only where it opens a clause (詐騙20人得手 does not), and a pronoun always counts.
  - 交保金 is a sum, not a bail; 交保金額 is part of one.
  - A search, a seizure and an appeal take no person from the object after the verb. A thing before 遭 (王大明任職公司遭搜索) is the subject, not the person. What belongs to a person is not the person (王大明的帳戶, 王大明之妻, 王大明友人).
  - A clause ends at a comma outside brackets, and at a 、 between two steps of procedure (羈押王大明、陳小華以十萬元交保).
  - A name of three characters is the person of an event only where it surely ends: at a mark, before 及, 與 or 和, or on a character that ends one of the given names in the published top-100 tables (`NameTables.EndsGivenName`). Otherwise it stays a person of the page, so that no candidate is lost, and its events are `UNRESOLVED`.
  - An event without a person says why in `actorBlank`, and `actor` and `actorMatch` are null:
    - `NOT_NAMED`: the whole sentence is an authority and its step, with no word for anybody (警方昨日搜索公司)
    - `UNRESOLVED`: all else: a pronoun, 被告 alone, part of a name, a group, several people, words not read. No candidate is named, and nothing in a Case points to it
  - Two such events are never made one. A blank decides nothing: no stage, condition, identity or score reads it.
  - Known limits (593): 冒用王大明身分的李小文遭逮捕 still gives 王大明 the arrest. The forms say less and err less; beside the news models they find nothing the models miss ([596](../../handoff/596-what-the-small-models-know.md)), and without the models it is not shown that the digest improves. A link of theirs alone neither clears nor implicates a person.
- **What a judgment's order decides** (`JudgmentOrder`). In a text with a 主文 line the digest tells the outcome of each defendant by the [stage's reading of the order](#stage-from-attached-news) (`RulingText`), made once for every person the text names; there is no other reader of 主文 in the digest. A court's press release is not read so.
  - An event goes to a person who is a listed defendant and the subject of the clause, or to the only listed defendant where the order says 被告. A clause after it is still theirs until another person is its subject, or until it speaks of an offence or a penalty in words that do not continue a sentence (陳小同犯…, the name not read). So 張文華無罪，李志強犯詐欺取財罪，處有期徒刑一年 gives each their own outcome, where the stage reads from the person's clause to the sentence's end.
  - What is said of anyone else is `UNRESOLVED`: a name that is not listed, 被告 among several, 其餘被訴部分無罪 in a sentence of its own. A sentence on the 原判決 gives an unnamed person nothing.
  - 處, 應執行 and 免刑 are a conviction, 無罪 an acquittal; a person may have both. An order that decides neither (上訴駁回, 公訴不受理) gives no event.
  - The slots: the offence as the order writes it (犯…罪; 詐欺取財罪), the penalties as written (有期徒刑捌月，併科罰金…), the source `COURT`, the sentence as the quote, `final` never. The agency is the court of the title line (臺灣…地方法院刑事判決). The date is a 裁判日期 line before 主文, else the 中華民國…年…月…日 line right before the bench or the judge; in Arabic digits only.
  - The order wins over the clause reader for the same text. In a sentence of the order its outcomes replace the clause reader's. Once the order settles somebody's outcome, the `UNRESOLVED` indictment before 主文 is dropped: 上列被告因詐欺案件，經檢察官提起公訴 is the formula every judgment opens with, and says only how the case came to court. Where the judgment lists one defendant only, its offence is kept for that person when acquitted of everything, whose order names none. Where the order settles nobody's outcome the indictment stays.
- **Slots.**
  - A ruling's clause without a date takes the date of the clause right before it when that clause ends in the date and 宣判 and the ruling opens its own (今日宣判，判處王大明…). Nothing else takes a date from another clause (今日宣判，一審曾判處… has none).
  - The date comes from the event's own clause, as written, and `dateValue` resolves it against the publication date (TimeML's document time, as HeidelTime does for news):
    - 2026年5月6日 as written; 民國 and two or three digit years add 1911 (113年 → 2024). A year more than one after the publication year (without one, the analysis date's year; for a received page, its fetch date's) is taken as misread and stays null; with neither the year is taken as written. A year no date can hold (above 9999, as 民國9999年) stays null on every path. The machine's clock is never read.
    - 5月6日, 6日 and 昨（6）日 take the latest such day that exists, not after publication (6日 published on 5 May is 6 April; 31日 published on 1 March is 31 January; 2月29日 is the last leap year's)
    - a term is not a date: 有期徒刑3年6月, 拘役30日, 羈押2月 and 求處10年6月 give none
    - 昨天, 今天, 前天, 去年, 今年, 上月 and 本月 count from the publication date
    - 日前 and 上週 name no day and stay null, as does every relative date when the publication date is unknown
  - The agency and requested penalty come from the clause, else from the sentence. The offences, the penalty and finality come from the sentence.
  - An amount belongs to the person and the procedure of its own clause: 裁定羈押王大明，裁定陳小華以十萬元交保 gives the bail 十萬元 and the detention nothing. What the sentence tells twice of one person (停止羈押，以十萬元交保) is one event with the amount of either clause. An event of several people has none.
  - An amount in a clause that tells no procedure is read only for the person it speaks of; when in doubt the event has none:
    - a clause that names one person gives it to that person's procedure before it, else the first after it; an event without a person takes none
    - a clause that names two, or anyone else, a victim or bystander included, gives the event nothing
    - a clause that names nobody gives it to the procedure before it (交保，金額十萬元), unless another person was named in between; to a later one only when it is money paid for bail (繳納, 籌, 保金, 保證金), the procedure is a bail and nobody else is named before it
    - bail money goes to a bail or to nothing, and a bail takes nothing but bail money or a clause that is the amount alone (十萬元, 金額十萬元): never 涉款300萬元
    - in a clause that names nobody, 甲, 乙, 丙, 丁, 戊, 兩人, 3人, 3名, 某人, 被害人 and 男子 or 女子 (not 該男子, 這名男子) are another person
    - Known limits:
      - an outcome without its procedure is not told (羈押 is not repeated for 陳小華 in 聲請羈押王大明獲准、陳小華遭駁回); it is given to nobody else
      - two penalties told after one 判處 are one conviction, of the first person (判處李小文有期徒刑2年，王大明有期徒刑3年)
      - a second procedure that shares an amount is left without it (詐騙三百萬元遭起訴，判處有期徒刑三年 gives it to the indictment only)
      - money raised for somebody else's bail is left out where another person is named before the bail
      - an unnamed person the list does not hold (友人, 共犯) is not seen, nor one beside a name (王大明指某男子涉款300萬元)
      - the number of a person's own victims reads as another person (詐騙30人300萬元 gives nothing)
      - bail money in other words than those above is not read (交保，並繳交十萬元)
  - A comma between digits (1,000萬元) ends no clause, here and in the stage rules.
  - The penalty (徒刑 in years, years and months, or months alone, 拘役, 緩刑, 併科罰金, 易科罰金, 褫奪公權; of the mainland 並處罰金, 剝奪政治權利, 並處沒收個人財產, and 死刑緩期二年執行 as one penalty, never as 死刑) is read for convictions only. The requested penalty (求刑, 求處) is read for indictments only, as the term asked, also when it is asked of each defendant (具體求刑8年 and 求刑各8年 both give 8年). A sentencing request is never a sentence, so 求處有期徒刑10年 is left out of the penalty.
  - 可上訴, 得上訴, 可提起上訴 and 得抗告 say a ruling can still be appealed and give no appeal event; 不得上訴 stays a `NEGATED` appeal.
  - `final` is set for a stated judgment or non-indictment whose sentence says 判決確定, 定讞, 全案確定 or 確定在案, and not 可上訴, 未定讞 or 未確定.
  - The offences found are mapped to risk categories (`offenceCategories`), after the FATF designated categories and 洗錢防制法 第 3 條: 內線交易 → MARKET_ABUSE, 地下匯兌 → FINANCIAL_CRIME, 背信 → BREACH_OF_TRUST, 恐嚇取財 → EXTORTION, and so on; 公共危險, 賭博, 傷害, 恐嚇 and 妨害自由 have none.
  - Each event keeps its sentence as the quote, at most 200 characters.
- **Summary.** The lines are:
  1. the report (publisher, date, title)
  2. the people with their roles
  3. one line per person listing their events, one per event type and certainty and at most 8 (a person past the people cap included), in date order when every one is dated, else as reported. Each is written as date (resolved when it can be), agency, event, then offences, amount, penalty, requested penalty, finality and a source other than the report itself. Non-stated events are marked, and a request reads 聲請…（僅聲請，非裁定）: it says nothing of the outcome, which is an event of its own where the report states one
  4. 「本句未指明對象」 with the `NOT_NAMED` events
  5. 「對象待核，請看原文」 with the `UNRESOLVED` events, each with its quote, at most 8, none merged
  6. 「報導中未讀到偵查、起訴、判決等事件」 when there are no events
  How the lines cite: [the news digest](../domain/case-and-explanation.md#the-news-digest).
- **Limits** (known, kept on the safe side of reading less):
  - a rarer surname, or a name not near a role word, clause opening, dot or 化名, is not found; a dotted name's first part is cut at the first transliteration character of a seed set
  - a name ending in a character that usually follows a name (林志和, 陳建一) is cut a character short
  - asset words opening a clause (金融帳戶, 田產) are kept from being read as names by a fixed list
  - an anonymised form is linked to a full name only when the news names one person in full with that surname
  - most events of a long report have no person: the forms are few on purpose. Over 190 development documents they give one to about 6 of 100 events ([593](../../handoff/593-owner-by-evidence.md#result))
  - a person named beside another whom the reader does not find takes the next step alone (王大明與余采潔合夥，一審遭判刑 gives it to 王大明)
  - a name that only describes who follows is read as the object of the step (逮捕冒用王大明身分的李小文 gives it to 王大明)
  - two people sentenced in one sentence share its penalties
  - several cases in one article are not told apart
- **Caps.** At most 100 Profile names are searched, 500 occurrences of each name and 2,000 mentions kept, 1,000 event keywords looked at, 50 people and 100 events listed; slots are read from the first 2,000 characters of a sentence or clause. The reading is linear in the text: a pattern that holds an open run (dates, amounts, penalties, quoted speech) must stay non-backtracking.
- In the word lists matched at the end of the text before a keyword or a name, the first word that fits is taken, so a longer word stands before one it ends with or begins with (`NewsRoles.Roles`: 共同被告 before 被告; `ImplausibleAgeWords.Qualifying`: 實際負責人 before 負責人; `SentenceWords.PassiveWords`: 遭到 before 遭).
- A person's name that holds 可 before an event keyword still reads as a modal and makes the event `HEDGED`, a known limit on the safe side; only the listed neighbours (許可, 恐嚇 and the like) are skipped.

### Article facts

With `StageModels:LlmUrl` set, the host that reads the digest also asks the language model once an article for three lists: how the deed was done, where, and when. No rule reads these, and the model is not right often enough to answer them: it only points at sentences of the article. They stand in the digest as `articleFacts` and in the report's P14 to P16, below the rules' own answer, as sentences the reviewer reads for himself. They decide nothing ([what they are](../domain/case-and-explanation.md#the-news-digest)).

- **The question** (`Infra/PublicTextReading/Llm/LlmArticleFactReader`, `article-facts-prompt.txt`) holds the article's text and nothing else, not even a Profile name, so two Profiles with the same text share the one answer. Up to 4,000 characters the article goes whole; from a longer one, its first sentence, the sentences of the events and then of the persons with their neighbours, then the rest from the start until 4,000 characters are full, in the text's order with `…` where text was skipped (`ArticlePassages`). The answer is three lists of at most 6 pieces, at most 700 tokens; a cut answer is unreadable.
- **What is kept** is decided by `ArticleFacts`, not by the model: the first sentence of the article in which a piece stands literally, spacing and script aside. The piece itself is not kept. A sentence is kept once for each kind it was pointed at for. What is dropped is counted in `dropped` by reason:
  - `NOT_IN_TEXT`: in no single sentence of the article, or a single character;
  - `PIECE_TOO_LONG`, `SENTENCE_TOO_LONG`: a piece over 60 characters, a sentence over 200;
  - `AGENCY_PLACE`: a place that stands in the article only within or right before an agency's name (臺中 in 臺中地檢署). The sentence of a place is the first where it does not.
- **In the report** the rules' answer stays as it is without the model, and the sentences follow it: 語言模型指出可能寫到行為手法的報導原句（請自行判讀，未認定是誰的行為）. No piece and no converted date is shown. In P14 a sentence the rules already quoted is not told again; one pointed at for two questions is told under each.
- **Nobody is named as the owner.** The model is not asked whose a deed is.
- **Not read is not nothing found.** `articleFacts` is absent when the model was not asked, was late or answered unreadably, and has an empty `facts` when it read the article and named nothing that could be kept. The report adds nothing in either case: the model misses too much for its silence to tell the reviewer anything.
- **Version.** The model, the hash of the prompt and `ArticleFacts.Checks`, which is raised when the answer's form or the checks change what is kept.
- **Time.** The articles are asked after the stage models, all started together, within what those left of the one `StageModels:LlmBudgetSeconds`: a stage never waits for a fact, and the longest wait of an analysis stays 90 s, though one that asked no stage model now waits for its articles too. An article the budget no longer reaches is not read. A missing answer is logged and counted as a stage reader's, under the name `article-facts`; it is no reason for a job to try again. Drops are counted in `aml.article.facts.dropped`.
- **Cost.** One call an article an analysis, nothing kept between analyses. 50 public articles (median 648 characters) took 45,196 tokens in and 4,268 out, 2.0 s at the median and 16.1 s at the longest, with the prompt that also asked for firms.
- **Measured** on those 50 articles with `gemma-4-26b-a4b-it` ([the measurement](../../handoff/601-article-facts-measured.md#result-2026-12-27)): of the pieces answered, right were 0.66 for the method, 0.57 for the place, 0.735 for the date and 0.35 for the firm. No kind reached the 0.80 set beforehand for an answer; the firm, mostly wrong, is no longer asked. The prompt without the firm is not measured.
- **Known limits.** A sentence can tell of another deed, or of the arrest or a report instead of the deed. With 8 requests at once the hosted free tier refused more than half (429); an article [still refused](#language-model-refusals) when its call's time is out is not read.

### News models

When `NewsModels:Directory` is configured on the host that reads the digest (the bank host in the one-application mode, the platform's with `Platform:Url`), the digest also carries `model`: what the two small models read from the same news ([decisions: sources and list types](../decisions.md#sources-and-list-types), [decisions: licences](../decisions.md#licences)). It sits beside the rule results, never mixes with them and feeds no decision, with one exception: on a received page, a person only the models found (`MODEL_READ`) becomes a name-only candidate with an identity decision like any page person ([external sources](external-sources.md#common-path), steps 3 to 5). Without the setting `model` is absent.

- **Models.** Both are `bert-base-chinese` fine-tuned on the bank's annotated judgments and press releases, exported to ONNX, and run by `Infra/PublicTextReading/Onnx/NewsModels/OnnxNewsModel` with ONNX Runtime. The directory, outside the repository, holds `ner/` and `ev/`, each with `model.onnx`, `config.json` and `vocab.txt`.
  - The tokenizer reproduces the training one (Hugging Face BertNormalizer without lower-casing, BertPreTokenizer, WordPiece) and keeps each token's place in the text; each character is first NFKC-normalised when that keeps it one character.
  - The tagger reads windows of 510 tokens every 384, averages each token's label probabilities over its windows, and gives spans with a role (`PER-` or `ORG-` with `Suspect`, `Victim`, `Official` or `Other`).
  - `aml_ner_ascii_lower: true`, set explicitly in a NER config, lowercases ASCII letters after NFKC and before tokenization, keeping original offsets and uppercase party codes distinguishable. Only for a checkpoint trained with that feature mode. The default stays the cased tokenizer; event inputs keep their normalization. The lineage adds `:ascii-lower`, so identical weights with different features have different versions.
- **Document roles** (used by the retained NER, [news model training](../plan/model-training.md#current-candidate-choice)): `aml_ner_document_roles` with `document-roles.onnx` and `aml_ner_document_role_labels` (O and the seven roles, in tag order). The roles a form has in the whole document then correct each of its mentions. The role graph's hash joins the model version. Without the flag the original behaviour holds.
- **The event model reads one form and one sentence.** A checkpoint whose config asks for more (`aml_event_document_context` or `aml_event_caption_version`) is refused at start: no such model was kept ([why](../plan/model-training.md#from-a-diagnosis-to-a-reviewable-model-change)), and read by its sentences alone it would answer wrongly.
- **Corrections** of the tagger's known errors (`NewsModels/Corrections/TaggedEntities`), each kept only because it helped end to end ([what each gained](../plan/model-training.md#reader-rules)). The steps run in a fixed order, each reading what the steps before it left, so reordering them changes who is joined.
  - quote marks and brackets at either end of a span are not the name (「王大明」), nor is a role word before a person's name (被告王大明), when two characters or more remain
  - a one-character span is dropped, and so is an organisation ending in 戶 (帳戶, 人頭戶: an account, not an organisation)
  - a well-formed name is two to four ideographs opening with a common surname. One holding exactly one other well-formed name of three or more characters is its form (王大明等 → 王大明), while a two-character name inside a three-character one stays apart (王明, 王明華). The exception: the third character is one the rule digest cuts after a name (王明涉), or 犯 (王明犯, for the tagger only: the rule digest's list leaves it out, so 連嫌犯 is no anonymised person there)
  - any other personal span inside well-formed names, or around one of three or more characters, that all map to one person is that person's form (大明 → 王大明); one related to two people (大明 with 王大明 and 陳大明) is dropped; one related to none stays itself
  - a name of another shape (a transliterated or indigenous name, a lettered party, a Latin name) anchors itself: a shorter span inside exactly one such longer name is its form (莫伊 → 阿莫伊斯達, not the reverse)
  - a masked name is one name however its mask is written (王○○, 王ＯＯ, 王OO: [name normalization](extraction-and-normalization.md#name-normalization)); the entity is named by its ○ form whichever the tagger found first
  - an anonymised form of the rule digest (王男, 王嫌, 王某, 王姓被告 …) or a surname alone (王姓) is the person of that surname and the same role written by name (王大明, 王○○) when the tagger found exactly one. With two or more (王大明 and 王小華), with none, or with only one of another role (法官王大明 beside 王姓被告) it stays a person of its own. Two anonymised forms are never joined to each other (王姓男子 and 王姓女子 beside 王姓 stay three). The surname need not be a common one: the tagger has already read the span as a person's
  - a bare role word the tagger took for a name (被告, 告訴人, 上訴人 …) is the one person of that party when the text has exactly one, else dropped
  - a short organisation name inside exactly one longer one is its abbreviation
  - the role is the majority over all mentions of all forms; party `OTHER` becomes null
- **The Profile person.** The news is read for one known person, so the Profile's names are not left to the tagger alone.
  - When no tagged person has one of them as a form, but exactly one has a form that holds or is held by a Profile name written in the text (the tagger cut the name short or took a word too many), that person is the Profile person. The Profile's names of two or more characters written in the text become their forms, asked before the tagger's.
  - A two-character name inside a three-character one is another person (李明 in 李明華); an organisation is never taken; with no such person or several, nothing changes, so a Profile name the tagger missed altogether is still not read.
  - Measured with each labelled suspect in turn as the Profile person: [news model training](../plan/model-training.md#current-candidate-choice).
- **Entities.** Each has its name (the full name when it has several forms), its other forms, whether it is an organisation, its party, whether a form equals a Profile name, its mentions, and for a person the [identifiers](#news-digest) written next to any of its forms. The Profile person comes first, then by mentions, at most 50.
- **Events.**
  - **Which sentences are asked.** Each sentence (up to 。！？；!?; or a line break) holding a form of an entity is classified for that entity as `[CLS] form [SEP] sentence [SEP]`, with the form as written there: the sentence cut to 460 characters around the form, each occurrence of the form wrapped in `[unused1]` `[unused2]` (so the model knows whom the question is about), the whole cut to 512 tokens, as in training.
  - **The sentence after** a sentence naming a person is classified too, when it names no person (an organisation may be named), for the person named last, and only when that person is a suspect: a judgment goes on about the defendant without the name (原審判處…), while after a lawyer, an official or a victim the next sentence is not about them.
  - In a court's press release of its ruling (known as for the stage), that next sentence is classified, by name, for every suspect the sentence before names, not only the last (各處有期徒刑如附表所示, 均沒收之), still only when the person named last is a suspect. A list running on over a line break without sentence punctuation keeps gathering names; a sentence naming no suspect ends it. Designed on the 40 court releases; the news sets' predictions are unchanged. Costs: the sentence after a list goes to everyone listed even when it is about one; an unpunctuated line (a wrapped headline) joins its names to the next sentence's list; up to one more question per listed suspect per list, within the classification limit.
  - **Whole-case sentences.** A step of the whole case is written without the names (案經…移送偵辦, 全案偵查終結) or with one name for a group (王○○等5人, 等人, 等被告). So each sentence that names no suspect, or names one for a group, is also classified, by name, for every suspect it does not name. Three limits keep the step from the wrong person:
    - in a judgment that lists its defendants before 主文, only for those defendants; in a court's press release of its ruling, only for the suspects it writes somewhere as 被告 and the name, not 同案被告 or 另案被告 (a principal offender or co-actor named without 被告 is not who its 被告 sentences are about);
    - in any other text, only for a suspect who already has an event from a sentence about them; a suspect only mentioned (a contact, an accomplice tried elsewhere) gets none. A listed defendant needs no such event; dropping the condition everywhere lowers the second dev set;
    - with more than five suspects read this way, only investigation and referral count: an unnamed search, arrest or seizure in a large case is about some of them, and the text does not say which.
  - **A sentence naming another suspect** without group wording (警方將王○○移送偵辦) is classified for the other suspects too, under the first two limits, giving only investigation and referral: the referral is often everyone's, the arrest or seizure the named person's. These questions do not count towards the five suspects and come last under the classification limit.
  - **A judgment's order** (主文 up to the 事實 / 理由 heading) is written to a fixed form and is read by rule, not by the model:
    - which listed defendants it sentences (處有期徒刑, 拘役, 罰金 …, 免刑) or acquits (無罪), whom it fines (處 / 科 / 併科 … 罰金, not 易科罰金) and against whom it orders confiscation (沒收 or 追徵, not 不予 / 不 / 毋庸 / 無庸沒收);
    - the listed defendants are the suspects named before 主文; a sentence of the order naming no defendant goes on about those of the sentence before only (a confiscation written once for all after the last defendant's sentence is read as that defendant's);
    - a defendant the order sentences or acquits keeps a fine or a confiscation from the model only when the order states it for them: the reasons discuss the co-defendants' fines and confiscations and the law in general, and a whole-case question gives them to every defendant;
    - an order that does not decide the defendant (上訴駁回), a text without 主文 or without the heading after it, and every other step are left to the model.
  - **An appeal filed and dismissed** is one event, the dismissal (the annotation guideline's rule). The filing sentence (被告不服提起上訴) does not say how it ended, so the model answers both; the filed appeal is dropped when the dismissal is at least 0.95 and no less likely than it (dropping it on any dismissal loses right ones). In a court's press release of its ruling the appeal is the one it rules on, so a dismissal of at least 0.95 drops the filing however sure.
  - **The ruling below.** A court's press release of an appeal ruling restates in its opening the ruling below of the same case (被告王○○…案件，前經某地方法院…判決). A sentence with 前經 and a court within a few characters gives no prior record (the model reads 前經 as an earlier case); a prior record from any other sentence (前因, 累犯 …) stays. Cost: such a sentence is dropped even when it states a real earlier case, which the rule cannot tell apart, so that prior record is left out. It was designed and measured on the same 40 releases, so it is not validated on unseen court text.
  - **A judgment's closing formula** (a sentence ending 判決如主文 or 裁定如主文, after 據上論斷，依刑事訴訟法第…條) is not classified. It cites statutes and states no step, but the model reads them as a conviction, a fine, bail or an appeal, and would give them to the defendant before it and, as a whole-case sentence, to every defendant; the order itself is read under 主文 above. Cost: any sentence ending so is dropped, also one that states a step (a one-sentence summary of the ruling); a text whose only statement of a step were such a sentence would lose it (none on the three sets).
  - A sentence that writes an entity's forms only before 的 / 之 and a relation word (林美玲的丈夫王大明遭起訴) is not classified for that entity: it names them to say whose relative the other is (the stage rule's word list). Without it the event model gives a Profile person a relative's step.
  - **Answers as given.** Each distinct question is classified once.
  - **Checks after the model** (`AttributionChecks`, `EventOwnership`, `CountedDetention`, `SeparateBail`) change its answer in the ways below. Each works only on an input that keeps every mention marker and fits before cropping. The paired check runs on every text, every other one on prose only (neither a court's release nor a text with parsed defendant rows); the court order and appeal rules above run after all of them. A check that removes an answer does so only when every one of its conditions holds. They were selected on development data ([measurement](../plan/model-training.md#reader-rules)), and a quote can still omit the context that names the person.
    - **Paired check**: a suspect's missing investigation, referral, indictment, questioning, arrest, detention or bail is supplied from a sentence that does not name them, when the model confirms it. The model reads the naming sentence alone (below 0.40) and joined with the action sentence in each order (0.40 or more each). Its own negated or requested answer at 0.40, another suspect's name in the action sentence, or a word of another case blocks the link. Its limits: a rival is only a tagged suspect, the confirmation asks the same model, and a type without a negated or requested label has no contrary guard. It spends only the classifications left after every question.
    - **Counted group**: a missing detention is added when an earlier sentence lists all suspects once with their count, a later one affirms the detention of a named subset with the same count, and the model's own answer for the suspect reaches 0.40.
    - **A separate investigation**: an investigation supported only by whole-case answers on a clause with 另案偵辦, 另案偵查 or 另案調查 that names another suspect is removed.
    - **Custody in the present case**: in a judgment, a prior record that rests only on an unnamed account of this case's own detention, release or motion to lift detention is removed.
    - **Offence citations in judgments**: an indictment that rests only on a carried sentence citing the suspected offence (被告 … 第…條 … 罪嫌), without any word of a prosecution, is removed.
    - **Cash bail for the remaining suspects**: when a sentence says that the named suspect is detained and the rest are granted cash bail, the named suspect's bail is removed.
  - At most 1,200 classifications per article: named and carried sentences in text order, whole-case questions, sentences naming another suspect (case-only), then table rows; the paired check above uses only what is left.
  - The asking rules above (whole-case and group sentences, sentences naming another suspect, the order) were chosen on the two dev sets; the held-out test documents have not confirmed them.
  - The labels are the `NEWS_EVENT` types with `NEGATED` or `REQUESTED` where the label says so, and `PRIOR_RECORD` for a prior case (前科, 累犯), which only the model reads.
  - An organisation gets only the steps an organisation can undergo: investigation, search, indictment, conviction, fine, regulatory penalty, asset restraint and confiscation; never arrest, questioning, detention or bail.
  - In the ordinary reading over an entity's sentences a label's probability is that at least one says it (noisy-or, 1 − Π(1 − p)). A label is listed at 0.4 or more (the same bar makes a suspect "have an event" for the whole-case limit above), with that probability rounded to two places and the sentence most likely to say it, at most 200 characters and never cut inside a surrogate pair; ordered by probability. The bar is [measured](../plan/model-training.md#reader-rules) (0.35 to 0.50 score alike). The limits set by a question's shape (an organisation's steps, the five-suspect and case-only limits) and the ruling-below rule are applied while the answers are aggregated, so an answer they exclude adds nothing to a label's probability.
- **Time.** On the PoC machine (12 cores, under other load) tagging takes about 1 s per 1,000 characters and each event classification about 65 ms: 3 to 5 s for a 2,000-character article, up to about 30 s for a long judgment, within a job's `Batch:Timeout`. A text with many suspects can reach the 1,200-classification limit, about 80 s more, which with a long text comes close to the default timeout. Event pairs run one at a time, which on a CPU is faster than padded batches. The models rerun on every re-analysis. The [paired evidence](#paired-evidence-opt-in), when set, adds its own calls within the same `Batch:Timeout`.
- **Tried and left out**: [news model training](../plan/model-training.md#what-was-tried-and-left-out).
- **Lineage.** `newsModelVersion` in the revision's lineage names both model files by the first 12 hex digits of their SHA-256, each followed by the input options in force (such as `:ascii-lower`), when the models read an article of an alert; else it is null.
- **On a Case.** With and without the models the same Case is equal in every stored value except the readout and `newsModelVersion`, even when the model says something the text does not ([NewsModelCaseTests](../../tests/Aml.Tests/Integration/Cases/NewsModelCaseTests.cs), which also reads made-up reports with the trained models when `AML_NEWS_MODELS` is set).
- **Measured.** The repository ships no news models and sets no `NewsModels:Directory`; a deployment supplies the pair. The retained pair against the three acceptance gates: [news model training](../plan/model-training.md#current-candidate-choice).
- A parsed defendant row reuses the words the text's questions already asked about, so its answer replaces a listed label only when it is stronger and is never added to the sentences' probability; a row whose name is only a form merged into a different name is not asked.

#### Paired evidence (opt-in)

An optional second reading of the events, off by default ([why](../decisions.md#sources-and-list-types)). It asks further models which person each event is about and then decides which events each person lists ([measured](../plan/model-training.md#news-models)). It runs only when `NewsModels:EvidenceDirectory` is set. The code is under `Core/PublicTextReading/NewsModels/` (`Participants`, `Owners`, `SuspectClauses`, `CrossSentence`, `EvidenceTerms`, and `PairedEvidence`, whose `PairedEvidenceReading` is the entry); the models are behind the port `Asking/EvidenceModels/IEventEvidenceModels`.

- **Setting.** `NewsModels:EvidenceDirectory`, unset by default, is read only with `NewsModels:Directory` (set alone it fails the host's start) and only with an event model that reads sentences alone. The news model's version then ends ` evidence:` and the first 12 hex digits of the manifest's SHA-256.
- **The directory** holds `embedding.onnx` (the token encoder), `earlier-context.onnx`, `subject-reader.onnx`, `cast-reader.onnx`, `participants.onnx` (rows of 2,430 values), `earlier-participants.onnx` (rows of 117), `owner.onnx` (rows of 122 features), `addition.json` (the addition scorer: `nets`, two networks of 50 inputs, 24 tanh units and one sigmoid output, scored as their mean; `add`, its bar) and the manifest `evidence.json`: `{"files": {"<file>": "<SHA-256>", …}, "pair": {"ner": "<SHA-256 of ner/model.onnx>", "ev": "<SHA-256 of ev/model.onnx>"}}`. On load every file and the pair's two models are hashed and compared; a missing file, a missing entry, another hash, or a manifest or `addition.json` not of this form stops the load, naming the file. The bundle lies outside the repository, as the pair does.
- **Inputs.** Each model must declare exactly the inputs and float outputs the adapter reads; anything else stops the load, naming its file. The features, their order, the word lists, the label order (`EvidenceTerms/EventLabels`), the token windows and every cut are what the models were trained with, so a change to any of them needs new models. Two traps: the order of the groups in `WordClasses.Lexical` is the trained class numbering, so a group may be neither moved, inserted nor removed; and a word group of `SentenceMarks.Words` that gives no mark still keeps a marking word that overlaps it from being read (不服 in 不服刑事判決 keeps 服刑 from marking an earlier case).
- **Parity.** `OnnxEventEvidenceParityTests` runs only where `AML_NEWS_MODELS` (the pair), `AML_EVENT_EVIDENCE` (this directory) and `AML_EVENT_EVIDENCE_PARITY` (the answers exported beside the models: `participants.bin`, `owner.bin`, `addition.bin`, `subject-reader.bin`/`.jsonl`, `cast-reader.bin`/`.jsonl`, `earlier-context.bin`/`.jsonl`) are set; the first two alone run the check that a text gives one vector of 768 a token and that the version names the bundle. Each model's answers on the exported inputs are compared with the exported answers, by the largest difference and by how many fall on the other side of a cut.
- **What it decides.** With Profile names, the events of the Profile person; without, those of every entity alone. A label is listed when enough of the readings agree that it is the person's (`EventSettlement`, `SubjectEvidence`). A listed label the person did not keep is removed. A decided label nobody lists is added, with the highest probability of the evidence that admits it, never under 0.40 (so it is not always a measured probability), and a sentence of the text as its quote; without a quote it is not added.
- **The cast reader** is given a code for each named person. Past 3,600 names, or with two roster entities of one name, the cast reader is not asked.
- **Failures.** Every failure of a model call is `InvalidDataException`, the port's one declared failure. A shared input that fails or has an unexpected shape leaves the whole document read again without the evidence. A person whose own inputs fail keeps what the ordinary reading listed.
- **Cost.** Beyond the reading's 1,200 questions: at most 12 re-reads and 480 clause windows a document (past them the later ones are not asked, and the rest is read as usual), and one input a distinct sentence and person for each reader. Past a size in `EvidenceTerms/EvidenceBounds` (32,768 tokens, 200,000 occurrence rows, 1,200 scope questions, 2,000 inputs of one person) the document is read without the evidence.
- **Time.** Tens of seconds a document on six cores, minutes for a long one ([measured](../plan/model-training.md#news-models)). The worst case is a document the evidence cannot read: its events are listed a second time from the same answers, after whatever the evidence asked before it stopped.

## Disposition recommendation

`Cases/Assessment/DispositionPolicy` makes the recommendation by [the Article 22 rules](../domain/screening-and-sources.md#disposition-recommendation). Its result (`recommendation`, reason codes, and each triggered check as a code in `pendingVerifications`) is on every alert and in the explanation's conclusion, with `advisory: true` ([DispositionRecommendation](pipeline-api-and-batch.md#dispositionrecommendation)). ① is exercised by AUG-03-01, ② by AUG-02-13 ([augmented cases](../plan/poc-delivery-plan.md#augmented-cases)), the 2026-10-14 flag by GC-12; what awaits the bank is [open](../plan/open-questions.md#article-22).
