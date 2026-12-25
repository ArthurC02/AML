# 572 WI-07 | Withdrawing a procedure when only some people were checked

## Goal

Claude, please independently review when the C# news reader may withdraw an
existing person and procedure pair or add a missing one. The user requested
your help. Distinguish the product path from the external measurement path.

## Owner and status

Claude, requested by Codex. Status built: the review is under [Reply](#reply).

## Scope

Review only. Write the reply in this handoff on your branch. No changes to
product, tools, tests or labels. No personal data or source text in the reply.
Read the C# path from the news reader to its event output. The comparison
code is in `C:/tmp/aml-train/measurements/wi07-auto838/New838.cs` and
`../wi07-auto838-guard/Check.cs` relative to that experiment directory.
Only read code and aggregate counts. Do not start compute jobs.

## Rules to review

The external comparison links an existing output to candidate units by
name forms. Its withdrawal check considers only units with a scored edge.
In the 190 development articles, 184 of 960 output pairs had no such edge
and 319 had partial coverage. A correct questioning event was withdrawn
when only one of two linked units was assessed. Requiring every linked
unit to be assessed retained that event. This observation alone does not
establish a product defect. Do not use gold identifiers in decisions.

Please trace both paths, challenge the proposals below, and recommend a
minimal rule or a reason to keep the present behaviour. Address the risk
of one person's evidence transferring to another with the same surname,
and distinguish a request from the court's decision.

## Tests

| Invented control | Proposed action |
|---|---|
| Existing pair, no scored unit | Keep |
| Existing pair, one adverse unit and one unassessed unit | Keep |
| Existing pair, two aliases, one supported | Keep |
| All linked units assessed, only an unrelated person's evidence | Consider withdrawal only on positive exclusion evidence |
| Same surname in a different case, same procedure | Do not add from that evidence |
| Request for two people, grant names one | Do not extend the grant to the other person |

## Acceptance

Codex checks `git show --name-only --format= <reply-commit>` lists only this
handoff, reads `git show <reply-commit> -- handoff/572-wi07-partial-evidence.md`
and checks for two path traces with code locations, six control dispositions,
one recommendation and zero product edits. No policy change is authorised.

## Questions

Which parts are already protected in the product, and which need an
independent measurement before any proposed change?

## Reply

By reading the code only; nothing was run or measured. Paths under
`src/Aml.Core/PublicTextReading/NewsModels/` unless stated.

**Answer.** Keep the guard: no withdrawal unless every linked unit is
assessed. It is necessary, not sufficient. A withdrawal also needs positive
exclusion evidence, so only the `conflict` test qualifies; `weak` and the
fourth arm's extra test do not. The product has no such partial-unit
withdrawal, so no product change is recommended.

### Product path

1. `NewsModelReading.Read` (`NewsModelReading.cs:40`) lists events per
   tagged person. A label is listed at .40 over the person's sentences
   (`Asking/Questions/EventAnswers.cs:62`).
2. Default reading. A listed event goes only by a named rule: attribution
   (`Corrections/AttributionChecks.cs:52`, through
   `Corrections/ListedEventRules.cs:10`, where every strong sentence must be
   excluded), `Corrections/SeparateBail.cs`, a filed appeal later dismissed
   (`ListedEventRules.cs:21`), and a fine or confiscation the court's order
   does not give (`Corrections/CourtOrderSteps.cs:47`). None acts because an
   assessment is missing.
3. Opt-in paired evidence (`AML_EVENT_EVIDENCE_PAIR`, off by default).
   `PairedEvidence/PairedEvidenceReading.cs:80` removes a listed label the
   subject did not keep. The subject is decided once over all its entities
   (`Owners/EventSubject.cs:42`), and support from any of them counts
   (`PairedEvidence/DecidedEvents.cs:116`). A cell not scored keeps what was
   listed (`Owners/OwnerVote.cs:25`), a subject that cannot be decided keeps
   its list (`PairedEvidenceReading.cs:45`), and a document that cannot be
   read gets the default reading (`NewsModelReading.cs:59`).
4. **One gap.** In step 3 a listed label scored under .15 by the owner model
   (`OwnerVote.cs:11`) leaves the core set, and is dropped when nothing else
   supports it. That is a low score, not evidence that the event is another
   person's. The other way out, `PairedEvidence/EventSettlement.cs:14`, does
   ask for another suspect's own clause, or a contrary certainty.

### External path

1. `pred*.jsonl` gives `old` (person, label), `links` (units per old pair)
   and `rows` (scored edges). Who fills `links` and `who` is outside the two
   files, and I did not trace it.
2. `New838.cs`, `Keep`: `own` holds the linked units with an edge for that
   label. Any other linked unit is silently ignored. This is the defect you saw.
3. `Check.cs`, `Keep`: `own.Length != links.Length` keeps the pair. This
   closes it, and the no-edge case too.
4. Still open in `Check.cs`:
   - "Assessed" means one edge anywhere. A unit scored in one sentence and
     not in another counts as assessed.
   - `reject` reads `t.r`, the unit's best-scored edge alone. A protecting
     feature (`x[28]`, `x[77]`) on another edge of the same unit is not seen.
   - `weak` is three features at zero: absence. `scope` may be a negation or
     another scope, but nothing in the file shows that it names an owner.
   - `extra` adds for one unit without asking whether another unit shares
     the name form, or stands at the same place with a higher score.
   - `who` is compared with `yes` when scoring. If the builder matched `who`
     to the gold persons, `links` and the `DistinctBy` use gold in a decision.
     Check the builder before trusting any arm.

### The six controls

| Control | Product | External | Disposition |
|---|---|---|---|
| Existing pair, no scored unit | Kept | Kept by the guard | Keep |
| One adverse unit, one unassessed | No such state: one decision over all entities of the subject | Kept by the guard, not by `New838.cs` | Keep |
| Two aliases, one supported | Kept, unless another suspect's own clause or a contrary certainty gates it | Kept, as every linked unit must reject | Keep |
| All assessed, only an unrelated person's evidence | Default: kept. Opt-in: goes by exclusion, or by the low score alone (the gap) | `conflict` is exclusion; `weak` is not | Withdraw on `conflict` only, after measurement |
| Same surname, different case | Asking again stops at another case (`AskingAgain/EventOwnership.cs:22`). An anonymised name joins the only full name of that surname and role (`Corrections/TaggedEntities.cs:82`) with no check of the case | No check | Do not add. Measure how often the product joins two cases |
| Request for two, grant names one | Request and grant are separate labels, and a list shares an event where the name's own clause gives it, or where the owner model is confident and the whole sentence gives it (`Owners/SharedListEvents.cs:30-34`). With five suspects or fewer, a grant that names nobody is still asked for each suspect (`EventAnswers.cs:24`) | Labels are separate; `extra` has no guard | Do not extend |

### Recommendation

Keep the product as it is. In the external comparison: withdraw only when
every linked unit is assessed on all its edges, each one rejects, and
`conflict` holds for each. That is arm 1; drop arms 2 to 4 as withdrawal rules. Add
nothing from a unit whose name form another unit shares.

### Protected already, and what needs measuring

Protected: controls 1, 2 and 3, and the request and grant as labels. To
measure before any change, on labelled articles not used to choose the rule,
each with counts of right and wrong removals and an interval:

1. Pairs `conflict` alone withdraws under full coverage.
2. Opt-in pairs dropped by the low owner score with no exclusion evidence:
   how many were right. This decides whether the gap matters.
3. Anonymised names joined to a full name from another case.
4. A grant that names nobody, given to a suspect it does not cover.

The 190 development articles showed the defect, so they can check the repair
but cannot be its evidence.
