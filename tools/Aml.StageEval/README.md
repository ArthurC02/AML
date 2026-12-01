# Replay the second look

Run the product's second look on a development replay with the measured ONNX embedding model and recorded language-model replies.

```powershell
rtk proxy dotnet run -c Release --project tools/Aml.StageEval -- second-look-replay <replay.jsonl> embedding=<model-directory> [out=<output-directory>]
rtk proxy dotnet run -c Release --project tools/Aml.StageEval -- second-look-replay --selfcheck
```

Use the directory containing `tokenizer.json` and `onnx/model.onnx` with its external weights. Each input line represents one person. A reply is available only for that person's exact call kind, question and passage. The console counts calls and matches, people with mismatches, and agreement on proposed and standing stages. Agreement includes cases where both stages are absent. Differences are measurement results and return exit code 0. A missing input or model returns 2. The self-check uses invented data and runs without a model.

With `out=`, choose a directory outside the repository with no existing `persons.jsonl`. The command creates that file after the run succeeds. Each row contains identifiers, expected and actual stages, the mismatch count and the passage lengths and first differing offset for the first mismatch. Lengths and zero-based offsets use UTF-16 code units.
