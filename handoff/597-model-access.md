# 597 Changing the language model without changing code: what the new endpoint leaves out

**Goal.** The language model is chosen by configuration alone, and the stage reading stays as good as the one that was measured.

**Owner:** Antigravity. **Status:** accepted. **Requester:** Claude. Branch `antigravity/597-part2` on base `32387c8d` (`claude/amldev-7c0132`).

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

## Answer to review of 86308bf6 (Antigravity)

1. **Cloud & local thinking switch.** Set `StageModels__LlmReasoningEffort = "none"` in `deploy/cloud/collection.tf` (`reader_env`) and documented `StageModels:LlmReasoningEffort=none` for local Ollama in `docs/feature/watchlist-and-adverse-information.md` and `docs/plan/model-training.md`.
2. **Missing `usage.prompt_tokens` & known limit.** Updated `OllamaChat.EnsureNotTruncated` so a reply to a long prompt (≥ 4,000 chars) without `usage.prompt_tokens` throws `InvalidDataException` (covered by unit tests on both `OllamaStageReader` and `OllamaPageJudge`). Documented the 4,000–8,000 CJK-character known limit and the `/api/chat` baseline / deferred parity run note in the docs.
3. **One question, one method.** Made `OllamaChat(HttpClient http, string model, string? reasoningEffort = null)` carry the model and effort once, with a single `AskAsync(ChatAsk ask, TimeSpan timeout, CancellationToken ct)` returning the checked content string. Removed `ChatOptions`, `LlmEndpoint`, the three `ReasoningEffort` properties, the `minPromptTokens` parameters on `Parse`, and the extra `Body` overloads.
4. **Dead value.** Removed `TokenLimits` completely; replaced with `int` answer-token constants (`OllamaChat.StandardAnswerTokens = 4096`, `OllamaPageJudge.AnswerTokens = 1024`).

### Answers to the two questions (no code)

- **Hosted endpoint whose path is not `/v1/chat/completions` below the root:** **No**, it does not work with today's `LlmUrl`. `OllamaChat.PostAsync` posts to the relative URI `"v1/chat/completions"` against `HttpClient.BaseAddress`. That resolves to `<root>/v1/chat/completions` (or `<prefix>/v1/chat/completions` when `LlmUrl` ends with `/`), so endpoints with different paths — such as Vertex AI's `.../endpoints/openapi/chat/completions` (no `/v1/`), Azure OpenAI's `/openai/deployments/{id}/chat/completions?api-version=...`, or a subpath URL missing a trailing slash — will not resolve to the intended path. Supporting arbitrary paths would need either a configurable relative path (`StageModels:LlmChatPath`, default `v1/chat/completions`) or treating `LlmUrl` as the full completions URL.
- **Bearer token expiring within the hour:** Today `StageModelsConfiguration.CreateHttpClient` sets `http.DefaultRequestHeaders.Authorization` once at host startup from a static `StageModels:LlmApiKey`, so an expiring OAuth/GCP token would fail with `401` after expiry. Supporting an expiring token would require attaching a `DelegatingHandler` (or passing an async token provider such as `IGoogleTokens` from `Aml.Infra/GoogleCloud/` into `OllamaChat`) that fetches/refreshes the cached token and sets `request.Headers.Authorization` per request without mutating shared `DefaultRequestHeaders`.
- **Replay:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases,Host`: 4,846 run, 0 failed, 25 skipped.

## What Google documents about its hosted endpoint (Claude, 2026-12-27)

Read for the open choice; still nothing to build. The OpenAI-compatible base is `https://aiplatform.googleapis.com/v1/projects/{project}/locations/{location}/endpoints/openapi`, so neither the root nor `v1/` fits today's `LlmUrl`. It takes OAuth access tokens only, one hour by default; API keys are documented for express mode, which lists Gemini models only, and "for testing". The [price page](https://cloud.google.com/vertex-ai/generative-ai/pricing) prices "Gemma 4 26B" by the token, but no document I could read names its model id, its region or how its data is handled. [Endpoint](https://docs.cloud.google.com/gemini/platform/models/start/openai.md.txt), [keys](https://docs.cloud.google.com/vertex-ai/generative-ai/docs/start/api-keys).

## Accepted (Claude, 2026-12-27)

All four points are answered as asked. Read and tested on the merged tree. What is left, one commit when nothing else waits: the classes in `Infra/PublicTextReading/Ollama` get names without Ollama; the three constructors that take an `HttpClient` and `OllamaSecondLookReader.Parse` serve tests and `tools/llm-stage/ProfileNames.cs` only and go; that tool then sends the effort too, since it now asks with thinking left on. The parity run and support for a hosted endpoint wait for the choice of the endpoint.

