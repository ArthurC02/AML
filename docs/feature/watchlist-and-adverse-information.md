# Watchlist and Adverse Information Screening

> Module: Source Screening and Risk Assessment. The [disposition recommendation](#disposition-recommendation) follows the bank's operating procedure Article 22 and the legacy name-screening rules ([decisions: identity and identification](../decisions.md#identity-and-identification)).

## Scope

This document covers:

- the list types, and how a Profile's list type is determined from its flags and category;
- the source condition of each list type: Sanction, PEP/RCA, official lists and adverse news (including court rulings);
- the legal stage read from attached news, and its three readers;
- the news digest and the news models;
- the advisory Article 22 recommendation and the verification records.

Identity is decided separately ([identity adjudication](identity-adjudication.md)). Identity and source condition meet only in the [combination matrix](pipeline-api-and-batch.md#combination-matrix). Fraud is one risk category among others, and list types follow the bank's vocabulary ([decisions: sources and list types](../decisions.md#sources-and-list-types)).

## List types

```text
SANCTION
PEP
RCA
SIE                 # state-owned or state-invested enterprise
OFFICIAL_WANTED_LIST
OTHER_OFFICIAL_LIST
ADVERSE_MEDIA
BANK_INTERNAL_LIST
```

A Profile can carry several.

## List-type determination

### Flags and category

Each candidate row carries four source flags: PEP, 黑名單 (blacklist), 負面新聞 (adverse news) and `Is RCA?`. A flag with a value (`NO` counts as a value) decides the list types it speaks for. A mapped category whose flag is `MISSING` keeps its [category](#category-mapping) condition.

| List type | Flag that speaks for it |
|---|---|
| PEP | PEP |
| SANCTION, OFFICIAL_WANTED_LIST, OTHER_OFFICIAL_LIST | 黑名單 |
| ADVERSE_MEDIA | 負面新聞 |
| RCA | `Is RCA?` |
| SIE, unmapped category | none; the category decides |

- PEP `YES` → PEP HIT; `NO` → PEP NOT_HIT.
- 負面新聞 `YES` → ADVERSE_MEDIA HIT; `NO` → ADVERSE_MEDIA NOT_HIT.
- 黑名單 `YES` → SANCTION, OFFICIAL_WANTED_LIST or OTHER_OFFICIAL_LIST, decided from approved source fields:
  - an official-list entry naming a sanction (its list name holds `Sanction` or `Specially Designated`, any case, or 制裁), or a Sanction category, gives SANCTION;
  - an active wanted list gives OFFICIAL_WANTED_LIST;
  - any other official-list entry or category gives OTHER_OFFICIAL_LIST;
  - if they do not decide it, the type is UNKNOWN with `BLACKLIST_TYPE_UNDECIDED` and goes to review.
- 黑名單 `NO` → NOT_HIT, except that it never clears a Sanction category, nor an official-list entry naming a sanction (with or without a Sanction category) unless the entry's status says it is no longer in force: that SANCTION condition is UNKNOWN with `FLAG_CATEGORY_CONFLICT`. The statuses that say so are `Delisted`, `Inactive`, `Removed`, `Expired`, `Revoked`, 已除名 and 解除; any other status, blank included, holds the condition at UNKNOWN. When nothing decides the type, the NOT_HIT condition has type UNKNOWN (basis FLAG). An active wanted-list entry makes it an OFFICIAL_WANTED_LIST condition that is NOT_HIT and still carries the legal stage WANTED.
- No flag speaks for an unmapped category: whatever 黑名單 says (`YES`, `NO` or unparseable), the unmapped category keeps its own UNKNOWN condition with basis UNMAPPED and `UNMAPPED_CATEGORY`, beside the 黑名單 condition of undecided type; it is never NOT_HIT.

An entry's status is read trimmed and ignoring case (`ACTIVE ` is `Active`).
- `Is RCA? = YES` → RCA HIT, whatever the other flags say: with `IS_RCA_FLAG` (basis FLAG) when no RCA category is mapped; with an RCA category the category's HIT stands (basis CATEGORY_MAPPING) and `IS_RCA_FLAG` is not added.
- `Is RCA? = NO` never clears an RCA category: that RCA condition is UNKNOWN with `FLAG_CATEGORY_CONFLICT`. Without an RCA category it adds nothing.
- Otherwise a flag that contradicts the category wins. The flag is never overwritten, and the conflict is recorded: when any of the PEP, 黑名單 or 負面新聞 flags has a value and a mapped category is left without a HIT condition, every condition of the Profile carries `FLAG_CATEGORY_CONFLICT`.

The flags are read per candidate row (`SourceValues.Flag`, [source flags](extraction-and-normalization.md#source-flags)) and merged per Profile: YES wins over UNPARSEABLE, which wins over NO. UNPARSEABLE gives an UNKNOWN condition with `FLAG_UNPARSEABLE`. `Is RCA?` is not one of the three list flags (PEP, 黑名單, 負面新聞): an unparseable `Is RCA?` adds nothing, no RCA condition of its own and no `FLAG_UNPARSEABLE`, and an RCA category keeps its HIT.

The column order is assumed until the bank confirms it ([open questions](../plan/open-questions.md#data-and-source)): … 理由, Is RCA?, Name Property, PEP, 黑名單, 負面新聞. The samples stop at Is RCA?, so their PEP, 黑名單 and 負面新聞 flags are MISSING and the category mapping below applies.

### Category mapping

Applies to every mapped category whose flag is `MISSING`, and so to all of them when the PEP, 黑名單 and 負面新聞 flags are all `MISSING`:

| Source category | List type |
|---|---|
| Politically Exposed Person | PEP |
| Relative or Close Associate | RCA |
| Sanction (any subcategory) | SANCTION |
| State Owned / State Invested | SIE |
| Adverse Media | ADVERSE_MEDIA |
| Other Official List, Other Exclusion List | OTHER_OFFICIAL_LIST |
| SIP – Other Official List / Other Exclusion List | OTHER_OFFICIAL_LIST |
| SIP – a crime subcategory (list below) | ADVERSE_MEDIA, with the subcategory as risk category |

The SIP crime subcategories: Financial Crime, Tax Crime, Trafficking, Human Trafficking, Narcotics, Drug Trafficking, Organised Crime, Terror / Terrorism, Corruption, Bribery & Corruption, Money Laundering, Fraud, War Crimes, Cybercrime, Environmental Crime, Corporate Crime.

- Subcategories do not change non-SIP types.
- An SIP subcategory not in the list, or no subcategory (e.g. Regulatory Enforcement List), is unmapped: `UNKNOWN` with `UNMAPPED_CATEGORY`, never assumed to be adverse media.
- `BANK_INTERNAL_LIST` is in the bank's vocabulary ([decisions: sources and list types](../decisions.md#sources-and-list-types)) but no mapping produces it: no export field marks a bank-internal list yet ([open questions](../plan/open-questions.md#data-and-source)). A bank-internal category, an internal PEP list included, is therefore unmapped (`UNKNOWN` with `UNMAPPED_CATEGORY`) and goes to review.
- SIP (Special Interest Person) is not SIE; Dow Jones Special Interest Entity is not SIE either.
- Unmapped categories are copied verbatim into the explanation and left as UNKNOWN for review.

### RCA

The list type RCA (a PEP's relative or close associate) is not the Case's related party. Its scope: [RCA relationship scope](#rca-relationship-scope).

### Received page

A person read from a page the Case names has no flags and no category. Its one condition is ADVERSE_MEDIA with basis `PAGE_READING` and the stage the page reading voted for that person ([external sources](external-sources.md#matched-against-the-customer)):

- a victim's or an official's role word the rules read next to the name, with no suspect's, gives `NOT_HIT` with `PAGE_PERSON_NOT_SUSPECT`; 證人 does not (a co-defendant testifying is written so, [measured](external-sources.md#matched-against-the-customer));
- otherwise a stage gives `HIT`, no stage `UNKNOWN`.

AML relevance is read from the page's text as for attached news; risk categories are not read from a page. The stored page person does not carry the three relevance facts, so they are still read from the pinned page text when the Case is analysed (`CaseAnalyzer.PageHit`), the one text read of a source condition at Case time.

A firm a page's judgment names, a candidate of a legal-person subject, has one condition too: ADVERSE_MEDIA with basis `PAGE_JUDGMENT`, by a fixed rule from the page's judgment, no stage read ([a firm named on a received page](external-sources.md#a-firm-named-on-a-received-page)): tier `NOT_NEGATIVE` gives `NOT_HIT`, any other tier `UNKNOWN`; never `HIT`.

### Reason codes

| Code | Meaning |
|---|---|
| `PAGE_PERSON_NOT_SUSPECT` | a received page's person read as a victim or official (not a witness), with no suspect's word; NOT_HIT |
| `PAGE_STAGE_NOT_READ` | a received page's suspect with no stage read and no stage code saying why; UNKNOWN |
| `PAGE_FIRM_STAGE_NOT_READ` | a firm a received page's judgment names, on a page judged negative; its stage is not read; UNKNOWN |
| `PAGE_JUDGED_NOT_NEGATIVE` | a firm on a page judged `NOT_NEGATIVE` (a guard: the judgment gives such a page no parties); NOT_HIT |
| `FLAG_UNPARSEABLE` | a flag value could not be read; UNKNOWN |
| `FLAG_CATEGORY_CONFLICT` | a flag contradicts the category; the flag wins, except that 黑名單 = NO against a Sanction category or an entry naming a sanction not shown to be out of force, and `Is RCA? = NO` against an RCA category, give that condition UNKNOWN |
| `OFFICIAL_LIST_ENTRY_NOT_ACTIVE` | see [other official list condition](#other-official-list-condition) |
| `BLACKLIST_TYPE_UNDECIDED` | 黑名單 = YES, but the source fields do not decide the list type |
| `IS_RCA_FLAG` | the RCA condition comes from `Is RCA? = YES` |
| `UNMAPPED_CATEGORY` | the category has no list type; UNKNOWN for review |
| `SANCTION_MEASURE_NOT_CONFIRMED` | see [Sanction condition](#sanction-condition) |
| `RCA_OUTSIDE_STATUTORY_SCOPE` | see [RCA relationship scope](#rca-relationship-scope) |
| `STAGE_READERS_DISAGREE` | the readers that answered read different stages; a reviewer reads the stage in the news ([three readers](#three-readers)) |
| `STAGE_READER_NO_ANSWER` | the missing-answer indicator: a configured stage model's answer is missing; stage UNKNOWN without a basis ([three readers](#three-readers)) |
| `STAGE_NEWS_ITEMS_DIFFER` | the Profile's news items read different stages; stage UNKNOWN without a basis ([several news items](#several-news-items)) |
| `STAGE_SECOND_LOOK_CONFIRMED` | the second look confirmed the stage the two stage models agreed on against the rules ([three readers](#three-readers)) |

## Risk categories

```text
FRAUD
BRIBERY
CORRUPTION
FORGERY
BREACH_OF_TRUST
TAX_EVASION
TAX_CRIME
FINANCIAL_CRIME
MONEY_LAUNDERING
TERRORISM
TRAFFICKING
HUMAN_TRAFFICKING
DRUG_TRAFFICKING
ORGANISED_CRIME
WAR_CRIMES
CYBERCRIME
ENVIRONMENTAL_CRIME
CORPORATE_CRIME
MARKET_ABUSE
SMUGGLING
ARMS_TRAFFICKING
VIOLENT_CRIME
THEFT
EXTORTION
COUNTERFEITING
SEXUAL_OFFENCE
```

A source Profile can carry multiple categories. MARKET_ABUSE through SEXUAL_OFFENCE are given only to offences read by the [news digest](#news-digest). They follow the FATF designated categories of offences and the predicate offences of 洗錢防制法 第 3 條, and no source condition reads them.

## Policy responsibilities

Each condition is a [SourceConditionResult](pipeline-api-and-batch.md#sourceconditionresult). Missing mappings or unknown codes give UNKNOWN, never NOT_HIT.

### Sanction condition

The [list-type determination](#list-type-determination) decides whether a Profile has a SANCTION condition: a Sanction category, 黑名單 = YES with an official-list entry naming a sanction, or 黑名單 = NO with such an entry whose status does not say it is no longer in force. The status is then:

- HIT only when the Profile's official-list entry is `Active` and is not a wanted list; `program` is the list name and `jurisdiction` the issuing authority. An active wanted-list entry is OFFICIAL_WANTED_LIST, so the Sanction stays UNKNOWN with `SANCTION_MEASURE_NOT_CONFIRMED`.
- UNKNOWN with `SANCTION_MEASURE_NOT_CONFIRMED` when no active, named measure is recorded (e.g. a delisted entry, or a Sanction category without an official-list entry).
- UNKNOWN with `FLAG_CATEGORY_CONFLICT` when the category is Sanction, or the official-list entry names a sanction and its status does not say it is no longer in force ([flags and category](#flags-and-category)), but 黑名單 = NO: the flag never clears either.
- NOT_HIT only when 黑名單 = NO, the Profile has no Sanction category and its entry naming a sanction, if any, has a status saying it is no longer in force.

A generic `Active` Profile status is not automatically an active sanction measure. The status is set by `SourceConditions.Sanction`, inside `SourceConditions.Shape`, from the Profile's official-list entry (`OfficialListEntry`), which holds the issuing authority, the list name, its status and the alleged offence. The condition (`SourceCondition`) carries the list name as `program` and the authority as `jurisdiction`. Not built: a list or measure identifier, the subject type, effective dates, addition, change, removal and expiry facts, the source version and evidence of the measure, `effectiveStatus` and `evidenceRefs`.

### Other official list condition

An OTHER_OFFICIAL_LIST condition (from its category or from 黑名單 = YES) is UNKNOWN with `OFFICIAL_LIST_ENTRY_NOT_ACTIVE` when the Profile's official-list entry states a status that is not `Active` (e.g. `Delisted`, `Inactive`): a listing no longer in force is not a HIT. Without an entry, or with an entry whose status is blank, a category or 黑名單 = YES gives HIT. 黑名單 = NO still gives NOT_HIT, and with a status that is not `Active` that NOT_HIT carries `OFFICIAL_LIST_ENTRY_NOT_ACTIVE`.

### PEP and RCA condition

PEP status is not a criminal finding. Identity, PEP classification and later customer-risk treatment stay separate.

The policy maps only approved source fields and values. SIP, Financial Crime, RCA or free-text job titles are not silently converted to PEP. PEP and RCA come from the [list-type determination](#list-type-determination):

- a PEP flag with a value decides PEP;
- a PEP category with a blank flag keeps its PEP condition;
- `Is RCA? = YES` always adds RCA;
- `Is RCA? = NO` never clears an RCA category (UNKNOWN with `FLAG_CATEGORY_CONFLICT`);
- a bank-internal list, an internal PEP list included, is unmapped until the export marks it ([category mapping](#category-mapping)).

The condition (`type` PEP or RCA) carries `pepType` (`PepScope.PepType`). It is read from the PEP or RCA category's subcategory text, a heuristic until GC-04 validates the approved PEP role and relationship fields:

| pepType | When |
|---|---|
| `PEP_FAMILY` | the subcategory names a family relation (Family, Relative, Spouse, Child, Parent, Sibling) and no relation outside the [statutory scope](#rca-relationship-scope) |
| `PEP_CLOSE_ASSOCIATE` | the subcategory names an associate |
| `RCA_UNCONFIRMED` | any other RCA condition, a family relation outside the statutory scope included |
| `FORMER_PEP` | a PEP condition on a [former PEP](#former-pep) |
| none | a current PEP's own Profile; the conceptual category `PEP_SELF` is not assigned |

#### PEP source attributes

- office/title;
- government body and country;
- term start/end;
- current/former status;
- relationship type and related Profile;
- relationship evidence;
- source review date and version.

#### Former PEP

Under 重要政治性職務之人與其家庭成員及有密切關係之人範圍認定標準 (認定標準) Article 5, whether a person who has left a prominent public function still needs PEP treatment is a risk-based assessment of their remaining influence, with no fixed period. Article 8 extends the same assessment to their family members and close associates.

A Profile is a former PEP when a PEP or RCA subcategory says Former or Inactive or, for the PEP's own Profile, every recorded role has ended.

- A role has ended when the last day its end date can stand for lies before the analysis date. The analysis date is the bank's local date (`Analysis:TimeZone`, default Asia/Taipei) of the analysing service's clock when the revision is made, kept in the revision's lineage as `asOf` ([real dates](identity-adjudication.md#real-dates)).
- An end date of `2026` is still current during 2026; `2026/10` has ended from 1 November 2026.
- An RCA's own roles say nothing about the PEP's office.
- Every recorded role counts, not only public functions, until approved PEP role fields arrive with GC-04.

Being a former PEP does not change the condition status. The remaining influence is assessed outside the system, through the pending check `FORMER_PEP_INFLUENCE` ([verification records](#verification-records)).

#### RCA relationship scope

認定標準 Article 6 limits PEP family members to first-degree relatives by blood or marriage, siblings, a spouse or cohabiting partner, and the spouse's siblings.

A PEP or RCA subcategory naming a relation beyond that gives the PEP and RCA conditions reason code `RCA_OUTSIDE_STATUTORY_SCOPE` and no `PEP_FAMILY` type. Such relations: cousin, uncle, aunt, nephew, niece, grandparent or grandchild, and the Chinese terms for 堂/表 relatives (堂兄, 堂弟, 堂姊, 堂姐, 堂妹, 堂哥, 堂嫂, 堂伯, 表兄, 表弟, 表姊, 表姐, 表妹, 表哥, 表嫂, 表伯, 表親; 堂 or 表 alone is not read, since 代表 holds it), 叔, 伯父, 伯母, 姑, 舅, 姨, 姪, 甥, 祖父母, 孫, matched inside longer text (舅母, 堂叔, 姑婆 …). The forms that name, or can name, the spouse's sibling (小叔, 小姑, 大姑, 小舅, 大舅, 小姨, 大姨, so also 小舅子, 大姨子 …) are removed from the subcategory text first, unless 媽, 母, 父, 丈, 公 or 婆 follows (大舅媽, 大姑丈 stay flagged): 認定標準第 6 條 covers the spouse's siblings, and a form that can also name a parent's sibling (大舅, 大姑) is not judged out of scope. Any other out-of-scope term in the same text still flags it.

- The condition status is unchanged; whether the relationship still warrants treatment is the reviewer's call.
- An unnamed "Family Member" or "Relative" is not judged.
- The relation words are a heuristic until approved relationship fields are validated by GC-04.

### Official list condition

`SourceConditions.Shape` reads the Profile's official-list entry (authority, list name, status, alleged offence; a decision number or date is not read). An entry whose status is `Active` and whose list name holds `Wanted` (any case) or 通緝 becomes `OFFICIAL_WANTED_LIST` with `legalStage: WANTED` and basis `STAGE_OFFICIAL_WANTED_LIST` (GC-03); any other official list stays `OTHER_OFFICIAL_LIST`.

### AML relevance of adverse news

`PredicateOffences.Relevance` weighs approved source classifications and keywords. Three facts are read from the news text with the Profile's names alone (`AmlRelevanceStated`: a dateline, a predicate offence, the person named in non-predicate conduct), once, into the [stage reading](#several-news-items); the rule combines them with the Profile's risk categories and allegation countries and reads no text. `Financial Crime` does not automatically mean `Fraud`.

Sets `amlRelevance` to `UNCERTAIN` (the default), or to `UNRELATED`, which drives [Article 22 ②](#article-22-2-adverse-news-unrelated-to-mltfpf). RELATED is never extracted: it is the reviewer's judgement (GC-02 and GC-11 stay UNCERTAIN). UNRELATED is a keyword heuristic on controlled conduct lists, pending an approved extraction validated by a Golden Case. It requires all of:

- attached news that states a jurisdiction: a dateline (〔記者…／台北報導〕, 中央社台北6日電) or `Country of Reported Allegation`;
- a sentence naming the Profile person that states a non-predicate conduct (酒駕, 酒後駕車, 交通事故, 過失傷害, 傷害罪, 妨害名譽, 誹謗, 公然侮辱, 性騷擾, 家暴, drunk driving, defamation, traffic accident); another party's conduct does not count;
- no predicate conduct and no serious-consequence marker anywhere in the news;
- no SIP crime category or risk keyword on the Profile, since each of them is a predicate offence.

Predicate conduct follows 洗錢防制法 (Money Laundering Control Act) Article 3: offences with a minimum sentence of six months or more, plus the listed statutes. The controlled list covers fraud, money laundering, tax evasion, corruption and bribery, breach of trust, embezzlement, drugs, smuggling, human trafficking, organised crime, terrorism, insider trading and market manipulation, underground remittance, illegal deposit-taking and the Banking Act, false invoices, forgery, homicide, grievous bodily harm (重傷害, 重傷罪; 刑法 278, so a 重傷害罪 is predicate conduct though it holds 傷害罪), arson (縱火, 放火, arson; 刑法 173-175), robbery, snatching, kidnapping for ransom and kidnapping, aggravated deprivation of liberty (刑法 302-1) and abuse, extortion of property (恐嚇取財, 恐嚇得利, 勒索), theft, firearms, sexual offences (強制性交, 強制猥褻, 性侵, sexual assault, rape; 刑法 221, 224), the Securities and Exchange Act and intellectual-property offences (copyright, trademark). It shares one table with the [news digest](#news-digest): every offence word the digest maps to a risk category is predicate conduct (`NewsDigests.OffenceWords`), so a text whose digest reads, say, a CORRUPTION event for 圖利 is never UNRELATED; the list adds wider and English forms the digest does not read as offences (詐取, 恐怖, 加重妨害自由, 加重剝奪, 擄人, 凌虐, 銀行法, 不實發票, 偽造, 槍砲, 證交法, 著作權, 商標, fraud …). 恐嚇 followed in the same sentence, within 20 characters, by a property word (財, 款, 錢, 得利, 金, 元, 贖) is extortion of property (刑法 346) and so predicate conduct: 恐嚇取款, 恐嚇被害人交付財物, 以恐嚇手段取財. An offence word without a category (公共危險, 賭博, 傷害, 恐嚇, 妨害自由) is no predicate conduct otherwise: plain 恐嚇 (刑法 305) and 妨害自由 (刑法 302, 304) carry no six-month minimum and no listed statute, unlike the aggravated form (刑法 302-1), kidnapping and extortion of property. Words are matched inside longer text, so a short list of everyday words that hold an offence word but name no offence (企圖利用, 意圖利用, 自行車手, 賽車手, 情緒勒索, 道德綁架) is blanked out before both the digest and this list match: 企圖利用媒體 is no 圖利, 自行車手 no 車手. An English word of these lists (the predicate, consequence and non-predicate ones alike) must start a word, ignoring case, and may run on: skills holds no kills, scraped no rape, Carson no arson, while kidnapped and firearms count; a CJK character before it counts as a word start.

The serious-consequence markers (致死, 致人於死, 致重傷, 逃逸, 撞死, 撞斃, 輾斃, 身亡, 喪命, hit-and-run, death, killed, kills) cover drunk driving or an accident that kills, gravely injures or is followed by flight (刑法 185-3 II, 185-4). Those carry a minimum sentence of six months or more and so are predicate offences whatever the conduct word.

### Review priority and what is not yet shown

- Sanction, PEP and RCA pairs use the [combination matrix](pipeline-api-and-batch.md#combination-matrix) as any other list type does; nothing holds them for human review by their list type.
- A Sanction pair that stays in REVIEW (identity REVIEW or PROBABLE_MATCH) has review priority High whenever its Sanction condition is HIT or UNKNOWN; a NOT_HIT Sanction condition does not raise it.
- A wrong automatic NO_MATCH on a sanctioned person is the most expensive error the system can make ([decisions: identity and identification](../decisions.md#identity-and-identification)). NO_MATCH comes only from the validated [hard conflicts](identity-adjudication.md#hard-conflict-gate), with the gate's downgrades, and from the guarded [match weight](identity-adjudication.md#calibration-weight) once its parameter set has a lower threshold (the embedded set has none).
- Not yet shown: GC-05 (Sanction acceptance) and GC-04 (PEP acceptance) are not validated, so a NO_HIT on these list types rests on the hard-conflict rules alone (and, with a lower threshold, on the match weight's guards). What the rules are not checked on is [open](../plan/open-questions.md#identity-policy).
- A foreign PEP hit on a non-Taiwanese subject may receive the [Article 22 ① presumption](#article-22-1-foreign-pep-presumption); the identity decision is unchanged.
- The pending checks a PEP or RCA condition triggers are listed under [verification records](#verification-records).

## Subject attribution

Profile-level conditions apply to the Profile subject only when source structure supports that attribution. People or companies merely mentioned in notes are not automatically assigned the Profile's risk category.

A news item attached to a Profile counts as attached news; the Profile's own description does not. Bank-internal list notes are not read ([open questions](../plan/open-questions.md#data-and-source)).

## Legal/procedural stage

```text
ALLEGED
WANTED
INDICTED
CONVICTED
ACQUITTED
DISMISSED
UNKNOWN
```

The system preserves the source wording. `INDICTED` is not rewritten as convicted, and `WANTED` is not a court judgment.

- A sentencing request is not a sentence; an indictment is not a conviction; a co-defendant's conviction is not the subject's.
- A judgment counts as delivered once any instance has ruled; it need not be final. Finality is recorded only when the source states it; otherwise it is "not stated".
- A stage describes the source as of its date. "No later indictment or judgment recorded" is never rewritten as "not indicted"; an old or undated item does not describe the status on the review date.
- Explicit source denials are kept with quotation, time point, person and scope.

### Stage from attached news

The ADVERSE_MEDIA stage is read from the attached news by a keyword heuristic, and from a judgment's order by its fixed form. Both await a judgment Golden Case; until then they are checked on augmented cases (AUG-02-22) and made-up reports.

**How the stage reading is built.** The code is in `Core/Screening/Stage/`, one concern a file, so a change of one kind touches one place:

- **Volatile parameters**, `StageGlossary`: penalty names, dismissal words, words of suspicion and investigation, a ruling's party lines and headings, the line and name limits, and the negations, modals, relations and common surnames the news digest and the news models' reading use. Each word list is plain words separated by `|`, no pattern syntax (a test keeps it so). Each entry says what the words mean, which pattern or rule uses them, and what a wrong word would do. Own version: `stage-glossary-6`. It stays in the code, so a pattern built from it is checked at build time and one commit fixes the words a decision was made with; it is shaped so it could be kept outside the code as a glossary.
- **Patterns**, `StagePatterns`: every regular expression, named and grouped by what it recognises (the kind of text and its order, the parties, a sentence of the order and whose it is, guards for what looks like an outcome and is not, row numbers), composed from the glossary's lists. A pattern with structure of its own (判, a name, then a penalty; what may not stand before 稱) is a pattern, not a glossary entry.
- **Technical logic**, reading form, never meaning: `StageText` (sentences and clauses, names, the modal, negation and relation mechanics the news digest uses); `RulingForm` (a ruling's kind, order block, defendants, wrapped lines, the clauses with the person as subject); `ReportForm` (whose a report's sentence and clause are).
- **Structure**, `StageTypes`, data only: the parsed ruling, the sentence and clause scopes, a reading, a rule (`StageRule<T>`: a code and a function to a stage or nothing), the codes (`StageBasis`).
- **Business logic**, what a found form means: `RulingRules` (the four readers of a ruling), `ReportRules` (the one transition of a report, the closing decision). A rule is named patterns and form readers giving a stage, with its legal reason in its comment.
- **Orchestration**, `RulingReading` and `LegalStageReading`: the entry points, the ordered rule lists and the sentence and clause loop; no pattern and no word.

Both readings are decision lists: a text read once into a context value, then an ordered list of rules of which the first that speaks wins (`DecisionList.FirstOf`, with its code). `LegalStageReading.FromNews` reads a report and asks `RulingReading.Read` for a judgment's or release's order, which wins. The news digest uses the same glossary, patterns and text mechanics. `SourceConditions` holds only the list types and source conditions.

- *A ruling* (`RulingReading`): `RulingForm.Parse` reads the text once into what every rule needs: judgment or court's release, the lines under the order's heading, the whole text, the person's names (with 被告 when they are the only defendant), and whether they are a defendant. A text that is neither gives no reading. Then the readers in `Readers` order, each one way a ruling tells a person's outcome: the order under its heading, the whole release, proceeds confiscated, sentenced by row number. The first that speaks gives the stage; the readers do not know of each other.
- *A report* (`LegalStageReading`) is read sentence by sentence (`SentenceScope`: does it name the person, may its steps be theirs) and clause by clause. In each clause the `Transitions` are the rules (one is left, the stage keyword); the last stage read stands. The closing decision puts the ruling's order first, then ALLEGED.

**Which rule gave the stage.** Every rule has a code (kind `LEGAL_STAGE_BASIS` in `/api/codes`, constants in `StageBasis`), and so do the closing decisions. The condition carries the code of the rule that gave its stage as `legalStageBasis`: the ruling reader that spoke first when the order wins, else the transition that last set the stage, else the closing decision. It is null exactly when the stage is UNKNOWN, save a vote of the [three readers](#three-readers). The explanation shows it beside the stage: `法律階段 CONVICTED（依據：主文沒收犯罪所得（STAGE_PROCEEDS_CONFISCATED））`. For measuring rules one by one, `DecisionList.AllOf` gives what every rule of a list says, and `RulingReading.Trace` does so for the ruling readers; decisions use only `FirstOf`.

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
  - Such a stage is a statement for the reviewer. An adverse-media condition is HIT whatever its stage, so condition status, pair result and review priority are unchanged; only `legalStage` / `legalStageBasis`, the 法律階段 line and the stored hit's stage change.
- DISMISSED and INDICTED count in any clause outside a judgment's bystander: a subjectless 檢方已起訴 or a collective 起訴七人 (GC-12) is the person's.
  - DISMISSED: 不起訴, 緩起訴, 撤回起訴, 撤回公訴, 不予起訴, 免予起訴; never INDICTED.
  - INDICTED: 起訴, not right after 不, 緩, 撤回 or 予, and not 起訴罪名 / 起訴法條; 聲請簡易判決處刑, the summary form.
- 提起公訴 (not after 不, 不予, 未 or 未經), a conviction and an acquittal count only in a sentence naming the Profile person: a co-defendant's sentence is not the subject's (GC-12). A text that never writes one of the Profile's names (a prosecutors' release writing 張姓男子) is about them as a whole, so its 提起公訴 counts in any sentence outside a judgment's bystander. The cost: in such a text an indictment of someone unrelated is read as the Profile person's, as the whole-text reading already does.
  - CONVICTED: 判處, 判刑, 判決有罪, 有罪確定, and 判 with the penalty itself, as reports write it: 判張文華有期徒刑三年, 遭判無期徒刑, 重判十五年, 判1年6月, 改判有期徒刑二年. Between 判 and the penalty (有期徒刑, 無期徒刑, 死刑, 拘役, 罰金, or a number of years or months) only 決 / 處 and a name (他, 她, or two to four characters) fit. 審判, 裁判, 談判, 誤判, 研判, 判斷, 判決前三年 and 宣判時間 are other words (一審判他五年 and 原審判張文華有期徒刑 are sentences), and 判賠 names no penalty.
  - ACQUITTED: 無罪 shortly after 判決, 改判, 宣判 or 獲判 in its clause (宣判張文華等三人均無罪), after a bare 判 and a name (判張文華無罪), after an instance or a reversal (二審逆轉無罪), or as 無罪定讞 / 無罪確定. 堅稱無罪 is a claim, 應判無罪 a plea, 無罪推定 a presumption, 撤銷無罪判決 no acquittal.
- The last stage keyword in a clause is its stage, and the last stage in the text wins.
  - A modal, request, negation or question before a keyword is not read: 尚未起訴 and 恐遭起訴 read INDICTED, 最重可判處 CONVICTED. Nor is 定讞 a stage of its own.
  - Since a dismissal or an indictment counts in a sentence not naming the person, such a sentence can replace a stage a sentence naming them told: 王大明遭判刑。檢方另起訴李小四。 reads INDICTED for 王大明 (a known limit the vote covers).
- 通緝 in a report is no stage: 棄保潛逃，檢方發布通緝 is UNKNOWN (ALLEGED by the next rule when 偵辦 or 調查 is in the text), and 起訴後棄保潛逃遭通緝 is INDICTED by its keyword. WANTED comes only from an active official wanted list (`STAGE_OFFICIAL_WANTED_LIST`); a wanted notice in the news is left to the stage models and the reviewer.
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
- [LegalStageCostTests](../../tests/Aml.Tests/Unit/Screening/LegalStageCostTests.cs) is a tripwire far above the measure: on made-up texts of about 5,000 characters, a doubled body takes at most 3 times the work (each reading's least count of the thread's processor cycles, or processor time where no cycle count exists) and the reading under 25 ms of processor time per 10,000 characters; neither counts elapsed time, so load on the machine does not move them. It catches a reading turned mostly quadratic or several times slower, not a small quadratic part. No test reads hostile shapes (a million repeated names or keywords) through the stage reading; that bound in [NewsDigestTests](../../tests/Aml.Tests/Unit/Screening/NewsDigestTests.cs) covers the news digest only.

#### Three readers

The rules above are one of up to three readers of the stage. Two models may read it too, each optional and each behind the port `IStageReader`: the news text and the Profile's names in, a stage and an optional quote out, or nothing when it cannot answer. `StageVote` combines what they give.

| Reader | Name on the condition | What it is | Configuration |
|---|---|---|---|
| The rules | `rules` | `LegalStageReading.FromNews`, as above | always |
| Person-stage classifier | `classifier` | `Infra/Models/OnnxStageClassifier`: bert-base-chinese fine-tuned on (document, person) pairs, a 7-way head on [CLS], run with ONNX Runtime | `StageModels:ClassifierDirectory` (below) |
| Large language model | `llm` | `Infra/Models/OllamaStageReader`: Gemma 4 12B (q4_K_M) on an Ollama server inside the bank, one `/api/chat` call per document | `StageModels:Llm*` (below) |

- `StageModels:ClassifierDirectory`: a folder with `model.onnx`, `vocab.txt` and `labels.json` (label order, `max_length`).
- `StageModels:LlmUrl` (the server's root) and `StageModels:LlmModel` (required with it); `StageModels:LlmTimeoutSeconds` (60, one call); `StageModels:LlmBudgetSeconds` (90, all calls of one analysis; see cost below).
- `StageModels:PageJudgment` (default `true` with `StageModels:LlmUrl`): the [page judgment](external-sources.md#page-judgment) of every received page read, on the same server and model with the same per-call timeout; `false` turns it off.

**The vote.** The readers are the rules and every configured model. A configured model's answer is either a stage (UNKNOWN included: the model read no stage) or missing. The first row takes precedence over the others:

| Readers | Stage | `legalStageBasis` | Condition reason |
|---|---|---|---|
| a configured model's answer missing (one model configured or two; one missing or both) | UNKNOWN; never imputed from the rules or the other model | none | `STAGE_READER_NO_ANSWER`, plus `STAGE_READERS_DISAGREE` when the readers that answered differ |
| the rules alone (no model configured) | the rules' | the rules' | none |
| the rules and the only configured model, same stage | the rules' | the rules' | none |
| the rules and the only configured model, different stages | the rules' (a model alone never changes the stage) | the rules' | `STAGE_READERS_DISAGREE` |
| all three the same | that stage | `STAGE_VOTE_UNANIMOUS` | none |
| two of the three the same | UNKNOWN (two alike are not enough) | `STAGE_VOTE_MAJORITY` | `STAGE_READERS_DISAGREE` |
| all three different | UNKNOWN | `STAGE_VOTE_SPLIT` | `STAGE_READERS_DISAGREE` |

**Why two votes alone are not enough.** Measured through `SourceConditions.Determine`, a unanimous stage is the reference stage for nearly every person on every measured set, held-back sets included; a stage two give alike is wrong far too often, and no reader reaches 0.90 alone on the hardest court releases ([evidence](../plan/model-training.md#decisions-in-force-and-their-evidence)).

**Second look after the vote.** With both stage models and `StageModels:EmbeddingDirectory` configured, `StageModels:SecondLook` defaults to `true`. The directory holds the measured [EmbeddingGemma export](../../THIRD-PARTY-NOTICES.md#embeddinggemma-optional-not-bundled). A second look is allowed only when both models answer with the same WANTED, INDICTED, DISMISSED, CONVICTED or ACQUITTED stage and the rules answer differently (`CLASSIFIER_LLM`). Blank name forms are ignored; there must be a remaining name form and none may contain a line break. The other kinds of disagreement and unanimous votes are untouched.

The second look asks one factual question for the models' stage and, after a grounded yes, one for the rules' stage if it has a fact. Each uses a retrieved passage (up to 1,500 characters, ranked by sentence-neighborhood embeddings), tries a non-overlapping passage once only after `not_stated`, and requires quotes for yes and no. The retry excludes all sentences selected for the first passage, even those cut from the displayed text, without changing how their neighbors are ranked. A yes must be grounded near a name at the quote's first occurrence in that passage.

The models' stage is proposed only if its fact is yes and the rules' fact is no, not stated or absent. Verification uses the winning round's quote and anchors on the first occurrence in the original text of its longest matching part. The measured window walks four sentence ends on each side and crops to at most 1,400 Unicode characters. The verification reply on the Ollama wire uses `subject`, `status`, and `quote`. The stage stands only if the final answer confirms the person and the event with a quote grounded within that window. This fixed rule, not the model's verdict, decides.

`stageReaders` then includes `second-look`, the pattern, the verification quote when present and `outcome`: `CONFIRMED`, `NOT_CONFIRMED` or `NO_ANSWER`. Only `CONFIRMED` gives a stage with basis and reason `STAGE_SECOND_LOOK_CONFIRMED`. The initial disagreement is always retained; an answered but unconfirmed second look leaves the vote in force and is shown as unconfirmed, not missing. A readable Ollama envelope with content that fails the reply schema is unconfirmed. An unreadable envelope, failed call or spent budget adds `STAGE_READER_NO_ANSWER` and follows the same retry rule as a missing stage answer. Received pages store the same result with the person; a Case uses it as pinned without asking again.

For several attached items, no second look runs if any first vote reads a stage or has a missing answer. Otherwise it runs for eligible items in order; each entry has its `item`. The existing merge below applies to the resulting item stages and missing answers, so conflicting confirmations or any missing reply leave the aggregate UNKNOWN. The confirmation reason appears only when the second look gave the aggregate stage.

The embedding parity test takes the measured export and the house examples in `AML_SECOND_LOOK_EMBED_PARITY`. Live parity is opt-in on each development set with `AML_SECOND_LOOK_PARITY_ROWS` and the in-bank language-model settings. Its JSONL rows have `text`, `names`, `rules`, `classifier`, `llm`, `proposed` and `standing` (a stage not produced by the second look is `null`). Both tests are skipped without their inputs.

**What the condition shows.**

- `STAGE_READERS_DISAGREE` records the original disagreement. If the stage is still UNKNOWN, the reviewer reads it in the news. The code itself changes neither the condition's status nor the pair's result.
- With a vote basis, the stage may be UNKNOWN and still carry a basis.
- Whenever a model is configured, the condition carries `stageReaders`: the rules and each configured model (order rules, classifier, llm), each with its stage, the rules with their own basis, the language model with its quote and `quoteInText` (whether the quote, whitespace removed, is in the news text, whitespace removed). A missing answer is listed without a stage, an UNKNOWN answer with `UNKNOWN`; a model not configured is not listed.
- The explanation shows it beside the stage: `法律階段 UNKNOWN（依據：兩方相同（STAGE_VOTE_MAJORITY））；各讀取者：rules INDICTED、classifier CONVICTED、llm CONVICTED（引文「…」，原文可查到）`.
- With no model configured nothing of this appears, and every output is as the rules alone make it. Without attached news no model is asked.

**A missing answer.**

- A model not configured is not registered: the vote has one reader fewer. Configuring only one model is a choice; the rules then decide and the model can only order review.
- A configured model that fails gives a missing answer, as a missing input field becomes `MISSING` ([extraction](extraction-and-normalization.md)). Failures, each its own exception, caught in one place by `StageVote` (as is a null a reader returns):
  - `TimeoutException`: the call's timeout or what was left of the budget;
  - `HttpRequestException`: an HTTP error status or a transport error;
  - `InvalidDataException`: a reply that cannot be read (not JSON, no `persons`, or a stage outside the schema for person 1);
  - `StageBudgetSpentException`: the model not asked, the Case's budget spent (below);
  - the ONNX runtime's own exception for the classifier.
- A reply that follows the schema but has no entry for person 1, an empty `persons` included, is an answer (UNKNOWN), not a failure.
- A missing answer is never imputed. The stage is UNKNOWN with `STAGE_READER_NO_ANSWER` (and `STAGE_READERS_DISAGREE` when the readers that answered differ). A missing first answer gives no basis; a failed second look on a single item retains the first vote's basis. The reader is in `stageReaders` without a stage. UNKNOWN with the indicator means "an answer is missing", without it "the readers disagreed or read no stage". No stage is decided while the indicator is present.
- Only the legal stage changes; status, combination matrix and identity are untouched. A failure never blocks the analysis.
- A batch job retries before writing when the condition is raised (HIT or UNKNOWN) ([pipeline](pipeline-api-and-batch.md#durable-batch-execution)); a NOT_HIT condition keeps the indicator but is not retried, its stage being one no reviewer acts on. The synchronous API writes at once and the caller can re-analyse.
- The host logs each missing answer as one warning under the logger category `Aml.Hosting.LoggingStageReader` (the same class on the bank host and the platform's, wrapped by `InProcessNewsStageReadings` and `PageService` around each reader and, via `LoggingStageReader.ObserveCalls`, each awaited language-model call). It holds the reader's name, the failure kind (the exception's type name; `no answer` for a null without a reason) and the elapsed milliseconds; never the news text, the names or an exception message, which may quote the reply or the request. Every call it sees, answered or not, is also counted in `aml.stage.reader.calls`, tagged only with `reader` (the name) and `outcome` (`ANSWERED`, or the same failure kind); a call whose caller was cancelled is neither logged nor counted. The second look's failures are logged (`SecondLookNoAnswer`), not counted.

**The classifier's input** is built as the training code built it (`prep_stage.py`, `train_stage.py`), so that the model sees at run time what it saw in training:

- The text is NFKC-normalised per character. The name is the Profile's first name of two characters or more.
- The evidence, in text order: the first 60 characters; every sentence holding a Profile name (sentences end on 。！？；!?; and line breaks); after each, the next sentence when it names no person. Each occurrence of a name, longest first and not overlapping, is wrapped in `[unused1]` `[unused2]`.
- Pieces are joined directly when adjacent, with one space across whitespace and "…" where text was skipped. Over the budget of 512 − 3 − the name's tokens: the head, then the pieces in order up to 60 % of the budget, then the last pieces that fit.
- Tokens `[CLS] name [SEP] evidence [SEP]`: token types 0 to the first [SEP] and 1 after, the markers as ids 1 and 2, no lower-casing (the tokenizer was saved with `do_lower_case` false and a BertNormalizer without lower-casing), the name at most 32 tokens. The stage is the label of the highest logit.
- One part differs, because at run time nobody is annotated. Training kept the next sentence when it held no form of any annotated person; here, when it holds no Profile name and no 被告, 嫌犯, 犯嫌, 嫌疑人 or 嫌疑犯 before a common surname (被告王大同).
- On the 1,063 rows of the four report sets, the builder given the annotated persons gives the training evidence exactly; the run-time rule changes the evidence of 563 (mostly a following sentence kept that names a victim or witness). The classifier is right for 894 persons with the run-time evidence, 901 with the training evidence (dev 171 and 170, dev2 106 and 107, v9 300 and 305, v11 317 and 319); keeping no following sentence gives 899, so the rule matters little.
- Given the training rows' own name and evidence, the .NET tokenizer and ONNX graph give the final epoch's label on all 185 dev rows (opt-in test: `AML_STAGE_MODEL`, `AML_STAGE_PARITY_ROWS`, `AML_STAGE_PARITY_PRED`).

**The language model's input** is the measured run's:

- the fixed prompt (`Infra/Models/stage-prompt.txt`, which holds no name), with `{{PERSONS}}` the line `1：` and the Profile's names joined by `、`, and `{{TEXT}}` the news (over 16,000 characters: the first 10,000, a line `（中間省略）`, the last 6,000);
- `stream` false, `think` false, `format` the JSON schema `{persons: [{id, stage (the seven codes), quote}]}`, options temperature 0, seed 1, `num_ctx` 24576, `num_predict` 4096;
- the first answer for id 1 with one of the seven codes counts.

One part differs from the measured run. There, one call per annotated suspect listed that person by the forms the document writes them in (`tools/llm-stage`); here the call lists the Profile person by the Profile's names. That difference is measured on real-shape synthetic Cases only, not on real labelled news ([stage model training](../plan/model-training.md#decisions-in-force-and-their-evidence)). Only the news text and the Profile's names are sent ([security and privacy](system-overview.md#personal-data-boundary)).

**Cost.**

- The classifier runs one ONNX pass of at most 512 tokens per Profile person and document, inside the analysis. The language model takes seconds to minutes on the bank's server, one call per news item of each hit.
- **Readings before the analysis.** For a Case (create, re-analysis, batch jobs) `CaseService` asks its port `Screening/INewsStageReadings` once for the stage readings of all its requests (`CaseAnalyzer.StageReadingRequests`: each list Profile with attached news and an ADVERSE_MEDIA condition, its texts in file order and its names, in the analysis's order; a Case without one does not call the port), awaits them, then runs one pure analysis from them (`CaseAnalyzer.Analyze` with the readings), which asks no model. The Core and `IStageReader` stay synchronous.
- **Read ahead.** The port's in-process implementation (`Services/InProcessNewsStageReadings`, on the bank host in the one-application mode, and on the platform's host behind `readText`, [platform contract](platform-contract.md)) reads each request with `NewsStageReading.Read` and the configured readers, so no thread waits on the model.
  - With a reader that reads asynchronously, a first reading of every request with a recording reader notes the questions. They follow from the requests alone (every model is asked for every news item, whatever any answer), so the second reading asks the same ones in the same order and reads the answers already read (`BudgetedStageReader.ReadAheadSessionAsync`, `OllamaStageReader.ReadAsync`).
  - Each call is made once, in that order, under the timeout and budget below. A question not read ahead is a missing answer, never a call.
  - When enabled, the recording reading also notes each group of votes. The second look is awaited after the first answers are in (at most five calls per eligible item), spending the same remaining budget. The second reading replays both without calling a model.
  - The caller's token (the request, or the job's deadline linked with the host stopping) reaches each call; on cancellation no further call starts and the analysis ends unwritten.
- **News models in parallel** (the one-application mode; with `Platform:Url` the digests come with the readings and the bank host runs no news model). While a Case's stage readings are awaited (a request, a news model, and the port not answering at once, as with a language model read ahead), the news models read the attached news of the Case's hits on another thread (the hits' Profiles follow from the input alone, `CaseAnalyzer.HitProfiles`). The explanation is given those same answers (each tagging and event result computed once), so the stored revision is the same; a failing news model fails the Case at the same call, and that reading ends before the Case is written or its call ends. An analysis that will not be explained (cancelled, failed, or left for a retry because an answer is missing) asks the news models nothing more, and ends once the model call in progress returns.
- A received page (`PageService`, one `FETCH_PAGE` job) is read ahead the same way, with a fresh budget per page and the job's token; its two passes of `PageReadings.Read` share one run of the news models.
- **Timeout and budget**, both below `Batch:Timeout` (2 min), so a slow server leaves a Case's language-model answers missing, never its revision:
  - `StageModels:LlmTimeoutSeconds` (60) bounds one call; `StageModels:LlmBudgetSeconds` (90) all calls of one analysis of a Case, or one reading of a received page.
  - Each call gets the timeout or what is left of the budget, whichever is less (`Services/BudgetedStageReader`, a fresh budget per analysis and per page reading, taken through `Services/StageReadAhead` by `CaseService` and `PageService`; a re-analysis has its own).
  - With less than 2 s left the model is not asked for the remaining hits. Those hits, like a timed-out call, have a missing answer. A batch job retries before it writes, and its last attempt writes that revision ([pipeline](pipeline-api-and-batch.md#durable-batch-execution)); the synchronous API writes it at once.
  - With a language model configured, the start stops (`Hosting/StageModelsConfiguration.cs`, both hosts) on a timeout ≤ 0 or ≥ the deadline, or a budget below the timeout or ≥ the deadline.
- **Time outside the model calls** (the rest of the analysis, the write) is not in the budget.
  - Without the ONNX models it is milliseconds against the 30 s between the default budget and the deadline.
  - With the classifier and the news models it is the larger part of a Case, growing with the news text and with concurrent Cases (the models share the cores; throughput stops rising at about a third of the cores in concurrent Cases). On 12 cores, one Case alone: about 0.3 s for a short item, 1.3 s for 1 KB, 8 s for 5 KB; several times that under a full batch, which on long news can pass the deadline.
  - A job past the deadline is not written and fails with `TIMEOUT`, retried up to `Batch:MaxAttempts` (3) attempts in all, then `DEAD_LETTER` ([pipeline](pipeline-api-and-batch.md)).
- Neither model's version is recorded in the revision, only the reader names on the condition (a known limit).

#### Several news items

A Profile may come with several news files (`新聞資訊_<id>`, `新聞資訊1_<id>`, `新聞資訊2_<id>` …, read in that order: [extraction](extraction-and-normalization.md#file-layouts)). Each item is read as one text is read above: the rules, and with models configured the vote, each model asked once per item. Then the items are set side by side (`Screening/Stage/NewsStages.Read`):

| Items | Stage | `legalStageBasis` | Condition reason |
|---|---|---|---|
| a configured model's answer missing in any item | UNKNOWN, whatever the other items read | none | `STAGE_READER_NO_ANSWER` |
| every item that reads a stage reads the same one (items reading no stage say nothing) | that stage | that of the last such item | none of its own |
| two items read different stages | UNKNOWN (no item is taken over another; see below) | none | `STAGE_NEWS_ITEMS_DIFFER` |
| no item reads a stage | UNKNOWN | the last item's | none |

- Not even the latest item wins: an article of the indictment and a release of the judgment both describe their own date.
- `STAGE_READERS_DISAGREE` is carried when the readers of any item disagree.
- `stageReaders` lists every item's readers in item order, each with `item` (1, 2 …). With one item, `item` is left out and the item is read as a single item.
- The relevance to money laundering (Article 22 ②) is read on the items' texts together, so a predicate offence in any item keeps it UNCERTAIN.
- All of this is read once per Profile into one plain record, the stage reading (`Screening/NewsStageReading.Read`: the texts and the Profile's names in; stage, basis, condition reasons, `stageReaders` and the relevance facts out), and only when the Profile has an ADVERSE_MEDIA condition. The deciding path, `SourceConditions.DetermineFromReading`, takes that record and neither reads a text nor asks a model; the overloads that take texts (`Determine`, `DetermineWithNews`) call the reader first and then decide the same way. A Case given readings made elsewhere needs one only for a Profile with news and an ADVERSE_MEDIA condition. So a reading made elsewhere ([platform contract](platform-contract.md#operations)) gives the same condition (guard: `SourceConditionsReadNoNewsTextTests`).
- The digest (below) is one per item.
- The combination across items is not measured: no labelled set has a Profile with several items.

### News digest

Each hit with attached news carries a `newsDigest` in its explanation ([decisions: sources and list types](../decisions.md#sources-and-list-types)): the people and legal events the news names, and a summary in fixed sentence patterns. With several news items, `newsDigest` is the first item's and `moreNewsDigests` holds the others' in item order, each citing its own source (`[S2]`, `[S3]` …); the workbook lists them all. `CaseNews.Digests` gives them to the explanation builder. A digest has two parts: what is read from the text (`NewsDigests.ReadDigest`: the people, the events and the [news models](#news-models)' readout when configured, from the text, the Profile's names, the item's publication date and the analysis date), and what the Case adds (`NewsDigests.Cite`: the citation `S#` and the summary, which also uses the item's title and publisher). In the one-application mode both are made on the bank host; with `Platform:Url` the first is read on the platform with its news model and comes back with the stage reading in the one `readText` call ([platform contract](platform-contract.md#operations)), and the bank host adds the second, so the digest is the same in both modes. A digest restates the news and decides nothing: no condition, stage, relevance, identity or disposition reads it.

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
  - The role is the word written just before the name, and `party` follows from it: `SUSPECT` (被告, 嫌犯, 嫌疑人), `VICTIM` (被害人, 告訴人), `WITNESS` (證人) or `OFFICIAL` (檢察官, 法官, 律師, 員警). Without such a word the party is null: nobody is a suspect by default. A page person's `WITNESS` concludes nothing on the condition ([received page](#received-page)).
- **Identifiers** (`identifiers`, `Core/PublicText/NewsIdentifiers`): what the news writes about a person right next to one of their forms, so the reviewer can set it against the customer.
  - They are shown for every person. For the Profile person the birth date and gender are also compared with the customer's as identity evidence ([birth date and gender stated in a source](identity-adjudication.md#birth-date-and-gender-stated-in-a-source)). Nationality, residence, occupation and employer are shown only, and the stated age keeps its own reading.
  - Kinds: `GENDER`, `AGE`, `BIRTH_DATE` (a date or 年次 with 生), `ID_NUMBER`, `NATIONALITY`, `RESIDENCE`, `OCCUPATION` and `EMPLOYER`. Each keeps the text as read (the [reading fold](extraction-and-normalization.md#text-cleaning) of the source: a full-width digit shows as a digit).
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
    - `REQUESTED` for a request to the court not yet decided (聲請羈押, 羈押王大明的聲請, 聲押); granted (獲准, 裁准, 准予) it is `STATED`. These words are looked for within 200 characters of the keyword in its clause.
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
  The report line and every event line cite the news source `[S#]`. Every phrase is a slot of a cited sentence; nothing is reworded or added.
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

- **Models.** Both are `bert-base-chinese` fine-tuned on the bank's annotated judgments and press releases, exported to ONNX, and run by `Infra/Models/OnnxNewsModel` with ONNX Runtime. The directory, outside the repository, holds `ner/` and `ev/`, each with `model.onnx`, `config.json` and `vocab.txt`.
  - The tokenizer reproduces the training one (Hugging Face BertNormalizer without lower-casing, BertPreTokenizer, WordPiece) and keeps each token's place in the text; each character is first NFKC-normalised when that keeps it one character.
  - The tagger reads windows of 510 tokens every 384, averages each token's label probabilities over its windows, and decodes the most probable valid BIO sequence (Viterbi: an `I-` only after a `B-` or `I-` of its role) into spans with a role (`PER-` or `ORG-` with `Suspect`, `Victim`, `Official` or `Other`).
  - `aml_ner_ascii_lower: true`, set explicitly in a NER config, lowercases ASCII letters after NFKC and before tokenization, keeping original offsets and uppercase party codes distinguishable. Only for a checkpoint trained with that feature mode. The default stays the cased tokenizer; event inputs keep their normalization. The lineage adds `:ascii-lower`, so identical weights with different features have different versions.
- **Document roles** (used by the retained NER, [news model training](../plan/model-training.md#current-candidate-choice)): `aml_ner_document_roles` with `document-roles.onnx` and `aml_ner_document_role_labels` (O and the seven roles, in tag order). A first greedy pass groups predicted spans by exact normalised form; each mention contributes its mean encoder hidden state and role probabilities; a learned masked attention pools all mentions of a form (across windows) into additive biases on each role's B and I tags, which the BIO decoder reads. The role graph's hash joins the model version. Without the flag the original behaviour holds.
- **Experimental event input modes**, supported by `OnnxNewsModel` but in no retained model ([why](../plan/model-training.md#from-a-diagnosis-to-a-reviewable-model-change)):
  - `aml_event_document_context` (version1 to version3): the whole document, read through a frozen matching NER encoder, adds observations of every occurrence of the entity's form. Version2 adds three position flags per query; version3 classifies the pooled observations only (lineage `:context-only`). It needs the paired NER graph, config and vocabulary hashes, and a call without a document fails.
  - `aml_event_caption_version` 1: whether the form is written before the first disposition heading, as one reserved token after the query when the 512-token budget has room. It needs the document and cannot be combined with the document context.
  - Each mode has its own version and cache identity, must match the checkpoint's trained input, and fails on an unsupported version. Without the setting the original input holds.
- **Corrections** of the tagger's known errors (`Core/PublicText/NewsModelReading`), each kept only because it helped end to end ([news model training](../plan/model-training.md#news-models)):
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
  - At most 1,200 classifications per article (about 80 s at most, beside the tagging): the sentences about an entity first, in text order, then the whole-case ones, then those of sentences naming another suspect.
  - The asking rules above (whole-case and group sentences, sentences naming another suspect, the order) were chosen on the two dev sets; the held-out test documents have not confirmed them.
  - The labels are the `NEWS_EVENT` types with `NEGATED` or `REQUESTED` where the label says so, and `PRIOR_RECORD` for a prior case (前科, 累犯), which only the model reads.
  - An organisation gets only the steps an organisation can undergo: investigation, search, indictment, conviction, fine, regulatory penalty, asset restraint and confiscation; never arrest, questioning, detention or bail.
  - Over an entity's sentences a label's probability is that at least one says it (noisy-or, 1 − Π(1 − p)). A label is listed at 0.4 or more (the same bar makes a suspect "have an event" for the whole-case limit above), with that probability rounded to two places and the sentence most likely to say it, at most 200 characters and never cut inside a surrogate pair; ordered by probability. The bar was chosen end to end on the dev documents (0.35 to 0.50 score alike) and checked on the second dev set and the 40 court releases; the cost is the right events the model gives only 0.30 to 0.40.
- **Time.** On the PoC machine (12 cores, under other load) tagging takes about 1 s per 1,000 characters and each event classification about 65 ms: 3 to 5 s for a 2,000-character article, up to about 30 s for a long judgment, within a batch job's `Batch:Timeout`. A text with many suspects can reach the 1,200-classification limit, about 80 s more, which with a long text comes close to the default timeout. The models rerun on every re-analysis.
- **Tried and left out** (reader rules and inference options, with the reason): [news model training](../plan/model-training.md#what-was-tried-and-left-out).
- **Lineage.** `newsModelVersion` in the revision's lineage names both model files by the first 12 hex digits of their SHA-256, each followed by the input options in force (such as `:ascii-lower`), when the models read an article of a hit; else it is null.
- **On a Case.** The system owes the decision on one known Profile person and its explanation, so the models are judged there first ([NewsModelCaseTests](../../tests/Aml.Tests/Integration/NewsModelCaseTests.cs), through the service and the store):
  - with and without the models, the same Case is equal in every stored value (results, conditions, legal stage, evidence, explanation, rule digest, quality, lineage) except the readout and `newsModelVersion`, even when the model says something the text does not;
  - with the trained models (when `AML_NEWS_MODELS` names their directory, else skipped), the Profile person is the first entity, flagged with the Profile's name and read as a suspect; the step the news states for them is listed, no conviction or acquittal is, and the rules' stage agrees;
  - made-up reports read the same way: a group arrest and referral (林○○等3人) and a decision not to indict (models and rules agree); the Profile person as victim of another's indicted fraud (models: a victim with no step; rules: no stage); a two-defendant judgment (models: the conviction to the Profile person, the acquittal to the co-defendant; rules: CONVICTED from the [order](#stage-from-attached-news)); a sentence in a report's own words (判林○○有期徒刑二年); an acquittal (判林○○無罪); a reversal on appeal; a wanted notice (the models state it; the rules give no stage); the Profile person's husband indicted (no step is the Profile person's).
- **Measured.** The repository ships no news models and sets no `NewsModels:Directory`; a deployment supplies the pair. The retained pair against the three acceptance gates: [news model training](../plan/model-training.md#current-candidate-choice).

## Phase 1 constraint

General free-news event understanding is out of scope. Structured Profile fields, bounded Notes sections and explicit citations are used. No model makes a decision ([decisions: identity and identification](../decisions.md#identity-and-identification)): models only read text, and the one reading that reaches a result, the legal stage, does so through the fixed vote rule of the [three readers](#three-readers). The [news digest](#news-digest) reads people and events from the news by fixed rules, and the [news models](#news-models) beside it, for the reviewer only ([decisions: sources and list types](../decisions.md#sources-and-list-types)).

When news content is used:

- every attached article is listed; a fact stated by one article is never generalised to "all reports";
- rewording never swaps actor and object, instructor and instructed, payer and payee;
- the event date is not the publication date and not a later court date;
- several reports of the same event (same party, event time and charge) are one event and one piece of evidence.

## Source versus customer result

- Profile category HIT remains a source fact, recorded as `riskCategories` on the [SourceConditionResult](pipeline-api-and-batch.md#sourceconditionresult).
- Pair results follow the canonical [combination matrix](pipeline-api-and-batch.md#combination-matrix), including UNKNOWN and NOT_EVALUATED, for every list type.
- Only identity MATCH plus source HIT produces pair-level HIT.
- The same IdentityComparison is reused across PEP, Sanction and other classifications when customer version, Profile version and identity policy version are identical.

## Disposition recommendation

Two results are read separately:

| Result | Question | Produced by |
|---|---|---|
| IdentityDecision | Is this the same person? | IdentityDecisionPolicy ([identity adjudication](identity-adjudication.md)) |
| DispositionRecommendation | What does Article 22 recommend selecting? | DispositionPolicy (below) |

The system focuses on identification ([decisions: identity and identification](../decisions.md#identity-and-identification)): it produces the identity decision and an advisory recommendation. Final disposition, reviewer actions and approvals happen outside the system and are not modelled.

A NOT_ON_LIST recommendation does not prove a different person, and an ON_LIST presumption does not prove the same person. Neither may be derived from the other.

### Article 22 mapping

Article 22 covers message scanning (AML SWIFT/RTGS) and name screening of individuals, legal persons and groups. This system covers name screening only.

| Article 22 | System meaning |
|---|---|
| Individual initial check: name, nationality, DOB | NAME, NATIONALITY, DATE_OF_BIRTH groups; all three always compared |
| Legal person / group initial check: name and responsible person's name | non-person Profile: MATCH on an equal valid registration number of an organisation record ([direct entity identifier match](identity-adjudication.md#direct-entity-identifier-match)), PROBABLE_MATCH on any other equal number, otherwise REVIEW ([system overview](system-overview.md#excluded-for-phase-1)); never compared with a natural person's nationality and DOB |
| On list: every item the same | identity MATCH ([decision policy](identity-adjudication.md#decision-policy): direct document match, direct name and birth match, or the guarded match weight), then the MATCH rows of the [default](#default) |
| On list: non-Taiwanese subject hits a foreign PEP and data is insufficient | rule ① |
| Not on list: every item different | identity NO_MATCH ([hard conflicts](identity-adjudication.md#hard-conflict-gate), or the guarded [match weight](identity-adjudication.md#calibration-weight) once it has a lower threshold), otherwise REVIEW |
| Not on list: adverse news unrelated to ML/TF/PF | rule ② |
| Cannot be determined | rule ③ |

"Every item the same" and "every item different" keep their literal meaning: a missing value is neither the same nor different, and one differing field is not "every item different".

### DispositionPolicy

`Assessment/DispositionPolicy` is evaluated per pair after the source-condition policies. Its inputs are the IdentityComparison and the SourceConditionResults of one pair. Its result (`recommendation`, reason codes, pending checks) is on every hit and in the explanation's conclusion. Every recommendation carries `advisory: true`, so machine-readable output states that it is for reference only.

#### Default

"Remaining" conditions are those [②](#article-22-2-adverse-news-unrelated-to-mltfpf) does not set aside; when it sets one aside, `ART22_ADVERSE_UNRELATED` comes first in the reason codes.

- identity NO_MATCH → NOT_ON_LIST, reason code `ART22_IDENTITY_NO_MATCH`;
- identity MATCH with at least one remaining HIT condition → ON_LIST, reason code `ART22_IDENTITY_MATCH`;
- identity MATCH on a Profile with at least one condition, and every remaining condition NOT_HIT (also when none remains, e.g. the only HIT was set aside by ②) → NOT_ON_LIST, reason code `ART22_NO_CONDITION_HIT`;
- identity MATCH with no HIT and at least one remaining UNKNOWN condition, or on a Profile with no condition at all (nothing was decided; missing is not NOT_HIT) → no recommendation, [③](#article-22-3-cannot-be-determined).

A MATCH never takes ① and never gets `CONFIRM_NATIONALITY` or `ART22_RULING_20261014_MAY_APPLY`; its other pending checks are as for any pair. A PROBABLE_MATCH or REVIEW pair that ① and ② do not resolve gets no recommendation (③).

#### Article 22-1: foreign PEP presumption

Preconditions, all required:

- both the screened subject and the Profile are confirmed non-Taiwanese, using nationality-labelled fields only (nationality, citizenship); residence and allegation countries do not count;
- the Profile has a PEP condition that is HIT or UNKNOWN, or an UNKNOWN condition whose category could not be mapped (`UNMAPPED_CATEGORY`) and might be PEP. An unmapped category does not count when the PEP flag is NO, and an undecided 黑名單 type (`BLACKLIST_TYPE_UNDECIDED`) never counts;
- identity is REVIEW or PROBABLE_MATCH. ① is a presumption for insufficient data: a MATCH takes the [default](#default) rows instead.

| Subject \ Profile nationality | Taiwan | Non-Taiwan | Missing or ambiguous |
|---|---|---|---|
| Taiwan | not applicable | not applicable | not applicable |
| Non-Taiwan | not applicable | applicable | manual confirmation |
| Missing or ambiguous | not applicable | manual confirmation | manual confirmation |

- A side is non-Taiwanese only when every nationality-labelled value maps to a country code other than TW. A value that did not map to a country (recorded as `AMBIGUOUS:<field>`) makes that side ambiguous, even next to a mapped value. Another party's nationality is never applied to the subject.
- When manual confirmation is required, `CONFIRM_NATIONALITY` is added to the pending checks.
- Effect: ON_LIST, reason code `ART22_FOREIGN_PEP_PRESUMPTION`. The identity decision is unchanged. Nationality remains a hit prerequisite: the presumption comes from the rule, not from nationality as evidence.
- Exception: same name but a clearly different background (e.g. a known migrant worker) returns to normal review. The system cannot detect this from source data; it is out of scope.
- ① is exercised by [AUG-03-01 and AUG-03-02](../plan/poc-delivery-plan.md#augmented-cases); GC-09 is in the validation backlog.

#### Article 22-2: adverse news unrelated to ML/TF/PF

- `amlRelevance` on an `ADVERSE_MEDIA` condition is `RELATED | UNRELATED | UNCERTAIN`, judged from the concrete conduct and jurisdiction, never from offence keywords alone. A predicate offence counts as RELATED even if the source does not mention money laundering.
- The system extracts only UNCERTAIN (the default) and UNRELATED, by the heuristic of [AML relevance of adverse news](#aml-relevance-of-adverse-news).
- UNRELATED sets aside that `ADVERSE_MEDIA` condition only, reason code `ART22_ADVERSE_UNRELATED`. If every other condition is NOT_HIT, the recommendation is NOT_ON_LIST; PEP, Sanction or other conditions on the same Profile still apply. This per-condition handling is implemented and pending business approval ([open question](../plan/open-questions.md#article-22)).
- The relevance judgement says nothing about identity.
- ② is exercised by [AUG-02-13](../plan/poc-delivery-plan.md#augmented-cases); GC-10 is in the validation backlog.

#### Article 22-3: cannot be determined

- A REVIEW or PROBABLE_MATCH pair that no rule above resolves, or a MATCH pair with no HIT and an UNKNOWN condition or on a Profile with no condition at all, gets no recommendation, reason code `ART22_NOT_DETERMINED`.
- The explanation lists the checks still pending, following the [verification-record](#verification-records) triggers plus `CONFIRM_NATIONALITY` from ①, and never reports a pending check as done.

### Direct identifiers and the 2026-10-14 ruling

A direct identifier is a full date of birth (DAY precision) or a comparable document key. It counts only when the same identifier is present on both sides; a DOB on one side and a document on the other does not. The absence is recorded as `NO_BILATERAL_DIRECT_IDENTIFIER`.

The bank ruled on 2026-10-14 that, outside Article 22 ①, a hit lacking a bilateral direct identifier with a match likelihood below 65% is not on list. This system has no likelihood ([decisions: identity and identification](../decisions.md#identity-and-identification)); how the ruling applies to REVIEW and PROBABLE_MATCH pairs is an [open question](../plan/open-questions.md#article-22). Until it is answered the ruling is flagged, not applied: a row 6 pair with `NO_BILATERAL_DIRECT_IDENTIFIER` and no other recommendation records `ART22_RULING_20261014_MAY_APPLY` and keeps no recommendation (GC-12).

### Verification records

Verification records describe checks that confirm or weaken identity, plus the former-PEP influence assessment. The checks are performed outside the system; the explanation lists the triggered ones as pending and never invents a result.

| Type | Triggered when | Results |
|---|---|---|
| `EMPLOYMENT_RELEVANCE` | PEP condition HIT or UNKNOWN | RELEVANT / NOT_RELEVANT / UNDETERMINED / NOT_APPLICABLE |
| `FORMER_PEP_INFLUENCE` | PEP condition HIT or UNKNOWN on a [former PEP](#former-pep)'s own Profile, or RCA condition HIT or UNKNOWN whose subcategory marks the PEP as former | risk-based assessment of remaining influence (認定標準 Articles 5 and 8); no fixed period |
| `REGION_RELEVANCE` | ADVERSE_MEDIA condition HIT or UNKNOWN | RELEVANT / NOT_RELEVANT / UNDETERMINED / NOT_APPLICABLE |
| `IDENTITY_CHECK` | PEP condition HIT, no RCA condition, Profile has no date of birth (a check against a published birth year or age) | CONSISTENT / INCONSISTENT / UNCONFIRMED / NOT_APPLICABLE |
| `JUDGMENT_PARTY_IDENTITY` | Person record with attached news, or with an ADVERSE_MEDIA condition HIT or UNKNOWN | ESTABLISHED / NOT_ESTABLISHED / UNCONFIRMED / NOT_MENTIONED / NOT_APPLICABLE |
| `OTHER` | any other check actually performed | VERIFIED / UNCONFIRMED / NOT_APPLICABLE |

A check that is not triggered is not listed; an unmapped list type leaves the trigger open. A performed check is reported with method, date, source, findings, attribution, comparison and reasoning, under these rules:

- Employment is compared for the same period; a past office against a current occupation with no same-period data is UNDETERMINED. Different employment or region is weak evidence and never alone a different person.
- Identity checks look up the Profile person only (name plus office), not spouse or relatives.
- Not finding information is normal: UNCONFIRMED, never NOT_MATCH.
- A judgment counts as delivered (已宣判) once any instance has ruled; indictment, procedural rulings and investigation do not. Judgment lookup is skipped (NOT_MENTIONED) only when every article clearly mentions no delivered judgment, with a quoted sentence naming the person exactly as the Profile does; a pronoun such as 「王姓男子」 does not qualify.
- The search outcome is recorded separately from the conclusion:

| Search outcome | Allowed conclusion |
|---|---|
| `RETRIEVED` | ESTABLISHED, NOT_ESTABLISHED or UNCONFIRMED |
| `NOT_FOUND` | UNCONFIRMED |
| `UNAVAILABLE` (network/system) | UNCONFIRMED |
| `PARSE_FAILED` | UNCONFIRMED |

- Without the full judgment text, the conclusion cannot be ESTABLISHED or NOT_ESTABLISHED. Masked public judgments with the same name are UNCONFIRMED; clearly contradictory party data can support a different person.
- Instance level and finality are recorded. Failed lookups are not retried automatically.
- Conclusions are not rewritten to fit a recommendation.

### Prior manual decisions

Earlier manual decisions found in the input ("是否符合名單", "理由", 客戶檢核處理紀錄) are stored as ImportedDecision and never used as evidence ([extraction](extraction-and-normalization.md#legacy-review-records)). Source flags are not decisions and remain usable.
