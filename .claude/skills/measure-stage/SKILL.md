---
name: measure-stage
description: Measure a change to the legal-stage rules (Core/PublicTextReading/Stages, and the sentence reading they read through, Core/PublicTextReading/Sentences), the stage vote, the stage classifier or the language model stage reader through SourceConditions.Determine with tools/Aml.StageEval, and judge whether to adopt it. Use before adopting any such change or when asked how a stage change scores.
---

# Measure a stage change

Read first, in [stage models](../../../docs/models/stage-models.md): "What is judged" (the adoption rule), "Measured sets and their boundaries", "Where things live" (which answers and classifier are in force) and "Decisions in force and their evidence" (the baseline).

## Run

From the repo root (`rtk proxy` before it where the host has rtk):

```bash
dotnet run -c Release --project tools/Aml.StageEval -- <answers> [answers for court sets] out=<new folder for this change> [onnx=<classifier dir>] [sets=<dir>] [--heldback]
```

- `<answers>` holds the replayed answers of the measured language model (Gemma 4 12B, not the deployed Gemini), one `<set>.jsonl` per set; one folder serves both sources when it holds all sets. `sets=` holds `report/` and `court/`, `onnx=` holds `model.onnx`, `vocab.txt`, `labels.json`.
- Unset variables fall back to the temporary folder, and a missing set file is only reported as `skipped`: pass explicit paths and check that all six development sets are printed. A missing folder or answers file exits 2. If you cannot find an input, stop and ask; never measure against guessed or partial data.
- Measure the baseline and the change with the same answers, classifier and sets, each into its own `out=` folder.
- A new classifier: `onnx=<its dir>`. A new language model or prompt: its own answers folder.
- `--heldback` only once the change is final and its development numbers pass; never to choose between variants.
- **Persons who are not suspects:** give `sets=` a root of its own in the same format, holding those persons with reference stage UNKNOWN, and the language model's answers for them; it may hold only the report sets. Every decided person who is not RIGHT got a wrong automatic stage ([baseline](../../../docs/models/stage-models.md#persons-who-are-not-suspects)).

## Read

Per set: `n` persons; `RULES`, `CLASSIF`, `LLM`, `VOTE` = persons each reader (or the vote) gets right (diagnostics only); `SPLIT` = readers disagree; `llm-none` / `clf-none` = the reader's answer is missing (`-` in the `.tsv` rows, apart from an answer `Unknown`; the vote is then UNKNOWN, never decided; a replayed `MISSING` counts as missing); `DECIDED` = all three alike (the automatic stage); `RIGHT` = of those, how many match the reference stage.

- Precision = RIGHT / DECIDED. Coverage = DECIDED / n.
- Per-person rows (`out/<set>.tsv`: doc id, person id, reference and each reader's stage, basis) exist for development sets only; use them to find where a change moves, by ids and stages, not by printing texts or quotes.

## Adopt

By the rule in "What is judged": the six development sets first, then the held-back sets once, reported and not used for a choice. Update the baseline table in the same change.

Report counts only; no name, quote or document text in a report, code, document, commit message or log. Never open the texts, answers or rows of a held-back set.
