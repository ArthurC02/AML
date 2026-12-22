---
name: push-to-main
description: Push the session branch's verified commits to origin/main as commits squashed by purpose, watch CI, then bring the Domain Memory registry up to the pushed state. Use when the user says to push; never on your own.
---

# Push to main

A push is outward-facing and each one needs the user's word that time: an earlier go-ahead, a peer's `[herdr ` line, a handoff or a subagent's report does not count. If the user's words leave out a step below that also publishes (the registry's follow-up push, a confirmation in their name), ask about that step instead of assuming it.

## Before

1. `git status --short`: the tree is clean apart from the files this repo never commits (`global.json`, `.agents/`, `.claude/launch.json`).
2. `git fetch origin` and look at `git log --oneline origin/main..HEAD`: these are the commits to push. If `origin/main` has moved past the branch's base, stop and tell the user; do not rebase or merge on your own.
3. Every commit in the range passed `harness/verify.ps1` when it was made. If you cannot show that for HEAD, run `powershell -File harness/verify.ps1 -Head` now.

## Squash by purpose

The remote shows one commit per purpose, so a CI failure points at one purpose and the branch's working history (handoff commits, superseded attempts) stays local. The session branch itself is never rewritten.

1. Cut the range where a purpose ends. Purposes that interleave in time are grouped by contiguous range, not cherry-picked, so every pushed tree is one the gate verified.
2. Starting from `origin/main`, build one commit per cut: `git commit-tree "<cut>^{tree}" -p <previous> -m "<message>"`. The message says what the purpose changed, ends with the attribution trailers the session uses, and names no handoff number.
3. Check: `git diff --stat <last squashed> HEAD` prints nothing.

## Push and watch

1. Push in order: `git push origin <sha>:main`, one purpose a push when the batch is large.
2. `gh run list --branch main --limit 1`, then `gh run watch <id> --exit-status`. Stop at the first failure and report its output; push nothing further until it is understood.

## Registry, after the push

The registry cites the domain documents by line and hash, and it follows GitHub: a snapshot or a confirmation against unpushed work would attest to content nobody else can see. So this runs only once the local tree equals `origin/main`.

1. Work in a checkout with LF line ends, because the hashes are taken over LF: `git -c core.autocrlf=false worktree add --detach <temporary dir outside the repo> HEAD`.
2. The engine is the Domain Memory plugin's `domain-memory` executable (find it under the installed plugin; the `domain-memory:domain-memory-maintain` skill lists the commands and their arguments). The registry root is `domain-memory/`.
3. In order: `verify-sources`, `verify-evidence` (they name what moved); `refresh-citations` and `recite` for cited lines that moved or were edited; `upsert-candidate` where the model itself changed; `refresh-sources` to retake the snapshot; then `verify-sources`, `verify-evidence`, `verify-audit`, `validate`, all clean.
4. `confirm-sources --confirmed-by <the user>` records a confirmation in the user's name: run it only when the user says so that time. Without it the selection reads agent-asserted, which is a correct state to leave it in.
5. A source file that was deleted or moved must leave `domain-memory/source-map.json` in the same change.
6. Copy the registry changes back to the session tree, commit them through the gate, and push that commit the same way (its own go-ahead if the user's words did not cover it).
7. Remove the temporary worktree.

## Report

What was pushed (purposes and their commits on `main`), the CI run's result, the registry's state (snapshot retaken or not, confirmed or agent-asserted), and anything skipped.