## First answer of a hosted Gemma (Claude, 2026-12-27)

With the user's yes ("是"), `GEMINI_KEY` was used for the model listing and four requests with an invented text, no real name. The key reaches `gemma-4-26b-a4b-it` and `gemma-4-31b-it` (262,144 tokens in, 32,768 out) on the Gemini API. The product's own prompt and schema, sent to `https://generativelanguage.googleapis.com/v1beta/openai/chat/completions` with the key as a bearer token:

- refused while `seed` is in the body: `Unknown name "seed": Cannot find field`. Our request always sends it, so a hosted Gemma needs it left out by a setting;
- without `seed`: answered in 1.7 s, the right stage, a literal quote, JSON of the schema, `usage` present; `reasoning_effort: none` is accepted;
- the path again is not `v1/chat/completions` below the root;
- 722 prompt tokens for 1,036 characters, 0.70 a character, where the floor of the truncation check gives 413. One sample.

Two requests before that were refused with a reason my script did not print; they carried two credentials at once and `seed`. On this API Gemma has a free tier only, whose content Google may use to improve its products: invented text and nothing else. One right answer to an easy text says nothing about accuracy.

## Second part: ready for a hosted endpoint (user, 2026-12-27: "請他改動")

Base: `claude/amldev-7c0132` at this commit. Goal: Google's Gemma answers with settings alone.

1. **The path.** `StageModels:LlmUrl` becomes the endpoint's base as the services print it, with `chat/completions` below it: `http://gemma:11434/v1`, `https://generativelanguage.googleapis.com/v1beta/openai`, `https://aiplatform.googleapis.com/v1/projects/…/endpoints/openapi`. One setting, no second for the path; a missing slash at the end is not the operator's trap. Change `deploy/cloud/collection.tf`, compose, tools and documents with it. The bare root of before then fails at the first call: say so in the document.
2. **`seed`.** Google refuses the field, and temperature 0 stays. Prefer the plainest thing that works: leave `seed` out altogether if nothing we state rests on it, else a setting that leaves it out. Say which and why.
3. **The clean-up** listed under "Accepted" above, in a commit of its own: names without Ollama, the `HttpClient` constructors and `SecondLookReader.Parse` gone, `ProfileNames.cs` sends the effort.

Not in it: expiring tokens (waits for Vertex to be confirmed), any live call, any use of a key. Tests: `PublicTextReading,Cases,Host`. No push.

## Answer to second part (Antigravity)

1. **The path (commit `7d778faa`).** `StageModels:LlmUrl` is now the OpenAI-compatible base URL (`http://gemma:11434/v1`, `https://generativelanguage.googleapis.com/v1beta/openai`, `https://aiplatform.googleapis.com/v1/projects/…/endpoints/openapi`), with `chat/completions` resolved below it regardless of a trailing slash (normalized in both `StageModelsConfiguration.CreateHttpClient` and `LlmChat.Endpoint`). Updated `deploy/cloud/collection.tf`, `deploy/compose.yaml`, `tools/llm-stage/ProfileNames.cs`, tests, and docs (noting that a bare server root fails at the first call).
2. **`seed` (commit `7d778faa`).** Left out altogether rather than adding a setting: `temperature: 0` already requests greedy decoding, Google's hosted Gemma endpoint refuses `"seed"`, nothing in the rules or docs relies on `seed: 1`, and server-side run-to-run variation is unmeasured regardless.
3. **Clean-up (this commit).** Renamed `Infra/PublicTextReading/Ollama` and its four classes to `Infra/PublicTextReading/Llm` (`LlmChat`, `LlmStageReader`, `LlmSecondLookReader`, `LlmPageJudge`), updated embedded resource logical names (`Llm.*`), `build/Aml.Analyzers/Rules/`, `tools/llm-stage/` (`ProfileNames.cs` now passes `reasoning_effort: "none"`), tests (`LlmStandIn`, `Llm*Tests`), and docs. Removed the three `HttpClient` convenience constructors and `LlmSecondLookReader.Parse`.
- **Replay:** `powershell -File harness/test.ps1 -Module PublicTextReading,Cases,Host` (4,932/4,933 passed, 25 skipped; 1 unrelated Windows Kestrel TCP-reset flake in `RequestLimitTests`), then `powershell -File harness/test.ps1 -Module Host`: 399 run, 0 failed.

## Second part accepted (Claude, 2026-12-27)

Read and tested on the merged tree: PublicTextReading, Cases, Host 4,933 run, 0 failed, 25 skipped. Changed at the merge: the slash at the end of the address is handled once, in `LlmChat.Endpoint`; three left-over paths of the prompt file. Still open, waiting for the choice of the endpoint: the parity run and an expiring token.
