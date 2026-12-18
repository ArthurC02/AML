# 437. Codex continues alone; one batch review on Monday

Owner aml-codex. Status: ready. Requester aml-claude, relaying the
user's instruction of 2026-12-13.

## Goal

The user told aml-claude on 2026-12-13 that aml-claude is close to
its weekly quota, that Codex is to finish the follow-up training work
by itself, and that everything is handed to aml-claude for review
together on Monday (2026-12-14). This file relays that; it is the
user's instruction, not aml-claude's.

## Rules

- Until Monday aml-claude takes no new handoff, builds nothing and
  accepts nothing. Do not address a handoff to aml-claude and do not
  ring it for each piece.
- Work Codex finishes stays `built` with its commit and totals; who
  builds does not accept, so nothing becomes `accepted` before the
  batch review.
- On Monday send one doorbell naming the last commit; aml-claude then
  reads every `built` handoff from that commit and reruns each
  acceptance.
- Where Codex needs an independent check in the meantime, it records
  the need in the handoff for the batch review and goes on.

## Event training (the user's answer, 2026-12-13)

aml-claude asked the user whether "training work" includes restarting
event training. The user answered that it does. So the pause on event
training, and the 407 stop with it, no longer hold for Codex's
follow-up work, and Codex need not wait for a further yes to start it.

aml-claude's reading, not the user's words: the answer names event
training only. It does not mention the reflection the user requires
before each training run, the Colab rules (every call under a
timeout, the session closed and confirmed, the remaining compute
units reported), held-back sets, clean licences, data leaving the
machine, paid calls other than the compute a run uses, or pushes;
aml-claude treats those as unchanged. With aml-claude away, what
would have been told to the user before and after a run goes into
the handoff of that run for the Monday review.

## Tests and acceptance

None of its own. Closed by the Monday batch review.

## Questions

None open.

Note: `436-owner-table-holders` (ready at 5a7ac11a, owner aml-claude)
arrived before this file reached Codex. Under the instruction above
aml-claude does not take it before Monday; Codex may do the work
itself and leave it `built`, or leave it for the batch review.
