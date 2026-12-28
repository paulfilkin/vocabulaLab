<p align="center">
  <img src="Docs/images/vocabulaLab.png" width="220" alt="The vocabulaLab icon: vocabula's green cube with an orange triangle, and the MCP symbol on a green disc">
</p>

<h1 align="center">vocabulaLab</h1>

<p align="center">
  <strong>Find out whether your termbase is right, whether translations follow it, and whether it helps an LLM.</strong>
</p>

<p align="center">
  An MCP server for terminology work and terminology research,<br>
  on the termbases of <a href="https://github.com/paulfilkin/vocabula">vocabula</a>.
</p>

<p align="center">
  <a href="https://github.com/paulfilkin/vocabulaLab/releases/latest">Download</a> ·
  <a href="Docs/Installing%20vocabulaLab.md">Installing</a> ·
  <a href="Docs/Help/vocabulaLab%20Help.md">Help</a> ·
  <a href="Docs/Help/Testing%20terminology%20with%20an%20LLM.md">Testing terminology</a> ·
  <a href="Docs/Design/TDD_vocabulaLab.md">Design</a> ·
  <a href="CONTRIBUTING.md">Contributing</a>
</p>

## What it is

vocabulaLab is an MCP server: a program whose tools an AI assistant can call.  You ask vocabula's Assistant, or another
MCP client, in your own words, and name your files.  The Lab reads the termbase, the documents and the translations, counts
what it finds and writes a report, often with an Excel workbook.

The Lab counts and a person judges.  The AI model chooses the tool and passes on the answer.  It doesn't work out the
figures, and it doesn't review the translations.  The Lab changes none of your files.

<p align="center">
  <img src="Docs/Help/images/compare.jpg" width="760" alt="vocabula's Assistant comparing a printer guide translated without and with the termbase: the preferred term rises from 71.4% to 100%">
</p>

## Who it's for

- **Terminologists**, to see what to add, correct or retire in a termbase.
- **Translation and localisation teams**, to check documents, suppliers, machine translation and post-editing.
- **Anyone deciding whether to give an LLM their terminology**, to test it on their own texts first.
- **Researchers and students**, to run experiments that can be repeated, have translations reviewed blind, and publish the
  results without the texts.
- **Teachers**, to give a class a termbase with planted errors and see who notices.

## What you can use it for

| You have | You can find out | With |
|---|---|---|
| **A document to translate** | Which approved terms does it need?  Is the termbase ready for it?  Which terms are missing? | `check_document` |
| **A translation** | Does it use the approved terms, everywhere and consistently?  Are forbidden terms in it? | `check_document` |
| | What is its MQM score, once a person has reviewed it? | `summarise_review` |
| | How often is the term check itself wrong on it? | `sample_term_check` |
| **Two translations** | Which follows the termbase better: two suppliers, human and machine, or before and after a change? | `compare_translations` |
| | Which has fewer errors, when the reviewer can't see which is which? | `compare_translations`, then `summarise_review` |
| **An edited machine translation** | Which terms did the editor correct, miss, make worse or change without need? | `check_edits` |
| **A termbase and years of texts** | Which entries are never used?  Which do translators not follow?  Which forbidden terms persist?  What should be added? | `check_termbase` |
| **An LLM** | Can this text and termbase show an effect at all, before you pay for a translation? | `plan_experiment` |
| | Does your terminology improve its translation? | `run_translations`, `compare_runs` and a blind review |
| | Is it better to send only the matching terms, the whole termbase, or definitions too?  How much harm do wrong entries do?  Did a clean-up of the termbase help? | The conditions of `run_translations` |
| | How close does it come to a person's translation? | `score_translations` |
| **People to study or teach** | Do they notice a wrong termbase entry, or accept it? | `plant_errors`, then `check_planted_errors` |
| **Results to publish** | How far do the reviewers agree? | `combine_reviews` |
| | How can others check the results when the texts are confidential? | `write_results_pack` |

For example, ask the Assistant:

> Which entries of C:\\Work\\Termbases\\Products.ttb do the texts in C:\\Work\\Manuals never use, in English?

[The help](Docs/Help/vocabulaLab%20Help.md) has more to ask for each check, and explains how to read what comes back.

## The tools

### Check

