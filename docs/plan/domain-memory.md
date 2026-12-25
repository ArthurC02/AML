# Domain Memory adoption

The repository keeps a Registry of reviewed domain facts (Contexts, terms, rules, invariants, contracts) at `domain-memory/` with the Domain Memory plugin: each fact cites exact lines of a source file with their hash, so a fact whose lines changed is reported stale until someone looks at it again. This document holds the adoption's state: which sources the facts may cite, what is built, what is open. The plugin's own documents describe its commands.

## Which sources hold the domain facts

The domain documents under `docs/domain/` are the authority for every domain fact ([decisions: domain documents](../decisions.md#domain-documents), user, 2026-12-09); every other source is a reference that shows a fact ruled, implemented, checked or specified.

| Source | What it shows |
|---|---|
| `docs/decisions.md`, the decisions in force | a ruling and its reason |
| the contract snapshots under `tests/Aml.Tests/E2E/` and `docs/feature/platform-contract.md` for the operations built | a promise between processes: its shape, not its business meaning |
| the build's checks ([build checks](poc-delivery-plan.md#build-checks)) | an enforced direction |
| `src/Aml.Core`, `src/Aml.Services` | that a rule is implemented; where code and an approved rule disagree, the code is a defect candidate, not a new rule |
| a focused assertion in `tests/Aml.Tests` | that a behaviour is checked; a fixture or an unasserted example states no rule |
| the hosts, the adapters, `deploy/`, `docs/plan/` | reference only: they change with the requirements and the work |

Never a source: `AGENTS.md`, `tools/`, `samples/`, measurements and experiment results, anything marked proposed, open or not built, build status, configuration defaults, wiring, logging, retries, generated files, embedded reference tables, model prompts and weights. No customer field value, identifying number or record excerpt enters the Registry; field names and definitions may.

**A passage moves into a domain document, it is never copied**: a rule kept in two places could be edited in one alone, and the citation's hash would stay valid while the rule is wrong. A domain document states each normative term, rule, decision table and invariant in the domain's words (no class or method names, no build status, nothing proposed), one short, separately citable paragraph or table row a statement. A contradiction between sources goes to the user before the fact is marked reviewed.

## State

Built: the five domain documents ([glossary](../domain/glossary.md), [contexts and boundaries](../domain/contexts-and-boundaries.md), [identity rules](../domain/identity-rules.md), [screening and sources](../domain/screening-and-sources.md), [case and explanation](../domain/case-and-explanation.md)), each reviewed by a second model family; the plugin at project scope (sources `src`, `docs`, `tests`; review by a signed commit; the signing identity is the Claude session's, by the user's word of 2026-12-09); the repository's layout and checks declared in the Registry's policy; and candidate records, each citing its domain document: five Contexts, the glossary's terms, one interaction, the combination matrix, the invariants that cut across, the leanings and the 資料不足 label of a REVIEW, and the identity rules that conclude MATCH or NO_MATCH or block one, each with its guards. A candidate is not a fact.

Not built: the Shared kernel as relations between Contexts (the Registry holds it as a relation, not as a Context); the two process terms of the glossary (GoldenCase, ValidationBacklog), which belong to no Context; the stage 3 table, support strength, names, dates and stated values; the remaining source conditions, Case creation and revisions, the platform contract's promises, the normalization invariants; a second-family review of the identity rule records before any is marked reviewed; the source map narrowed to the selection above; any reviewed record.

Open:

- The source authority (the user) has not confirmed the selection; until then no record can be reviewed (`confirm-sources`, in the user's name, on the user's word each time).
- A signed commit must reach the remote unchanged, and this repository pushes squashed commits: to be settled before the first push that carries a reviewed fact.
- A citation's hash and a source's snapshot are taken over the working copy's bytes, and a Windows checkout writes CRLF where the repository holds LF. The domain documents are therefore LF on every host (`.gitattributes`; the code is not, since `dotnet format` on Windows refuses LF there), and the Registry is checked on a checkout with no line-ending conversion (`git -c core.autocrlf=false worktree add --detach <dir> <pushed commit>`): a check in an ordinary Windows worktree reports the sources changed. The Registry's own files are kept byte for byte (`.gitattributes`).
