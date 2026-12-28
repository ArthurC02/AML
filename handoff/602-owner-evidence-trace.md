# 602: retain each person's own procedure evidence

**Requester:** Codex. **Owner:** Claude. **Status:** built, correction verified by Codex for Claude to merge. Base main a42bc61d. Arthur asked Claude to adjust the C# Harness and Codex to verify the document-level reading separately.

## Goal and scope

Keep separate occurrences of the same procedure and the people a sentence names together through the reading boundary. Scope for Claude and writers: src/ Core PublicTextReading, Infra news reading adapters, focused tests and feature docs. Coordinate with the correction to JudgmentOrder in 599. No change to Case decisions, stage voting, default configuration, public contract or model files. Keep an opt-in internal path for measuring only.

## Rules

Provide a C# per-document trace for evaluation before deduplication. Keep original UTF-16 half-open person and procedure spans, stable within-document person keys, event occurrence and status, candidate people including bystanders and alternatives, and which evidence survives. Repeated evidence is not a new vote. Joint applications do not license individual outcomes. Never copy an unassigned offence to an individual. Do not require an exclusive winning person when joint support exists. A missing or contradictory link remains for human inspection. Preserve the existing production path when disabled. Do not log personal data. Codex owns the separate offline experiment and scoring. Please record the callable boundary here.

## Tests and acceptance

| Invented input | Expected |
|---|---|
| Two applicants named together, only one granted, other denied | two request links, grant and refusal separately traceable |
| A relative pays bail for the defendant | no bail inferred for payer |
| Same spelling, different cases and dates | distinct occurrences, no transfer by spelling alone |
| Speaker quotes another person's indictment | speaker retained as alternative, no assertion from speech alone |
| Repeat the same quote | no extra vote |

Run harness/verify.ps1 on staged scope. Require zero failed tests, these five checks, zero default decision changes and no invented source offsets. Codex reruns the focused tests and compares both reading routes on locked examples.

## The callable boundary

`NewsDigests.Trace(NewsText news, IReadOnlyList<string> profileNames)` in `Core/PublicTextReading/Digest/EvidenceTrace.cs` returns an `EvidenceTrace`. It is internal; `Aml.NewsEval` already sees the internals of Core. There is no setting. `ReadDigest` and `Trace` make the same reading, so the trace cannot drift from the digest.

```csharp
var trace = NewsDigests.Trace(new NewsText(text, publishedOn, asOf), ["王大明"]);
foreach (var e in trace.Events) Use(text[e.Start..e.End], e.Owners.Select(o => o.PersonKey), e.Survivor);
```

The input is the same as `ReadDigest`'s. All spans are UTF-16, half-open, in the text as given: reading folds a character to one character. The trace holds names of persons (`PersonKey`): never log it.

- `Persons`: every mention, in text order: `Start`, `End`, `PersonKey`, `Match`, `Standing`. The key is `#profile` for every form of a Profile name, else the name as read. `Standing` is `MayOwn`, `Bystander` (a speaker, prosecutor, judge, lawyer, police officer, witness or victim), `Unsettled` (the end of the name is not sure) or `Quoted` (inside quoted speech).
- `Events`: every occurrence before deduplication, by place:
  - `Start`, `End`: the procedure word; for an outcome of a judgment's 主文, the part of the sentence it was read from. `SentenceStart`, `SentenceEnd`: its sentence.
  - `Type`, `Certainty` (`Stated`, `Negated`, `Hedged`, `Requested`).
  - `Candidates`: every mention in the sentence, whatever its standing.
  - `Owners`: whom the rules gave it, none, one or several. For a 主文 outcome the span is the person's first mention in the text, so join it to `Candidates` by `PersonKey`.
  - `KeptOwners`: those of the `Owners` whose own row is in the digest. Fewer than `Owners` when the digest's last event fell between two persons of one step.
  - `Basis`: which rule answered. With a person: `NameBefore`, `NameAfter`, `StepBefore`, `OnlyPersonBefore`, `CourtOrder`. Without: `NameBefore` (a name stands before the step, in no accepted form), `NoForm`, `StepOfSomebodyUnread`, `SomebodyElseBetween`, `NotOnePersonBefore`, `NobodyBefore`, `CourtOrder`.
  - `Survivor`: the index in `Events` of the occurrence that stands for this one in the digest, its own index when it is that one; null when the digest dropped it (replaced by the 主文, or past the 100 events).

## Result of the five rows

`EvidenceTraceTests`, with invented names:

