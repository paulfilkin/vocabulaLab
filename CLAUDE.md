# vocabulaLab - project instructions

vocabulaLab is an MCP server (stdio) for terminology research on vocabula's termbases.  vocabula's Assistant,
or any MCP client, calls its tools; it reads `.ttb` termbases and documents through vocabula's own library and writes
reports.  Nothing about it goes into vocabula's repository, issues or pull requests.

Read `Docs/Design/TDD_vocabulaLab.md` before changing anything structural.  The research is in `Docs/Research/` (local
only).  A `CLAUDE.local.md` beside this file, where there is one, adds instructions for this computer.

## Constraints

- No dependency on Trados Studio or MultiTerm, as for vocabula.
- Read-only on termbases: `TtbTermbase.Open(path, readOnly: true)`.  Reports go to their own folder.  The one exception is
  `plant_errors`, which writes a changed copy (`TermbaseCopy`): always a new file, never over an existing one, and the
  original is only read.
- Keys for the translation services come only from environment variables in the Lab's MCP server entry: never a
  tool parameter, and never in a file, report, log or test.  Tests use a stand-in for the services, never a real one.
- Standard output is MCP only.  Every log line goes to standard error (`Program.cs`); never write to the console.
- Library code that belongs in vocabula goes there through vocabula's own issue and pull request, worded by
  vocabula's behaviour alone.

## Repository layout

```
/
├─ vocabulaLab.sln
├─ README.md
├─ LICENSE, ThirdPartyNotices.txt    the Lab's licence, and those of the code of others in the exe; both go in the zip
├─ SECURITY.md              how to report a security problem
├─ global.json              selects the Microsoft Testing Platform for dotnet test
├─ lab/                     VocabulaLab.exe (.NET 10, x64): the MCP server
│  ├─ Program.cs            the host, the stdio transport, logging to standard error
│  ├─ Checks/               DocumentCheck (before), AfterCheck (after), Consistency (consistent and mixed entries, the index), TargetOnlyCheck, CompareCheck, EntryEffect (the change by entry), ReferenceCheck (a person's translation beside them, matching by source text), AddedTerms (preferred terms where the source doesn't have them), WrongUse (what a condition's wrong entries did), ForbiddenUse (what leaving out the forbidden terms did), DefinitionUse (what sending the definitions and notes did), InflectionUse (how often the preferred terms are in another form with examples), CleanedUse (what sending a cleaned termbase's terms did, against both termbases), RepairUse (what correcting a translation did to it), ReviewWorkbook (.xlsx), ReviewSummary (MQM score), CompareWorkbook (blind .xlsx), CompareReview (both scores, bootstrap, sign test), EntryDependence (the difference without each entry, against random sets), CombinedReview (several blind reviews: reviewers, runs and texts, Cohen's kappa), CheckSample, SampleWorkbook and SampleReview (a random sample of the after check's results, blind .xlsx, and how often the check is wrong), RunsCheck (figures over a translation run's runs), PlanCheck (whether an experiment can show an effect, before it is run), ScoreCheck (automatic scores: ChrF, CometScores), Statistics (Student's t, the interval and exact test by entry, Holm's correction, the interval of a stratified sample), Inputs (Studio projects), WordForms (the warnings for a language whose inflected terms can't be recognised), Texts (a collection of files, folders and projects in one language, each document once, with the translations that count), TermbaseCheck (which entries the texts have, how often, and how often the translations follow them), TermbaseWorkbook (.xlsx, a row for every entry and every missing term), MissingTerms (the terms texts have and no entry covers, for check_document and check_termbase, with translations suggested from the texts), EditsCheck (what editors did with the terms of a machine translation), EditsWorkbook (.xlsx, a row for every place that wasn't kept), ResultsPack (runs and reviews without the texts, terms and names, for publishing: its records are the list of what goes in), ResultsPackWriter (the pack's folder: Markdown, JSON, CSV), PlantedCheck (who accepted the planted errors), PlantedCheckWorkbook (.xlsx, a row for every place); no MCP.  Report, RunsReport, ShortAnswer (what compare_translations, compare_runs and check_termbase mark for the person; EditsReport, ResultsPackReport, PlantedReport and PlantedCheckReport have their own), PlanReport, ReferenceReport, AddedTermsReport, WrongReport, ForbiddenReport, DefinitionReport, InflectionReport, CleanedReport, RepairReport, ScoreReport, SampleReport, TermbaseReport, EditsReport, ResultsPackReport, PlantedReport (also the key as JSON), PlantedCheckReport and CombinedReviewReport (summary, Markdown, readiness in words)
│  ├─ Translation/          ModelClient (Anthropic, OpenAI and compatible services over HttpClient, retries), Condition (the named conditions and what each is compared with), UnrelatedTerms (the entries drawn for the control), WholeTermbase (every entry, for each request), WrongTerms (the entries sent with another one's terms), ForbiddenTerms (the entries whose forbidden terms are left out), EntryText (the definition and notes of an entry), InflectionExamples (the file with a person's examples of inflected terms), CleanedTermbase (a second termbase, and the entries that differ from the first), DraftCheck (the segments of a translation that are sent again), PlantedErrors (the wrong entries of a termbase copy for people, from a list or a draw, and their key), TermbaseCopy (writes that copy without a trace of what was changed), Prompt, TmxWriter, TranslationRun (prepare, run every condition, run.json), TranslationJobs (background runs); no MCP
│  └─ Tools/                DocumentTools: check_document; TermbaseTools: check_termbase; CompareTools: compare_translations, compare_runs; EditTools: check_edits; ReviewTools: summarise_review, combine_reviews, sample_term_check; ScoreTools: score_translations; ProjectTools: list_studio_projects; PlanTools: plan_experiment; TranslateTools: run_translations, translation_status; PlantTools: plant_errors, check_planted_errors; PackTools: write_results_pack
├─ tests/VocabulaLab.Tests/ xUnit v3 tests on termbases and documents the tests make
└─ Docs/
   ├─ Design/               TDD_vocabulaLab.md
   ├─ Help/                 vocabulaLab Help.md and .pdf; images/ (screenshots of vocabula's Assistant on made-up
   │                        printer-guide data); Testing terminology with an LLM.md and .pdf (the experiment, step by
   │                        step); help.css; build-pdf.ps1, which remakes all three PDFs
   ├─ images/               vocabulaLab.png, the icon at the top of README.md
   ├─ Reports/              Does terminology improve an LLM translation.md (the OpenAI experiment, December 2026); images/
   ├─ Installing vocabulaLab.md and .pdf    the testers' install guide
   ├─ Working with Git.md
   └─ Research/, Build_Progress/            local only (ignored)
```

