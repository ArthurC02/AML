# The bank's API

The conventions of the business API: what a request may hold, how it is refused, what a view leaves out. The code starts at `src/Aml.Api/Cases/CasesEndpoints.cs`.
Routes, parameters, fields and the problem statuses of each operation: `tests/Aml.Tests/Integration/Host/Contracts/openapi.json`. What the calls do to a Case: [case lifecycle](case-lifecycle.md).

## Rules for every route

- Every route is in the group `/api/v1` (`BusinessApi.Root`, the prefix's one home); when the version rises: [decisions](../../decisions/sources-and-api.md#the-banks-api). `/health` and `/openapi/v1.json` have no version.
- There is no authentication; it will be the bank's Entra ID, wired only when the user says.
- **Nothing personal in a URL**, since proxies and servers log URLs: the searches that take a customer's name or reference are `POST` with a JSON body, and a file name and a page's URL travel in a body as well.
- Every `/api` response, errors included, is sent with `Cache-Control: no-store` and `X-Content-Type-Options: nosniff`. They are set as the response starts, because the exception handler clears headers set before it.
- No framework log line carries the URL, its query or a body, and no request span the query. An uploaded file up to 5 MB is buffered in memory, not in a temp file.
- Every JSON answer leaves out null fields (`HostSetup`); the summaries also leave out empty lists.
- Paging is by key, not offset: it never repeats a Case and skips none that existed when paging started. A Case search gives `nextPageToken` only when more follow; in a list paged by number, fewer items than `pageSize` means there are no more.
- The OpenAPI document and the published schemas are contract snapshots. The full views have no example, since they hold identifier values.

## Creating and re-analysing

- A create and a re-analysis read the files and check them, ask nothing outside the host, store the work and answer `202` with the Case's summary, `progress` `RUNNING`. A request refused stored nothing. The analysis, the receiving of the URLs and the list search are done by the [`ANALYZE_CASE`](jobs.md#job-types) job.
- `createCase` takes multipart and JSON and reads both itself, so another content type is its `400`, not a `415`.
- `pageUrls`: URLs whose pages the Case does not wait for ([received URL](../public-text-reading/received-url.md#a-cases-urls)).
- `searchList` also has the subject's candidates found in the list database ([candidate retrieval](../identity-adjudication/candidate-retrieval.md#the-list-search-of-a-case)): the input gains `名單搜尋.json` and `名單資料_<id>.txt` for each evaluated candidate the caller sent no file for, all of one list version.
- The search's own result and the text of a pinned page are always the ones in the input: a sent file ending in `.json`, as both of those do, is refused for its type.
- A Profile or news file sent for a Profile that is no row of the candidate table is refused (`NOT_IN_CASE_TABLE`).

### Input files

- A file is at most 5 MB: a multipart file by its own bytes, a file sent as JSON text by its UTF-8 encoding, so the same CP950 export counts larger as JSON. A body over `Api:MaxRequestBytes` is `413`.
- Every uploaded file is decoded by one rule ([input files](../parties-and-lists/input-files.md#encoding)). Its SHA-256 in the lineage is of the uploaded bytes for an upload, of the UTF-8 encoding of the text for JSON input and a job's re-analysis.
- A file name is plain on every OS alike: no folder, control character or one of `\ / : * ? " < > |`. Two files that read as one name in any letter case are refused. A multipart client's folder is dropped first and never echoed back.
- The required-file check runs in the case reader (`TxtCaseReader.RequiredFileProblem`), which reports every unusable input as `CaseInputException`; the endpoints turn it into a problem, a job into `INVALID_INPUT`.

## Errors

- Every 4xx and 5xx response is an RFC 9457 problem with `errors[]` (what is wrong where) and `fix` (what to send instead). `type` is the problem's entry in the code catalog, `/api/v1/codes/{code}`, kind `PROBLEM`, which says when it is answered.
- `title` is that entry's name, set as the problem is written (`ProblemResponses`) from the code texts each host composes: the bank host the whole catalog, the platform only the codes it answers with, never the Case's catalog.
- A Profile search that finds the list changing on each of three reads is `503 LIST_CHANGING` with `Retry-After: 1`; a Case's own list search [waits instead](jobs.md#error-codes).

### Declared problems

- The problem statuses of each operation are declared in `tests/Aml.Tests/Integration/Host/Contracts/openapi.json` (`ProducesProblems` on the route). Two more can come from any URL and are declared nowhere: `404` where no route matches, and `405`.

### Unknown fields

- A JSON body with a property its type does not have, or a multipart form with a field or file part the operation does not have, is refused whole (`UNKNOWN_FIELD`), and `fix` lists the fields the operation takes. Otherwise a misspelt `pageUrls` would analyse a Case without the page and say nothing.
- A JSON body holding a field or a file name twice is refused too: the last would win, and an earlier `pageUrls` be dropped as silently.
- The name sent is the caller's text and is never echoed. Names are matched in any letter case; a file name (a key of `files`) is not a field.
- An unknown query parameter is ignored.
- The rule belongs to the request types and to the options requests are read with (`RequestFields`), not to `AmlJson.Options`, which reads stored records. A new JSON request type must be added to `RequestFields.RefuseUnknown` in `Program.cs`.

## Code catalog

- `Core/Cases/Codes/CodeCatalog` joins the code table each Context holds and fixes the order they are served in.
- A value with detail attached is listed under its key (`ENCODING_FALLBACK:<file>` → `ENCODING_FALLBACK`); a value joined with `；` holds several codes.
- Every enum a response, the report or a stored record writes, and every closed set of string codes, is a kind with an entry for each value.
- An entry is keyed by its kind and code together, since one spelling can be a code of several kinds (`CONFLICT` a comparison status, an evidence direction and an assumption). `GET /api/v1/codes/{code}` then needs `kind=`, and without it answers `400` naming the kinds.

## Profiles

### Profile import

- The content hash is the SHA-256 of the normalized export text: an HTML page is first converted to its export text; the BOM is dropped, line endings become LF, trailing blanks and trailing empty lines are removed. CRLF and LF copies, and the `.txt` and `.html` of one Profile, therefore hash the same.
- An unchanged hash keeps the current version; a different one captures a new version, and the old one is kept.
- Rejected, by file name: a name that is not a Profile file; one Profile twice in one import; content whose `Profile_ID` is not the ID in the file name, or that the Profile reader cannot read.
- An import does [nothing to a Case](../../domain/case-and-explanation.md#what-starts-an-analysis).

### Profile search

- `truncated` is true on every candidate when the result holds fewer Profiles than matched, or more than `top`, because exact alias and reading matches are never cut.
- The index is built from one list version (read before and after its Profiles) and rebuilt on the first search after a capture; searches that arrive during a build wait for that one build.
- Known limit: the texts of the whole list are kept in memory with the index, so that a search returns texts of the version it searched. When the list grows too large for that, read them from the store by id and version.

## Views

- A Case, an alert and a Profile are returned whole by default, identifier values included; `view=summary` leaves detail out and never adds any (`CaseViews`, pure functions over the stored revision). The summaries hold no field marked `IDENTIFIER` and, of the `PERSONAL` fields, only names.
- **Case summary**: HIT pairs come first, then the rest by review priority, then alert number; at most 10 are listed and the rest counted in `omitted`, so a HIT is never omitted while a non-HIT line is listed. The conclusion sentence says when a newer revision is not complete.
- **Alert summary**: up to 3 decisive pieces of evidence, without the compared values. Decisive is: IDENTITY_DOCUMENT for a direct identification MATCH; DATE_OF_BIRTH for a direct name and birth MATCH; the strongest support for stage 3 rows 2 to 5; otherwise the conflicts whose code appears in the alert's reason codes, in that order. A rule with no evidence of its own lists none; on row 6 without conflicts the note 「僅前提條件相符」 stands in.
- The alert views read the effective revision unless `?revision=` names another.

## Published schemas

- `GET /api/v1/schemas/{name}` serves the JSON Schemas of the stored records and the views, generated from the Core records (`CaseSchemas`). They are the reference for field names and meanings: a new field needs `[Description]`, and personal data its sensitivity mark.
- `x-sensitivity` is `PERSONAL` or `IDENTIFIER`; an unmarked field is public. A consumer that passes data on, for example to a model, uses the marks to leave fields out, or asks for `view=summary`.
- `schemaVersion` is `StoredFormat.Version`: a changed record [raises it](persistence.md#stored-format), an added optional field does not.

What a schema does not say:

- A Profile's key names its source: `DJ:`, `WEB:` or `JY:`.
- The first of an identity result's `reasonCodes` is the deciding one.
- `stage3Row` is null for a direct MATCH, a hard conflict and some non-Person records. In `wouldChangeIf` it is absent where stage 1 would conclude.
- An evidence's `sources`, on text-read evidence only, name the documents it rests on by the explanation's source ids (`DOC1`, `<key>#news-2`, a page id, `<key>#notes`).
- The Profile's related people past the first five are in `relationships` (`SUBJECT` from the bank data, `PROFILE`).
- The screened subject is not part of the stored result: the revision stores its input files instead.
- A candidate row's four source flags are kept exactly as read, and `NO` is a value; a flag no row gives stays `MISSING`.
- A tax ID shorter than eight characters is none. An address with a postal code only (`POSTAL_CODE_ONLY`) is shown, never compared.