| Tool | What it does |
|---|---|
| `check_document` | Checks one document or Studio project against the termbase.  **Before** translation: the entries it uses, what they lack, and frequent terms the termbase doesn't have.  **After** it: the term used in each segment (preferred, admitted, forbidden or none), and entries translated in more than one way.  **Target only**: the same terms in a translation without its source. |
| `check_termbase` | Checks a termbase against any number of texts: the entries used often, rarely and never, the forbidden terms still in use, and the terms no entry covers.  With a target language, also how often translations follow each entry, and suggested translations for the missing terms. |
| `sample_term_check` | Draws a random sample of the after check's results for a person to judge, to measure its misses and false alarms. |

### Compare and review

| Tool | What it does |
|---|---|
| `compare_translations` | Checks two translations of one source side by side, with the change in percentage points and whether it holds across the entries.  Writes a blind review workbook, and can set a person's translation beside them. |
| `check_edits` | Shows what one or more editors did with each term of a machine translation: kept, corrected, made worse, changed without need or not corrected. |
| `summarise_review` | Scores a review workbook that a person has filled in: errors, penalties and the MQM score.  For a blind review, the difference between the translations, with a 95% interval and a sign test. |
| `combine_reviews` | Puts several blind reviews together, from more than one reviewer, run or text, and measures how far the reviewers agree. |

### Experiment with an LLM

| Tool | What it does |
|---|---|
| `plan_experiment` | Shows whether a text has enough terms that can change for an experiment to show an effect. |
| `run_translations` | Translates a text with Anthropic, OpenAI or an OpenAI-compatible service, without and with the termbase, as many times as you ask.  Ten other conditions change what the model is given, such as unrelated terms as a control, the whole termbase, wrong entries, definitions or a cleaned-up termbase. |
| `translation_status` | Shows how far a translation run has got, and lists its files. |
| `compare_runs` | Puts all the runs together: the mean and 95% interval for each condition, how much the model varies by itself, and what each condition changes. |
| `score_translations` | Scores translations against a person's with chrF, and with COMET from a file made outside the Lab. |
| `write_results_pack` | Writes the settings, prompts, figures and review scores as a folder to publish, without the texts, terms, file names or reviewers' names. |

### Study people

| Tool | What it does |
|---|---|
| `plant_errors` | Writes a copy of a termbase in which some entries have a wrong term, from your list or drawn at random, and a key for you.  Nothing in the copy shows which entries are wrong. |
| `check_planted_errors` | Reads the key and each participant's translation, and shows how many errors each accepted and caught, and whether they used the rest of the termbase. |

### Find projects

| Tool | What it does |
|---|---|
| `list_studio_projects` | Lists the Trados Studio projects on this computer, so that you can pick one instead of typing a path. |

## How far to trust the figures

- **A term that isn't found isn't always an error.**  A synonym, a pronoun or a rephrasing gives the same result.  A person
  decides, in the review workbook.
- **The check can be wrong.**  It compares words and doesn't understand them.  `sample_term_check` measures how often it is
  wrong on your own translation.
- **Some languages have limits.**  In languages such as Polish and Czech, inflected terms aren't recognised, and the results have
  a warning.
- **Using the terms isn't the same as a better translation.**  The term figures show whether the termbase was followed.  Only
  a blind review shows whether the translation is better.
- **One run shows little.**  A model can translate the same text differently each time, so an experiment needs several runs,
  and its figures have 95% intervals.

## Files, languages and results

**Files.**  Termbases are vocabula `.ttb` files.  Documents can be `.docx`, `.xlsx`, `.pptx`, `.txt`, HTML, XML, `.sdlxliff`
or `.tmx`, and Trados Studio projects and packages are read as a whole, without Studio.  Checking a translation against its
source needs an `.sdlxliff`, a `.tmx`, a project or a package.

**Languages.**  Regions don't have to match: an en-GB file works with a termbase whose English is EN-US.  Scripts do: a zh-TW
file is refused for a termbase whose Chinese is ZH-CN.

