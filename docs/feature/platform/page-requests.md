# Page Requests

How a page is asked for, waited for, reused and removed: `readUrls`, `getDocument`, `getDocuments`, and the pages a grounding search submits.
Code: `Services/PublicTextReading/Documents/DocumentReceiver`, `Platform/PublicTextReading/DocumentsEndpoints`, and the bank's clients `PlatformDocuments` and `PlatformSubmission`.
Rules of every operation: [contract](contract.md). Where pages are stored in the cloud: [page store](page-store.md). How one is fetched and read: [page reading](../public-text-reading/page-reading.md).

## The operations

`readUrls` and `getDocuments` serve a Case's URLs with their job, the judgments a lookup found, and a search run's pages. The bank does not call `getDocument`; it is there for another caller.

- **`readUrls`** takes every news URL of one request. A URL that breaks a rule (`PageUrl.Read`) is answered `{ rule }`, never the URL, and nothing is queued for it. A receipt never holds the page's text, persons or reading.
- **`getDocuments`** answers the same pages by their ids, for a caller that did not wait or whose stream was cut off.
- **`getDocument`** answers `404`, naming the route's template only, for a path segment that is no page id and for a page not kept.
- **The text** comes only for `includeText: true` (`DocumentStream.Evidence` drops it otherwise): a public page's text is untrusted input, and a caller that need not check quotes against it is not handed it unasked. The bank asks for it, since it pins the page and checks each quote.

## The stream

`application/x-ndjson`, a line a page, each flushed as soon as it is known. `searchWeb` answers its pages the same way; `readText` has the same lines, heartbeat and last line, with items for page ids and no head line.

1. `readUrls` and `searchWeb` first submit, so a refusal keeps its status, then send the head line.
2. `document: null` for every id no page has; then every page already settled (`READ`, `REFUSED`, `FAILED`), in the request's order, each distinct id once.
3. While the wait lasts, a line for each page as it settles.
4. Whenever no line was written for `GetDocumentsRequest.HeartbeatInterval` (10 s), a heartbeat `{ waiting[] }`: it keeps a proxy from closing a quiet stream and lets the client's idle bound be a plain 30 s.
5. The last line `{ end: true, complete, pending[] }`, `complete` exactly when `pending` is empty.

- **The head line alone.** A `readUrls` or `searchWeb` request whose `Accept` names `application/json` and nothing else is answered with the head line's object, and no page is read for it. The bank asks so, since it asks for the pages by their ids afterwards.
- **A stream without its last line was cut off**: the platform unavailable. **The fetches do not depend on a connection**: every fetch is a job queued before the head line, so a caller that has it goes on by `getDocuments`, submits no URL and asks no query again.
- **Memory.** `DocumentReceiver.GetAllAsync` is the one way pages are read in number on either host: `DocumentsPerRead` (20) at a time, then the pages still `PENDING` every `SettlePoll`. So memory holds one read's pages, about 200 MB at most, not the request's.

## Reuse

This is the reuse rule's one home; `DocumentReceiverTests` holds the matrix.

| The page | A submit |
|---|---|
| kept and `READ` | answered as stored whatever its age (user ruling); there is no deliberate re-read |
| `REFUSED`, `FAILED`, or transient and `READ` | answered as stored when fetched within a day (`DocumentReceiver.MaxAge`), else queued again |
| `PENDING`, or no fetch time | queued: the day's job if it is there, else a new one |
| transient, and removed at its bound | queued as a new page |

- A submit by URL makes a page kept before it is read.
- A stored page has at most one fetch job a UTC day (`FETCH_PAGE:<documentId>:<day>`), so `readUrls` is idempotent by page and day. `searchWeb` keeps nothing of the query: asked again, it asks the provider again.
- In the SQLite store one request costs at most three writes for each 500 ids (`DocumentStore.IdsPerStatement`), none sharing a transaction with another ([persistence](../cases/persistence.md)).

## The transient bound

How long a page that only a grounding search submitted is held. The submitting operation alone says which a page is (`GroundingSearch` submits through a `DocumentReceiver` made `transient`): no caller states how long a page is held, and none can remove what another may be reading. **Kept wins**: a submit by URL makes a transient page kept, a search's submit of a kept page leaves it kept.

- **The rule.** A transient page is removed once its latest request is `DocumentReceiver.TransientFor`, **2 hours**, ago or more, and never while `PENDING`. Two searches that share a page move the bound for both; reading a page by its id is no request. Its `FETCH_PAGE` jobs go with it, since their payload holds the URL.
- **Why 2 hours.** It is above the longest a search run can need its pages, computed in one place (`SearchOptions.LongestRun`): 90 minutes by the defaults. **A bank host that searches does not start when its own settings come to more than the bound** (`HeldDocumentsWaitTests`). The hours a search may wait for a source before any query is answered are not in it, since a page exists only from the first answer on. Not counted either: how long a host stays down between attempts, and an attempt given back to another revision of the Case.
- **A page gone while a run still waits** is `null` in `getDocuments`, and the run counts it as not read: never as read, and never asked for again, since only a new, paid query could submit it.
- **What runs it.** One timer a store, and no submit: in the cloud the [sweep](page-store.md#the-sweep), in one process every round of the job worker (`PageFetcher.UpkeepAsync`). Until it comes, a page past the bound is still answered, and a submit reuses it as one within the bound. In one process the jobs are deleted before the page, so that a stop between leaves a page without jobs for the next removal.

## The bank's client

It sends the URLs in requests of up to 500 under one deadline, `Platform:TimeoutSeconds`, with no wait, reads the head lines alone, and asks for the pages by `getDocuments`. A wait is asked in one request only, so a wait for more than `IPublicDocuments.MaxWaitedDocumentIds` ids, or one that is not whole seconds, is an `ArgumentException`.

- **Two bounds**: no line for `PlatformDocuments.IdleBound` (30 s) from when the read of the next line starts, and the whole read no longer than the wait plus `Platform:TimeoutSeconds`. *Known limit:* the length of one line is not bounded, so a line that never ends is cut only by the overall bound.
- **Unavailable** (`PlatformUnavailableException`): another media type, no last line, a line that is not JSON or not the contract's (an id not asked for or given twice, a page `PENDING`, a heartbeat or last line naming other ids than those not answered), a transport failure, either bound passing.
- **A partial read is never whole.** A page is yielded once its line is checked, but the caller acts on the set only when the read has ended with its last line, so a failure pins and settles nothing.
- **What it checks of a page** (`PlatformReadDocumentTests`, one row a rule): a canonical URL that is the page id's, a judgment under the id its key gives; the fields its status needs and no others; a publication date exactly when the source is not `MISSING`; the text no longer than `readText` takes, so a pinned page never makes a later `readText` fail; the reading against the text; the page assessment against its own fixed rules. It cannot recompute `contentHash`. A wrong value refuses the whole answer.
- **The persons' keys are not taken from the platform**: the client numbers them itself, so a key cannot name a list Profile or another person.
