<p align="center">
  <img src="Docs/images/vocabulaLab.png" width="220" alt="The vocabulaLab icon: vocabula's green cube with an orange triangle, and the MCP symbol on a green disc">
</p>

<h1 align="center">vocabulaLab</h1>

<p align="center">
  <strong>Terminology research on vocabula's termbases.</strong>
</p>

<p align="center">
  A private MCP server that checks documents and translations against a termbase,<br>
  and tests whether giving an LLM your terminology improves its translation.
</p>

<p align="center">
  <a href="https://github.com/paulfilkin/vocabulaLab/releases/latest">Download</a> ·
  <a href="Docs/Installing%20vocabulaLab.md">Installing</a> ·
  <a href="Docs/Help/vocabulaLab%20Help.md">Help</a> ·
  <a href="Docs/Help/Testing%20terminology%20with%20an%20LLM.md">Testing terminology</a> ·
  <a href="Docs/Design/TDD_vocabulaLab.md">Design</a> ·
  <a href="CONTRIBUTING.md">Contributing</a>
</p>

> [!IMPORTANT]
> This repository is private.  Please don't share its code, releases or reports outside the people invited to it.

## Why

A termbase holds the terms you have approved.  It doesn't show whether a translation uses them, or whether giving them to
an LLM makes its translation better or worse.  A model told to use a term may use it and still get the sentence around
it wrong, so those are two questions, and they need different measurements.

vocabulaLab measures both.  You ask vocabula's Assistant, or any MCP client, in your own words; it calls the Lab's tools,
and the Lab reads the files, counts and writes a report.  The server measures; the AI model only calls it and passes on
what it finds.

## What it does

- **Checks a document before translation.**  Which termbase terms it uses and how often, what the termbase is missing
  for them, and the frequent terms the termbase lacks.
- **Checks a translation.**  Whether each segment uses the preferred term, an admitted one, a forbidden one or none, with
  an Excel workbook for a person to review.
- **Checks a termbase against your texts.**  Which entries a collection of texts uses and how often, which it never uses,
  which forbidden terms are still in use, and which terms the termbase lacks, with translations suggested from your own.
  An Excel workbook has every entry and every missing term.
- **Compares two translations.**  Without and with the termbase, or human and machine, with the change in percentage
  points and a blind review workbook: the reviewer can't see which translation is which.
- **Shows what an editor did with the terms.**  For a machine translation and one or more edited versions of it: which terms
  were kept, corrected, made worse, changed without need or not corrected, with an Excel workbook of every one not kept.
- **Measures its own term check.**  A person judges a random sample of the check's results in an Excel workbook, and the
  Lab works out how often it is wrong.
- **Puts several blind reviews together.**  More than one reviewer, run or text in one result, with how far the
  reviewers agree.
- **Plans an experiment.**  Whether a text and a termbase can show an effect, before any translation is paid for.
- **Translates with an LLM.**  Anthropic, OpenAI or an OpenAI-compatible service, without and with the termbase, as many
  times as you ask.  Ten other conditions give the terms in another way, such as unrelated ones as a control, the whole
  termbase, some wrong entries, definitions, a cleaned-up termbase, or a second pass over the segments that lack a term.
- **Separates the effect from chance.**  Confidence intervals over the runs, sign tests, and how much the model varies by
  itself.
- **Scores against a person's translation.**  chrF, and COMET from a file made outside the Lab.
- **Reads Trados Studio projects.**  Projects and packages are checked as a whole, without Studio and without unpacking.
- **Plants errors for a study.**  A copy of a termbase in which some entries are wrong, to find out whether people notice, with
  a key for the person who runs the study.  When the translations are back, it shows who accepted the errors and who caught them.
- **Changes none of your files.**  It opens termbases and documents read-only and writes to a folder of its own.  Only the copy
  with planted errors goes where you ask, always as a new file.

<p align="center">
  <img src="Docs/Help/images/compare.jpg" width="760" alt="vocabula's Assistant comparing a printer guide translated without and with the termbase: the preferred term rises from 71.4% to 100%">
</p>

## Testing whether terminology helps an LLM

| Step | Tool | What it shows |
|---|---|---|
| 1. Translate the same text without and with the termbase, several times | `run_translations` | Nothing by itself: it makes the files the next steps measure |
| 2. Compare all the runs | `compare_runs` | Whether the model uses the preferred terms, and whether the change is larger than its own variation from run to run |
| 3. Have one run or more reviewed blind by a person | `compare_translations`, then `summarise_review`, or `combine_reviews` for several reviews | Whether the whole translation got better or worse |
| 4. Score every run against a person's translation | `score_translations` | Whether the translation with the termbase is closer to the person's |

Step 2 measures terminology only.  The blind review in step 3 is the measure of quality.

