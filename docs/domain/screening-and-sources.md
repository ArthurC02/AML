# Screening and sources

The rules by which a candidate Profile's source condition holds, how the condition meets the identity decision in the pair's result and in the advisory Article 22 recommendation, and which sources may enter a Case, one statement a line or a table row. This is their home: the other documents link here instead of restating a rule. The words are in the [glossary](glossary.md); the rulings and their reasons are in [decisions: sources and list types](../decisions.md#sources-and-list-types) and [decisions: identity and identification](../decisions.md#identity-and-identification); how each rule is read from text and built is in the feature specification it links to.

## Order of the sources

- The sources are asked in one order: official information (the list Profile against the customer's data), then adverse news, then court judgments, then external data (Grounding Search). Once an earlier source has decided, a later one need not be read (user, 2026-12-28: 「判斷的優先權順序：官方資訊 ＞ 負面新聞 ＞ 判決書 ＞ 外部資料(Grounding Search)。這也意味著，如果前面的資訊已經可以判定，不一定要讀取後面的資訊」).
- The bank host walks this order by itself (user, 2026-12-28: 「地端要有這個Workflow，當然也可以使用DomainService中使用狀態機模式實現」). The step a Case is at follows from its latest revision alone (`CaseWorkflow.StepAfter`); nothing else is stored, so a restart goes on from it.

| Step | The latest revision | What follows |
|---|---|---|
| `READ_NEWS` | a page is still being read, or news waits for the platform | the pages, as a new revision |
| `DECIDED` | every candidate was evaluated and no pair is REVIEW | nothing |
| `LOOK_UP_JUDGMENTS` | a pair is REVIEW, and no judgment lookup is in it | the lookup, as a new revision |
| `SEARCH_WEB` | a pair is REVIEW, and no web search is in it | the search, as a new revision |
| `LEFT_TO_REVIEWER` | a pair is REVIEW and no source is left that this host asks by itself, or no pair is REVIEW but a candidate could not be evaluated | the reviewer |

- The rows are read from the top. A source the host is not configured for is passed over.
- **A Case always ends.** A source that cannot be asked is waited for up to a bound; past it the revision says the source was not checked and why, and the Case goes on. A step whose work fails for another reason ends the Case at that step, with the reason, and so does a first analysis that fails. What was not checked is never said as nothing found (user, 2026-12-28, 「全部採用」 of the [API plan](../plan/api-plan.md)). How long is waited and how it is said: [the Case's workflow](../feature/pipeline-api-and-batch.md#the-cases-workflow).
- A Case without any candidate has no pair to decide, so it ends as `DECIDED`; a lookup or a search of such a Case is still made when the bank asks for one.
- A re-analysis with new files starts the order again, since the lookup and the search belong to the customer data they were made with.
- The news of a list Profile that the [hard conflict gate](identity-rules.md#hard-conflict-gate) excludes on the Profile's own fields is not fetched: news cannot turn that decision. The report says so beside the source (*the Claude session's reading of the user's order*). A NO_MATCH by the match weight is no such case, since an age or birth date in the news may still turn it.
- The news of a Profile that is the customer is still read: it decides nothing more about the identity, but the report states it.

## Source and customer result

- A Profile's category HIT remains a source fact, recorded as the risk categories of its source condition.
- Pair results follow the [combination matrix](#combination-matrix), including UNKNOWN and NOT_EVALUATED, for every list type.
- Only identity MATCH plus source HIT produces pair-level HIT.
- The same identity comparison is reused across PEP, Sanction and other classifications when customer version, Profile version and identity policy version are identical.
- Fraud is one risk category among others, and list types follow the bank's vocabulary.

## List types

- A Profile can carry several list types; their values are in the [glossary](glossary.md#states).
- Missing mappings or unknown codes give UNKNOWN, never NOT_HIT.

### Flags and category

- Each candidate row carries four source flags: PEP, 黑名單 (blacklist), 負面新聞 (adverse news) and `Is RCA?`.
- A flag with a value (`NO` counts as a value) decides the list types it speaks for.
- A mapped category whose flag is `MISSING` keeps its [category](#category-mapping) condition.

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
- 黑名單 `NO` → NOT_HIT, except that it never clears a Sanction category, nor an official-list entry naming a sanction (with or without a Sanction category) unless the entry's status says it is no longer in force: that SANCTION condition is UNKNOWN with `FLAG_CATEGORY_CONFLICT`.
- The statuses that say an entry is no longer in force are `Delisted`, `Inactive`, `Removed`, `Expired`, `Revoked`, 已除名 and 解除; any other status, blank included, holds the condition at UNKNOWN.
- When nothing decides the type, the NOT_HIT condition of 黑名單 `NO` has type UNKNOWN (basis FLAG).
- An active wanted-list entry under 黑名單 `NO` makes it an OFFICIAL_WANTED_LIST condition that is NOT_HIT and still carries the legal stage WANTED.
- No flag speaks for an unmapped category: whatever 黑名單 says (`YES`, `NO` or unparseable), the unmapped category keeps its own UNKNOWN condition with basis UNMAPPED and `UNMAPPED_CATEGORY`, beside the 黑名單 condition of undecided type; it is never NOT_HIT.
- An entry's status is read trimmed and ignoring case (`ACTIVE ` is `Active`).
- `Is RCA? = YES` → RCA HIT, whatever the other flags say: with `IS_RCA_FLAG` (basis FLAG) when no RCA category is mapped; with an RCA category the category's HIT stands (basis CATEGORY_MAPPING) and `IS_RCA_FLAG` is not added.
- `Is RCA? = NO` never clears an RCA category: that RCA condition is UNKNOWN with `FLAG_CATEGORY_CONFLICT`. Without an RCA category it adds nothing: it says the Profile is no relative or close associate, not that it is on no list.
- A list Profile for which none of this decides a condition (no category, no PEP, 黑名單 or 負面新聞 flag with a value, not RCA; `Is RCA? = NO` alone, or an official-list entry without a category or flag, is such a Profile) has one UNKNOWN condition with basis UNMAPPED and `UNMAPPED_CATEGORY`, as an unmapped category has: every pair has at least one condition (user, 2026-12-23).
- Otherwise a flag that contradicts the category wins.
- The flag is never overwritten, and the conflict is recorded: when any of the PEP, 黑名單 or 負面新聞 flags has a value and a mapped category is left without a HIT condition, every condition of the Profile carries `FLAG_CATEGORY_CONFLICT`.
- The flags are read per candidate row and merged per Profile: YES wins over UNPARSEABLE, which wins over NO.
- UNPARSEABLE gives an UNKNOWN condition with `FLAG_UNPARSEABLE`.
- `Is RCA?` is not one of the three list flags (PEP, 黑名單, 負面新聞): an unparseable `Is RCA?` adds nothing, no RCA condition of its own and no `FLAG_UNPARSEABLE`, and an RCA category keeps its HIT.

### Several official-list rows

- A Profile's official-list table can hold several rows. Each is read, and the most severe decides: one still in force counts, whatever another row says (user, 2026-12-24).
- The conditions are determined with each row in turn as the Profile's entry, and the row giving the most severe official-list condition is taken: HIT before UNKNOWN before NOT_HIT, then SANCTION before OFFICIAL_WANTED_LIST before OTHER_OFFICIAL_LIST, then the first row (the Claude session's reading of "most severe").
- So an entry of another list in force (HIT) is taken over a sanction entry not confirmed (UNKNOWN), and the condition does not name the sanction entry; the Profile shows every row.

### Category mapping

The mapping applies to every mapped category whose flag is `MISSING`, and so to all of them when the PEP, 黑名單 and 負面新聞 flags are all `MISSING`:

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

- The SIP crime subcategories: Financial Crime, Tax Crime, Trafficking, Human Trafficking, Narcotics, Drug Trafficking, Organised Crime, Terror / Terrorism, Corruption, Bribery & Corruption, Money Laundering, Fraud, War Crimes, Cybercrime, Environmental Crime, Corporate Crime.
- Subcategories do not change non-SIP types.
- An SIP subcategory not in the list, or no subcategory (e.g. Regulatory Enforcement List), is unmapped: `UNKNOWN` with `UNMAPPED_CATEGORY`, never assumed to be adverse media.
- A bank-internal list has no list type: a bank-internal category, an internal PEP list included, is unmapped (`UNKNOWN` with `UNMAPPED_CATEGORY`) and goes to review.
- SIP (Special Interest Person) is not SIE; Dow Jones Special Interest Entity is not SIE either.
- Unmapped categories are copied verbatim into the explanation and left as UNKNOWN for review.
- The list type RCA (a PEP's relative or close associate) is not the Case's related party; its scope: [RCA relationship scope](#rca-relationship-scope).

## Risk categories

- What the source alleges is carried as the condition's risk categories and legal stage: risk categories are allegations, not list types.
- Financial Crime, Tax Crime and the other SIP crime subcategories are risk categories on an ADVERSE_MEDIA condition; a "Fraud HIT" is an ADVERSE_MEDIA condition with status HIT and FRAUD among its risk categories, not a separate condition type.
- The risk categories: FRAUD, BRIBERY, CORRUPTION, FORGERY, BREACH_OF_TRUST, TAX_EVASION, TAX_CRIME, FINANCIAL_CRIME, MONEY_LAUNDERING, TERRORISM, TRAFFICKING, HUMAN_TRAFFICKING, DRUG_TRAFFICKING, ORGANISED_CRIME, WAR_CRIMES, CYBERCRIME, ENVIRONMENTAL_CRIME, CORPORATE_CRIME, MARKET_ABUSE, SMUGGLING, ARMS_TRAFFICKING, VIOLENT_CRIME, THEFT, EXTORTION, COUNTERFEITING, SEXUAL_OFFENCE.
- A source Profile can carry multiple categories.
- MARKET_ABUSE through SEXUAL_OFFENCE are given only to offences read by the news digest. They follow the FATF designated categories of offences and the predicate offences of 洗錢防制法 第 3 條, and no source condition reads them.

## Conditions by list type

### Sanction condition

- The [flags and category](#flags-and-category) decide whether a Profile has a SANCTION condition: a Sanction category, 黑名單 = YES with an official-list entry naming a sanction, or 黑名單 = NO with such an entry whose status does not say it is no longer in force.
- HIT only when the Profile's official-list entry is `Active` and is not a wanted list; the condition carries the list name as its programme and the issuing authority as its jurisdiction.
- An active wanted-list entry is OFFICIAL_WANTED_LIST, so the Sanction stays UNKNOWN with `SANCTION_MEASURE_NOT_CONFIRMED`.
- UNKNOWN with `SANCTION_MEASURE_NOT_CONFIRMED` when no active, named measure is recorded (e.g. a delisted entry, or a Sanction category without an official-list entry).
- UNKNOWN with `FLAG_CATEGORY_CONFLICT` when the category is Sanction, or the official-list entry names a sanction and its status does not say it is no longer in force, but 黑名單 = NO: the flag never clears either.
- NOT_HIT only when 黑名單 = NO, the Profile has no Sanction category and its entry naming a sanction, if any, has a status saying it is no longer in force; with such an entry the NOT_HIT condition carries `SANCTION_MEASURE_NOT_CONFIRMED` too.
- A generic `Active` Profile status is not automatically an active sanction measure.

### Other official list condition

- An OTHER_OFFICIAL_LIST condition (from its category or from 黑名單 = YES) is UNKNOWN with `OFFICIAL_LIST_ENTRY_NOT_ACTIVE` when the Profile's official-list entry states a status that is not `Active` (e.g. `Delisted`, `Inactive`): a listing no longer in force is not a HIT.
- The status of the Profile record itself (狀態, such as `Inactive`) decides nothing, neither identity nor a condition: it is shown for the reviewer, who asks the list vendor whether the record still holds (user, 2026-12-28).
- Without an entry, or with an entry whose status is blank, a category or 黑名單 = YES gives HIT.
- 黑名單 = NO still gives NOT_HIT, and with a status that is not `Active` that NOT_HIT carries `OFFICIAL_LIST_ENTRY_NOT_ACTIVE`.

### Official wanted list condition

- An official-list entry whose status is `Active` and whose list name holds `Wanted` (any case) or 通緝 becomes OFFICIAL_WANTED_LIST with the legal stage WANTED; any other official list stays OTHER_OFFICIAL_LIST.

### PEP and RCA condition

- PEP status is not a criminal finding. Identity, PEP classification and later customer-risk treatment stay separate.
- Only approved source fields and values are mapped. SIP, Financial Crime, RCA or free-text job titles are not silently converted to PEP.
- A PEP flag with a value decides PEP.
- A PEP category with a blank flag keeps its PEP condition.
- `Is RCA? = YES` always adds RCA.
- `Is RCA? = NO` never clears an RCA category (UNKNOWN with `FLAG_CATEGORY_CONFLICT`).
- A bank-internal list, an internal PEP list included, is unmapped ([category mapping](#category-mapping)).
- A PEP or RCA condition carries a PEP type, read from the PEP or RCA category's subcategory text:

| PEP type | When |
|---|---|
| `PEP_FAMILY` | the subcategory names a family relation (Family, Relative, Spouse, Child, Parent, Sibling) and no relation outside the [statutory scope](#rca-relationship-scope) |
| `PEP_CLOSE_ASSOCIATE` | the subcategory names an associate |
| `RCA_UNCONFIRMED` | any other RCA condition, a family relation outside the statutory scope included |
| `FORMER_PEP` | a PEP condition on a [former PEP](#former-pep) |
| none | a current PEP's own Profile |

- A PEP source describes: office or title; government body and country; term start and end; current or former status; relationship type and related Profile; relationship evidence; source review date and version.

### Former PEP

- Under 重要政治性職務之人與其家庭成員及有密切關係之人範圍認定標準 (認定標準) Article 5, whether a person who has left a prominent public function still needs PEP treatment is a risk-based assessment of their remaining influence, with no fixed period.
- 認定標準 Article 8 extends the same assessment to their family members and close associates.
- A Profile is a former PEP when a PEP or RCA subcategory says Former or Inactive or, for the PEP's own Profile, every recorded role has ended.
- A role has ended when the last day its end date can stand for lies before the analysis date ([real dates](../feature/identity-adjudication.md#real-dates)).
- An end date of `2026` is still current during 2026; `2026/10` has ended from 1 November 2026.
- An RCA's own roles say nothing about the PEP's office.
- Every recorded role counts, not only public functions, until approved PEP role fields are available.
- Being a former PEP does not change the condition status.
- The remaining influence is assessed outside the system, through the pending verification `FORMER_PEP_INFLUENCE` ([verifications](#verifications)).

### RCA relationship scope

- 認定標準 Article 6 limits PEP family members to first-degree relatives by blood or marriage, siblings, a spouse or cohabiting partner, and the spouse's siblings.
- A PEP or RCA subcategory naming a relation beyond that (a cousin, uncle, aunt, nephew, niece, grandparent or grandchild, in English or Chinese) gives the PEP and RCA conditions reason code `RCA_OUTSIDE_STATUTORY_SCOPE` and no `PEP_FAMILY` type ([the words read](../feature/watchlist-and-adverse-information.md#rca-relationship-scope)).
- A form that names, or can name, the spouse's sibling is not judged out of scope, since 認定標準 Article 6 covers the spouse's siblings.
- The condition status is unchanged; whether the relationship still warrants treatment is the reviewer's call.
- An unnamed "Family Member" or "Relative" is not judged.

### A received page's person

- A person read from a page the Case names has no flags and no category. Its one condition is ADVERSE_MEDIA. The stage of a web page's person is [the vote of the readers](#the-vote-of-three-readers) when the Case is analysed; that of a court judgment's person is the rules' alone.
- When the platform could not be asked, a page person's news counts as [not read yet](#news-not-read-yet), as attached news does.
- A victim's or an official's role word the rules read next to the name, with no suspect's, gives `NOT_HIT` with `DOCUMENT_PERSON_NOT_SUSPECT`; a suspect's word on any mention wins.
- The same person with a stage read as CONVICTED is `UNKNOWN` with `DOCUMENT_ROLE_AGAINST_CONVICTION`, neither `NOT_HIT` nor `HIT`: the role and the conviction contradict each other, and a lawyer or a judge can be the one convicted (律師張文華遭判刑). Any other stage leaves `NOT_HIT`: the sentence saying whom a prosecutor indicted often gives the prosecutor or the victim that stage too ([measured](../plan/poc-delivery-plan.md#a-stage-read-for-a-victim-or-an-official-measured)).
- A former official's title (前法官, 前檢察官, 前律師) is no official's word and gives no `NOT_HIT`: the title names a past post, not a part in the matter reported, and such a person may be its suspect. 前 before a suspect's, a victim's or a witness's word changes nothing.
- 證人 (witness) concludes nothing: a judgment cites a co-defendant's or an accomplice's testimony as 證人, so a witness is treated as any person with no role word.
- A witness's word ranks above an official's across a person's mentions, so a person written once as 證人 and once with an official's title is treated as a witness and is not concluded `NOT_HIT`.
- The news models' party is not used for this, since a model's role is not measured.
- Otherwise a stage gives `HIT`, no stage `UNKNOWN`.
- AML relevance is read from the page's text as for attached news; risk categories are not read from a page.

### A firm named on a received page

- A firm a page's assessment names, a candidate of a legal-person subject, has one condition: ADVERSE_MEDIA from the page's assessment, by a fixed rule, its legal stage not read.
- The page assessment's tier `NOT_NEGATIVE` gives `NOT_HIT` with `PAGE_ASSESSED_NOT_NEGATIVE`; any other tier gives `UNKNOWN` with `DOCUMENT_FIRM_STAGE_NOT_READ`; never `HIT`.

## AML relevance of adverse news

- The AML relevance of an ADVERSE_MEDIA condition is `UNCERTAIN` (the default) or `UNRELATED`, judged from the concrete conduct and jurisdiction, never from offence keywords alone.
- A predicate offence is AML-related even if the source does not mention money laundering. That news is related is never extracted: it is the reviewer's judgement.
- `Financial Crime` does not automatically mean `Fraud`.
- The rule weighs the Profile's risk categories and allegation countries with three facts read from the news text with the Profile's names alone: a dateline, a predicate offence, and the person named in non-predicate conduct.
- `UNRELATED` requires all of:
  - attached news that states a jurisdiction: a dateline or the Country of Reported Allegation;
  - a sentence naming the Profile person that states a conduct of the controlled non-predicate list (drunk driving, a traffic accident, negligent injury, injury, defamation, insult, sexual harassment, domestic violence; [the words read](../feature/watchlist-and-adverse-information.md#aml-relevance-of-adverse-news)); another party's conduct does not count;
  - no predicate conduct and no serious-consequence marker anywhere in the news;
  - no SIP crime category or risk keyword on the Profile, since each of them is a predicate offence.
- With several news items the relevance is read on the items' texts together, so a predicate offence in any item keeps it UNCERTAIN.
- Predicate conduct follows 洗錢防制法 (Money Laundering Control Act) Article 3: offences with a minimum sentence of six months or more, plus the listed statutes.
- The controlled predicate list covers fraud, money laundering, tax evasion, corruption and bribery, breach of trust, embezzlement, drugs, smuggling, human trafficking, organised crime, terrorism, insider trading and market manipulation, underground remittance, illegal deposit-taking and the Banking Act, false invoices, forgery, homicide, grievous bodily harm (刑法 278), arson (刑法 173-175), robbery, snatching, kidnapping for ransom and kidnapping, aggravated deprivation of liberty (刑法 302-1) and abuse, extortion of property, theft, firearms, sexual offences (刑法 221, 224), the Securities and Exchange Act and intellectual-property offences (copyright, trademark).
- The predicate-conduct list and the news digest's offence words are one table: every offence the digest maps to a risk category is predicate conduct.
- Plain 恐嚇 (刑法 305) and 妨害自由 (刑法 302, 304) carry no risk category and are no predicate conduct: they carry no six-month minimum and no listed statute.
- Extortion of property (刑法 346: 恐嚇 with property in the same sentence), the aggravated form (刑法 302-1) and kidnapping stay predicate conduct.
- An unclear wording reads as predicate conduct.
- Drunk driving or an accident that kills, gravely injures or is followed by flight (刑法 185-3 II, 185-4) carries a minimum sentence of six months or more and so is a predicate offence whatever the conduct word: these are the serious-consequence markers.
- An UNRELATED relevance sets aside only that ADVERSE_MEDIA condition in the Article 22 recommendation ([②](#article-22-2-adverse-news-unrelated-to-mltfpf)); the relevance judgement says nothing about identity.

## Subject attribution

- Profile-level conditions apply to the Profile subject only when source structure supports that attribution.
- People or companies merely mentioned in notes are not automatically assigned the Profile's risk category.
- A news item attached to a Profile counts as attached news; the Profile's own description does not.
- Bank-internal list notes are not read.
- The source condition, the legal stage and the AML relevance keep their own rules over the structured Profile fields; a news digest restates the news and decides nothing: no condition, stage, relevance, identity or disposition reads it.

## Legal stage

- The legal or procedural stage is one of ALLEGED, WANTED, INDICTED, CONVICTED, ACQUITTED, DISMISSED, UNKNOWN.
- The system preserves the source wording. INDICTED is not rewritten as convicted, and WANTED is not a court judgment.
- A sentencing request is not a sentence; an indictment is not a conviction; a co-defendant's conviction is not the subject's.
- A judgment counts as [delivered](glossary.md#terms) once any instance has ruled; it need not be final.
- Finality is recorded only when the source states it; otherwise it is "not stated".
- A stage describes the source as of its date. "No later indictment or judgment recorded" is never rewritten as "not indicted"; an old or undated item does not describe the status on the review date.
- Explicit source denials are kept with quotation, time point, person and scope.
- A Profile's adverse-media condition is HIT whatever its stage (a [received page's person](#a-received-pages-person) with none is UNKNOWN): the stage changes neither the condition's status, nor the pair's result, nor its review priority, only the stage shown.
- How a stage is read from attached news: [stage from attached news](../feature/watchlist-and-adverse-information.md#stage-from-attached-news).

### The vote of three readers

- No model makes a decision: models only read text, and the one reading that reaches a result, the legal stage, does so through the fixed vote rule below.
- The stage of attached news, and of a web page's person, is read by up to three readers: the rules, a person-stage classifier and a large language model; each model is optional ([the readers](../feature/watchlist-and-adverse-information.md#three-readers)).
- The readers are the rules and every configured model. A configured model's answer is either a stage (UNKNOWN included: the model read no stage) or missing.
- The vote, the first row taking precedence over the others:

| Readers | Stage | Basis | Condition reason |
|---|---|---|---|
| a configured model's answer missing (one model configured or two; one missing or both) | UNKNOWN; never imputed from the rules or the other model | none | `STAGE_READER_NO_ANSWER`, plus `STAGE_READERS_DISAGREE` when the readers that answered differ |
| the rules alone (no model configured) | the rules' | the rules' | none |
| the rules and the only configured model, same stage | the rules' | the rules' | none |
| the rules and the only configured model, different stages | the rules' (a model alone never changes the stage) | the rules' | `STAGE_READERS_DISAGREE` |
| all three the same | that stage | `STAGE_VOTE_UNANIMOUS` | none |
| two of the three the same | UNKNOWN (two alike are not enough) | `STAGE_VOTE_MAJORITY` | `STAGE_READERS_DISAGREE` |
| all three different | UNKNOWN | `STAGE_VOTE_SPLIT` | `STAGE_READERS_DISAGREE` |

- `STAGE_READERS_DISAGREE` records the original disagreement. If the stage is still UNKNOWN, the reviewer reads it in the news. The code itself changes neither the condition's status nor the pair's result.
- A model not configured is not a reader: the vote has one reader fewer. Configuring only one model is a choice; the rules then decide and the model can only order review.

### A missing answer

- A configured model that fails gives a missing answer, as a missing input field becomes `MISSING`.
- A missing answer is never imputed. The stage is UNKNOWN with `STAGE_READER_NO_ANSWER` (and `STAGE_READERS_DISAGREE` when the readers that answered differ).
- UNKNOWN with the indicator means "an answer is missing", without it "the readers disagreed or read no stage". No stage is decided while the indicator is present.
- A model outage must not hand the stage back to the rules.
- Only the legal stage changes; status, combination matrix and identity are untouched. A failure never blocks the analysis.
- An analysis is retried before writing when the condition is raised (HIT or UNKNOWN); a NOT_HIT condition keeps the indicator but is not retried, its stage being one no reviewer acts on.

### News not read yet

- The public-data platform being unavailable does not hold a Case ([user, 2026-12-27](../decisions.md#sources-and-list-types)): it is analysed with the list data, the customer data and the attached texts the bank holds, and what was not obtained is read later into a newer revision.
- Attached news the platform did not read is news not read, which is neither a missing answer nor news without an event: its stage is UNKNOWN with `STAGE_NEWS_NOT_READ`, its digest is marked not read and names no person and no event, and its relevance stays undecided.
- Only stage, relevance and digest are missing. The condition's status and the identity decision are what they are when the news is read, so an outage never makes a NOT_HIT or a NO_MATCH.
- A page the platform could not be asked for is still being read, as one it is fetching.
- The wait is bounded once for an analysis. When it ends the news is tried a last time; if the platform still does not answer, a last revision says that the wait is over, and nothing reads the news until the Case is analysed again.
- A re-analysis during an outage takes a page it names again, by id or by URL, from the Case's latest input when it was read before: it is evidence the bank holds. A page not named again stays out.
- The conclusion, the explanation and the report say whether the news is still to be read or was given up, never that nothing was found.

### The second look

- One two-against-one case may decide: a second look is allowed only when both stage models answer with the same WANTED, INDICTED, DISMISSED, CONVICTED or ACQUITTED stage and the rules answer differently. The other kinds of disagreement and unanimous votes are untouched.
- The second look asks the language model factual questions, one per fact, on a passage of the text, and requires quotes for yes and no.
- The models' stage is proposed only if its fact is yes and the rules' fact is no, not stated or absent.
- The stage stands only if the final answer confirms the person and the event with a quote grounded in the text around it. This fixed rule, not the model's verdict, decides.
- Only a confirmed second look gives a stage, with basis and reason `STAGE_SECOND_LOOK_CONFIRMED`.
- The initial disagreement is always retained; an answered but unconfirmed second look leaves the vote in force and is shown as unconfirmed, not missing.
- A second look that fails to answer is a missing answer ([a missing answer](#a-missing-answer)).
- For several attached items, no second look runs if any first vote reads a stage or has a missing answer; conflicting confirmations or any missing reply leave the combined stage UNKNOWN.
- How the second look is asked: [three readers](../feature/watchlist-and-adverse-information.md#three-readers).

### Several news items

- Each attached news item is read as one text is read, and the items are then set side by side:

| Items | Stage | Basis | Condition reason |
|---|---|---|---|
| a configured model's answer missing in any item | UNKNOWN, whatever the other items read | none | `STAGE_READER_NO_ANSWER` |
| every item that reads a stage reads the same one (items reading no stage say nothing) | that stage | that of the last such item | none of its own |
| two items read different stages | UNKNOWN (no item is taken over another) | none | `STAGE_NEWS_ITEMS_DIFFER` |
| no item reads a stage | UNKNOWN | the last item's | none |

- Not even the latest item wins: an article of the indictment and a release of the judgment both describe their own date.
- `STAGE_READERS_DISAGREE` is carried when the readers of any item disagree.

## Using news content

- Every attached article is listed; a fact stated by one article is never generalised to "all reports".
- Rewording never swaps actor and object, instructor and instructed, payer and payee.
- The event date is not the publication date and not a later court date.
- Several reports of the same event (same party, event time and charge) are one event and one piece of evidence.

## Combination matrix

- One pair-level matrix combines the source condition with the identity decision, applied to Sanction, PEP/RCA and watchlist conditions alike:

| Source condition | Identity | Pair result |
|---|---|---|
| HIT | MATCH | HIT |
| HIT | NO_MATCH | NO_HIT |
| HIT | REVIEW / PROBABLE_MATCH | REVIEW |
| NOT_HIT | any | NOT_APPLICABLE |
| UNKNOWN | MATCH | REVIEW (HIGH) |
| UNKNOWN | REVIEW / PROBABLE_MATCH | REVIEW |
| UNKNOWN | NO_MATCH | NO_HIT |

- MATCH settles identity, not the source condition. If the condition is UNKNOWN, the reviewer still needs to settle it.
- A pair with an UNKNOWN condition carries `SOURCE_CONDITION_UNKNOWN`, whatever its result.
- A pair with several conditions takes the highest result (NOT_APPLICABLE < NO_HIT < REVIEW < HIT), so it is NOT_APPLICABLE only when every condition was decided NOT_HIT. Every pair has at least one condition ([flags and category](#flags-and-category)).
- The matrix is the same for every list type: an identity NO_MATCH on a HIT or UNKNOWN Sanction, PEP or RCA condition gives NO_HIT, as on adverse media (no blanket human review). MATCH with a HIT condition gives HIT for those list types too.
- A candidate Profile without Profile data is not evaluated: it is listed as not evaluated, and the Case result is NOT_EVALUATED. So is the Case result when a row of the candidate table could not be read ([revisions](case-and-explanation.md#revisions)).
- PROBABLE_MATCH is never exposed as the pair or Case result: the identity decision holds it, and the pair surfaces as REVIEW with high priority (normal when the attached news disagrees with the Profile), [leaning toward MATCH](#leaning-of-a-review) where its evidence is high enough.

### Review priority

- Sanction, PEP and RCA pairs use the combination matrix as any other list type does; nothing holds them for human review by their list type.
- A Sanction pair that stays in REVIEW (identity REVIEW or PROBABLE_MATCH) has review priority High whenever its Sanction condition is HIT or UNKNOWN; a NOT_HIT Sanction condition does not raise it.
- Only a pair in REVIEW has a review priority, the order of the review queue: HIGH first, then NORMAL, then LOW ([which pair takes which](../feature/pipeline-api-and-batch.md#explanation-contents)). For a person they are worded 高 (HIGH), 一般 (NORMAL) and 低 (LOW), the code beside the word (the words chosen by the Claude session, the user having left the choice to it, 2026-12-19).

### Leaning of a REVIEW

A pair whose result is REVIEW leans toward NO_MATCH, and carries `REVIEW_LEANS_NO_MATCH`, when all of these hold (user, 2026-12-16):

- the identity decision is REVIEW with [evidence against without support](identity-rules.md#evidence-against-without-support);
- at least one condition is HIT or UNKNOWN, and every such condition is adverse media.

A pair whose result is REVIEW leans toward MATCH, and carries `REVIEW_LEANS_MATCH`, when the information is high enough but no key determination concludes MATCH (user, 2026-12-21: 「如果提供的資訊足夠高，但沒有關鍵判定是MATCH，則為REVIEW(MATCH)」, the direction MATCH confirmed by the user), whatever the list type of the conditions HIT or UNKNOWN. "High enough" is read as (the Claude session's reading, 2026-12-21):

- the identity decision is PROBABLE_MATCH resting on a unique identifier or strong support: [stage 3](identity-rules.md#stage-3-table) row 2 (an agreeing unique identifier, the [equal registration or IMO number](identity-rules.md#direct-entity-identifier-match) that does not conclude included) or row 3 (a strong support combination); a PROBABLE_MATCH on row 4, a name, gender, nationality and birth date agreeing only at the available precision, is not enough (a common name and a birth year may be anyone's);
- and, against a person record, nothing of the [strong counter-evidence](identity-rules.md#strong-counter-evidence) that blocks every automatic MATCH stands beside it, whichever rule it would have blocked (one list for both: its listed codes, a death before the account opening, notes not read whole, attached news stating another birth date or gender, a source-quality downgrade, a native-name conflict, a model-read person, any conflict among the evidence); this holds for a subject screened as a legal person or sole proprietor against a person record too, a death date the deceased flag contradicts included (such a subject is not downgraded for it, so this bullet alone keeps its leaning away; the Claude session's reading, 2026-12-21);
- and, against a person record, the identification evidence is settled: a Profile holding a different national ID, with the customer's number written only elsewhere on it (the cancelled identification conflict of the [hard conflict gate](identity-rules.md#hard-conflict-gate)), contradicts itself and does not lean (the Claude session's reading, 2026-12-21). What is [not counter-evidence](identity-rules.md#strong-counter-evidence) for a MATCH is none for the leaning either, though a rule that concludes MATCH may ask for more;
- against an organisation or ship record, the pair does not contradict itself: no other identifier of another kind that differs (an equal IMO number beside differing registration numbers, or the reverse) and no second number of the same registry on either side, wherever on the subject the number is written (identification or tax field). Differing names and a differing Profile country do not stop it, as they never change what the identifiers decide ([direct entity identifier match](identity-rules.md#direct-entity-identifier-match)).
Its reaching every list type, its code, its label and the bullets below as they apply to it are the session's reading too: the adverse-media limit of the NO_MATCH leaning exists because a missed listed person costs the most, and a leaning toward MATCH hides no one. Any other PROBABLE_MATCH is a plain REVIEW, 待審核.

A MATCH whose condition is UNKNOWN is REVIEW without a leaning: the identity is concluded, and what is open is the condition, which no leaning speaks to (the Claude session's reading, 2026-12-21).

| Identity | Conditions HIT or UNKNOWN | Leaning |
|---|---|---|
| REVIEW, evidence against without support | adverse media only | toward NO_MATCH |
| REVIEW, evidence against without support | a Sanction, PEP, RCA or any other list type among them | none |
| REVIEW without the note | any | none |
| PROBABLE_MATCH on stage 3 row 2 or 3, no strong counter-evidence | any list type | toward MATCH |
| PROBABLE_MATCH on row 4, or beside strong counter-evidence | any | none |
| MATCH (REVIEW only through an UNKNOWN condition) | any | none |

- The leaning concludes nothing. The result stays REVIEW, its review priority and the Case result unchanged; a person still reviews the pair. Only its wording changes: [result labels](#result-labels).
- Only a REVIEW result leans: a pair whose conditions are all NOT_HIT (NOT_APPLICABLE) has none.
- A pair that leans is not a decided pair: it never counts in the decided rate.
- The rules give the leaning; the evidence score never does.
- A pair with nothing to compare has no leaning toward NO_MATCH: missing data is no evidence of a different person.
- A list type other than adverse media has no leaning toward NO_MATCH, because a missed listed person costs the most there. It becomes a NO_MATCH only by a concluding rule with a measured error rate.
- The two leanings never meet on one pair: the leaning toward NO_MATCH needs the identity decision REVIEW, the leaning toward MATCH PROBABLE_MATCH.
- Toward NO_MATCH it reads 不符合（待審核）（REVIEW）, its code among the reasons: 傾向不符合（REVIEW_LEANS_NO_MATCH）. Toward MATCH it reads 符合（待審核）（REVIEW）, its code 傾向符合（REVIEW_LEANS_MATCH）.

### Insufficient data of a REVIEW

A pair whose result is REVIEW carries `SUBJECT_KEY_DATA_MISSING`, 資料不足, when a natural person is compared with a Person record, the identity is not concluded (REVIEW or PROBABLE_MATCH), and at least one key field (birth date, identity document, gender or nationality) has a comparable value on the record and no usable value on the screened subject (user, 2026-12-22).

- It is neutral. A missing field says neither that the two are the same person nor that they are not: it changes neither the result, the leaning nor the review priority, and never leads to a NO_MATCH.
- The alert's summary names the missing fields, so the reviewer knows what to ask for.
- A field not filled in and a value that cannot be used (a placeholder, an unreadable date) count alike ([missing, ambiguous and real values](identity-rules.md#missing-ambiguous-and-real-values)).
- A field the record lacks too is not named, and alone gives no label: supplying it would leave nothing to compare it with (user, 2026-12-22). The comparison table still shows it.
- It stands beside a leaning where both hold (the Claude session's reading, 2026-12-22).
- A legal person, a [party type not read as a person's](identity-rules.md#the-screened-subject) (a sole proprietor) and a record that is no person's carry none: the ruling was given on natural persons.
- A pair that gains or loses it between revisions shows a change of its reasons.

### Result labels

- A pair or Case result is worded for a person as exactly one of three labels: 符合 (the system concludes the same party with the source condition holding), 不符合 (it concludes not: a different party, or a source condition that does not hold) and 待審核 (everything not concluded). No fourth word. A REVIEW that [leans toward NO_MATCH](#leaning-of-a-review) is worded 不符合（待審核）: still 待審核, the result REVIEW (user, 2026-12-18); one that leans toward MATCH is worded 符合（待審核） (user, 2026-12-21: 「…則為REVIEW(MATCH)」; the wording the Claude session's, after the user's 不符合（待審核）); how they are counted is below.
- A label is the system's result, not a disposition: a person confirms it.
- The machine values stay the result codes, and every wording keeps the code beside it.
- The label follows the matrix cell by cell:

| Source condition | Identity | Pair result | Label |
|---|---|---|---|
| HIT | MATCH | HIT | 符合 |
| HIT | NO_MATCH | NO_HIT | 不符合 |
| HIT | REVIEW | REVIEW | 待審核; 不符合（待審核） when it [leans](#leaning-of-a-review) |
| HIT | PROBABLE_MATCH | REVIEW | 待審核; 符合（待審核） when it [leans](#leaning-of-a-review) |
| UNKNOWN | MATCH | REVIEW | 待審核 |
| UNKNOWN | NO_MATCH | NO_HIT | 不符合 |
| UNKNOWN | REVIEW | REVIEW | 待審核; 不符合（待審核） when it [leans](#leaning-of-a-review) |
| UNKNOWN | PROBABLE_MATCH | REVIEW | 待審核; 符合（待審核） when it [leans](#leaning-of-a-review) |
| NOT_HIT | any | NOT_APPLICABLE | 不符合 |

- A Case result takes the label of the same result: HIT 符合, NO_HIT (a Case without candidates included) 不符合, REVIEW 待審核, NOT_EVALUATED (a partial analysis) 待審核, NOT_APPLICABLE 不符合.
- NO_HIT and NOT_APPLICABLE share 不符合; the code beside the label tells them apart: 不符合（NO_HIT）, 不符合（NOT_APPLICABLE）.
- Where results are counted, they are counted by label, each label once, in the order 符合, 待審核, 不符合; NO_HIT and NOT_APPLICABLE alerts count together under 不符合; a leaning REVIEW, either way, counts under 待審核.

## Disposition recommendation

- Two results are read separately: the identity decision answers "is this the same person?"; the disposition recommendation answers "what does Article 22 recommend selecting?".
- The system produces the identity decision and an advisory recommendation. Final disposition, reviewer actions and approvals happen outside the system and are not modelled.
- A NOT_ON_LIST recommendation does not prove a different person, and an ON_LIST presumption does not prove the same person. Neither may be derived from the other.
- The recommendation is made per pair, after the source conditions, from the identity comparison and the source conditions of that pair; it never changes either.
- Every recommendation is marked advisory, so machine-readable output states that it is for reference only.
- Article 22 covers message scanning (AML SWIFT/RTGS) and name screening of individuals, legal persons and groups. This system covers name screening only.

### Article 22 mapping

| Article 22 | System meaning |
|---|---|
| Individual initial check: name, nationality, DOB | NAME, NATIONALITY, DATE_OF_BIRTH groups; all three always compared |
| Legal person / group initial check: name and responsible person's name | non-person Profile: MATCH on an equal valid registration number of an organisation record ([direct entity identifier match](../feature/identity-adjudication.md#direct-entity-identifier-match)), PROBABLE_MATCH on any other equal number, otherwise REVIEW ([system overview](../feature/system-overview.md#excluded-for-phase-1)); never compared with a natural person's nationality and DOB |
| On list: every item the same | identity MATCH ([decision policy](../feature/identity-adjudication.md#decision-policy): direct identification match, direct name and birth match, or the guarded match weight), then the MATCH rows of the [default](#default) |
| On list: non-Taiwanese subject hits a foreign PEP and data is insufficient | rule ① |
| Not on list: every item different | identity NO_MATCH ([hard conflicts](../feature/identity-adjudication.md#hard-conflict-gate), or the guarded [match weight](../feature/identity-adjudication.md#calibration-weight) once it has a lower threshold), otherwise REVIEW |
| Not on list: adverse news unrelated to ML/TF/PF | rule ② |
| Cannot be determined | rule ③ |

- "Every item the same" and "every item different" keep their literal meaning: a missing value is neither the same nor different, and one differing field is not "every item different".

### Default

- "Remaining" conditions are those [②](#article-22-2-adverse-news-unrelated-to-mltfpf) does not set aside; when it sets one aside, `ART22_ADVERSE_UNRELATED` comes first in the reason codes.
- Identity NO_MATCH → NOT_ON_LIST, reason code `ART22_IDENTITY_NO_MATCH`.
- Identity MATCH with at least one remaining HIT condition → ON_LIST, reason code `ART22_IDENTITY_MATCH`.
- Identity MATCH and every remaining condition NOT_HIT (also when none remains, e.g. the only HIT was set aside by ②) → NOT_ON_LIST, reason code `ART22_NO_CONDITION_HIT`.
- Identity MATCH with no HIT and at least one remaining UNKNOWN condition → no recommendation, [③](#article-22-3-cannot-be-determined).
- A MATCH never takes ① and never gets `CONFIRM_NATIONALITY` or `ART22_RULING_20261014_MAY_APPLY`; its other pending verifications are as for any pair.
- A PROBABLE_MATCH or REVIEW pair that ① and ② do not resolve gets no recommendation (③).

### Article 22-1: foreign PEP presumption

- Preconditions, all required:
  - both the screened subject and the Profile are confirmed non-Taiwanese, using nationality-labelled fields only (nationality, citizenship); residence and allegation countries do not count;
  - the Profile has a PEP condition that is HIT or UNKNOWN, or an UNKNOWN condition whose category could not be mapped or is absent (`UNMAPPED_CATEGORY`) and might be PEP. An unmapped category does not count when the PEP flag is NO, and an undecided 黑名單 type (`BLACKLIST_TYPE_UNDECIDED`) never counts;
  - identity is REVIEW or PROBABLE_MATCH. ① is a presumption for insufficient data: a MATCH takes the [default](#default) rows instead.

| Subject \ Profile nationality | Taiwan | Non-Taiwan | Missing or ambiguous |
|---|---|---|---|
| Taiwan | not applicable | not applicable | not applicable |
| Non-Taiwan | not applicable | applicable | manual confirmation |
| Missing or ambiguous | not applicable | manual confirmation | manual confirmation |

- A side is non-Taiwanese only when every nationality-labelled value maps to a country code other than TW. A value that did not map to a country makes that side ambiguous, even next to a mapped value.
- Another party's nationality is never applied to the subject.
- When manual confirmation is required, `CONFIRM_NATIONALITY` is added to the pending verifications.
- Effect: ON_LIST, reason code `ART22_FOREIGN_PEP_PRESUMPTION`. The identity decision is unchanged.
- Nationality remains an alert prerequisite: the presumption comes from the rule, not from nationality as evidence.
- The procedure's exception, the same name but a clearly different background (e.g. a known migrant worker) returning to normal review, cannot be detected from source data; it is out of scope.

### Article 22-2: adverse news unrelated to ML/TF/PF

- The AML relevance of an ADVERSE_MEDIA condition is judged by the rule of [AML relevance of adverse news](#aml-relevance-of-adverse-news).
- UNRELATED sets aside that ADVERSE_MEDIA condition only, reason code `ART22_ADVERSE_UNRELATED`; not the whole alert.
- If every other condition is NOT_HIT, the recommendation is NOT_ON_LIST; PEP, Sanction or other conditions on the same Profile still apply.
- The relevance judgement says nothing about identity.

### Article 22-3: cannot be determined

- A REVIEW or PROBABLE_MATCH pair that no rule above resolves, or a MATCH pair with no HIT and an UNKNOWN condition, gets no recommendation, reason code `ART22_NOT_DETERMINED`.
- The explanation lists the verifications still pending, following the [verification](#verifications) triggers plus `CONFIRM_NATIONALITY` from ①, and never reports a pending verification as done.

### The 2026-10-14 ruling

- The bank ruled on 2026-10-14 that, outside Article 22 ①, an alert lacking a bilateral [direct identifier](glossary.md#terms) with a match likelihood below 65% is not on list. This system has no likelihood.
- A direct identifier counts only when the same identifier is present on both sides; a date of birth on one side and an identification on the other does not. The absence is recorded as `NO_BILATERAL_DIRECT_IDENTIFIER`.
- The ruling is flagged, not applied: a pair in row 6 of the identity's stage 3 table ([decision policy](../feature/identity-adjudication.md#decision-policy)) with `NO_BILATERAL_DIRECT_IDENTIFIER` and no other recommendation records `ART22_RULING_20261014_MAY_APPLY` and keeps no recommendation.

### Verifications

- Verifications are checks that confirm or weaken identity, plus the former-PEP influence assessment.
- The checks are performed outside the system; the explanation lists the triggered ones as pending and never invents a result.
- The results and search outcomes named below are the words a person uses to record such a check. The system emits none of them.

| Type | Triggered when | Results |
|---|---|---|
| `EMPLOYMENT_RELEVANCE` | PEP condition HIT or UNKNOWN | RELEVANT / NOT_RELEVANT / UNDETERMINED / NOT_APPLICABLE |
| `FORMER_PEP_INFLUENCE` | PEP condition HIT or UNKNOWN on a [former PEP](#former-pep)'s own Profile, or RCA condition HIT or UNKNOWN whose subcategory marks the PEP as former | risk-based assessment of remaining influence (認定標準 Articles 5 and 8); no fixed period |
| `REGION_RELEVANCE` | ADVERSE_MEDIA condition HIT or UNKNOWN | RELEVANT / NOT_RELEVANT / UNDETERMINED / NOT_APPLICABLE |
| `IDENTITY_CHECK` | PEP condition HIT, no RCA condition, Profile has no date of birth (a check against a published birth year or age) | CONSISTENT / INCONSISTENT / UNCONFIRMED / NOT_APPLICABLE |
| `JUDGMENT_PARTY_IDENTITY` | Person record with attached news, or with an ADVERSE_MEDIA condition HIT or UNKNOWN | ESTABLISHED / NOT_ESTABLISHED / UNCONFIRMED / NOT_MENTIONED / NOT_APPLICABLE |
| `OTHER` | any other check actually performed | VERIFIED / UNCONFIRMED / NOT_APPLICABLE |

- A check that is not triggered is not listed; an unmapped list type leaves the trigger open.
- A performed check is reported with method, date, source, findings, attribution, comparison and reasoning.
- Employment is compared for the same period; a past office against a current occupation with no same-period data is UNDETERMINED.
- Different employment or region is weak evidence and never alone a different person.
- Identity checks look up the Profile person only (name plus office), not spouse or relatives.
- Not finding information is normal: UNCONFIRMED, never NOT_MATCH.
- Judgment lookup is skipped (NOT_MENTIONED) only when every article clearly mentions no [delivered judgment](glossary.md#terms), with a quoted sentence naming the person exactly as the Profile does; a pronoun such as 「王姓男子」 does not qualify.
- The search outcome is recorded separately from the conclusion:

| Search outcome | Allowed conclusion |
|---|---|
| `RETRIEVED` | ESTABLISHED, NOT_ESTABLISHED or UNCONFIRMED |
| `NOT_FOUND` | UNCONFIRMED |
| `UNAVAILABLE` (network/system) | UNCONFIRMED |
| `PARSE_FAILED` | UNCONFIRMED |

- Without the full judgment text, the conclusion cannot be ESTABLISHED or NOT_ESTABLISHED.
- Masked public judgments with the same name are UNCONFIRMED; clearly contradictory party data can support a different person.
- Instance level and finality are recorded.
- Failed lookups are not retried automatically.
- Conclusions are not rewritten to fit a recommendation.

## Sources that may enter a Case

- Besides the Sanction / PEP list Profiles, the customer is matched against three external sources:
  - flow A: court judgments, collected on a schedule from the Judicial Yuan's open data and looked up by name;
  - flow B: news, read on demand when its URL is submitted, and kept. No news is collected on a schedule;
  - flow C: a grounding search, run on demand by its query, of which the platform keeps nothing.
- Each external source ends as source Profiles matched like a list Profile, so identity, source condition, scoring rule and explanation do not change per source.
- A judgment is not a web page: it is the court's own document, cited by the court's id. Its persons and firms enter a Case, are compared and raise a condition by the rules for a page's below.

### Judgments found by a lookup

- A judgment the [lookup](contexts-and-boundaries.md#terms) finds is taken into the Case without a page assessment: the [found-page gate](#the-found-page-gate) is for what a search engine returned from anywhere, and a judgment comes from the court alone, found by a name it states. (*briefing*, 2026-12-24, not a user ruling).
- A lookup is complete only when nothing could have been missed; otherwise the Case says why, and that no judgment found is not that none exists.
- What a lookup does not list says nothing of a judgment the Case holds. Each judgment held is asked for by its own id at every lookup, and leaves the Case's input only when the platform answers that it has no such document, whatever the lookup's completeness; one found, still waiting to be read or not answered for stays. Earlier revisions keep it (*briefing*, 2026-12-25, not a user ruling).
- An incomplete lookup does not hold a Case open (*briefing*, not a user ruling; [open](../plan/open-questions.md#target-architecture)).
- Persons of the same name left out because every value stated of them is far from the birth year are counted on the Case, not shown.
- A legal person is not looked up yet, and the Case says so.

### The domain allowlist

- New sources come only from a maintainer-managed domain allowlist.
- The rule is the kinds of source allowed and excluded; it lists no host. Which hosts are on the list is the maintainers' to set.
- Kinds allowed: company registry (MOEA), government sites (Judicial Yuan, FSC, Banking Bureau), mainstream media.
- Kinds excluded: forums, blogs, content farms, aggregators and wikis.
- A search engine is only an entry point: the cited URL must be on the allowlist, and so must the URL a found page ends at after its redirects; a page that leaves the list is not read into the Case.
- A search result's snippet is never evidence; neither is its title, and neither is read by a model.

### Attached URLs

- URLs attached to the Profile or Case, and a URL received for screening, are recorded as "attached" and are exempt from the allowlist, not from the checks against internal addresses.
- That exemption does not mean the full text was read or that the content supports identity.
- A newly found URL is never marked as attached.
- URL present, URL allowed and full text retrieved are recorded separately.
- The source URLs of every list Profile of the Case with an ADVERSE_MEDIA condition, a Profile the list search found included, are read with the URLs the Case names (user, 2026-12-27). Those of a Profile the list data alone excludes are [not fetched](#order-of-the-sources). One that breaks a URL rule is left out and refuses nothing, since the caller did not write it.
- A page read from a Profile's source URL is that Profile's attached news: its stage, digest and stated values are read as attached text's are. It is one alert, the Profile's: the people and firms on the page are not screened as candidates of their own, also when the Case names the same URL (*briefing*, 2026-12-27, not a user ruling).
- It is that news only when it is still the page asked for: after redirects its path and the parts of its query are those of the URL asked for, as written and in the same order: `a%2Fb` is not `a/b`, and a repeated part may name another article when turned round. The scheme, a leading `www.` or `m.` of the host, a trailing slash and the parts that only say how a link was shared (`utm_…`, `fbclid`, `gclid`) do not count; `ref` and `from` do, since a site may name its article by them. A home page is never an article. Anything else (a section, search, consent or login page, an article whose address was renamed) is `NOT_THE_ARTICLE`: no news, no evidence of identity or stage, and its people are not screened. Reason: a dead article often lands on the home page, whose namesake's birth date would exclude the Profile wrongly.
- A page that is the article but names no name of the Profile stays the Profile's news with its digest, and says nothing about the Profile: its stage is not read, no stated birth date, age or gender is taken, and its date is no evidence. Text the bank attached keeps the rule that an article naming nobody of the Profile is about him ([stage from attached news](../feature/watchlist-and-adverse-information.md#stage-from-attached-news)). Two Profiles with one URL are each read by their own names.
- An article already attached as text under the same URL stays the text, and is neither fetched nor counted again. No likeness of texts is judged, so an article attached as text without its URL, and read from the Profile's source URL too, is two items.
- A Profile whose page was not read is judged without it, and the Case says so as for a page it named by URL ([Case states](case-and-explanation.md#case-states)).
- A Factiva link opens only with a subscriber's login, so it is never fetched: the login page read as news would be wrong evidence. It is recorded as attached but unread (`DOCUMENT_NOT_READ`), whoever gave it. The same holds for a page that redirected there, and for one pinned by its id or stored before: it is used as no evidence.

### Page assessment

- Whether a page is worth reading is assessed first, from the page alone: is it finance-related negative content? The page need not be a news report; a forum thread counts.
- The scope of that assessment is wide, more than the [predicate offences](#aml-relevance-of-adverse-news) that weigh a condition: it decides what is worth reading, not what is a HIT.
- Then, in the bank, from what was extracted: is the person the customer? That is the identity decision, and it never leaves the bank.
- The page's category:

| Category | What the page is about |
|---|---|
| `CRIME` | financial crime and enforcement |
| `REGULATORY` | a regulator's penalty, warning or licence action |
| `CIVIL` | debt and other civil or financial trouble |
| `OTHER_CRIME` | violence or drugs |
| `SCAM_CLAIM` | a claim of illegal fund-raising or an investment scam with no official action |
| `PRODUCT_COMPLAINT` | a complaint about a financial product or firm |
| `NONE` | none of these |

- The assessment marks victims as organised only with `SCAM_CLAIM`.
- The tier belongs to one page's assessment: a fixed rule over that page's category, never the model's answer:

| Category | Tier |
|---|---|
| `CRIME`, `REGULATORY` | `KEY` |
| `SCAM_CLAIM`, organised | `KEY` |
| `SCAM_CLAIM`, not organised | `REFERENCE` |
| `CIVIL`, `OTHER_CRIME` | `REFERENCE` |
| `PRODUCT_COMPLAINT` | `COUNTED` |
| `NONE` | `NOT_NEGATIVE` |

- What a kind of content is worth: debt is not a crime, a weaker judgment but key reference information; violence and drug offences are reference information of low relevance; a complaint about a financial product or firm counts only as a statistic (many in a short time, of one type), and a single complaint or rant is of very low value and may be noise; none of these is key judgment material.
- On one page, a regulator's penalty, warning or licence action is key; a claim of illegal fund-raising or an investment scam with no official action is reference, and is key when its victims organise.
- Across several sources, not on one page: a claim of illegal fund-raising or an investment scam that several independent sources carry becomes key. This rule is over the claim as several sources carry it; it does not change any one page's tier.
- A page read in pieces takes the highest category any piece gave, in the order `CRIME`, `REGULATORY`, organised `SCAM_CLAIM`, `SCAM_CLAIM`, `CIVIL`, `OTHER_CRIME`, `PRODUCT_COMPLAINT`, `NONE`.
- The assessment names the page's parties, each a person, a firm or a product; `NONE` has none. A party whose name is blank or not written in the text is dropped.
- A firm party is a candidate of a legal-person subject ([firms on pages](#firms-on-pages)); person and product parties are shown only.
- A court judgment gets no page assessment.
- A missing answer for any part of the page leaves the page's assessment unanswered, with no category, tier or party: nothing partial, nothing imputed.
- For a natural-person subject the page assessment decides nothing: no identity decision, source condition, candidate or score reads it.
- For a legal-person subject its firm parties are candidates and its tier decides their condition; nothing else reads it.
- A received URL takes the same assessment, and is read in full whatever it says, with the assessment's outcome shown beside what was read: it was supplied on purpose, and a wrong assessment must not leave it unread.

### The found-page gate

- A page the grounding search found is read further into the Case only when assessed negative or not assessed; the others are recorded with their outcome, and nothing of them reaches the Case.
- A found page not read (refused, failed, gone, not settled in time, or never submitted for reading) gives the Case no evidence, and the Case says how many there were: a search with pages not read is not a search that found nothing.
- A found page whose final URL, after its redirects, is off the allowlist is recorded and not taken into the Case.
- A found page assessed `NOT_NEGATIVE` is recorded with that outcome and not taken into the Case.
- Every other found page read is taken into the Case: assessed negative, assessed without an answer, or not assessed, the missing assessment shown.
- Taking a page assessed without an answer, or not assessed, is the briefing session's choice (2026-12-08), not a user ruling: an unread adverse page is the costlier miss, and a missing answer stays explicitly missing.
- The gate decides only what the Case takes; the page itself is read in full whatever the assessment.

### Page persons as candidates

- A page that is a list Profile's [attached news](#attached-urls) gives no candidate of its own.
- Any other page's person is a candidate for a Case when one of its unmasked written forms is EXACT against one of the screened subject's names by the identity's own [name comparison](../feature/identity-adjudication.md#name-comparison). A PARTIAL name or the reading key alone is no candidate.
- A written form with a masking character (○ ◯) is not compared; a person with only masked forms is screened `PROFILE_MISSING` with `REDACTED_NAME` and is no candidate.
- A page naming several people gives one source Profile per person. Only those whose names match the subject become alerts of that Case; the others stay on the document.
- A person is never assigned the matched person's events: an event belongs to the persons the sentence makes its actor or object.
- Two mentions merge into one person only when an anonymised form links to exactly one full name; otherwise they stay apart.
- Reports of the same party, event time and charge are one event, whether they come from two pages, a page and a judgment, or a page and a list Profile's attached news. The event keeps every source; identity facts and the condition stated about it count once, at the most reliable source.
- Alerts on different namespaces for the same person stay separate alerts, linked by the shared event, so the Case alert count stays a count of Profiles.

### Firms on pages

- A firm named on a page is extracted and matched as a person is, from the page assessment's firm parties.
- Only a legal-person subject (customer or related party) is screened against firms. For a natural-person subject nothing changes: no firm is screened.
- Each firm party is compared with the subject's names by the [organisation name comparison](../feature/identity-adjudication.md#organisation-name-comparison).
- One firm is one alert a page: the parties that agree are one candidate, the party with the best agreement; parties that do not agree are not candidates.
- A page not assessed, or assessed without an answer, gives no firms; person and product parties are not screened.
- A firm's identity decision: [a firm named on a received page](../feature/identity-adjudication.md#a-firm-named-on-a-received-page); its condition: [a firm named on a received page](#a-firm-named-on-a-received-page).
