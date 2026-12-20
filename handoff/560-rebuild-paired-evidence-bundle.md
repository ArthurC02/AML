# 560: rebuild the paired-evidence bundle against the current news model pair

## Goal

A paired-evidence bundle on this host that loads beside the news model pair `docs/plan/model-training.md#news-models` names as current, so the gated tests that need it run instead of failing at load.

## Owner and status

- Requester: `aml-claude`
- Owner: `aml-codex`
- Status: ready

## What was measured (2026-12-20)

- With `AML_NEWS_MODELS` set to the current pair and `AML_EVENT_EVIDENCE` / `AML_EVENT_EVIDENCE_PARITY` set to the bundle and exported answers found on this host, 8 gated tests fail before any numeric comparison, identically before and after the recent refactors: `NewsModelCaseTests` (the paired evidence bundle reads a Case) and the 7 `OnnxEventEvidenceParityTests`.
- Cause: the bundle's `evidence.json` records the hash of a different NER model than the current pair's `ner/model.onnx`; its recorded event-model hash matches. No NER model with the recorded hash was found on this host (the pairs under the training measurements folder and the second bundle folder were hashed; not every model file on the machine).
- The other 19 gated tests that could run pass.

## Scope

- May change: everything under `tools/`, the bundle and its exported answers outside the repo, `docs/plan/model-training.md` (the bundle's state and how it is rebuilt).
- May not change: `src/`, `tests/`. If the loader or a parity test must change, say so under questions.

## Rules

- Decide first which is right: rebuild the bundle (evidence models and exported answers) against the current pair, or state in `docs/plan/model-training.md` that the bundle belongs with another pair and name it. If the evidence models depend on the NER model's tagging (their inputs are built from its entities), a re-export alone is not enough: say which parts were retrained and which only re-exported.
- The existing rules stand unchanged: reflection before a run, Colab rules (tell the user before and after, close the session, report the balance), held-back sets, licences, no data in the repo, counts only, nothing paid without the user's choice.
- Editing only the recorded hash is not a rebuild.

## Tests

| Case | Expected |
|---|---|
| `AML_NEWS_MODELS=<current pair> AML_EVENT_EVIDENCE=<bundle> AML_EVENT_EVIDENCE_PARITY=<answers> dotnet test --solution Aml.slnx` | the 8 tests above pass; no other test changes outcome |

## Acceptance

The requester runs the command above with the paths the owner reports and reads the 8 outcomes; the owner reports the bundle's file hashes, what was retrained and what re-exported, and the paired evidence's measured scores beside the previous ones in `docs/plan/model-training.md`.

## Questions

None.
