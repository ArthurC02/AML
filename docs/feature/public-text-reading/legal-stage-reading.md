# Legal stage reading

Decided here: how the rules read one person's legal stage from a judgment, a court's press release or a report.
Code: `Core/PublicTextReading/Stages/Rules/LegalStageReading.FromNews`.
Beside it: what a stage means and how the readers vote is [legal stage](../../domain/legal-stage.md); the models that read it too are [stage readers](stage-readers.md).

## How it is built

- Three layers, each using only those before it, so a change of one kind touches one layer: the words (`Wording/StageGlossary`, no pattern syntax), the patterns built from them (`Wording/StagePatterns`), and the two kinds of text (`Rules/`).
- `RulingText` parses a judgment or a court's release and tries its rules in order; the first that speaks gives the stage. A text that is neither, or whose order says nothing of the person, is read by `ReportText`.
- The rule that gave the stage is the condition's `legalStageBasis` (`StageBasis`, codes in `ReadingCodes`). It is null exactly when the stage is UNKNOWN, save a vote.
- Every reader meets text and names in [one form](../parties-and-lists/text-cleaning.md) (full-width letters, compatibility ideographs, simplified characters), so no rule here handles a writing variant.
- `NamedPersons/Surnames` is also an input of the trained stage classifier and of `tools/data/pseudonymise.py`: a change to it changes what the model is given.

## Adding a form

- A new form is one of four changes, in rising cost: a word of the glossary, a pattern of an existing rule, a guard, or a new rule with its place in the order, its code in `StageBasis` and its row in the code table.
- Each comes with rows of the theory `Legal_stage_from_news` in `NewsConditionTests` (a new rule also with one of `Legal_stage_basis_from_news`), counter-examples included, and is measured on the [labelled sets](../../models/stage-models.md) before and after.
- A rule stays only if removing it lowers a measured set's precision under the vote. By that test there is no rule for quotes, reported speech, a fraudster's story, asides, relatives and bystanders, modals and negations, tables, probation, or a wanted notice in a report. Do not add them back without a measurement.
- The order under its heading is kept though the vote does not need it, because a Golden Case does (AUG-02-22).
- Without both stage models the stage is read less well, most of all on court releases.

## A judgment's order

- The order is the lines from 主文 to the 事實 / 理由 heading, a numbered one (一、犯罪事實) included, 40 lines at most. It wins over the rest of the text; text after it that overturns it is not read.
- A sentence said of the person in any part (處有期徒刑, 拘役, 罰金, 無期徒刑, 死刑, 免刑, 應執行…, a penalty by reference such as 處如附表一所示之刑) is CONVICTED; else 無罪 is ACQUITTED.
- Only a sentence with the person as its subject counts: from the clause their name opens, alone or in a list of names (林美玲、王大明均無罪), to the end of the sentence. A co-defendant's own sentence, an offence against the person, and a revoked part of an earlier judgment are therefore not theirs.
- 無罪部分 that the order revokes is no outcome. 林美玲無罪部分，檢察官上訴駁回 upholds the acquittal and is ACQUITTED.
- An order that says neither (免訴, 公訴不受理, 上訴駁回) gives no outcome, and the report rules go on.
- **Listed defendants.** Whoever stands before 主文 on a 被告 line, or on the lines after it up to the next party's line (counsel, agent, prosecutor and so on), is a defendant.
- **The only defendant.** Where the 被告 blocks hold one line in all and it is the person's, the order's bare 被告 is that person. Outside the order a bare 被告 names nobody.
- Codes of an anonymised judgment (A03犯…) are read as nobody's name.
- Known limit, held by no test: a co-defendant's clause after the person's in the same sentence is read as theirs (王大明無罪，林美玲處有期徒刑一年 is CONVICTED for 王大明).
- Known limit: a co-defendant of the same surname is not told apart.

## A court's press release

- It is known by an order heading of its own, or within its first 8 lines by the court's own voice: 本院 with a case number and 宣判 or 判決, or a text opening with the court's name, the case number and 宣判. A report may cite a court and a case number but never says 本院; it is read as a report.
- The heading is a line of its own: 主文 with its variants (壹、判決主文：, 主文要旨, 本院判決主文:), or 判決結論 / 判決結果 only with its item number, since without it the line may be a report's own.
- What stands under the heading, to the next heading of its series, is read first. A release without one, or silent there about the person, is read whole (400 lines at most).
- It is read as a judgment's order is, with these differences:
  - A line that ends no sentence runs on into the next, since a page may break a line inside a name. It does not run on into a new item, from a heading, from a table cell, or after a bracketed note that follows a full stop.
  - ； joins outcomes inside an item and is read as a comma.
  - The ruling may stand in running text, so 判決, 改判 or 認 may come before the name, after 本院, 合議庭 or 國民法官法庭 or not; never 原判決 or 一審判決, which recall the ruling below.
  - Its defendants are those its opening writes as 被告 and the name. The person is the only one when every 被告 of the opening is followed by one of their names, with no 等, 、, 及 or 與 after it.
  - A name followed by a bracket saying the person is tried elsewhere (（本院審理中）, （另行審結）) is not this ruling's subject.
  - **Sentenced by row number.** The text writes the person with a bracketed number (張文華（編號3）) and a sentence of the order covers that number in brackets (（編號2至3）): CONVICTED. An unbracketed number (附表編號2 of an exhibit) does not count, nor a sentence that also says 無罪, 原審, 第一審, 上訴 or 前經.
  - **Proceeds confiscated.** 張文華犯罪所得…沒收 or 追徵 under the heading is CONVICTED, since proceeds are taken from the person convicted. Not in a sentence with 參與人, 第三人, 無罪, 不予沒收, 不另為沒收, 已發還, 駁回 or 聲請. Not read in a judgment.
