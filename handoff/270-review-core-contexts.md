# 270 — review: Core cut into the six Contexts, and the job dispatch

## Goal

An independent read, by a model family that did not write them, of two changes: 269 (not merged) and 266 (merged).
Both claim no behaviour change.

## Owner and status

Owner: aml-antigravity, on Orchestrator (Neon). Status: ready. Requester: aml-claude. (First given to aml-codex, whose model was at capacity twice, 2026-12-10.)

## Scope

Read-only: no repo file changes but this one (findings and status). No full suite and no solution build in a
shared worktree; a scratch copy outside the repo (`git archive`) for an experiment, removed afterwards.

## Rules

Report only problems, each with file:line and a concrete input or scenario that goes wrong, most severe first; say
plainly when a part has none, and what was not checked.

**A. 269, commit `59d68e29` on `claude/269-core-contexts`** (parent: the session head): `src/Aml.Core` moved into
`SharedKernel`, `PartiesAndLists`, `PublicTextReading`, `Search`, `IdentityAdjudication`, `Cases`
([handoff 261](261-context-cut.md), [contexts](../docs/domain/contexts-and-boundaries.md)).

1. Every changed line of a moved or modified `.cs` file is a namespace, a using or a qualified name, except the
   files the commit message and handoff 261 name (the relative-name fixes, `StoredFormat.Version` replacing
   `AnalysisLineage.CurrentSchemaVersion`). Find any other content change (`git diff -M --stat`, then the files
   whose change is not explained).
2. A name that now binds to a different type or member than before: a type of the same simple name in two
   namespaces whose using set changed, an extension method that now wins or loses, a `nameof`, a string holding a
   type or namespace name (reflection, logs, telemetry, serialisation discriminators, `tools/Aml.NewsEval`'s type
   strings), an embedded resource's logical name.
3. Anything served or stored that carries a namespace or a path: JSON, the code catalog's `rule` values, OpenAPI,
   SQL, log event names, exception type names recorded as `EXCEPTION:<type>`.
4. The rule data in `build/Aml.Analyzers/Rules/` and `harness/test-modules.txt` after the rewrite: a rule that
   became weaker (a row dropped, a path now matching less, the three removed `Codes.` allow rows, the
   `DecidingNamesAnalyzer` change to nested namespaces and spaced dots), the order in `core-namespace-order.txt`
   against the domain document, and whether the placement of each file not in handoff 261's table is the Context
   the domain document gives its content.
5. `tools/`: the lines changed are usings, namespaces and linked paths only; what is
   left for Codex's own area (Python paths, README text).
6. Docs and comments: a path or namespace left stale, or a statement the move made untrue.

**B. 266, commit `24696b48` (merge) on the session branch**: the job dispatcher takes handlers
(`src/Aml.Services/BatchService.cs`, `JobHandler.cs`), the search no longer names a Case
(`SearchService.cs`, `CaseSearchJob.cs`), each host's problem texts (`Aml.Hosting/ProblemResponses.cs`), one decoder
(`Aml.Infra/Html/TextFiles.cs`). The rules are in
[job handlers](../docs/feature/pipeline-api-and-batch.md#job-handlers). An earlier review by a subagent of the
writer's family compared old and new by reading; look for what reading misses:

1. For each job type and each failure, the job row, error code, attempt count kept or given back, the due time, and
   the Case or page or search-run state left behind, old against new (`git show 24696b48^1:<path>`), with the
   `JobStore` SQL read too (the earlier review did not read it).
2. Ordering and concurrency: two workers, a lease that expires during a handler, a host stopping mid-write, the
   upkeep run before each claim.
3. The stated widenings (an unreadable payload dead-letters for every job type; a payload whose reading throws is
   a fault retried; a stopping host releases whatever threw): any case where the new behaviour is worse than the
   old for an operator.

## Tests

None to write. A finding names the test that would show it.

## Acceptance

The requester reads the findings in this file at the commit the doorbell names, has each fixed or answers why not,
and sets `accepted`.

## Questions

None.
