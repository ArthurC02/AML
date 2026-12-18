# news-model

Prepare, train, export and measure the NER and event models used by `OnnxNewsModel` (`NewsModels:Directory`, or `AML_NEWS_MODELS` in tests). See the [models and acceptance gates](../../docs/plan/model-training.md#news-models).

Run `prep.py` from the repository layout so it can import the [shared label text helpers](../label_text.py). The packaged Colab trainers consume the resulting rows.

The data holds real names. It stays outside the repo; the scripts print counts and hashes only. Run Python isolated
(`python -I -X utf8 ...`).

## Scripts

| Script | Does | Reads | Writes |
|---|---|---|---|
| `prep.py [--round r12\|r11] [--out DIR] [--train-only]` | labels to rows, mirroring `EventQuestions.Asked`; the split is fixed (`DIR/split.json` must exist) | label dirs of the round, source texts | `DIR/{ner,ev}-{train,dev,test}.jsonl`, `split.json`; stdout = `stats.txt` |
| `build_job.py ev\|ner <name> ...` | a job folder for `tools/colab`, checked (label set, parent rows, every row through the job's reader) | a round dir, start model, `--parent` job, `--add` rows | `AML_COLAB_HOME/job<name>/` |
| `event_balance.py <job>` | counts row and document support and computes pairwise correlations | prepared event job | aggregate JSON on stdout |
| `train_ev_reviewed.py` (+ `train_ev.py`, `event_pooling.py`, `gpu_smoke_reviewed.py`) | EV: continue a CLS checkpoint, asked name masked in half the rows; per-epoch dev arrays, last epoch kept | job `data/`, `models/` | job `models/ev/` |
| `train_ner_document.py` (+ `train_ner.py`, `ner_document.py`) | NER: document-role head on a frozen encoder (`train_ner.py` trains the encoder itself) | job `data/`, `models/` | job `models/ner/` |
| `export_one.py <model dir> <out> [aml_input]` | ONNX opset 17 (+ `document-roles.onnx` for NER), config, vocab; checks ORT against torch | native checkpoint | `<out>/` |
| `measure_dev.py ner\|ev <model dir> <out> [--split test --dev-metrics F]` | primary NER / event gate on native weights; test only behind a passing dev record | `data/`, `models/bert-base-chinese` of the cwd | `<out>/<model>-<split>-metrics.json` |
| `score_rows.py <model dir> <rows.jsonl> [thr]` | row-level F1 of an event model on a rows file (made-up or held-out rows) | | stdout |
| `e2e.sh <tag> [pair]` | the strict and working end-to-end measures on both dev sets at 0.40 (builds and runs `tools/Aml.NewsEval`) | documents in `AML_EVAL`, the pair | dumps in `AML_EVAL`, stdout |
| `gold_merge.py dev\|dev2 <dump> [thr] [fixdir]` | scores an evaluator dump against every labelled event (strict, fragment, written-name measure) | labels, split | stdout |
| `score_role_event.py dev\|dev2 <dump.pv> [--profile <dump.tsv>]` | Profile-person gate, strict person/role/event F1 and historical recall at 0.40; omit `--profile` for the strict score alone | evaluator dumps and gold | stdout |
| `selfcheck.py` | asserts on `prep`, `build_job`, `paths` helpers with made-up inputs; no data, no GPU | | `selfcheck OK` |

`build_job.py ev --include-case-only` appends unnamed case-only train rows with loss on case-step heads. For partial supervision, list unresolved, active, nonpositive heads in the train row's `unknown_heads`; the builder validates the mask and the reviewed trainer excludes those cells from loss.

Job templates in `jobs/{ev,ner}/` supply `run.sh` and `job.json` with the training settings and file hashes. Run trainers and scorers from the job folder or `AML_TRAIN` so they find `data/` and `models/bert-base-chinese`. Native evaluation also needs `data/split.json` and rejects experimental predicate, caption and document-context modes.

## Environment

| Variable | Holds |
|---|---|
| `AML_DATA` | `labels/` (v6 ... v12, `review-current/fix`, v10 = second dev set), `judgments/`, `press/`, `news/` |
| `AML_TRAIN` | `data-r11/`, `data-r12/`, `data-dev2/`, `data-synth/`, `models/bert-base-chinese/`, `downloads/`, `measurements/`, `.venv/` |
| `AML_COLAB_HOME` | job folders and packages (mounted at `/home/colab` in the colab container) |
| `AML_EVAL` | the working folder of `tools/Aml.NewsEval`, outside the repo: its documents (`dev.jsonl`, `train.jsonl`, `evids-dev.jsonl`) and the dumps it writes |
| `AML_PY` | interpreter used by `e2e.sh` (default `AML_TRAIN/.venv/Scripts/python.exe`) |

Packages: `requirements.txt` (pinned), installed in the venv `AML_PY` points to. Jobs run through
[tools/colab](../colab/README.md) (its prerequisites: the `colab` container signed in with your own account), on a T4.
`e2e.sh` needs `bash`, the .NET SDK of `global.json` and the evaluator's documents in `AML_EVAL`. The evaluator itself
is `tools/Aml.NewsEval` (built by CI with the solution); `e2e.sh` builds it from this checkout.

## The evaluator, tools/Aml.NewsEval

`dotnet tools/Aml.NewsEval/bin/Release/net10.0/Aml.NewsEval.dll <pair dir> <split> <mode> [key=value ...]` runs the
repository's [OnnxNewsModel](../../src/Aml.Infra/PublicTextReading/Onnx/NewsModels/OnnxNewsModel.cs) and
[NewsModelReading](../../src/Aml.Core/PublicTextReading/NewsModels/NewsModelReading.cs) over annotated documents and prints counts and rates only. Its working
folder is `out=<dir>`, else `AML_EVAL`, outside the repo; it refuses to start without one. The split (`dev`, `train` = the
second dev set, default `test`) selects `<split>.jsonl` in that folder unless `docs=<file>` is given; every relative
path argument (`dump=`, `stageout=`, `rowdump=`, `fpout=`, `fnout=`) and `net-ids.json` are written there, so pass the
pair and caches as absolute paths. Run `--help` for the console syntax. Modes include `e2e` (what `e2e.sh` runs), `profile` (each labelled suspect in turn as the
Profile person), `stage` (the rules' legal stage against the annotated one; `stageout=sg-<set>-r17.tsv` writes the rows
`tools/stage-model/score.py` reads), `idents`, `stated`, `frag`, `tagcache`, `ids`, `evids`, `rowdump=`, `bench`, `read`.
The `stage` diagnostic calls every ruling rule to count disagreements. Keep its
trace in the same order as `RulingReading`, which stops at the first answer.
In `e2e` mode, `identities=<file>` writes entity roles, hashed name forms, scoring IDs and event offsets and probabilities as JSONL.
To score a frozen annotation revision, add `profile-members min=0.4 dump=profile.tsv` to the evaluator's `profile`
mode and pass that TSV with `--profile` to `score_role_event.py` alongside the same pair's strict `.pv` dump.
Set `AML_DATA` to the frozen label root. The Profile-person gate uses the evaluator's recorded group of party IDs
and the selected revision's labels. The strict score uses the union of typed links in both case scopes and a
separate prior marker per party. Historical recall separately counts recovered prior-only typed keys and prior
markers, without inferring a case scope for the reader's typed prediction.
An event marked `"undetermined": true` carries uncertain ownership for its party. In each scoring view a key
supported solely by such an event contributes nothing whether emitted or absent. Definite evidence for the
same key takes precedence, including after Profile aliases or KYC case facts are grouped.
The evaluator compares Core names, identifier values and quotes in the product’s length-preserving reading fold.
Annotation IDs and exact gold event ownership stay as supplied. Cached tag spans are selected by document ID;
legacy event entries are matched by folded mention and sentence. The fragment scorer folds archived text before
looking up a predicted name hash. Quote offsets still index the source’s UTF-16 text. To check cached lookup,
quote locations, descriptor scoring and KYC roles on invented documents, run
`python -I -X utf8 tools/Aml.NewsEval/selfcheck.py <Release Aml.NewsEval.dll> <aml43-pair>`.

Use `kyc=dev` or `kyc=dev2` with `labels=<dir>` and `min=<threshold>` for the separate KYC measure. Without a mode it reports the tagger and the events per row. `cached` reads tagger spans and event answers through
`cache=<dir>` (`tags-<split>.jsonl`, `evcache-<split>.tsv`; new answers are appended).

### Which people do the frozen answers distinguish?

Run `python -I -B -X utf8 tools/news-model/owner_probe.py dev profile.tsv` (or `dev2`)
with the same label root and Profile dump as above. All counts use the Profile gate's
union of current and historical labels. Unknown-only keys are ignored when scoring.
Only the seven stated procedures from [WI-07](../../docs/plan/model-training.md#news-models)
already emitted somewhere in that document may change. All other answers stay fixed.

- `add_only` and `remove_only` test separate retrieval shortcuts. Hide the target procedure.
  Within a document find the other Profiles with exactly the same nonempty set of remaining
  procedures and the same prior flag. Try adding a missing answer if every such peer emitted it,
  or in a separate comparison dropping an answer if none did. Require at least one peer.
  All queries use original predictions, including unscored answers. Agreement alone supplies
  no textual evidence of participation or exclusion.
- `oracle` uses the answer key to bound F1 when a group must receive a single decision.
  Group by document, target procedure and original yes/no (`document`), then subdivide
  by the other six procedure flags (`steps`), also the prior flag (`steps_prior`), all
  remaining predictions (`all_labels`), or each Profile separately (`individual`).
  A mixed group contains scored keys both in and outside the reference. These are scoring
  differences, not proof of explicit exclusions. The best group subset is a prefix by
  decreasing reference-positive fraction. Adding a group increases F1 exactly when that
  fraction exceeds half the current F1. These optimistic ceilings use gold even within
  a document and must never be reported as model performance or used for training.

### Offline comparison of retrieval on frozen event questions

`owner_hybrid.py` needs Python 3.11+, the pinned 417 traces, 280 evaluation
texts and Profile dumps under `AML_TRAIN/measurements`. The file called
`train.jsonl` there is the pinned dev2 evaluation copy. Set `AML_DATA` to
the revision 09 root and `AML_EMBEDDING_DIRECTORY` to the local EmbeddingGemma
directory in [the notices](../../THIRD-PARTY-NOTICES.md). The first command
needs numpy, tokenizers and onnxruntime. Keep the new ledger outside Git.

```text
python -I -B -X utf8 tools/news-model/owner_hybrid.py <new-ledger>
python -I -B -X utf8 tools/news-model/owner_hybrid.py <ledger> --verify <printed-sha256>
```

Before opening reference labels, rank the person's own sentence questions and
uniquely located table quotes, taking the maximum cached event43 score per
span and procedure. Use the first observed primary form by position (then
lexical order), falling back to the first observed alias. Skip a Profile when
either the form or questions are absent. Each of the seven queries gets one
span per method, including queries with no positive answer. Compare maximum
score, literal matches (one point per distinct procedure phrase present plus
one for the form), cosine similarity for form and phrases against the span
(768 dimensions, 256 tokens, batches of 32 on CPU), and equal reciprocal rank
fusion of lexical and cosine ranks with constant 60. Ties share the best rank,
then the earliest span wins. The budget counts selected spans, not CPU time.

The second command checks hashes, spans and cached scores and scores the
frozen choices. Regenerate to check ranking itself. Append the stated type
only at a selected raw score of at least 0.40, even if product aggregation had
suppressed it. Keep the original Profile outputs, score all event labels and
ignore only unresolved-only keys. This experimental relaxation can introduce
false positives. Maximum score controls for relaxing the gate without semantic
search. No new attribution or case check is made. The all-person reader and
its historical recall are unchanged. Run `selfcheck.py` for synthetic cases.

### Does a named sentence help with an unnamed procedure?

Run `owner_context.py` after 421 using its original
`AML_TRAIN/measurements/wi07-421/ranks.json`, the frozen 417 and 280
inputs, revision 09 and the retained `measurements/aml43-pair`. All
paths and ledgers with data stay outside Git. The first step needs
.NET 10. Verification with `--audit` also needs numpy and the original
label tree containing revision 09 and the v4/v5 near-duplicate groups.

```text
dotnet build tools/Aml.NewsEval/Aml.NewsEval.csproj -c Release
python -I -B -X utf8 tools/news-model/owner_context.py <new-ledger> --dll tools/Aml.NewsEval/bin/Release/net10.0/Aml.NewsEval.dll
python -I -B -X utf8 tools/news-model/owner_context.py <ledger> --verify <printed-sha256> --audit
```

For the hybrid and highest-score spans, use the same form as 421.
If absent from the span, choose the nearest disjoint sentence where
each occurrence of that form is clear of every other Profile's recorded
forms. Ties by gap in code points go to the earlier sentence. Other
names or aliases can still occur. Keep that form fixed. Compare:

- `cached` uses the original score on the span. `eligible` limits
  those additions to the paired subset with all four inputs usable.
- `single` rereads the span alone. `name_only` reads the named sentence
  alone. `source` and `reverse` join the two with a newline in document
  order and reverse order respectively. They may be far apart.
  `order_flip` counts disagreements at 0.40. The name-only and flip
  rows are diagnostics even when scored as additions.
- `both` requires both orders. `controlled` also requires a below-floor
  name-only answer, so the named sentence cannot on its own give the
  label at 0.40. `confirmed` additionally requires the 421 cached score
  to reach 0.40. Every variant keeps all original product predictions.
  None proves participation or current-case scope.

The private `eventpairs` pipe sends ASCII-escaped triples from memory
to the local event43 reader and returns threshold bits only. It skips
an input if folding changes a mention marker position or the crop
or token limit could truncate the input. Verification binds the frozen
bits to the ordered input digest and row plan and reruns 421 checks.
A fresh generation checks inference itself.

The audit recreates 407's family assignment from the development copies,
checking the hash against the original assignment, and 412's uniquely
located current triggers on missed keys. Coverage means the selected
span holds the exact trigger. For context variants only usable pairs count towards coverage.
Recovery also requires adding that key.
The paired percentile interval resamples whole families, 10,000 draws
(seed 421) per split and pooled. Fold counts and intervals are diagnostic
on reused development sets. Only Profile outputs change in this replay.

### How far can another ranking take the same candidates?

The same `--verify ... --audit` command reports the overlap of 421 hybrid
and 422 highest-score confirmed additions as pairs of correct and false
counts. `combined` adds either to the product baseline, counting shared
keys once. Its interval uses the same family draws as 422. No single
span represents a union, so it has no trigger coverage row.
`new_after_confirming_both` counts additions unique to hybrid when both
rankers require confirmation.

The three `oracle` rows use the reference to discard every wrong addition
while retaining **all** baseline outputs. They bound the union, any
ranking over 421's own eligible cached spans at 0.40 (maximum score
includes every eligible key), and all seven stated types without the
score restriction. These are optimistic bounds, never model results.
For each bound `remove_fp` and `recover_fn` give separate minimum numbers
of further perfect corrections needed to exceed 0.95. A null means that
even correcting all errors of that kind alone would fall short.
One removed false positive closes 19 units of the strict inequality
`2 TP > 19 (FP + FN)` and one recovered miss closes 21.

### Local trigger and competing-person contrast

`owner_local.py` tests additions and retractions. It uses the same local
runtime, pinned development data and frozen retrieval ledgers as 422.
Keep the new ledger outside Git. Scoring requires numpy.

```text
python -I -B -X utf8 tools/news-model/owner_local.py <new-ledger> --dll tools/Aml.NewsEval/bin/Release/net10.0/Aml.NewsEval.dll
python -I -B -X utf8 tools/news-model/owner_local.py <ledger> --verify <printed-sha256>
```

Using a fixed experimental cue list, ask event43 about each recognized
Profile form in the cue's clause. Use the first eligible form per Profile,
at least two characters and clear of other Profiles' forms and of the
cue. If the clause has no Profile form, include the preceding clause
only across a single comma. Ask once more after deleting the cue.
Use the same 0.40 threshold and input limits as 422. The second input
is a perturbation, never a source citation.

- `combined` reproduces the 424 union. Every comparison below starts
  there. `local` adds a positive answer, `sensitive` additionally requires
  a negative after deletion, and `direct` also requires a form in the
  cue's own clause. Abstain on competing certainties in each comparison.
- `bridge` considers labels outside the seven steps. For a label and
  Profile, select the nearest non-overlapping form and trigger in
  distinct clauses within a 460-code-point window. Break ties by
  earlier trigger then earlier clause. Keep the complete text from
  the first clause through the last, subject to 422's stricter model
  input limits. Require the same positive to negative change after
  cue deletion. `extended` tests these and direct candidates together.
  These longer windows were tried after examining the local results.
- `withdraw` challenges original product outputs only. Every supporting
  question at the raw floor must have exactly one recognized cue of
  that type. Its own clause must name only one other Profile, with no
  detected group expression in the sentence. The rival's answer must
  switch off with the cue removed and the original person's answer
  must be negative on the intact clause. A positive local answer
  elsewhere, table support, no floor support or prior marker blocks
  withdrawal. `both` combines this challenge with `sensitive`.

Two post-hoc controls use only the original sentence scores outside
the seven procedures. `other_floor` adds any stated type at the floor
except the prior marker, preserving any existing certainty.
`other_unanchored` limits this to keys where all supporting questions
are whole-case, unrestricted and from unanchored entities outside
the many-suspects condition. These controls were chosen after seeing
the error distribution and do not establish a decision rule.

A second post-hoc comparison reproduces the 425 withdrawal test.
`blanket` drops an original seven-step key when 422's highest-score
span has a usable pair and neither order is positive. `indirect`
additionally requires support at the floor, all of it carried or
limited whole, with no explicit form, table or positive local answer.
`direct_indirect` combines that withdrawal with `direct`. `guarded`
also adds `other_unanchored` candidates where the combined and direct
answers leave the type open. A lower-volume comparison, `conservative`,
starts at the product, adds only 422's confirmed fusion candidates and
the direct local candidates, then applies the same indirect withdrawals
using the highest-score arm. These variants use no reference features
but were chosen on the same development splits used to report them.

The locations report checks how often the tested cues overlap or exactly coincide
with a reference trigger on a remaining missed key. It uses 412's
unique alignment, includes prior typed events for full-gate scoring
and leaves the prior marker out of location matching. An exact cue
on the same key does not establish who underwent the act.

The script scores every Profile key, prints changes versus the union
as correct and false additions then correct and false removals, each
split between the seven steps and other labels. Intervals resample the
same case families as 421. The vocabulary, punctuation boundaries and
group check are incomplete. A local mention may perform or report an
act or belong to a different case. Neither a negative model answer nor
a cue deletion supplies explicit exclusion evidence. These comparisons
are development diagnostics only.

### Prior-case controls

Append `--prior` to the local contrast **verification** command. This
uses 426's frozen ledger, with no new model calls. For the guarded arm
`owner_prior.py` separates the prior marker from a typed event present
only in an earlier case. A type and certainty supported in both cases
on the same Profile is outside the prior-only denominator. Check
whether the Profile had a question covering any uniquely aligned
reference trigger and whether any Profile reached the 0.40 floor on
that label in a covering sentence. Overall floor counts include table
support, which gives no sentence location. A sentence may contain several
acts. Coverage does not identify which one the model answered.

Four exploratory controls only challenge a predicted marker. Keep it
if there is no support at the floor or any supporting table. Otherwise
test retaining it when any supporting span contains a recognized form
for the Profile (`named`), contains a prior cue from 426 (`cue`), or
does either (`named_or_cue`). `joint` requires a supporting span shared
with an emitted typed label at the floor for that Profile. Freeze
these comparisons before loading the reference. Report correct
markers lost and false ones saved by family and full Profile counts.
No marker creates or withdraws a typed event. None of these tests
proves a procedure happened to that person in an earlier case.

### What changing the score floor could achieve

Append `--limits` to the verification command above. It includes
`--prior` and reads 417's sentence scores for the seven stated
procedures. It keeps 426's guarded arm as the comparison throughout.
No table scores or new inference. Freeze the maximum per Profile and
label over sentences, and membership in each comparison, before
joining the reference. An unpredicted stated label stays out if that
Profile already has another certainty of the type. Unresolved-only
keys are removed at scoring.

- For missed prior-only keys in these seven types, report score bins
  (inclusive lower endpoints) for the maximum and separately for
  questions covering a located prior trigger. In the latter case take
  the highest score, earlier span first on ties. Compare to the highest
  score for a different Profile on exactly that span and type. A peer
  need not be the correct person. A covering question can include
  other acts. No score or answer moves between people.
- `lower` only adds missing labels with a maximum between the printed
  cut (inclusive) and 0.40 (exclusive). `marked` also requires the
  existing prior marker for the Profile. These are sensitivity checks,
  leaving all other answers intact.
- `oracle` reports the highest **full Profile F1 on that split** for
  three increasingly permissive ways to replace all scored seven-type
  answers. Use one cutoff per type (1), also split by guarded prior
  marker (2), then also by whether guarded emitted the key (3).
  Predictions without a sentence score stay fixed. A cutoff may keep
  everything or nothing. Equal scores in a group always move together.
  Only (3) can always recreate guarded. The last comparison recomputes
  (3) after dropping any families with prior-only typed misses.

At a proposed F1 of n/d, maximizing `2d TP - n (gold count + predicted
count)` separates by group. For each group take its best descending
prefix, shortest on a tie. Update n/d to the resulting full F1 until
the maximum difference is zero. Each change strictly improves the
ratio over a finite set. These bounds use the answers on purpose.
They neither estimate performance on unseen cases nor set a cutoff.
No fitted settings or individual predictions are written.

### Sensitivity to how a person is named

`owner_spellings.py` uses the same event43 reader at 0.40 and the
same frozen inputs as 426. It requires the original job43 training
sources as in the next section and the Python environment of 426.
Keep the answer file outside Git. It stores an input digest and
answer bits only.

```text
python -I -B -X utf8 tools/news-model/owner_spellings.py <new-ledger> --dll tools/Aml.NewsEval/bin/Release/net10.0/Aml.NewsEval.dll
python -I -B -X utf8 tools/news-model/owner_spellings.py <ledger> --verify <printed-sha256>
```

On development sentences from 417, require at least two Profiles,
each with exactly one recognised interval in that sentence, a form
of at least two characters occurring once, clear of every other
Profile's intervals. Leave all ineligible forms unchanged. In source
order assign distinct prefixes (甲, 乙, …) followed by 某 to fill
each original length in code points, then rotate the prefixes by
one place for the second control. Avoid prefixes already followed
by 某. Ask the same position for its own spelling in each version.
A change can reflect tokenization, the query prefix or other forms.
It does not show which person underwent the procedure. A form may
include a role word. The altered sentences are never citations.

As a separate check on seen training material, repeat this test
on 431's real training pairs. Collapse duplicate rows and exclude
a spelling if its label sets disagree within a document and exact
sentence. Require one literal occurrence of each
form, at least two characters each, no overlap, different prior
markers and a shared stated label among the seven steps. Replace
only that pair. Exact means the prior marker on its original side
only and each shared label positive on both sides. A row does not
link the prior marker to a particular procedure. Counts over pairs
are dependent within a document and do not estimate performance on
new cases.

Freeze the development responses before scoring. Skip comparisons
with any unavailable read. Against the full guarded output of 426:

- `original` adds positives on the unaltered sentence. `rotated`
  requires both synthetic versions to agree on a positive at that
  position. `stable` requires all three. Each variant preserves
  existing certainty and abstains on competing new certainties.
- `withdraw` challenges retained product outputs only. Require at
  least one supporting question at the floor, no table, a positive
  on the original and two negatives on every such span, and no
  tested span where both rotations are positive. `peer` further
  requires another Profile positive in all versions on each of those
  spans. `both` combines the latter withdrawal with stable additions.
  Changing a spelling does not supply exclusion evidence.

For guarded misses, false keys and prior-only misses, report the
total, number asked on any usable sentence for that Profile, number
positive on any version, and number changing on at least one sentence.
Separately check how many prior misses have a usable question covering
a located trigger. Report Profile counts with family intervals.
A correct Profile label does not establish a correct occurrence.
These are offline sensitivity tests only.

### Which occurrence is marked

`owner_occurrences.py` tests repeated forms on the same 417 sentences
and 426 guarded predictions. It uses the same local model and Python
environment as the previous probe, without the training rows.
Build the release console first. Store the input digest and answer
bits outside the repository.

```text
dotnet build tools/Aml.NewsEval -c Release
python -I -B -X utf8 tools/news-model/owner_occurrences.py <new-file> --dll tools/Aml.NewsEval/bin/Release/net10.0/Aml.NewsEval.dll
python -I -B -X utf8 tools/news-model/owner_occurrences.py <file> --verify <printed-sha256>
```

Take every spelling of at least two characters that occurs twice or
more in one sentence. Require all literal occurrences to be recorded
for that Profile, disjoint from one another and from peer intervals.
The private `eventoccurrences` pipe starts from the runtime token
sequence. Retain all mention brackets, remove all brackets or retain
one pair at a time in source order. The query prefix and unbracketed
token content stay fixed. Removing brackets also shifts later token
positions. Skip incomplete, cropped or misaligned inputs. Verify the
all-marked answers against the ordinary `eventpairs` pipe across all
labels before sealing the ledger.

- `original`, `unmarked` and `single` add positives from the ordinary
  reading, no brackets or any individually marked occurrence.
  `selective` requires exactly one positive occurrence in a question
  and a negative unmarked reading. Preserve existing certainty and
  abstain on competing new certainties.
- `withdraw` removes a retained product answer only with nonempty
  floor support, no table and all supporting spans challenged. Every
  repeated spelling tested on a supporting span must be usable and
  challenged. Require the original positive, no unmarked or individual
  positive for that question, and no positive individual reading of
  that key anywhere tested. `both` combines this with `selective`.
- The exploratory `confirmed` arm was added after the first replay.
  Combine withdrawal with additions only where the same question is
  positive both normally and for at least one single occurrence.

The reach arrays give total keys, those tested and those positive
under each of the four addition criteria before certainty checks.
Coverage of a prior trigger requires a tested sentence containing the
located trigger. Count separately those with a positive single on
a covering sentence before certainty checks. Neither the full Profile metric nor sensitivity to
a particular bracket identifies an act. A repeated spelling can
denote different people. This is a development diagnostic only.

### Asset restraint scores and wording

`owner_assets.py` investigates a stated AssetRestraint on revision-09
dev and dev2. Use the same local environment as the occurrence probe,
including its sealed ledger. No training, product change or label edit.

```text
python -I -B -X utf8 tools/news-model/owner_assets.py <new-empty-directory> --dll tools/Aml.NewsEval/bin/Release/net10.0/Aml.NewsEval.dll
python -I -B -X utf8 tools/news-model/owner_assets.py <directory> --verify <asset-sha256> <context-sha256>
```

For every 417 question join the pinned event43 cache on exact sentence,
recorded spelling, primary and explicit flags, seven scores and the
entire above-floor label set. Reject ambiguous joins. Eligibility here
means that the sentence passes the whole-case and case-only restrictions
for a restraint. The ordinary threshold is 0.40. A positive Profile can
come from a different sentence than the one with the reference trigger.

On sentences with a broad cue or strong score, replay the stored query,
replace broad cues outside the name with a seizure verb, and delete
those cues separately. Require ordinary parity on usable inputs. Save
only request hash and bits in asset.json and context.json outside Git.
The three digits in the audit
are ordinary, replacement and deletion. Count questions covering a
located reference trigger for true and missed keys, strong questions
for false calls. A wording change can change the fact itself. Never
treat this sensitivity test as evidence about an act or its owner.

Compare full Profile predictions against 426 guarded. Additions keep
conflicting certainty untouched. All arms affect AssetRestraint alone
except the explicit comparisons with 433.

- `low` and `very_low` add any eligible score at 0.01 and 0.001.
  `rewrite` tests eligible 010 readings and `explicit` also requires
  the name and an asset term in the original sentence.
- With at least one strong support and no strong table, test withdrawal
  if every strong question fails eligibility, if none mentions an
  asset, or if additionally each mentions a potential evidence object.
  `combined` uses the first or third condition. The terms are proxies.
  Neither property nor ownership can be inferred from them alone.
- `context` pairs an unnamed broad-cue sentence with the nearest
  sentence containing a recorded form of that Profile, only if the
  exact query name is there. Distance uses characters, earlier wins a
  tie. Require an eligible negative original, a negative name sentence
  and the two snippets together positive in source order. `stable`
  also requires a positive in reverse order. Skip incomplete triples.
  The context digits mean name sentence, source order and reversed.
  Intervening text is omitted. Joining snippets cannot prove ownership.
- `clause` tests eligible questions with the exact name and a broad
  cue outside the name in the same punctuation-delimited clause.
  `clause_low` also requires 0.01. This measures co-occurrence only.
- `stacked` applies those same withdrawals to 433 confirmed. It is an
  exploratory combination on reused splits. Report family intervals
  and the number of changed families, with no selection on held-back data.

### Cross-procedure support

Run `python -I -B -X utf8 tools/news-model/owner_scope.py` in the
435 environment. It uses the 435 asset ledger and 433 occurrence
ledger to rebuild the exploratory stacked comparison, then freezes
new Profile sets before joining the reference. No model runs.

- `peer` asks if two Profiles have explicitly named questions on
  the same sentence and one of them already has the stated procedure
  and a strong reading there. It tries that type for the other unless
  any certainty of that type is already present. Only the seven types
  from 421 can be added. `linked` additionally requires both people
  to have retained strong readings of a different procedure on a
  separate, non-overlapping sentence in the same document. This
  second sentence may be unnamed. A prior marker alone cannot link
  people. `group` also requires a group term in the target sentence.
- `joint` restricts linked to questioning and arrest, chosen after
  examining development errors. `joint_group` and `joint_word`
  additionally require a group term or a corresponding procedure
  term, respectively. No additions can support another addition.
- `broad` challenges a covered type if none of its strong sentence
  supports contains a corresponding term. `concrete` restricts this
  to search, arrest, detention, bail, confiscation, fine and wanted
  notice. `certainty` challenges negative or requested readings
  without distinct procedure and polarity terms in one clause.
  All three leave asset restraint, tables and keys with no strong
  support untouched. `checked` combines concrete and certainty.
  Combined arms rebuild links after withdrawals and prohibit adding
  back any original key.
- A covered gain has a located reference trigger inside a proposed
  sentence. Shared also requires that exact location, type and
  prior flag on the supporting Profile. A Profile gain alone does
  not establish shared participation. Report paired family intervals
  and counts in the three fixed 407 folds. These are post-hoc
  diagnostics on reused development data, with no rule adopted.

## WI-07 C# development gate

Set AML_TRAIN to the external training root and AML_DATA to the revision-09
directory containing labels/. Run from the repo root.

```text
dotnet run -c Release --project tools/Aml.NewsEval -- wi07 selftest
dotnet run -c Release --project tools/Aml.NewsEval -- wi07
dotnet run -c Release --project tools/Aml.NewsEval -- wi07 live
dotnet run -c Release --project tools/Aml.NewsEval -- wi07 paired
```

The first checks invented cases without a model. The second runs
NewsModelReading.Read with pinned NER20/event43 answers, inferring missing
pairs in memory. The live command runs both ONNX heads from scratch.
Each document gets a fresh model wrapper. The tagger runs once there and
the event head once per distinct (mention, sentence) input, including
questions added by later Profiles. Each Profile and the no-name reading
still go through the entire C# reader independently. No rows are
written. Progress shows completed documents and distinct versus requested
pairs. Both modes verify model, corpus and label SHA-256 and exact development
membership before scoring each split. The inputs are measurements/aml43-pair
and measurements/wi07-280/evaluation under AML_TRAIN. The latter's train.jsonl
is the archived dev2 corpus, checked against the dev list in data-dev2.
No held-back option exists here.

The opt-in paired-evidence check is `wi07 paired`. Use the same revision-09 inputs.
Under `AML_TRAIN/measurements` it needs the pair in `wi07-joint568/ner568-event43`,
the manifest and eight files in `wi07-live536/evidence` and the pinned comparison
file `wi07-live536/reference.json`. The latter combines the original AnyPair
counts, Profile audit and pre-scoring event-set digests. The external
`wi07-live536/ref536.py` verifies the four inputs before packing them.
Every reading goes through the product with fresh model answers. Compare the
whole set before excluding unknowns, the scored Profile labels after excluding
unknowns, and the three counts per reading. A difference or a missing reading
fails the run. Diagnostics use document and Profile ordinals (−1 for automatic)
and counts. Reader input totals include repeated requests across readings.
Agreement establishes parity on these reused development sets only. See the
[measured results](../../docs/plan/model-training.md#news-models) and the
[opt-in configuration](../../docs/feature/watchlist-and-adverse-information.md#paired-evidence-opt-in).
The feature is off by default. Source rights for the complete training corpus
remain unconfirmed. Confirm them before deployment or release approval.

For a full output comparison run `wi07 parity`. It scores fresh answers
and separately runs the pinned-cache path, including its in-memory
fallback for missing pairs. It compares the complete serialized readouts
in memory for every Profile and no-name call, for both the current
product and the earlier procedure-only experiment. Only counts leave memory.
A difference fails the command. The ordinary Profile and strict
numbers in this mode are from the fresh production reader. The
additional evidence counts are experimental. Use `wi07 live` when
the archived answer files are unavailable.

Use `wi07 compare` to score the current production reader and count
Profile additions and removals against the reader before 444, using
identical head answers with the new sentence capability disabled.
It also counts whole readouts that differ from the frozen `reuse`
experiment, then compares events ignoring order and finally compares
only entity, type and certainty. This diagnostic preserves the
product ordering by unrounded probability.

For the original scope and roster experiments below, use 73cb54f5
and 04d13235 respectively. Each experiment uses the product at its
own revision. The current [reader](../../docs/feature/watchlist-and-adverse-information.md#news-models)
already checks separate investigations and counted detention groups.

Use the Profile rows for the gate. Each split must independently exceed
0.95 at 0.40. Pooled F1 is descriptive. The Profile names come from the
same transitive spelling groups as profile-members. Only ProfileName
events count. Revision-09 labels replace embedded event answers. An
undetermined key is ignored only if no group member confirms that key.
Strict counts use a separate reading without Profile names, matching by
form, role and event as in e2e. Identical raw forms keep the first owner.
Distinct forms folding to one spelling across owners are excluded from
the lookup. Historical typed recall excludes
types also seen as current. Each historical owner contributes one prior
marker. Compare all rows before and after changing the reader. Neither
development set provides an independent estimate after method selection.

### Development coverage before improving WI-07

Run `dotnet run -c Release --project tools/Aml.NewsEval -- wi07 diversity` with the same
`AML_DATA`, `AML_TRAIN` and external 407 assignment as [families](#case-families-and-paired-f1).
This uses the two pinned development corpora and revision-09 labels without loading models or predictions.
It checks the data-r12 training ID list and `data-r12/ner-train.jsonl` against pinned digests,
requires the two to agree and rejects a shared development ID. Both development sets have informed design.

Add `export` after `diversity` to write a separate, content-addressed manifest under
`AML_TRAIN/measurements/wi07-diversity/<sha256>.json`. Repeating the command verifies existing bytes.
Keep this reference data private. No corpus, label, membership or product input changes. Each row contains
the 407 document key (first 16 lowercase hex digits of SHA-256 of the UTF-8 name), original split,
group, diagnostic fold, feature counts and review flags. The review key is SHA-256 over the document key,
the Profile anchor ID and the gate label in UTF-8, separated by LF without a trailing LF. Review an
unknown-only key before assigning truth. For an unlocated event check the sentence and trigger against
the source before changing any location. Neither flag alone establishes a label error.

Use `wi07 diversity review` to break down just those flags by available sentence context, with
key, family and unflagged key counts. Append `export` to write a separate private manifest in the
same directory. Join by document key and review key. Each `Context` entry retains its original
`Reason` and the sorted zero-based `Rows` in the pinned label file's events array, counting each
source row once per key even for merged owners. A row can support multiple keys. Review shared rows
together. Do not add family counts across categories.

For each source row, consider every occurrence of the compact annotation in the compact body and
every occurrence of the trigger inside it, including overlaps. The earliest start and latest end must
fit inside one reader sentence, whose text must occur only once. `Placement` is `unique`,
`repeated-phrase` (takes priority) or `repeated-cue` within that sentence. Otherwise it is `missing`,
`cross-boundary` or `duplicate-line`. Different row outcomes give `mixed`. If any row is unresolved,
`Site` stays `unlocated`. Otherwise apply the spelling categories below across the supporting sentences.
A sentence can contain several actors or events. Context provides no ownership decision, no unique
offset for a repeated trigger and no new gold. The original diversity cells and scoring stay fixed.

- Begin with the 407 groups for Profile documents and a separate group for each other document.
  Join transitively across both sets on equal NFKC letters and digits, a shared docket reference or
  at least 18 distinct shared eight-character windows covering at least 18% of the smaller set.
  A shared citation or template can over-group stories. These are conservative groups for comparison.
- Compare each document with the training texts by the same three criteria. Report the strongest flag in
  that order per document. `train.identical` ignores punctuation, spacing and compatibility differences.
  Mark the entire development group as `quarantine` for any flag. Keep original counts and report the
  remaining `unflagged-keys` and `unflagged-cell.*` separately. Review before releasing a group.
  The checks can miss paraphrases, other training sources and shared events.
- Count a key once per Profile and gate label, with historical markers separate. `unknown-only` is excluded
  from the scored keys. A Profile without a confirmed key can still have unknowns. Keep documents with
  no eligible Profile for coverage checks. Each feature row shows count, distinct groups and three fold counts.
- Cross 18 event types with the evidence sentence. `competing` means at least one uniquely located sentence
  contains both a target spelling and another Profile spelling. Otherwise `named` has the target somewhere
  in the located sentences, `unnamed` has located sentences without the target, and `unlocated` has none
  under the same uniqueness checks as `wi07 trace`. The 54 located cells exclude this last review queue.
  `unnamed.adjacent` finds a target spelling in a neighbouring sentence and `unnamed.rival` finds another
  Profile spelling in a located sentence. These flags may overlap. Surface matches cannot establish ownership.
- Assign whole groups first by decreasing number of features with exactly three supporting groups, then
  by decreasing sum of shares of each split's feature totals. Break ties by group digest. Balance the sum
  of squared shares across three folds. Documents, Profiles, keys and unflagged keys each weigh 40.
  Other features weigh 1. For features with at least three groups, an empty fold costs 50 for an event
  type and site combination (including unflagged combinations) and 5 otherwise.
  Greedy moves and swaps stop when neither reduces cost. These are fixed design choices for diagnostics.
  Three groups make three-fold coverage possible. They do not establish statistical adequacy.

Keep the original splits as baselines. Use the manifest only for development analysis. Labels, locations
and grouping information must never become inputs to the reader. Do not use the folds as unseen validation.

#### Ownership contrasts for sampling

Use `wi07 diversity contrasts` to check whether shared and separate trigger locations both have
support. Append `export` for a separate private manifest in the directory above. It retains the
document key, split, family, fold and quarantine flag for documents with eligible groups. Within
each document, group source rows linked to at least one eligible Profile by event type, certainty
and prior flag. Never combine current and historical references just because the type agrees.
`Groups` gives the type, prior flag, pattern, number of distinct confirmed Profiles and zero-based
source row indices in the pinned events array. A group can contribute several Profile keys and a
key can recur in several groups. There is no additional group for the prior marker.

Apply these checks in order.

1. Any undetermined row in a group gives `unknown-only` if there is no confirmed row and
   `unknown` otherwise. Any failed strict trace location gives `unlocated`. Overlapping
   but unequal compact trigger intervals give `overlap`. Keep these groups for review.
2. Union the linked Profiles at each exact interval. `single` means one eligible Profile in
   the document. `solo` means only one confirmed Profile in the group despite other eligible
   Profiles in the document. Absence from a group cannot establish a negative.
3. For multiple confirmed Profiles, `shared` means all occur at every interval, `mixed` means
   at least one interval has multiple Profiles but the sets vary. Otherwise intervals have
   one Profile each. If at least two different Profiles have intervals in the same reader
   sentence, use `separate-same-line`. Use `separate-lines` for the rest.

The first table counts all groups, then unflagged groups, their distinct families and group counts
by original split, followed by the unflagged counts by `NameContext`. For a resolved group, check
each confirmed Profile spelling at each of its own intervals. `local` means every link has a
spelling in that sentence. `adjacent` means at least one needs the preceding or following reader
sentence and all have support within that range. `not-nearby` means some link has neither.
The four review patterns in step 1 stay `unresolved`. A spelling can refer to someone else.

The second table counts distinct unflagged families per non-prior type and pattern
across both splits. Families can contribute to several cells. A zero indicates a sampling gap
to investigate. Matching intervals alone cannot prove shared scope, and different intervals may
describe the same act. Verify scope against the source before making a contrast set.

#### Comparing flagged rows with confirmed rows

Run `wi07 diversity links` with the same inputs as `review`. Append `export` for a separate
private manifest in the same directory. Join by document key and review key. Each entry gives
the review reason, site, relation and supporting rows. `UnnamedAdjacent` is true only for an
unnamed key with a target spelling immediately before or after at least one supporting
sentence. It is a subset of the unnamed count. The table separates quarantined keys and counts
families within each row. Families can occur in multiple rows.

For each supporting row, compare every confirmed row in its contrast group except the rows
supporting this key. A peer is a row, with no guarantee of a distinct owner. The private
manifest keeps each side's zero-based row number and candidate count. Candidates are distinct
compact trigger intervals from every occurrence of the annotation phrase in the body and every
occurrence of the trigger in that phrase, including overlapping matches. These are text positions
only. The strict locations used for scoring do not change.

| Relation | First applicable condition |
|---|---|
| `no-peer` | No confirmed peer remains for that row. |
| `missing` | Either side has no possible interval. |
| `equal` | Both have one interval and it is identical. |
| `possible` | They share an interval and at least one side has multiple candidates. |
| `overlap` | Some intervals intersect but no identical interval exists. |
| `apart-same-line` / `apart-lines` | Each has one interval wholly in a reader sentence. The intervals are disjoint, in the same sentence or different sentences respectively. |
| `apart` | Other disjoint intervals. |

A key with more than one relation across its rows and peers gets `mixed`. Two positions can
describe the same event, and one position can mention multiple people with different outcomes.
Check the source before assigning scope. None of these relations resolves a flag.

#### Comparing the people at two positions

Use `wi07 diversity rosters` with the same inputs as `contrasts`. Append `export` for a
private reference manifest with all documents, original folds, families and quarantine.
It is for source review only. Never give this manifest to a blind reader.

Keep documents with at least two eligible Profiles. Within a document take confirmed
current Stated rows of one type, using the same Profile linkage and exact compact
intervals as `contrasts`. Exclude the entire group if a linked row is undetermined,
has no unique position or has a distinct interval overlapping another. Require at least
two distinct intervals. Union the linked Profile keys at each interval, preserving its
row numbers. Start and End are half-open compact UTF-16 offsets as in
[sentence evidence](#sentence-evidence-with-ambiguous-positions). All indices are zero-based.
Keys match `routes`. `Mentions` gives all reader sentence indices containing a recorded
form of the Profile, by ordinal substring, without resolving the mention.

Compare every unordered pair of sites in source order. Left and Right index the sites.
Equal sets are `equal`, strict inclusion is `nested`. When each side has a key absent from
the other, use `partial` if there is also a shared key, otherwise `disjoint`. `Nonlocal`
lists only keys on one side whose recorded forms are all absent from their own site's
sentence. Check both sides even when the two sites share a sentence. Shared keys cannot
qualify. In particular, a group called `mixed` in `contrasts` can contain disjoint sets if
a site has several Profiles. Keep the one-Profile-per-site comparison separate.

The console splits by quarantine and relation. After total pairs it counts pairs with a
nonempty Nonlocal list, their distinct families, distinct Nonlocal keys and how many such
pairs share a sentence. Pairs can reuse a site, a key or a family. The labels do not prove
that the acts differ, that unlisted people are excluded or that the nearby spelling refers
to the right person. These are candidates to check against the source, never new gold.

#### Trigger wording across families and folds

Run `wi07 diversity wording` with the same inputs. Append `export` for an external manifest
in the diversity directory. It contains the original and proposed counts and a map of
family digests to original and proposed folds. Join to the original export by family. No
trigger strings are written. The proposal is a separate development view. Neither the original
assignment nor the membership of dev and dev2 changes.

For each of the 54 located cells, count keys, families and distinct trigger spellings.
Only confirmed, strictly located rows contribute. Compute the site per Profile and gate label,
then take just the spellings from sentences with that site. For example, a competing key cannot
borrow a trigger from another sentence that only names the target. Compare spellings ordinally
after the same length-preserving compatibility folding and whitespace removal as trigger
location. Surface differences need not be differences of meaning or syntax.

Report all families and unflagged families separately. In each, show both the original
coverage definition and `CurrentStated`, which keeps only non-prior Stated rows and recomputes
the site on them. A key can move to another site or lose all support under this restriction.
Do not add the panels together.

- `FamilyPairs` counts the largest set of family and spelling pairs with no repeated family
  or spelling. `FoldPairs` does the same for folds and spellings. A single family with many
  wordings cannot supply multiple pairs. Three fold pairs require one different spelling from
  each fold. This does not require those spellings to be absent from the other folds.
- Starting from the original assignment, try swapping one family for one, or two for two,
  between folds of the same split. Only unflagged families with at least one eligible Profile
  and a single split can move. Match the two sides in documents, Profiles and keys. This
  preserves these totals and their unflagged totals in each split and fold.
- Enumerate single families in digest order, then pairs in that order. Group bundles by
  split, document, Profile, key and family counts in first-seen order. Within a group, try
  lower to higher fold in bundle order. Restart at the first accepted swap. Require a new
  three-fold pairing in at least one unflagged current Stated cell. Never decrease the
  number of occupied folds of any original cell within a split (including unlocated and
  unflagged variants), nor the occupied folds or fold pairs in any of the four panels.
  Stop when no such swap remains. This local search does not prove optimality.

The proposal measures variety in known development material. It confers no evidence of
ownership, independent validation, label quality or score improvement.

#### Wording gaps after leaving out one family

Run `wi07 diversity gaps` with the same inputs as `wording`. Append `export` for a separate
aggregate manifest. The 54 type and site cells use unflagged families with non-prior Stated
evidence only. Compare original and proposed folds without reassigning any family in either
view. Remove all contributions of one family at a time and recompute the maximum fold and
spelling matching. `WorstPairs` is the lowest count (zero for an empty cell).
`ReducingFamilies` counts supporting families whose individual removal reduces the pair count.

To describe what is missing, consider a hypothetical addition of one independent family
with one spelling new to the cell and different from every other addition. The tool creates
no text or labels. It enumerates the smallest allocations in this unit for each cell.

- `Complete` asks for three fold pairs. `Resilient` also requires three after losing any one
  family, including an addition. A new spelling can cover its fold while existing spellings
  cover the remaining folds. Two additions to a fold suffice even if one is lost, so the
  search checks zero through two per fold. There can be several equally small allocations.
- In the console each digit names the fold receiving one addition. `33` means two in fold 3,
  `3/2` means one in either fold 3 or fold 2. A dash means no additions needed. The export
  uses arrays of alternatives, with `[[]]` for no additions.
- `ReuseFolds` is a separate check for cells with two pairs. Each digit names a fold where
  some spelling already present in the cell could supply the third pair if supported by a
  new family. A dash means no such option or the cell is outside this check.

The counts describe coverage only. They give no statistical sample-size guarantee. Do not add allocations across
cells as if they were distinct cases. Do not select a fold from a new document's wording or
label. Freeze family assignments independently for any future validation.

#### Review order by dependence on unresolved positions

Run `wi07 diversity priorities` with the same inputs as `gaps`. Append `export` for an
external review index. It contains reference information and must never go to a blind
reader. The console prints counts only.

For each unflagged, non-prior Stated cell keep both fold assignments and the original site
of each key fixed. Recompute support twice, without changing the labels.

- `WithoutEqual` disregards confirmed rows linked to a review row by the `equal` relation
  in `links`. Both rows must point uniquely to the very same trigger interval in the same
  document and group. A possible match or partial overlap does not qualify.
- `WithoutGroup` disregards all rows in every group containing a review row. A group has
  one document, procedure, certainty and prior flag. This broader check may affect rows
  at other positions.

Each spelling survives if another row supports it at the original site. Count keys with
at least one surviving form and recompute the maximum fold and spelling pairs. A family
is critical for a cell if applying the first check to that family alone takes three pairs
below three. Joint loss need not imply any single critical family.

The index puts families critical in either view first, then other unflagged families,
then quarantined families. Each includes all its review batches, ordered by document hash
and first source row. Each batch holds the complete zero-based group row list and hashes of
its pending keys. A key must belong to exactly one group. Join to `review` and `links` by
document and key for the reasons and positional relations. Priority measures dependence
of wording coverage on unresolved positions. It establishes neither label error nor shared
ownership. Do not infer a negative example from an unresolved key.

### Overlap between development questions and training inputs

Use `wi07 diversity questions` with the same development inputs. Append `export` to write only
the document key, split, family, fold, quarantine flag and counts to a separate private manifest.
The command checks the pinned job 43 training files under `AML_TRAIN`. It indexes the mention and
sentence from the 173,941 rows left after skipping case-only rows in `data-r11/ev-train.jsonl`
and the 539 rows of `data-synth/train-{a,b,c}.jsonl`. Repeating the latter four times in training
does not change membership. The document-level quarantine stays fixed.

For each reference Profile, replay the first prose batch of `NewsModelReading.Read` with the
pinned job 43 tags. Record input strings and return no model answers. The probe rejects table
rows and omits follow-up questions. It does not use event scores, cached event questions or
model weights. Count distinct (mention, sentence) pairs per document, then sum documents.
`All` includes questions for other people. `Own` requires the mention to be a supplied form
of the Profile in that call. `Literal` compares the reader's pair to the training strings as
stored. `Folded` first applies `TextFolding.ForReading` to the training side too. `Sentence`
allows any mention for the same folded sentence. Document and family hits use `All.Folded`.

For each Profile and current Stated event type with at least one uniquely located supporting
sentence, check only questions on those sentences in that call. `Keys.Asked` requires at least
one such `Own` pair. `Expanded` also allows the names and other forms of every entity marked
`ProfileName` in that call. This tests sensitivity to spelling and entity grouping. It does
not verify who owns an event. For asked keys count any or all supporting pairs in training
after folding, and any matching sentence regardless of mention. An unasked key contributes
only to `Located`. These counts precede tokenization, masking and truncation. They cannot rule
out shared model inputs after preprocessing, related cases, or overlap elsewhere in a document.

### Which questions can contribute to a stated event

Run `wi07 diversity routes` with the same pinned development data and tag caches as
`questions`. Append `export` for a separate private manifest. It includes document and key
hashes, the original assignment and quarantine, counts, event types, sites, reference row
numbers and the checks below. Spellings stay in memory. Never pass this reference material
to a blind reader.

For each Profile, rebuild the first prose batch with entity indices. Check its entity names
and Profile flags, and the complete ordered sequence of mention and sentence pairs against
`NewsModelReading.Read`. Only a question **for an entity marked ProfileName** on a uniquely
located supporting sentence counts. Keep every such reference row of each current Stated key.
For each row, test the first aggregation step (`EventAnswers.Said`) with an isolated unit
answer on invented strings, preserving the relevant flags and the number of distinct entities
asked whole questions outside CaseOnly. No model runs and no answer is assigned to a real text.

When several routes exist, report the first applicable one in this order.

| Path | Meaning |
|---|---|
| Named | A non-whole question with its form written in the sentence passes. |
| Carried | A non-whole question with its form absent passes. |
| Listed | A whole question passes because the entity is a listed defendant. |
| Conditional | A whole question needs an event of the entity's own. A non-whole question exists, with its actual answer unknown. |
| NoAnchor | The same requirement, with no non-whole question for that entity. |
| Filtered | Questions exist but the type is barred even with the anchor supplied. |
| Absent | No question for a linked entity on this sentence. |

For filtered rows, `Limits` lists restrictions sufficient in isolation across the matching
questions. These can overlap. The organisation restriction depends on type. The many-suspect
restriction applies to whole questions with more than five entities asked non-CaseOnly whole
questions. CaseOnly concerns a suspect absent from a sentence naming a suspect without group
wording. The last two restrictions allow only Investigation and Referral. For an absent row
with exactly one linked person who lacks the suspect role, `RoleProbe` repeats question
generation and this check with only that role changed in memory after grouping. Keep it
separate from coverage.

For Conditional rows, `Anchor` checks for a possible source of that qualifying answer.
Require a non-whole question on a uniquely located confirmed row of this Profile, **for the
same entity index** as a conditional route. Its event type must be allowed on that question.
Prefer a current Stated row (`current`), then a prior or qualified row (`other`). Ignore the
separate prior marker. `none` means no such located row. A repeated account of the same
event can supply evidence. This check neither requires a distinct event nor establishes a
prediction. Missing, ambiguous or unlabelled evidence may still provide an answer.

The console summarises each key across all its evidence and again at the key's original site
only. The site uses reference names, which may differ from the forms linked by the reader.
For unflagged documents, `Cells` repeats [the spelling check](#wording-gaps-after-leaving-out-one-family)
on the original folds only. `Through` is inclusive. Absent keeps all evidence, Conditional
keeps the first four paths, Supported additionally requires current or other anchor evidence
for Conditional rows, and Listed keeps the first three paths. Each spelling contributes through
its own surviving row at the original site. `Pairs` counts the maximum distinct spellings on
different folds and `Worst` the minimum after removing any one supporting family. These are
structural checks. Later corrections, alternate evidence, actual scores and correct ownership
remain outside them.

### Sentence evidence with ambiguous positions

Run `wi07 diversity sentences` with the same inputs as [routes](#which-questions-can-contribute-to-a-stated-event).
Append `export` for a separate private development manifest. Keep the reference rows away
from blind readers. Use this view for sentence contrasts only. It keeps the original folds,
quarantine, keys, evidence and anchor lookup. Each evidence row now includes `Placements`,
the sorted distinct candidate trigger intervals, including overlaps. Start is inclusive and
End exclusive, in UTF-16 units after length-preserving compatibility folding and whitespace
removal (`TriggerIndex.Compact`). Sentence is the index in `EventQuestions.Sentences`.
All three are zero-based. These offsets do not address the original source file.

Add a current Stated Profile and type key only when it has no individually located Stated
row, even a prior one. For **every** confirmed current row of the key, require a unique
phrase in the compact document, a repeated trigger within the phrase and all its possible
intervals inside one sentence that occurs once. Check this per row. Ignore undetermined
rows. One placement identifies an original row, multiple placements identify a supplementary
row. Use the row's spelling once regardless of the number of placements. No interval is
chosen for a supplementary row. A sentence naming several people cannot on this basis
pair a person with an occurrence. Keep these rows out of the unique-position comparison,
anchor lookup, training and scoring.

### Which missing names depend on the sentence boundary

Run `wi07 diversity boundaries` on the same pinned inputs as
[sentence evidence](#sentence-evidence-with-ambiguous-positions). Append `export` for
a separate private development manifest. Keep every key and supporting row, original
grouping, fold and quarantine. Each row retains its event index, reader sentence index
and original path. Join to `sentences` on document, key and row. No new questions or
answers are generated for longer spans.

Find the original reader sentences containing any recorded form of the Profile, by
ordinal substring. Keep those mentions fixed. `Local` checks the event sentence itself.
The other flags ask if at least one mention falls within the same span as the event
when ignoring semicolons (ASCII and full-width), line feeds, or both. Retain every
other reader delimiter and check the raw gaps between trimmed sentences. In particular,
a semicolon followed by a line feed still divides the text when only one is ignored.
Never make a new name by concatenating substrings.

For a key, take the union of its rows' flags. `local` takes priority. Otherwise
`either` means either single change suffices, possibly on different rows.
`semicolon` or `newline` means just that single change suffices. `both` requires
ignoring both delimiters together. `remote` means even that leaves the spelling
outside every supporting span. Counts in each category give keys and distinct
families. A family can contribute to several categories. A spelling in a longer span
does not establish identity or ownership, or predict the effect of changing the reader.

### Case families and paired F1

Run `dotnet run -c Release --project tools/Aml.NewsEval -- wi07 families`
with the same inputs as `wi07 compare`, plus the external 407 assignment
at `AML_TRAIN/measurements/wi07-465/fam.json`. This mode compares the
production reader directly with the same pre-444 control as `compare`.
It skips the historical experiments. Only the scorer uses the assignment.

The review froze the document-to-family map for each split using the
components in [owner_audit.py](owner_audit.py). The file contains two
objects (`dev`, `dev2`) keyed by the first 16 lowercase hex digits of
SHA-256 over the UTF-8 document name. Values are the first 12 hex digits
of the 407 family digest. The tool verifies a pinned SHA-256 per split
over ordinally sorted `key=value` lines joined by LF without a final LF.
Missing or extra documents relative to the Profile rotation fail the run.
Keep this file outside the repo. No identifiers are printed.

Each changed family has one row ranked by descending changed Profile keys,
breaking ties by family digest. Replacing only that family's predictions
with the control leaves all its reference events in the denominator.
The row gives added and removed true and false keys and the resulting
whole-split TP/FP/FN and F1. Opposite changes count separately even when
the totals cancel. Unchanged families would give the current F1.

For each split, draw its number of families with replacement 10,000
times, including unchanged families. Start each split in family digest
order with the review's PCG64 stream (NumPy default_rng seed 437).
For each draw sum TP/FP/FN separately for the two readers on the same
sample and subtract control F1 from current F1. The paired 95% interval
uses linear interpolation at the 2.5th and 97.5th percentiles. This
measures sensitivity to these families. An independent check still
requires unseen families. See the [measured results](../../docs/plan/model-training.md#reader-rules).

### Procedure evidence experiment

`wi07 evidence` replays the historical 438 word filter implemented by
[EvidenceProbe](../Aml.NewsEval/EvidenceProbe.cs) in the evaluator.
It uses the original question path with the optional production checks
disabled. Its changes are relative to the pre-444 control. The ordinary
`wi07` command runs the current reader without this adapter. The experiment
rejects inputs with supplied table rows.

For each exact queried spelling and event label in a batch, retain
weak-only evidence and any label with a supported answer of at least
0.40. For stated search, arrest, detention, bail, confiscation, fines
and wanted notices, look for a matching term in that sentence. For
requested or negated events in the vocabulary require a separate
polarity cue in the same clause as the procedure term. Leave unlisted
labels and asset restraint alone. If all strong answers fail, withhold
that label for the spelling before aggregation. Do not change the stored
probabilities. This can affect whole-case anchors and may miss synonyms
or support under an alias. Compare the final Profile keys on both reads
after excluding unresolved-only events. The filter was selected on
development material. Its vocabulary is an experimental constraint,
not a definition of what constitutes evidence.

### Case and seizure scope challenge

`wi07 challenge` compares the unmodified product with two experimental
exclusions after the read. It makes no extra model calls. It uses the
original first sentence batch for each Profile or no-name reading,
without table rows. For a natural-person suspect, take raw answers at
0.40 or above to the entity's spellings for the stated event. At least
one must reproduce the displayed quote, all must fit the event input,
and the quote and every such sentence must meet the challenge.

- Investigation requires a separate-case term in the same clause as an
  investigation term. None of the strong sentences may name the suspect.
- Asset restraint requires both a seized-item term and a seizure term in
  the sentence, without an asset term. The two terms may be in different
  clauses. The vocabulary is in ScopeChallenge.cs.

These tests can suppress a real earlier investigation or a financial
asset described in other words. They were selected on the measured sets.
The production line scores the unchanged readout. The Profile, strict,
historical and pooled counts describe the experimental exclusions.
Changed documents count only resolved Profile key changes.

### Earlier rosters and later group references

Run `wi07 roster` for experimental additions alone, or `wi07 combined`
to try them on the output of the case and seizure challenge. Both compare
against the same unchanged product, on both Profile and no-name readings.
No extra calls to the tagger or event model. No tables or court releases
are eligible for the additions.

For a suspect with a listed event, take the highest strong first-batch
answer to their own unambiguous forms for each missing stated procedure
of the seven. Require a full input and no strong competing certainty
for those forms on that sentence. The sentence must omit this suspect,
occur once and have a unique displayed quote. A complete clause inside
the quote must contain a group expression, a procedure term and another
named suspect who has that stated event with the same quote.

Look back from the action until a boundary term indicating another
case or earlier time. Require both suspects named together in that
window, including the queried spelling. Exclude names used solely as
relations. Both suspects must also have a different stated step with
the same uniquely located earlier quote, excluding prior markers.
The list and the shared step can be in different sentences. Use only
the events already present before this pass. The new event uses the
original query's score and the action quote. RosterProbe.cs defines
the terms. A shared earlier step cannot prove that every group member
undergoes a later individual procedure. The action quote alone does
not show the earlier link. These additions are for measurement only.

### Paired context experiments

Run the same development command with `context`, `scope`, `local` or `reuse`.
These historical experiments still run inside the evaluator.
[ContextProbe](../Aml.NewsEval/ContextProbe.cs) augments the 438
`EvidenceProbe` readout. The delta counts compare against that filtered
readout. The cue lists, group bypass and named-clause experiments were
removed from the [production reader](../../docs/feature/watchlist-and-adverse-information.md#news-models).
They remain here to reproduce earlier comparisons.

- For `context`, consider an unlisted investigation, referral, indictment,
  questioning, arrest, detention or bail for a natural-person suspect.
  Require the suspect's own stated answer at 0.40 on a unique sentence
  within the 200-character quote limit that names none of their forms.
  Exclude query forms contained in other entities' forms. Take the nearest
  sentence containing the queried spelling by sentence index, earlier on
  a tie. The named sentence alone must fall below 0.40 and each order of
  the two together must reach it. Reject cropped queries. Retain the
  original action sentence and its score. Never cite a joined query.
- `scope` also excludes action sentences naming another recognized suspect
  unless a group expression is present. A collective expression alone
  cannot qualify a candidate.
- `local` runs the tool’s named-clause experiment after the scoped paired
  queries. The ten cue patterns in ContextProbe cover the same seven types
  plus search, wanted notices and asset restraint. Require one occurrence
  each of the form and cue, no overlap or rival suspect, and a stated
  reading at 0.40 without a competing certainty in that clause. Deleting
  the cue must preserve the mention and drop the reading below 0.40.
  Retain the original clause and its unperturbed score.
- `reuse` repeats `local` with identical raw inputs served once per
  reading. Only the named-clause controls may spend the saved calls.
  Check the number of distinct head inputs stays at most 1,200.
  Local counters cover all entities in every Profile and strict reading,
  including repeated exposures to an event. The gate counts distinct
  events per person and document.

Each reading, including the no-Profile control, uses only its own detected
entities and queries. Additional questions share the remaining 1,200-pair
budget in reader order. Never replace an existing event of the same type.
The nearest name can refer to another incident. A changed score after cue
deletion is evidence of model sensitivity, not proof of who acted.

### Where the missing Profile events went

Run `wi07 trace` to audit the current product on revision 09. Each Profile
readout must serialize identically with and without the observer. Strict
counts use the ordinary no-name reader. The observer sees only the model
inputs and answers. The scorer uses references after inference and counts
each missing resolved Profile key once, including certainty. It also reports
the two documents with the most misses by rank, breaking ties in corpus
order. No names, text, identifiers or offsets are printed.

Locate the reference phrase once in the article and the trigger once in
the phrase after length-preserving compatibility folding and removal of
whitespace. Require one product sentence containing the entire trigger.
Repeated product sentences cannot distinguish which occurrence was
queried. A historical event can also locate its prior marker. For a key
with multiple candidate sites, use the first applicable row below,
then the highest eligible score, then reference order.

| Category | First prose batch on a located sentence |
|---|---|
| Strong | A complete input for an unambiguous Profile spelling reaches 0.40 for this label |
| Below | Complete input exists but the label is absent or below 0.40 |
| Incomplete | Matching inputs exist but none passes the full input and marker check |
| NotAsked | No input for a spelling unique to one output entity marked ProfileName |
| Unlocated | No uniquely usable site |

For located misses, `locatedHistorical` counts prior markers and types
exclusively historical for the Profile group. `long` means over the
200-character quote limit. `named` means a unique Profile spelling
occurs literally in the chosen sentence. A score on that sentence
cannot establish which occurrence the model read.

`anyStrong` counts misses with a first-batch answer at 0.40 for a
unique Profile spelling anywhere in the article, even if cropped or
about a different incident. The hypothetical best keeps all hits,
recovers all those misses and deletes all false positives. This is an
optimistic limit on reusing those answers alone. Only the ordinary
Profile rows judge the product. No table input is allowed in this mode.

Run `wi07 coverage` on the same cached inputs. This audits the pre-migration
reader with sentence checks disabled. An answer qualifies
at 0.40 before aggregation if its queried spelling resolves to exactly
one output entity, marked ProfileName. For each missing event, prefer
a qualifying sentence containing the literal queried spelling. Next
count an unnamed answer shared by a non-Profile entity with the same
sentence text and label including certainty, then any other qualifying
answer. Count the rest separately by whether a Profile entity exists.
Identical text can repeat. These categories describe available scores,
not a finding that the event belongs to either entity.

On those same keys, otherStrong counts extra false positives if every
omitted qualifying answer were admitted. Both counts exclude unresolved
keys. This is a sensitivity check on final sets, without changing the
model, reader or predictions.

## Rebuild what the retained pair was trained on

The retained pair is NER20 / event43 (`AML_TRAIN/measurements/aml43-pair`).

```bash
python -I -X utf8 tools/news-model/selfcheck.py
mkdir -p $OUT && cp $AML_TRAIN/data-r11/split.json $OUT/          # the split is fixed
python -I -X utf8 tools/news-model/prep.py --round r11 --out $OUT > $OUT/stats.txt   # event43's round (r12: + v12)
python -I -X utf8 tools/news-model/build_job.py ev 43 --start $AML_TRAIN/downloads/aml37/models/ev --rows $AML_TRAIN/data-r11 \
  --dev-rows-sha256 1d720141f848dc7adce13cc2e227f47b0da1f9d2dcd53f23ab4cf50b6679ec0d \
  --parent $AML_COLAB_HOME/job37 --add $AML_TRAIN/data-synth/train-{a,b,c}.jsonl --repeat 4      # job43: 1 epoch, lr 1e-5
python -I -X utf8 tools/news-model/build_job.py ner 20 --start <NER19 encoder> --rows <round dir> --parent-counts 2738 395 293
```

Event jobs verify the packaged dev rows against the [reference revision](../../docs/plan/model-training.md#news-models), including rows copied from a parent. For a deliberate revision, pass its full digest with `--dev-rows-sha256`. The manifest records the digest in `sha256["data/ev-dev.jsonl"]` and marks a non-reference build with `dev_rows_differ_from_reference`. The job43 recipe pins its historical dev rows.

job43's `data/ev-train.jsonl` must hash `8b886560...` and its dev rows `1d720141...` (job37's, byte for byte). A label
edit after a round was built changes a rebuild; compare `stats.txt` and the hashes before training on it. NER20's rows
are the 2026-11-14 round (`AML_TRAIN/snapshots/before-review24-corrections-20261114/data`), which today's labels do not
rebuild. New train-only documents: append their ids to the train list of `split.json` (as for v12), add the
label folder to `paths.ROUND_LABELS` under a new round name.

## Train, export, measure

Training needs the user's yes per run. Small models on **T4**.

```bash
python -I tools/colab/colabjob.py package $AML_COLAB_HOME/job<name> <name>
python -I tools/colab/colabjob.py check <name>                          # ALL OK
```

Set `name` to the packaged job name and `model` to `ev` or `ner`. Require the outputs of that trainer before releasing its VM:

```bash
required=(out/job.json "out/logs-$model.txt" "out/$model/config.json" "out/$model/model.safetensors" "out/$model/tokenizer.json")
case "$model" in
  ev)
    epochs=$(python -I -c 'import json,sys; print(json.load(open(sys.argv[1]))["epochs"])' "$AML_COLAB_HOME/job$name/job.json") || exit 1
    required+=(out/gpu-smoke.log)
    for ((i=0; i<=epochs; i++)); do
      prefix=$(printf 'out/ev/diagnostics/epoch-%02d' "$i")
      required+=("$prefix.npz" "$prefix.json")
    done ;;
  ner) required+=(out/ner/document-roles.safetensors) ;;
  *) echo "model must be ev or ner" >&2; exit 1 ;;
esac
bash tools/colab/run_job.sh "$name" T4 "$AML_TRAIN/downloads/aml$name" "${required[@]/#/--require-file=}"
```

After a successful download, confirm that `colab sessions` no longer lists this job’s `aml$name`.

The download holds `out/ev` (last-epoch weights, `diagnostics/epoch-NN.npz` per-epoch dev probabilities) or `out/ner`,
with `logs-*.txt` and `job.json`. From the repository root, set `pair` to the new pair directory and `download` to the downloaded job directory:

```bash
exporter="$PWD/tools/news-model/export_one.py"
(cd "$AML_TRAIN" && python -I -X utf8 "$exporter" "$download/out/ev" "$pair/ev")
cp -r "$AML_TRAIN/measurements/aml43-pair/ner" "$pair/ner"     # or export a new NER the same way
bash tools/news-model/e2e.sh "$tag" "$pair"
```

`e2e.sh` prints strict person/role/event, fragment and written-name scores for both splits. Native NER scores original witness labels for both seven- and eight-role models under the [acceptance gates](../../docs/plan/model-training.md#acceptance-has-three-gates).
For event rows, run `measure_dev.py ev <model> <out>` in a folder holding the job's `data/` and `split.json`.
Use `score_rows.py` on the reserved synthetic and court rows only at final validation.
The test split only through `measure_dev.py --split test --dev-metrics` after all three dev gates pass.

## Guards

Older appliers, experiment launchers in `AML_TRAIN` and generic preparation can rebuild held-out files or read the
test split on their own: inspect their side effects and pinned inputs before running one. The retained pair is
NER20 / event43; its frozen inputs (paths relative to `AML_TRAIN`) hash:

| Input | SHA-256 |
|---|---|
| `data-r8/ev-train.jsonl` | `ae2af2841d3e737afdf6144cd4bb2bb4a94b692ee22ccb8a1469fca51f93175f` |
| `data-r8/ev-dev.jsonl` | `909ba30ba48996a39c4559ec43da19dd2f29fcc3f306fc4c7d37ebf98c6664b4` |
| `data-r8/split.json` | `ca5d73ccda03f0b18149aeee76c62f04581fbefcbaeb8a2250b0348d522230a9` |
| job43 `data/ev-train.jsonl` (176,097 rows) | `8b88656042d194a305a4fa2f33356ddf7be9830ddb16b6f0e9ab843d988bff94` |
| `data-synth/heldout.jsonl` | `735067244d73e7b1b30dc968ec144acaa752aa81bd8cf79488a607eb6d53ccc8` |
| `data-court/heldout.jsonl` | `9a578359ec7caeb119b2b3f37fc96f43ee4d90d4f1a8bb05615be52d044de44e` |
| `downloads/aml37/models/ev/model.safetensors` (job43's start) | `1b5fb6d8a094c011edb6992e3ce369d53831bf75204b12927963dc5b4c9dee44` |
| `downloads/aml43/models/ev/model.safetensors` | `d14c8be982e1e48877de5ede558cd1010d9b93fbe7c972953d2fbec5d3584304` |
| `measurements/aml43-pair/ev/model.onnx` | `2a21be0c03a3db7a4b7e0cb9953299b369817a1630d997bad2bcd4697c5bd422` |
| `measurements/aml43-pair/ner/model.onnx` | `5fe102bb56cb0a5025c334888f178c0f5ab0940dff7134088affb491d90d9df1` |

The runtime side of the contract is guarded by `tests/Aml.Tests/Integration/PublicTextReading/NewsModelTokensTests.cs` (tokens,
offsets, role adjustment) and `tests/Aml.Tests/Unit/PublicTextReading/NewsModelReadingTests.cs` (context, anchor and caption
behaviour, the same document forwarded). `INewsModel.Events` always takes the source text with the pairs: it
is an inference input for models that use document context, not a decision input, and pair-only models ignore it.

## What is not here

- The evaluator's documents (`dev.jsonl`, `train.jsonl` = the second dev set, `evids-dev.jsonl` in `AML_EVAL`). Which
  script wrote `dev.jsonl` is not recorded, so that file cannot be rebuilt from here; it travels in the data bundle
  (`tools/data`, root `aml-eval`, with the `sg-<set>-r17.tsv` rows; personal data, never git), as does the retained
  pair `aml43-pair` (`ner/`, `ev/`) without its caches `cache/` and `cache-dev2/`, which `Aml.NewsEval ... tagcache`
  rebuilds ([tools/data](../data/README.md#restore-on-another-host)).
- The evaluator folder's other wrappers and scripts (`bothc.sh`, `bothp.sh`, `stage5.sh` for older pairs, one-off
  `check_*`/`audit_*`/`review_*` analyses): no repository tool calls them; `e2e.sh` replaces `both.sh`, and the modes
  above cover the others.
- `data-dev2/` is built by `AML_TRAIN/prep_dev2.py` with older asking rules; only its `split.json` is read here.
- Download receipts (`verify_completed_run.py`), the old launcher `launch_next.py` (it starts Colab itself),
  `calibrate_e2e.py` (tied to an older metrics layout) and the one-off `analyze_`/`apply_`/`audit_` scripts stay in
  `AML_TRAIN`.

### Financial product corpus

On Windows, collect public press releases and enforcement notices from FSC and its three
bureaus with `python -I -X utf8 tools/news-model/fsc_download.py --out <new AML_DATA/product-fsc/round-NN directory>`.
The tool checks robots.txt, sends one request at a time, accepts detail links from the
designated sections, and keeps only article text with a date. Each row in `documents.jsonl`
has an attribution row in `attribution.jsonl`. Keep both files under AML_DATA.

Run `python -I -X utf8 tools/news-model/product_counts.py --rows <documents.jsonl>`
for aggregate candidate counts. The glossary pass checks quoted names, explicit code
patterns and common token names. Add `--cache <evaluator-documents.jsonl> <tags.jsonl>`
only for the matching prediction cache. An uncached span counts as unavailable.

For a deeper fund-and-debt pass, pass `--start-page 3 --focus-fund-debt` and `--prior`
pointing to the earlier documents. The collector starts with the Securities and Futures
Bureau and Banking Bureau, and stops each list after its first page with no new FUND
or DEBT candidate documents. Set the remaining article-page budget with `--limit`.

### Product register lookup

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

The reader folds full-width letters and digits and single-character compatibility ideographs
as in TextFolding.ForReading, ignores ASCII case and collapses whitespace while retaining
source offsets. Names and codes need two non-space characters. ISINs need a valid check
digit. Match complete aliases at ASCII word edges, allowing adjacent Chinese text.
Longest spans win overlaps, then the leftmost. Each tied kind counts once per span.

Measure exact PRODUCT offsets and kind on complete-agreement train and dev rows only.
Linked identifiers alone do not earn credit. A false match counts once per span and kind,
then once per contributing register and role in the length breakdown. Length excludes spaces.
An uncovered kind has no loaded source. For covered kinds, a below-minimum mention or
proper substring of a same-kind name is a short-form proxy. An exact entry lost to a
boundary or overlap counts as other. Remaining misses count as absent from that kind.

### Product reading with Gemma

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
For round 03 append `--long-context` to the product_ollama.py command. This raises the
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

For the first Statementdog collection on Windows, run
`python -I -B -X utf8 tools/news-model/statementdog.py <new folder> --limit <remaining pages>`.
The collector reads the declared sitemap, requests public blog archives by descending
archive number, waits 2.1 seconds between requests and follows no redirects. It stops at
two refusals or a challenge. Keep counts.json and documents.jsonl together. Use
`product_counts.py --rows <folder>/documents.jsonl` then the [blind passes](../labels/README.md#product-labels)
with `prepare --limit 150 --fill`. Use the same Gemma steps on the merged round.