It references `..\Vocabula\terminology\Vocabula.Terminology.csproj`: the vocabula checkout must sit beside this one.

## Build

```
dotnet build vocabulaLab.sln -c Debug -v minimal --nologo
dotnet test --project tests\VocabulaLab.Tests
```

The build is clean: 0 warnings, 0 errors.  The server is `lab\bin\Debug\net10.0-windows\VocabulaLab.exe`; in vocabula,
Settings › Assistant › MCP servers › Add, stdio, with that path as the command and no arguments.

vocabula's Assistant runs the Debug build and locks it, so check with the Release build, which can be built while vocabula is
open.  The tests take over a minute in one process and about 30 seconds in five side by side (PowerShell, from the root):

```
dotnet build vocabulaLab.sln -c Release -v minimal --nologo -p:TreatWarningsAsErrors=true
$exe = "$PWD\tests\VocabulaLab.Tests\bin\Release\net10.0-windows\VocabulaLab.Tests.exe"
$groups = 'DefinitionsTests', 'CombinedReviewTests RepairTests', 'CompareReviewTests SampleTests', 'TranslationTests RunsCheckTests'
$runs = @($groups | ForEach-Object { , @(-split $_ | ForEach-Object { '-class', "VocabulaLab.Tests.$_" }) })
$runs += , @(-split "$groups" | ForEach-Object { '-class-', "VocabulaLab.Tests.$_" })
$runs | ForEach-Object -Parallel { & $using:exe @_ | Select-String '\[FAIL\]', 'Total:' }
```

It gives five lines with a total, one for each process.  The last process runs every class that isn't named, new ones too.

## Releases

Not multifariousRelease.  A release is a version tag (`v0.1.0`) on
`main`, pushed by name (`git push origin v0.1.0`) only when Paul asks.  `.github/workflows/release.yml` builds it
against vocabula's `main`, publishes a framework-dependent single-file exe with the tag's version, and attaches the zip
to a public GitHub release.  The zip holds `VocabulaLab.exe`, `e_sqlite3.dll`,
`Installing vocabulaLab.pdf`, `vocabulaLab Help.pdf`, `Testing terminology with an LLM.pdf`, `LICENSE` and
`ThirdPartyNotices.txt`.  Testers install from there: `Docs\Installing vocabulaLab.md`.
The server reports its exe's version to clients, so a release reports the tag's number; nothing is set by hand.

`release.yml` takes the PDFs as they are committed.  When the help, the testing guide or the install guide changes, run
`.\Docs\Help\build-pdf.ps1` (it needs Pandoc and Microsoft Edge) and commit the PDF with its Markdown.

## Working rules for this project

- Packages: `ModelContextProtocol` and `Microsoft.Extensions.Hosting`; for the tests `xunit.v3`,
  `xunit.runner.visualstudio` and `Microsoft.NET.Test.Sdk`.  Ask before adding any other.  A package that reaches the exe,
  also through another one, needs its licence in `ThirdPartyNotices.txt`: `NoticesTests` fails without its name there.  When
  a version changes, correct it there too: the test doesn't compare versions.
- Tool names are snake_case; descriptions and results are English, for the model.  Parameters are camelCase (the SDK
  takes them from the C# names).
- Errors a person or model can act on are `CheckException` in the checks and `McpException` in the tools, with a
  sentence saying what to do.
- Test data is made by the tests.  No customer termbases or documents in the repository.

## Things that will catch you out

- **vocabula running.**  The library is built from the vocabula checkout; a vocabula build or a running VocabulaLab.exe
  (started by vocabula's Assistant) locks files.  Stop the server in vocabula (switch it off in Settings › Assistant › MCP servers)
  before building.
- **The .sdltb helper.**  The library's reference builds vocabula's `jet` project.  On 2 December 2026 the first build
  failed once on a locked `jet\obj\Debug\net48\win-x86\Vocabula.Jet.exe` with nothing running; building again worked.
- **All the PDFs remade.**  `build-pdf.ps1` always remakes all three PDFs, and one whose Markdown hasn't changed still
  comes out with different bytes.  Commit only the PDFs whose Markdown changed and revert the others (`git checkout -- <pdf>`).
