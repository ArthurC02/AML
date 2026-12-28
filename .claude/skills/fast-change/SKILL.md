---
name: fast-change
description: The quickest safe way to make a wide C# change, with the tool for each job and what it costs. Use before renaming or moving types, cleaning up style or dead code, reshaping functions, changing more than about ten files, or splitting such work between agents.
---

# Fast change

What costs time is preparing tools, editing by hand what a tool can edit, and running the same check again. A rename of 1,130 symbols (2026-12-25) took 70 minutes: 20 to get a tool working, 14 of renaming, the rest 556 edits of strings by hand and repeated full suites.

## The tool for each job

| Job | Tool |
|---|---|
| who uses a symbol, where it is declared | the language server (find references, go to definition), or `git grep -n`; not file after file |
| rename types, members, locals | Roslynator `rename-symbol`, below |
| style, unused `using`, order | `dotnet format Aml.slnx` |
| repair one diagnostic everywhere | `dotnet format Aml.slnx --diagnostics <id> --severity info`, or `dotnet roslynator fix Aml.slnx --supported-diagnostics <id>` |
| candidates for dead code | `dotnet roslynator find-symbol Aml.slnx --unused`, then check each: a route's `TryParse`, a JSON class and what `tools/` uses are false hits. It stops on `Aml.Infra` (`extension` blocks): add `--ignored-projects Aml.Infra` |
| text in many files (docs, JSON, SQL) | `git grep -l` for the list, then the edit tool; a script only for files that are not C# |
| move a file | `git mv`, then the namespace; mechanical references in `tools/` move in the same change |

`dotnet tool restore` gets Roslynator. These tools may change C#; a script or stream editor of your own may not. List first, then read the diff.

## Rename

1. Write the map once, outside the repo. The key is `symbol.ToDisplayString()`; a wrong key renames nothing, so count the renames in the dry run against the map.

   ```csharp
   public static class Names
   {
       private static readonly Dictionary<string, string> Map = new() { ["Aml.Services.Search.HeldDocuments"] = "KeptDocuments" };
       public static bool Match(ISymbol symbol) => Map.ContainsKey(symbol.ToDisplayString());
       public static string NewName(ISymbol symbol) => Map[symbol.ToDisplayString()];
   }
   ```

   (with `using System.Collections.Generic;` and `using Microsoft.CodeAnalysis;`)

2. `dotnet roslynator rename-symbol Aml.slnx --dry-run --match-from Names.cs --new-name-from Names.cs`, one to three minutes; then without `--dry-run`. `--scope type` alone is faster.
3. It does not touch strings. List them in one pass before editing any: `git grep -n -E '<old names, JSON fields, codes, routes, columns, settings>' -- src tests deploy harness docs`. Decide the exceptions there too.
4. Rename files with `git mv`, build, then `AML_UPDATE_SNAPSHOTS=1` once, and read the snapshot diff.

## Checks, and what they cost

| Check | Time on a quiet machine |
|---|---|
| one module's tests | seconds to half a minute |
| build and format | 0.5 and 1 minute |
| the whole suite | 1.5 minutes, before a push only |
| the gate | 4 to 5 minutes; 8 to 13 beside other agents' suites |

- Editing and merging: the tests of the modules touched. Pushing: the gate, once. A step that touches every layer is one commit, not one a file.
- Code that runs per character, pair or alias: time it right after the change against the old form. A cleaner index search was 34 to 44 percent slower, found only at the end, and had to go back.

## Handing work out

- Prove the tool on one case first, then put the working command in the brief.
- Split by folder, so that no two agents write one file; a rename that crosses folders goes alone, before the split.
- Ask for finished parts as they stand. Read the diff while the modules' tests run, and let the reviewer read at the same time.

## When a tool fails

Ask what is special about this repo before replacing the tool: reduce to the smallest solution that fails, then to the project and the item. Roslynator could not open `Aml.slnx` because the test project was given the analyzers' sources as additional files; one condition on `DesignTimeBuild` in `Directory.Build.props` repaired it, where a tool of our own had cost 20 minutes. Errors the language server reports in another worktree are often stale: the build decides.