**Results.**  You get the main figures in the chat.  The full reports and the workbooks go to
`%LOCALAPPDATA%\vocabulaLab\reports\`, and never replace an earlier one.  Termbases and documents are opened read-only.  Only
the termbase copy with planted errors goes where you ask, always as a new file.

## What leaves your computer

`run_translations` sends the source text and the terms for it to the service you name, which costs money.  With the
condition `definitions`, it also sends the entries' definitions and notes, and with `inflected` the examples in the file you
name.  With `repair`, it sends the translations to correct back to that service.  The Assistant's own model sees what you ask
and the figures the tools return.  The Lab sends nothing else.

## What our own tests found

In December 2026, OpenAI's `gpt-5.5-2026-04-23` translated three EU regulations from English into German, five times without a
termbase and five times with one.  It used more of the preferred terms with the termbase in all 15 pairs of runs.  In the blind
reviews, the translation was better on one of the three texts, and most of that came from one distinction, between a guard
and a protective device.  On the other two, no reliable difference was shown.  So the terminology helped where the model would
otherwise get a term wrong or mix two forms of it.  The reviewers were AI: no person has reviewed these translations yet.

[The report](Docs/Reports/Does%20terminology%20improve%20an%20LLM%20translation.md) has the method, all the figures and the
limits.  [Testing terminology with an LLM](Docs/Help/Testing%20terminology%20with%20an%20LLM.md) takes you through the same
experiment step by step, with your own texts and terms.

## Getting started

You need Windows x64, the latest version of [vocabula](https://github.com/paulfilkin/vocabula), and the
[.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) for Windows x64 (the .NET Desktop Runtime 10
includes it).

1. Download the zip from the [latest release](https://github.com/paulfilkin/vocabulaLab/releases/latest), unblock it in
   its Properties and unpack it to a folder of your own.
2. In vocabula, open Settings › Assistant › MCP servers › Add.  Choose "A command on this computer (stdio)" and give the
   path of `VocabulaLab.exe`, with no arguments.
3. Save.  The server's status should read "Connected, 16 tools".
4. Ask the Assistant, with your own paths:

   > Check C:\\Work\\Manual.docx against C:\\Work\\Termbases\\Products.ttb before translation, from English to German.

To translate with an LLM, you also need a key for the service, or a model on your own computer, for example in Ollama.
The key goes in the server's Environment in vocabula, never in the chat or a file.  COMET scores need
[COMET](https://github.com/Unbabel/COMET), which runs on Python outside the Lab.

[Installing vocabulaLab](Docs/Installing%20vocabulaLab.md) covers each step in more detail, and updating.

## Building from source

You need the .NET 10 SDK, and the vocabula repository checked out beside this one, as `..\Vocabula`.

```powershell
dotnet build vocabulaLab.sln -c Debug -v minimal --nologo
```

```powershell
dotnet test --project tests\VocabulaLab.Tests
```

The server is `lab\bin\Debug\net10.0-windows\VocabulaLab.exe`: add it to vocabula as in step 2 above.  Switch the server
off in vocabula before building again, or the build can't replace the exe.

| Folder | What it holds |
|---|---|
| `lab\` | The server: `Program.cs` (the host), `Checks\` (the checks, comparisons, scores, reports and review workbooks), `Translation\` (translating through the model services), `Tools\` (the MCP tools) |
| `tests\VocabulaLab.Tests\` | xUnit tests, on termbases and documents the tests make |
| `Docs\` | The documents below, their PDFs and pictures, and `Help\build-pdf.ps1`, which remakes the PDFs with Pandoc and Edge |
| `.github\` | Issue forms, the pull request template, CI and the release workflow |

## Documentation

- [Installing vocabulaLab](Docs/Installing%20vocabulaLab.md): what you need, connecting it to vocabula, updating.
- [Help](Docs/Help/vocabulaLab%20Help.md): each check, what to ask, how to read the results, and what to do when
  something goes wrong.
- [Testing terminology with an LLM](Docs/Help/Testing%20terminology%20with%20an%20LLM.md): the experiment, step by step,
  with a worked example.
- [Does terminology improve an LLM's translation?](Docs/Reports/Does%20terminology%20improve%20an%20LLM%20translation.md):
  the report on the experiment with OpenAI's model, December 2026.
- [The design](Docs/Design/TDD_vocabulaLab.md): how it works.  Read it before changing anything structural.
- [Contributing](CONTRIBUTING.md) and [Working with Git](Docs/Working%20with%20Git.md): how changes get in, and the
  commands for each step.

The first three are also PDFs in the release zip.

## Problems and ideas

Raise an [issue](https://github.com/paulfilkin/vocabulaLab/issues/new/choose) from the forms.  Describe your files rather
than attaching them, and never attach customer termbases or documents.

© multifarious