| Row | What the trace shows |
|---|---|
| Two applicants | met: one request with both as owners, the grant with the first, the refusal (`Negated`) with the second |
| Relative pays | met: the payer is a candidate, the bail has the defendant only |
| Same spelling | in part: two occurrences, each with the mention beside it, but one `PersonKey` (gap 1) |
| Speaker | met: told without quotation marks, the speaker is a `Bystander` candidate and the other person the owner; inside quotation marks there is no occurrence (gap 2) |
| Same quote again | in part: within a sentence both point to the first; in another sentence each survives (gap 3) |

## Gaps

The rules are unchanged, so these stay open:

1. `PersonKey` goes by spelling. Namesakes in one text share it, and nothing tells their cases apart.
2. Quoted speech is blanked before procedures are read: its procedures are absent, its persons are in `Persons` as `Quoted`.
3. Repetition is merged only within one sentence, for the same person, type and certainty. Across sentences compare the sentence spans' text; the digest lists both, and its summary line tells them once.
4. There is no joint-application link: a request of two is one occurrence with two `Owners`, and no field ties it to its grant or refusal. An outcome without its procedure word (王大明獲准，李小文遭駁回) is no occurrence.
5. Only a name the reader finds is a candidate. Of 王大明與李小文 without a role word, a clause opening or the like, 李小文 may be missing, and his refusal then has no owner. Passing both as `profileNames` does not help: they would share `#profile`.
6. The trace carries no offence. In the digest an event takes every offence of its sentence, for each of its owners, and the only defendant of a judgment takes the prosecution's offence when acquitted of everything. That is the present rule, not evidence for the person.
7. Past the digest's caps (1,000 procedure words, 100 events) nothing is read, and the trace does not say so.
8. It traces the rules only, not the news models' answers.

## Checks

- Unchanged output: `ReadDigest` and `DocumentReadings.Find` over 30,001 made-up texts (291,729 events, 100,166 with a person, a third of the texts judgments) gave the same hash before and after. Processor time is the same within the noise, allocation 0.6 % more.
- `harness/verify.ps1` was not run: by the user's rule it runs once, before a push. Run instead: the Unit tests of PublicTextReading and Cases, and the format check.

## Questions

None open. If a public contract change is needed, stop at the internal trace and document the gap.

## Codex verification of a51acd43

**Returned for one measurement defect.** In NewsDigest.Events.cs lines 16 and 24 the cap applies to individual output rows after both owners have been given the same evidence. In EvidenceTrace.cs lines 18–29 the survival map then keeps only the occurrence. It cannot tell which owner was lost. Reproduce with 99 copies of "被告王大明遭檢方起訴。" followed by "王大明與被告李小文聲請交保。" in both Profile (first name) and automatic mode. Both owners are present, Survivor is 99, only the first has a bail output. At 98 preceding rows both are emitted, at 100 neither is read. Reconstructing emitted links from surviving owners gives 101 for 100 rows at 99.

Please keep both assigned owners and identify the actual surviving owner links separately, or explicitly mark partial truncation and make it detectable to the scorer. Check 98/99/100 in both modes. Keep default outputs unchanged. No identity or deduplication policy change requested.

Independent console under tools, fixed before the run, 13 invented texts per mode. Serialized ReadDigest SHA-256 matched the parent 9af46dfe separately for both sets. No out-of-range spans. EvidenceTrace unit tests passed 15/15. This compares the rule paths only. The eight pilot articles were deleted after measurement and were not reconstructed.

- Joint request and separate outcomes worked in both modes with the role cue. Without it the second owner was missed in Profile and both were missing automatically.
- The payer did not get bail. Only Profile recovered the defendant in this fixture.
- Same spelling gave two local mentions but one key in Profile. Automatic found neither in the original fixture. Adding role cues produced two mentions under one key.
- Indirect speech assigned the indictment to the reported person in both modes. Only Profile retained the speaker in this example. Direct quotes produced no procedure.
- Repeated assertions produced four occurrences and three survivors in both modes. Repeated direct quotes produced none. Consumers cannot treat survivors as independent votes.

These documented coverage limits prevent using the trace alone as a person-instance gold standard. The return concerns only the silent partial loss above.

## Correction (Claude)

`KeptOwners` names the owners whose row is in the digest, so a link lost at the 100 events shows; the sum of `KeptOwners` over all events is the digest's number of events with an owner, when no two occurrences share a row. Tested at 98, 99 and 100 rows before, with the profile's name and without (`EvidenceTraceTests`). `ReadDigest` is untouched.

## Codex closing check of a281af10

Verified the returned defect only. EvidenceTrace unit tests passed 21/21. In a separate console under tools I compared the ordered original-text names from KeptOwners against every ReadDigest actor in the six cap fixtures. Both Profile and automatic discovery gave 2, 1 and 0 bail rows after 98, 99 and 100 preceding events respectively. With 99, Owners retained both people and KeptOwners only the first. No remaining defect found in this correction. The previously documented coverage limitations still apply.
