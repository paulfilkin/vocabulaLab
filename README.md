# vocabulaLab

A private MCP server for terminology research on vocabula's termbases.  vocabula's Assistant, or any MCP client, calls
its tools to check documents and translations against a `.ttb` termbase and write reports.  The server measures; the
AI model only calls it and passes on what it finds.

This repository is private.  Please don't share its code, releases or reports outside the people invited to it.

## What it does

| Tool | What it does |
|---|---|
| `check_document`, mode `before` | A document being prepared for translation: which termbase entries its source terms use and in how many segments, as they are or inflected, the share of segments with a termbase term, each entry's preferred target term, the termbase's readiness for the entries used, and the frequent terms the termbase lacks.  Reads `.docx`, `.xlsx`, `.pptx`, `.txt`, HTML, XML, `.sdlxliff` and `.tmx`. |
| `check_document`, mode `after` | A translation (`.sdlxliff` or `.tmx`): for each segment whose source has an entry's term, whether the target used the preferred term (as it is or inflected), an admitted term or none, any deprecated term, and the entries translated in more than one way.  Also writes an Excel review workbook of the findings. |
| `check_document`, mode `target_only` | A translation without its source: the termbase's terms it uses by status (preferred, admitted, forbidden), and the entries found with more than one of their terms. |
| `compare_translations` | Two translations of one source, for example without and with the termbase, or human and machine: the after check on both, segment by segment, with the change from the first to the second in percentage points.  Also writes a blind review workbook: a person marks the errors in each version of each segment without knowing which translation it came from. |
| `list_studio_projects` | The Trados Studio projects on this computer, from Studio's own projects lists, so the Assistant can offer them instead of asking for a path. |
| `summarise_review` | A review workbook a person has filled in (an MQM category and severity for each finding or error): the counts, the penalty total, the penalty per 1,000 words and the MQM quality score, with pass or fail against a threshold.  For a blind review, the figures for both translations and the difference between them, with a 95% confidence interval and a sign test. |
| `run_translations`, `translation_status` | Translates a source with an LLM (Anthropic, OpenAI or an OpenAI-compatible service), without and with the termbase, in as many runs as asked, in the background: a TMX file per run and condition, for `compare_translations`, and a record of the settings, prompts and the models that answered.  The key comes from the server's environment. |
| `compare_runs` | All the runs of a translation run together: each share's mean, range and 95% confidence interval, each run's figures, and how much runs of the same condition differ. |
| `score_translations` | Two translations, or every run of a translation run, scored against a reference translation: chrF, and COMET imported from a file made outside the Lab. |

`check_document` also takes a Trados Studio project (`.sdlproj`), project package (`.sdlppx`) or return package
(`.sdlrpx`): it checks the project's files in the target language together, with totals and figures per file, without
Studio and without unpacking the package.

A Studio project, package or `.sdlxliff` file names its own languages, so they can be left out for those.  A file's
languages match the termbase's by language, whatever the region (an en-GB file against a termbase whose English is
EN-US), and the result notes when the regions differ.  A language in another script isn't matched: the tools refuse a
zh-TW file against a termbase whose Chinese is ZH-CN.

The checks, comparisons, summaries and scores each return the headline figures to the Assistant and write a full
Markdown report to `%LOCALAPPDATA%\vocabulaLab\reports\`.  The after mode and `compare_translations` also write their
review workbook there.  The tools only read termbases and documents; they change nothing.  `run_translations` also sends
the source text to the service named, and writes its runs under `reports\runs\`.

How to use the tools, with examples and screenshots: `Docs\Help\vocabulaLab Help.md`, also as a PDF beside it and in
the release zip.

## Testing whether terminology helps an LLM

Together, the tools run an experiment: does giving an LLM the approved terminology make its translation better or worse?

1. `run_translations` translates the same text without and with the termbase, several times.
2. `compare_runs` shows whether the model uses the preferred terms, and whether the change is larger than the model's
   own variation from run to run.
3. `compare_translations` writes the blind review workbook for one run.  A person fills it in, and `summarise_review`
   shows whether the whole translation got better or worse.
4. `score_translations` scores every run against a person's translation.

Step 2 measures terminology only.  The blind review in step 3 is the measure of quality.
`Docs\Help\Testing terminology with an LLM.md` takes you through the experiment step by step, with a worked example,
also as a PDF beside it and in the release zip.

## Requirements

- Windows x64.
- vocabula 0.1.2 or later, whose Assistant can use MCP servers.
- The .NET 10 Runtime for Windows x64 (the .NET Desktop Runtime 10 includes it).
- Only for `run_translations`: a key for Anthropic, OpenAI or an OpenAI-compatible service, or a model on your own
  computer, for example in Ollama.  The key goes in the server's Environment in vocabula, never in the chat or a file.
- Only for COMET scores: COMET (github.com/Unbabel/COMET), which runs on Python outside the Lab.

To build it from source: the .NET 10 SDK, and the vocabula repository (`paulfilkin/vocabula`) checked out beside this
one, as `..\Vocabula`.

## Running it

Testers install a release from the repository's Releases page: `Docs\Installing vocabulaLab.md`, also as a PDF beside it
and in the release zip.

From source:

```
dotnet build vocabulaLab.sln -c Debug -v minimal --nologo
dotnet test --project tests\VocabulaLab.Tests
```

The server is `lab\bin\Debug\net10.0-windows\VocabulaLab.exe`.  In vocabula, Settings › Assistant › MCP servers › Add,
connect by "A command on this computer (stdio)", with that path as the command and no arguments.  Its status should read
"Connected, 8 tools".  Switch the server off in vocabula before building again, or the build can't replace the exe.

## Layout

| Folder | What it holds |
|---|---|
| `lab\` | The server: `Program.cs` (the host), `Checks\` (the checks, comparisons, scores, reports and review workbooks), `Translation\` (translating through the model services), `Tools\` (the MCP tools). |
| `tests\VocabulaLab.Tests\` | xUnit tests, on termbases and documents the tests make. |
| `Docs\` | `Design\TDD_vocabulaLab.md` (how it works), `Installing vocabulaLab.md`, `Help\` (the help, the experiment guide, their PDFs and pictures, and `build-pdf.ps1`, which remakes all three PDFs with Pandoc and Edge), and `Working with Git.md`. |
| `.github\` | Issue forms, the pull request template, CI and the release workflow. |

## Working on it

How changes get in, and the commands for each step: `CONTRIBUTING.md` and `Docs\Working with Git.md`.  Read
`Docs\Design\TDD_vocabulaLab.md` before changing anything structural, and `CLAUDE.md` for the project's rules.

Problems and ideas go in an issue, from the forms.  Don't attach customer termbases or documents.

© multifarious
