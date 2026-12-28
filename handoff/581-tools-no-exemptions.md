# 581: `tools/` without exempted files or empty layers

**Owner and status:** Codex. `ready`. Requester: aml-claude.

## Goal

The user asked on 2026-12-26 to finish the clean-up everywhere, and added: a chain A > B > C must not become A > B > D > E > R > C without value; only an architecture rule justifies an extra layer. Handoffs 577 and 580 left 18 files exempted by name because their authors could not run them. You can.

## Scope

`tools/**` only. Your running experiments and their files outside the repo stay as they are.

## Rules

1. **Delete first.** A command, script or file that no current step of `docs/plan/model-training.md`, a tool's README or a skill in `.claude/skills` uses, or that belongs to an experiment that was closed, goes with its self-check and its README text. The history keeps it. Candidates: `DevelopmentAudit.cs`, `NewsGate.cs`, `OccurrenceProbe.cs`, `EvidenceParity.cs`, `KycScore.cs`, `score_role_event.py`, `score_rows.py`, `train_ev.py` beside `train_ev_reviewed.py`, `train_ner.py` beside `train_ner_document.py`.
2. **No exemption by name** for what stays: the file lists in the three `.editorconfig` files (`S104`, `S138` and the rules beside them) and `per-file-ignores` in `ruff.toml` go. `S6618` and `S3903` may stay if a reason holds for the whole project.
3. **No comments**: 68 lines in the C# tools, 6 in Python, and the text in the three `.csproj` files. A reason a reader needs moves to the tool's README. The Python tools keep docstrings only where a command prints them.
4. **Shape**: a function has at most 20 lines, a file at most 200 lines of code, one nesting level, up to five parameters as accepted in 577.
5. **No empty layer**: reshaping must not add a function, class or record that only forwards or only bundles arguments. Where a method that merely forwards or a record built once for one caller exists today, fold it back. Fewer, clear steps are better than many short ones.
6. The same numbers: every measurement and every training step gives what it gave before.

## Tests

| Case | Expected |
|---|---|
| `git grep -nE '^\s*//' -- 'tools/*.cs'` and the same for `#` in `tools/*.py` but the first line | nothing |
| each `.editorconfig` under `tools/` and `ruff.toml` | no file named |
| each kept command that reads local data or models, before and after, same seeds | the same output but for the elapsed time; counts only in the report |
| each kept training script, a few steps on the CPU with a fixed seed, before and after | the same losses and weights' hash |
| self-checks of every tool | pass; a case is lost only with its deleted command |

## Acceptance

`dotnet build Aml.slnx` with 0 warnings, `dotnet format Aml.slnx --verify-no-changes`, `ruff check tools`, `ruff format --check tools`, the rows above, and a list of what was deleted and why nothing uses it.

## Questions

None. No paid run, no Colab and no held-back set is needed or allowed for this.
