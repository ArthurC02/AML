# Case and explanation

What a Case is, how its analyses are kept, who may change it, and what its answer must carry to explain itself. The code starts at `CaseService` and `ExplanationBuilder`.
How it is built: [case lifecycle](../feature/cases/case-lifecycle.md); the points of the evidence score: [scoring rule](../feature/identity-adjudication/scoring-rule.md); terms: [glossary](glossary.md).

## What a Case is

- A Case is identified by its trigger event and its screened subject: raising a Case for the same trigger and subject again returns the existing Case.
- Each Case is judged on what its own request sends, independent of the subject's other Cases. The system does not look up, compare with, reuse the conclusion of or re-analyse them.
- The same customer recurs across Cases by design: the bank raises Cases on events (a Sanction or PEP list change, the customer changing their own data) and, for a customer judged MATCH, periodically as its means of tracking.
- Revisions and their comparison stay within one Case.

## What starts an analysis

- Every trigger is an event. A new revision comes from:
  - an analysis request: the Case's creation, an authorized re-analysis, a resume that asks again for what was not checked;
  - a judgment lookup or a grounding search of the Case;
  - the pages of the Case's own URLs that were still being read, or [news not read yet](legal-stage.md#news-not-read-yet), when it was created or re-analysed.
- The first completed lookup and the first completed search on a Case's input each make a revision, which records that the source was asked ([order of the sources](source-admission.md#order-of-the-sources)). A later one makes one only when it changes something: what it found, could not check or read, or found withdrawn.
- A re-analysis with identical inputs and policies makes a new revision.
- A watchlist or source Profile's addition, change, removal or correction, a change of customer or related-party data or of a policy version starts nothing by itself: the bank raises a new Case for such an event.
- A list update stores a new Profile version and never overwrites history. No existing Case changes; one that used an earlier Profile version keeps it.

## Revisions

- Case state is append-only: a re-analysis creates a new revision.
- A revision is written once, when its analysis has finished, so it is complete or incomplete; it has no execution status of its own. An analysis that fails stores no revision.
- Its Case result says which: `NOT_EVALUATED` exactly when the analysis is incomplete.
- An analysis is incomplete when a candidate was not seen: one without Profile data, one past the list search's limit, or a row of the candidate table that could not be read (too few cells, or a 編號 that is no number), whatever its other cells show. The unread rows are recorded by their line numbers in the case table.
- A complete analysis can still produce REVIEW.
- Each revision is kept together with the input files it was run on.
- The effective revision is the latest published result. A revision is published automatically when it is complete; an incomplete one never becomes the effective revision.
- A late result is kept in its own revision and can neither overwrite nor republish over a newer effective result.
- A re-analysis never writes a revision built from an input older than the latest stored one.
- The changes a revision lists are compared against the last effective revision, never an incomplete one.

## Case states

- Case status follows the latest analysis; no person moves a Case.

| Status | When |
|---|---|
| `OPEN` | created; no analysis accepted yet |
| `IN_REVIEW` | the published result contains at least one REVIEW or HIT pair, or lacks something else that `CLOSED` needs |
| `CLOSED` | the published result has no REVIEW or HIT pair, and every NO_HIT relies on a validated automatic rule of the hard conflict gate or on the match weight's guarded NO_MATCH (`FS_WEIGHT_NO_MATCH`) |

- A page not read does not keep a Case open (user ruling), neither one of the Case's own URLs (`pageUrls` and the [source URLs](source-admission.md#attached-urls) of its adverse-news Profiles) nor one the grounding search found: the pairs alone decide the status, and the conclusion, explanation and report say how many pages were not read. A page read later gives a new revision, which computes the status anew.
- Nor does an incomplete judgment lookup; the conclusion, explanation and report say what it did not check.
- A new analysis revision recomputes the status; an incomplete one leaves it as it was.
- Every change of status records the analysis revision it is based on.

## Lineage

- Every revision records its lineage, so that the analysis can be reproduced: each input file and Profile with its hash and version, each received page used, the analysis date, and the version of every policy, parameter set, model and format that ran. The list is `AnalysisLineage`.
- The lineage names only what ran.
- A Profile is recorded with the list version holding the same content, or the mark that it came from the Case's files only.
- For each page the news models read, it records the version that read it and whether that was the version in use at the analysis, was not, or could not be known.
- For each country with name statistics it records the statistics and the two numbers of the common-name guard in force, so that a decision made under other numbers can be told apart.
- The identity rules have no version of their own; the application's version identifies them.

