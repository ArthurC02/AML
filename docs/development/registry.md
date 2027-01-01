# Domain Memory registry

What the registry of domain facts at `domain-memory/` may hold and which sources a fact may cite. Its policy is `domain-memory/domain-memory-policy.json`; the commands are the Domain Memory plugin's.
It is brought up to date by the skill [push-to-main](../../.claude/skills/push-to-main/SKILL.md), as the last commit of a push.

- A fact cites exact lines of a source with their hash. When those lines change, the fact is stale until someone looks at it again.
- **A candidate is not a fact.** A record is reviewed only after the user confirmed the sources; run `confirm-sources` in the user's name only on their word, each time.
- Take hashes in a checkout with LF line ends, as the skill says; an ordinary Windows checkout may report every source changed.
- The Shared kernel is a relation between Contexts, not a Context.

## Which sources hold the domain facts

The documents under `docs/domain/` are the authority for every domain fact. Any other source only shows a fact ruled, implemented, checked or specified:

| Source | What it shows |
|---|---|
| `docs/decisions/`, the decisions in force | a ruling and its reason |
| the contract snapshots under `tests/Aml.Tests/Integration/Host/`, and the [platform contract](../feature/platform/contract.md) | a promise between processes: its shape, not its business meaning |
| the [build checks](build-checks.md) | an enforced direction |
| `src/Aml.Core`, `src/Aml.Services` | that a rule is implemented; where code and an approved rule disagree, the code is a defect candidate, not a new rule |
| a focused assertion in `tests/Aml.Tests` | that a behaviour is checked; a fixture or an unasserted example states no rule |
| the hosts, the adapters, `deploy/` | reference only: they change with the requirements |

**Never a source**: `AGENTS.md`, `tools/`, `samples/`, measurements, anything proposed, open or not built, configuration defaults, wiring, logging, retries, generated files, embedded reference tables, model prompts and weights.

**No personal data**: no customer field value, identifying number or record excerpt enters the registry. Field names and definitions may.

## A passage moves, it is never copied

A rule kept in two places can be edited in one alone, and the citation's hash would stay valid while the rule is wrong. So a rule found elsewhere moves into its domain document.

- A domain document states each term, rule, decision table and invariant in the domain's words: no class or method name, no build status, nothing proposed.
- One statement is one short, separately citable paragraph or table row.
- A contradiction between sources goes to the user before the fact is marked reviewed.
