# Watchlist and Adverse Information Screening

> Module: Source Screening and Risk Assessment. The [disposition recommendation](#disposition-recommendation) follows the bank's operating procedure Article 22 and the legacy name-screening rules ([decisions: identity and identification](../decisions.md#identity-and-identification)).

## Scope

This document covers:

- the list types, and how a Profile's list type is determined from its flags and category;
- the source condition of each list type: Sanction, PEP/RCA, official lists and adverse news (including court rulings);
- the legal stage read from attached news, and its three readers;
- the news digest and the news models;
- the advisory Article 22 recommendation and the verification records.

The rules this document builds (the list types and their determination, the source condition of each list type, the legal stage and its vote, AML relevance, the combination with identity and the Article 22 recommendation) have their home in [screening and sources](../domain/screening-and-sources.md); this document says how they are built. Identity is decided separately ([identity adjudication](identity-adjudication.md)).

## List types

The list types and the rule that a Profile can carry several: [screening and sources: list types](../domain/screening-and-sources.md#list-types); their values: [glossary: states](../domain/glossary.md#states).

## List-type determination

### Flags and category

The rule has its home in [screening and sources: flags and category](../domain/screening-and-sources.md#flags-and-category). How it is built: `SourceConditions` reads the flags per candidate row (`SourceValues.Flag`, [source flags](extraction-and-normalization.md#source-flags)) and merges them per Profile.

The column order is assumed until the bank confirms it ([open questions](../plan/open-questions.md#data-and-source)): … 理由, Is RCA?, Name Property, PEP, 黑名單, 負面新聞. The samples stop at Is RCA?, so their PEP, 黑名單 and 負面新聞 flags are MISSING and the category mapping below applies.

### Category mapping

The mapping table and its rules have their home in [screening and sources: category mapping](../domain/screening-and-sources.md#category-mapping). `BANK_INTERNAL_LIST` is produced by no mapping because no export field marks a bank-internal list yet ([open questions](../plan/open-questions.md#data-and-source)).

### RCA

The list type RCA is not the Case's related party ([glossary](../domain/glossary.md#terms)); its scope: [screening and sources: RCA relationship scope](../domain/screening-and-sources.md#rca-relationship-scope).

### Received page

The conditions of a received page's person and of a firm its judgment names have their home in [screening and sources: a received page's person](../domain/screening-and-sources.md#a-received-pages-person) and [a firm named on a received page](../domain/screening-and-sources.md#a-firm-named-on-a-received-page). How they are built: the person's condition has basis `PAGE_READING` (`SourceConditions.FromPage`, [external sources](external-sources.md#matched-against-the-customer), where 證人 is [measured](external-sources.md#matched-against-the-customer)); the firm's has basis `PAGE_JUDGMENT` (`SourceConditions.FromPageJudgment`, [a firm named on a received page](external-sources.md#a-firm-named-on-a-received-page)). The stored page person does not carry the three relevance facts, so they are still read from the pinned page text when the Case is analysed (`CaseAnalyzer.PageHit`), the one text read of a source condition at Case time.

### Reason codes

| Code | Meaning |
|---|---|
| `PAGE_PERSON_NOT_SUSPECT` | a received page's person read as a victim or official (not a witness), with no suspect's word; NOT_HIT |
| `PAGE_STAGE_NOT_READ` | a received page's suspect with no stage read and no stage code saying why; UNKNOWN |
| `PAGE_FIRM_STAGE_NOT_READ` | a firm a received page's judgment names, on a page judged negative; its stage is not read; UNKNOWN |
| `PAGE_JUDGED_NOT_NEGATIVE` | a firm on a page judged `NOT_NEGATIVE` (a guard: the judgment gives such a page no parties); NOT_HIT |
| `FLAG_UNPARSEABLE` | a flag value could not be read; UNKNOWN |
| `FLAG_CATEGORY_CONFLICT` | a flag contradicts the category; the flag wins, except that 黑名單 = NO against a Sanction category or an entry naming a sanction not shown to be out of force, and `Is RCA? = NO` against an RCA category, give that condition UNKNOWN |
| `OFFICIAL_LIST_ENTRY_NOT_ACTIVE` | see [other official list condition](../domain/screening-and-sources.md#other-official-list-condition) |
| `BLACKLIST_TYPE_UNDECIDED` | 黑名單 = YES, but the source fields do not decide the list type |
| `IS_RCA_FLAG` | the RCA condition comes from `Is RCA? = YES` |
| `UNMAPPED_CATEGORY` | the category has no list type, or [nothing the list gives decides a condition](../domain/screening-and-sources.md#flags-and-category); UNKNOWN for review |
| `SANCTION_MEASURE_NOT_CONFIRMED` | see [Sanction condition](../domain/screening-and-sources.md#sanction-condition) |
| `RCA_OUTSIDE_STATUTORY_SCOPE` | see [RCA relationship scope](../domain/screening-and-sources.md#rca-relationship-scope) |
| `STAGE_READERS_DISAGREE` | the readers that answered read different stages; a reviewer reads the stage in the news ([three readers](#three-readers)) |
| `STAGE_READER_NO_ANSWER` | the missing-answer indicator: a configured stage model's answer is missing; stage UNKNOWN without a basis ([three readers](#three-readers)) |
| `STAGE_NEWS_ITEMS_DIFFER` | the Profile's news items read different stages; stage UNKNOWN without a basis ([several news items](#several-news-items)) |
| `STAGE_SECOND_LOOK_CONFIRMED` | the second look confirmed the stage the two stage models agreed on against the rules ([three readers](#three-readers)) |

## Risk categories

The risk categories, and which of them only the [news digest](#news-digest) gives: [screening and sources: risk categories](../domain/screening-and-sources.md#risk-categories).

## Policy responsibilities

Each condition is a [SourceConditionResult](pipeline-api-and-batch.md#sourceconditionresult); the rule of each has its home in [screening and sources: conditions by list type](../domain/screening-and-sources.md#conditions-by-list-type).

### Sanction condition

The rule has its home in [screening and sources: Sanction condition](../domain/screening-and-sources.md#sanction-condition). The status is set by `SourceConditions.Sanction`, inside `SourceConditions.Shape`, from the Profile's official-list entry (`OfficialListEntry`), which holds the issuing authority, the list name, its status and the alleged offence. The condition (`SourceCondition`) carries the list name as `program` and the authority as `jurisdiction`. Not built: a list or measure identifier, the subject type, effective dates, addition, change, removal and expiry facts, the source version and evidence of the measure, `effectiveStatus` and `evidenceRefs`.

### Other official list condition

The rule has its home in [screening and sources: other official list condition](../domain/screening-and-sources.md#other-official-list-condition).

### PEP and RCA condition

The rule, the PEP types and what a PEP source describes have their home in [screening and sources: PEP and RCA condition](../domain/screening-and-sources.md#pep-and-rca-condition). The condition carries the PEP type as `pepType` (`PepScope.PepType`), read from the PEP or RCA category's subcategory text, a heuristic until GC-04 validates the approved PEP role and relationship fields.

#### PEP source attributes

What a PEP source describes: [screening and sources: PEP and RCA condition](../domain/screening-and-sources.md#pep-and-rca-condition).

#### Former PEP

The rule has its home in [screening and sources: former PEP](../domain/screening-and-sources.md#former-pep). The analysis date is the bank's local date (`Analysis:TimeZone`, default Asia/Taipei) of the analysing service's clock when the revision is made, kept in the revision's lineage as `asOf` ([real dates](identity-adjudication.md#real-dates)). The approved PEP role fields that would narrow the roles counted are to arrive with GC-04.

#### RCA relationship scope

The rule has its home in [screening and sources: RCA relationship scope](../domain/screening-and-sources.md#rca-relationship-scope). The relations read beyond the statutory scope: cousin, uncle, aunt, nephew, niece, grandparent or grandchild, and the Chinese terms for 堂/表 relatives (堂兄, 堂弟, 堂姊, 堂姐, 堂妹, 堂哥, 堂嫂, 堂伯, 表兄, 表弟, 表姊, 表姐, 表妹, 表哥, 表嫂, 表伯, 表親; 堂 or 表 alone is not read, since 代表 holds it), 叔, 伯父, 伯母, 姑, 舅, 姨, 姪, 甥, 祖父母, 孫, matched inside longer text (舅母, 堂叔, 姑婆 …). The forms that name, or can name, the spouse's sibling (小叔, 小姑, 大姑, 小舅, 大舅, 小姨, 大姨, so also 小舅子, 大姨子 …) are removed from the subcategory text first, unless 媽, 母, 父, 丈, 公 or 婆 follows (大舅媽, 大姑丈 stay flagged); a form that can also name a parent's sibling (大舅, 大姑) is removed with them ([the spouse's siblings rule](../domain/screening-and-sources.md#rca-relationship-scope)). Any other out-of-scope term in the same text still flags it. The relation words are a heuristic until approved relationship fields are validated by GC-04.

### Official list condition

The rule has its home in [screening and sources: official wanted list condition](../domain/screening-and-sources.md#official-wanted-list-condition). `SourceConditions.Shape` reads the Profile's official-list entry (authority, list name, status, alleged offence; a decision number or date is not read); the wanted list's stage has basis `STAGE_OFFICIAL_WANTED_LIST` (GC-03).

### AML relevance of adverse news

The rule, what UNRELATED requires and what predicate conduct is, has its home in [screening and sources: AML relevance of adverse news](../domain/screening-and-sources.md#aml-relevance-of-adverse-news). How it is read:

`PredicateOffences.Relevance` weighs approved source classifications and keywords. `AmlRelevanceStated` reads the rule's three facts once, into the [stage reading](#several-news-items); `PredicateOffences.Relevance` reads no text. It sets `amlRelevance` (GC-02 and GC-11 stay UNCERTAIN). UNRELATED is a keyword heuristic on controlled conduct lists, pending an approved extraction validated by a Golden Case.

- A dateline is read in forms such as 〔記者…／台北報導〕 and 中央社台北6日電, or the Profile's `Country of Reported Allegation` stands for it.
- The non-predicate conduct words: 酒駕, 酒後駕車, 交通事故, 過失傷害, 傷害罪, 妨害名譽, 誹謗, 公然侮辱, 性騷擾, 家暴, drunk driving, defamation, traffic accident.
- The predicate words beside the controlled list: grievous bodily harm as 重傷害, 重傷罪 (so a 重傷害罪 is predicate conduct though it holds 傷害罪); arson as 縱火, 放火, arson; extortion of property as 恐嚇取財, 恐嚇得利, 勒索; sexual offences as 強制性交, 強制猥褻, 性侵, sexual assault, rape.

The [one table](../domain/screening-and-sources.md#aml-relevance-of-adverse-news) with the [news digest](#news-digest) is built as `PublicTextReading/ProcedureEvents/OffenceWords.Table`, so a text whose digest reads, say, a CORRUPTION event for 圖利 is never UNRELATED; the list adds wider and English forms the digest does not read as offences (詐取, 恐怖, 加重妨害自由, 加重剝奪, 擄人, 凌虐, 銀行法, 不實發票, 偽造, 槍砲, 證交法, 著作權, 商標, fraud …). 恐嚇 followed in the same sentence, within 20 characters, by a property word (財, 款, 錢, 得利, 金, 元, 贖) is extortion of property (刑法 346) and so predicate conduct: 恐嚇取款, 恐嚇被害人交付財物, 以恐嚇手段取財. An offence word without a category (公共危險, 賭博, 傷害, 恐嚇, 妨害自由) is no predicate conduct otherwise. Words are matched inside longer text, so a short list of everyday words that hold an offence word but name no offence (企圖利用, 意圖利用, 自行車手, 賽車手, 情緒勒索, 道德綁架) is blanked out before both the digest and this list match: 企圖利用媒體 is no 圖利, 自行車手 no 車手. An English word of these lists (the predicate, consequence and non-predicate ones alike) must start a word, ignoring case, and may run on: skills holds no kills, scraped no rape, Carson no arson, while kidnapped and firearms count; a CJK character before it counts as a word start.

The serious-consequence markers ([the rule](../domain/screening-and-sources.md#aml-relevance-of-adverse-news)) are read as 致死, 致人於死, 致重傷, 逃逸, 撞死, 撞斃, 輾斃, 身亡, 喪命, hit-and-run, death, killed, kills.

### Review priority and what is not yet shown

The review priority of Sanction, PEP and RCA pairs has its home in [screening and sources: review priority](../domain/screening-and-sources.md#review-priority).

- A wrong automatic NO_MATCH on a sanctioned person is the most expensive error the system can make ([decisions: identity and identification](../decisions.md#identity-and-identification)). NO_MATCH comes only from the validated [hard conflicts](identity-adjudication.md#hard-conflict-gate), with the gate's downgrades, and from the guarded [match weight](identity-adjudication.md#calibration-weight) once its parameter set has a lower threshold (the default set has none).
- Not yet shown: GC-05 (Sanction acceptance) and GC-04 (PEP acceptance) are not validated, so a NO_HIT on these list types rests on the hard-conflict rules alone (and, with a lower threshold, on the match weight's guards). What the rules are not checked on is [open](../plan/open-questions.md#identity-policy).
- A foreign PEP hit on a non-Taiwanese subject may receive the [Article 22 ① presumption](../domain/screening-and-sources.md#article-22-1-foreign-pep-presumption).
- The pending checks a PEP or RCA condition triggers are listed under [verification records](../domain/screening-and-sources.md#verification-records).

## Subject attribution

The rule has its home in [screening and sources: subject attribution](../domain/screening-and-sources.md#subject-attribution). That bank-internal list notes are not read stays an [open question](../plan/open-questions.md#data-and-source).

## Legal/procedural stage

The stage values and what a stage says have their home in [screening and sources: legal stage](../domain/screening-and-sources.md#legal-stage); delivered judgment in the [glossary](../domain/glossary.md#terms). The sections below say how the stage is read.

### Stage from attached news

The ADVERSE_MEDIA stage is read from the attached news by a keyword heuristic, and from a judgment's order by its fixed form. Both await a judgment Golden Case; until then they are checked on augmented cases (AUG-02-22) and made-up reports.

**How the stage reading is built.** The code is in `Core/PublicTextReading/Stages/`, one concern a file and a folder a layer (`Wording/`, `Forms/`, `Rules/`, each using only those before it), so a change of one kind touches one place. What a text's other readers share with it sits before it, in `Core/PublicTextReading/Sentences/`: `SentenceText` (sentences and clauses, names, the modal, negation, passive and relation mechanics), its words `SentenceWords` (negations, passives, modals, relation words, the name limit, which the stage rules read too) and its patterns `SentencePatterns` (quoted speech, a relation after 的 / 之); the news digest, the procedure events and the news models' reading use them.

- **Volatile parameters**, `Wording/StageGlossary`: penalty names, dismissal words, words of suspicion and investigation, a ruling's party lines and headings, and the line limits. The common surnames that the news digest's name readers, the news models' reading and the stage classifier check live with the name reading in `NamedPersons/Surnames`; the data tools' pseudonymiser (`tools/data/pseudonymise.py`) finds that one declaration under `src/Aml.Core/PublicTextReading/`. Each word list is plain words separated by `|`, no pattern syntax (a test keeps it so). Each entry says what the words mean, which pattern or rule uses them, and what a wrong word would do. Own version: `stage-glossary-6`. It stays in the code, so a pattern built from it is checked at build time and one commit fixes the words a decision was made with; it is shaped so it could be kept outside the code as a glossary.
- **Patterns**, `Wording/StagePatterns`: every regular expression, named and grouped by what it recognises (the kind of text and its order, the parties, a sentence of the order and whose it is, guards for what looks like an outcome and is not, row numbers), composed from the glossary's lists. A pattern with structure of its own (判, a name, then a penalty; what may not stand before 稱) is a pattern, not a glossary entry.
- **Technical logic**, reading form, never meaning, in `Forms/`: `RulingForm` (a ruling's kind, order block, defendants, wrapped lines, the clauses with the person as subject); `ReportForm` (whose a report's sentence and clause are), with the data they produce (`RulingText`, the parsed ruling; `SentenceScope`, `ClauseScope`).
- **Structure**, data only: `StageTypes` at the root (the stage, a reading, a reader's result, the codes `StageBasis`); in `Rules/` a rule (`StageRule<T>`: a code and a function to a stage or nothing) and a ruling's result (`RulingResult`).
- **Business logic**, what a found form means, in `Rules/`: `RulingRules` (the four readers of a ruling), `ReportRules` (the one transition of a report, the closing decision). A rule is named patterns and form readers giving a stage, with its legal reason in its comment.
- **Orchestration**, `Rules/RulingReading` and `Rules/LegalStageReading`: the entry points, the ordered rule lists and the sentence and clause loop; no pattern and no word.

Both readings are decision lists: a text read once into a context value, then an ordered list of rules of which the first that speaks wins (`DecisionList.FirstOf`, with its code). `LegalStageReading.FromNews` reads a report and asks `RulingReading.Read` for a judgment's or release's order, which wins. The news digest uses the same glossary, patterns and text mechanics. `SourceConditions` holds only the list types and source conditions.

- *A ruling* (`RulingReading`): `RulingForm.Parse` reads the text once into what every rule needs: judgment or court's release, the lines under the order's heading, the whole text, the person's names (with 被告 when they are the only defendant), and whether they are a defendant. A text that is neither gives no reading. Then the readers in `Readers` order, each one way a ruling tells a person's outcome: the order under its heading, the whole release, proceeds confiscated, sentenced by row number. The first that speaks gives the stage; the readers do not know of each other.
- *A report* (`LegalStageReading`) is read sentence by sentence (`SentenceScope`: does it name the person, may its steps be theirs) and clause by clause. In each clause the `Transitions` are the rules (one is left, the stage keyword); the last stage read stands. The closing decision puts the ruling's order first, then ALLEGED.

**Which rule gave the stage.** Every rule has a code (kind `LEGAL_STAGE_BASIS` in `/api/codes`, constants in `StageBasis`), and so do the closing decisions. The condition carries the code of the rule that gave its stage as `legalStageBasis`: the ruling reader that spoke first when the order wins, else the transition that last set the stage, else the closing decision. It is null exactly when the stage is UNKNOWN, save a vote of the [three readers](#three-readers). The explanation shows it beside the stage: `法律階段 CONVICTED（依據：主文沒收犯罪所得（STAGE_PROCEEDS_CONFISCATED））`. Decisions use only `DecisionList.FirstOf`.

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

**A new form**, of a ruling or of a report, is one of four changes, in rising cost: a word of the glossary, a pattern of an existing rule, a guard, or a new rule with its place in its list and its code in `StageBasis` and the catalog. Each comes with rows of the `legal_stage_from_news` theory (a new rule also with one of `legal_stage_basis_from_news`), counter-examples included, and is measured on the labelled sets before and after.

**A judgment's order.**

- When the text has a 主文 line, the lines from it to the 事實 / 理由 heading are the order. A numbered heading (一、犯罪事實) ends the order too; the order is read for 40 lines at most, heading or not (a court's release under its heading: 400).
- What the order says of the Profile person is the stage: a sentence (處有期徒刑, 拘役, 罰金, 無期徒刑, 死刑, 免刑) in any part is CONVICTED, else 無罪 is ACQUITTED.
- Only a sentence where the person is the subject counts: from the clause their name opens (alone or in a list of names: 林美玲、王大明均無罪) to the end of that sentence. So these are never theirs:
  - a co-defendant's sentence or acquittal in a sentence of its own (林美玲處有期徒刑一年。王大明無罪。);
  - an offence against them (王大明對林美玲犯詐欺取財罪，處…);
  - a part of an earlier judgment being revoked (原判決關於林美玲處有期徒刑部分撤銷).
- A known limit: a co-defendant's clause after the person's in the same sentence is read as theirs (王大明無罪，林美玲處有期徒刑一年 is CONVICTED for 王大明).
- Order forms read as well: an item number before the name (一、林美玲犯…), a penalty given by reference (處如附表一所示之刑, 處如本院附表編號1所示之刑), and names written in full-width letters or digits or with a compatibility ideograph where the Profile writes them otherwise (or the reverse): every reader of news and page text meets the text and the names in their [reading fold](extraction-and-normalization.md#text-cleaning).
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
  - Such a stage is a statement for the reviewer, which changes no result ([an adverse-media condition is HIT whatever its stage](../domain/screening-and-sources.md#legal-stage)); only `legalStage` / `legalStageBasis`, the 法律階段 line and the stored hit's stage change.
- DISMISSED and INDICTED count in any clause outside a judgment's bystander: a subjectless 檢方已起訴 or a collective 起訴七人 (GC-12) is the person's.
  - DISMISSED: 不起訴, 緩起訴, 撤回起訴, 撤回公訴, 不予起訴, 免予起訴; never INDICTED.
  - INDICTED: 起訴, not right after 不, 緩, 撤回 or 予, and not 起訴罪名 / 起訴法條; 聲請簡易判決處刑, the summary form.
- 提起公訴 (not after 不, 不予, 未 or 未經), a conviction and an acquittal count only in a sentence naming the Profile person: a co-defendant's sentence is not the subject's (GC-12). A text that never writes one of the Profile's names (a prosecutors' release writing 張姓男子) is about them as a whole, so its 提起公訴 counts in any sentence outside a judgment's bystander. The cost: in such a text an indictment of someone unrelated is read as the Profile person's, as the whole-text reading already does.
  - CONVICTED: 判處, 判刑, 判決有罪, 有罪確定, and 判 with the penalty itself, as reports write it: 判張文華有期徒刑三年, 遭判無期徒刑, 重判十五年, 判1年6月, 改判有期徒刑二年. Between 判 and the penalty (有期徒刑, 無期徒刑, 死刑, 拘役, 罰金, or a number of years or months) only 決 / 處 and a name (他, 她, or two to four characters) fit. 審判, 裁判, 談判, 誤判, 研判, 判斷, 判決前三年 and 宣判時間 are other words (一審判他五年 and 原審判張文華有期徒刑 are sentences), and 判賠 names no penalty.
  - ACQUITTED: 無罪 shortly after 判決, 改判, 宣判 or 獲判 in its clause (宣判張文華等三人均無罪), after a bare 判 and a name (判張文華無罪), after an instance or a reversal (二審逆轉無罪), or as 無罪定讞 / 無罪確定. 堅稱無罪 is a claim, 應判無罪 a plea, 無罪推定 a presumption, 撤銷無罪判決 no acquittal.
- The last stage keyword in a clause is its stage, and the last stage in the text wins.
  - A modal, request, negation or question before a keyword is not read: 尚未起訴 and 恐遭起訴 read INDICTED, 最重可判處 CONVICTED. Nor is 定讞 a stage of its own.
  - Since a dismissal or an indictment counts in a sentence not naming the person, such a sentence can replace a stage a sentence naming them told: 王大明遭判刑。檢方另起訴李小四。 reads INDICTED for 王大明 (a known limit the vote covers).
- 通緝 in a report is no stage: 棄保潛逃，檢方發布通緝 is UNKNOWN (ALLEGED by the next rule when 偵辦 or 調查 is in the text), and 起訴後棄保潛逃遭通緝 is INDICTED by its keyword. In the rules reader, WANTED comes only from an active official wanted list (`STAGE_OFFICIAL_WANTED_LIST`); a wanted notice in the news is left to the stage models and the reviewer.
- With no stage, 偵辦 or 調查 anywhere in the text give ALLEGED when a sentence naming the person says they are under suspicion or names a step or a role (涉, 嫌, 偵辦, 調查, 逮捕, 拘提, 約談, 羈押, 收押, 移送, 函送, 交保, 搜索, 查獲, 到案, 被告, 共犯, 首腦, 主謀, 成員, 車手, 起訴, 通緝), or lists them in a group (…等9名).
  - Someone the text names only as a counterpart in the facts (李小四曾將股票售予張文華) stays UNKNOWN.
  - A text that never writes one of the Profile's names is about them as a whole and keeps ALLEGED.
  - Otherwise the stage is UNKNOWN.

#### Why the rules are few

The rules are only those the [vote](#three-readers) needs. A rule is kept only if removing it lowers a measured set's precision under the vote, and may go when no set's precision falls ([what is judged](../plan/model-training.md#what-is-judged)).

- By that criterion there are no rules for quotes, reported speech, a fraudster's story, asides, relatives and bystander roles, modals and negations, tables or probation; nor for the wanted notice in a report, so 通緝 in a report gives no stage.
- Kept: the subjectless step being the person's, a judgment's bystander, the stage keywords, the investigation (ALLEGED), the whole release, proceeds confiscated and sentenced by row number. Also the order under its heading, which the vote does not need but a Golden Case does (AUG-02-22, a judgment's order giving the Profile person's own outcome).
- The consequence: **without stage models the rules alone are weaker**, most of all on court releases. A deployment that configures neither model, or one model (whose stage never replaces the rules'), reads the stage less well than with all three ([stage model training](../plan/model-training.md#decisions-in-force-and-their-evidence)).

**Cost.**

- One reading takes 1.4 ms on average and 13 ms at worst, 2.7 ms per 10,000 characters: 1,130 person-document pairs of the annotated sets (5,110 characters on average), a busy developer machine, through `SourceConditions.Determine`, with the fuller rule set the reduction started from (the current rules read less).
- A new rule adds little: the ruling is parsed once for all rules, a decision list stops at the first rule that speaks, and the patterns are generated at compile time.
- A document is read once per Profile person it is attached to, so a Case's cost grows with its candidates.
- [LegalStageCostTests](../../tests/Aml.Tests/Performance/PublicTextReading/LegalStageCostTests.cs) is a tripwire far above the measure: on made-up texts of about 5,000 characters, a doubled body takes at most 3 times the work (each reading's least count of the thread's processor cycles, or processor time where no cycle count exists) and the reading under 25 ms of processor time per 10,000 characters; neither counts elapsed time, so load on the machine does not move them. It catches a reading turned mostly quadratic or several times slower, not a small quadratic part. No test reads hostile shapes (a million repeated names or keywords) through the stage reading; that bound in [NewsDigestTests](../../tests/Aml.Tests/Unit/PublicTextReading/NewsDigestTests.cs) covers the news digest only.

#### Three readers

The rules above are one of up to three readers of the stage. Two models may read it too, each optional and each behind the port `IStageReader`: the news text and the Profile's names in, a stage and an optional quote out, or nothing when it cannot answer. `StageVote` combines what they give.

| Reader | Name on the condition | What it is | Configuration |
|---|---|---|---|
| The rules | `rules` | `LegalStageReading.FromNews`, as above | always |
| Person-stage classifier | `classifier` | `Infra/PublicTextReading/Onnx/StageModels/OnnxStageClassifier`: bert-base-chinese fine-tuned on (document, person) pairs, a 7-way head on [CLS], run with ONNX Runtime | `StageModels:ClassifierDirectory` (below) |
| Large language model | `llm` | `Infra/PublicTextReading/Ollama/OllamaStageReader`: Gemma 4 12B (q4_K_M) on an Ollama server inside the bank, one `/api/chat` call per document | `StageModels:Llm*` (below) |

- `StageModels:ClassifierDirectory`: a folder with `model.onnx`, `vocab.txt` and `labels.json` (label order, `max_length`).
- `StageModels:LlmUrl` (the server's root) and `StageModels:LlmModel` (required with it); `StageModels:LlmTimeoutSeconds` (60, one call); `StageModels:LlmBudgetSeconds` (90, all calls of one analysis; see cost below).
- `StageModels:PageJudgment` (default `true` with `StageModels:LlmUrl`): the [page judgment](external-sources.md#page-judgment) of every received page read, on the same server and model with the same per-call timeout; `false` turns it off.

**The vote.** The vote table, what a missing answer does and when a second look may decide have their home in [screening and sources: the vote of three readers](../domain/screening-and-sources.md#the-vote-of-three-readers). `StageVote` applies it; the basis it gives is the condition's `legalStageBasis`.

**Why two votes alone are not enough.** Measured through `SourceConditions.Determine`, a unanimous stage is the reference stage for nearly every person on every measured set, held-back sets included; a stage two give alike is wrong far too often, and no reader reaches 0.90 alone on the hardest court releases ([evidence](../plan/model-training.md#decisions-in-force-and-their-evidence)).

**Second look after the vote.** With both stage models and `StageModels:EmbeddingDirectory` configured, `StageModels:SecondLook` defaults to `true`. The directory holds the measured [EmbeddingGemma export](../../THIRD-PARTY-NOTICES.md#embeddinggemma-optional-not-bundled). When a second look is allowed and what it may decide: [screening and sources: the second look](../domain/screening-and-sources.md#the-second-look); the vote pattern it runs on is `CLASSIFIER_LLM`. Blank name forms are ignored; there must be a remaining name form and none may contain a line break.

The second look asks one factual question for the models' stage and, after a grounded yes, one for the rules' stage if it has a fact. Each uses a retrieved passage (up to 1,500 characters, ranked by sentence-neighborhood embeddings) and tries a non-overlapping passage once only after `not_stated`. The retry excludes all sentences selected for the first passage, even those cut from the displayed text, without changing how their neighbors are ranked. A yes must be grounded near a name at the quote's first occurrence in that passage.

Verification uses the winning round's quote and anchors on the first occurrence in the original text of its longest matching part. The measured window, the text around the quote in which the final answer must ground its quote, walks four sentence ends on each side and crops to at most 1,400 Unicode characters. The verification reply on the Ollama wire uses `subject`, `status`, and `quote`.

`stageReaders` then includes `second-look`, the pattern, the verification quote when present and `outcome`: `CONFIRMED`, `NOT_CONFIRMED` or `NO_ANSWER`. A readable Ollama envelope with content that fails the reply schema is unconfirmed (`NOT_CONFIRMED`). An unreadable envelope, failed call or spent budget is `NO_ANSWER`: it adds `STAGE_READER_NO_ANSWER` and follows the same retry rule as a missing stage answer. Received pages store the same result with the person; a Case uses it as pinned without asking again.

For several attached items the second look runs for eligible items in order; each entry has its `item`. The merge of [several news items](#several-news-items) applies to the resulting item stages and missing answers. The confirmation reason appears only when the second look gave the aggregate stage.

The embedding parity test takes the measured export and the house examples in `AML_SECOND_LOOK_EMBED_PARITY`. Live parity is opt-in on each development set with `AML_SECOND_LOOK_PARITY_ROWS` and the in-bank language-model settings. Its JSONL rows have `text`, `names`, `rules`, `classifier`, `llm`, `proposed` and `standing` (a stage not produced by the second look is `null`). Both tests are skipped without their inputs.

**What the condition shows.**

- What `STAGE_READERS_DISAGREE` records and changes: [the vote of three readers](../domain/screening-and-sources.md#the-vote-of-three-readers).
- With a vote basis, the stage may be UNKNOWN and still carry a basis.
- Whenever a model is configured, the condition carries `stageReaders`: the rules and each configured model (order rules, classifier, llm), each with its stage, the rules with their own basis, the language model with its quote and `quoteInText` (whether the quote, whitespace removed, is in the news text, whitespace removed). A missing answer is listed without a stage, an UNKNOWN answer with `UNKNOWN`; a model not configured is not listed.
- The explanation shows it beside the stage: `法律階段 UNKNOWN（依據：兩方相同（STAGE_VOTE_MAJORITY））；各讀取者：rules INDICTED、classifier CONVICTED、llm CONVICTED（引文「…」，原文可查到）`.
- With no model configured nothing of this appears, and every output is as the rules alone make it. Without attached news no model is asked.

**A missing answer.** The rule has its home in [screening and sources: a missing answer](../domain/screening-and-sources.md#a-missing-answer). How it is built:

- A model not configured is not registered with the vote.
- Failures, each its own exception, caught in one place by `StageVote` (as is a null a reader returns):
  - `TimeoutException`: the call's timeout or what was left of the budget;
  - `HttpRequestException`: an HTTP error status or a transport error;
  - `InvalidDataException`: a reply that cannot be read (not JSON, no `persons`, or a stage outside the schema for person 1);
  - `StageBudgetSpentException`: the model not asked, the Case's budget spent (below);
  - the ONNX runtime's own exception for the classifier.
- A reply that follows the schema but has no entry for person 1, an empty `persons` included, is an answer (UNKNOWN), not a failure.
- A missing first answer gives no basis; a failed second look on a single item retains the first vote's basis. The reader is in `stageReaders` without a stage.
- The batch job's retry before writing: [pipeline](pipeline-api-and-batch.md#durable-batch-execution). The synchronous API writes at once and the caller can re-analyse.
- The host logs each missing answer as one warning under the logger category `Aml.Hosting.PublicTextReading.LoggingStageReader` (the same class on the bank host and the platform's, wrapped by `InProcessNewsStageReadings` and `PageReader` around each reader and, via `LoggingStageReader.ObserveCalls`, each awaited language-model call). It holds the reader's name, the failure kind (the exception's type name; `no answer` for a null without a reason) and the elapsed milliseconds; never the news text, the names or an exception message, which may quote the reply or the request. Every call it sees, answered or not, is also counted in `aml.stage.reader.calls`, tagged only with `reader` (the name) and `outcome` (`ANSWERED`, or the same failure kind); a call whose caller was cancelled is neither logged nor counted. The second look's failures are logged (`SecondLookNoAnswer`), not counted.

**The classifier's input** is built as the training code built it (`prep_stage.py`, `train_stage.py`), so that the model sees at run time what it saw in training:

- The text is NFKC-normalised per character. The name is the Profile's first name of two characters or more.
- The evidence, in text order: the first 60 characters; every sentence holding a Profile name (sentences end on 。！？；!?; and line breaks); after each, the next sentence when it names no person. Each occurrence of a name, longest first and not overlapping, is wrapped in `[unused1]` `[unused2]`.
- Pieces are joined directly when adjacent, with one space across whitespace and "…" where text was skipped. Over the budget of 512 − 3 − the name's tokens: the head, then the pieces in order up to 60 % of the budget, then the last pieces that fit.
- Tokens `[CLS] name [SEP] evidence [SEP]`: token types 0 to the first [SEP] and 1 after, the markers as ids 1 and 2, no lower-casing (the tokenizer was saved with `do_lower_case` false and a BertNormalizer without lower-casing), the name at most 32 tokens. The stage is the label of the highest logit.
- One part differs, because at run time nobody is annotated. Training kept the next sentence when it held no form of any annotated person; here, when it holds no Profile name and no 被告, 嫌犯, 犯嫌, 嫌疑人 or 嫌疑犯 before a common surname (被告王大同).
- On the 1,063 rows of the four report sets, the builder given the annotated persons gives the training evidence exactly; the run-time rule changes the evidence of 563 (mostly a following sentence kept that names a victim or witness). The classifier is right for 894 persons with the run-time evidence, 901 with the training evidence (dev 171 and 170, dev2 106 and 107, v9 300 and 305, v11 317 and 319); keeping no following sentence gives 899, so the rule matters little.
- Given the training rows' own name and evidence, the .NET tokenizer and ONNX graph give the final epoch's label on all 185 dev rows (opt-in test: `AML_STAGE_MODEL`, `AML_STAGE_PARITY_ROWS`, `AML_STAGE_PARITY_PRED`).

**The language model's input** is the measured run's:

- the fixed prompt (`Infra/PublicTextReading/Ollama/stage-prompt.txt`, which holds no name), with `{{PERSONS}}` the line `1：` and the Profile's names joined by `、`, and `{{TEXT}}` the news (over 16,000 characters: the first 10,000, a line `（中間省略）`, the last 6,000); both are untrusted and cannot write the prompt's fence, here and in the second look's prompts, though text inside it can still persuade the model ([how](external-sources.md#page-judgment));
- `stream` false, `think` false, `format` the JSON schema `{persons: [{id, stage (the seven codes), quote}]}`, options temperature 0, seed 1, `num_ctx` 24576, `num_predict` 4096;
- the first answer for id 1 with one of the seven codes counts.

One part differs from the measured run. There, one call per annotated suspect listed that person by the forms the document writes them in (`tools/llm-stage`); here the call lists the Profile person by the Profile's names. That difference is measured on real-shape synthetic Cases only, not on real labelled news ([stage model training](../plan/model-training.md#decisions-in-force-and-their-evidence)). Only the news text and the Profile's names are sent ([personal data boundary: models](../domain/contexts-and-boundaries.md#models-that-read-for-the-bank)).

**Cost.**

- The classifier runs one ONNX pass of at most 512 tokens per Profile person and document, inside the analysis, on half the cores with idle threads sleeping instead of spinning: on a 12-core machine the fastest setting from one concurrent Case to 32, with outputs the same bit for bit as any other. The language model takes seconds to minutes on the bank's server, one call per news item of each hit.
- **Readings before the analysis.** For a Case (create, re-analysis, batch jobs) `CaseService` asks its port `PublicTextReading/INewsStageReadings` once for the stage readings of all its requests (`CaseAnalyzer.StageReadingRequests`: each list Profile with attached news and an ADVERSE_MEDIA condition, its texts in file order and its names, in the analysis's order; a Case without one does not call the port), awaits them, then runs one pure analysis from them (`CaseAnalyzer.Analyze` with the readings), which asks no model. The Core and `IStageReader` stay synchronous.
- **Read ahead.** The port's in-process implementation (`Services/PublicTextReading/Stages/InProcessNewsStageReadings`, on the bank host in the one-application mode, and on the platform's host behind `readText`, [platform contract](platform-contract.md)) reads each request with `NewsStageReading.Read` and the configured readers, so no thread waits on the model.
  - With a reader that reads asynchronously, a first reading of every request with a recording reader notes the questions. They follow from the requests alone (every model is asked for every news item, whatever any answer), so the second reading asks the same ones in the same order and reads the answers already read (`BudgetedStageReader.ReadAheadSessionAsync`, `OllamaStageReader.ReadAsync`).
  - Each call is made once, in that order, under the timeout and budget below. A question not read ahead is a missing answer, never a call.
  - When enabled, the recording reading also notes each group of votes. The second look is awaited after the first answers are in (at most five calls per eligible item), spending the same remaining budget. The second reading replays both without calling a model.
  - The caller's token (the request, or the job's deadline linked with the host stopping) reaches each call; on cancellation no further call starts and the analysis ends unwritten.
- **News models in parallel** (the one-application mode; with `Platform:Url` the digests come with the readings and the bank host runs no news model). While a Case's stage readings are awaited (a request, a news model, and the port not answering at once, as with a language model read ahead), the news models read the attached news of the Case's hits on another thread (the hits' Profiles follow from the input alone, `CaseAnalyzer.HitProfiles`). The explanation is given those same answers (each tagging and event result computed once), so the stored revision is the same; a failing news model fails the Case at the same call, and that reading ends before the Case is written or its call ends. An analysis that will not be explained (cancelled, failed, or left for a retry because an answer is missing) asks the news models nothing more, and ends once the model call in progress returns.
- A received page (`PageReader`, in its `FETCH_PAGE` job) is read ahead the same way, with a fresh budget per page and the job's token; its two passes of `PageReadings.Read` share one run of the news models.
- **Timeout and budget**, both below `Batch:Timeout` (2 min), so a slow server leaves a Case's language-model answers missing, never its revision:
  - `StageModels:LlmTimeoutSeconds` (60) bounds one call; `StageModels:LlmBudgetSeconds` (90) all calls of one analysis of a Case, or one reading of a received page.
  - Each call gets the timeout or what is left of the budget, whichever is less (`Services/PublicTextReading/Stages/BudgetedStageReader`, a fresh budget per analysis and per page reading, taken through `Services/PublicTextReading/Stages/StageReadAhead` by `CaseService` and `PageReader`; a re-analysis has its own).
  - With less than 2 s left the model is not asked for the remaining hits. Those hits, like a timed-out call, have a missing answer. A batch job retries before it writes, and its last attempt writes that revision ([pipeline](pipeline-api-and-batch.md#durable-batch-execution)); the synchronous API writes it at once.
  - With a language model configured, the start stops (`Hosting/PublicTextReading/StageModelsConfiguration.cs`, both hosts) on a timeout ≤ 0 or ≥ the deadline, or a budget below the timeout or ≥ the deadline.
- **Time outside the model calls** (the rest of the analysis, the write) is not in the budget.
  - Without the ONNX models it is milliseconds against the 30 s between the default budget and the deadline.
  - With the classifier and the news models it is the larger part of a Case, growing with the news text and with concurrent Cases (the models share the cores; throughput stops rising at about a third of the cores in concurrent Cases). On 12 cores, one Case alone: about 0.3 s for a short item, 1.3 s for 1 KB, 8 s for 5 KB; several times that under a full batch, which on long news can pass the deadline.
  - A job past the deadline is not written and fails with `TIMEOUT`, retried up to `Batch:MaxAttempts` (3) attempts in all, then `DEAD_LETTER` ([pipeline](pipeline-api-and-batch.md)).
- Neither model's version is recorded in the revision, only the reader names on the condition (a known limit).

#### Several news items

A Profile may come with several news files (`新聞資訊_<id>`, `新聞資訊1_<id>`, `新聞資訊2_<id>` …, read in that order: [extraction](extraction-and-normalization.md#file-layouts)). Each item is read as one text is read above: the rules, and with models configured the vote, each model asked once per item. How the items are then set side by side has its home in [screening and sources: several news items](../domain/screening-and-sources.md#several-news-items) (the relevance read on the items together: [AML relevance](../domain/screening-and-sources.md#aml-relevance-of-adverse-news)); `PublicTextReading/NewsStages.Read` applies it, the basis being the condition's `legalStageBasis`.

- `stageReaders` lists every item's readers in item order, each with `item` (1, 2 …). With one item, `item` is left out and the item is read as a single item.
- All of this is read once per Profile into one plain record, the stage reading (`PublicTextReading/NewsStageReading.Read`: the texts and the Profile's names in; stage, basis, condition reasons, `stageReaders` and the relevance facts out), and only when the Profile has an ADVERSE_MEDIA condition. The deciding path, `SourceConditions.DetermineFromReading`, takes that record and neither reads a text nor asks a model; the overloads that take texts (`Determine`, `DetermineWithNews`) call the reader first and then decide the same way. A Case given readings made elsewhere needs one only for a Profile with news and an ADVERSE_MEDIA condition. So a reading made elsewhere ([platform contract](platform-contract.md#operations)) gives the same condition (held by the build's `AML0015`).
- The digest (below) is one per item.
- The combination across items is not measured: no labelled set has a Profile with several items.

### News digest

What a hit's digest is, that it decides nothing and how its summary cites, have their home in [case and explanation: the news digest](../domain/case-and-explanation.md#the-news-digest) ([decisions: sources and list types](../decisions.md#sources-and-list-types)). It is the explanation's `newsDigest`: with several news items, `newsDigest` is the first item's and `moreNewsDigests` holds the others' in item order (`[S2]`, `[S3]` …); the Case report lists them all. `CaseNews.Digests` gives them to the explanation builder. A digest has two parts: what is read from the text (`NewsDigests.ReadDigest`: the people, the events and the [news models](#news-models)' readout when configured, from the text, the Profile's names, the item's publication date and the analysis date), and what the Case adds (`NewsDigests.Cite`: the citation `S#` and the summary, which also uses the item's title and publisher). In the one-application mode both are made on the bank host; with `Platform:Url` the first is read on the platform with its news model and comes back with the stage reading in the one `readText` call ([platform contract](platform-contract.md#operations)), and the bank host adds the second, so the digest is the same in both modes. In `Core/PublicTextReading`, `NewsDigests` assembles the people (`NewsDigest.People.cs`) from one type a concern: the names other than the Profile's (`NewsNames`, each run cut and checked by `NameCandidates`), every occurrence of a found name (`NameOccurrences`), the anonymised forms and the full name each stands for (`AnonymisedForms`), the role words and the party they give (`NewsRoles`); and it assembles the events (`NewsDigest.Events.cs`) from one type a concern: the sentences and clauses (`NewsSentence`, `NewsClause`), the event keywords (`EventTriggers`), certainty (`EventCertainty`), source (`EventAttribution`), actor (`EventActor`), slots (`EventSlots`, the dates resolved by `EventDates`, the offences by `OffenceWords`).

- **People.**
  - Which mentions count:
    - the Profile's own names (of two or more characters)
    - a name right after a role word (被告王大明, 董事長李四, 前立委林大同)
    - a 2 or 3 character name of a common Taiwanese surname, or a 3 or 4 character name of a compound one (歐陽, 張簡, 范姜 …), that opens a clause before 遭, 遭到, 被, 獲, 涉嫌, 涉及, 坦承, 供稱 or 否認 (a clause opens after punctuation, a line start, a connective, or a dateline's closing bracket: 〔記者／臺北報導〕王大明涉嫌)
    - a dotted foreign or indigenous name (約翰·史密斯, 瓦歷斯·諾幹), its first part starting at a transliteration character
    - a name marked 化名 (小美（化名）) and a lettered party (少年A, 證人甲)
    - the anonymised forms 王姓男子, 王姓少女, 王姓業者, 王男, 王嫌, 王董, 王某, also with a compound surname (歐陽姓男子)
  - A name that runs on into the next word (被告王明涉嫌) is cut a character earlier.
  - Words that only start like a name are not names: a second character that makes a common word (許多, 高層, 林務), a third that names an organisation (局, 會, 司, 署, 院 …), or an organisation's word starting inside or right after it (王品集團, 林口分局, 國泰銀行, 媽祖廟).
  - Every other occurrence of a found name is a mention, except a 2 character name running into a longer one (王明 in 王明華).
  - An anonymised form is the person named in full with that surname when the news names exactly one (王大明 … 王男); with two or more (王大明 and 王小華) it stays a person of its own.
  - `match` is `PROFILE_NAME` for the Profile's own names, and for an anonymised form linked so to one; a name that only starts like one (王明 for 王明華) is `OTHER_PERSON`.
  - `match` is `PROFILE_SURNAME` for an unlinked anonymised form sharing the person's surname, which is left to the reviewer. Anyone else is `OTHER_PERSON`.
  - The role is the word written just before the name, and `party` follows from it: `SUSPECT` (被告, 嫌犯, 嫌疑人), `VICTIM` (被害人, 告訴人), `WITNESS` (證人) or `OFFICIAL` (檢察官, 法官, 律師, 員警). Without such a word the party is null ([the rule](../domain/case-and-explanation.md#the-news-digest)). A page person's `WITNESS` concludes nothing on the condition ([received page](#received-page)).
- **Identifiers** (`identifiers`, `Core/PublicTextReading/Identifiers/NewsIdentifiers`): what the news writes about a person right next to one of their forms, so the reviewer can set it against the customer.
  - They are shown for every person. For the Profile person the birth date and gender are also compared with the customer's as identity evidence ([birth date and gender stated in a source](identity-adjudication.md#birth-date-and-gender-stated-in-a-source)). Nationality, residence, occupation and employer are shown only, and the stated age keeps its own reading.
  - Kinds: `GENDER`, `AGE`, `BIRTH_DATE` (a date or 年次 with 生), `ID_NUMBER`, `NATIONALITY`, `RESIDENCE`, `OCCUPATION` and `EMPLOYER`. Each keeps the text as read (the [reading fold](extraction-and-normalization.md#text-cleaning) of the source: a full-width digit shows as a digit).
    - `AGE`: a number before the unit 歲 or 岁 with an optional 足, 周 or 週, the number at most three Arabic digits (11445歲, a case number run into an age, is none) or the Chinese numerals of the [stated age](extraction-and-normalization.md#ages-in-source-text); shown as written, not range-checked and never compared. Before the name, a number after another number or age and a range mark (至, 到, a dash, ～, 〜 or ~; the stated age's range marks, `StatedAgeWording.RangeSymbols`) is a range's second end and no age.
    - `ID_NUMBER` is in `number`, masked as everywhere else, never in `text`. An item holding an ID number is read only as one, so the number never reaches `text`.
    - `RESIDENCE`: a city or county, or an address opening with one, after 住 or 設籍 or alone; not 住院治療 or 前往臺北市.
    - `EMPLOYER`: a company, bank, office or association, alone or with the job there (某公司負責人); not a clause about one.
  - Where they are read:
    - every item of a bracket right after the name, up to its end or the sentence's, within 200 characters and 12 items: 王大明（男，民國70年1月1日生，身分證統一編號：…，住…）
    - after a comma or a space right after the name, the items that are identifiers by themselves, until the first that is not, an occupation or employer, or a bracket: 王大明，男，45歲，涉嫌… and a judgment's 被告 王大明 男 45歲 (王大明，男，司機 gives the gender only: a bare job word after a comma may open the next clause)
    - a judgment's party lines: the lines right after the name's own line (at most three, the name's line at most 60 characters long), as long as each opens with an ID number or with a residence after 住, 居, 設籍 or 戶籍 (身分證統一編號：…, then 住屏東縣○○鄉○○路1號; a published judgment masks parts of an address with ○). A bare place on its own line is a heading and is not read; an empty line or another party's line ends the reading
    - an age right after the name (王大明今年45歲), an occupation word (王大明檢察官), or the place of a home (王大明位於臺中市西區民生路1號之住處, also 住所, 居所, 住居所, 租屋處, 戶籍地; not when the place names a company, office, factory, bank or shop, or two places joined by 及, 與 or 和)
    - what ends the clause before the name, peeled off one by one: 臺中市45歲男子王大明 gives the gender, age and city; 越南籍阮某 the nationality; 司機王大明 the occupation. Spaces there are dropped, since judgments space out titles (法　官).
    - later in the clause naming the person (up to a comma, since one may open another person's clause), an occupation after 從事, 擔任, 現職, 任職 or 受僱, when followed by 工作 or ending in an occupation word or in 業, 工, 員 or 師 (自陳高職畢業、從事水電工作). Conduct (從事虛擬貨幣買賣), roles in the offence (車手, 收水, 取簿手) and a relative's job (之妻擔任教師) are not occupations.
    - the gender of an anonymised form: 王男, 甲女, 王姓男子
  - Not read: an approximate age or a threshold (約40歲, 未滿18歲), as for the stated age. An occupation that is one of the person's role words already listed in `roles` is not repeated.
  - The model's entities carry the same reading over all their forms.
  - Measured against the descriptors of the annotated judgments and press releases (age, gender word, place, job or title, company and nationality, typed by rule), for the annotated people's own forms:
    - for suspects, precision is 0.59 on the 58 dev documents and 0.77 on the 56 test documents, and recall 0.30 and 0.44; many of the items counted wrong are occupations or genders the annotation left out;
    - residences are rare in this material: of 65 place-like descriptors of suspects in the 1,716 training documents 21 are read (the rest are mostly places of an office held or of the conduct, or a home written away from the name);
    - published judgments are de-identified: no ID number and few birth dates are written in them, so those kinds are untested on real text.
  - Known limits: a place before a title is read as the person's (高雄市長 gives 高雄); an employer is read only inside a bracket or after 任職 and the like, not before the name; a name that is a prefix of a longer one (王明 in 王明華) is read at the longer one's places too.
- **Events.**
  - The event types (`/api/codes`, kind `NEWS_EVENT`) follow the ACE / Rich ERE Justice events, narrowed to Taiwanese procedure: investigation, search, questioning, arrest, referral (移送, 函送), detention, bail or release (交保, 停止羈押, 釋放), asset restraint (扣押, 凍結, 警示帳戶), indictment (起訴, 提起公訴, 聲請簡易判決處刑), non-indictment, conviction, acquittal, appeal or retrial (上訴, 抗告, 更一審), confiscation (沒收, 追徵), the court's fine (罰金, not 易科罰金), a regulator's penalty (罰鍰, 裁罰, 停止買賣), wanted notice, and extradition or repatriation (引渡, 遣返).
  - They are read clause by clause, outside quoted speech, with the legal stage's own keywords for indictment, dismissal, conviction and acquittal. 起訴書 is a document, not an indictment.
  - `certainty` (after NegEx / ConText and FactBank) is:
    - `NEGATED` after a negation or denial (尚未被起訴, 不予羈押, 不得上訴, 免予), or for a request the court refused (駁回, 未獲准, 無保請回)
    - `HEDGED` after a modal or plan (恐遭起訴, 擬起訴), a question or open possibility (是否遭起訴, 未必, 不排除), or under a condition: a clause opening with 若, 如果, 倘若, 假如 or 一旦 hedges itself and the clauses after it in its sentence, until one opens with 但, 然而, 不過, 卻, 惟 or 只是
    - `REQUESTED` for a request to the court (聲請羈押, 羈押王大明的聲請, 聲押) unless a preceding certainty rule applies or a grant follows the keyword (獲准, 裁准, 准予, 裁定羈押). A following grant gives `STATED`. The reader looks up to 200 characters on each side of the keyword within the clause for 聲請, but only after the keyword for a grant. The indictment trigger 聲請簡易判決處刑 skips this request check even if another 聲請 occurs nearby.
      - A grant before the keyword cannot settle a request. It might be negated (法院尚未裁准 …) or concern another measure (准予交保 …). This understates a clear grant in 法院裁准檢方羈押聲請. An unrelated 聲請 can also mark a granted search as `REQUESTED` in 法院准予搜索後檢方另聲請羈押.
      - In 190 development articles, 5 of 215 detention triggers had 裁准 or 准予 before them in that window. None of the 28 detention triggers read as `REQUESTED` did. Of 87 search triggers, one was `REQUESTED` and it did not have both a preceding grant word and a following 聲請 and 羈押. These counts precede deduplication. Revisit the scope of the cues when either misreading occurs in a report.
      - A decision about another step can also overstate the result. In 檢方聲請羈押後法院另准予搜索 the rule digest reports detention as `STATED` even though the court granted the search. In 法院駁回搜索聲請後檢方另聲請羈押 it reports detention as `NEGATED` even though the refusal concerned the search. The rule checks for decision words without resolving what they govern. This concerns the certainty of the step even when no actor is identified. Neither overstatement occurs in the 23 development places that hold a request and a grant or refusal, and the one repair measured lost more than it corrected ([scope of a grant or refusal](../plan/model-training.md#what-was-tried-and-left-out)).
    - `STATED` otherwise. 涉嫌 hedges nothing: it is how every report names a charge.
  - `source` is whose claim the event is: the nearest attribution cue before the keyword in its sentence, within 200 characters, unless a contrast (，但 …) follows the cue. A defence cue counts only in its own clause (王大明否認犯行，法院仍判處 … is the report's). The values: `INVESTIGATORS` (檢方指控, 起訴書指出, 警方調查 …), `COURT` (判決指出, 法院認定, 合議庭), `DEFENCE` (否認, 辯稱, 律師表示), `UNNAMED_SOURCE` (據了解, 據悉, 消息指出), else `MEDIA`.
- **Who the event is about.**
  - The actor is, in order of preference:
    1. the name nearest before the keyword in its clause
    2. the first name after it (檢方起訴王大明)
    3. for a pronoun (他, 她, 其, 該男), the person named last before the clause
    4. the person named last earlier in the sentence
  - A person introduced as a prosecutor, judge, lawyer, police officer, witness or victim is the actor only when nobody else is.
  - Otherwise the actor is null, and the summary says 未指明對象.
- **Slots.**
  - The date comes from the event's own clause, as written, and `dateValue` resolves it against the publication date (TimeML's document time, as HeidelTime does for news):
    - 2026年5月6日 as written; 民國 and two or three digit years add 1911 (113年 → 2024). A year more than one after the publication year (without one, the analysis date's year; for a received page, its fetch date's) is taken as misread and stays null; with neither the year is taken as written. A year no date can hold (above 9999, as 民國9999年) stays null on every path. The machine's clock is never read.
    - 5月6日, 6日 and 昨（6）日 take the latest such day that exists, not after publication (6日 published on 5 May is 6 April; 31日 published on 1 March is 31 January; 2月29日 is the last leap year's)
    - a term is not a date: 有期徒刑3年6月, 拘役30日, 羈押2月 and 求處10年6月 give none
    - 昨天, 今天, 前天, 去年, 今年, 上月 and 本月 count from the publication date
    - 日前 and 上週 name no day and stay null, as does every relative date when the publication date is unknown
  - The agency, amount and requested penalty come from the clause, else from the sentence. The offences, the penalty and finality come from the sentence.
  - The penalty (徒刑, 拘役, 緩刑, 併科罰金, 易科罰金, 褫奪公權) is read for convictions only. The requested penalty (求刑, 求處) is read for indictments only, as the term asked, also when it is asked of each defendant (具體求刑8年 and 求刑各8年 both give 8年). A sentencing request is never a sentence, so 求處有期徒刑10年 is left out of the penalty.
  - 可上訴, 得上訴, 可提起上訴 and 得抗告 say a ruling can still be appealed and give no appeal event; 不得上訴 stays a `NEGATED` appeal.
  - `final` is set for a stated judgment or non-indictment whose sentence says 判決確定, 定讞, 全案確定 or 確定在案, and not 可上訴, 未定讞 or 未確定.
  - The offences found are mapped to risk categories (`offenceCategories`), after the FATF designated categories and 洗錢防制法 第 3 條: 內線交易 → MARKET_ABUSE, 地下匯兌 → FINANCIAL_CRIME, 背信 → BREACH_OF_TRUST, 恐嚇取財 → EXTORTION, and so on; 公共危險, 賭博, 傷害, 恐嚇 and 妨害自由 have none.
  - Each event keeps its sentence as the quote, at most 200 characters.
- **Summary.** The lines are:
  1. the report (publisher, date, title)
  2. the people with their roles
  3. one line per person listing their events, one per event type and certainty and at most 8 (a person past the people cap included), in date order when every one is dated, else as reported. Each is written as date (resolved when it can be), agency, event, then offences, amount, penalty, requested penalty, finality and a source other than the report itself. Non-stated events are marked, and a request reads 聲請…（尚未裁定）
  4. a last line for events with no person, or 「報導中未讀到偵查、起訴、判決等事件」 when there are none
  How the lines cite: [the news digest](../domain/case-and-explanation.md#the-news-digest).
- **Limits** (known, kept on the safe side of reading less):
  - a rarer surname, or a name not near a role word, clause opening, dot or 化名, is not found; a dotted name's first part is cut at the first transliteration character of a seed set
  - a name ending in a character that usually follows a name (林志和, 陳建一) is cut a character short
  - asset words opening a clause (金融帳戶, 田產) are kept from being read as names by a fixed list
  - an anonymised form is linked to a full name only when the news names one person in full with that surname
  - a pronoun points at the last person named
  - two people sentenced in one sentence share its penalties
  - several cases in one article are not told apart
- **Caps.** At most 100 Profile names are searched, 500 occurrences of each name and 2,000 mentions kept, 1,000 event keywords looked at, 50 people and 100 events listed; slots are read from the first 2,000 characters of a sentence or clause. The reading is linear in the text: slots are read once per clause and sentence, and patterns holding an open run (dates, amounts, penalties) are non-backtracking.

### News models

When `NewsModels:Directory` is configured on the host that reads the digest (the bank host in the one-application mode, the platform's with `Platform:Url`), the digest also carries `model`: what the two small models read from the same news ([decisions: sources and list types](../decisions.md#sources-and-list-types), [decisions: licences](../decisions.md#licences)). It sits beside the rule results, never mixes with them and feeds no decision, with one exception: on a received page, a person only the models found (`MODEL_READ`) becomes a name-only candidate with an identity decision like any page person ([external sources](external-sources.md#common-path), steps 3 to 5). Without the setting `model` is absent.

The reading's entry is `Core/PublicTextReading/NewsModels/NewsModelReading`, and its three folders hold its three kinds of work: `Asking/` asks the models (the port `INewsModel`, the tagged entities, which sentences are asked and how the answers are aggregated, a judgment's order heading and listed defendants), `Corrections/` corrects their answers by hand-written text rules (the tagger's corrections, the steps a judgment's order states, the appeal rule and the checks after the model that a word rule decides), and `AskingAgain/` asks the model again (the paired check).

- **Models.** Both are `bert-base-chinese` fine-tuned on the bank's annotated judgments and press releases, exported to ONNX, and run by `Infra/PublicTextReading/Onnx/NewsModels/OnnxNewsModel` with ONNX Runtime. The directory, outside the repository, holds `ner/` and `ev/`, each with `model.onnx`, `config.json` and `vocab.txt`.
  - The tokenizer reproduces the training one (Hugging Face BertNormalizer without lower-casing, BertPreTokenizer, WordPiece) and keeps each token's place in the text; each character is first NFKC-normalised when that keeps it one character.
  - The tagger reads windows of 510 tokens every 384, averages each token's label probabilities over its windows, and decodes the most probable valid BIO sequence (Viterbi: an `I-` only after a `B-` or `I-` of its role) into spans with a role (`PER-` or `ORG-` with `Suspect`, `Victim`, `Official` or `Other`).
  - `aml_ner_ascii_lower: true`, set explicitly in a NER config, lowercases ASCII letters after NFKC and before tokenization, keeping original offsets and uppercase party codes distinguishable. Only for a checkpoint trained with that feature mode. The default stays the cased tokenizer; event inputs keep their normalization. The lineage adds `:ascii-lower`, so identical weights with different features have different versions.
- **Document roles** (used by the retained NER, [news model training](../plan/model-training.md#current-candidate-choice)): `aml_ner_document_roles` with `document-roles.onnx` and `aml_ner_document_role_labels` (O and the seven roles, in tag order). A first greedy pass groups predicted spans by exact normalised form; each mention contributes its mean encoder hidden state and role probabilities; a learned masked attention pools all mentions of a form (across windows) into additive biases on each role's B and I tags, which the BIO decoder reads. The role graph's hash joins the model version. Without the flag the original behaviour holds.
- **Experimental event input modes**, supported by `OnnxNewsModel` but in no retained model ([why](../plan/model-training.md#from-a-diagnosis-to-a-reviewable-model-change)):
  - `aml_event_document_context` (version1 to version3): the whole document, read through a frozen matching NER encoder, adds observations of every occurrence of the entity's form. Version2 adds three position flags per query; version3 classifies the pooled observations only (lineage `:context-only`). It needs the paired NER graph, config and vocabulary hashes, and a call without a document fails.
  - `aml_event_caption_version` 1: whether the form is written before the first disposition heading, as one reserved token after the query when the 512-token budget has room. It needs the document and cannot be combined with the document context.
  - Each mode has its own version and cache identity, must match the checkpoint's trained input, and fails on an unsupported version. Without the setting the original input holds.
- **Corrections** of the tagger's known errors (`Core/PublicTextReading/NewsModels/Corrections/TaggedEntities`, called by `NewsModelReading`), each kept only because it helped end to end ([what each gained](../plan/model-training.md#reader-rules)):
  - quote marks and brackets at either end of a span are not the name (「王大明」), nor is a role word before a person's name (被告王大明), when two characters or more remain
  - a one-character span is dropped, and so is an organisation ending in 戶 (帳戶, 人頭戶: an account, not an organisation)
  - a well-formed name is two to four ideographs opening with a common surname. One holding exactly one other well-formed name of three or more characters is its form (王大明等 → 王大明), while a two-character name inside a three-character one stays apart (王明, 王明華). The exception: the third character is one the rule digest cuts after a name (王明涉), or 犯 (王明犯, for the tagger only: the rule digest's list leaves it out, so 連嫌犯 is no anonymised person there)
  - any other personal span inside well-formed names, or around one of three or more characters, that all map to one person is that person's form (大明 → 王大明); one related to two people (大明 with 王大明 and 陳大明) is dropped; one related to none stays itself
  - a name of another shape (a transliterated or indigenous name, a lettered party, a Latin name) anchors itself: a shorter span inside exactly one such longer name is its form (莫伊 → 阿莫伊斯達, not the reverse)
  - a masked name is one name however its mask is written (王○○, 王ＯＯ, 王OO: [name normalization](extraction-and-normalization.md#name-normalization)); the entity is named by its ○ form whichever the tagger found first
  - an anonymised form of the rule digest (王男, 王嫌, 王某, 王姓被告 …) or a surname alone (王姓) is the person of that surname and the same role written by name (王大明, 王○○) when the tagger found exactly one. With two or more (王大明 and 王小華), with none, or with only one of another role (法官王大明 beside 王姓被告) it stays a person of its own. Two anonymised forms are never joined to each other (王姓男子 and 王姓女子 beside 王姓 stay three). The surname need not be a common one: the tagger has already read the span as a person's
  - a bare role word the tagger took for a name (被告, 告訴人, 上訴人 …) is the one person of that party when the text has exactly one, else dropped (most events on names no annotation covers were on such words)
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
    - an order that does not decide the defendant (上訴駁回), a text without 主文 or without the heading after it, and every other step are left to the model;
    - against the training labels, of 383 defendants an order sentences or acquits, the labels hold one fine and nine confiscations (from earlier cases) that the order does not state, and the order states none the labels lack.
  - **An appeal filed and dismissed** is one event, the dismissal (the annotation guideline's rule). The filing sentence (被告不服提起上訴) does not say how it ended, so the model answers both; the filed appeal is dropped when the dismissal is at least 0.95 and no less likely than it (dropping it on any dismissal loses right ones). In a court's press release of its ruling the appeal is the one it rules on, so a dismissal of at least 0.95 drops the filing however sure.
  - **The ruling below.** A court's press release of an appeal ruling restates in its opening the ruling below of the same case (被告王○○…案件，前經某地方法院…判決). A sentence with 前經 and a court within a few characters gives no prior record (the model reads 前經 as an earlier case); a prior record from any other sentence (前因, 累犯 …) stays. Cost: such a sentence is dropped even when it states a real earlier case, which the rule cannot tell apart, so that prior record is left out. Designed and measured on the same 40 releases, so not validated on unseen court text.
  - **A judgment's closing formula** (a sentence ending 判決如主文 or 裁定如主文, after 據上論斷，依刑事訴訟法第…條) is not classified. It cites statutes and states no step, but the model reads them as a conviction, a fine, bail or an appeal, and would give them to the defendant before it and, as a whole-case sentence, to every defendant; the order itself is read under 主文 above. Cost: any sentence ending so is dropped, also one that states a step (a one-sentence summary of the ruling); a text whose only statement of a step were such a sentence would lose it (none on the three sets).
  - A sentence that writes an entity's forms only before 的 / 之 and a relation word (林美玲的丈夫王大明遭起訴) is not classified for that entity: it names them to say whose relative the other is (the stage rule's word list). Without it the event model gives a Profile person a relative's step.
  - **Answers as given.** With a model that checks its inputs, each distinct question is classified once and every occurrence keeps its answer in aggregation; a question the model does not answer stays unanswered. When the model returns more or fewer answers than it was asked, no answer is paired by position: the text's questions get no answers at all, and a table read so gives no row answers. Nothing is thrown.
  - **Checks after the model** (`AttributionChecks`, `EventOwnership`, `CountedDetention`, `SeparateBail`). The model's answer is changed in three ways only. (a) The model asked again: the paired check below, where the model's answers decide and the one word rule only blocks (a sentence naming another case is never linked); its limits are that a rival is only a tagged suspect, that the confirmation asks the same model, and that a type without a negated or requested label has no contrary guard. (b) Structure the text states: a counted roster with the same count detained, which only adds, and a split bail order. (c) Three hand-written text rules that remove an answer and are gated on words: the suspected-offence citation (被告 … 第…條 … 罪嫌) without a prosecution word, custody of the present case only (an unnamed account of this case's detention and the lower court's release, or a motion to lift detention followed by this court's sentence), and a separate investigation (exactly one 另案偵辦, 另案偵查 or 另案調查). These three are exceptions kept on development-set measurement, and each fails closed: it removes the answer only when every one of its conditions holds, and otherwise leaves it as the model gave it. The checks run only with a model that can say whether a short input keeps every mention marker and fits before cropping (the independent sentence head, event43); a caption or document head keeps the plain reading. The paired check runs on every text, a court's release and a text with parsed defendant rows included; every other check runs on prose only (neither a release nor a text with parsed rows). The court order and appeal rules above run after all of them. A quote can omit the context naming the person, and equal counts and proximity cannot guarantee ownership; the checks were selected on development data ([measurement](../plan/model-training.md#reader-rules)).
    - **Paired check** (every text), after ordinary aggregation and rows, for a natural-person suspect's missing investigation, referral, indictment, questioning, arrest, detention or bail. A stated answer of at least 0.40 on a sentence that does not name the suspect, which aggregation did not count for them (such as a whole-case question for a suspect with no event of their own), can supply that step when the model confirms it. Require a unique action sentence within the quote limit naming none of the suspect's forms and no other suspect, whatever group wording it holds; a whole-case answer on a sentence carried over for another suspect is not used. For the individual steps another suspect named between the two sentences also blocks the link; investigation and referral are whole-case steps, so a suspect between does not block them. Pair with the nearest sentence containing the queried spelling (earlier on a tie). Skip ambiguous spellings contained in another entity's form, relation-only anchors and explicit case changes (`CorrectionText.OtherCaseWords`: 另案, 前案 …) in or between the two sentences. The model is asked three more questions: the named sentence alone must score below 0.40 and each order of the pair joined must reach 0.40. Nothing is added when the model's own negated or requested answer for that type reaches 0.40 on the action sentence or on either joined order, or when it does not return exactly the three answers. Keep the strongest qualifying original action sentence and its score. The check spends only the classifications left after every question, three a confirmation, and stops when fewer than three are left.
    - **Counted group** (prose). It only adds: a detention the model gave on a 等N sentence without a roster stays. After the other checks, a missing detention can use the suspect's own complete original input at 0.40 with no strong conflicting certainty. Require a prior single clause listing all extracted suspects once with matching count, and a shared stated step in that sentence other than detention or a prior marker. The later clause must name a subset immediately followed by the same count and affirm detention of that group. Each named suspect must already have that stated detention on that sentence. Both sentences must be unique and fit the quote limit. Case changes and ambiguous wording such as a partial disposition block the link. Use the strongest eligible original score and action quote. Additions cannot support each other.
    - **A separate investigation** (prose). Remove a stated investigation supported only by strong whole-case answers for an explicitly separate investigation (另案偵辦, 另案偵查 or 另案調查). Each input must fit and name another suspect in that clause or the preceding one. Keep it for a group reference such as 等人 in either clause, 本案 or 共同 in the investigation clause, another investigation cue, strong named or carried support, or sufficient weak scores alone.
    - **Custody in the present case** (judgment prose with a 主文 heading). An unnamed account of this case's detention and release by the lower court followed by its judgment, or a motion to lift detention followed immediately by this court's sentence in the same case, cannot by itself establish a prior record. Require a complete model input within the quote limit and no tagged person in the sentence. Keep the marker on signs of a separate case or criminal history. Prospective imprisonment followed by a flight-risk assessment does not itself show past imprisonment. Remove only a suspect's stated prior marker when its quoted source and every strong original answer meet these checks and weaker answers together fall below 0.40. This changes no custody or sentencing event.
    - **Offence citations in judgments** (judgment prose with a 主文 heading). A sentence can carry a suspect over from the preceding sentence and describe the suspected offence without saying that charges were filed. Remove the indictment only if all strong answers come from such carried sentences, the strongest supplies the quote, all fit the model and the remaining weak answers fall short of 0.40 together. Require 被告, a numbered 第…條 citation and 罪嫌 in that order. Keep the result for any mention of 訴, 檢, 控, 提告, 聲請, 簡易判決, 求刑 or 移送. A strong named or whole-case answer also preserves the result.
    - **Cash bail for the remaining suspects** (prose without a 主文 heading). Check a suspect listed for both detention and stated bail. The last two comma-separated clauses must explicitly distinguish the named suspect detained by court order from the remaining people granted cash bail. Require a count for the remainder or, after 除, a distinct suspect introduced by 餘 with plural wording. A group description such as an occupation ending in 業者 can follow the second name. The grant and amount must directly describe the remainder. Keep bail if the others only raised money for someone else or if any other release term occurs in the sentence. Keep bail on ambiguous names, another case (`CorrectionText.OtherCaseWords`), a changed ruling or competing detention certainty. Remove only stated bail when every strong answer meets these checks, its complete input fits and also scores stated detention at 0.40 or above, and weaker answers alone fall short of 0.40. Use the full sentence even when the displayed quote is shorter. Nothing is added to any other person.
  - At most 1,200 classifications per article: named and carried sentences in text order, whole-case questions, sentences naming another suspect (case-only), then table rows; the paired check above uses only what is left.
  - The asking rules above (whole-case and group sentences, sentences naming another suspect, the order) were chosen on the two dev sets; the held-out test documents have not confirmed them.
  - The labels are the `NEWS_EVENT` types with `NEGATED` or `REQUESTED` where the label says so, and `PRIOR_RECORD` for a prior case (前科, 累犯), which only the model reads.
  - An organisation gets only the steps an organisation can undergo: investigation, search, indictment, conviction, fine, regulatory penalty, asset restraint and confiscation; never arrest, questioning, detention or bail.
  - In the ordinary reading over an entity's sentences a label's probability is that at least one says it (noisy-or, 1 − Π(1 − p)). A label is listed at 0.4 or more (the same bar makes a suspect "have an event" for the whole-case limit above), with that probability rounded to two places and the sentence most likely to say it, at most 200 characters and never cut inside a surrogate pair; ordered by probability. The bar was chosen end to end on the dev documents (0.35 to 0.50 score alike) and checked on the second dev set and the 40 court releases; the cost is the right events the model gives only 0.30 to 0.40. The limits set by a question's shape (an organisation's steps, the five-suspect and case-only limits) and the ruling-below rule are applied while the answers are aggregated, so an answer they exclude adds nothing to a label's probability.
- **Time.** On the PoC machine (12 cores, under other load) tagging takes about 1 s per 1,000 characters and each event classification about 65 ms: 3 to 5 s for a 2,000-character article, up to about 30 s for a long judgment, within a batch job's `Batch:Timeout`. A text with many suspects can reach the 1,200-classification limit, about 80 s more, which with a long text comes close to the default timeout. Event pairs run one at a time: on a CPU, 64 pairs took 7.5 s in padded batches and 4.2 s one at a time. The models rerun on every re-analysis. The [paired evidence](#paired-evidence-opt-in), when set, adds its own calls (listed under its cost, with the bounds past which a document is read without it) within the same `Batch:Timeout`; its time per article has not been measured, and a document it cannot read is read a second time without it.
- **Tried and left out** (reader rules and inference options, with the reason): [news model training](../plan/model-training.md#what-was-tried-and-left-out).
- **Lineage.** `newsModelVersion` in the revision's lineage names both model files by the first 12 hex digits of their SHA-256, each followed by the input options in force (such as `:ascii-lower`), when the models read an article of a hit; else it is null.
- **On a Case.** The system owes the decision on one known Profile person and its explanation, so the models are judged there first ([NewsModelCaseTests](../../tests/Aml.Tests/Integration/Cases/NewsModelCaseTests.cs), through the service and the store):
  - with and without the models, the same Case is equal in every stored value (results, conditions, legal stage, evidence, explanation, rule digest, quality, lineage) except the readout and `newsModelVersion`, even when the model says something the text does not;
  - with the trained models (when `AML_NEWS_MODELS` names their directory, else skipped), the Profile person is the first entity, flagged with the Profile's name and read as a suspect; the step the news states for them is listed, no conviction or acquittal is, and the rules' stage agrees;
  - made-up reports read the same way: a group arrest and referral (林○○等3人) and a decision not to indict (models and rules agree); the Profile person as victim of another's indicted fraud (models: a victim with no step; rules: no stage); a two-defendant judgment (models: the conviction to the Profile person, the acquittal to the co-defendant; rules: CONVICTED from the [order](#stage-from-attached-news)); a sentence in a report's own words (判林○○有期徒刑二年); an acquittal (判林○○無罪); a reversal on appeal; a wanted notice (the models state it; the rules give no stage); the Profile person's husband indicted (no step is the Profile person's).
- **Measured.** The repository ships no news models and sets no `NewsModels:Directory`; a deployment supplies the pair. The retained pair against the three acceptance gates: [news model training](../plan/model-training.md#current-candidate-choice).

#### Paired evidence (opt-in)

An optional second reading of the events, off by default: it runs only when the news model offers `INewsModel.EventEvidence` (the port `Asking/EvidenceModels/IEventEvidenceModels`: a token encoder with int8 vectors of width 768, a reader of a sentence in its earlier context, two readers of a subject's sentences, the participant and owner models and an addition scorer). `OnnxNewsModel` supplies it when `NewsModels:EvidenceDirectory` is set, and the reading uses it only when the model also checks its inputs (`EventInputFits`); otherwise every statement of the reading above runs as it is, on the model as given. With it, the reading logs its event answers (`AnswerLog`), pools repeated sentences where it lists the answers (the later checks read them unpooled), and then decides each subject's events ([decision](#decision)); a document the evidence cannot read gets the reading without it, unpooled. Why it is opt-in: [decisions](../decisions.md#sources-and-list-types).

- **Setting.** `NewsModels:EvidenceDirectory`, unset by default, is read only with `NewsModels:Directory` (set alone it fails the host's start) and only with an event model that reads sentences alone (a document-context or caption model is refused). The news model's version then ends ` evidence:` and the first 12 hex digits of the manifest's SHA-256.
- **The directory** holds `embedding.onnx` (the token encoder), `earlier-context.onnx`, `subject-reader.onnx`, `cast-reader.onnx`, `participants.onnx` (rows of 2,430 values), `earlier-participants.onnx` (rows of 117), `owner.onnx` (rows of 122 features), `addition.json` (the addition scorer: `nets`, two networks of 50 inputs, 24 tanh units and one sigmoid output, scored as their mean; `add`, its bar) and the manifest `evidence.json`: `{"files": {"<file>": "<SHA-256>", …}, "pair": {"ner": "<SHA-256 of ner/model.onnx>", "ev": "<SHA-256 of ev/model.onnx>"}}`. On load every file and the pair's two models are hashed and compared; a missing file, a missing entry, another hash, or a manifest or `addition.json` not of this form stops the load, naming the file. The bundle lies outside the repository, as the pair does.
- **Runs.** One input a run, no padding, every token attended, token type 1 from the segment on; the earlier-context reader's 25 outputs pass through a sigmoid, the two readers' 26 are logits. The participant models take `x` (occurrences × people × width) with every place valid and give a score per person and occurrence (and, for `participants.onnx`, a "no one" score per occurrence); the owner model gives `probability` per row. Each output is read by its name, never its position; each model must declare exactly these float outputs, in any order: `hidden` (the encoder), `logits` (the earlier-context reader and the two readers), `member` and `empty` (both participant models; `earlier-participants.onnx`'s `empty` is not read), `probability` and `components` (the owner model; `components` is not read). A model without these inputs, or with an output missing, added or not float, stops the load, naming its file and the outputs; an output of another length or a value that is not finite is an error of the adapter. The tokens are the pair's vocabulary over the text as written.
- **Token vectors.** The text's tokens are read in windows: from every 192nd token, the 192 tokens with up to 24 before and 24 after, between `[CLS]` and `[SEP]`, all of token type 0; each token takes its states from the window it is central in, rounded through half precision. Each token's 768 values are standardised (mean and variance summed in double precision, the standard deviation at least 0.001). Each value is then the token's twice plus the token before and after (the first and last token standing in for their missing neighbour), times 4, rounded half to even and clamped to ±126, as a signed byte.
- **Earlier-context input.** The event question of the form and sentence (as the event model asks it) is refused when it is over 280 tokens. The earlier text is asked as the same question, and its sentence part (without the closing `[SEP]`) is kept to `min(120, 320 − question − 1)` tokens: when longer, a window of that length starting a quarter of it before the first form marker (clamped to the words), or the last tokens when no form is marked. A form whose opening marker is kept but whose closing marker was cut is dropped from its opening marker on; no words left gives no input. The words go after the form part, then a `[SEP]`, then the sentence part, and token type 1 starts after that `[SEP]`.

- **Label order** (`EvidenceTerms/EventLabels`). The models answer 26 labels in this fixed order: Acquittal, Appeal, Appeal-Negated, Arrest, AssetRestraint, Bail, Bail-Negated, Confiscation, Confiscation-Negated, Confiscation-Requested, Conviction, Detention, Detention-Negated, Detention-Requested, Fine, Fine-Negated, Indictment, Investigation, NonIndictment, Questioning, Referral, RegulatoryPenalty, Search, WantedNotice, prior, RegulatoryPenalty-Requested. The earlier-context reader answers the first 25. A label is the event type for a stated event, the type, a dash and the certainty otherwise, and `prior` for a prior record; its kind is the part before the dash.
- **Repeated sentences** (`Asking/Questions/RepeatedSentences.Pool`). The event answers are pooled before aggregation. Two questions ask the same thing when they have the same entity, the same whole-case and case-only flags and the same sentence once white space is removed; for each label only the highest answer of such questions is kept (the earlier on a tie). Then for each entity, label and the two flags only the two highest of the kept answers remain (the earlier question on a tie); the rest become absent. So answers 0.20, 0.25, 0.19, 0.18 to sentences 甲, " 甲 ", 乙, 丙 keep 0, 0.25, 0.19, 0, and a whole-case question is pooled apart from a named one.
- **Answer log** (`Asking/AnswerLog`). A reading's event answers as given, each with its mention, sentence, the 26 probabilities in label order (0 for a label not answered), and whether it came in the first asking that held questions. Answers not one to one with the questions are not logged.
- **Memo.** Within one analysis `NewsModelMemo` asks the vectors once per text and the earlier-context reader once per form, sentence and earlier text; the other models are asked each time. A stop of the analysis is taken before each evidence call; a call in progress is not interrupted.
- **Parity.** `OnnxEventEvidenceParityTests` runs only where `AML_NEWS_MODELS` (the pair), `AML_EVENT_EVIDENCE` (this directory) and `AML_EVENT_EVIDENCE_PARITY` (the answers exported beside the models: `participants.bin`, `owner.bin`, `addition.bin`, `subject-reader.bin`/`.jsonl`, `cast-reader.bin`/`.jsonl`, `earlier-context.bin`/`.jsonl`) are set; the first two alone run the check that a text gives one vector of 768 a token and that the version names the bundle. Each model is fed the exported inputs and compared with the exported answers by the largest absolute difference and by how many answers fall on the other side of a cut: participant scores under 2e-5 (cuts 0.40 for a person, 0.50 for "no one"), owner probabilities (against the mean of the two exported components) at most 2e-5 (cuts 0.15, 0.40, 0.70), addition scores at most 1e-4 (cuts 0.40 and the bar), the two readers' logits at most 0.003 (cut 0.40 after a sigmoid), all with no answer changing side; the earlier-context probabilities at most 0.05 with at most 2 changing side of 0.40.

##### Participants

`Core/PublicTextReading/NewsModels/Participants` reads, from what the reading already holds (`EventRoster`: the text, the entities, the sentences, the questions and their answers, whether the text is a court's release, which entities are the Profile's, whether it had table rows), which person each event occurrence is about. `ParticipantReading.Read` gives the occurrences, their frames and the evidence, or nothing when a shape is not as expected (sentences that do not hold the text, answers not one a question, vectors not one a token, a re-read not answered one a question, a participant score outside 0 to 1.00001 or with the "no one" score above 1.00001); the caller then leaves the reading as it was. A count n is written as min(1, log2(1 + n) / 5), a flag as 1 or 0; "named" means a form of two characters or more written there, case ignored.

- **Positions.** A place is counted in characters that are not white space, so a sentence's character and a token's start meet. The sentences must hold exactly the text's characters other than white space, in order. Vector 0 is all zeros and token t is vector t + 1; a place falls in the token that starts at it or the last one before it.
- **Sentences asked.** The sentences in the order the questions first ask them, then every other sentence once. A sentence written more than once in the text, or not among its sentences, has no index (−1). Each person's answer for a label in a sentence is the highest among their questions there (0 without one); only the first 25 labels are read (not `RegulatoryPenalty-Requested`).
- **Occurrences.** For each sentence and each of the 25 labels, the label's kind (the part before `-`) names its triggers there (`EventTriggers`): one occurrence a distinct trigger place, in order. Without a trigger there is one occurrence for the whole sentence (anchor −1) only when some person's answer for the label is at least 0.001. A trigger's clause runs between the clause marks `，,；;：:。！？` and line breaks round it (the mark after it included); without a trigger the clause is the sentence. A person is in the trigger's clause when one of their mentions in the sentence is.
- **The 117 features** of a person at an occurrence:

| Index | Feature |
|---|---|
| 0, 1 | the person's answer p for the label; clamp(ln((p + 0.00001) / (1 − p + 0.00001)), −9, 9) / 9 |
| 2–5 | asked in the sentence, named in it, asked as whole-case, asked as case-only |
| 6–9 | suspect, victim, official, organisation |
| 10–13 | counts of the person's mentions in the text, their mentions in the sentence, the persons, the persons named in the sentence |
| 14, 15 | a court's release; the sentence names a group (`等2人` …) |
| 16–19 | named in an earlier sentence; 1 / (sentences back to the nearest one naming them); 1 / (sentences on to the next); first mention's place / sentence length |
| 20–23 | counts of the sentence's triggers, of its length / 8, of the person's labels at 0.4 or more; the person's answer for `prior` |
| 24–33 | the label's trigger count, exactly one, trigger at or after the nearest mention, both in one clause, 1 / (1 + distance / 8), 1 / (1 + clauses apart), another person named between them, another person named in the trigger's clause, trigger place / sentence length, a certainty label |
| 34–58 | the label, one-hot over the 25 |
| 59–70 | anchored; in the clause: prior words (曾經, 先前, 前案, 前科, 曾因, 刑滿, 前次, 前已, 曾遭), another case (另案, 他案, 別案, 本案以外), this case (此次, 這次, 本案, 本次, 本件), joint words (共同, 一同, 等人, 均, 分別, 一併, 一起); counts of the label's triggers before and after, of persons in the clause; another trigger in the clause; the sentence not asked; count of clause length / 4; request words (聲請, 請求, 建請, 求處) |
| 71–82 | in the trigger's clause; another person named between the mention and the trigger; counts of others in the clause with the same role and another role; the highest answer of the others in the clause; the mention after the trigger; another trigger of the label nearer the mention; any trigger between; in the clause before the trigger with no one between; in the clause with joint words; in the clause with victim words (被害人, 受害者, 告訴人); with counsel or witness words (辯護人, 代理人, 律師, 證人) |
| 83–110 | the word path: up to 16 words before the trigger (zeros first) and 12 from it (zeros after), over the sentence with the one before and after (each joined by a boundary word): 1 the person, 2–6 a suspect, victim, official, organisation or other person, 7 a trigger (not the anchor itself), 8 a boundary, 9–23 the word classes of `WordClasses` |
| 111–116 | before, then from the trigger: 1 / (the person's rank among the mentions by distance + 1), 1 / (1 + distance / 24), nearest |

  Beside them the three vectors: the trigger's middle character (the sentence's middle without a trigger), the person's mention nearest it, and the place half-way between; 0 for a sentence without an index, and the last two 0 for a person not named in the text.
- **The frame** (ten values a person) of a triggered occurrence in an indexed sentence starts as the trigger's clause (up to the mark after it, not included). While no one is named in it, it has been widened fewer than two times, no stop word (另案, 他案, 前案, 前科, 本案, 本件, 另因, 至於, 另涉, 另一起, ；) is in it, and the mark before it is not a sentence end (；;。！？), it takes the clause before, unless that clause holds a stop word or a trigger; at a sentence's start it takes the whole sentence before (at most 160 characters, no stop word, no trigger) and widens no more. A name inside another person's longer name there is not a second person. The persons are joint when there are two or more and they are chained (only 、及與和暨, space or / between, at most 5 characters apart), or the frame holds 共同, 分別, 一同, 一併, 均, 各自, 等人, 二人, 兩人, 三人, or names a group. Values: framed (1), named in the frame, named jointly, the only one named, crossed into the sentence before, more than one trigger in the frame, count of persons named, widenings / 2, named last, and the re-read (−1 unless asked). An occurrence without a trigger or a sentence index has 0 for the first nine and −1 for the re-read.
- **Re-read.** Where the frame is not the whole sentence and the person's name and frame fit the event model, the model is asked on (name, frame) alone: joint frames first, then crossed ones, then answers under 0.4, then by sentence, trigger and name; each pair once, at most 12, and no more than the classification limit (1,200) leaves after the reading's questions. The value is the label's answer, 0 when a contrary certainty label of it reaches 0.4.
- **Models.** Occurrences go to the models 128 at a time. The current model reads 2,430 values a person: the 117 features, the three vectors and the frame's first nine values; the earlier model reads the 117 features. A person at an occurrence is evidence when either model gives 0.40 or more; it is **paired** when both do. It is **lost** when another person in the trigger's clause has a smaller of the two scores at 0.40 or more and above this person's smaller one. It is **shared** when the clause has joint words or the sentence names a group; **local** when the re-read reaches 0.40.
- **Supported** (`SupportedEvents`): a person's label is supported when (the reading's answer is at least 0.40 or the evidence is paired) and (it is not lost, or shared, or in the trigger's clause) and (the answer is at least 0.40, or in the trigger's clause, or the smaller score at least 0.70); or when the person is named in the frame and the re-read reaches 0.40, the frame neither crossing nor holding several triggers unless the evidence is paired.

##### Owners

`Core/PublicTextReading/NewsModels/Owners` reads, from the reading's entities and its logged answers (`AnswerLog`), which labels each subject keeps. A comparison keeps each side's own type: a float score against a double bar, so a score of exactly 0.70 as a float (0.69999999) is below 0.70, and 0.90 (0.89999998) below 0.90, while 0.40 and 0.15 as floats reach their bars.

- **Subjects** (`EventSubject`). With Profile names, the Profile's entities together are the first subject (also when there is none), then every other entity alone; without, each entity alone. A subject's forms are its names and other forms (case ignored); a logged answer belongs to every subject with its mention among the forms. Its listed probability for a label is the highest the reading listed (0 when none). **Targets**: with Profile names the first subject; without, each suspect that is not an organisation. The **interested** subjects are the suspects and, with Profile names, the first subject.
- **Active labels.** A target's label is active when the reading listed it at 0.40 or more, any first-asking answer to any mention gave it 0.015 or more, another interested subject has it listed at 0.40 or more (a **rival**), or a later asking of the target gave it 0.05 or more.
- **The 122 features** of a target and active label (a count n written min(1, log2(1 + n) / 5)). *Mine* are the target's first-asking answers, *direct* those in a sentence naming it, *carried* the rest, *checks* its later askings:

| Index | Feature |
|---|---|
| 0, 1 | listed at 0.40; the listed probability |
| 2–6 | no Profile names; suspect; organisation; victim; official |
| 7–16 | counts of forms, mentions, sentences naming it, mine, direct, carried, checks, subjects, interested subjects, sentences |
| 17–19 | table rows; a court's release; no entity |
| 20–45 | the label, one-hot over the 26 |
| 46–53 | count of other labels listed; another listed of the same kind; counts of rivals and of peers; the highest first answer to any mention; a certainty label; the label is `prior`; `prior` listed |
| 54–58, 59–63, 64–68 | over direct, carried, checks: the highest answer, the second, counts at 0.4 and at 0.1, 1 − Π(1 − p) |
| 69–81, 82–94 | the sentence of the highest direct, then carried, answer (zeros without one): 1; names a group; counts of other subjects named and of suspects among them; the highest first answer there to another's mention (t); the answer − t; count of the label kind's triggers there; the target's first mention within 12, within 40 characters of one (9999 without); a sentence naming the target within 1, within 3 sentences; another named subject listed it; count of length / 10 |
| 95–102 | over rivals, the highest: count of labels both listed; their share of the labels either listed; share of the target's sentences naming the rival; the rival named in all of them; its listed probability where it shares a sentence; its listed probability; a first answer at 0.40 in a group sentence; a first-asked sentence naming a group and two subjects |
| 103–121 | counts of rivals listing just the target's other labels, and of those sharing a sentence; of rivals asked in a sentence the target was asked in, sharing a sentence, asked in exactly the same sentences; the highest overlap of first-asked sentences; of the rivals' sentences answering the label at 0.4, those naming the target, naming no one, naming a group, first-asked for the target; of the target's first answers at 0.4, those at 0.90, those in a sentence naming only it, with `prior` at 0.4, with another label at 0.4, with another of the same kind; no other label listed; no direct answer; no first answer |

- **Vote** (`OwnerVote`). The owner model scores every target's active label. A label the reading listed at 0.40 is kept at a score of 0.15 or more, one it did not at 0.70 or more; the model is **confident** at 0.40. A subject not targeted, or a label not active, keeps what the reading listed. Scores not one a row leave no vote.
- **Lists** (`NameLists`). In a sentence naming two or more roster subjects (the targets and the suspects that are not organisations; forms of two characters or more, longest first, one a place) with no names overlapping, names part a list when only 、及和與暨, the ideographic space, space or / stand between them, at most 5 characters apart. A list's scope runs from the clause mark (，,。！？；;：: and line breaks) before it to the clause mark before the next name; a list whose scope would hold another name gives nothing. A listed name's local scope is the scope with the list replaced by that name alone; kept when it differs from the sentence, is longer than the name and one character, and both texts fit the event model.
- **Shared events** (`SharedListEvents`). Each listed name is asked again on the whole sentence and on its local scope; a label at 0.40 is given. A target's **core** set is what it kept, plus each label its local scope gives at a site where some subject of the sentence kept a label, when another subject of its list kept the label and that subject's own scope or sentence gives it at such a site, or when the sentence names a subject outside the list, the owner model is confident of the label, and the whole sentence gives it. Answers not one a question leave no core set.

##### Clauses

`Core/PublicTextReading/NewsModels/SuspectClauses` asks the event model about each suspect's own clause alone (`ClauseWindows`).

- **Windows.** A form of two characters or more belonging to one entity only is placed in each sentence (case ignored); suspects' places are taken left to right, none inside another. In a sentence with a procedure hint (偵, 查, 辦, 案, 嫌, 捕, 獲, 扣, 押, 審, 訊, 傳, 問, 送, 判, 訴, 保, 釋, 罰, 裁, 刑, 搜, 沒收, 通緝, 收監, 拘, 約談, 移交, 到案, 具結), each suspect place gives up to three windows, each within the stops round it (另案, 他案, 本案, 本件, 本次, 這次, 至於, 另因, 另涉, ；;。！？): its clause between the clause marks ，,：:; that clause with the clause before and after, each only where no other suspect is named in it; and 72 characters before to 92 after the name. A window, its white space trimmed, is kept when it holds the name, is 4 characters or more, holds a hint and fits the model. It is **solo** when no other suspect is named in it. A sentence of at most 112 characters naming no suspect and holding no stop (its end marks 。！？ aside) is **carried**: joined after a line break to the sentence before from its last suspect's name, when that sentence named only that suspect and the name stands at most 90 characters before its end.
- **Asked.** One question a distinct (entity, sentence, window, form), the first 480 in sentence order (a cap that cuts short, [cost](#decision)). Answers not one a question leave no windows.
- **Own clause** (`OwnClauseEvidence`), for a label of the subject: **alone** when a solo window answers it at 0.4 or more; **stated twice alone** when such a window within the sentence answers it at 0.9 or more without the label's cue (a trigger of its kind; for `prior` a word of an earlier case: 前科, 前案, 他案, 另案, 刑滿, 服刑, 出獄, 累犯, 假釋, 曾犯, 曾因, 曾遭, 曾經, 曾被, 前曾, 先前曾) and another solo window of the same sentence at 0.8 or more.
- **Rival clause** (`RivalClauseEvidence`): **read for another** when, of the sentences where the subject's questions answer the label at 0.4, some and all are answered at 0.8 in another suspect's solo window within them holding a trigger of the label's kind, and none names a group (or 均遭, 一併, 分別, 全案, 共同, 等人, 一同, 他們, 兩人, 全數, 全體) (for `prior`, a sentence not naming the subject counts neither way); **matched** when the subject's solo window within a sentence with the label's cue answers it at 0.4; **contrary** when, not matched, such a window gives a certainty of the label (`<label>-…`) 0.8.

##### Cross-sentence inputs

`Core/PublicTextReading/NewsModels/CrossSentence` prepares what the readers of a person across sentences are given.

- **Case phases** (`CasePhases`). The last of these words in a sentence gives its phase: an earlier hearing of the case −1 (原審, 前審, 一審, 二審, 三審, 歷審, 更審, 發回, 上訴審, 前經…法院, 原判決, 先前裁定, 原裁定), this case −2 (本案, 本次, 本件, 此案, 這次, 這起, 這回, 現今, 如今, 目前, 這宗, 近來), an earlier case 2 (前案, 他案, 另案, 舊案, 前科, 累犯, 刑滿, 出獄, 服刑, 假釋, 曾犯, 前因, 曾因, 前曾, 曾遭, 曾被, 過去曾, 早年曾, 另因), an earlier time 1 (過去, 早年, 當年, 先前, 此前, 曾經, 曾於, 之前, 早在, 多年前), a change of subject 0 (至於, 另名, 另位, 另一名, 另外一名). A sentence without one is 1 within two sentences after an earlier case while it names no suspect or one named there, else 0.
- **Earlier context** (`EarlierContext`). A question (form, sentence) is asked again with the text before it: back to the nearest of the four sentences before naming the form, else the sentence before, joined by 。. Not for a sentence written more than once, a form under two characters, a sentence naming the form, or the first sentence; the model asked once a distinct (form, sentence); its 25 answers are the question's **context answers**.
- **Evidence sentences** (`EvidenceSentences`). In each sentence written once, the pool is its suspects and the persons asked there. The sentence is read when the pool is not empty and a trigger of a label's kind is there, a pool person's answer or context answer reaches 0.01, or its phase is above 0; then each pool person asked there or named there (case ignored), in roster order.
- **Marks** (`SentenceMarks`). A sentence's tokens, digits read as unknown, each after a mark at its place: a trigger 6 + its kind's index (the label kinds in label order, 6 to 23), a word of an earlier case 24, of this case 25, of a change of subject 26 (a word over a trigger at one place). A sentence with a phase above 0 adds 29 after the segment, below 0 30. 28 ends an earlier sentence. Inputs are at most 208 tokens: the body is cut round the subject's mark (a third of the room before it), else round the first trigger.
- **Subject reader input** (`SubjectMarkedInput`). The subject as the stand-in name 甲某 between marks 1 and 2, any other person 27; question segment: [CLS] 甲某 [SEP]. Where the sentence does not name the subject, the sentences before back to the nearest naming it (at most three back, else the one before), each ended by 28, cut to 70 tokens from 17 before the subject's last mark (else the last 70), then [SEP].
- **Person codes** (`PersonCodes`). Every person a code [31 + n mod 60, 31 + n div 60], n numbering the document's tagged names in order (as tagged, before a Profile name is written in), then any roster name not among them. Past 3,600 names, or with two roster entities of one name, the cast reader is not asked.
- **Cast reader input** (`CastMarkedInput`). The subject's code between 1 and 2, another person 27 and their code, a place two persons share 27 alone; question segment: [CLS] code [SEP]. Where the sentence does not name the subject: the nearest earlier sentence naming it, 68 tokens if it is the sentence before else 36 (a third before the subject's last mark), then 28; when that is not the sentence before, 26 if a word of time or a change of subject or of phase lies between, else 28, then the last 32 tokens of the sentence before (60 when no earlier sentence names the subject); then [SEP]. An input whose subject mark, named here or earlier, is cut away is not asked.
- **Bag score** (`BagScore`). Over a person's distinct inputs, a reader's logits per label: top the highest; p = sigmoid(0.7 · top + 0.3 · Σ wᵢ sᵢ / Σ wᵢ), wᵢ = exp((sᵢ − top) / 0.75), in double; an empty bag gives 0.

##### Decision

`Core/PublicTextReading/NewsModels/PairedEvidence` decides, after every check of the reading above, which of the 26 labels each subject lists (`PairedEvidenceReading`, entered from `NewsModelReading.Read`). It reads what the reading already holds (no second tagging or asking of the reading's questions); the subjects, the owner vote and the core sets are those of [owners](#owners), built from the reading's own listed events.

- **Who is decided.** With Profile names, the one subject of all the Profile's entities; a reading with no Profile entity decides nothing and keeps what the pooled reading listed. Without Profile names, every entity alone, organisations and persons not suspected included (for them, not being targets, the core set is what the reading listed). Every other entity keeps what the reading listed.
- **Addition score** (`AdditionFeatures`). 50 features of the subject and label, scored by the addition scorer; nothing speaking for the label (not found, no owner score, no answer and no context answer at 0.001, no occurrence, no participant evidence) scores 0. Features: found, core, the listed probability, the owner score, the highest answer, the highest in a sentence naming the subject and elsewhere, the highest context answer, the highest smaller of answer and context answer, counts of answers and context answers at 0.4, of participant evidence and of anchored occurrences, the highest earlier, current and smaller participant score, any lost, framed, local, crossed or in the trigger's clause, count of persons, no Profile names, a court's release, a suspect, count of labels listed at 0.40, a certainty label, `prior`, any context answer; then 18 values of the strongest occurrence row of the subject (by answer, framed, then feature 28): features 2, 3, 4, 5, 11, 13, 15, 17, 18, 24, 28, 29, 30 and frame values 1–5; the highest answer of the other persons at the label's occurrences; the highest re-read (at least 0); any framed.
- **Settlement** (`EventSettlement`). The addition score is compared as a float with its bar and with 0.40 and 0.80 as floats; the answers, context answers and re-reads with 0.40 as a double. *Found*: the core set or a label a subject's person is supported for. *Evidenced*: at an anchored occurrence of the label in an indexed sentence, for a person of the subject, the answer, the occurrence's widest context answer (−1 for `RegulatoryPenalty-Requested`), the participant evidence paired, or the re-read reaches 0.40. *Paired*: the participant evidence there is paired. *Admitted* = found, or the addition score at its bar and evidenced. *Exclusive* = read for another, not matched, not paired, not alone; *qualifier* = contrary, a score under 0.80, not paired; *gate* = (exclusive with a score under 0.40, or qualifier) and not alone. *Settled* = admitted and not gated, or stated twice alone.
- **Paired-evidence rule** (`PairedEvidenceRule`): a label is listed when settled, or when paired and the subject reader or the cast reader scores it at 0.40 or more (a score that is not a number reaches nothing).
- **Readers asked lazily.** A reader is asked only for a label not settled and paired: the subject reader first, over the subject's whole bag (the evidence sentences of the subject's persons); the cast reader only when the subject reader's score for the label is under 0.40. A subject is decided once for all its entities, and each of its two bags is scored at most once and reused across labels, so the scores are those of reading every bag.
- **What changes.** A listed label of the 26 that the subject did not decide is removed from each of its entities; a decided label none of them lists is added to the subject's first entity. A label outside the 26 is kept as read.
- **An added event** takes the highest of the evidence that can admit it, never under 0.40 (the listing threshold, under which no event is listed; where every admitting score is lower the probability is that threshold, not a measured probability): the owner score, the addition score, the smaller participant score of a paired occurrence, the answer of the subject's own clause windows, and the reader score that passed (rounded to two places as every listed event). Its quote is a sentence of the text, cut to 200 characters as every quote: of the subject's participant evidence for the label with the highest smaller score, else of the subject's question with the highest answer for it, else the subject's first evidence sentence; without any, the label is not added.
- **Unexpected shapes.** Every failure of a model call reaches the reading as `InvalidDataException`, the port's one declared failure (the adapter turns any failed run or output into it, the cause kept inside; running out of memory and a stop pass as they are). A document the evidence cannot read is read as without it: the reading runs again on the model as given, unpooled, and nothing of the evidence is kept. That is the case when a shared input does not have its expected shape or fails (the tokens, the vectors, the participant, earlier-participant or owner models, a vote, core sets, occurrences, context answers, evidence sentences or clause windows not one an input, an answer of the wrong width among them) or a bound below is passed. A subject whose own inputs fail (the two readers, the addition scorer, a marked input, its clause evidence, a feature that is not finite) keeps what the pooled reading listed. The evidence never fails the reading.
- **Cost.** Beyond the reading's 1,200 questions: the scope questions below, at most 12 re-reads, at most 480 clause windows, one earlier-context question a distinct (form, sentence), one reader input a distinct evidence sentence and subject. Two caps cut short, and the rest of the evidence is read as usual; the measured configuration ([model training](../plan/model-training.md#news-models)) was read under both:
  - the clause windows (`EvidenceBounds.MaxClauseWindows`): past 480 the windows of later sentences are not asked, so a suspect named only there has no own-clause evidence (alone, matched or contrary) and no window of theirs makes another subject's label read for another;
  - the re-reads (`EventFrames.MaxRereads`, and no more than the classification limit leaves): a (name, frame) past them in the [re-read](#participants) order is not asked, so its occurrences keep no re-read (−1): the frame's re-read neither supports the person nor makes the label evidenced, and the addition score's highest re-read does not count it.

  The sizes in `EvidenceTerms/EvidenceBounds` are never cut short; past one the document is read as without the evidence:
  - 32,768 tokens of the text: the token vectors are 768 bytes a token, 25 MB at the bound, and the encoder runs once a 192-token window;
  - 200,000 occurrence rows (occurrences × persons): the participant models read 2,430 floats a row, 1.9 GB of input in all at the bound, in runs of 128 occurrences (62 MB for 50 persons);
  - 1,200 scope questions for the shared events (two a listed name), as many as the reading's own;
  - 2,000 reader inputs in one subject's bag: each is a run of a reader over up to 208 tokens, and at worst both readers score the bag.
- **Time.** Tens of seconds a document on six cores, minutes for a long one. The worst case is a document the evidence cannot read (a shape not as expected, or a bound passed): it is read twice in full, pooled with the evidence and then unpooled without it, plus whatever the evidence asked before it stopped. The development sets' largest readings and the timing sample are in [model training](../plan/model-training.md#news-models).

## Phase 1 constraint

General free-news event understanding is out of scope. Structured Profile fields, bounded Notes sections and explicit citations are used. That no model makes a decision, and that the legal stage reaches a result only through the fixed vote rule, has its home in [screening and sources: the vote of three readers](../domain/screening-and-sources.md#the-vote-of-three-readers); the vote is built as the [three readers](#three-readers). The [news digest](#news-digest) reads people and events from the news by fixed rules, and the [news models](#news-models) beside it, for the reviewer only ([decisions: sources and list types](../decisions.md#sources-and-list-types)).

How news content is used (every article listed, nothing generalised, nothing swapped, the event date kept apart, one event one piece of evidence): [screening and sources: using news content](../domain/screening-and-sources.md#using-news-content).

## Source versus customer result

The rule has its home in [screening and sources: source and customer result](../domain/screening-and-sources.md#source-and-customer-result). The category is recorded as `riskCategories` on the [SourceConditionResult](pipeline-api-and-batch.md#sourceconditionresult).

## Disposition recommendation

The Article 22 recommendation, its rules ①, ② and ③, the 2026-10-14 ruling and the verification records have their home in [screening and sources: disposition recommendation](../domain/screening-and-sources.md#disposition-recommendation). The identity decision is made by `IdentityDecisionPolicy` ([identity adjudication](identity-adjudication.md)), the recommendation by `DispositionPolicy` (below).

### Article 22 mapping

The mapping table: [screening and sources: Article 22 mapping](../domain/screening-and-sources.md#article-22-mapping).

### DispositionPolicy

`Cases/Assessment/DispositionPolicy` makes the recommendation. Its result (`recommendation`, reason codes, pending checks) is on every hit and in the explanation's conclusion, with `advisory: true` ([DispositionRecommendation](pipeline-api-and-batch.md#dispositionrecommendation)).

#### Default

The default rows: [screening and sources: default](../domain/screening-and-sources.md#default).

#### Article 22-1: foreign PEP presumption

The rule and its nationality table: [screening and sources: Article 22-1](../domain/screening-and-sources.md#article-22-1-foreign-pep-presumption). A nationality value that did not map to a country is recorded as `AMBIGUOUS:<field>`.

- ① is exercised by [AUG-03-01 and AUG-03-02](../plan/poc-delivery-plan.md#augmented-cases); GC-09 is in the validation backlog.

#### Article 22-2: adverse news unrelated to ML/TF/PF

The rule: [screening and sources: Article 22-2](../domain/screening-and-sources.md#article-22-2-adverse-news-unrelated-to-mltfpf); the relevance is read by the heuristic of [AML relevance of adverse news](#aml-relevance-of-adverse-news) and carried as `amlRelevance`.

- The per-condition handling is implemented and pending business approval ([open question](../plan/open-questions.md#article-22)).
- ② is exercised by [AUG-02-13](../plan/poc-delivery-plan.md#augmented-cases); GC-10 is in the validation backlog.

#### Article 22-3: cannot be determined

The rule: [screening and sources: Article 22-3](../domain/screening-and-sources.md#article-22-3-cannot-be-determined).

### Direct identifiers and the 2026-10-14 ruling

The direct identifier is defined in the [glossary](../domain/glossary.md#terms); the 2026-10-14 ruling and how it is flagged have their home in [screening and sources: the 2026-10-14 ruling](../domain/screening-and-sources.md#the-2026-10-14-ruling). How the ruling applies to REVIEW and PROBABLE_MATCH pairs is an [open question](../plan/open-questions.md#article-22); the flag is checked by GC-12.

### Verification records

The checks, their triggers, results and rules have their home in [screening and sources: verification records](../domain/screening-and-sources.md#verification-records). The system lists each triggered check as a code in `pendingChecks` ([VerificationRecord](pipeline-api-and-batch.md#verificationrecord)).

### Prior manual decisions

Earlier manual decisions found in the input ("是否符合名單", "理由", 客戶檢核處理紀錄) are stored as ImportedDecision and never used as evidence ([extraction](extraction-and-normalization.md#legacy-review-records)). Source flags are not decisions and remain usable.
