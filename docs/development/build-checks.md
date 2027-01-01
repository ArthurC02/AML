# Build checks

What the build refuses, what each check does not see, and the structure rules only review keeps. Code: `build/Aml.Analyzers`, one data file per rule in `build/Aml.Analyzers/Rules`; the root `Directory.Build.props` and `.editorconfig`.
The project map and the shape limits are in [AGENTS.md](../../AGENTS.md#projects-and-dependency-rules).

A rule about the source's structure is a check of the build, not a test (user ruling). The analyzers run in every project but `tools/` and fail a plain `dotnet build` with the file and line.

- **To change a list, an order or a limit, edit its data file.** Rows and blank lines only, no comments. A missing file, a malformed row, or a row naming what no longer exists is that rule's error at that line.
- An analyzer's logic is tested on invented sources in `tests/Aml.Tests/Architecture/Build`.
- An edit of `build/`, `Directory.Build.*` or the rule data is caught by review alone, so say in the report that you made one.

## Solution structure

What [AGENTS.md](../../AGENTS.md#projects-and-dependency-rules) does not say of the projects:

- `Aml.Contracts` holds how Core's records are written as JSON and the platform contract's wire types. It is a project because Services, Infra and both hosts use it, while Infra may name nothing of Services but `Ports`. Members of Core's records left out of the JSON are named in `AmlJson.CoreMembers`.
- `Aml.Hosting` holds what both hosts compose alike; Services and Infra stay free of hosting code.
- `Aml.Platform` holds public data only. It runs as one process on its SQLite file or, by `Platform:Role`, as one of the cloud services ([on GCP](../feature/platform/on-gcp.md)).
- `tools/` is built by CI and not checked by our analyzers. Data, labels and models stay outside the repository, found through `AML_*` variables or arguments. A tool prints counts only: the data is sensitive personal data.
- In `Aml.Infra` one technology is one folder inside its Context, and no technology folder of a Context names another.

Kept by review, not by the compiler:

- Case state is written only through `ICaseStore`: `CaseIntake` creates a Case (`CreateAsync`), `CaseService` alone accepts a revision (`AcceptAnalysisAsync`). A Case changes only by `CaseRecord.Accept`, which returns the next Case.
- A storage port lives in Services (`Ports/`), since no Core code calls it. A model or source port lives in Core with the domain that calls it.
- The platform client's exceptions are in `Core/SharedKernel`, so that Services and the API classify them without Infra. Its answer checks need the Case's code catalog, which the composition root hands over as a function (`AML0008`).
- Only the host that composes a `PageFetcher` runs `FETCH_PAGE`. A bank host with `Platform:Url` has none and dead-letters such a job (`JOB_NOT_ON_THIS_HOST`).
- The test project references `Aml.Platform` under the alias `platform`, beside the bank host's `Program`.
- **Gates.** Mutual exclusion is a `SemaphoreSlim`, not `lock`; another primitive only where it is necessary, with its reason in a document (user ruling). A gate is released on every path and is not re-entrant. A gate that guards state is not held across an `await`; one that puts work in turn (the database's writer, a site's requests) is.

## Namespace order

The namespaces of each project under `src/` form one order, and a file uses only those before its own, so no two refer to each other. Folders are namespaces; after a project's cross-cutting folders come the [six Contexts](../domain/contexts-and-boundaries.md).

- The order is `Rules/<project>-namespace-order.txt`, one namespace a line. Place a new namespace in it. A `forbid` row keeps apart a pair the order would allow.
- A parent namespace that declares no type has no row.
- The source conditions' namespace is `Cases.Conditions`: a namespace `Cases.SourceConditions` would hide the class `SourceConditions` from every Case file.
- A host's `Program.cs` is in no namespace and outside the order.

## Rules

Shared blind spot of the rules that read text (`AML0007`, `AML0008`, `AML0009`): they do not see a type reached through an alias, a `var` or a generic argument.

| Rule | Holds | Does not see, or lets off |
|---|---|---|
| `AML0001` | no comment in C#, and no pragma that silences one of our rules | |
| `AML0002` | one file-scoped namespace `Aml.<project>.<folder path>` a file, no `using` after it, no type in a project's root namespace; a host's root `Program.cs` holds only top-level statements and its partial `Program` | an inactive preprocessor branch |
| `AML0003` | the [namespace order](#namespace-order), and no `global using` of the project's own namespace | a type reached through a `var` or a value's member; an inactive preprocessor branch |
| `AML0004` | exactly the listed project references, and no chain from one host to the other | a reference added through a `Directory.Build` file |
| `AML0005` | `Aml.Core` takes no package but the linter, and no framework or assembly reference | |
| `AML0007` | Infra names of Services only `Ports` | |
| `AML0008` | no file under a listed path names the listed namespace of Core: the platform, contracts, shared hosting and search name nothing that decides about a customer, the job dispatcher nothing but `SharedKernel` | |
| `AML0009` | the ambient resources in Core (files, network, clock, random, JSON, console, tasks) are exactly the listed uses, one row an occurrence | a `using static`; a hole of a raw string with more than one `$`; another spelling than its patterns |
| `AML0010` | in `src/`, no `if`, loop, `switch`, `using` with a resource or `lock` inside another, a lambda between them included | a `try` is no level (user ruling), `else if` is at its `if`'s level, stacked `using`s are one. Sonar's `S134` is not used: it misses a deconstructing `foreach`, a `using`, a `lock` and a lambda in a field |
| `AML0011` | text cleaning is in its module only | cleaning inside a string or a regex, 一 as a range end, the same idiom spelled another way, characters it does not list |
| `AML0012` | only the listed files name the score; the analysis neither takes nor returns it | a score passed on under another name |
| `AML0013` | the deciding code names no news digest and no news model readout; the analysis gets the stage readings alone | a digest passed on under another name; a deciding file outside the listed folders and files |
| `AML0014` | the identity folder reads an attached item's text only in the one adapter; the Profile's own notes are list data and let off | |
| `AML0015` | the source condition's deciding files read no news text | a string method on a value it does not know as text; a second violation on an allowed line; a deciding file not listed |
| `AML0016` | the [test layout](testing.md#modules) | |
| `AML0017` | the [pyramid's ratios](testing.md#layers), a guard and not a target: raise one when a kind grows out of shape | |
| `AML0019` | each project has the properties `Directory.Build.props` gives; without them every other rule would pass unread | |
| `AML0020` | no build file or analyzer config of `src/`, `tests/` or the root switches a rule off, quiets its id or sets a subset build | `generated_code = true`; a config under `build/`, which `RepositoryFilesTests` reads |
| `AML0021` | a file uses the SQL statements of the one module it owns, and at least one; a file not listed uses none | a key assembled from characters or taken from configuration |
| `AML0022` | a technology's or vendor's name is in its adapter and where the adapter is chosen, literals included | a name inside a longer word: `excellent` is not Excel, `SqliteDatabase` is SQLite |
| `AML0023` | at most 3 parameters, in `src/` | see [shape limits](#shape-limits) |

The retired ids `AML0006` and `AML0018` are not reused.

## Shape limits

- Sonar's `S138` (20 lines a function) and `S104` (200 lines a file) are errors in `src/`, `tests/` and `build/`, with the numbers in `build/SonarLint.xml`. `AML0023` holds the parameters, since Sonar's `S107` cannot be told to leave out a `CancellationToken`.
- Not counted by `AML0023`: a `CancellationToken` (user ruling), a record's fields, the fields of a `[LoggerMessage]`, a `[DllImport]` or `[LibraryImport]` method, an override or an interface's implementation (the interface itself is reported). An indexer's parameters count.
- `S138` does not count a field or property initializer, so a table of test rows is one.
- An exception is a `[SuppressMessage]` at the place with its `Justification`: a route handler bound from its request, a class given its services, a list read in order.
- `S104` stands at a file's first line, where no attribute reaches. A file let off has its own section in `.editorconfig` and an `off` row in `build-switches.txt`; only the two code tables `CodeCatalog.cs` and `ReadingCodes.cs` have one.
- `CA1031` is suppressed only where one failed piece of work must not end the others and the failure is recorded or handed on.
- An unused `using` (`IDE0005`), a nested conditional (`S3358`) and a parameter nobody reads (`S1172`) also fail the build. The Sonar rules set to `none` in `.editorconfig` give mostly false hits here.

## No rule is switched off

- Every rule of ours but `AML0023` is an error the compiler may not configure: no `#pragma`, severity or `NoWarn` works. A suppression attribute does, so `RepositoryFilesTests` fails on any that has no `attribute` row in `build-switches.txt`; those of `AML0023`, `S104` and `S138` need only their `Justification`.
- `RepositoryFilesTests` reads the build files from disk again, because `Aml.Core`'s project file could switch off the analyzer that reads it.
- **Not closed**: a property on the command line, in the environment or in a `Directory.Build.rsp` above the repository; a build file outside `src/`, `tests/` and the root, reached by an `Import`; a target that removes the analyzers after the test project's analyzer list is written; a `DiagnosticSuppressor` in a referenced package; a build file that sets `DesignTimeBuild`.

Traps in the build files:

- `IDE0005` needs `GenerateDocumentationFile`. The sources hold no XML comments, so `CS1591` is off, and the file is kept out of the output: the OpenAPI generator would read it into the served document.
- The `IDE` rules stand in a section of `.editorconfig`, because `dotnet format` does not read the condition in `Directory.Build.props`.
- The test project's analyzer list is joined by `|`: an `.editorconfig` value ends at `;` or `#`.
- `CA1716` is off because the domain's own names clash with keywords of Visual Basic alone.
- `global.json` selects Microsoft.Testing.Platform, which xunit.v3 needs on .NET 10.
- `.gitattributes` keeps LF in every checkout, since scripts and images run on Linux, and leaves `domain-memory/` byte for byte, since its tool hashes it.

## Packages

Versions stand only in `Directory.Packages.props`. Core, Contracts and Services take none but the linter. The licence rule is in [decisions](../decisions/platform-and-licences.md#licences).

- The news models and the stage classifier tokenize with our `BertWordPiece`, not `Microsoft.ML.Tokenizers`: that one drops characters the training tokenizer keeps (○ in 王○○, ⑴).
- `SonarAnalyzer.CSharp` stays at 9.32, the last version under the LGPL. It ships with nothing.
- Swashbuckle serves the Swagger UI only; the OpenAPI document is `Microsoft.AspNetCore.OpenApi`'s.
- Not used: MediatR, AutoMapper, FluentAssertions (licences); EF Core; Serilog, since the built-in JSON log and OpenTelemetry suffice; FluentValidation, since validation is explicit.

## Third-party data

- `Aml.Core.csproj` embeds every `*.txt` of a `Data/` folder under its bare file name, so two tables may not share a name.
- Sources, licences and changes are in [THIRD-PARTY-NOTICES.md](../../THIRD-PARTY-NOTICES.md), and each file's header repeats its attribution. That file and `licenses/` are copied into every build output that contains Core and must ship with it.
- `possibly-same-characters.txt` and `hans-hant-reading.txt` are the project's own, curated by hand.
