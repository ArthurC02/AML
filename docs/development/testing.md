# Testing

How a test is placed and designed, which check runs when, and what the two formal models state. Code: `tests/Aml.Tests`, `harness/`.
Expected results come from the [domain documents](../domain/identity-rules.md) and the [Golden Cases](golden-cases.md); the [build checks](build-checks.md) hold the tests' layout.

## Which check runs when

Each check runs for its reason and not otherwise; nothing larger is rerun to answer a smaller question.

| When | Check |
|---|---|
| while editing, and before a commit | `harness/test.ps1` on the changed type (`-Object`) or its module (`-Module`) |
| once, before a push, never while developing (user ruling) | `harness/verify.ps1` (`-Head` for the last commit): build, format, whole suite, unit time limit |
| after a Case flow change, by hand | [perturb one factor](../../tools/perturbation/README.md) and compare the decisions and workbook answers with the centre Cases |
| a package changed | commit its `packages.lock.json`: CI restores with `--locked-mode` |
| the search job, the lease or the page store changed | the [formal model](formal-models.md) concerned: `harness/check-models.ps1 [-Since <commit>] [-Model SearchRuns\|DocumentMarkers]`. CI runs it by itself, and `verify.ps1` where `AML_TLA_JAR` is set |
| what a Context holds or uses changed (a move, merge or split) | `dotnet run harness/modules.cs` after a build, before and after: cohesion and uses per Context; with two Contexts named, which types of the second the first needs. It judges nothing |
| functions or constants were added, before the commit | `twice-told . --since HEAD`; `--since origin/main` for a branch, `--tests` to add the tests. It lists candidates: those that are short or only look alike stay |
| `deploy/cloud` changed | `tofu fmt -check -recursive deploy/cloud`, `tofu -chdir=deploy/cloud init -backend=false`, then `validate` and `test`; `deploy/cloud/tests/*.sh` |
| `deploy/onprem`, an image or the compose file changed | `kubectl kustomize deploy/onprem`; `harness/verify-split.ps1 -Compose`, which runs both hosts in containers |
| the stage rules, a model or a prompt changed | the measurement of its skill: `measure-stage`, `gemma-stage`, `news-models` |
| a model is at hand | the opt-in model tests, switched on by `AML_*` variables ([training](../models/training.md)); no model is in CI, so they skip there |
| the user asks for it, never otherwise | [mutation testing](#mutation-testing) |

- `verify.ps1` works in a temporary worktree of `HEAD` plus what is staged: an unstaged change does not count, except `global.json`, which is taken from the working tree. It never reruns a failing test to clear it.
- `test.ps1` fails when a module or object asked for ran no test. A wrong argument exits with 2.
- CI runs on every push: locked restore, Release build, format, the suite, the models whose sources changed, both images and the deployment definitions.

## Layers

A test stands at the lowest layer that can show the behaviour. Every test has a kind (user ruling), which follows from what it does:

| Kind | Holds |
|---|---|
| `Unit` | one rule or type, in memory: no file system (not even a data or sample file), database, network, socket, host, real time, waiting, model file or generated set; no case over the [unit time limit](#speed-and-determinism) |
| `Integration` | several components together, or a real resource in process: SQLite, files, a pipeline, a [generated set](golden-cases.md#generated-sets), an exhaustive sweep. A test of one operation, setting, refusal, log line or contract is here too, also where it needs a host |
| `E2E` | a real use of the system and nothing else (`CaseScenarioTests`): the bank sends a Case's files, both hosts run as composed for production, and the test reads what a reviewer gets. Only the far end of the network is a stand-in (`BankAndCloud`). A new way the bank uses the system, or a source that can fail in a new way, is a scenario here |
| `Resilience` | delay, retry, timeout, back-off, budgets, caps, request limits, leases, concurrency, cancellation, deadlines |
| `Architecture` | the build's analyzers and the repository guards |
| `Performance` | the [cost bounds](#speed-and-determinism) |

- `Resilience` and `Architecture` win over the first three, whatever the test runs on.
- A cap that is a domain rule's own value (a candidate limit, a notes cap, a query count) is that rule's result and stays with the rule's tests.
- A class that mixes kinds is split.
- `AML0017` holds at least 2 Integration for each E2E and 3 Unit for each Integration. It counts methods: a `[Theory]` is one however many rows it has.

## Modules

A test class lives in `tests/Aml.Tests/<Kind>/<Module>/` and carries one tag attribute of its kind that names the product types it chiefly exercises, its objects. The module follows from the objects' namespace and is never typed. The modules are the six Contexts, `Host` (the cross-cutting folders of any project) and `Build` (analyzers and repository guards).

- A class over two Contexts goes to the later one; a class that serves two is split. A single test that asserts a later Context's behaviour lives in that Context's module.
- An earlier Context's type that only builds the input does not move a class, nor does a later constant read only to state the expected value.
- A Golden Case test or a generated set's test is in the module of what it measures. The generators stay in `Synthetic`, which `tools/Aml.MatchEval` and `tools/llm-stage` also use. Contract snapshots stand beside their tests.
- What two folders share, and every convenience only tests need, is in `Support`, never in `src/`. A test folder uses only `Support`, `Synthetic` and its own types (`AML0016`), so that a subset build compiles.
- A change in `src/<project>/<Context>/` is tested by that Context's module, one in a cross-cutting folder by `Host`.

## Test design

The purpose of a test is to find defects. Expected values come from the documents, not from running the code, and are exact: never only `NotNull`, `Contains` or a status code when the value is known.

- **Start from the rule's sentence.** Choose the technique, write its coverage items with the document's result, then look for the test that feeds each. It is a gap only where a plausible one-line change of the product would pass every test. Usual gaps: one side of a contract is untested, or a status is asserted and not the result.
- **Techniques.** Decision table: identity rows, the hard conflict gate with its downgrade, source conditions, Article 22, the flag merge; one `[Theory]`, a row a cell (the stage 3 table is `StageThreeRowTests`, its inputs `Support/PairInputs.cs`). Boundary values: on, just below and just above. Partitions: encodings, placeholders, widths, party types, flag spellings. State transitions: Case revisions and jobs. Error guessing: duplicate files, a corrupt byte, two workers on one job, a duplicated Profile key.
- **A data row stays when it can fail alone** (user ruling): another branch, the other side of a boundary, another partition, or a mistake that happened. Of rows that repeat a branch with another word, one stays; a vocabulary or table of the product is not copied into rows. Many rows are first a question to the product: a standard type or one table may replace the logic.
- **A row that runs no branch of its own is only a candidate for deletion.** First check that its expected result, the test's name ("every", "each") and the side of a limit are not its alone.
- **A test goes with the requirement it guarded.** "Never failed so far" is no reason to delete one.
- **A failing test points to its rule**: the tag's `Rule = "<domain document>.md#<section>"` is printed on a failure (`RuleOnFailure`). Read the rule before changing an expected value. `RepositoryFilesTests` holds that the section exists.
- **Behaviour against the documents** is not written into a test: the behaviour is fixed, or the document changes first.
- Time is `ManualTimeProvider`, never a sleep.
- The snapshots in `Integration/Host/Contracts` guard the OpenAPI document and the JSON Schemas.

**An invariant over a small finite space is swept whole**, as `Integration`, with the expected result taken from the domain document; example rows are for unbounded spaces. A sweep states one invariant and names the first violating combination.

| Sweep | Invariant |
|---|---|
| `DecisionTotalityTests` | every input has one identity decision, with reason codes in the catalog |
| `GateOrderTests` | the order of the hard conflict gate, for every set of rules that can hold together |
| `CombinationMatrixSweepTests` | the combination matrix is the same for every list type, and the leaning changes no pair result or priority |
| `EntityJurisdictionSweepTests` | a registration number is compared only in a known and equal jurisdiction |
| `NotesBirthSweepTests` | a far birth date in the Profile notes blocks a MATCH and never gives NO_MATCH |
| `EvidenceOrderTests` | a value that turns missing, or from missing to differing, never brings a MATCH nearer; a conflict is never a MATCH, nor are name, gender and nationality alone; nothing against a pair, or a differing name alone, is never NO_MATCH |
| `LinkedAgeSweepTests` | numbers joined by link material alone are never a certain age |
| `LookupNarrowingSweepTests` | a lookup leaves out nobody the bank would not conclude NO_MATCH on |
| `EnumCodesSweepTests` | every Core enum member has the code the JSON naming policy gives |
| `TextCleaningSweepTests` | reading folds text character by character and leaves the models' input unchanged |

Known break of `EvidenceOrderTests`: an age written after the birth date beside a name (`1950年3月4日生，69歲`) is not read, and the unread age keeps the stated birth date from concluding. It errs toward REVIEW and no collected text writes it, so it stays.

## Speed and determinism

- **No Unit case takes over 0.2 s, judged warm** (user ruling). The limit is on the test's own work, not on what a process pays on the product's first use. `harness/unit-time.ps1` reruns a slow case up to three times in a process warmed by `Support/UnitWarmUp` (`AML_UNIT_WARM_UP`); one run within the limit clears it, a failing rerun fails it.
- A first-use path the warm-up misses is added to its list (an entry point of the product, never a test), or its cost is fixed in the product.
- A slow Unit case is never excused, and there is no exclusion list. It moves by its cause: a resource, wait, pipeline or set to `Integration`, a cap or retry to `Resilience`, a sweep to `Integration` or `Performance`. Its data is never shrunk.
- **A cost test guards one known runaway cost, not speed.** It counts the processor time of the thread that works (`ThreadTime`), or its cycles for a ratio (`ThreadWork`), never elapsed time; work on several threads is measured on each. It is in the collection `Wall-clock bounded tests`, which does not run in parallel. Its bound stays under the cost it guards and is widened only when the measured statement alone takes more than a fifth of it.
- Elapsed time only ends a hang (`Wait.Hang`) and never decides an outcome.
- The suite starts with 128 pool threads (`ThreadPoolMinThreads`): computing and blocking tests starve the pool, and a test of several steps then misses its limit though the product is right.
- `TestDatabase` copies a template file per test. `ApiHost` is one host per class (`IClassFixture`), so each test uses its own trigger and subject ids. A test that waits for the job worker polls with `Wait.UntilAsync`.
- Classes are the unit of parallel execution: split a large one by topic.

## Mutation testing

Runs only when the user asks (user ruling), never over everything, through `harness/mutate.ps1 -File <file of src/Aml.Core>[,…]`, never Stryker by hand.

- Name only the files whose code or tests changed: a run repeats the covering tests once per mutant. The script ends it after 30 minutes and lets one run stand on the machine at a time.
- It builds `Support`, `Synthetic` and the Unit folder of the files' modules alone (`AmlTestModule`). Such a subset never reaches a gate: `test.ps1` and `verify.ps1` clear the variable, CI fails on it, and `AML0020` refuses it in a build file.
- Keep the Microsoft.Testing.Platform runner in `stryker-config.json`: under vstest every mutant survives.
- A timeout counts as detected, so read the `Timeout` count before the score.
- A mutant in a static field initializer is often a false survivor: the initializer runs once per test run.
- For a survivor, break the product line by hand, run the classes that should notice, and restore it. Only a break nothing notices needs a test.
- Coverage shows branches that never run, not that a wrong result would be noticed.
