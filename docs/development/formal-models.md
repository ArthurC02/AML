# Formal models

Two TLA+ models in `harness/models`; TLC visits every reachable state of a few small worlds. They need Java and `tla2tools.jar`. The worlds, their bounds and the invariant each fault must break are in `harness/check-models.ps1`.

- **They check the design, not the code.** Nothing binds a model to the C#: each step it relies on keeps its test on the real store, and a change of the job or store changes the model with it.
- A world named `fault-…` must break: each stands for a rule the design needs. A fault that needs more than a world's bounds is not found.
- The script lists each model's source folders and fails when one is gone, so a move of code changes that list too.

## Model of the search job

`SearchRuns.tla`: the `SEARCH_WEB` job of one Case ([rule](../feature/search/grounding-search.md)), its runs, the Case's revisions, the pages the runs share and the job lease. A step is a database transaction or an outside call; an attempt may stop or lose its lease between any two.

- **Must hold.** A query is asked again only when the attempt or the answer was lost between the lease check before sending and the storing of the answer, never because pages could not be submitted. A run with pages not submitted or a query not answered says so in its revision. A run writes at most one revision; a completed run names exactly that one and stays completed. No run or page waits behind an ended job. Every run ends.
- **Rules the faults guard.** A run is stored after each query (`SaveEach`). A run and its write intent are saved only under the job's lease, in the same statement (`GuardedSave`). A later attempt always writes a revision where the Case is still at the one an earlier attempt announced its write on (`Announces`). The wait for a source has a bound (`Bounded`).
- **Other switches.** `GapInWrite`: a lease may pass on between its renewal and the write it covers. `SourceFails`: the source may be away or refuse a query. `MaxWaits`: deferrals before the source is given up. `MaxLost`: crashes and lost leases together. `MaxInputs`: re-analyses that leave out the found pages.
- **Values of a run.** `unsent`: no query so far could submit its pages. `unread`: a page was not read or a query not answered. `answered`, `missing`: a query was, or was not, answered. `gone`: the source was given up and the rest is recorded unasked. `Away`: the source is away at a call.
- **Coarser than the code**: reading the pages found is one step, and so is deciding a page's reuse with marking it.
- **Not modelled**: the leases of `FETCH_PAGE`, a stored page fetched again, a page whose text changes between runs, a host's clean stop.

## Model of the page store

`DocumentMarkers.tla`: one page of the [cloud page store](../feature/platform/page-store.md), its object under a generation, its marker, the transient markers and the tasks. A step is one request to storage or the queue; a process may stop or stand still between any two.

- **Must hold.** A page with a step left has a marker listed. No kept page is deleted. No facts are written for a transient page. A fetch is stored only for the request it was begun for. A page goes only once its latest request is as old as the bound, and never while `PENDING`.
- **Processes of a world.** `QT` a search's submit, `QK` a submit by URL, `KP` a page kept that is there, `OM` a submit that stopped at its marker, `RA` a search asking again for a page that is there, `EX` the bound, `SW` the sweep, `TK` one task delivery at a time.
- **Switches**, `TRUE` for the store as it is. `Remark`: a write that stood still for the grace marks its work again. `Naming`: a task whose marker the page does not name makes the page name it. `GenDelete`: a marker is deleted only at the generation it was read by.
- **Not shown.** That a `PENDING` page ends is checked in one world only. That the facts come, and that a transient page goes, rest on `CloudDocumentOrderTests`, which runs the store itself.
- **Not modelled**: a second page, a request under another day's job, the text and the fact store, more than one attempt of a task, clocks that differ, the bucket's lifecycle rule. A second submit with both the sweep and a task is too large to finish; each is checked without the other.
