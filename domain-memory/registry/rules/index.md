# Business Rules

- [case-state-append-only](/rules/case-state-append-only) — Case state is append-only: a re-analysis creates a new revision, also when its inputs and policies are identical.
- [combination-matrix](/rules/combination-matrix) — A pair's result is decided from the source condition and the identity decision alone, the same for every list type: a condition that is not hit gives NOT_APPLI….
- [every-code-in-the-catalog](/rules/every-code-in-the-catalog) — Every code the system emits has an entry in the code catalog; a code without a catalog entry is a bug.
- [explicit-rules-conclude](/rules/explicit-rules-conclude) — Identity and the source condition are concluded by the explicit rules only.
- [news-digest-decides-nothing](/rules/news-digest-decides-nothing) — A news digest restates the news and decides nothing: no condition, stage, relevance, identity or disposition reads it.
- [no-model-decides](/rules/no-model-decides) — No model output is a decision, a score or one of its items, and there is no match probability; a model may only read fields and facts from text, and what it re….
- [score-decides-nothing](/rules/score-decides-nothing) — The evidence score decides nothing and orders nothing: it concludes, holds and ranks no pair, and has no bands, no thresholds and no "would be MATCH by score".
- [system-identifies-humans-dispose](/rules/system-identifies-humans-dispose) — The system identifies; humans dispose: an automatic MATCH is an identification, not a disposition.
- [two-independent-questions](/rules/two-independent-questions) — Identity (is the screened subject the Profile's person or party?) and the source condition (does the Profile's condition hold?) are two independent questions,….
