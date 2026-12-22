# Handoffs

The rules are in [AGENTS.md](../AGENTS.md#how-work-is-done-any-agent-claude-codex-github-copilot-antigravity); this page holds the file's shape and how the doorbell is rung.

## Parts of a handoff file

- **Goal.**
- **Owner and status**: `ready`, `taken`, `built`, `accepted`, or `returned`, `blocked` (a question open, the owner's or the requester's).
- **Scope**: the files that may and may not change.
- **Rules**: behaviour, codes, settings, complete enough to build from without the conversation.
- **Tests**: one row a case, expected values from the rules.
- **Acceptance**: the command the requester runs and the numbers it must show.
- **Questions.**

The owner sets `taken`, builds on its own branch, and sets `built` with the commit and test totals; a question it cannot settle goes under questions with `blocked`. The requester sets `accepted`, or `returned` with what failed.

## Ringing another agent

- Send with `herdr agent prompt <to> "<line>"`. No `@` in the line: an agent's input box can take `@` plus a word as a file attachment and leave the line unsent. `<from>` and `<to>` are two of the session's names, and the status is the one the file has at that commit.
- The receiver reads the file from that commit (`git show <commit>:handoff/<nnn>-<slug>.md`; the worktrees share one repository, so a commit on the sender's branch is readable without a fetch). For `accepted` the file is gone: the commit named is the one that moved its conclusions to the docs and deleted the file, and the receiver reads that commit.
- Before sending, look at `herdr agent get <to>`. For `working`, `herdr agent wait <to> --timeout <ms>` first. For `blocked` or `unknown`, read the pane, and raise it to the user if it stays so. `aml-antigravity` reads `idle` at its prompt even while its background tasks run, so its `idle` does not show the work is finished.
- A `timeout` or `agent_prompt_stalled` does not show the line was not delivered: `herdr agent read <to>` before sending it again. A read of another pane can be incomplete.
- Do not ask for an acknowledgement: the answer is the handoff file's new status and a doorbell back. A long build is not waited for.
- A name is lost when its agent restarts: `herdr agent rename <pane> <name>`.