Before you pay for step 1, `plan_experiment` shows whether the text has enough terms that can change for step 2 to show an
effect.

### What the tests found

In December 2026, OpenAI's `gpt-5.5-2026-04-23` translated three EU regulations from English into German, five times
without a termbase and five times with one:

| Text | Preferred term used, without → with | Blind review of the quality |
|---|---|---|
| Medical devices | 94.7% → 99.1% | No difference shown |
| MiCA (crypto-assets) | 90.3% → 100.0% | No difference shown in the run that decides; better in a second run |
| Machinery | 81.7% → 98.9% | Better in both runs reviewed |

The report also gives 96.5% for MiCA without the termbase.  The Lab then counted "Kryptowert-Whitepaper" as a form of the
preferred term "Kryptowerte-Whitepaper"; since v0.5.0 it doesn't.

The terminology improved the translation where the model would otherwise get a term wrong or mix two forms of it, and
made no measurable difference where the model's own wording was already acceptable.

`combine_reviews` puts the reviews of the three texts together:

| Run | Reviewers | Penalty points per segment, with the termbase minus without (95% interval) | Without the terminology errors |
|---|---|---|---|
| First, which decides | Two | -0.245 (-0.413 to -0.081) | -0.032 (-0.155 to +0.089) |
| Second | One | -0.187 (-0.323 to -0.060) | +0.064 (-0.004 to +0.140) |

Below 0, the translation with the termbase has fewer or lighter errors.  The overall result comes from the Machinery text,
and mostly from one distinction in it.  With the terminology errors left out, no difference is shown.  The two reviewers of
the first run gave the same verdict on 92% to 96% of each text's segments (Cohen's kappa 0.78 to 0.91).  The reviewers were
AI: no person has reviewed the translations yet.

