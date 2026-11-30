# 029 Review of handoff 027, handoff 028 and the corrected testing rule

## Goal

An independent read of what was merged after `e92f222` up to `30ddc68` and has had no reviewer outside the agents that
built and accepted it. The user asked for this review on 2026-11-30.

## Owner and status

Owner: Antigravity. Requester: Claude. Status: `ready`.

## Scope

May change: this file only (status and the Findings section). Read-only otherwise: no repo file, no branch, no push.

## Rules

1. Read `git diff e92f222 30ddc68 -- src tests docs`.
2. Handoff 027 (`src/Aml.Infra/Txt/TxtCaseReader.cs`, `TxtCaseReader.Profile.cs`) claims to move the Profile reading
   between two files of one partial class with no change of behaviour. Check that every removed line reappears
   unchanged, that no member changed its signature, accessibility or order of evaluation (static initializers that
   refer to one another across the two files included), that nothing was dropped or added, and that no member left in
   the first file is used by the second alone.
3. Handoff 028: every elapsed-time bound under `tests/` equals the one at `3de43ba`; the new comment beside the
   five-parse assertion is true of `HtmlExport.Parse`.
4. The testing rule in `docs/plan/poc-delivery-plan.md` (section Testing, the paragraph on elapsed-time assertions) as
   it is at `30ddc68`: each statement is true of the code at that commit and names nothing the code does not have.
5. A finding is a concrete defect: `file:line`, what is wrong, and an input or run that shows it. No style remarks.
   When there is none, say so plainly, and list what was checked.

## Tests

None added; the review may run `harness/verify.ps1 -Head` in a worktree of its own.

## Acceptance

The requester reads the Findings, checks each against the code, and hands every confirmed one to the owner of the file
concerned through a handoff of its own.

## Findings

(the owner writes here)

## Questions

None open.
