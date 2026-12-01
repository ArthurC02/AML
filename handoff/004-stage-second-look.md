# 004 Stage second look: a fact-by-fact reading that decides where the classifier and the language model agree

## Goal

When the three stage readers split two against one, the stage is UNKNOWN today. The second look asks the language model
one yes/no question per disputed stage on a retrieved passage, has it confirm the answer on the text around its quote,
and lets a fixed rule turn the answers into a stage. It **decides the stage** for one pattern, the classifier and the
language model agreeing against the rules (`CLASSIFIER_LLM`), which passed a validation of its own on fresh documents:
179 newly decided persons, 178 right ([validation](#validation-of-classifier_llm-on-fresh-documents)). The user ruled
on 2026-12-01 that this pattern may decide. For the other two patterns nothing is asked: they did not reach the bar
([measured](#measured)).

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `ready`. Based on `ace360a`. The two prompt
files are supplied with that commit under `handoff/004-files/` (see [Prompts](#prompts)).

## Scope

May change: `src/Aml.Core/Screening/Stage/` (new `SecondLook.cs`, `SecondLookGlossary.cs`), `src/Aml.Core/Ports/`
(two new ports), `src/Aml.Core/Screening/SourceConditions.cs` and `StageTypes` only to carry the result,
`src/Aml.Core/Codes/CodeCatalog.cs`, `src/Aml.Infra/Models/` (two implementations, two prompt files),
`src/Aml.Services/BudgetedStageReader.cs` or a sibling for the budget, `src/Aml.Api/Program.cs` (settings), tests,
contract snapshots, `docs/feature/watchlist-and-adverse-information.md#three-readers`.

May not change: the unanimous rule of `StageVote.Decide` (the second look is a step after it), the combination matrix, any reason code already emitted, the stage prompt
`stage-prompt.txt`, anything under `tools/`.

## Rules

### When it runs

Only when all hold: `StageModels:SecondLook` is not `false` (default `true`); both stage models and the embedding model
are configured and both stage models answered; the classifier and the language model give the same stage `A`, and the
rules give another stage `B` (the pattern `CLASSIFIER_LLM`); no name form of the person holds a line break (such a
person was left out of the validation and stays as voted). Otherwise nothing is asked and nothing is recorded: the
patterns `RULES_LLM` and `RULES_CLASSIFIER` are never asked.

It can only ever propose `A`, and only when `A` is WANTED, INDICTED, DISMISSED, CONVICTED or ACQUITTED. If `A` is
UNKNOWN or ALLEGED nothing is asked.

### Facts and questions

One fact per stage; the texts are data in `SecondLookGlossary`, exactly as below (`{n}` = the Profile person's name
forms joined by `、`; the second query takes the forms in reverse order).

| Stage | Fact | Query 1 | Query 2 | Question |
|---|---|---|---|---|
| WANTED | wanted | `{n} 遭通緝、通緝在案` | `檢察官發布通緝 {n} 逃亡未到案` | `這段文字是否記載此人已遭通緝（已發布通緝）？` |
| INDICTED | indicted | `檢察官起訴 {n}、提起公訴、聲請簡易判決處刑` | `{n} 被依罪名提起公訴，起訴書` | `這段文字是否記載檢察官已對此人提起公訴，或聲請簡易判決處刑？` |
| DISMISSED | dismissed | `{n} 獲不起訴處分、緩起訴處分或撤回起訴` | `檢察官對 {n} 為不起訴、緩起訴的處分` | `這段文字是否記載檢察官已對此人為不起訴處分、緩起訴處分，或撤回起訴？` |
| CONVICTED | convicted | `法院判決 {n} 有罪，判處有期徒刑、拘役或罰金` | `{n} 被判刑、宣告緩刑、駁回上訴判決確定` | `這段文字是否記載法院已判決此人有罪（判處徒刑、拘役、罰金，或宣告緩刑，或駁回上訴而維持有罪判決）？` |
| ACQUITTED | acquitted | `法院判決 {n} 無罪` | `{n} 獲判無罪，諭知無罪判決` | `這段文字是否記載法院已判決此人無罪？` |

Facts asked for a person: the fact of `A` first; then, only when its value is `yes` and `B` is one of the five stages
above, the fact of `B`. UNKNOWN and ALLEGED have no fact. (The measured run also asked a role question for them; no
rule used its answer, so it is left out.)

### Passage for a question

1. Sentences: the text cut after each of `。！？；!?;` and at each line break; empty pieces dropped.
2. Each sentence is embedded together with its neighbours (the text from the start of the sentence before to the end of
   the sentence after, line breaks as spaces), prefix `title: none | text: `; a query with prefix
   `task: search result | query: `. Input cut at 256 tokens, output unit-normalised, score = dot product.
3. Sentences in descending score (ties: earlier first). A sentence is *near a name* when it, the one before or the one
   after contains a name form. Take the first 6 near a name; if fewer than 2 sentences are near a name, the first 6 of
   all.
4. The passage is those sentences each with one neighbour on both sides, in document order, adjacent pieces joined by
   a space and gaps by `…`. While it is longer than 1,500 characters and more than one chosen sentence is left, drop
   the lowest-scored chosen sentence; then cut at 1,500.
5. The second passage (query 2) is built the same way with every sentence of the first passage, chosen or neighbour,
   left out both as a choice and as a neighbour: the two passages share no sentence.

### First reading

Prompt: the measured file, embedded as `second-look-prompt.txt` (see [Prompts](#prompts)), person line
`1：<forms joined by 、>`. Reply schema `{answer: yes | no | not_stated, quote: string}`. Model options as the stage
reader's, temperature 0, seed 1.

Round 1 on passage 1. Round 2 on passage 2 only when round 1 answered `not_stated` and passage 2 is not empty.

A reply's value for the fact:

| Reply | Value |
|---|---|
| a reply that cannot be read against the schema | `bad` |
| `not_stated` (in every round asked) or no passage | `not_stated` |
| `yes` whose quote is in the passage and whose sentence, the one before or the one after in the passage as given to the model, holds a name form | `yes` |
| `no` whose quote is in the passage | `no` |
| anything else (quote not found, or a `yes` quote away from the name) | `bad` |

A call that fails or finds the budget spent is not a value: the second look ends there with outcome `NO_ANSWER`.

"In the passage" ignores all white space. A quote holding `...`, `…` or `⋯` is split there: every part must be in the
passage, and for `yes` at least one part must be near a name form as above.

Proposed stage after the first reading, with `fa` the value of `A`'s fact and `fb` of `B`'s:

| `fa` | `B` | `fb` | Proposed |
|---|---|---|---|
| `yes` | UNKNOWN | any | `A` |
| `yes` | ALLEGED | any | `A` |
| `yes` | another stage | `no` or `not_stated` | `A` |
| `yes` | another stage | `yes` or `bad` | none |
| not `yes` | any | any | none |

### Verification

Asked once, only when a stage is proposed. Context: find the first reading's quote in the full text (white space
ignored; for a split quote the longest part found), extend by 3 sentences on each side, at most 1,400 characters
centred on the quote. Prompt `second-look-verify-prompt.txt`, person line `<forms joined by 、>`, reply schema
`{subject: yes | other_person | no, happened: happened | not_happened, quote: string}`. Question by fact:

| Fact | Question |
|---|---|
| wanted | `這段文字是否寫出此人已遭通緝（已發布通緝）？` |
| indicted | `這段文字是否寫出檢察官已對此人提起公訴或聲請簡易判決處刑？只寫移送、偵辦中、聲請羈押或交保，答 no。` |
| dismissed | `這段文字是否寫出檢察官對此人為不起訴處分、緩起訴處分或撤回起訴？` |
| convicted | `這段文字是否直接寫出法院對此人的有罪結論或刑罰（例如判處有期徒刑、拘役、罰金、宣告緩刑、應執行刑）？只寫「上訴駁回」而沒有寫出原判決對此人的結果，答 no；檢察官求刑或起訴，答 no。` |
| acquitted | `這段文字是否寫出法院判決此人無罪，而且沒有寫此人另有其他罪名被判有罪？此人若部分有罪、部分無罪，答 no。` |

"答 no" in a question means `subject` = `no`. The proposed stage stands only when `subject` is `yes`, `happened` is `happened` and the quote is in the context
(white space ignored, split quotes as above). Any other reply, a missing reply included: no stage.

### What it decides and records

The condition's `stageReaders` gains one entry `second-look` with: `pattern` (`CLASSIFIER_LLM`), `stage` (the stage
that stood, else null), the verification `quote`, and `outcome`:

| Outcome | When | Effect on the condition |
|---|---|---|
| `CONFIRMED` | the proposed stage stood in the verification | the legal stage is `A`, its basis the new code `STAGE_SECOND_LOOK_CONFIRMED`; the condition's status and everything after it (combination matrix, disposition, Case outcome) follow from the stage exactly as they do for a unanimous vote of `A` |
| `NOT_CONFIRMED` | asked and answered, no stage | none: the stage, basis and codes are those of the vote (UNKNOWN, readers disagree) |
| `NO_ANSWER` | any call, first reading or verification, failed or found the budget spent | the stage and basis are those of the vote, and the condition carries `STAGE_READER_NO_ANSWER`, so a missing answer stays a missing answer and the batch retries it as it does for the stage reader |

`STAGE_READERS_DISAGREE` stays on the condition in every outcome: the readers did disagree. The reason code
`STAGE_SECOND_LOOK_CONFIRMED` is on a condition whose stage the second look decided, and nowhere else. The second look
never lowers or changes a stage the vote decided, and never decides UNKNOWN or ALLEGED.

Catalog entries: `STAGE_SECOND_LOOK_CONFIRMED`, 第二次判讀確認, 分類模型與語言模型的法律階段相同、規則不同時，以逐項事實提問並回到原文查核；
查核確認此人與該程序步驟，法律階段採兩個模型相同的結果。 Kind `STAGE_SECOND_LOOK_OUTCOME`: `CONFIRMED` 查核成立
（原文查核確認此人與該程序步驟）, `NOT_CONFIRMED` 查核未成立（提問或查核未能確認，法律階段維持投票結果）, `NO_ANSWER`
回答缺值（模型呼叫失敗或時間用盡）。 Kind `STAGE_SECOND_LOOK_PATTERN`: `CLASSIFIER_LLM` 分類模型與語言模型相同、規則不同。 Source
`SecondLook`, link the three-readers section.

### Limits and privacy

- At most 5 language-model calls a person (2 facts × 2 rounds + 1 verification); they draw on the same per-analysis
  budget as the stage reader (`StageModels:LlmBudgetSeconds`); a spent budget is `NO_ANSWER`, never a retry storm.
- The calls carry the news text and the Profile's name forms only, as the stage reader does. No customer field.
- The embedding model is optional like the other models (`StageModels:EmbeddingDirectory`; absent: the second look is
  off, the vote stands as today, and its model tests skip in CI).

### Prompts

The two prompt files are copied byte for byte from `handoff/004-files/second-look-prompt.txt` and
`handoff/004-files/second-look-verify-prompt.txt` (SHA-256 beginning `16f4a05e99c16b92` and `5f9a0a2edb5f2465`), the
files the validation ran with. They are not retyped from this document. The hashes are of the files as git stores them, with LF line
ends (`git show <commit>:handoff/004-files/<file>`); a Windows checkout may show CRLF. The text sent to the model has
LF line ends, as in the validation, whatever the checkout: a test hashes the embedded text with CRLF replaced by LF
and compares with these.

## Tests

Unit, on fake ports (no model):

| Case | Expected |
|---|---|
| three stages all equal, or all different, or a model missing | nothing asked, no entry |
| rules and language model agree (`RULES_LLM`), or rules and classifier agree (`RULES_CLASSIFIER`) | nothing asked, no entry |
| a name form holds a line break | nothing asked, no entry |
| pair's stage UNKNOWN or ALLEGED | nothing asked, no entry |
| each row of the first-reading table | proposed stage as in the table |
| `yes` with a quote not in the passage | `bad`, none proposed |
| `yes` with a quote two sentences from any name form | `bad` |
| quote with `…` whose parts are all present, one beside the name | `yes` |
| round 1 `not_stated`, round 2 `yes` on passage 2 | `yes`; verification context taken from round 2's quote |
| round 1 `no` | round 2 not asked |
| verification `other_person`, or `not_happened`, or quote absent from the context | `NOT_CONFIRMED`, stage null |
| verification call throws | `NO_ANSWER` |
| a first-reading call throws | `NO_ANSWER`, nothing further asked |
| `A`'s fact `no` or `not_stated` | `B`'s fact not asked, `NOT_CONFIRMED` |
| passage: fewer than 2 sentences near a name | top 6 of all sentences |
| passage longer than 1,500 characters | lowest-scored sentences dropped first, then cut |
| second passage | shares no sentence with the first |
| `CONFIRMED` for `A` = CONVICTED on an adverse-media Profile | stage CONVICTED, basis `STAGE_SECOND_LOOK_CONFIRMED`, `STAGE_READERS_DISAGREE` kept; the condition's status, the pair result and the Case outcome equal to those of the same Case with a unanimous vote of CONVICTED |
| `NOT_CONFIRMED` | stage, basis, condition and Case outcome equal to the run with the switch off; the entry recorded |
| `NO_ANSWER` | as `NOT_CONFIRMED`, and `STAGE_READER_NO_ANSWER` on the condition; a batch item is retried as for a missing stage answer |
| `StageModels:SecondLook` = `false`, or no embedding model | nothing asked, no entry, everything as today |
| a stage the vote decided (unanimous) | never asked, never changed |
| the embedded prompt files | SHA-256 begin `16f4a05e99c16b92` and `5f9a0a2edb5f2465` |

House example names only (張文華 / Chang Wen-hua); no text from the measured sets.

## Acceptance

`powershell -File harness/verify.ps1 -Head` prints VERIFIED. Parity with the measured run is a model-enabled test in
the manner of the classifier's (`StageReaderCaseTests`, `AML_STAGE_PARITY_ROWS`): skipped unless
`AML_SECOND_LOOK_PARITY_ROWS` names a file of rows (text, name forms, the three readers' stages, the measured proposed
stage and standing stage) and the models are configured; it runs the second look live on each row and counts rows whose
two stages differ. The requester keeps the rows outside the repo, runs it on two development sets and accepts at most
2 differing persons in 100 (temperature 0 and seed 1 make the answers repeatable on one runtime, not across runtimes).

## Measured

Development (six sets, may be looked at): first reading 170 newly decided, 163 right; after verification 136, 132 right
(97.1 %). Of 133 unanimous persons put through as a control, 124 kept their stage.

Validation, measured once on a set labelled for it (957 persons, two blind passes), bar fixed beforehand (at least 60
newly decided and 98 % right; combined not more than 0.5 point under the unanimous vote):

| Documents | Unanimous vote | Newly decided, right | Combined | Coverage |
|---|---|---|---|---|
| court releases (225) | 121 / 121 | 12 / 12 | 133 / 133 | 53.8 → 59.1 % |
| press releases (144) | 78 / 80 | 25 / 25 | 103 / 105 | 55.6 → 72.9 % |
| judgments (588) | 279 / 290 | 50 / 56 | 329 / 346 | 49.3 → 58.8 % |
| all | 478 / 491 (97.4 %) | 87 / 93 (93.5 %) | 565 / 584 (96.7 %) | 51.3 → 61.0 % |

The 6 persons counted wrong were read again by two blind readers among 12 decoys: both gave the method's stage for 1 of
the 6 (and for all 12 decoys), so after the recheck 88 of 93 (94.6 %), combined 566 of 584 (96.9 %).

By pattern (right / newly decided): `CLASSIFIER_LLM` 56 / 56; `RULES_LLM` 28 / 32; `RULES_CLASSIFIER` 3 / 5. The bar
is not met for the three patterns together, so only `CLASSIFIER_LLM`, validated again on its own below, decides. The figures' home is
[model-training: what was tried and left out](../docs/plan/model-training.md#what-was-tried-and-left-out).

## Validation of `CLASSIFIER_LLM` on fresh documents

Fixed on 2026-11-30, before any reader ran on the pool. Nothing below changes after that; it is measured once and the
pool is then spent.

- **Question.** Among persons whose classifier and language model agree and whose rules differ, is the stage the
  second look lets stand right?
- **Pool** (`fresh1`): the documents of `AML_TRAIN/measurements/fresh1/manifest.jsonl` (SHA-256 `c75cf63748fef6ee8ee2bbd00fccdfd960b0e240a2635b25d76ff8e9a53225db`):
  544 documents: 362 court releases, 177 press releases and 5 judgments, 866,355 characters. None is held by a label round, a recheck, a measured or held-back set, or any training or development row of
  a model; none is text-equal to such a document or shares 20 % or more of its 10-character runs with one.
- **Persons.** No labels: the persons are the suspects the news models read, as a received page's are
  (`PageReadings.Read`, party suspect, no stage reader), so the measure covers the persons the product would itself
  put forward. Read on 2026-11-30 (handoff 014, accepted): 1,548 suspects in 348 documents (court releases 1,427 in
  319, press releases 99 in 24, judgments 22 in 5); 196 documents hold no suspect. The set is
  `AML_TRAIN/measurements/fresh1/fresh1.jsonl` (SHA-256
  `3dc9a745a57cfe976e640c4ac30cc30188313d70c5c3ec063961146546bca215`).
- **Readers.** Rules, classifier and language model as they are at `4742750`; no reader changes until the measure is
  done. The three stages per person are in `readers.tsv` beside the set (SHA-256
  `56dc798ccc895f86f891e0f630c7d31b9b6de2f572fa2014e101896192905dcc`; `tools/Aml.StageEval fresh-readers` rebuilds
  it): every person has a language-model answer, none is missing.
- **Method.** The second look as frozen on 2026-11-29 (the ten files and hashes of its `FROZEN.md`), run on every
  `CLASSIFIER_LLM` person whose pair's stage is one of the five it may propose. A person is *newly decided* when the
  verification lets the stage stand. The requester runs it: the frozen files are experiment code outside the repo. A
  converter that only reshapes that table into the input the frozen files read is the one thing written for
  it; the ten hashes are checked before and after the run. The embedding runs locally; the language-model calls are one
  short L4 job, handed to Codex in a handoff of its own.
  As run (recorded 2026-11-30 before any second-look answer existed): the pool has 312 `CLASSIFIER_LLM` persons. Four
  of them have a written form holding a line break (a name the news model read across a line end), which the frozen
  files cannot write as one query line; they are left out and stay undecided, so the method runs on 308, with the 30
  unanimous control persons the frozen build adds. The frozen method is two readings, so the calls are two short jobs,
  the second built from the first's answers: 670 questions, then 254 (handoff 031, run by Codex on an L4, every
  question answered, none rerun, 1.87 compute units, sessions closed; the ten hashes unchanged after the run).
  Result of the method, recorded 2026-11-30 before any label existed: the first reading decides 227 of the 308, the
  verification keeps **179 newly decided persons** (Convicted 152, Indicted 25, Acquitted 2); of the 30 controls the
  first reading decides 27 and the verification keeps 26. The label input is these 179 and 179 unanimous persons drawn
  by seed 21 from the 700 of the pool (358 persons in 159 documents, SHA-256 of the list `20e624f3…d4e23a7d`); the
  second pass is Codex's (handoff 037, model `gpt-6.2-sol`, one session a document).
  How the second pass was shown independent: the first Gemini passes and the first Codex pass equalled the Claude
  pass byte for byte, which cannot be told from a copy. Both families then read a re-keyed list each (new document
  ids, new person ids, new order, the key kept by the requester; handoffs 037 and 045). Mapped back, the Codex pass
  differs from the Claude pass on 1 of 358 persons and the Gemini pass on none: on these persons the families do
  agree almost fully. (A canary of 40 other persons, handoff 036, had shown 2 of 40 differing; half of it were
  persons the method leaves undecided, the hard ones, so it overstated the rate for this list.) The bar is judged
  on the Claude pass and the re-keyed Codex pass.
  **First count, 2026-12-01:** of the 179 newly decided persons both passes give the method's stage for **178**. One
  person is read again (the method says Convicted, both passes Unknown); the re-keyed Gemini pass gives the same
  178 and the same one. Of the 179 unanimous persons the two passes agree on 178. **Second reading:** the one person, among two unanimous
  decoys drawn by seed 22, read by a further blind Claude reader: Unknown again (the text names the person as a third
  party to a confiscation, not as convicted). A person is right only when both second readers give the method's
  stage, so this one is wrong whatever the other family reads; that reading was not asked for.
  **Result: 179 newly decided, 178 right, 1 wrong. The bar (at least 60, at most 1 wrong) is met.** Measured once;
  the pool is spent. The user rules whether this pattern may decide.
- **Labels.** Every newly decided person, mixed with as many persons of a unanimous vote drawn by seed 21 from the same
  pool, in an order shuffled by seed 21. Two blind passes by models of different families: a Claude model, and Codex's
  model (the user's ruling of 2026-12-01, replacing Gemini through Antigravity of 2026-11-30; a handoff of its own). The requester builds the label input and
  merges the passes. Each pass is given the text and the person's name forms only, never a reader's answer, the vote or
  which group the person is in, and follows the stage guideline of the label rounds.
- **Count.** A newly decided person is *right* when both passes give the method's stage. Every other newly decided
  person, one the passes disagree on included, is read again: by two further blind readers, one of each family, each
  such person mixed with two unanimous persons of the label set drawn by seed 22; the person is right only when both
  give the method's stage, and wrong otherwise.
- **Bar.** At least 60 newly decided persons, and at most 1 of them wrong, whatever their number. Fewer than 60 is a
  fail: the pool is not extended and the measure is not repeated. The count before the second reading is reported
  beside the one the bar is judged on.
- **If it passes**, the user rules whether this pattern may decide; this handoff's rules are then rewritten for it.
  It passed; the user ruled on 2026-12-01 that it may decide, and the rules above are rewritten for it.
  **If it fails**, the pattern stays undecided and this handoff is closed.

## Questions

Answered by the requester, 2026-12-01 (the questions of `c2362df`). Where an answer differs from a rule above, the
answer holds.

1. **Scope.** Also in scope: `src/Aml.Core/Screening/SourceConditionTypes.cs` (the record that carries the entry, since
   handoff 047), `src/Aml.Infra/Aml.Infra.csproj` (the two prompts as embedded resources),
   `src/Aml.Services/StageReadAhead.cs`, `src/Aml.Core/Pages/PageReading.cs`, `src/Aml.Core/Cases/CaseJson.cs`
   (`SchemaVersion`) and `src/Aml.Infra/Persistence/Scripts/Sqlite/0001_schema.sql`.
2. **Stored format.** The rule of `docs/decisions.md` is followed, no exception: the record changes, so
   `CaseJson.SchemaVersion` goes to 11 and `0001_schema.sql` changes as that rule says. The contract snapshots are
   updated with `AML_UPDATE_SNAPSHOTS=1` and their diff is listed in the result.
3. **Read-ahead and budget.** `StageReadAhead` is the budget sibling. The second look's calls are made in the awaited
   phase, after the stage answers they depend on are in, on the same remaining budget and the caller's cancellation;
   the replayed analysis receives exactly the answers that were awaited, and asks nothing itself. A budget spent at
   any call is `NO_ANSWER`.
4. **Received pages: yes.** The validation pool was built as a received page's persons are (the suspects the news
   models read). The second look runs where the vote runs: in `PageReadings.Read` for a page's persons, its entry
   and stage stored with the page reading as the vote's are, and `SourceConditions.FromPage` uses the pinned stage
   and basis without reading again; and in the attached-news path of a Case.
5. **Several attached news items.** The second look belongs to an item's vote, and it never unsettles a stage the
   items already give. It is asked only when, without it, no item of the person states a stage and no item has a
   missing answer; then every item whose own vote is the `CLASSIFIER_LLM` split is asked, in item order. A
   `CONFIRMED` item reads stage `A` with the basis `STAGE_SECOND_LOOK_CONFIRMED`; the items are then set side by side
   by the existing rule, unchanged (confirmed items that differ: UNKNOWN with `STAGE_NEWS_ITEMS_DIFFER`; a
   `NO_ANSWER` in any item: UNKNOWN with `STAGE_READER_NO_ANSWER`). The entry carries the item number as the other
   readers do. The limit is 5 calls for each item asked; the budget bounds the total. Tests: one item decided and
   another split (nothing asked, the decided stage stands); two split items both confirmed for the same stage
   (that stage); two confirmed for different stages (UNKNOWN, items differ); one confirmed and one `NO_ANSWER`
   (UNKNOWN, missing answer).
6. **Embedding contract.** The measured model: an ONNX export of `google/embeddinggemma-300m` as published for
   transformers.js; files `onnx/model.onnx` (SHA-256 `ea91fd315a7c152d427d231746f0f811a1ac93beaba656abfdf2b24e091265e4`,
   with its `model.onnx_data`) and `tokenizer.json` (SHA-256
   `4dda02faaf32bc91031dc8c88457ac272b00c1016cc679757d1c441b248b9c47`; a BPE model of 262,144 entries with a `Replace`
   normalizer, a `Split` pre-tokenizer and a `TemplateProcessing` post-processor, read by the Hugging Face
   `tokenizers` library in the validation). `StageModels:EmbeddingDirectory` names a folder holding exactly these two
   paths. Inputs `input_ids` and `attention_mask` (int64, padded with 0, the mask 1 on real tokens), the encoding cut
   at 256 tokens after the post-processor has added its special tokens; output `sentence_embedding` (768 floats, the
   export's own pooling), divided by its L2 norm; score = dot product. The repository's WordPiece tokenizer does not
   fit: the tokenizer needs an implementation that reproduces `tokenizer.json` (a package under a clean licence in
   `Directory.Packages.props` with its lock files, or code). A model-enabled test, skipped without the directory,
   fixes parity: for the house example texts the requester supplies outside the repo
   (`AML_SECOND_LOOK_EMBED_PARITY`: a JSON-lines file, one object a line with `text` as given to the tokenizer, prefix included, `ids` and `first8`; five rows, one of them cut at 256 tokens; it is at `AML_TRAIN/measurements/second-look-parity/embed-parity.jsonl`, SHA-256 beginning `f54543f34334830b`), token ids are equal and the
   floats agree to 1e-4. If no clean-licence tokenizer reproduces the file, set `blocked` with what was tried.
7. **Licence of the embedding model: ruled.** The user accepted the Gemma Terms of Use for EmbeddingGemma on
   2026-12-01 ([decisions: licences](../docs/decisions.md#licences)). This handoff adds the export's entry to
   `THIRD-PARTY-NOTICES.md` (model, the terms' URL from the model card, the two file hashes of answer 6); the model
   stays outside the repo and optional.
8. A `CONFIRMED` entry is not shown as a suggestion; it is the stage, with its basis code.