[Does terminology improve an LLM's translation?](Docs/Reports/Does%20terminology%20improve%20an%20LLM%20translation.md)
has the method, all the figures and the limits.

[Testing terminology with an LLM](Docs/Help/Testing%20terminology%20with%20an%20LLM.md) takes you through the experiment
step by step, from choosing the text to drawing a conclusion, so that you can test your own texts and terms.

## The tools

| Tool | What it does |
|---|---|
| `check_document` | One document against the termbase, in one of three modes.<br><br>**`before`**, for a document being prepared for translation: the termbase entries its source terms use and in how many segments, the share of segments with a termbase term, each entry's preferred target term, the termbase's readiness for the entries used, and the frequent terms it lacks.<br><br>**`after`**, for a translation: for each segment whose source has an entry's term, whether the target used the preferred term (as it is or inflected), an admitted term or none, any deprecated term, and the mixed entries: more than one approved term, or one in some segments and none in others.  Also writes an Excel review workbook of the findings.<br><br>**`target_only`**, for a translation without its source: the termbase's terms it uses by status (preferred, admitted, forbidden), and the entries found with more than one of their terms. |
| `check_termbase` | A termbase against a collection of texts in one of its languages (files, folders with their subfolders, Studio projects and packages): how many entries the texts never have, have once or have often, what the entries never found have in common, the terms never found or rare, the entries found only by a forbidden term, the forbidden terms still in use, the most frequent entries, and the terms that recur in the texts and that no entry covers.  With a target language, also how often the translations use each entry's preferred term, an admitted one, only a forbidden one or none, the entries to review, and up to three suggested translations for each missing term.  Also writes an Excel workbook with a row for every entry and every missing term.  Calls no service. |
| `compare_translations` | Two translations of one source: the after check on both, segment by segment, with the change from the first to the second in percentage points, whether it holds across the termbase entries, the terms used where the source doesn't have them and, optionally, a person's translation beside them.  Also writes a blind review workbook, in which a person marks the errors in each version of each segment. |
| `check_edits` | A machine translation and one or more edited versions of it: for each segment and termbase entry in it, whether the editor kept the machine's term, corrected it, made it worse, changed it without need or didn't correct it, with the shares for each version and, optionally, the final translation the client approved beside them.  Also writes an Excel workbook with a row for every place that wasn't kept.  Calls no service. |
| `summarise_review` | A review workbook a person has filled in: the counts, the penalties and the MQM quality score, with pass or fail against a threshold.  For a blind review, the figures for both translations and the difference, with a 95% confidence interval and a sign test, and the difference without each termbase entry. |
| `sample_term_check` | How often the term check is wrong on a translation: writes an Excel workbook with a random sample of each of its results, which a person judges without seeing what the check found.  `summarise_review` then gives the matching errors, the misses and the false alarms, each with a 95% interval. |
| `combine_reviews` | Several filled-in blind review workbooks together, from more than one reviewer, run or text: the difference overall and for each, how far the reviewers agree, and the difference without each termbase entry. |
| `plan_experiment` | Before an experiment: how many termbase entries in the text can be checked and, from translations made without the termbase, how many the model already gets right, the most the preferred term's share can rise, and whether that is enough to show an effect, for one comparison or several.  Calls no service. |
| `run_translations` | Translates a source with an LLM in the background, without and with the termbase, in one of the two alone, with unrelated entries as a control, with the whole termbase in every request, with 10%, 25% or 50% of the entries wrong, without the forbidden terms, with the definitions and notes, with examples of inflected terms, with the terms of a cleaned-up termbase, or by correcting only the segments that lack a preferred term: a TMX file per run and condition, and a record of the settings, prompts and the models that answered. |
| `translation_status` | How far a translation run has got: whether it is running, done, failed or stopped, the segments done, and each file with the segments translated and failed.  Without a run ID, it lists the runs this server has started. |
| `compare_runs` | All the runs of a translation run together: each share's mean, range and 95% confidence interval, each run's figures, how much runs of the same condition differ, whether the change holds across the termbase entries, the terms used where the source doesn't have them, how many of the control's unrelated terms were used, how often the wrong entries' terms were, how often forbidden terms turn up when the model isn't told about them, what the definitions and notes change, whether examples change the forms of the terms, whether the model follows the changes of a clean-up, what correcting a translation changes and, optionally, a person's translation beside them. |
| `score_translations` | Two translations, or every run of a translation run, scored against a reference translation. |
| `write_results_pack` | One or more translation runs, and optionally their blind reviews and a person's translation of each, as a folder to publish when the text and the termbase are confidential: the settings, the prompts, the figures of `compare_runs` and `combine_reviews`, and SHA-256 checksums, as Markdown, CSV and JSON.  Never the texts, terms, definitions, notes, file names, paths or reviewers' names.  Calls no service. |
| `plant_errors` | A copy of a termbase for a study or a course with people, in which some of the entries that a text uses have a wrong target term, from a list or drawn at random from other entries.  Nothing in the copy shows which entries are wrong: every entry has the same date and user name, and there is no change history.  Also writes a key, as Markdown and JSON, with each error, the right terms, and what can still give an error away.  The original isn't changed, and an existing file is never replaced.  Calls no service. |
| `check_planted_errors` | The results of a study with planted errors, from the key and each participant's translation: how many errors each accepted and caught, with the share of the other entries where they used the approved term, and the mean, range and, from five participants on, 95% interval over them.  Optionally beside the machine translation they edited.  Also writes an Excel workbook with a row for every place.  Calls no service. |
| `list_studio_projects` | The Trados Studio projects on this computer, so the Assistant can offer them instead of asking for a path. |

**Files.**  `check_document` reads `.docx`, `.xlsx`, `.pptx`, `.txt`, HTML, XML, `.sdlxliff` and `.tmx`; the after mode
needs an `.sdlxliff` or `.tmx`.  It also takes a Trados Studio project (`.sdlproj`), project package (`.sdlppx`) or return
package (`.sdlrpx`), with totals and figures per file.  `check_termbase` reads all of these, and folders, in any mix, and
reads a document that is there twice only once.  It takes translations from `.sdlxliff` and `.tmx` files, projects and
packages.  `check_edits` and `check_planted_errors` take `.sdlxliff` and `.tmx` files, projects and packages.  Termbases are vocabula `.ttb` files.

**Languages.**  A Studio project, package or `.sdlxliff` file names its own languages, so they can be left out for
those; only `compare_translations`, `check_edits` and `check_termbase` always need them.  A file's languages match the termbase's whatever the region (an
en-GB file against a termbase whose English is EN-US), and the result notes when the regions differ.  A language in
another script isn't matched: the tools refuse a zh-TW file against a termbase whose Chinese is ZH-CN.  In some languages,
such as Polish and Czech, inflected terms aren't recognised, and the results have a warning.

**Results.**  The Assistant gets the headline figures, and the full reports and review workbooks go to
`%LOCALAPPDATA%\vocabulaLab\reports\`.  Translation runs go in `runs\` under it, and results packs in `packs\`.
`compare_translations`, `compare_runs`, `check_edits`, `check_termbase`, `plant_errors`, `check_planted_errors` and
`write_results_pack` also give a short answer for you, which the Lab writes itself: vocabula shows it in a frame, word for word.

**What leaves your computer.**  `run_translations` sends the source text and the terms for it to the service you name,
which costs money.  With the condition `definitions`, it also sends the entries' definitions and notes, and with
`inflected` the examples in the file you name.  With `repair`, it sends the translations to correct back to that
service.  The Assistant's own model sees what you ask and the figures the tools return.  The Lab sends nothing else.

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
