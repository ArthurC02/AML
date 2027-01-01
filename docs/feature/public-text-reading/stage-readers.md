# Stage readers

Decided here: how the rules, the stage classifier and the language model are asked for a person's legal stage, within what time, and what each model is given.
Code: `Services/PublicTextReading/Stages/StageModels` (the calls), `Infra/PublicTextReading/Onnx/StageModels` and `Infra/PublicTextReading/Llm` (the models), `Hosting/PublicTextReading/StageModelsConfiguration` (the settings, for both hosts).
Beside it: the vote, a missing answer, the second look's rule and several items are decided in [legal stage](../../domain/legal-stage.md); the rules reader is [legal stage reading](legal-stage-reading.md).

## The readers

| Name | What it is | Configured by |
|---|---|---|
| `rules` | `LegalStageReading.FromNews` | always there |
| `classifier` | `OnnxStageClassifier`: bert-base-chinese fine-tuned on (document, person) pairs | `StageModels:ClassifierDirectory`, a folder with `model.onnx`, `vocab.txt`, `labels.json` |
| `llm` | `LlmStageReader`: one OpenAI-compatible `chat/completions` call per document and Profile; Gemini 3.5 Flash-Lite in `deploy/cloud`, or a local model on Ollama | `StageModels:LlmUrl` and `StageModels:LlmModel` |

