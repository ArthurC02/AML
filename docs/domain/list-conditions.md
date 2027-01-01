# List conditions

Decided here: which list types a candidate Profile has, and whether each one's source condition is `HIT`, `NOT_HIT` or `UNKNOWN`.
Code: `Core/Cases/Conditions/SourceConditions` (`PepScope` for PEP and RCA, `ListCategories` for the mapping); relevance facts in `Core/PublicTextReading/AmlRelevanceStated`.
Beside it: the stage shown on a condition is [legal stage](legal-stage.md); what a condition does to the pair is [pair result](pair-result.md).

## List types

- A Profile can carry several list types; the values are the `LIST_TYPE` rows of the code table.
- A missing mapping or an unknown code gives UNKNOWN, never NOT_HIT.
- Every pair has at least one condition (user ruling).
- RCA (a PEP's relative or close associate) is not the Case's related party.
- A Profile's HIT is a fact of the source, whoever the customer is, recorded as the risk categories of its source condition.

## Flags and category

Each candidate row carries four source flags. A flag with a value (`NO` is a value) decides the list types it speaks for; a mapped category whose flag is `MISSING` keeps its [category](#category-mapping) condition.

| List type | Flag that speaks for it |
|---|---|
| PEP | PEP |
| SANCTION, OFFICIAL_WANTED_LIST, OTHER_OFFICIAL_LIST | 黑名單 (blacklist) |
| ADVERSE_MEDIA | 負面新聞 (adverse news) |
| RCA | `Is RCA?` |
| SIE, unmapped category | none; the category decides |

PEP and 負面新聞:

- PEP `YES` gives PEP HIT, `NO` gives PEP NOT_HIT.
- 負面新聞 `YES` gives ADVERSE_MEDIA HIT, `NO` gives ADVERSE_MEDIA NOT_HIT.

黑名單 `YES` gives one official-list type, read from approved source fields:

- SANCTION for an official-list entry naming a sanction (its list name holds `Sanction` or `Specially Designated`, any case, or 制裁), or for a Sanction category;
- OFFICIAL_WANTED_LIST for an active wanted list;
- OTHER_OFFICIAL_LIST for any other official-list entry or category;
- type UNKNOWN with `BLACKLIST_TYPE_UNDECIDED`, for review, when none of these decides.

黑名單 `NO` gives NOT_HIT, except:

- It never clears a Sanction category, nor an entry naming a sanction (with or without a Sanction category) unless the entry's status says it is no longer in force: that SANCTION condition is UNKNOWN with `FLAG_CATEGORY_CONFLICT`.
- The statuses that say so are `Delisted`, `Inactive`, `Removed`, `Expired`, `Revoked`, 已除名 and 解除; any other status, blank included, holds the condition at UNKNOWN.
- An active wanted-list entry makes it an OFFICIAL_WANTED_LIST condition that is NOT_HIT and still carries the legal stage WANTED.
- When nothing decides the type, the NOT_HIT condition has type UNKNOWN (basis FLAG).

`Is RCA?`:

- `YES` gives RCA HIT whatever the other flags say: with `IS_RCA_FLAG` (basis FLAG) when no RCA category is mapped, otherwise as the category's HIT (basis CATEGORY_MAPPING) without that code.
- `NO` never clears an RCA category: that RCA condition is UNKNOWN with `FLAG_CATEGORY_CONFLICT`. Without an RCA category it adds nothing: it says the Profile is no relative or close associate, not that it is on no list.
- Unparseable, it adds nothing: no RCA condition of its own, no `FLAG_UNPARSEABLE`, and an RCA category keeps its HIT. It is not one of the three list flags (PEP, 黑名單, 負面新聞).

Unmapped and undecided:

- No flag speaks for an unmapped category: whatever 黑名單 says, the category keeps its own UNKNOWN condition with basis UNMAPPED and `UNMAPPED_CATEGORY`, beside the 黑名單 condition of undecided type. It is never NOT_HIT.
- A Profile for which nothing decides a condition (no category, no list flag with a value, not RCA; `Is RCA? = NO` alone, or an official-list entry without a category or flag, is such a Profile) has one UNKNOWN condition with basis UNMAPPED and `UNMAPPED_CATEGORY` (user ruling).

Conflicts and merging:

- Otherwise a flag that contradicts the category wins.
- A flag is never overwritten, and the conflict is recorded: when any of the three list flags has a value and a mapped category is left without a HIT condition, every condition of the Profile carries `FLAG_CATEGORY_CONFLICT`. So 黑名單 `YES` on a Sanction category whose entry is not in force records it.
- Flags are read per candidate row and merged per Profile: YES wins over UNPARSEABLE, which wins over NO.
- An UNPARSEABLE list flag gives an UNKNOWN condition with `FLAG_UNPARSEABLE`.
- An official-list entry's status is read trimmed and ignoring case.
- Known limit: the samples' candidate tables stop at `Is RCA?`, so their three list flags are MISSING and the category mapping decides.

### Several official-list rows

- A Profile's official-list table can hold several rows; the most severe decides, so one still in force counts whatever another row says (user ruling).
- The conditions are determined with each row in turn as the Profile's entry, and the row with the most severe official-list condition is taken: HIT before UNKNOWN before NOT_HIT, then SANCTION before OFFICIAL_WANTED_LIST before OTHER_OFFICIAL_LIST, then the first row (not ruled on by the user).
- So another list's entry in force (HIT) is taken over a sanction entry not confirmed (UNKNOWN), and the condition does not name the sanction entry; the Profile shows every row.

### Category mapping

It applies to every mapped category whose flag is `MISSING`.

| Source category | List type |
|---|---|
| Politically Exposed Person | PEP |
| Relative or Close Associate | RCA |
| Sanction (any subcategory) | SANCTION |
| State Owned / State Invested | SIE |
| Adverse Media | ADVERSE_MEDIA |
| Other Official List, Other Exclusion List, also as an SIP subcategory | OTHER_OFFICIAL_LIST |
| SIP with a crime subcategory | ADVERSE_MEDIA, the subcategory as risk category |

- The SIP crime subcategories: Financial Crime, Tax Crime, Trafficking, Human Trafficking, Narcotics, Drug Trafficking, Organised Crime, Terror / Terrorism, Corruption, Bribery & Corruption, Money Laundering, Fraud, War Crimes, Cybercrime, Environmental Crime, Corporate Crime.
- Subcategories do not change non-SIP types.
- An SIP subcategory not in the list, or none (e.g. Regulatory Enforcement List), is unmapped, never assumed to be adverse media.
- A bank-internal category, an internal PEP list included, is unmapped and goes to review.
- Neither SIP (Special Interest Person) nor Dow Jones Special Interest Entity is SIE.
- An unmapped category is copied verbatim into the explanation.

## Risk categories

- What a source alleges is carried on the condition as risk categories and legal stage: allegations, not list types. A Profile can carry several.
- A "Fraud HIT" is an ADVERSE_MEDIA condition with status HIT and FRAUD among its risk categories, not a condition type of its own.
- The categories are the `RISK_CATEGORY` rows of the code table. Those from MARKET_ABUSE to SEXUAL_OFFENCE are given only to offences the news digest reads, after the FATF designated categories and the predicate offences of 洗錢防制法 Article 3; no source condition reads them.

## Conditions by list type

### Sanction condition

When the Profile has a SANCTION condition: [flags and category](#flags-and-category).

- HIT only when the official-list entry is `Active` and is not a wanted list; the condition carries the list name as its programme and the issuing authority as its jurisdiction. No measure identifier, date or decision number is read.
- UNKNOWN with `SANCTION_MEASURE_NOT_CONFIRMED` when no active, named measure is recorded: a delisted entry, a Sanction category without an entry, or an active wanted-list entry.
- UNKNOWN with `FLAG_CATEGORY_CONFLICT` when 黑名單 `NO` meets a Sanction category or a sanction entry not said to be out of force.
- NOT_HIT only when 黑名單 = NO, there is no Sanction category, and the entry naming a sanction has a status saying it is no longer in force; this condition carries `SANCTION_MEASURE_NOT_CONFIRMED` too.
- A Profile's own `Active` status is not an active sanction measure.

### Other official list condition

- UNKNOWN with `OFFICIAL_LIST_ENTRY_NOT_ACTIVE` when the entry states a status that is not `Active`: a listing no longer in force is not a HIT.
- HIT, from a category or 黑名單 = YES, without an entry or with one whose status is blank.
- 黑名單 = NO gives NOT_HIT; with a status that is not `Active` it carries `OFFICIAL_LIST_ENTRY_NOT_ACTIVE`.
- The status of the Profile record itself (狀態, such as `Inactive`) decides nothing, neither identity nor a condition. It is shown for the reviewer, who asks the list vendor whether the record still holds (user ruling).

### Official wanted list condition

- An entry whose status is `Active` and whose list name holds `Wanted` (any case) or 通緝 is OFFICIAL_WANTED_LIST with the legal stage WANTED; any other official list stays OTHER_OFFICIAL_LIST. A Sanction category with such an entry gives SANCTION UNKNOWN with `SANCTION_MEASURE_NOT_CONFIRMED`.

### PEP and RCA condition

- PEP status is not a criminal finding. Identity, PEP classification and later customer-risk treatment stay separate.
- Only approved source fields and values are mapped. SIP, Financial Crime, RCA or a free-text job title is never converted to PEP.
- A PEP or RCA condition carries a PEP type, read from its own category's subcategory text; the first row that fits:

| PEP type | When |
|---|---|
| `PEP_FAMILY` | the subcategory names a family relation (Family, Relative, Spouse, Child, Parent, Sibling), and none outside the [statutory scope](#rca-relationship-scope) |
| `PEP_CLOSE_ASSOCIATE` | the subcategory names an associate |
| `RCA_UNCONFIRMED` | any other RCA condition, a family relation outside the statutory scope included |
| `FORMER_PEP` | a PEP condition on a [former PEP](#former-pep) |
| none | a current PEP's own Profile |

- Known limit: the PEP type and the relation words are heuristics; no real PEP case ([Golden Case](../development/golden-cases.md) GC-04) has validated the source's role and relationship fields.

### Former PEP

- 重要政治性職務之人與其家庭成員及有密切關係之人範圍認定標準 (認定標準) Article 5: whether a person who left a prominent public function still needs PEP treatment is a risk-based assessment of their remaining influence, with no fixed period. Article 8 extends it to family members and close associates.
- A Profile is a former PEP when a PEP or RCA subcategory says Former or Inactive or, for the PEP's own Profile, every recorded role has ended.
- A role has ended when the last day its end date can stand for lies before the [analysis date](comparison-rules.md#dates): `2026` is current during 2026, `2026/10` has ended from 1 November 2026.
- An RCA's own roles say nothing about the PEP's office.
- Every recorded role counts, not only public functions, since the source has no approved PEP role field.
- Being a former PEP does not change the condition's status. The remaining influence is assessed outside the system, as the pending verification `FORMER_PEP_INFLUENCE` ([verifications](pair-result.md#verifications)).

### RCA relationship scope

- 認定標準 Article 6 limits PEP family members to first-degree relatives by blood or marriage, siblings, a spouse or cohabiting partner, and the spouse's siblings.
- A PEP or RCA subcategory naming a relation beyond that (cousin, uncle, aunt, nephew, niece, grandparent, grandchild, in English or Chinese) gives the PEP and RCA conditions `RCA_OUTSIDE_STATUTORY_SCOPE` and no `PEP_FAMILY` type.
- The status is unchanged; whether the relationship still warrants treatment is the reviewer's call.
- An unnamed "Family Member" or "Relative" is not judged.
- A form that names, or can name, the spouse's sibling (小叔, 大姑, 小舅, 大姨 …) is not judged out of scope, also where it can name a parent's sibling. `PepScope` removes these forms first; any other out-of-scope term in the text still flags it.
- Trap: such a form followed by 媽, 母, 父, 丈, 公 or 婆 is not removed, so 大舅媽 and 大姑丈 stay flagged.
- Trap: 堂 or 表 alone is not read, since 代表 holds 表; only whole terms such as 堂兄 and 表妹 are.

### A received page's person

- A person read from a page or a court judgment has no flags and no category. Its one condition is ADVERSE_MEDIA, basis `DOCUMENT_READING`.
- A web page's person takes its stage from [the vote of the readers](legal-stage.md#the-vote-of-three-readers) when the Case is analysed; a court judgment's person from the rules alone.
- A platform that could not be asked leaves the news [not read yet](legal-stage.md#news-not-read-yet), as for attached news.
- The rules' role word beside the name decides first; a stage UNKNOWN counts as none:

| Role word | Stage | Condition |
|---|---|---|
| a victim's or an official's, and no suspect's on any mention | CONVICTED | UNKNOWN with `DOCUMENT_ROLE_AGAINST_CONVICTION` |
| the same | any other, or none | NOT_HIT with `DOCUMENT_PERSON_NOT_SUSPECT` |
| any other, or none | a stage | HIT |
| any other, or none | none | UNKNOWN, with `DOCUMENT_STAGE_NOT_READ` when no stage code says why |

- Only a conviction contradicts the role, since a lawyer or a judge can be the one convicted (律師張文華遭判刑). Any other stage leaves NOT_HIT: the sentence saying whom a prosecutor indicted often gives the prosecutor or the victim that stage too.
- A former official's title (前法官, 前檢察官, 前律師) is no official's word: it names a past post, and such a person may be the suspect. 前 before a suspect's, a victim's or a witness's word changes nothing.
- 證人 (witness) concludes nothing, since a judgment cites a co-defendant's or an accomplice's testimony as 證人. It ranks above an official's word across the mentions, so a person written once as each is not concluded NOT_HIT.
- The news models' party is not used for this: a model's role is not measured.
- AML relevance is read from the page's text as for attached news; risk categories are not read from a page.

### A firm named on a received page

- A firm a page's assessment names, a candidate of a legal-person subject, has one ADVERSE_MEDIA condition, basis `PAGE_ASSESSMENT`; its legal stage is not read.
- The page's [tier](source-admission.md#page-assessment) `NOT_NEGATIVE` gives NOT_HIT with `PAGE_ASSESSED_NOT_NEGATIVE` (a guard: such a page has no parties); any other tier gives UNKNOWN with `DOCUMENT_FIRM_STAGE_NOT_READ`; never HIT.

## AML relevance of adverse news

- The relevance of an ADVERSE_MEDIA condition is `UNCERTAIN` (the default) or `UNRELATED`, judged from the concrete conduct and jurisdiction, never from offence keywords alone. That news is related is never extracted: it is the reviewer's judgement.
- `UNRELATED` requires all of:
  - news that states a jurisdiction: a dateline (such as ／台北報導 or 中央社台北6日電) or the Profile's Country of Reported Allegation;
  - a sentence naming the Profile person that states a conduct of the controlled non-predicate list (drunk driving, a traffic accident, negligent injury, injury, defamation, insult, sexual harassment, domestic violence); another party's conduct does not count;
  - no predicate conduct and no serious-consequence marker anywhere in the news;
  - no SIP crime category or risk keyword on the Profile, since each is a predicate offence.
- The facts are read with the Profile's names alone. With several news items they are read on the items' texts together, so a predicate offence in any item keeps it UNCERTAIN.
- UNRELATED sets aside only that condition in the [Article 22 recommendation](pair-result.md#article-22-2-adverse-news-unrelated-to-mltfpf); it says nothing about identity.

Predicate conduct:

- It follows 洗錢防制法 (Money Laundering Control Act) Article 3: offences with a minimum sentence of six months or more, plus the listed statutes. It is AML-related even if the source does not mention money laundering. `Financial Crime` does not by itself mean `Fraud`.
- The controlled list covers fraud, money laundering, tax evasion, corruption and bribery, breach of trust, embezzlement, drugs, smuggling, human trafficking, organised crime, terrorism, insider trading and market manipulation, underground remittance, illegal deposit-taking and the Banking Act, false invoices, forgery, homicide, grievous bodily harm (刑法 278), arson (刑法 173-175), robbery, snatching, kidnapping (for ransom or not), aggravated deprivation of liberty (刑法 302-1) and abuse, extortion of property (刑法 346), theft, firearms, sexual offences (刑法 221, 224), the Securities and Exchange Act and intellectual-property offences.
- That list and the news digest's offence words are one table (`OffenceWords.Table`): every offence the digest maps to a risk category is predicate conduct. `AmlRelevanceStated` adds wider and English forms.
- Plain 恐嚇 (刑法 305) and 妨害自由 (刑法 302, 304) are no predicate conduct: no six-month minimum, no listed statute. 恐嚇 followed in the same sentence, within 20 characters, by a property word (財, 款, 錢, 金 …) is extortion of property and is.
- 公共危險, 賭博 and 傷害 alone are no predicate conduct either; 重傷害 and 重傷罪 are, though 重傷害罪 holds 傷害罪.
- An unclear wording reads as predicate conduct.
- Drunk driving or an accident that kills, gravely injures or is followed by flight (刑法 185-3 II, 185-4) carries six months or more and so is a predicate offence whatever the conduct word: these are the serious-consequence markers (致死, 致重傷, 逃逸 …).

Traps of the word lists:

- Words match inside longer text, so everyday words that hold an offence word (企圖利用, 自行車手, 情緒勒索 …) are blanked first, for the digest and this list alike (`OffenceWords.WithoutInnocentCompounds`).
- An English word must start a word, ignoring case, and may run on: skills holds no kills, while kidnapped counts. A CJK character before it counts as a word start.
- Known limit: UNRELATED is a keyword heuristic that no Golden Case has validated.

## Subject attribution

- A Profile's conditions apply to its subject only when the source's structure supports that attribution. People or companies merely mentioned in notes are not given the Profile's risk category.
- A news item attached to a Profile counts as attached news; the Profile's own description does not. Bank-internal list notes are not read.
- A [news digest](case-and-explanation.md#the-news-digest) restates the news and decides nothing: no condition, stage, relevance, identity or disposition reads it.
- `SourceConditions` reads no text and asks no model: the stage and the three relevance facts are read before it.

## Using news content

- Every attached article is listed; a fact one article states is never generalised to "all reports".
- Rewording never swaps actor and object, instructor and instructed, payer and payee.
- The event date is not the publication date and not a later court date.
- Several reports of one event count as [one event and one piece of evidence](source-admission.md#page-persons-as-candidates).
