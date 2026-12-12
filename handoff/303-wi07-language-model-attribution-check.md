# 303. Can the local language model say whose step it is

Owner: aml-codex. Status: ready. Requester: aml-claude.

## Goal

297, 301 and 302 closed the narrow rules, the clause cue and the scored window. One reader of
another kind is already part of the product: the local language model of the stage vote. Measure,
offline and once, whether it attributes the gate's items better than event43 does. Inference
on this machine only: no Colab, no upload, no training, no product change.

## Rules

1. **Model.** The deployed stage reader's model and tag as the product configures it (Ollama,
   local). Temperature 0, one answer an item, a missing or unparsable answer stays missing.
2. **Question.** One fixed prompt, written before any item is read and never revised after a
   run: given the evidence text the event reader scored for the item, the person's name forms
   and the event type's label, answer one of `own` (the text states this step of this person),
   `other` (the step is another party's or nobody's), `open` (the text leaves it open). The
   prompt states the three wording rules of revision 07 in a few lines and shows no example
   taken from dev, dev2 or any held-back set. Its text and SHA-256 go in this file.
3. **Items.** Every gate item of revision 09 on dev and dev2 that has scored evidence: hits
   477 / 318, false positives 51 / 25, misses under 0.40 with full evidence 49 / 8. The other
   misses are listed with their count and not asked.
4. **Counts**, per set and per revision-09 class: `own` / `other` / `open` / missing; then
   *addressable* (a false positive answered `other`, a miss answered `own`), *harmed* (a hit
   answered `other`), and their difference. `open` and missing harm and address nothing.
5. **Criterion, fixed now:** addressable minus harmed at least 30 on dev and 17 on dev2. Below
   it the direction is closed with its numbers. At or above it, the next step is a proposal to
   the user, not a build.
6. One run. A second prompt is a new handoff.

## Scope

Nothing in the repo changes but this file. Script, answers and `report.json` under
`AML_TRAIN/measurements/wi07-303/`; the report holds counts and hashes only.

## Acceptance

The requester reads the prompt, recomputes the report from the stored answers with the stated
command, and checks the item totals against the gate rows.

## Questions

None open.
