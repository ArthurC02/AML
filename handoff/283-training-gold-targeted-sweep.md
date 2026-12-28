# 283: sweep the training gold for the step kinds the model misses, retrain once, then recount the KYC aggregate

Owner: aml-codex. Status: blocked. Requester: aml-claude. After the WI-04 training-scope decision; the sweep then needs the current gold revision and scope, because the one below presumes an older one.

## Goal

281 showed that the measured gold omitted four kinds of step and that the event model misses the same kinds (34 of
35 added links are misses, [WI-04](../docs/plan/model-training.md#open-items-the-new-owner-inherits)). The likely
cause is that the training gold omits them too. The user chose (2026-12-11) to sweep the training gold for these
kinds first and to narrow the measure to the KYC scope second. Find out whether the training gold omits them, correct
it where it does, retrain the event model once and say whether strict F1 rises on both development sets.

## Scope

May change: `tools/**`, `docs/plan/model-training.md` (WI-04, WI-07, the gate rows, "tried and not adopted"), this
file. Not: `src/`, `tests/`, other docs. Labels, models, packages and results stay outside the repo. The measured
sets (dev, dev2, revision 05) are not edited. The 60 stage-held and eight reserved court sources and every held-back
set stay untouched.

## Rules

**Kinds swept (only these four).** A step is added to a training document only if it is one of:

1. a step of an earlier case stated of a named party (prior);
2. a step given to a party by elimination, where the text names the others and masked names are shared;
3. a step bound to parties by a stated count that the text resolves to named parties;
4. a whole-case step (indictment, referral, investigation) the wording states of the case's named parties.

Removals: only the counted-surname form of guideline note 44vv (2026-12-11) and steps with no support in the text.
The nickname note under 45e applies. The two unruled classes (the counted clause with questioning, and the group
step beyond what 45c/45e state) are **not** changed in either direction: a reading that depends on one of them is
recorded as `unsure` with its class and left as labelled.

**Stage 1, pilot.** 20 training batches drawn at random with a recorded seed from the 211. Two blind passes by
labelling agents (not a local model), each in its own session, as in 281. A link moves only where both passes agree
on the same party, step, certainty and kind. Report: events read, corrections per hundred events, corrections by
kind, disagreements, mapping artefacts apart. If the four kinds together give fewer than 2 corrections per hundred
events, stop: set `built` with the pilot's figures and train nothing.

**Stage 2, the rest.** Otherwise continue. You may narrow to the documents whose text carries a cue of one of the
four kinds (prior-case wording, a party count, a whole-case step word, shared masked names), provided the report
gives the cue list, the documents kept and dropped by it, and the pilot's corrections the cue would have missed
(that number must be zero or the cue is widened). Same two-pass rule.

**Second family.** The requester reads a random tenth of the moved links blind (`sweep283/second-family/`, the
281 file shapes). Deliver the sample's assignments without your labels; apply nothing the sample disagrees with
until the disagreement rate is known: above one in ten, set `blocked`.

**Revision.** The corrected training gold is a new frozen revision beside the old one (name, hash by the 281 rule
over the training documents, `sweep.json` with decisions, counts by kind and provenance). The old revision stays.

**Training.** One run: event model from the event43 start, one epoch, the 280 control's settings, rows rebuilt from
the new revision; nothing else changed. Compare with the `ev-indictment-unknown` control at 0.35 native and by strict
person/role/event F1 on dev and dev2 on WI-04 revision 05, beside NER20 / event43 (0.82671, 0.84428). Adopted only
if strict F1 rises on both sets; no threshold, epoch or learning-rate search on top. Also say, for the 35 links 281
added, how many the retrained model now finds (it found 1).

**KYC aggregate (after the run).** Recount the [KYC aggregate](../docs/plan/model-training.md#kyc-acceptance-on-the-two-development-sets)
on revision 05 for NER20 / event43 and for the retrained model, by fact group, at 0.40. Recorded figures on the
earlier gold: 574/95/69 = 0.8750 and 394/47/58 = 0.8824. No gate is changed by this handoff: the figures go to the
user with the requester's proposal.

**Colab and data.** By the skill `colab-job`: T4, every call under a timeout, session closed and confirmed, compute
units reported. Ring `taken` again before the upload so the requester tells the user before and after; what is
uploaded is only the packaged training rows as in 280 (manifest files plus `job.json`, no bytecode). Labelling
agents may read the public news and court texts of the training documents (the requester's judgment, as in 281, told
to the user as overturnable). Counts, scores and hashes only in every output.

## Tests

| Case | Expected |
|---|---|
| pilot, 20 batches | events read; corrections per hundred; a count for each of the four kinds; unsure by class |
| a reading that needs an unruled class | `unsure`, link unchanged |
| counted-surname link in training gold | removed, counted under ruling |
| new revision | verifier passes with zero errors; hash recorded; old revision byte-identical |
| control re-scored on revision 05 | 0.81494 dev, 0.83721 dev2 |
| retrained model | native at 0.35; strict dev, dev2; of 281's 35 added links, how many found |
| KYC aggregate on revision 05 | tp/fp/fn and F1 by group, both models, both sets |

## Acceptance

The requester reruns the revision's verifier and hash, reads its tenth blind before seeing labels, reruns
`score_role_event.py` for dev and dev2 on the retrained model's dumps and the KYC recount command the report names,
gets the same figures, and checks `colab sessions` is empty.

## Questions
