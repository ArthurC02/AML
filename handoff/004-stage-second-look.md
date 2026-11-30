# 004 Stage second look: a fact-by-fact reading of two-against-one votes, as a measurement

## Goal

When the three stage readers split two against one, the stage is UNKNOWN today. The second look asks the language model
one yes/no question per disputed stage on a retrieved passage, has it confirm the answer on the text around its quote,
and lets a fixed rule turn the answers into a stage. It is built as a **measurement**: its result is recorded beside the
vote and changes no stage, no condition and no Case outcome, because it did not reach its acceptance bar
([measured](#measured)).

## Owner and status

Owner: GitHub Copilot. Requester: Claude. Status: `blocked`: the user ruled on 2026-11-29 not to build it now. It is taken up again only if the `CLASSIFIER_LLM` pattern passes a validation of its own on fresh labels ([protocol](#validation-of-classifier_llm-on-fresh-documents), under way); the rules then change in which patterns may decide.

## Scope

May change: `src/Aml.Core/Screening/Stage/` (new `SecondLook.cs`, `SecondLookGlossary.cs`), `src/Aml.Core/Ports/`
(two new ports), `src/Aml.Core/Screening/SourceConditions.cs` and `StageTypes` only to carry the result,
`src/Aml.Core/Codes/CodeCatalog.cs`, `src/Aml.Infra/Models/` (two implementations, two prompt files),
`src/Aml.Services/BudgetedStageReader.cs` or a sibling for the budget, `src/Aml.Api/Program.cs` (settings), tests,
contract snapshots, `docs/feature/watchlist-and-adverse-information.md#three-readers`.

May not change: `StageVote.Decide`, the combination matrix, any reason code already emitted, the stage prompt
`stage-prompt.txt`, anything under `tools/`.

## Rules

### When it runs

Only when all hold: `StageModels:SecondLook` is `true` (default `false`); both models are configured and answered; the
three readers give exactly two distinct stages. Otherwise nothing is asked and nothing is recorded.

Name the two stages `A` (the pair's stage) and `B` (the single reader's stage), and the pattern by who agrees:
`CLASSIFIER_LLM` (rules alone), `RULES_LLM` (classifier alone), `RULES_CLASSIFIER` (language model alone).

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

### What is recorded

The condition's `stageReaders` gains one entry `second-look` with: `pattern`, `stage` (the stage that stood, else
null), the verification `quote`, and `outcome`, one of `CONFIRMED`, `NOT_CONFIRMED` (asked and answered, no stage),
`NO_ANSWER` (any call, first reading or verification, failed or found the budget spent). New condition reason code `STAGE_SECOND_LOOK_MEASURED` on a condition that
carries the entry. The voted stage, its basis, `STAGE_READERS_DISAGREE` and the Case outcome are untouched; a test
asserts this for every pattern.

Catalog entries: `STAGE_SECOND_LOOK_MEASURED`, 第二次判讀（僅量測）, 三方判讀為二對一時，以逐項事實提問與原文查核再讀一次；
結果僅記錄於 stageReaders，不改變法律階段、來源條件與案件結果。 Kind `STAGE_SECOND_LOOK_OUTCOME`: `CONFIRMED` 查核成立
（原文查核確認此人與該程序步驟）, `NOT_CONFIRMED` 查核未成立（提問或查核未能確認）, `NO_ANSWER` 回答缺值（模型呼叫失敗或時間用盡）。
Kind `STAGE_SECOND_LOOK_PATTERN`: `CLASSIFIER_LLM` 分類模型與語言模型相同、規則不同, `RULES_LLM` 規則與語言模型相同、分類模型不同,
`RULES_CLASSIFIER` 規則與分類模型相同、語言模型不同。 Source `SecondLook`, link the three-readers section.

### Limits and privacy

- At most 5 language-model calls a person (2 facts × 2 rounds + 1 verification); they draw on the same per-analysis
  budget as the stage reader (`StageModels:LlmBudgetSeconds`); a spent budget is `NO_ANSWER`, never a retry storm.
- The calls carry the news text and the Profile's name forms only, as the stage reader does. No customer field.
- The embedding model is optional like the other models (`StageModels:EmbeddingDirectory`; absent: the second look is
  off, and its tests skip in CI).

### Prompts

The two prompt files are copied byte for byte from the measured ones; the requester supplies them with their hashes
(`16f4a05e99c16b92` first reading, `5f9a0a2edb5f2465` verification, first 16 hex digits of SHA-256) when the status
becomes `ready`. They are not retyped from this document.

## Tests

Unit, on fake ports (no model):

| Case | Expected |
|---|---|
| three stages all equal, or all different, or a model missing | nothing asked, no entry |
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
| any pattern, entry recorded | voted stage, basis, condition and Case outcome equal to the run with the switch off |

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
is not met, so the second look is a measurement. The figures' home is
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
  ([handoff 014](014-fresh-pool-readers.md)), so the measure covers the persons the product would itself put forward.
- **Readers.** Rules, classifier and language model as they are at `4742750`; no reader changes until the measure is
  done. The three stages per person come from handoff 014.
- **Method.** The second look as frozen on 2026-11-29 (the ten files and hashes of its `FROZEN.md`), run on every
  `CLASSIFIER_LLM` person whose pair's stage is one of the five it may propose. A person is *newly decided* when the
  verification lets the stage stand. The requester runs it: the frozen files are experiment code outside the repo. A
  converter that only reshapes handoff 014's table into the input the frozen files read is the one thing written for
  it; the ten hashes are checked before and after the run. The embedding runs locally; the language-model calls are one
  short L4 job, handed to Codex in a handoff of its own.
- **Labels.** Every newly decided person, mixed with as many persons of a unanimous vote drawn by seed 21 from the same
  pool, in an order shuffled by seed 21. Two blind passes by models of different families: a Claude model, and Gemini
  through Antigravity (the user's ruling of 2026-11-30; a handoff of its own). The requester builds the label input and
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
  **If it fails**, the pattern stays undecided and this handoff is closed.

## Questions

- The embedding model measured is a community ONNX export of EmbeddingGemma 300M. Before it ships: its export's
  licence and provenance, and acceptance of the model's terms ([decisions: licences](../docs/decisions.md#licences)).
- Whether a `CONFIRMED` entry should be shown to a reviewer as a suggestion. Not in this handoff: the user ruled
  against an advisory suggestion on 2026-11-29.
