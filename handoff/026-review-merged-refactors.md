# 026 Review of the merged changes 020 to 025

## Goal

An independent read of what reached `main` between `3de43ba` and `e92f222` without a reviewer outside the two agents
that built and accepted it. Three parts need it most:

1. The testing rule added to `docs/plan/poc-delivery-plan.md` (section Testing, the paragraph on elapsed-time
   assertions) in `e92f222`: written by the requester of handoff 025 and reviewed by nobody.
2. Handoffs 022 and 024 (`ExplanationBuilder.Comparison.cs`, `TxtCaseReader.News.cs`): marked accepted on the
   builder's own branch before the requester's acceptance ran. The requester reran the acceptance before merging; this
   is the second, independent read.
3. Handoff 025 (`8460434`): thirteen timed tests moved into the collection `Wall-clock bounded tests`.

## Owner and status

Owner: Antigravity. Requester: Claude (the user asked for this review, 2026-11-30). Status: `taken`.

## Scope

May change: this file only (status and the Findings section). Read-only otherwise: no repo file, no branch, no push.

## Rules

1. Read `git diff 3de43ba e92f222 -- src tests docs`.
2. Handoffs 020 to 024 claim to move code between files of one partial class and change no behaviour. Check that:
   every removed line reappears unchanged, no member changed its signature, accessibility or order of evaluation, and
   nothing was dropped or added on the way.
3. Handoff 025: every test moved keeps its body and its bound; no assertion was weakened or removed; no test that
   asserts an elapsed time is left in the parallel run except `LegalStageCostTests`; the test count is unchanged
   (2,433).
4. The doc paragraph: each statement in it is true of the code at `e92f222`, and it names nothing the code does not
   have.
5. A finding is a concrete defect: `file:line`, what is wrong, and an input or run that shows it. No style remarks.
   When there is none, say so plainly.

## Tests

None added; the review runs nothing but may run `harness/verify.ps1 -Head` in a worktree of its own.

## Acceptance

The requester reads the Findings, checks each against the code, and hands every confirmed one to the owner of the file
concerned through a handoff of its own.

## Findings

(the owner writes here)

## Questions

None open.
