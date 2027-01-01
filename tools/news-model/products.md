# Measure financial product mentions
Start with the agreed labels from [product labelling](../labels/README.md). Keep all documents and snapshots outside the checkout.

## Financial product corpus

Run `python -I -X utf8 tools/news-model/product_counts.py --rows <documents.jsonl>`
for aggregate candidate counts. The glossary pass checks quoted names, explicit code
patterns and common token names. Add `--cache <evaluator-documents.jsonl> <tags.jsonl>`
only for the matching prediction cache. An uncached span counts as unavailable.

## Product register lookup

Run from the repository root on Windows with Python and curl.exe. Both directory arguments
belong outside the checkout. Use a new snapshot directory for each collection.

```text
python -I -B -X utf8 tools/news-model/product_registers.py selfcheck
python -I -B -X utf8 tools/news-model/product_registers.py download <snapshot>
python -I -B -X utf8 tools/news-model/product_registers.py measure <snapshot> <product-labels/round-02>
```

Each data.gov.tw dataset supplies its own CSV link and must report licence 1.
The downloader makes one attempt per file (32 MiB, 45 seconds), follows one redirect
for Land Bank short links and stores only distinct product aliases with attribution in
each JSON. After an interruption use `download <snapshot> --resume` for missing files.
Keep the attribution with the aliases under the [open government licence](https://data.gov.tw/license).

Names and codes need two non-space characters. Check the ISIN digit. Match complete aliases at ASCII word edges, allowing adjacent Chinese. Keep source offsets through folding. Prefer the longest overlapping span, then the leftmost. Count each tied kind once per span.

Measure exact PRODUCT offsets and kind on complete-agreement train and dev rows only.
Linked identifiers alone do not earn credit. A false match counts once per span and kind,
then once per contributing register and role in the length breakdown. Length excludes spaces.
An uncovered kind has no loaded source. For covered kinds, a below-minimum mention or
proper substring of a same-kind name is a short-form proxy. An exact entry lost to a
boundary or overlap counts as other. Remaining misses count as absent from that kind.

## Product reading with Gemma

Use external directories for all inputs and results. The [Colab runner](../colab/README.md)
needs its signed-in container and AML_COLAB_HOME. Package an eligible round once under
a fresh job name. The job contains the fixed [label brief](../labels/product_labels.py),
an empty-answer example, text, split and hashed keys. Labels stay on the host.

```text
python -I -B -X utf8 tools/news-model/product_score.py --selfcheck
python -I -B -X utf8 tools/news-model/product_ollama.py <round> <job>
python -I tools/colab/colabjob.py package <job> <name> --alive infer.py
python -I tools/colab/colabjob.py check <name>
bash tools/colab/run_job.sh <name> L4 <download> --require-file=out/config.json
python -I -B -X utf8 tools/news-model/product_score.py <round> <download>/out
```

The same prompt runs train first, then dev, only on complete agreements. Each text gets
one request to the VM's Ollama, up to three attempts for transport errors or empty
answers. A saved missing answer stays in the denominator. A missing result file means
an incomplete download. Reproduce scores from the download without repeating inference.
Append `--long-context` to the product_ollama.py command. This raises the
context from 24,576 to 65,536 tokens. The prompt and 4,096-token output cap stay fixed.

Exact matches consume both items first. Then pair remaining items one to one by identical
offsets with differing kinds, then by intersecting offsets. Both directed endpoints must
qualify for a link. Exact links also require the link kind and endpoint labels and kinds.
Each tier maximizes pair count. Matched items count under the agreed kind. Unpaired
predictions count as false under the predicted kind. Identifier spans and their links
are separate. A malformed answer counts once per document, with separate counts for
non-JSON, bad spans (including unaligned quotes) and bad links. Only valid items score.
One document is sent per call. Either a single JSON object or a one-element array with
that object is valid. Both require the exact document key and both lists. The scorer
reports single-object responses separately.
An empty document has no agreed product. Its rate counts false mentions per 100 documents.
Omitted counters are zero. Timing includes model load and retries. The per-kind document,
error and timing columns use documents with that agreed kind. A document may enter
several such groups.
