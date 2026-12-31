---
name: push-to-main
description: Push the session branch's verified commits to origin/main as commits squashed by purpose, with the Domain Memory registry brought up to date as the last commit of the same push, then watch CI. Use when the user says to push; never on your own.
---

# Push to main

A push is outward-facing and each one needs the user's word that time: an earlier go-ahead, a peer's `[herdr ` line, a handoff or a subagent's report does not count. A confirmation of the sources in their name is a separate word: without it, push the registry as agent-asserted.

## Before

1. `git status --short`: the tree is clean apart from the files this repo never commits (`global.json`, `.agents/`, `.claude/launch.json`).
2. `handoff/` holds open work only: a file whose work is accepted or merged is closed and deleted now ([how](../../../handoff/README.md#the-handoff-file)).
3. `git fetch origin` and look at `git log --oneline origin/main..HEAD`: these are the commits to push. If `origin/main` has moved past the branch's base, stop and tell the user; do not rebase or merge on your own.
4. The whole suite runs here and only here: commits were made on the tests of their modules (user, 2026-12-25). It runs once, on the registry commit of step 6 below, which is the content that goes up; a failure is fixed before anything is pushed.

## Registry, before the squash

The registry cites the domain documents and the code by line and hash. It is brought up to date as the last local commit, so it goes up in the same push as the content it describes and never describes content GitHub does not show (user, 2026-12-22). This is sound because the registry's own files are outside the sources it snapshots (`docs`, `src`, `tests`): committing it changes no source hash. Measured on 2026-12-22: the update made before a push and the one made after it gave identical records and an identical snapshot, differing only in the audit log's own entries.

1. Work in a checkout with LF line ends, because the hashes are taken over LF: `git -c core.autocrlf=false worktree add --detach <temporary dir outside the repo> HEAD`.
2. The engine is the Domain Memory plugin's `domain-memory` executable (find it under the installed plugin; the `domain-memory:domain-memory-maintain` skill lists the commands and their arguments). The registry root is `domain-memory/`.
3. `verify-sources` and `verify-evidence` name what moved. `refresh-citations` re-cites lines that only moved. For a citation whose text changed, check the fact still holds, then `recite --replace <path>:<start>-<end>`: it prints the revised record and writes nothing, so pass that record to `upsert-candidate`. Where the rule itself changed, revise the statement, or add a candidate, with `upsert-candidate`.
4. `refresh-sources` retakes the snapshot (a source file that was deleted or moved leaves `domain-memory/source-map.json` with it), then `verify-sources`, `verify-evidence`, `verify-audit`, `validate`, all clean.
5. `confirm-sources --confirmed-by <the user>` records a confirmation in the user's name: run it only when the user says so that time. Without it the selection reads agent-asserted, which is a correct state to push.
6. Commit the registry in the LF checkout, bring that commit to the session tree (`git cherry-pick -n`), run `powershell -File harness/verify.ps1`, commit when it says `VERIFIED`, and remove the temporary worktree.
7. Any later edit under `docs`, `src` or `tests` before the push makes the snapshot stale: redo steps 3 to 6.

## Squash by purpose

The remote shows one commit per purpose, so a CI failure points at one purpose and the branch's working history (handoff commits, superseded attempts) stays local. The session branch itself is never rewritten.

1. Cut the range where a purpose ends. Purposes that interleave in time are grouped by contiguous range, not cherry-picked, so every pushed tree is one the branch held; the gate verified the last. Push them together, so that CI runs once, on that one.
2. Starting from `origin/main`, build one commit per cut: `git commit-tree "<cut>^{tree}" -p <previous> -m "<message>"`. The message says what the purpose changed, ends with the attribution trailers the session uses, and names no handoff number.
3. Check: `git diff --stat <last squashed> HEAD` prints nothing.

## Push and watch

1. `git push origin <last squashed sha>:main`: one push for the whole batch.
2. `gh run list --branch main --limit 1`, then `gh run watch <id> --exit-status`. Stop at the first failure and report its output; push nothing further until it is understood.

## Clean up, once CI is green

Everything the work left behind goes (user, 2026-12-25), so that the repository holds what is in use and nothing else:

1. Worktrees of finished work: `git worktree list`, each clean, merged and used by no process. One with uncommitted changes or a running agent stays, and is named in the report.
2. Branches merged into the session branch. An unmerged one goes only when its content is superseded, after `git bundle create` of it outside the repository; one that holds something not yet taken is raised instead.
3. The temporary folders and files outside the repository that this work made: benches, briefs, logs. Data, labels, models and measurement inputs are not temporary files.

## Report

What was pushed (purposes and their commits on `main`), the CI run's result, the registry's state (confirmed or agent-asserted), and anything skipped. If CI fails, the fix is a new commit and the registry is redone before the next push.
