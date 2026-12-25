# Domain Memory adoption

The repository keeps a Registry of reviewed domain facts (Contexts, terms, rules, invariants, contracts) with the Domain Memory plugin: each fact cites exact lines of a source file with their hash, so a fact whose lines changed is reported stale until someone looks at it again. This document holds the adoption's state: which sources the facts may cite, what is built, what is open. The plugin's own documents describe its commands.

## Which sources hold the domain facts

Judged independently by Claude, Codex and Antigravity (user, 2026-12-09), then joined here. The user's view, which all three agree with in part: the facts are best cited from dedicated domain documents, extracted from the documents and knowledge that exist today.

**Agreed by all three.**

| Kind of fact | Its authority | Why |
|---|---|---|
| A ruling and its reason | `docs/decisions.md`, the sections in force | the user's dated decisions; superseded entries are not cited |
| A term, a domain rule, an invariant, a context boundary | the dedicated documents under `docs/domain/` (below), once the passage has moved there; until then the feature spec that holds it | the feature specs change often for reasons other than the domain (12, 9, 9 and 8 changes of four of them in 40 commits, mostly build status, renames and proposed notes), and every such change would report an unchanged rule as stale |
| A promise between processes | the contract snapshots under `tests/Aml.Tests/E2E/` (OpenAPI document, JSON Schemas, the platform contract's) and `docs/feature/platform-contract.md` for the operations built | versioned and machine-checked; they say the shape, not the business meaning |
| An enforced boundary | the build's checks (`AML0002`–`AML0018`, [build checks](poc-delivery-plan.md#build-checks)) | a direction a check enforces |
| Current executable behaviour | `src/Aml.Core` (decision rules, assessment tables, the code catalog), `src/Aml.Services` (who writes Case state, job transitions) | evidence that a rule is implemented; where code and an approved rule disagree, the code is a defect candidate, not a new rule |
| That a behaviour is checked | a focused assertion in `tests/Aml.Tests` | a fixture or an unasserted example states no rule |

Never a source: `AGENTS.md` (it steers agents and links to the docs), `tools/`, `samples/`, measurements and experiment results, anything marked proposed, outline, open or not built, build status, configuration defaults, wiring, logging, retries, generated files, embedded reference tables, model prompts and weights. No customer field value, identifying number or record excerpt enters the Registry; field names and definitions may.

**The dedicated documents: a passage moves, it is never copied.** A rule copied into a domain document while the feature spec keeps its own would let one be edited alone: the citation's hash stays valid while the rule is wrong. So each move and the link that replaces it are one change, old heading anchors stay as pointers, and the one-home rule becomes:

- `docs/domain/*.md`: every normative term, rule, decision table and invariant, in the domain's words: no class or method names, no build status, nothing proposed. One short, separately citable paragraph or table row a statement.
- `docs/decisions.md`: the ruling and why, linking to the rule.
- `docs/feature/*.md`: the engineering specification (APIs, statuses, job flow, settings, algorithms, parser detail, proposed extensions), linking to the rule instead of restating it.
- `docs/plan/*.md`: build status, measurements, open questions.

**Where the three differed, the user ruled** (2026-12-09; the ruling and its reason: [decisions: domain documents](../decisions.md#domain-documents)):

| Point | Claude | Codex | Antigravity | Ruling |
|---|---|---|---|---|
| Files under `docs/domain/` | one a context | four by subject | five by subject | several documents. Five are planned: contexts and boundaries; glossary; identity rules; screening and sources; Case and explanation |
| `src/Aml.Hosting`, `src/Aml.Api`, `src/Aml.Platform`, `src/Aml.Infra` | adapters, for contracts only | all partly | Hosting no; the others for contract and guard behaviour only | reference only: they change with the requirements |
| `deploy/` | no | partly, to corroborate where a process runs | no | reference only, as the hosts and adapters |
| `docs/plan/` | no | architecture review and delivery plan partly | no | reference only, as the code is: neither is a domain document |

So the table above reads with one correction: the domain documents are the authority for every domain fact, and the code, the tests, the contract snapshots and the feature specifications beside them are references that show a fact implemented, checked or specified.

## Order of extraction

1. Contexts, their ownership, and the personal data boundary.
2. Terms and the invariants that cut across (two independent questions, append-only revisions, rules decide and models only read and the score only explains, identification and disposition, every code in the catalog).
3. Identity rules, each guard recorded with its rule so a citation cannot widen it.
4. Source conditions and the combination matrix.
5. Case creation and revisions; the platform contract's promises, each cross-checked against the code and one focused assertion or schema.
6. Normalization invariants (a missing value stays missing; when a document number is valid), not parser mechanics.

A contradiction between sources goes to the user before the fact is marked reviewed.

## State

Built: the plugin installed at project scope; the Registry at `domain-memory/` (sources `src`, `docs`, `tests`; review by a signed commit; the signing identity is the Claude session's, by the user's word of 2026-12-09); candidate records (the five Contexts, the glossary's terms, one interaction, and the rules: the combination matrix, the invariants that cut across, the leanings and the 資料不足 label of a REVIEW, and the identity rules that conclude MATCH or NO_MATCH or block one, each with its guards), each citing its domain document, the first seven with the code as support, the rule shown to be protected by a test (the plugin's counterfactual: broken, the suite fails). A candidate is not a fact.

The five documents under `docs/domain/` are built, each reviewed by a second model family before its merge: the [glossary](../domain/glossary.md) (terms and states), [contexts and boundaries](../domain/contexts-and-boundaries.md) (the Contexts, their sides and relations; the personal data boundary), [identity rules](../domain/identity-rules.md) (when two records are the same person or firm), [screening and sources](../domain/screening-and-sources.md) (when a source condition holds, the combination matrix, which sources may enter a Case) and [case and explanation](../domain/case-and-explanation.md) (Case states, the explanation, the evidence score). Their statements were moved from the feature specs, the architecture review and the decisions, which now link to them.

Not built: the Shared kernel as relations between Contexts (the Registry holds it as a relation, not as a Context); the two process terms of the glossary (GoldenCase, ValidationBacklog), which belong to no Context; the rest of step 3 (the stage 3 table, support strength, names, dates and stated values) and steps 4 to 6 of the order above; a second-family review of the identity rule records before any is marked reviewed; the source map narrowed to the selection above; any reviewed record.

Open:

- The source authority (the user) has not confirmed the selection; until then no record can be reviewed.
- A signed commit must reach the remote unchanged, and this repository pushes one squashed commit: to be settled before the first push that carries a reviewed fact.
- A citation's hash and a source's snapshot are taken over the working copy's bytes, and a Windows checkout writes CRLF where the repository holds LF. The domain documents are therefore LF on every host (`.gitattributes`; the code is not, since `dotnet format` on Windows refuses LF there), and the Registry is checked on a checkout with no line-ending conversion (`git -c core.autocrlf=false worktree add --detach <dir> <pushed commit>`), whose bytes are the repository's: a check in an ordinary Windows worktree reports the sources changed. The Registry's own files are kept byte for byte (`.gitattributes`).
- The Registry's five Context records name the Core directories of the cut (`Cases`, `IdentityAdjudication`, `PartiesAndLists`, `PublicTextReading`, `Search`) and the responsibilities as [contexts and boundaries](../domain/contexts-and-boundaries.md) words them; every citation is current against the pushed state.
- The sources' snapshot was retaken at the pushed state; the selection reads agent-asserted until the source authority confirms it (`confirm-sources`, in the user's name, on the user's word each time).

The repository's layout and checks are declared in the Registry's policy (plugin 7.4.0, which added the declarations at this repository's request): requirements under `docs/domain` and `docs/feature`, decisions under `docs`, contracts in the two snapshot directories under `tests/Aml.Tests/E2E`, tests under `tests/Aml.Tests`, a Context a directory of `src/Aml.Core`; and the four checks (format, build with warnings as errors, the architecture tests, the suite). With them the plugin finds all six kinds of source and all checks but a git hook, which the repository does not use (`harness/verify.ps1` is run by hand before a commit).
