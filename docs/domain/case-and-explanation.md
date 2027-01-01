# Case and explanation

What a Case is, how its analyses are kept, who may change it, and what its answer must carry to explain itself, one statement a line or a table row. This is their home: the other documents link here instead of restating a rule of the Case, its revisions or its explanation. How a Case is stored, served and run is in the [pipeline, API and batch](../feature/pipeline-api-and-batch.md) specification, how the evidence score's points are set in the [scoring rule](../feature/scoring-rule.md); the terms are in the [glossary](glossary.md).

## What a Case is

- A Case is identified by its trigger event and its screened subject: raising a Case for the same trigger and subject again returns the existing Case.
- Each Case is judged as a new Case, independent of the subject's earlier Cases ([decisions: application, persistence and batch](../decisions.md#application-persistence-and-batch)).
- The system does not look up, compare with, reuse the conclusion of or re-analyse a subject's other Cases.
- A Case is judged on what its own request sends.
- The same customer recurs across Cases by design: the bank raises Cases on events (a Sanction or PEP list change, the customer changing their own data) and, for a customer judged MATCH, periodically as its means of tracking.
- Revisions and their comparison stay within one Case.

## What starts an analysis

- Every trigger is an event.
- A new revision of a Case comes from an analysis request (the Case's creation, an authorized re-analysis, a resume that asks again for what was not checked), from a judgment lookup or a grounding search of the Case, or from the pages of the Case's own URLs that were still being read, or [news not read yet](screening-and-sources.md#news-not-read-yet), when it was created or re-analysed.
- The first completed lookup and the first completed search on a Case's input each make a revision, which records that the source was asked ([order of the sources](screening-and-sources.md#order-of-the-sources)). A later one makes one only when it changes something: what it found, could not check or read, or found withdrawn.
- A re-analysis with identical inputs and policies makes a new revision.
- A watchlist or source Profile's addition, change, removal or correction, a change of customer or related-party data or of a policy version starts nothing by itself.
- The bank raises a new Case for such an event.
- A list update stores a new Profile version and never overwrites history; no existing Case changes.
- A Case that used an earlier Profile version keeps it.

## Revisions

- Case state is append-only: a re-analysis creates a new revision.
- A revision is written once, when its analysis has finished, so it is complete or incomplete; it has no execution status of its own.
- A revision's Case result says which: `NOT_EVALUATED` exactly when the analysis is incomplete.
- An analysis is incomplete when a candidate was not seen: one without Profile data, one past the list search's limit, or a row of the candidate table that could not be read (too few cells, or a 編號 that is no number), whatever its other cells show (user, 2026-12-23). The unread rows are recorded by their line numbers in the case table.
- An analysis that fails stores no revision.
- A complete analysis can still produce REVIEW.
- Each revision is kept together with the input files it was run on.
- The effective revision is the latest published result.
- A revision is published automatically when it is complete; an incomplete one never becomes the effective revision.
- A late result is kept in its own revision and can neither overwrite nor republish over a newer effective result.
- A re-analysis never writes a revision built from an input older than the latest stored one.
- The changes a revision lists are compared against the last effective revision, never an incomplete one.

## Case states

- Case status follows the latest analysis; no person moves a Case ([decisions: identity and identification](../decisions.md#identity-and-identification)).

| Status | When |
|---|---|
| `OPEN` | created; no analysis accepted yet |
| `IN_REVIEW` | the published result contains at least one REVIEW or HIT pair, or lacks something else that `CLOSED` needs |
| `CLOSED` | the published result has no REVIEW or HIT pair, and every NO_HIT relies on a validated automatic rule of the hard conflict gate or on the match weight's guarded NO_MATCH (`FS_WEIGHT_NO_MATCH`) |

- A page not read does not keep a Case open ([user, 2026-12-27](../decisions.md#sources-and-list-types)), neither one of the Case's own URLs (`pageUrls` and the [source URLs](screening-and-sources.md#attached-urls) of its adverse-news Profiles) nor one the grounding search found: the pairs alone decide the status, and the conclusion, explanation and report say how many pages were not read. A page read later gives a new revision, which computes the status anew ([the found-page gate](screening-and-sources.md#the-found-page-gate)). Nor does an incomplete judgment lookup (*briefing*), and they say what it did not check ([judgments found by a lookup](screening-and-sources.md#judgments-found-by-a-lookup)).
- A new analysis revision recomputes the status; an incomplete one leaves it as it was.
- Every change of status records the analysis revision it is based on.

## Lineage

- Every revision records its [lineage](glossary.md#terms), so that the analysis can be reproduced.
- The lineage names only what ran.
- It records every input file with its hash.
- It records every Profile the analysis used, with the list version holding the same content or the mark that it came from the Case's files only, and its content hash.
- It records the versions of the source policy, the code catalog, the stored format and the application.
- It records the analysis date the time-dependent rules ran on.
- It records the news model version when the news models read an article.
- It records each received page used, with its URL, fetch time, body hash and text hash.
- It records, for each page the news models read, the version that read it and whether that was the version in use at the analysis, was not, or could not be known ([which news model read a page](../feature/external-sources.md#which-news-model-read-a-page)).
- It records, for each country with name statistics, the statistics and the two numbers of the common-name guard in force, so that a decision made under other numbers can be told apart.
- It records the version of the match weight's parameter set in force.
- It records the scoring policy version the explanation's evidence score was built with.
- The identity rules have no version of their own; the application's version identifies them.

## Who writes Case state

- Only the Case Context publishes Case state.
- The other Contexts return typed results.

## Identification, not disposition

- The system identifies; humans dispose ([decisions: identity and identification](../decisions.md#identity-and-identification)).
- An identity MATCH is an identification, not a disposition.
- The system has no human workflow: no reviewer or approver roles, human decisions, approvals, final disposition, close or reopen.
- Human results in Golden Cases are labels for measurement, not behaviour.
- The Article 22 recommendation is advisory only; the final selection happens outside the system.

## Decision records

- An imported decision (an external or legacy decision read from the input files, earlier manual results in the input included) is kept as not independently verified, and is never used as evidence.
- Imported decisions never masquerade as system output: they never become system decisions.
- A system decision is produced by a named policy version.
- System decisions never rewrite source attributes.
- Every system decision identifies its policy version and evidence.

## The explanation

- Every system decision is explained: its evidence, the comparison table, its reason codes and a summary restating recorded facts.
- Every decision records its evidence per group, its hard-conflict code or stage 3 row, and its reason codes.
- The alert explanation restates a decision as its supporting evidence, conflicts, unknown fields, hard conflict and stage 3 row, and reason codes.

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

The nine fields of the bank's screening specification, in its order and wording:

| Field | What it shows |
|---|---|
| 中文姓名 | with aliases, former and maiden names |
| 英文姓名 | romanizations and name order |
| 國籍／所在地國家 | the status is the nationality comparison; the countries of the addresses follow as 所在地, and the note says whether they agree, which is never a conflict |
| 年齡（出生日期） | the birth date is what is compared; the age on the analysis date follows it, two ages when the date is known to the year |
| 性別 | the gender |
| 證件號碼／統編 | the identity document, or the registration or IMO number against an organization record; a legal person's tax number is shown masked, a natural person's is compared with nothing and not shown |
| 地址 | the address |
| 職業／任職機構 | the occupation and employer |
| 其他可識別身分資訊 | reference numbers and other labelled identifiers, relatives, related companies and a legal person's senior managers; the status is that of the group that says the most, and the first five related people of the Profile are named, the rest listed with the related parties |

- Each row has the subject's value, the Profile's value, the comparison status, the differences by code and a reviewer note (such as how a stated age was reckoned).
- A name similarity score is shown only for names located in a single source field.
- A full name similarity score means the names are identical after normalization; a missing score does not mean the source has no name.
- A name similarity score is never converted into a likelihood.

### The summary

- The summary only restates recorded facts; it adds none.
- Its conclusion and key-evidence parts say each decision in words first and keep the code after it in brackets.
- Reason codes, Article 22 codes and pending verifications take their name from the code catalog.
- Nothing is left out: the Profile-data part names every reason code of every source condition, HIT or not.
- The sources are listed, each with its reference (`S1`, `S2`, …), id, name, URL, retrieval date, and where it was used; the Profile-data part cites them as `[S1]`.
- Nothing is dropped to shorten the response.

### What would change the decision

- The explanation says what would change the identity decision: the stage 3 row, decision and code an identification of the same type and issuing country, or a full birth date, would give if it were comparable and agreed or conflicted.
- It names the row, the identity decision and the code only, never an external result.
- It is empty for non-Person records, a pair with a hard conflict, stage 3 rows 1 and 2, and a Profile whose birth dates are scattered.

### Codes

- Every code a decision or an explanation emits is in the code catalog, with its meaning and the section that defines it.
- A code without a catalog entry is a bug.

## The evidence score

- The rules evaluate whether the answer is correct; the score is the complete account of the evidence ([decisions: identity and identification](../decisions.md#identity-and-identification)).
- Identity and the source condition are concluded by the explicit rules only.
- **Decides nothing.** The score decides nothing and orders nothing: it concludes, holds and ranks no pair, and has no bands, no thresholds and no "would be MATCH by score".
- A ranking of pairs by the score, made to judge how well the points describe the evidence, decides nothing either.
- The score is points, never a probability and never shown as a percentage.
- Each alert's explanation carries the score beside the rules' decision and reason codes.
- It is built from the same identity result and source conditions the decision used, never from a second reading.
- It changes no decision, reason code or summary sentence: the alert's conclusion sentence, decision and reason codes are the rules'.
- The contract's description of the score says that its points are proposed, not approved, and that the rules decide.
- An approval of the points would let no point decide anything.
- **Complete.** An item of evidence the deciding rule did not need still appears with its points.
- **Complete.** Every evidence group the pair has is a row; a group missing on a side is a row at 0 points with its status, never left out.
- **Complete.** Every source condition of the alert has its score.
- What the rules did that the points do not show is listed by code beside the points: the rule that concluded the pair, and the vetoes, caps and holds that bear on it, so a reader never takes a large sum for a conclusion the rules did not reach, nor a small one beside a MATCH for a doubt.
- **Deterministic.** The same inputs under the same scoring-policy version give the same rows and the same sums.
- **A sum of rule items.** Each score is the sum of its rows; each row names its evidence group or condition, its source, the points and, where the points are given, a code in the code catalog.
- A row with points and no catalog code is a bug.
- **No model decides.** No model output is the decision, a score or an item as such; there is no match probability.
- A model appears only upstream, as an extractor of fields and facts from text.
- A missing model answer stays missing.
- **Two questions, two scores.** Identity and source condition are scored separately; no point of one is added to the other.
- **Vetoes stay outside the sum.** A veto's own group is a row at 0 points; the veto is listed by its code.
- **Missing is not evidence against.** A value missing on either side scores 0.

## The news digest

- Each alert with attached news carries a digest of it in its explanation: the people and legal events the news names, and a summary in fixed sentence patterns.
- With several news items, each item has its own digest, citing its own source.
- A digest restates the news and decides nothing: no condition, stage, relevance, identity or disposition reads it.
- A person a digest names has a part (suspect, victim, witness, official) only where a word written just before the name says so; without such a word the person has none: nobody is a suspect by default.
- The report line and every event line of a digest's summary cite the news source `[S#]`.
- Every phrase of a digest's summary is a slot of a cited sentence; nothing is reworded, and nothing is added but a fixed note of what the step does not tell: a request is no ruling, and a stated arrest or detention does not tell whether it was carried out.
- A digest may carry sentences of the article a language model pointed at for how, where or when the deed was done. They are no answers: each is shown as the article's own sentence, marked as the model's pointer, beside what the rules read, for the reviewer to read, and said of nobody. In the digest, an article that was not read is told apart from one in which nothing was found.
- An event that two or more different reports tell (one article under two alerts is one report) is listed once for the Case, with every report that tells it, the most reliable source first ([the rule](screening-and-sources.md#page-persons-as-candidates)); the alerts it names are linked by it and stay decided apart.
- Two reports tell the same event where one is a reprint of the other (below), or where all of these are written in both (Claude's reading of "same party, event time and charge", 2026-12-29):
  - the party: an unmasked name of the matched person, equal as an EXACT name;
  - the type of event, and whether it is stated or only applied for; a denied or uncertain event is never shared;
  - the date, equal and at least to the month: a month is not the same as a day in it, and an event with no date or a year alone is never shared, nor marked as perhaps the same (user, 2026-12-30: a wrong join is worse than a missed one);
  - the same risk categories of the charges in the event's sentence, all of them, or the same offence words where they have none; an event with no charge is never shared.
- They are not told the same where their agencies differ, or where the sentence names another party too, since the charge in it may be that party's. A name the reader does not know as a person can still stand there, so the charge is told as the sentence's, never as the party's own.
- A reprint is known by its sentence (user, 2026-12-29: reprints of one article are joined while the Case is processed): the sentence that tells the event of the person is the same in both, letter for letter without its dateline, spaces and marks, names the person and has at least 20 letters. It needs no date or charge, since the sentence is the same. The report says that it is a reprint and no second account. Judgments repeat set phrases and are never told as reprints. Two judgments are two court cases: they are never told as one event, not even of one day and charge.
- Where a digest's citation and summary are made: [contexts and boundaries](contexts-and-boundaries.md#list-data-that-leaves-with-a-case).