- A model stands behind the port `IStageReader`: text and names in, a stage and an optional quote out, or nothing when it cannot answer. `StageVote` combines the answers.
- With no model configured the condition has no `stageReaders`. Without attached news no model is asked.
- `version` (the model's name and the hash of its prompt) is on the `llm` and `second-look` entries only. The classifier's version is not recorded, a known limit.
- Requests carry news or page texts and Profile names, nothing else ([what a call may carry](../../domain/contexts-and-boundaries.md#models-that-read-for-the-bank)).

## Settings that trap

- `StageModels:LlmUrl` is the base below which `chat/completions` resolves (`http://gemma:11434/v1`). A bare server root passes the start and fails at the first call.
- `StageModels:LlmApiKey` is refused over plain `http` except on loopback.
- `StageModels:LlmReasoningEffort` is `low` in `deploy/cloud/collection.tf`, as measured; `none` switches thinking off on a local Ollama. Unset, it is not sent.
- **Silent truncation.** The endpoint has no field for the context length, so a local Ollama must be started with `OLLAMA_CONTEXT_LENGTH=24576`. As a second guard `LlmChat` rejects a reply to a prompt of 4,000 characters or more whose `usage.prompt_tokens` is missing or below a floor (half a token per CJK character), so a cut prompt is a missing answer and no partial reading. Known limit: a prompt of 4,000 to 8,000 CJK characters cut at 4,096 tokens can still pass.
- `StageModels:PageAssessment` (on unless `false`) turns off the [page assessment](received-url.md#page-assessment), which uses the same server and model.
- The start stops when a timeout is zero or not below `Batch:Timeout`, or the budget is below the timeout or not below `Batch:Timeout`.

## When the models are asked

- `CaseService` asks its port `INewsStageReadings` once for all readings of a Case, awaits them, and then runs one pure analysis: `CaseAnalyzer.Analyze` asks no model.
- What is read: every list Profile with attached news (its stage only with an ADVERSE_MEDIA condition) and every readable person of every pinned page; of a judgment only the digest.
- `SourceConditions.Determine` takes the stage reading and neither reads a text nor asks a model (`AML0015`), so a reading made on the platform gives the same condition.
- **No stage model reads a page at its fetch**: the rules give each person's stage there, and the models are asked at the analysis ([why](../../decisions/sources-and-api.md)).
- One reader does the work on both hosts, `AttachedNewsReadings`: behind `InProcessNewsStageReadings` in the one-application mode, behind [`readText`](../platform/contract.md) on the platform. The stage models, the [news models](news-model-reading.md) and the article facts answer side by side, a text asked of a news model once. A failing stage model is a missing answer. A failing news model fails the Case in the one-application mode; on the platform its item comes back `ITEM_NOT_READ`, and the bank host counts the news as [not read yet](../../domain/legal-stage.md#news-not-read-yet).
- **A reading is reused.** A whole reading is stored with the revision's input and used again by the next analysis with the same texts, names and dates; with `Platform:Url` the bank host also keeps it for an hour (`KeptReadings`), so a retry does not pay twice.
  - Whole means no missing stage answer and article facts read for every text (`NewsReading.IsWhole`), so without a language model nothing is reused.
  - The key (`KeptReadings.ContentKey`) holds no model version: changing a model does not read a stored Case's news again.

## Several items

- Each attached item (`新聞資訊_<id>`, `新聞資訊1_<id>` …, in that order) is read as one text, each model asked once per item. `NewsStages.Read` sets them side by side.
- `stageReaders` lists every item's readers with `item` from 1; with one item it is left out. The relevance facts are read on the items' texts together.

## Time

- `StageModels:LlmTimeoutSeconds` bounds one call. `StageModels:LlmBudgetSeconds` bounds all calls of one analysis by the clock, not as a sum, since they run side by side. A slow server therefore leaves answers missing, never the revision unwritten.
- `StageModels:LlmConcurrency` is the number of calls at once of one process, so the instances of a service multiply it.
- All calls of an analysis are asked for together, and waiting for a place counts in the call's own time: what the places do not serve within one call's time is a missing answer though budget is left.
- **A server that refuses for now** (`429`, `503`) is asked again within the call's own time (`LlmChat`): after 1 s, then twice as long each time, or after `Retry-After` when that is longer. When the next pause would pass the call's time, the refusal is the failure. A pausing call keeps its place, so the others slow down with it.
- With less than 2 s of budget left the model is not asked.
- The rest of the analysis and the write are outside the budget. With the classifier and the news models they are the larger part of a Case, growing with the text and with concurrent Cases, and long news under a full batch can pass `Batch:Timeout`.
- The ONNX models run on half the cores without spinning threads, measured the fastest from one concurrent Case to many, with the same output (`EncoderSession`).

## A missing answer

- Every exception of a reader but running out of memory is a missing answer, and so is a null; when the caller was cancelled it ends the reading instead, and the analysis is not written.
- A reply that follows the schema but has no entry for person 1 is an answer, UNKNOWN. A stage outside the seven codes for person 1 is unreadable, so missing.
- A missing first answer gives no basis. A failed second look on a single item keeps the first vote's basis and adds `STAGE_READER_NO_ANSWER`.
- How a job retries before it writes: [jobs](../cases/jobs.md).
- Each missing answer is logged as one warning (`ReadingLog`) with the reader, the kind of failure and the time, never the news text, a name or an exception message, which may quote the request. `aml.stage.reader.calls` counts every call by reader and outcome; second-look failures are logged and not counted.

## The language model's input

- The prompt is `Infra/PublicTextReading/Llm/stage-prompt.txt`, which holds no name. `{{PERSONS}}` is `1：` and the Profile's names joined by `、`; `{{TEXT}}` is the news, over 16,000 characters its first 10,000, the line `（中間省略）` and its last 6,000.
- The first answer for id 1 with one of the seven codes counts.
- Both values are untrusted: `LlmChat.Fill` keeps them from writing the prompt's fence, here and in every other prompt, though text inside it can still persuade the model ([page text](received-url.md#the-page-text-is-untrusted)).
- A prompt file is read with its line ends made LF, so a Windows checkout sends the measured prompt.
- The labelled sets list a suspect by the forms the document writes; a Case lists the Profile person by the Profile's names. That difference is measured on synthetic Cases only ([stage models](../../models/stage-models.md#limits)).

## The classifier's input

- It is built as the training code built it (`tools/stage-model/prep_stage.py`, `train_stage.py`): the Profile's first name of two characters or more, and the evidence (`StageEvidence`: the head of the text, the sentences holding a Profile name, and the next sentence when it names no person), within the token budget. Any change to it needs a new training.
- One part differs, since at run time nobody is annotated: the next sentence is kept when it holds no Profile name and no 被告, 嫌犯, 犯嫌, 嫌疑人 or 嫌疑犯 before a common surname.
- `OnnxStageClassifierParityTests` (opt-in) proves that tokenizer and graph give the training run's labels.

## The second look

- It runs with both stage models and `StageModels:EmbeddingDirectory` set, unless `StageModels:SecondLook` is `false`. The directory holds the [EmbeddingGemma export](../../../THIRD-PARTY-NOTICES.md#embeddinggemma-optional-not-bundled).
- Blank name forms are ignored. Without a name form, or with a line break in one, there is no second look.
- It is asked after all first answers of the person are in, from the budget left, at most five calls an item.
- **Facts.** One question for the models' stage and, after a grounded yes, one for the rules' stage if it has a fact. Each reads one passage chosen by sentence embeddings, and a second one that shares no selected sentence only after `not_stated`. A yes must be grounded near a name, at the quote's first occurrence in the passage.
- **Verification.** The final answer must ground its quote in a window of the original text around the winning quote: four sentence ends to each side, cropped to 1,400 characters.
- `outcome` is `CONFIRMED`, `NOT_CONFIRMED` (also a readable envelope whose content fails the schema) or `NO_ANSWER` (an unreadable envelope, a failed call, a spent budget).
- The sizes in `SecondLookGlossary` count code points, not UTF-16 units; they, the passage choice and the embedding prompts are the measured run's, so a change to any needs a new measurement.
- Kept on purpose: the window's centre is counted before the window is trimmed and applied after, 700 code points before it. Correcting that offset changes the measured input.
- `SecondLookParityTests` (opt-in) compares embedding and answers with the measured run.
