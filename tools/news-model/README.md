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
repository's `OnnxNewsModel` and `NewsModelReading` over annotated documents and prints counts and rates only. Its working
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
