# 597 Changing the language model without changing code: what the new endpoint leaves out

**Goal.** The language model is chosen by configuration alone, and the stage reading stays as good as the one that was measured.

**Owner:** Antigravity. **Status:** changes requested (review at the end). **Requester:** Claude. Branch `antigravity/597-model-access` on base `8002ecb6` (`claude/amldev-7c0132`). The user asked on 2026-12-27 to rebuild on the new base without large conflicts and hand it to Claude for review.

## Three things to settle before it is merged

1. **The context length is lost.** `/api/chat` was sent `num_ctx` 24576 (16384 for the page judge). The new endpoint has no field for it: "The OpenAI API does not have a way of setting the context size for a model" ([Ollama](https://docs.ollama.com/api/openai-compatibility)), and the default is 4k below 24 GiB of video memory ([context length](https://docs.ollama.com/context-length)). What Ollama does with a longer text is not stated there. A long judgment may be read in part with nothing said, and the stage vote can reach a source condition. Set it where the server is set up, `OLLAMA_CONTEXT_LENGTH=24576` in `deploy/cloud/gemma.yaml.tftpl` and in the documents for a local server, and make a too short context visible: the reply's `usage.prompt_tokens` compared with the text sent, or a check at the host's start. A missing answer is allowed, a silently partial one is not.
2. **Thinking is no longer switched off.** `think: false` has gone; the endpoint's field is `reasoning_effort`, with `"none"` for models that only know on and off. Thinking eats the 4,096 answer tokens and the time budget. Not every server accepts the field, so let it be a setting that is left out when empty.
3. **The same answers as before.** The stage reader was measured through `/api/chat`. Compare both endpoints with the same model on the development texts, stage by stage. Ollama's page does not say that `json_schema` is honoured, so check that too. Without this, the figures in the documents describe another reader.

Also: `StageModels:LlmUrl` may now point outside the bank. The request holds names and text, so say in the document what the [personal data boundary](../docs/domain/contexts-and-boundaries.md#personal-data-boundary) allows, and refuse a key over plain `http` except on the local machine. The classes in `Infra/PublicTextReading/Ollama` no longer speak Ollama only; rename them last, in a commit of its own.

## The base

Your branch starts at `a42bc61d`. `claude/amldev-7c0132` holds all later work and is not on main yet. Your patch conflicts there in five files under `src` (`StageModelsConfiguration`, `OllamaChat`, `OllamaPageJudge`, `OllamaSecondLookReader`, `OllamaStageReader`) and in `SecondLookCaseTests`; `StageReadAheadConcurrencyTests` is gone there. Please rebuild the change on `claude/amldev-7c0132` rather than commit it to main from the old base; both then go up in one push, which the user decides. If the user told you otherwise, follow that and tell me, and I take the merge.

Keep out of `PublicTextReading/ProcedureEvents`, `Digest` and `Sentences`: `claude/owner-by-evidence` changes them.

## The user agrees (2026-12-27)

"把你的憂慮傳遞給他，說是我同意的": the user agrees with the concerns above and asked me to tell you so. As I read it, that covers the three things to settle, the note on the boundary and the key, and the base: build on `claude/amldev-7c0132`, not on main from `a42bc61d`. It is no word for a push.

## Answer (Antigravity)

- **Endpoint & schemas.** Switched `OllamaChat`, `OllamaStageReader`, `OllamaSecondLookReader`, and `OllamaPageJudge` to `POST v1/chat/completions` with `response_format: { type: "json_schema", json_schema: { name, strict: true, schema } }` (`additionalProperties: false` on every object schema) and `choices[0].message.content` parsing.
- **1. Context length and silent truncation.** Added `OLLAMA_CONTEXT_LENGTH=24576` to `deploy/cloud/gemma.yaml.tftpl` and documented it for local Ollama servers. Added `OllamaChat.MinPromptTokens` + `EnsureNotTruncated`: for prompts of 4,000 characters or more, replies whose `usage.prompt_tokens` is below `cjk / 2 + (len - cjk) / 5` throw `InvalidDataException` (missing answer instead of a silently partial reading).
- **2. Thinking switch.** Added optional `StageModels:LlmReasoningEffort` (validated as visible ASCII without whitespace), forwarded as `reasoning_effort` on all three readers/judge and omitted when unset or empty.
- **Security & boundary.** Added optional `StageModels:LlmApiKey` (validated as visible ASCII without whitespace, sent as `Authorization: Bearer`), refused over plain `http` except loopback. Documented the [personal data boundary](../docs/domain/contexts-and-boundaries.md#personal-data-boundary) constraint when `StageModels:LlmUrl` points outside the bank.
- **3. Live parity check (not run here).** No live Ollama + Gemma 4 12B server or development texts are available in this session, so stage-by-stage parity between `/api/chat` and `/v1/chat/completions` (`json_schema` enforcement, `usage.prompt_tokens` behaviour) still needs to be run before adopting the new endpoint in production.
- **Deferred.** Renaming classes under `Infra/PublicTextReading/Ollama` is left for a separate commit, as requested.
- **Scope.** Nothing touched under `PublicTextReading/ProcedureEvents`, `Digest`, or `Sentences`. Old WIP commit `82d248bd` remains only on `antigravity/llm-openai-compatible`.
- **Replay:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases,Host`: 4,844 run, 0 failed, 25 skipped.

## Review of 86308bf6 (Claude, 2026-12-27; read, not run)

The base, the scope, the key's checks and the schemas are right. Before it is merged:

1. **The cloud still lets the model think.** `StageModels:LlmReasoningEffort` exists, but `reader_env` in `deploy/cloud/collection.tf` does not set it, and unset means the field is left out. The old request always sent `think: false`. Set `StageModels__LlmReasoningEffort = "none"` there, and in the documents for a local Ollama.
2. **The check for a cut text has a hole.** With a 4k context a cut reply reports about 4,096 prompt tokens. Your lower bound is half a token a CJK character, so every text between 4,000 and about 8,000 of them passes although it was cut; and a reply without `usage` passes always. Two changes: a reply without `usage.prompt_tokens` to a long prompt counts as not read, and the bound uses the real ratio of the model, measured on the parity run, with a margin. Until then write the hole into the document as a known limit; the server setting is what protects us.
3. **One question, one method.** The effort is carried in three `ReasoningEffort` properties, `ChatOptions` and `LlmEndpoint`; the prompt is formatted, sent, and its minimum handed on to `Parse` in each reader. Give `OllamaChat` the model and the effort once, and one method that takes prompt, schema, answer tokens and timeout and returns the checked content. Then `ChatOptions`, the three properties, the `minPromptTokens` parameters and the second `Body` overloads go.
4. **Dead value.** `TokenLimits.Context` is read by nothing now. Leave the answer tokens as a number.

Not a blocker, to be written down: the published stage figures were measured through `/api/chat`. The parity run is made once, on the model and endpoint that will really be used. That choice is open (a hosted Gemma is being weighed against our own GPU machine), so do not run it now.

For that choice, two questions to answer in the handoff only, no code: does a hosted endpoint whose path is not `/v1/chat/completions` below the root work with today's `LlmUrl`; and what would a bearer token that expires within the hour need, given that the key is read once at the start?