- Not read in a release: an appeal's outcome (上訴駁回 says nothing of the one below), a table of defendants one cell a line, an item that goes on without a subject, probation, outcomes joined inside one clause, a bracketed alias inside a list of names, and masked forms that several defendants share (王○○).
- Known limits: a penalty the prosecutor asks for under the heading is read as a sentence, and a release without a heading that goes on to recall the indictment after its outcome ends on the indictment.

## Others a judgment names

- A witness, a victim, an account holder or an accomplice tried elsewhere gets a stage keyword only from the clause naming them: the judgment's subjectless 起訴 is its defendants', and 調查 or 偵辦 in the text does not make them ALLEGED.
- 共犯張文華業經另案起訴 is still theirs.

## A report

- It is read sentence by sentence and clause by clause; the last stage keyword of a clause is its stage, and the last stage of the text wins. A clause ending with 宣判 is read with the next one.
- A sentence names the person when it holds one of the Profile's names of two or more characters.
- **A clause opening with 同案** that does not name the person speaks of a co-defendant: no keyword is the person's from it to the next clause of the sentence naming them. A co-defendant written any other way (與同案被告李小四共同…, 共犯李小四則…) is read as any other clause.
- **DISMISSED and INDICTED count in any clause**, also in a sentence that does not name the person, outside a judgment's bystander: a subjectless 檢方已起訴 or a collective 起訴七人 is the person's (GC-12). 不起訴 and 緩起訴 are never INDICTED; 聲請簡易判決處刑 is; 审查起诉 is not, since the mainland prosecutor still examines whether to indict.
- **提起公訴, a conviction and an acquittal count only in a sentence naming the person**, so a co-defendant's sentence is not the subject's.
- **A text that never writes one of the Profile's names** (a prosecutors' release writing 張姓男子) is about them as a whole, so 提起公訴 counts in any sentence outside a judgment's bystander. The cost: an indictment of someone unrelated is read as theirs.
- 判 counts with the penalty itself (判張文華有期徒刑三年, 判1年6月); 審判, 裁判, 談判, 誤判, 研判 and 判賠 are other words. For an acquittal 堅稱無罪 is a claim, 應判無罪 a plea, 無罪推定 a presumption, 撤銷無罪判決 no acquittal.
- 通緝 is no stage here. In the rules WANTED comes only from an active official wanted list (`STAGE_OFFICIAL_WANTED_LIST`); a wanted notice in the news is left to the models and the reviewer.
- **ALLEGED** is considered when no stage was read: 偵辦 or 調查 in the text, and a sentence naming the person that says they are under suspicion, names a step or a role (`SuspicionWords`) or lists them in a group (…等9名). Someone named only as a counterpart in the facts stays UNKNOWN; a text that never writes their name keeps ALLEGED.

Known limits, which the vote covers and the rules alone do not (none of the examples is a test row):

- A modal, request, negation or question before a keyword is not read: 恐遭起訴 reads INDICTED, 最重可判處 CONVICTED.
- Quoted speech, asides, relatives, victims and witnesses are read as the rest of the text: 檢方已起訴王大明。被害人李小四表示遭騙。 and 李小四的丈夫王大明遭檢方起訴。 both read INDICTED for 李小四. Such a stage is a statement for the reviewer and changes no result.
- A sentence not naming the person can replace a stage that one naming them told: 王大明遭判刑。檢方另起訴李小四。 reads INDICTED for 王大明.

## Traps of the patterns and words

- `DefendantLine` and `OrderSubject` must stay non-backtracking: their parts overlap (上訴人即 is also 上訴人 + 即; 及 and 與 are also ideographs of a name), and a backtracking engine tries every split of a long run. That engine takes no lookaround, so `OrderSubject` lets a bare item number take its own space.
- A word added to `ConvictionWords` must not also stand for a request or a penalty range, and one added to `AcquittalRulingVerbs` must not be a verb of claiming (堅稱): a request would read as CONVICTED, a claim of innocence as ACQUITTED.
- A counsel kind missing from `CounselKinds` lets the counsel's names run on as defendants; a role in `OtherPartyRoles` that is the defendant's own cuts their block short; a word in `OpeningGoesOnWords` that may begin a name drops that defendant.
- No word of `Penalties` may begin another, because some patterns use the list in another order. In `DefendantLinePrefixes` a longer word stands before the word it begins with (上訴人即 before 上訴人).

## Cost

- A document is read once per Profile person it is attached to, so a Case's cost grows with its candidates.
- `LegalStageCostTests` catches a reading turned mostly quadratic or several times slower. No test reads hostile shapes (a million repeated names or keywords) through the stage reading.
