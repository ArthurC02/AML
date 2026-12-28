# Replay the second look

Run the product's second look on a development replay with the measured ONNX embedding model and recorded language-model replies.

```powershell
rtk proxy dotnet run -c Release --project tools/Aml.StageEval -- second-look-replay --selfcheck
rtk proxy dotnet run -c Release --project tools/Aml.StageEval -- second-look-replay <replay.jsonl> embedding=<model-directory> [out=<output-directory>]
```

Use the directory containing `tokenizer.json` and `onnx/model.onnx` with its external weights. Each input line represents one person. A reply is available only for that person's call kind, question and passage. The kind and question match exactly. Recorded passages use the same length-preserving reading fold as planned passages. The console counts calls and matches, people with mismatches, and agreement on proposed and standing stages. Agreement includes cases where both stages are absent. Differences are measurement results and return exit code 0. A missing input or model returns 2. The self-check uses invented data and runs without a model.

With `out=`, choose a directory outside the repository with no existing `persons.jsonl`. The command creates that file after the run succeeds. Each row contains identifiers, expected and actual stages, the mismatch count and the passage lengths and first differing offset for the first mismatch. Lengths and zero-based offsets use UTF-16 code units.

## Count identity evidence in text

```powershell
rtk proxy dotnet run -c Release --project tools/Aml.StageEval -- identity-evidence --selfcheck
rtk proxy dotnet run -c Release --project tools/Aml.StageEval -- identity-evidence "mixed=$env:AML_MIXED_SET" "news=$env:AML_NEWS_SET" "out=$env:AML_EVIDENCE_TSV"
```

Pass one or more development JSONL files using repeatable `judgment=`, `news=` or `mixed=` arguments. Use `news=` for a known news or press-release corpus. For `mixed=`, the stage-training rule classifies a document as a judgment when a line contains exactly 主文 after removing whitespace. Other documents count as news. Each input document supplies `doc`, `text` and `people`. Each person supplies `id` and `mentions` (name forms). Where the collection mixes people and organizations, the `PER-` and `ORG-` prefixes of `role` distinguish them. Person-only inputs may omit `role`. The count reads the document and its labelled names in the product's reading fold and keeps document and person IDs as supplied. Duplicate document/person keys cause an error.

Run the self-check before counting. An age counts when the reader attributes it to a labelled name, including a masked name or an age stated at the time of the event. Uncertain readings are excluded.

Choose a new TSV file outside the repository. The console and file contain the same aggregate rows. Each row gives the source and name-mask group, metric, total units, units with evidence, and their fraction. A unit is one labelled person in one document. A share with a zero denominator is empty. The overall count and each source and mask group use their own denominators. For the count of distinct evidence kinds, full and masked identity numbers together count as one kind. Two fixed stand-in ID numbers preserve the full-vs-masked distinction without retaining any original number, and isolated party-header fields are tested beside a neutral name so an anonymised form cannot supply a gender on its own. The command runs locally and loads no model.

## Replayed language-model answers

`ReplayStageReader` returns `null` (printed `-`) when an answer is absent or not a defined `LegalStage` (such as `MISSING`), never `UNKNOWN`, so a missing call cannot produce a unanimous vote the measured run never had.

## Measurement boundaries

This console runs the stage vote through the Case source condition with an ONNX classifier and replayed language model answers. A set absent from the measurement root is skipped. Every present set needs its answers file. Held-back sets emit aggregate counts only. Fresh-pool failures report only the exception type to keep paths, document identifiers and input text out of logs. All working files stay outside the repository.