## Who writes Case state

- Only the Case Context publishes Case state; the other Contexts return typed results.

## Identification, not disposition

- The system identifies; humans dispose. An identity MATCH is an identification, not a disposition.
- The system has no human workflow: no reviewer or approver roles, human decisions, approvals, final disposition, close or reopen.
- Human results in Golden Cases are labels for measurement, not behaviour.
- The Article 22 recommendation is advisory only; the final selection happens outside the system.

## Decision records

- An imported decision (an external or legacy decision read from the input files, earlier manual results in the input included) is kept as not independently verified, is never used as evidence and never becomes or looks like a system decision.
- A system decision is produced by a named policy version, identifies that version and its evidence, and never rewrites source attributes.

## The explanation

- Every system decision is explained: its evidence for each group, conflicts, unknown fields, its hard-conflict code or stage 3 row, its reason codes, the comparison table, and a summary restating recorded facts.

### What an alert's explanation holds

Per pair:

- why it is an alert: the alert's number, the screened subject (customer or related party, with the name), the Profile with its key and main name, the names the candidate table matched, whether the candidate table marks it RCA, the list categories, whether news is attached, and the source conditions, which say why the flags or the category were used;
- the [comparison table](#the-comparison-table);
- the relationships the bank data and the Profile name;
- the evidence, conflicts, unknown fields and reason codes;
- [what would change the decision](#what-would-change-the-decision);
- the source conditions, the Article 22 recommendation and the pending verifications;
- a [summary](#the-summary) in five parts: the screened subject's data, the Profile's data, agreements and differences, key evidence or gaps, conclusion;
- the [evidence score](#the-evidence-score).

### The comparison table

It has the nine fields of the bank's screening specification, in its order and wording: 中文姓名, 英文姓名, 國籍／所在地國家, 年齡（出生日期）, 性別, 證件號碼／統編, 地址, 職業／任職機構, 其他可識別身分資訊. Each row has the subject's value, the Profile's value, the comparison status, the differences by code and a reviewer note (such as how a stated age was reckoned).

- 中文姓名 includes aliases, former and maiden names; 英文姓名 romanizations and name order.
- 國籍／所在地國家: the status is the nationality comparison. The countries of the addresses follow as 所在地, and the note says whether they agree, which is never a conflict.
- 年齡（出生日期）: the birth date is what is compared. The age on the analysis date follows it, two ages when the date is known to the year.
- 證件號碼／統編: the identity document, or the registration or IMO number against an organization record. A legal person's tax number is shown masked; a natural person's is compared with nothing and not shown.
- 其他可識別身分資訊: reference numbers and other labelled identifiers, relatives, related companies and a legal person's senior managers. The status is that of the group that says the most; the first five related people of the Profile are named, the rest listed with the related parties.
- A name similarity score is shown only for names located in a single source field. A full score means the names are identical after normalization; a missing score does not mean the source has no name. It is never converted into a likelihood.

### The summary

- The summary only restates recorded facts; it adds none.
- Its conclusion and key-evidence parts say each decision in words first and keep the code after it in brackets.
- Reason codes, Article 22 codes and pending verifications take their name from the code catalog.
- Nothing is left out or dropped to shorten the response: the Profile-data part names every reason code of every source condition, HIT or not.
- The sources are listed, each with its reference (`S1`, `S2`, …), id, name, URL, retrieval date, and where it was used; the Profile-data part cites them as `[S1]`.

### What would change the decision

- The explanation says what would change the identity decision: the stage 3 row, decision and code an identification of the same type and issuing country, or a full birth date, would give if it were comparable and agreed or conflicted.
- It names the row, the identity decision and the code only, never an external result.
- It is empty for non-Person records, a pair with a hard conflict, stage 3 rows 1 and 2, and a Profile whose birth dates are scattered.

### Codes

- Every code a decision or an explanation emits is in the code catalog, with its meaning and the section that defines it. A code without a catalog entry is a bug.

## The evidence score

- **Decides nothing** (user ruling). Identity and the source condition are concluded by the explicit rules only. The score is the complete account of the evidence: it concludes, holds and ranks no pair, and has no bands, no thresholds and no "would be MATCH by score". A ranking of pairs by the score, made to judge how well the points describe the evidence, decides nothing either.
- It is points, never a probability and never shown as a percentage.
- Each alert's explanation carries it beside the rules' decision and reason codes. It is built from the same identity result and source conditions the decision used, never from a second reading, and changes no decision, reason code or summary sentence.
- The contract's description of the score says that its points are proposed, not approved, and that the rules decide. An approval of the points would let no point decide anything.
- **Complete.** Every evidence group the pair has is a row, also one the deciding rule did not need; a group missing on a side is a row at 0 points with its status. Every source condition of the alert has its score.
- What the rules did that the points do not show is listed by code beside the points: the rule that concluded the pair, and the vetoes, caps and holds that bear on it, so that a reader never takes a large sum for a conclusion the rules did not reach, nor a small one beside a MATCH for a doubt.
- **Vetoes stay outside the sum.** A veto's own group is a row at 0 points; the veto is listed by its code.
- **Deterministic.** The same inputs under the same scoring-policy version give the same rows and the same sums.
- **A sum of rule items.** Each score is the sum of its rows; each row names its evidence group or condition, its source, the points and, where the points are given, a code in the code catalog. A row with points and no catalog code is a bug.
- **No model decides.** No model output is the decision, a score or an item as such; there is no match probability. A model appears only upstream, as an extractor of fields and facts from text; its missing answer stays missing.
- **Two questions, two scores.** Identity and source condition are scored separately; no point of one is added to the other.
- **Missing is not evidence against.** A value missing on either side scores 0.

## The news digest

- Each alert with attached news carries a digest of it in its explanation: the people and legal events the news names, and a summary in fixed sentence patterns. Each of several news items has its own digest, citing its own source.
- A digest restates the news and decides nothing: no condition, stage, relevance, identity or disposition reads it.
- A person a digest names has a part (suspect, victim, witness, official) only where a word written just before the name says so; without such a word the person has none: nobody is a suspect by default.
- The report line and every event line of the summary cite the news source `[S#]`. Every phrase is a slot of a cited sentence; nothing is reworded, and nothing is added but a fixed note of what the step does not tell: a request is no ruling, a ruling is not its execution, and an arrest or detention is said to be carried out only where the sentence says so of that person; where it says nothing, the reviewer is told to check the article.
- A digest may carry sentences of the article a language model pointed at for how, where or when the deed was done. They are no answers: each is shown as the article's own sentence, marked as the model's pointer, beside what the rules read, and said of nobody.
- An article that was not read is told apart from one in which nothing was found.
- An event that two or more different reports tell (one article under two alerts is one report) is listed once for the Case, with every report that tells it, the most reliable source first; the alerts it names are linked by it and stay decided apart.
- Two reports tell the same event where one is a reprint of the other (below), or where all of these are written in both. A wrong join is worse than a missed one (user ruling):
  - the party: an unmasked name of the matched person, equal as an EXACT name;
  - the type of event, and whether it is stated or only applied for; a denied or uncertain event is never shared;
  - the date, equal and at least to the month: a month is not the same as a day in it, and an event with no date or a year alone is never shared, nor marked as perhaps the same;
  - the same risk categories of the charges in the event's sentence, all of them, or the same offence words where they have none; an event with no charge is never shared.
- They are not told the same where their agencies differ, or where the sentence names another party too, since the charge in it may be that party's. A name the reader does not know as a person can still stand there, so the charge is told as the sentence's, never as the party's own.
- A reprint is known by its sentence: the sentence that tells the event of the person is the same in both, letter for letter without its dateline, spaces and marks, names the person and has at least 20 letters. It needs no date or charge. The report says that it is a reprint and no second account.
- Judgments repeat set phrases and are never told as reprints. Two judgments are two court cases: they are never told as one event, not even of one day and charge.
- A digest's citation and summary are made [in the bank](contexts-and-boundaries.md#list-data-that-leaves-with-a-case).
