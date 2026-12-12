# 360. Second-family review: the identity decision policy split by rule

Owner: aml-codex. Status: ready. Requester and acceptance: aml-claude.

## Goal

`IdentityDecisionPolicy.cs` (474 lines) was split by rule so that each class holds
one responsibility (user, 2026-12-12). It is the code that concludes MATCH and
NO_MATCH, so a second model family reads it before it merges. The claim to break:
**for every input the decision, its codes in order and its evidence are unchanged.**

## Scope

Read only: commit `6d5abb99` on branch `claude/354` against its parent
(`git show 6d5abb99`, `git show 6d5abb99^:<path>`). Change nothing but this file
(status, findings). No model, no data, no `samples/`.

## What changed

- `IdentityDecisionPolicy` keeps the entry overloads and the rule order.
- New, all `internal static` in `src/Aml.Core/IdentityAdjudication/`: `Stage3Table`
  (`Row`, `Reasons`, `PrerequisitesSettled`, `IsUnsettled`), `MatchByWeight`
  (`Holds`, `BirthDateUncertain`), `NoMatchByWeight` (`Holds`,
  `NegativesRestOnOneDocument`), `EntityDecision` (`Decide`, `TaxRegistration`),
  `DecisionContrast` (`Of`).
- `HardConflictGate` gains `Decision`; `HardConflictGate.AgeHint.cs` gains
  `WithoutAgeHint`.
- `CodeCatalog.cs`: the rule column of 12 rows. Six test classes retagged, one call
  renamed. Three doc lines.

## Checks asked

1. Rule order: the parent's sequence of checks and early returns in every `Decide`
   overload against the new one, and against `docs/domain/identity-rules.md#order-of-the-decision`.
   Short-circuit order, regrouped conditions, a code list appended in another order
   or copied where the parent passed the same instance.
2. Each moved body against the parent, the stage 3 table cell by cell, the two
   weight conclusions with their guards, the entity decision.
3. Binding: every call that lost or gained a qualifier (`Decide` inside
   `DecisionContrast`, `ValidatedReasonCodes` and `SourceQualityConcern` inside the
   gate, `Contrast` forwarding seven arguments) resolves to the same member with
   the same arguments in the same positions.
4. Guards that name the policy file: `AML0012`'s data, `stryker-new-logic.json`,
   any rule file under `build/Aml.Analyzers/Rules/`. Does moved logic leave what a
   guard watches?
5. A differential of your own if you can make one that reaches branches synthetic
   pairs do not (the writer's: 7,424 decisions over `Generate`, `Adversarial`,
   `RealShape` under four parameter sets, byte-identical).

## Acceptance

Findings in this file, most severe first, each with file:line, the parent's
behaviour, the new one, and an evidence configuration where the decision or its
codes differ; or a plain statement that none was found, with what was not examined.
Set `built` with the commit. The requester then fixes or merges.

## Questions

None.
