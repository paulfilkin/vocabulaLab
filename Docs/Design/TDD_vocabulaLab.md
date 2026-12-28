# vocabulaLab - technical design

## 1. Purpose

A private MCP server for terminology research on vocabula's termbases.  The research stays out of vocabula's public
repository; vocabula reaches it as it reaches any other MCP server (vocabula TDD 12.9).  The server does the measuring
itself and deterministically; the AI model only calls it and talks about the results.  For an experiment, it can also
have a source translated by an LLM service (section 7).

## 2. The server (`lab/Program.cs`)

- A .NET 10 console program (x64) with the official MCP C# SDK (`ModelContextProtocol`) in a
  `Microsoft.Extensions.Hosting` host: the stdio transport, the tools found in the assembly
  (`[McpServerToolType]`), server name `vocabulaLab`.  It agrees the protocol version with the client (vocabula's is
  2025-06-18).
- Logging only to standard error: standard output carries MCP.
- `Vocabula.Terminology` by project reference to the vocabula checkout beside this one.

## 3. Document check (`lab/Checks/DocumentCheck.cs`, `AfterCheck.cs`, `Consistency.cs`, `TargetOnlyCheck.cs`, `Inputs.cs`, `WordForms.cs`, `Report.cs`; tool `check_document`)

Modes: `before` (a document prepared for translation), `after` (a translated document, its segment pairs) and
`target_only` (the translation alone).  The tool's `sourceLanguage` is needed for `before` and `after` unless the input
gives it (below), and isn't used for `target_only`, whose document is in `targetLanguage`.

**Languages from the input** (`Inputs.LanguagesOf`, `SourceOf`, `TargetOf`): a Studio project or package (section 6)
and an SDLXLIFF file (`SdlxliffReader.Languages`) name their languages, so a language left out is taken from them: the
source language, and the target language when there is only one.  A language given wins.  After translation and
target only, an input with more than one target language is refused, naming them; before translation the target is
then left out, as is one taken from the input that the termbase lacks.  The input's locale is found in the termbase as
a given language is (`Language`).  Other inputs, a TMX included, need the languages as before.

**Regions** (#27): a file's language matches the termbase's by language, whatever the region (`AfterCheck.Matches`):
an en-GB to de-DE project is checked against a termbase with EN-US and DE-DE.  `Language` takes an exact locale
first, so a termbase with EN-GB and EN-US uses EN-GB for an en-GB file; with two indexes of the language and neither
exact (en-AU against EN-GB and EN-US) it refuses.  A full locale given of the index's language is the one looked for in
the file (`DocumentCheck.Wanted`), so de-AT reads a project's or TMX's de-AT text when the termbase has DE-DE.  Where
the input's locales differ from the termbase's, the result's `Regions` line (`Inputs.Regions`) says so in the summary
and the report: "Regions differ: the document is en-US to de-AT; the termbase has EN-GB and DE-DE.  Terms were matched
by language."  A plain document names no locale and has no line.

**Word forms** (#114): a term in another form is found only where vocabula has a stemmer (`Stemmers.For`): Danish,
Dutch, English, Finnish, French, German, Italian, Norwegian, Portuguese, Russian, Spanish and Swedish.  In another
language it counts only as the termbase has it, so "Wyłącz drukarkę." counts as not using "drukarka", and a correct
translation gets a lower share than one that leaves the term as it is.  `WordForms` has a warning for such a language:
as the source, as the target, and for a translation on its own.  The results of `DocumentCheck` (the source's only, as
it doesn't look for target terms), `AfterCheck`, `TargetOnlyCheck`, `CompareCheck` and `PlanCheck` have it in
`FormWarnings`, and the headings of their answers and reports after "Warning:", as has the answer of
`sample_term_check`.  `compare_runs` has it first among its warnings, both short answers among theirs, and
`run_translations` in its answer (`PreparedRun.FormWarnings`).  Chinese, Japanese, Korean, Thai and Lao need none, as
their terms are found anywhere in a segment, nor do Vietnamese and Khmer, whose words have no other forms.  The
descriptions ask the model to pass the warning on.  A stemmer can still miss a form, which has no warning: Finnish
"tulostimen" isn't found for "tulostin", nor Russian "лотке" for "лоток".  More languages would be for vocabula to add.

**Scripts** (#34): two locales of a language in different scripts aren't the same language (`DocumentCheck.SameLanguage`),
as terms in one script aren't found in text in the other: zh-TW, zh-HK and zh-MO (Hant) against ZH-CN and zh-SG (Hans),
sr-Latn against sr-Cyrl.  A locale's script (`DocumentCheck.Script`) is the one in its name or its .NET parent's
(zh-TW is under zh-Hant); a locale with a region and no script takes the usual one for Serbian, Azerbaijani, Bosnian,
Uzbek and Punjabi (sr-RS is Cyrillic, sr-ME Latin); a bare code (zh) has none and matches either.  A locale asked for
or taken from the input that the termbase has only in another script is refused, naming the termbase's languages; an
SDLXLIFF whose source is in another script than the index a bare code found is refused too, and a TMX or project
without text in the script is refused as one without the language is.  Before translation, a target taken from the
input in another script is left out, as one the termbase lacks is.

**Before translation.**

- **Inputs**: the document's and the termbase's paths (`.ttb` only, opened read-only), the source language and
  optionally the target language, each by index name, locale or language code (`Language`: exact name or locale
  first, then the same culture, or a neutral code's language, when only one index has it; then, for a locale whose
  region the termbase lacks, the only index of its language; otherwise a sentence naming the termbase's languages).
- **Segments**: vocabula's extraction readers by `SourceFiles.KindOf`: `DocumentReader` (`.docx`, `.xlsx`, `.pptx`,
  `.txt`, HTML, XML), `SdlxliffReader`, `TmxReader` (the source language's text, by culture name, then by language).
  Empty segments are left out.  Studio projects and packages: section 6.  Trados Cloud isn't read.
- **Matching**: vocabula's `TranslationCheck.Contains`: folded as searching folds (case, widths, dashes, accents
  counting), whole words (anywhere in scripts without spaces), and with the source language's Snowball stemmer for
  inflected forms.  Each segment is folded and its words stemmed once, into an index from word (stem) to segments; a
  term is tried only in segments holding all its words (every segment for an unspaced script).  A segment counts once
  per term: as it is when it has the term's words in order, whatever separates them (a space or a hyphen: `Contains`
  with a stemmer that leaves words as they are), otherwise inflected.  An unspaced script is searched as it is.
  In a hyphenated German compound only the last part inflects (`Stemmer.OnlyLastPartInflects`): a part followed by a
  hyphen has to be the same word, so Kryptowert-Whitepaper isn't a form of Kryptowerte-Whitepaper, and
  Kryptowerte-Whitepapers is.  In other languages every part can inflect.
- **Terms in capitals** (#126): vocabula's rule, in the same method, so every search for a term has it, on both sides
  and for the terms sent to a model.  A word of the term with two or more letters, all capitals, is found only where the
  text has the same capitals, and an ending in small letters can follow: AIDS isn't found in "aid", nor IT services in
  "its services", and LED is found in "LEDs".  A term of one capital letter follows it too.  Words with a digit (SO2),
  words with capitals and small letters (MistJet) and terms of several words all in capitals (PAPER TRAY) are found
  whatever the case, as any other term is, so "aid" is still found in "AIDS".  "pdf" isn't found for PDF, and in text
  all in capitals "IT" can be the pronoun.  On an extract of IATE and an English-Spanish TMX of 1.1 million words, the
  before check had 39,706 fewer places (658,544 to 618,838), and the after check 7,475 fewer findings, 7,399 of them
  Not used.  The checks and comparisons of the December 2026 runs came out the same.
- **Spellings**: an entry's source terms with the same words after folding (MistJet and Mistjet, photo printer and
  photo-printer) are one term, reported with all its spellings (`TermHit.Spellings`).  Each spelling is searched
  (`Places`), as one in capitals isn't found where the others are (AIDS and Aids).  A segment has the first spelling
  that is there as it is, otherwise the first inflected; the findings and the terms sent to a model name that one.
- **Per entry** used: each source term found with its segments (exact, inflected), the segments any of its terms is in,
  and with a target language its preferred terms as the translation check takes them (`TranslationCheck.Item`: by the
  status field's meaning; without a status field the first target term), or a note: no target term, or none marked
  preferred.
- **Readiness**: `TtbTermbase.CheckReadiness(among)` on the entries used only; none when no entry is used.
- **Missing terms**: vocabula's extraction (`CandidateExtractor.Extract`, its defaults: 1 to 5 words, at least 2
  occurrences, the language's stop words, forms that stem the same as one candidate) on the segments read, a project's
  files together.  `CandidateExtractor.MarkKnown` against the source index (`TermList(id).SearchIndex(matchAccents:
  true)`) marks those a source term covers: the candidate folded, or its words in another form in the same order.
  This is the rule vocabula's extraction uses; unlike `before`'s matching, it also takes terms that differ only by
  spaces or hyphens as the same.  The rest (`MissingTerm`: term, forms, occurrences, segments, files, the first
  segment) are ranked by occurrences, then segments, then C-value, up to the cap (`candidates`, default 30; 0 leaves
  them out, negative refused).  The result also counts the candidates found and those covered.  The summary lists the
  15 most frequent, the report all of them; both explain that candidates are found by frequency, not judged.
  `MissingTerms.Find` finds and ranks them, for a collection of texts too (section 9).
- **Result**: segments read, segments with at least one term (coverage), entries in the termbase, entries used (most
  segments first), the readiness report, the missing terms.

**After translation** (`AfterCheck`).

- **Inputs**: as before, with the target language needed too, unless the input gives it.  `.sdlxliff`, `.tmx` or a
  Studio project or package (section 6), as the check needs segment pairs; an SDLXLIFF whose languages
  (`SdlxliffReader.Languages`) aren't the source and target asked for, by language, is refused, naming the file's; a
  TMX's two languages are found as before (`TmxLanguage`).
- **Segments**: pairs with a source; those without target text are counted as untranslated and left out.  A file with
  no target text is refused.
- **Source side**: as before (index, spellings, `Places`); a segment counts an entry once.
- **Target side**, per segment and entry, by `TranslationCheck.Item`'s target terms (the status field's preferred,
  admitted, and deprecated or superseded), in the target language's culture and stemmer, in this order: **Used** (a
  preferred term's words in order, whatever separates them), **Inflected** (a preferred term only by the stemmer),
  **Admitted**, otherwise **Not used**.  The deprecated and superseded terms found are recorded alongside.  "Not used"
  says the term wasn't found, not that the translation is wrong.
- **Can't be checked**: an entry without a preferred target term (`Item` null: no target term, or none marked
  preferred) is listed with the reason and left out of the outcomes.
- **Consistency** (`EntryConsistency`, #76): what each segment has for an entry (`SegmentRendering`): the approved
  (preferred or admitted) term found, otherwise the first forbidden term found, otherwise none.  Terms are grouped by
  their words after folding, with segment counts.  An entry in two or more translated segments is **consistent** (the
  same one approved term in every segment), **mixed** (two approved terms or more, preferred synonyms included, or one
  in some segments and none in others) or **never** rendered by an approved term.  An entry in one segment isn't
  counted.  None can be a pronoun or a term left out on purpose, so a mixed entry is something to look at, not an
  error; the report explains that.
- **Consistency index**, beside each mixed entry in the report only: the sum of the renderings' squared shares (Itagaki
  et al. 2007), 1 when every segment has the same one.  None is one rendering, as the wording there isn't known, so the
  index can be too high.  It isn't averaged over a text or over runs: an entry with none in 33 of 34 segments has 0.94,
  the same as one with the approved term in 30 of 31.
- **Result**: segments read and untranslated, translated segments with a term (coverage), entries used (most segments
  first) with their outcome counts, forbidden segments, renderings and admitted and deprecated terms, every
  segment-entry finding (location, source, target, entry, source term, expected, outcome, found, forbidden, the pair's
  place, its file, its rendering) for the workbooks of section 5, every pair read (location, source, whether translated,
  file, target: `Pairs`), the source and target cultures, and readiness on the entries used.

**Target only** (`TargetOnlyCheck`).

- **Inputs**: what `before` reads, in the target language (needed unless the input gives it): a document's text, an
  SDLXLIFF's targets (a file translated into another language is refused; segments without a target are counted and left
  out; a file with none is refused), a TMX's text in that language.
- **Statuses**: each entry's terms in that language, as vocabula's translation check reads them (`Statuses`): the
  status field's preferred; deprecated or superseded as forbidden; anything else admitted, a term without a status
  included.  Without a status field, or with no term's status set, the first term is preferred and the rest admitted.
  Entries without a source term count too.  Spellings with different statuses: a segment takes the status of those found
  there, forbidden first, then preferred, and the term is named by a spelling with that status.  So with Laser preferred
  and LASER forbidden, "Laser" is preferred and "LASER" is forbidden, each a term of its own in the result.
- **Matching**: as before, in the target language (index, spellings, words as they are, its stemmer).
- **Result**: segments read (and left out), segments with a term, entries used with each term found (status, segments
  as it is and inflected), the forbidden findings (location, text, entry, term, file), entries found with more than one of
  their terms (inconsistent), and readiness on the entries used.  Without the source, a term the translation should
  have used and didn't can't be counted; the summary and report say so.  For the same reason there are no mixed entries
  here.

**Report** (`Report`): `Summary` (the tool's answer: the headline figures, the 15 most used entries, the report's path),
`Markdown` (every entry in a table, the readiness findings in sentences: `Describe`), `Write` (to
`%LOCALAPPDATA%\vocabulaLab\reports\<document>_<yyyyMMdd-HHmmss>.md`, UTF-8 without a byte order mark).  After
translation the summary gives the outcome counts, the entries in two or more segments by group, and the 15 entries with
the most to review (not used, admitted, forbidden, mixed); the Markdown has every entry's counts and renderings, the
findings to review (Not used, Admitted, or a forbidden term; Used and Inflected are counted only), the mixed entries
with their renderings and index, and readiness.  Target
only, the summary gives the counts by status and the entries with a forbidden term or more than one term; the Markdown
has every entry's terms by status, the forbidden terms with their segments, the inconsistent entries and readiness.

**Report names** (`Report.Save`, for every tool's report): a report never replaces another.  When the name is taken,
`-2`, `-3` and so on follow the time: `<document>_<yyyyMMdd-HHmmss>-2.md`.  The file is created with
`FileMode.CreateNew`, and the next number is tried when it exists, so calls made at the same moment get a file each
(#74).  The review workbooks (section 5) and the COMET folder (section 8) are named after the report's path, number
included.  A term check sample has no report beside it, so its workbook gets a free name the same way
(`sample_<document>_<yyyyMMdd-HHmmss>.xlsx`).

**Errors**: `CheckException` (no file, not a `.ttb`, unknown language, a file kind not read, a mode that has its own
check, a language left out that the input doesn't give, more than one target language in the input, no text after
translation, a file in other languages) and the library's `SourceException` and `TermbaseException` become
`McpException` with a sentence, so the client shows it as the tool's error.  So does an `IOException` when a workbook is
read (section 5).

**Tests** (`DocumentCheckTests`): entries found as they are and inflected, synonyms in one entry, segment and entry
counts and order; spellings that differ in case or separator as one term; the region finding with the language's own
code; preferred targets and the no-target note; readiness on the entries used only, and none without
them; languages by name, locale and code, and an unknown one; refusals; TMX; the report file; reports with the same name
and time, one after the other and at the same moment; the tool's summary and its errors; missing terms (covered as
they are and inflected, the ranking, the first segment, the cap and 0, the report).
(`AfterCheckTests`, on a termbase with a status field and SDLXLIFF and TMX files made there): each outcome,
inflected forms and a compound split in two words, a hyphenated compound whose first part differs, a forbidden
term beside the outcome, mixed entries, the counts of the entries in two or more segments, an entry that can't be
checked, untranslated segments, TMX, the refusals, the report and the tool's summary.
(`ConsistencyTests`, on plain values): the three groups, a forbidden term in some segments and beside an approved one,
an entry in one segment, spellings of one term, and the index.
(`TargetOnlyCheckTests`): each status and inflected forms, a term without a status, an entry without a source term, a
termbase without a status field, forbidden terms and mixed terms, a forbidden compound whose first part differs,
SDLXLIFF targets and TMX, the refusals, the report, and the tool without a source language.
(`CapitalsTests`): terms in capitals in every mode, in the terms sent to a model and in the added terms: another word, a
heading, an ending, a term later in the segment, an ordinary term in any case; an entry with two spellings, one in
capitals, and one with each spelling's own status.
(`ScriptTests`): the same language needs the same script; a translation, a source and a TMX in another script refused;
the same script in another region; a termbase with both scripts.
(`WordFormsTests`): the languages with a warning and without; a correct Polish term counted as not used; the warning in
every mode's answer and report, for the source, the target and both; in the comparison of two translations, where the
correct one looks worse, the plan, the sample, a run's answer and the comparison of its runs.  The classes that
write reports share one collection, as `DocumentTools.ReportFolder` is static.  `TestFiles` makes the SDLXLIFF files.

## 4. Comparing two translations (`lab/Checks/CompareCheck.cs`, `EntryEffect.cs`, `ReferenceCheck.cs`, `ReferenceReport.cs`, `AddedTerms.cs`, `AddedTermsReport.cs`, `Statistics.cs`, `Report.cs`, `ShortAnswer.cs`; tool `compare_translations`)

Two translations of one source (with and without the termbase or a reference, human and machine), `.sdlxliff` and
`.tmx` in any mix, against one termbase and language pair.

- **Each side**: the after check (`AfterCheck.Run`), so the same refusals and outcomes, and the same inputs except
  Studio projects (section 6).  Both languages are always given.
- **Pairing**: by source text, a repeated sentence first with first, second with second.  Segments without a partner
  are listed by location for each side and not compared.  A pair untranslated on one side counts as untranslated there.
- **Ranks**: the preferred term (Used or Inflected) 3, Admitted 2, Not used 1, untranslated 0.  A paired segment and
  entry differ when the ranks differ or a forbidden term is on one side only; the side with the higher rank, or without
  the forbidden term, is closer to the termbase.  That is counted from the term statuses, not a judgement of quality;
  the summary and report say so.
- **Effect** (`CompareResult.Effect`, `TermEffect`, `SideRates`): the first translation is the baseline; the tool's
  description asks for the one without the termbase first.  Over the pairs translated on both sides, each side's
  rates: the preferred term (rank 3), preferred or admitted (rank 2 or more), a forbidden term, and the consistent and
  the mixed entries (section 3) among all the entries in two or more of those segments (`TermEffect.Repeated`).  An
  entry counts whether or not an approved term was found, so both sides have the same entries: counting only the
  entries found, a side that starts to use a term in some segments would lower its own share.  Reports from v0.5.0 and
  earlier counted the entries found with only one approved term, segments without one left out, and can't be compared
  with later ones.  Each rate is null when there is nothing to divide by.  The
  change is the second rate minus the first in percentage points (`TermEffect.Points`).  The pairs the second
  improved (closer: second), made worse (closer: first) or left the same, and the net.  The pairs that gained and lost
  the preferred term (`Gained`, `Lost`), without a test, as two translations can't show the model's own variation.  Pairs
  untranslated on either side are left out of all of it and counted for each side: an empty target isn't a terminology choice.
- **By entry** (`CompareResult.ByEntry`, `EntryEffect`, #77): how sure the change in the preferred term's share is.  The
  segments one entry is in aren't separate evidence, so the figures are over entries: each one's pairs translated on
  both sides, and its net change (the pairs that gained the preferred term minus those that lost it).
  - **Interval** (`Statistics.BootstrapEntries`): a 95% percentile bootstrap with the reviews' 10,000 resamples and fixed
    seed (section 5), drawing entries with all their pairs.  A resample's change is its net change over its pairs, in
    points.  There is none with one entry or when no entry changed.
  - **Test** (`Statistics.SignFlip`): the exact two-sided sign-flip test on the net changes, those of 0 left out: the
    share of the sign patterns whose sum is at least as far from 0.  The sums are counted by adding one entry at a time,
    so it is exact for any number of entries, without sampling.
  - **The result in one sentence** (`Report.EntryLines`), from the test: shown (p below 0.05), not shown, too few
    entries to tell when one to five changed, as five can't give less than 2 in 32, or nothing to test when none did.
    The interval shows the size and doesn't decide: in 8 of the 15 pairs of runs of the December 2026 experiment it left
    out 0 with p above 0.05.  The short answers of both tools have this result with the change (below, and section 7), as
    gpt-5.5 gave the change alone when it was tried.
  - **Several comparisons** (`Comparisons`, `CorrectedP`, #91): a run with more than two conditions has several
    comparisons, and its test decides on p corrected for all of them (section 7).  The sentence then gives both.
  - **Parts** (`EntryEffect.Part`): an entry's net change over all the pairs, in points, so the parts add up to the
    change.  Per cent of the change could pass 100 when other entries lose.
  - A segment can hold several entries, so entries aren't fully separate from each other either; the figures don't allow
    for that, and the summary and report explain it.
- **Result**: pairs, the unpaired locations, every paired segment and entry with both sides (outcome, term found,
  forbidden terms, target), per entry both sides' counts and how many segments differ and which side is closer, the
  entries that can't be checked, and readiness on the entries used (the termbase opened again).  Totals are over the
  paired segments only.
- **Labels**: optional names for the two translations; the file names otherwise, with "first" and "second" added when
  they are the same.
- **Mixed entries** (`CompareResult.Mixed`): the entries mixed on either side over the pairs translated on both, with
  each side's renderings, the most segments first.
- **Report**: `Summary` (the terminology effect, the change by entry with its three largest parts, the added and extra
  terms, the totals side by side, the 15 entries that differ most, the first 15 mixed entries, the report's path), `Markdown` (the terminology
  effect table with the change in points, the change by entry with every entry that changed, the added and extra terms,
  the totals table, every entry, the mixed entries with the index of each mixed side, the segments that differ with both targets, the unpaired
  segments, the entries that can't be checked, readiness), written as `compare_<first file>_<yyyyMMdd-HHmmss>.md`.
- **Tool**: `compare_translations(first, second, termbase, sourceLanguage, targetLanguage, firstLabel, secondLabel,
  reference)`
  (`lab/Tools/CompareTools.cs`), writing to the same folder as `check_document` (`DocumentTools.ReportFolder`), and the
  blind review workbook beside the report (section 5).
- **The short answer** (`Report.ShortAnswer`, `ShortAnswer.cs`, #111): the result has two parts, as for `compare_runs`,
  and for the same reason (section 7).  The first is marked for the person and has the preferred term's share, change and
  result by entry, the share with a forbidden term, the terms the source doesn't have and the reference's figures.  Then
  come the warnings: inflected terms that can't be recognised (section 3), and segments that are in one file only or
  untranslated.  The paths of the workbook and the report are last.
  - It has the figures although the tool also writes the blind review workbook, and a reviewer who has seen them can be
    influenced: the Assistant gave them in its reply before, and the person who asks isn't the reviewer in the guide's
    steps.  A sentence in bold beside the workbook's path asks to give the reviewer the workbook only.
  - In the code, `CompareTools.CompareTranslationsForPerson` is the tool, and `CompareTranslations` gives the full text.

**Tests** (`CompareCheckTests`, an SDLXLIFF that applies the termbase against a TMX that doesn't): the short answer word
for word with a reference and warnings, without either, and with nothing translated on both sides, its mark and an
error; totals and pairing, the ranks on each side, Used and Inflected as one rank, a repeated sentence, an untranslated
segment, per-entry counts and an entry that can't be checked, the labels and the report, the tool and an error; the
effect's rates over the pairs translated on both sides, an entry only the second side uses, the improved, worse and same
pairs both ways round, no terms (no rates), and the effect, the change by entry and the mixed entries in the report and
summary. (`EntryEffectTests`, on plain values): the test and the interval against values worked out by hand, the test
against trying every pattern and against the sign test, one entry, no entry changed, five and six entries changed, gains
and losses together, the parts, and the same figures from the same entries; Holm's correction against values worked out
by hand, the fewest entries for 1 to 8 comparisons against the formulas, and a change shown only without the correction.

### Beside a reference (`ReferenceCheck`) (#79)

A share needs something to be read against: a good translation doesn't reach 100% either.  `compare_translations` and
`compare_runs` take an optional `reference`, a person's translation of the same source, and set its shares beside those
of the translations.  The [WMT 2026 terminology task](https://aclanthology.org/2026.wmt-main.51.pdf) scores its human
references in the same way, and in Chinese to English six systems scored higher than the reference.

- **The reference** (`ReferenceTranslation`): `.tmx`, `.sdlxliff` or a Studio project, given the same after check
  (`AfterCheck.Run`).  It is read after the translations, so an error in the termbase isn't put down to the reference,
  and once for all the runs.  What the after check refuses is refused as "The reference can't be used".  A file that is
  one of the translations is refused, and so is a reference without any segment that both translations have.  The Lab
  can't tell a person's translation from a machine's: the parameter's description asks for a person's.
- **Matching** (`ReferenceSegments`): by source text with its white space evened out, repeats in order.
  `score_translations` uses the same code (section 8).
- **Added and extra terms** (`ReferenceComparison.Added`, #92): how many the two translations and the reference have, over
  the segments translated in all three.
- **The same segments** (`ReferenceComparison`): every share beside the reference is over the segment and entry pairs
  translated in both translations and in the reference, as shares over different segments can't be compared.  In the
  Machinery text of the December 2026 experiment, run 1 without the termbase has 84.3% in the first half and 76.5% in
  the second.  So these shares have a table of their own.  The effect, the change by entry and the totals don't use the
  reference.  The paired segments that aren't in the reference, or are untranslated in it, are listed.
- **Over the runs** (`BesideReference`): the translations' shares have the mean, range and interval, the reference's the
  mean only.  It differs between runs only where a run left a segment untranslated.
- **Higher than the reference**: a translation whose share with the preferred term, with the preferred or an admitted
  term, or of consistent entries is above the reference's is named with both figures, and a sentence explains that this
  isn't necessarily better.  The short answers have the preferred term's shares only, and a short form of that sentence
  when a translation is above the reference.  The figures are in this line as well as in the table: when
  `compare_translations` was tried in vocabula's Assistant, the answer passed the line on and left the reference's
  shares out.
- **Where the reference has no preferred term**: how many pairs, in how many of them each translation has it, and by
  entry what the reference has instead (an admitted term, a forbidden one, or none found).  The answer has the three
  entries in the most segments, the report all of them.  A segment counts once for the reference, and once for each run
  for the translations.
- **None found isn't always a different wording.**  Two of the four such places in the medical text have the term with
  other words in between ("zuständigen nationalen Behörde"), which the check doesn't find.  A small difference from the
  reference can come from the check.
- The blind review workbook doesn't mention the reference.

**Tests** (`CompareCheckTests`, `RunsCheckTests`, `ProjectTests`): the shares of all three against values worked out by
hand, with a segment missing from the reference and one untranslated in it; a repeated sentence; the entries listed;
the same results as before without a reference, and every other line the same with one, except the two that end with its
added and extra terms; several runs, one of them with an untranslated segment; a Studio project as the reference; the
reports, the tools, the workbook and each refusal.
Checked by hand on the December runs: 98.5%, 100% and 86.1%, and the shares over half of a reference, agree with a
separate calculation.

### Added and extra terms (`AddedTerms`) (#92)

The after check asks whether a term is used where the source has it.  This counts the other direction, over every
translated segment, as a termbase can also make a model use its terms where they don't belong.

- **A place** (`AddedPlace`) is a translated segment and a preferred target term.  **Added**: none of the term's source
  terms is in the segment.  **Extra**: the source has them, but less often than the target has the term.  A term counts
  once in a segment, however often it is there.  Entries whose source term is nowhere in the document count too.
- **Entries that share a target term** (`AddedTerm`) are taken together, with all their source terms: preferred in one
  and admitted in the other is shared too.  The key is the term's words (`DocumentCheck.WordsKey`), and each of its
  spellings is searched.
- **Inside another term**: a term that is inside an approved term of another entry, whose source term is in the segment,
  belongs to that entry and isn't counted.  Without this rule and the one above, counting entry by entry gave 30 false
  places in the December 2026 runs.
- **Occurrences** (`DocumentCheck.Occurrences`): each place a term is in a text, as it is or inflected, none overlapping.
  It takes the place where the form found is a whole word, so "guard" isn't counted in "guardrail" or "safeguard".  The
  sample of the term check (section 5) counts with it too.
- **Inflected** forms count and are marked when no form in the segment is the term as it is.  The stemmer can match
  another word: "Anwendung" (use) is found for "Anwender" (user).
- **Places to look at, not errors**: another word of the source can have the same translation, a term can stand for a
  pronoun, and a person's translation has such places too (4, 12 and 15 in the three December texts).  The summary, the
  report and the descriptions of both tools ask the reader to go by the change.  There is no p and no interval: the
  places are few. The short answers of both tools have the counts, and the reference's.  When `compare_runs` was tried
  in vocabula's Assistant before there was one, gpt-5.5 left out the reference's counts in one conversation and all of
  them in another. With a rule about them in the description, the reference's were still left out, so the lines with the
  two counts in the answer end with the reference's (`Report.ReferenceHas`), and with the number of segments it covers
  when that is fewer.
- **Two translations** (`CompareResult.Added`, `AddedIn`, `ComparedPlace`): the places in the segments translated on both
  sides.  The answer has the counts, the change and the first five places only the second has.  The report lists all of
  those by term, the terms in the most segments first.
- **Only when asked for** (`AfterCheckResult.Added`): worked out when a comparison reads it, so `check_document` doesn't
  spend the time.

**Tests** (`AddedTermsTests`, `RunsCheckTests`, `SampleTests`): counts against values worked out by hand for a term added,
an extra one, one both sides have, an inflected form, a target term two entries share, a term inside a longer one, an
admitted term and a segment untranslated on one side; the pairs gained and lost; the reference; several runs and one run;
occurrences beside words that start or end with the term, and in a script without spaces; the answers, the reports and
no place at all.  Checked by hand on the December 2026 runs: the counts of the three OpenAI experiments agree with a separate
calculation, and every line the answers and reports had before is the same.

## 5. Review workbook and scoring (`lab/Checks/ReviewWorkbook.cs`, `ReviewSummary.cs`, `CompareWorkbook.cs`, `CompareReview.cs`, `CombinedReview.cs`, `CombinedReviewReport.cs`, `EntryDependence.cs`, `CheckSample.cs`, `SampleWorkbook.cs`, `SampleReview.cs`, `SampleReport.cs`, `Statistics.cs`, `Report.cs`; tools `summarise_review`, `combine_reviews`, `sample_term_check`)

The after check's findings for a person to classify in Excel, and their MQM score.  The model never fills in a
category or severity; the tool's description says so.

- **Workbook** (`ReviewWorkbook.Write`, Open XML SDK, from vocabula's library): `check_document` in the after mode
  writes it beside the Markdown report, with the same name and `.xlsx`, and the summary gives its path and the number of
  findings.  The **Review** sheet has one row per finding to review (`ToReview`: Not used, Admitted, or a forbidden
  term): File, Segment, Entry, Source term, Source, Target, Expected, Found, Outcome, Forbidden, then MQM category, Severity
  and Note for the person; a bold frozen header, a filter, column widths, Source and Target wrapped.  The category and
  severity cells pick from lists (data validation on the defined names `MqmCategories` and `MqmSeverities`).
- **Settings** sheet: A1 the marker `vocabulaLab review workbook`, B1 the version (1); the document, termbase and
  languages; the evaluation word count (`Words`: the source words, `TermKey.Words`, of the translated segments); the
  categories (MQM's three Core terminology types, "Not an error", "Other (not terminology)"); the severities and their
  weights, MQM's sample model: Neutral 0, Minor 1, Major 5, Critical 25.  A person can change the weights there.
- **Reading** (`ReviewSummary.Run`): the file opened shared, as Excel locks it for writing only; cells as shared
  strings, inline strings or numbers; the Review columns found by their headers and the Settings values by their labels
  in column A.  A row with a segment or entry is a finding.  Without a category, or without a severity (except "Not an
  error"), it is still to classify (named by row, segment and file) and left out of the score.  Workbooks written
  before the File column read the same.  Refused: no file, not a workbook, no marker, a lost
  sheet, column or list, a word count or a weight that isn't a number, a category or severity not in the lists (naming
  the row), a threshold outside 0 to 100.
- **Score**: each classified finding's penalty is its severity's weight, "Not an error" none.  The penalty total, per
  1,000 words (× 1000 / word count), and MQM's raw quality score 100 × (1 − penalty / word count); with a threshold,
  pass at or above it.  The summary gives the error counts by severity, Critical included.  The score covers only the
  findings listed for review, not the whole translation; the summary and report say so.
- **Report**: `Summary` (the figures, the counts by category and severity, the rows still to classify, the report's
  path), `Markdown` (the same with the weights), written as `review_<workbook>_<yyyyMMdd-HHmmss>.md`.
- **Tool**: `summarise_review(workbook, passThreshold)` (`lab/Tools/ReviewTools.cs`), writing to the same folder as
  `check_document`.  It reads all three workbooks of this section, by their markers.

**Tests** (`ReviewTests`, the cells filled in through shared strings and numbers as Excel saves them): the rows, header,
lists and defined names, and the SDK's validator; the score, per 1,000 words, pass and fail; rows still to classify;
an edited weight; a workbook without the File column; the refusals; the report; both tools.

### Blind comparison review (#40)

A person's review of two translations' whole segments, blind to which is which, scored per translation with the
difference and its uncertainty.  It answers whether the termbase made the rest of the translation better or worse,
which the term statuses can't.

- **Workbook** (`CompareWorkbook.Write`): `compare_translations` writes it beside its report, `.xlsx` for `.md`, and
  the summary gives its path, saying not to open the report first, as it names the translations.  The **Review** sheet
  has each segment translated in both files (`CompareResult.Pairs`, which keeps both targets), numbered from 1: Segment,
  Source, Termbase terms (each entry's source terms in the segment and its preferred terms, the same for both
  versions), Version, Target, Category 1 to 3 and Severity 1 to 3, Note.  The two versions are rows A and B, which
  translation is A chosen at random per segment; versions the same have one row, Version "Same", whose errors count for
  both.  Untranslated and unpaired segments aren't listed.
- **Key** sheet, very hidden (Excel's menus can't show it): the seed; the first and second translations' labels and
  paths; per segment, which translation A is (`first`, `second`, `same`), both locations, the source words, the
  segment and entry pairs, each side's pairs with the preferred term (rank 3), and the numbers of the entries in it
  (#78).  Under the segments, after an empty row, each entry's number and its terms as on the Review sheet.  The
  version stays 1: an earlier Lab stops at the empty row and reads the rest as before.  The same seed gives the same
  choice of A and B; the tool takes a random one.
- **Settings** sheet: the marker `vocabulaLab comparison review workbook`, version 1; both translations, the termbase
  and languages; the source words of every segment listed; MQM Core's error types by dimension
  ("Accuracy: omission") and "Not an error"; the severity weights as in the after check's workbook.
- **Reading** (`CompareReview.Run`, sharing `ReviewSummary`'s reading): `summarise_review` sends a workbook with this
  marker here (`ReviewSummary.IsComparison`).  A row is classified when it has at least one category and every slot
  with a category other than "Not an error" has a severity, and a severity has a category.  A segment is scored when
  all its rows (one for Same, else A and B) are there and classified; otherwise it is listed as still to classify, with
  its open rows, and left out of everything, its words included.  A category or severity not in the lists is refused,
  naming the row.
- **Score**: per translation over the scored segments, the errors by category and severity, the penalty, per 1,000
  words and the MQM raw quality score, the word count being the scored segments' source words; with a threshold, pass
  or fail each.  Per scored segment the difference d is the second's penalty minus the first's: the segments where the
  second is better (d < 0), worse and the same; the mean of d with a 95% percentile bootstrap confidence interval
  (10,000 resamples with replacement, seed 1, so the same review gives the same interval); the exact two-sided sign
  test on better against worse, ties left out (binomial with p ½, summed in logs).  Per dimension (a category's text
  before its colon), both sides' errors and penalty.  The preferred-term shares from the Key, over every segment
  listed.  The summary and report say the review is blind and of whole segments, what the sign of d means, and that an
  interval including 0 shows no difference.
- **Report**: `Summary` (the figures side by side, the dimensions, the difference without each entry (below), the
  segments still to classify, the report's path), `Markdown` (also each side's categories and severities and the
  weights), written as `review_<workbook>_<yyyyMMdd-HHmmss>.md`.

**Tests** (`CompareReviewTests`, two SDLXLIFF files with a segment the same in both and one untranslated in one): the
rows, Same and A and B against the key, the very hidden key, its entries and their terms, the lists and the SDK's
validator; the same seed; the scores, the difference, the interval's bounds, the dimensions and the preferred shares;
the same score whichever way the blinding falls; segments not fully classified; the sign test and bootstrap against values worked out by hand; a
category not in the list; the report; both tools.

### Several reviews together (`CombinedReview`, tool `combine_reviews`) (#69)

More than one reviewer, run or text of the blind comparison review, in one figure, with the reviewers' agreement.

- **Reading**: `CompareReview.Run` for each workbook, whose `Reviewed` has every segment unblinded: its number, source,
  both targets, words, whether the two are identical, whether it is scored, each translation's errors, and its termbase
  entries.
- **Grouping**: workbooks whose Key names the same two files (slashes and case aside) are reviewers of one comparison.
  Comparisons that share more than half of the source segments of the one with fewer are runs of one text.  The result
  lists the grouping with each text's first segment.
- **Per segment**: a comparison's segments are those every one of its reviewers classified; the others are listed.  A
  segment's penalties are the mean of its reviewers, then of its runs (matched by source text, a repeated one by its
  place), as `score_translations` averages runs: neither reviewers nor runs of a segment are independent.
- **Figures** (`PenaltyFigure`): segments, source words, both penalties, the mean difference, its 95% bootstrap interval,
  better, worse and the same, and the exact sign test.  The interval resamples the segments within each text
  (`CompareReview.BootstrapWithin`, the same resamples and seed as for one workbook).  Given overall, and by text, run and
  reviewer where there is more than one; each with all errors and without the Terminology dimension.  One workbook
  gives `summarise_review`'s figures.
- **Agreement** (`Agreement`), for each pair of reviewers of one comparison, over the verdicts better, worse and the same:
  the segments with the same verdict, Cohen's kappa (null when both gave every segment the same one verdict), those
  where both saw a difference and those in the same direction.  The segments with identical translations are counted
  beside it: they have one row, so their verdict is always the same, and they are in the agreement and in kappa.
- **Refused**, naming the workbooks: none given, a path given twice, an after check's workbook or a term check sample,
  nothing classified, no source texts, other languages (the region aside), other severity weights, the same two
  translations the other way round, the same two with other texts or segments, a comparison with no segment
  classified by all its reviewers, and reviews of different conditions of a translation run (#91), or of the same two the
  other way round.  The conditions are read from the names of the run's files (`run<n>-<condition>.tmx`,
  `TranslationRun.ConditionOf`); a file with another name isn't known to differ.  Different names for the translations
  are a warning.
- **Report**: `combined_reviews_<yyyyMMdd-HHmmss>.md`: the grouping, the two tables of figures, the difference without
  each entry, the agreement, the severity weights and what is still to classify.

**Tests** (`CombinedReviewTests`, blind workbooks made and filled in there): two reviewers, two runs and two texts
against figures worked out by hand; the interval within groups; one workbook against `summarise_review`; a segment one
reviewer hasn't classified; kappa; each refusal; another region, other names and the same
file name in two folders; the report; the tool.  Checked by hand on the nine workbooks of the OpenAI experiment: the
means, counts and agreement are those of the script that pooled them, and the intervals differ by at most 0.02, as the
script draws other random numbers.

### Without each entry (`EntryDependence`) (#78)

Whether the result of a blind review depends on one termbase entry.  `summarise_review` gives it for the workbook,
`combine_reviews` overall and for each text where there are several, always over all errors.

- **Entries**: by number from the Key sheet.  In a workbook written before the key had them, by their terms in the
  Review sheet's Termbase terms column, when both versions of every scored segment have the same ones and as many as the
  key counts; the answer mentions it, as a reviewer may have changed the column.  Otherwise there are no figures by
  entry, and the answer gives the segments that differ.  In `combine_reviews`, any reviewer's copy that can be read is
  enough, and a segment's entries are those of all its runs.  Where no copy of a comparison can be read, its segments
  count as having no terms, except where another run has them, and the answer mentions it.  A text with no comparison
  that can be read has no figures of its own.
- **The same entry**: the termbase's path (slashes and case aside) and the number, so entries of different termbases are
  kept apart.  In a termbase whose workbooks don't all have numbers, the terms take the number's place.  They are the
  terms found in that comparison, so an entry with several source terms can then count as two in two texts.
- **Without an entry**: the segments it is in are left out, with all their errors.  The mean difference of the others and
  its interval come from the same bootstrap as with all of them.  Nothing is left without an entry that is in every
  scored segment, so it has no figures and is listed.
- **Compared with chance** (`Statistics.SetsAsFar`): 10,000 random sets of as many segments, drawn from the same text (as
  many from each text when an entry is in several), with a fixed seed.  The figure is how many of them move the mean at
  least as far, in either direction, when they are left out.  An entry **stands out** when fewer than 1 in 100 do.  Up
  to 1 in 100 entries do by chance.  An entry in one segment seldom stands out in a text of fewer than 100 segments, as
  the random sets contain that same segment more than once in 100.
- **Why not the interval alone**: an entry without which the interval includes 0, or stops including it, is named but
  doesn't stand out for it.  In the December 2026 experiment 7 of the 29 entries of one MiCA run did that, most of them
  because they are in many segments, and none stands out.  Over all nine workbooks, "protective device" takes away
  nearly two thirds of the difference, and the interval then ends at -0.001: with other random numbers it includes 0
  about half the time.
- **Named** (`EntryDependence.Named`): the five entries that move the mean most, those that stand out and those that
  change whether the interval includes 0.  The report has every entry in a table.  The descriptions of both tools ask
  the model to give the entries that stand out, or that none does.
- **Pairs of entries** aren't worked out.  In the same experiment, up to 18 of 66 pairs in one figure changed whether the
  interval includes 0, too many to be useful.

**Tests** (`EntryDependenceTests`, on plain values): an entry with all of the difference, segments that are alike, an
entry in every segment, segments with none and with several, random sets from the entry's own text, the same number in
two termbases, terms in place of numbers, the entries named, and the random sets against values worked out by hand.
(`CompareReviewTests`, `CombinedReviewTests`): the figures from filled-in workbooks, over the means of reviewers and
runs; a workbook without entries on its key, with its terms as they were and changed; the summaries and reports.
Checked by hand on the nine December workbooks: the figures the tools gave before don't change, and "protective device"
and "guard" move Machinery most, of which the first stands out.  The six workbooks written again from the same
translations have the same Review sheets and give the same figures by number as by terms, and the version before this one
reads them.

### How often the term check is wrong (`CheckSample`, tool `sample_term_check`) (#80)

The after check matches words, so it can miss a term that is there, take another word for it, or pass a term that is
wrong in its context.  A person judges a random sample of its results, and `summarise_review` works out the error rates.
The model never fills in or suggests an answer; the tools' descriptions forbid it.

- **Tool**: `sample_term_check(translation, termbase, sourceLanguage, targetLanguage, perOutcome, seed)`
  (`lab/Tools/ReviewTools.cs`); the languages can be left out as for `check_document`.  Refused: `perOutcome` below 1,
  and a translation without a term that can be checked.
- **Outcomes** (`CheckOutcome`): Used, Inflected, Admitted, Not used, and Forbidden term found.  A place (a segment and
  an entry) with a forbidden term counts only as the last, also when it has the preferred term.  The check **passes**
  the first three and **flags** the other two.
- **Sample** (`CheckSample.Draw`): `perOutcome` places of each outcome (default 30), or all when there are fewer, drawn
  without replacement and then shuffled together.  The seed is random unless given, and recorded.  There is no limit per
  entry; the answer gives how many entries the sample covers.
- **Workbook** (`SampleWorkbook.Write`): the **Review** sheet has a place per row: No., File, Segment, Source term,
  Source, Target, Preferred, Admitted, Deprecated, Answer, Note.  The check's result isn't there.  The Answer cells pick
  from a list (the defined name `TermAnswers`).  **Settings**: the marker `vocabulaLab term check sample`, version 1;
  the document, termbase and languages; the nine answers with their meanings; the rules.  **Key**, very hidden: the
  seed, the places with the preferred term found, the number of entries, each outcome's places, entries and rows, and
  each row's outcome, entry, terms found and how often the source has the term.
- **Answers** (`TermAnswer`): preferred term, preferred term in a wrong form, admitted term, deprecated term, other
  wording that is acceptable, pronoun or shorter form, left out with nothing missing, wrong or missing, and the entry
  doesn't apply.  When the source has the term more than once, the person judges the worst translation of it.
- **Reading** (`SampleReview.Run`): `summarise_review` sends a workbook with this marker here.  Rows are found by their
  number, so they can be sorted; a deleted row is still to answer.  Rows still to answer are listed and left out, as if
  they were like the others.  Refused: a lost or unreadable Key, a missing column, an answer without its number, a
  number twice or not in the sample, and an answer not in the list, naming the row.  `passThreshold` isn't used, and the
  answer mentions it.
- **Two sets of figures** (`AnsweredPlace`), as the check answers two questions:

  | The check's result | Matching error unless the answer is | Counts as a miss or false alarm when |
  |---|---|---|
  | Used, Inflected | preferred, also in a wrong form | miss: deprecated, or wrong or missing |
  | Admitted | admitted | miss: deprecated, or wrong or missing |
  | Not used | other wording, pronoun, left out, or wrong or missing | false alarm: anything but deprecated, wrong or missing |
  | Forbidden term found | deprecated | false alarm: anything but deprecated, wrong or missing |

  An entry that doesn't apply is always a matching error.  A preferred term in a wrong form isn't a miss; its share is
  given separately.
- **Over the document** (`SampleReviewResult`): the matching errors, the preferred term's share by the check and by the
  person's answers, the misses of the places passed, and the false alarms of the places flagged.  Each outcome counts by
  how often it occurs in the document, not in the sample.  A figure that needs an outcome without an answered row isn't
  given.
- **Interval** (`Statistics.Combine`): Wilson's for each outcome, with the number of places looked at raised for a
  finite group (n (N − 1) / (N − n)), combined over the outcomes as the root of the weighted squares of the distances to
  the limits (Zou and Donner's MOVER), and never beyond what the places looked at settle.  With every place answered
  there is no interval.  In a simulation of 25 cases (the sizes of the December texts and of a larger manual, 0.2% to
  92% wrong, 6,000 samples of 30 from each outcome), it held the true share in 89% to 100% of the samples.  The usual
  normal interval held it in 36% to 95%: it has no width when a sample has no errors.
- **Report**: `review_<workbook>_<yyyyMMdd-HHmmss>.md`: the figures, a table by outcome, the answers for each, every
  place that counts as an error, the matching errors by entry, and the rows still to answer.
- **Limits**, in the summary and the report: the figures are for one translation and termbase, by one person, and source
  terms the check didn't find aren't in the sample.  The rows show the terms, so the person can often guess the result.

**Tests** (`SampleTests`, on a termbase and files made there, the answers filled in as Excel saves them): the draw by
outcome, the seed and that each place is as likely; how often the source has a term; the workbook, its hidden sheet and
the SDK's validator; every answer for every outcome; the rates and intervals against values worked out separately and
published Wilson intervals; rows not answered, sorted and deleted; each refusal; the report; both tools.  Checked by
hand on a translation of the Machinery text: 90 rows, answered with made-up answers, sorted and saved in Excel.

## 6. Studio projects (`lab/Checks/Inputs.cs`; tool `list_studio_projects`)

`check_document`, in each mode, also reads a Trados Studio project (`.sdlproj`), project package (`.sdlppx`) or return
package (`.sdlrpx`), through vocabula's `StudioProject`: without Studio, read-only, packages not unpacked, each
translatable file's newest `.sdlxliff` in a language.  So do `sample_term_check`, `run_translations` (its source),
`plan_experiment` (its source and its translations), and the reference of `compare_translations`, `compare_runs` and
`score_translations`.

- **Languages**: those left out are the project's (section 3, Languages from the input).
- **Files** (`Inputs.Project`): the project's source language must be the one asked for, by language
  (`AfterCheck.Matches`).  The files are those of the target language asked for, matched by locale and then by
  language whatever the region; two target languages of that language, neither the locale, are refused, naming them
  (section 3, Regions).  After and target only
  refuse a project without that language, naming the project's languages.  Before takes the first target language with
  files when none is given or the project lacks it, as it needs only the source text, which Studio segments in the
  target-language files.  Files the project lists that aren't on disk are listed and left out; a project with none of
  its files there (a Trados Cloud project keeps them online) is refused.  Each segment's `Document` is its file's name.
- **Result**: one check over all the files' segments, as for a single file, with `Project` (name, languages, the
  language read, files read and missing) and per-file figures: before `FileFigures` (segments, with a term,
  coverage); after `AfterFile`, worked out from `Pairs` and `Findings`, which carry their file (segments, untranslated,
  with a term, the four outcomes, segments with a forbidden term); target only `TargetFile` (segments, without a
  translation, with a term, segments counted for each status, segments with a forbidden term).
- **Report**: a project line and the missing files in the heading; a line per file in the summary; a Files table, and
  a File column in the findings and forbidden-term tables, in the Markdown.  Single files' reports are as before.  The
  review workbook always has a File column (section 5).
- **compare_translations** refuses projects as the two translations: comparing two projects file by file is for later.
- **`list_studio_projects(folder, limit)`** (`lab/Tools/ProjectTools.cs`): vocabula's `StudioProjects.Installed()`,
  each Studio version's projects list (its `ProjectProviders.json` names the projects folder, whose `projects.xml`
  lists the projects; older versions in Documents), Trados Cloud projects without their files left out.  Newest first,
  with status, creation date and the `.sdlproj` path, up to `limit` (50) per version.  With a folder, the `.sdlproj`
  files in it and under it instead.  The description tells the model to offer the person their projects when they
  haven't given a path.

**Tests** (`ProjectTests`, a project with two German files and a missing one, a French file, and a package zipped from
it): before with and without a target language, after and target only with their per-file figures, the package, the
refusals (a language the project lacks, the wrong source language, no files on disk, compare), the report and the
workbook's File column, the tool, and the projects list from a settings folder made there.  Languages from the input,
on a single-target project and its SDLXLIFF: each mode without languages, a given language winning, the two-target
project refused after translation and without a target before, a target the termbase lacks left out before, and a
plain document still needing them.  Regions, on an en-US to de-AT project and its SDLXLIFF against EN-GB and DE-DE:
each mode with the languages given and taken from the input, the Regions line in the result, summary and report, and
none for the same regions; a project with de-AT and de-CH refused for "de" and read for "de-CH"; an exact locale
preferred over another region, and two regions neither exact refused.

## 7. Translating (`lab/Translation/`; tools `run_translations`, `translation_status`) (#48)

The Lab translates a source itself through an LLM, with and without the termbase, so an experiment can have several
runs per condition and record what was sent and which model answered.  It reads the termbase only; it writes TMX files
and a record.

- **Services** (`ModelClient.cs`): `AnthropicClient` (`POST v1/messages`, `anthropic-version: 2026-10-21`, `max_tokens`
  16000, the text blocks of the reply; thinking and effort left at the model's defaults; no temperature or seed, which
  that API version refuses) and `OpenAiClient` (`POST chat/completions` under an address ending in `/v1/`, Bearer key,
  the temperature and seed only when given; for `openai_compatible` services the address is required and there is no key
  unless a variable is named).  Built-in `HttpClient` and `System.Text.Json`, no SDK.  Each reply gives its text, the
  model name the response returned, input and output tokens, the stop reason and OpenAI's system fingerprint.  408, 409,
  429, 529, 5xx, dropped connections and timeouts are retried up to 5 tries in all, waiting the service's retry-after (1
  to 60 s) or 2, 4, 8, 16 s; other errors aren't.  A service that still can't be reached after that stops the run, and
  so does any error that isn't retried, with a sentence on what to check for a 401, 403 or 404 (`ModelException.Fatal`).
- **Keys**: read when the run is prepared from `ANTHROPIC_API_KEY`, `OPENAI_API_KEY` or the variable named, which the
  person sets in the Lab's MCP server entry in vocabula (its Environment).  A missing one is refused naming the
  variable.  The key is held in memory only, by the prepared run (`PreparedRun.Key`) and the client; it isn't a
  parameter and isn't in any file, report or log.
- **Preparing** (`TranslationRun.Prepare`): the settings are checked (a model named, 1 to 50 runs, batches of 1 to 50,
  a temperature from 0 to 2, none and no seed for Anthropic, `maxEntries` at least 1, an http or https address).  The
  source is read as the checks read it (any document, `.sdlxliff`, `.tmx` source text, or a Studio project's files, each
  location prefixed with its file's name); the languages come from the input where it names them (section 3).  Each
  segment's terms are the entries whose source term the before check's matching finds in it, as it is or inflected, and
  that have a preferred target term (`TranslationCheck.Item`): the source term found, and the preferred, admitted and
  deprecated or superseded target terms.  Errors here are refused at once, before anything runs.
- **The conditions** (`Condition.cs`, #91): a condition is one way of translating the source.  It has a name, the
  condition it is compared with (none for a baseline), its paragraph of the system prompt and the terms it sends with a
  segment.  There are twelve: `without`, the baseline, with neither paragraph nor terms; `with`, compared with `without`,
  with each segment's terms; and `unrelated`, `whole`, `wrong10`, `wrong25`, `wrong50`, `noforbidden`, `definitions`,
  `inflected`, `cleaned` and `repair`, all compared with `with`, with other terms, fewer, more about them or a translation to
  correct (below).  A run makes those named in
  `conditions`, or `without` and `with` when none is.  A name that isn't known or is given twice is refused.  A new
  condition is one more entry in that list: the run, its record, the comparisons and the scores take any number.
- **Unrelated entries** (`UnrelatedTerms.cs`, #93): a control that shows whether a gain comes from the right terms or
  from having any glossary in the prompt.  `unrelated` has the prompt of `with` and as many entries for each segment, drawn
  at random from the same termbase when the run is prepared.  An entry goes with its first source term and all its target
  terms, in the entries' order as in `with`.
  - **What isn't drawn** for a request: an entry found in any of its segments, and one with a target term, of any status,
    that is or has inside it a target term of an entry found there (`DocumentCheck.Find`, so inflected too).  Barring only
    the segment's own entries would send 27% to 41% of the right entries in the same request, for another segment (the
    December 2026 texts, batches of 10); barring the request's entries alone, 8% to 27% of the right terms inside a longer
    one.  Entries found nowhere in the text can't be the rule, as there are 0 to 5.
  - **One draw** for all the runs, so they differ by the model only.  `drawSeed` repeats it; a random seed is used and
    recorded otherwise.
  - **Too few entries**: what there is is sent, and the answer gives how many are missing and in how many segments.  A
    run is refused when nothing can be drawn at all, or when no segment has a term.
  - **Compared with `with`**, as a variant of it: that tests whether the right terms do better than any glossary.
    `baseline: without` shows whether a random glossary does harm.  WMT 2026 took ordinary words of the source with their
    translations as its control, so the results can't be compared with its.
- **The whole termbase** (`WholeTermbase.cs`, `Condition.SendsWhole`, #94): what a person does who pastes a glossary into a
  chat.  `whole` shows whether it matters that the Lab picks each segment's terms.  Every entry with a preferred target
  term goes with each request, once, and the segments have no terms of their own.
  - **In the user message**, under `terms` before the segments, as `with` has its terms there too.  An entry has the
    format of a segment's term and all its source terms, a list when it has several, as the model has to find them
    itself; `with` sends the one found.  The paragraph is that of `with` but for where the terms are.  The entries keep
    the termbase's order, so every request starts the same, which a service may charge less for.
  - **In the text**: the answer and `run.json` give how many of the entries sent are found in the text, as `with` finds
    them.  The December 2026 termbases have 31 to 46 entries, 27 to 46 of them in the text, so a run on them can't show
    what the others do.
  - **The limit** (`maxEntries`, 500): a run starts when the tool is called, so a refusal is the only way to give the
    size before anything is paid for.  It has the number of entries and of this condition's requests.  An entry took 32
    to 46 tokens in December, so 500 are about 20,000 with each request.  A termbase with nothing to send is refused too.
  - **Not done**: Anthropic's API caches a prompt only when a request asks for it, which no condition does.
- **Wrong entries** (`WrongTerms.cs`, `Condition.Wrong`, `Condition.WrongShare`, #95): how much harm a termbase with
  mistakes does.  `wrong10`, `wrong25` and `wrong50` have the prompt of `with`, and that share of the entries found in the
  text goes with the target terms of another entry.  Only what is sent changes; the termbase is read as always.
  - **How many**: the share of the entries in the text, rounded, and at least one.  27 to 46 entries, as in the December
    2026 texts, give 3 to 5 at 10%.
  - **Another set in each run.**  With one set, 3 to 5 entries can't reach the 6 that the test by entry needs, and a 10%
    set covers 1% to 31% of a text's places, depending on the draw, as a few entries are in many segments and nearly
    half in one only.  The entries are put in a random order, and each run starts further on in it, evenly spaced over the runs,
    and takes the share from there.  Five runs at 10% then have 15 to 25 different entries in 6% to 16% of the places, and
    at 25% and 50% every entry is wrong at least once.  In every run the smaller sets are inside the larger ones.  The
    price is that the runs differ by their entries as well as by the model.
  - **Whose terms**: all the target terms of one other entry, the same one whenever the entry is wrong, and not one that
    another entry has while there is a free one.  It is an entry found in none of the same segments, where its term would
    be right, and neither of the two has a target term that is, or has inside it, one of the other's (`UnrelatedTerms.Related`,
    both ways round).  In the December texts every entry has at least 9 to choose from, and their terms turn up there by
    themselves in 0.1% of the places at most.  The rule of `unrelated`, no entry of the same request, would leave none for
    the most frequent entry of one text.
  - **Too few**: an entry with no other to take terms from stays right.  When that leaves a share short, the answer gives by
    how many.  A run is refused when no entry can be wrong, or when no segment has a term.
  - **One seed** for this draw and that of `unrelated`, so `drawSeed` repeats both, whichever shares are named.
  - **Obvious mistakes**: the terms are those of something else.  An outdated or a nearly right term is harder to notice,
    and isn't tested.
- **Leaving out the forbidden terms** (`ForbiddenTerms.cs`, `Condition.NoForbidden`, `Condition.LeavesOutForbidden`, #96):
  whether naming a term keeps the model from using it, or suggests it.  `noforbidden` is `with` without `doNotUse` and without
  the last sentence of its paragraph, which is about `doNotUse`; nothing else differs.
  - **Counted before it runs**: the answer and `run.json` (`forbidden`) have the entries in the text, those with a
    deprecated or superseded target term, and the places of both, a place being a segment and an entry found in it.  In
    the December 2026 texts, 6 of 46, 23 of 29 and 21 of 27 entries have one, in 98 of 274, 300 of 322 and 108 of 151
    places.  With fewer than `EntryEffect.FewestToTell` the answer has a note that the test by entry can't show a difference.
    A run is refused when no entry has one, as the condition would be the same as `with`.
  - **What to expect**: with the termbase, gpt-5.5 used no forbidden term in December, in 2,530 places over five runs of each
    text, so it can't do better without them.  qwen3 8B used one in 11 of 294 places on one text, all of one entry.
- **Definitions and notes** (`EntryText.cs`, `Condition.Definitions`, `Condition.SendsDefinitions`, #97): whether they help
  the model to choose the right sense.  `definitions` is `with`, and each term sent also has its entry's `definition` and
  `notes`, where there are some.
  - **The fields** are those whose name vocabula takes for the TBX categories definition and note (`DataCategories.OfField`):
    Definition, and Note, Comment or Remark.  "Usage note" isn't one of them.  Each text is sent on one line.
  - **One definition** for an entry: the source language's, as that is the language of the text, otherwise the entry's own,
    otherwise the target language's, which can give away the translation.  A language's can be on one of its terms, those
    sent first.  A third language's is never sent.
  - **The notes** of the entry, of both languages and of the terms sent, one on a term with that term before it ("Drucker:
    only for the device").  The Lab can't tell a useful note from another: those of vocabula's sample termbase are "Sample
    entry".
  - **One more sentence** in the paragraph: the definition and notes show the sense a term is meant in, and its terms aren't
    to be used where the segment has the word in another sense.  `with` tells the model to use a preferred term for each
    entry, so without that sentence it couldn't choose.  The run tests the texts and the sentence together.
  - **Counted before it runs**: the answer and `run.json` (`definitions`) have the entries in the text, those with a
    definition, with a note and with either, the places, how many entries share a source term with another one in the text,
    and the characters added to the requests of one run.  `run.json` also has the texts sent.  A run is refused when no entry
    in the text has either, as for the December 2026 termbases.
  - **The service gets the texts as they are**, and notes can be internal comments.  The tool's description asks the model
    to tell the person before it starts such a run, and the help has it too.
- **Examples of inflected terms** (`InflectionExamples.cs`, `Condition.Inflected`, `Condition.SendsExamples`, #98): whether they
  change the forms the model gives the terms.  `inflected` is `with`, and its prompt also has a few examples of terms fitted into
  sentences, for languages with many forms.
  - **They come from a text file** whose path the person gives (`examples`), as they depend on the language and have to be right.
    Taken from a file, they reach the service word for word, and the same ones can go to another model.  As a parameter, the
    client's model could reword them or make them up.
  - **Sent as they are**, between `<examples>` and `</examples>` after the condition's paragraph.  Only the line ends, the blank
    lines and spaces round the text and a byte order mark are changed.  They have no set form: a blank line ends an example,
    for the count.
  - **Two more sentences** in the paragraph: give each term the form its sentence needs, as the examples do, don't translate them,
    and don't use their terms unless the segment has them.  `with` already asks for terms "inflected as the sentence needs".
  - **Refused**: the condition without examples, examples without the condition, and a file that isn't there, is empty, is
    longer than 4,000 characters or isn't UTF-8.  The limit is there as the examples go with every request.
  - **Counted before it runs**: the answer has how many there are, and names the entries of the text that are also in them, by a
    source or a preferred or admitted target term (`DocumentCheck.Find`, so inflected too).  For those the run partly tests the
    examples themselves.  `run.json` has the same (`examples`), with the text sent.
  - **What to expect**: little from a large model into German.  In the December 2026 runs, gpt-5.5 had the preferred term in
    another form than the termbase's in 46.2%, 73.9% and 46.6% of the places without the termbase and 45.3%, 70.7% and 50.6%
    with it, over the places where both have the term.  So sending the terms in their dictionary form didn't bring in more
    dictionary forms.  qwen3 8B had 38.7% and 36.5% on one text.  The WMT 2026 terminology task found only slight trends towards
    dictionary forms, in Basque and Polish.
- **A cleaned termbase** (`CleanedTermbase.cs`, `Condition.Cleaned`, `Condition.SendsCleaned`, #125): whether a clean-up changes
  the translations.  `cleaned` has the prompt of `with` and the terms of a second termbase (`cleanedTermbase`), found in the
  segments in the same way (`TranslationRun.Entries`).  Everything else in the run uses the first one, the original.
  - **Which entries differ**: they are matched by their number.  One has **changed** when what is sent for it differs in at least
    one segment: the source term found, or the preferred, admitted or forbidden target terms.  The order of the terms doesn't
    count, and neither do definitions, notes or other languages.  One that is sent from one of the two termbases only is
    **only in** that one, also when the other has it without a preferred target term.
  - **The languages** are found by the locale, then by the name, so the two termbases can name them differently.
  - **The numbers have to be those of the same entries.**  vocabula gives an entry a new number whenever it adds it to a termbase, so
    a termbase made from an export has others.  Of the entries in the text whose number is in both termbases, those without a
    term in common in the two languages are counted.  From half of them on, the run is refused, with what to do
    instead.  Below that they count as entries that differ, and the answer has a warning with their numbers.
  - **Refused** too: the condition without a second termbase, a second termbase without the condition, the same file twice (by its
    SHA-256, so also a copy), one without the run's languages, and a text in which no entry differs.
  - **Counted before it runs**: the answer and `run.json` (`cleaned`) have the entries in the text, those changed, those only in the
    original and those only in the cleaned one.  With fewer than `EntryEffect.FewestToTell` that are in the cleaned one, the
    answer has a note that the test by entry can't show a difference.
- **Correcting a translation** (`DraftCheck.cs`, `Condition.Repair`, `Condition.Repairs`, #99): whether the terms can be put in
  with less change to the rest.  `repair` starts from the same run's translation of `without`, the draft, and sends only the
  segments that lack a preferred term again.  The others stay as they are.
  - **Which segments**: the after check (section 3) reads the draft's file, and a segment is sent when an entry in it is
    Admitted or Not used.  So one with only an admitted term is sent too, as the main figure counts the preferred term and
    `with` is told to prefer it.  A forbidden term beside the preferred one doesn't send it; there was none in December.
    The file is finished by then, and the check takes 0.1 to 0.2 seconds.
  - **What is sent**: the source text, the draft (`translation`) and all the terms of the segment, not only those missing, so
    that a correction doesn't lose another one.  The paragraph asks for only the changes the terms need.  The segments round
    one in a request are the others that are sent, not its neighbours in the text, so it has less context than in `with`.
  - **Once**: a correction is kept, also when it still lacks the term or has lost another one.  A second round would hide how
    often that happens.  A reply that can't be read is asked for again, as in every condition.
  - **After `without`**: in a run where its turn would come before that, it is made right after it (`TranslationRun.Order`).
  - **Nothing to correct**: a segment without a draft is left untranslated and listed, and so is one whose correction doesn't come
    back.  When all of `without` failed, so has `repair` in that run.
  - **Refused**: a run without `without`, and a text without a term.  A termbase that can't be read any more when the draft
    is checked stops the run, with the reason in the record.
  - **Counted before it runs**: how many segments fail isn't known then, so the answer gives the most there can be, the segments
    with a term.  `run.json` has those sent, with the entries missing in each (`sentAgain`).
  - **Compared with `with`, not `without`**: only the failures get a second try, so `repair` does better than `without` even if
    the terms do nothing.  In the December 2026 runs of gpt-5.5, 14%, 26% and 46% of the places without the preferred term had
    it in another run of `without`, and 3% in those of qwen3 8B.
  - **A language without a stemmer** (section 3): a right term in another form counts as missing, so its segment is sent for
    nothing and can get worse.  The answer has a warning.
  - **What to expect**: in those runs, 18%, 28% and 38% of the segments would have been sent for gpt-5.5, and 80% for qwen3 8B.
    `with` left at most 2 places in a run without the preferred term for gpt-5.5, so `repair` can hardly use more terms there.
    `with` changed the text of 60% to 78% of the segments that had all their terms already; `repair` can't.
- **The prompt** (`Prompt.cs`): the system prompt is the same in every condition (translate from and into the termbase's
  language names, the whole segment and only it, numbers, product names and placeholders kept, the segments in order as
  context, the reply a JSON object from id to translation), plus the condition's paragraph, for `inflected` the examples,
  plus the person's instructions in all of them.  The user message is the batch as JSON: each segment's id and text and, where the
  condition sends terms, its terms (`source`, `preferred`, `admitted`, `doNotUse`, and for `definitions` also
  `definition` and `notes`), and for `repair` the draft (`translation`).  A reply is read from its first `{` to its last `}` and must have exactly the batch's ids,
  each with text.
- **Running** (`TranslationRun.Execute`): the runs in order, every condition in each.  The conditions keep their order and
  take turns at going first: run 1 starts with the first, run 2 with the second, and so on, but `repair` always
  comes after `without`.  Batches of consecutive segments (10 by default), for `repair` of those that are sent again.  A
  reply that isn't right is asked again once; a batch wrong twice goes one segment at a time, each asked twice.  A batch
  that still gets a retried status or a timeout after 5 tries is left untranslated.  Each condition is written when it
  finishes as `run<n>-<condition>.tmx`, so `run1-without.tmx` and `run1-with.tmx` (`TmxWriter.cs`: TMX 1.4, the TMX
  locales from the languages asked, one unit per segment in order with its location as an `x-location` property, a
  failed segment with its source variant only), which `compare_translations` reads as it is.
- **The record** (`run.json`, rewritten after each file and at the end): the Lab's version, the commits the Lab and
  vocabula's library were built from (`labCommit`, `vocabulaCommit`; #138), start and finish, state
  (running, done, failed, stopped) and any error, the provider, model, address, key variable (not the key), temperature,
  seed, batch size, runs and instructions, the source and termbase with their SHA-256, the languages, segments and
  segments with terms, `conditions` (each one's name, the condition it is compared with, its whole system prompt and,
  for `unrelated`, `drawn`: the seed, the entries needed, those missing and in how many segments, and the numbers of
  those drawn for each segment; for `whole`, `whole`: the entries sent, those in the text and the terms as sent; for the
  `wrong` conditions, `wrong`: the seed, the share, the entries in the text, those wrong in each run, those missing,
  whose terms each one was given, and the entries of each run; for `noforbidden`, `forbidden`, for `definitions`,
  `definitions`, for `inflected`, `examples`, for `cleaned`, `cleaned`: the second termbase, its SHA-256 and languages, and the
  numbers of the entries that differ; and for `repair`, `corrects`: the condition it starts from), and per file the run, condition,
  translated and failed segments, those sent again (`sentAgain`, for `repair`), requests, tokens,
  seconds, the model names returned with how many responses each, fingerprints, stop reasons and the failures (segment,
  location, source, why).  A record from before #91 has the two prompts as `systemPromptWithout` and `systemPromptWith`
  and no `conditions`: it is read as a run of `without` and `with`.
- **Tools** (`lab/Tools/TranslateTools.cs`): `run_translations(source, termbase, provider, model, sourceLanguage,
  targetLanguage, runs, batchSize, temperature, seed, instructions, address, keyVariable, conditions, drawSeed, maxEntries,
  examples, cleanedTermbase)` prepares the run,
  starts it on a task of its own (`TranslationJobs`) and returns at once with the run ID (date, time and model), the
  segments, those with terms, the translations and requests to come over all the conditions ("at most" with `repair`), and the folder
  (`reports\runs\<run ID>`).  It is marked as writing and reaching outside services, so vocabula asks before each call.
  Its description has every condition, and a client may cut a long one off.  So what holds for all of them is there once, and a
  test keeps it at no more than 7,026 characters, 10,022 with the parameters, as it was before `cleaned`.
  `translation_status(runId)` gives the state, the segments done and each file's figures and returned models from
  `run.json`; without an ID it lists the runs this server started.  A run whose server stopped keeps its finished files,
  and its record still says running, which the status reports as stopped with the server.

**Tests** (`TranslationTests`, a stand-in `HttpMessageHandler` for both services, which answers in their shapes and
records the requests): four files from two runs in the alternating order that `compare_translations` reads; each
service's request shape, headers and sampling settings; a compatible service without a key; the terms only in the
condition with the termbase and only those found in each segment; a reply missing a segment retried and then sent
segment by segment; a segment that keeps failing left untranslated and listed; a 429 retried, 500s leaving a batch
untranslated, a 401 stopping the run; the refusals; the record's returned models, prompts and hashes, and no file
holding the key; both tools.  Three conditions, the third made by the test (`Condition.Added`), through
`run_translations`, `translation_status`, `compare_runs` and `score_translations`: the order, the prompts and terms sent,
the record; one of them failing in every run; `without` alone, refused by the comparisons and taken by the planner;
unknown and repeated names.  The unrelated entries (`UnrelatedTermsTests` too): over 100 seeds, the number for each
segment, and that exactly the entries that may be drawn are; a shared target term, one not to use and one inside a longer
term; each entry as likely as another; the same seed, for a second run too; too few entries and none; the record, and the
same terms sent in every run; and the terms used in two runs against values worked out by hand, with an untranslated
segment.  On the December 2026 texts, 15 draws each: as many entries as in `with`, and no right term given away.  The
whole termbase (`WholeTermbaseTests` too): the exact message, with several source terms, and entries without a source
term, a target term or a preferred one left out; those in the text counted; the same start in every request, and the
terms of the record; the other conditions' messages unchanged; the limit, a higher one, and nothing to send.  The wrong
entries (`WrongTermsTests` too): the number for each share of 46, 29, 27, 4 and 1 entries, in a run and over five, and the
smaller sets inside the larger, over 20 seeds; each entry as likely as another; over 200 seeds, that exactly the entries
that may be are taken from, both ways round; that only the wrong entries' target terms differ from `with`; the same
seed, also beside `unrelated`; a share that is short, and a text without an entry that can be wrong; the termbase's
SHA-256 before and after; the record against what was sent; and the figures of two runs against values worked out by hand,
with `with`, `without` and another `wrong` condition as the baseline, and the places that still have the right term, one of
them found as another word.  The forbidden terms (`ForbiddenTermsTests` too): the paragraph and the message of
`with` less exactly `doNotUse` and the sentence about it, for a deprecated and a superseded term; the entries and places
counted, with a segment that has two entries; a text without a forbidden term or without any entry; the record; and the
figures, the test by entry and the places of two runs against values worked out by hand, with `with`, `without` and
`noforbidden` as the baseline, an inflected form, an untranslated segment and a place with both terms.  The definitions
and notes (`DefinitionsTests` too): which are sent for an entry with some at every level and in a third language, with one
or neither, and a field that isn't recognised; the paragraph and the message of `with` plus exactly those texts and the
sentence about them, and `with` itself unchanged; the entries, places, shared source terms and characters counted; a text
without either; the record; and the figures and the test by entry of two runs against values worked out by hand, with
`with`, `without` and `definitions` as the baseline.  The examples (`InflectionTests` too): how the file is read and counted;
the refusals, for a missing, an empty, a long, a Latin-1 and a UTF-16 file; the prompt of `with` plus exactly those two
sentences and the examples, and every other prompt and message unchanged; the entries of the text named by a source or a
target term, also inflected; the record; and the figures and the test by entry of two runs against values worked out by
hand, with `with`, `without` and `inflected` as the baseline, with no place to compare, and in Polish, which has none.
The cleaned termbase (`CleanedTermbaseTests` too): the terms sent in each condition, for an entry with its terms in another
order, one changed, one deleted, one that lost its preferred term, one that got one and one that isn't in the text; a source
term added in and out of the text, and a target term of each status; every refusal, with a copy of the same file and with
numbers of other entries, half of them and fewer; the record, with other names for the languages; and the figures of two runs
against both termbases worked out by hand, `with` against `without` as in the same run without `cleaned`, with other
baselines, a reference, no entry in the cleaned termbase, and each termbase changed or moved.
The corrections (`RepairTests` too): a segment that passes, one repaired, one with only an admitted term, one that still
fails, one that loses another term, one without a term and one without a draft; exactly what is sent for each; the
paragraph in place of that of `with`, and the other messages unchanged; the order in four sets of conditions; two runs
that each correct their own draft; a run whose `without` failed, a correction that doesn't come back, no segment to
send, a termbase that is gone, and Polish; the refusals; the record; and the figures of two runs against values worked
out by hand, with `with`, `without` and `repair` as the baseline, and with an untranslated segment.

### Figures across the runs (`lab/Checks/RunsCheck.cs`, `RunsReport.cs`, `Statistics.cs`; tool `compare_runs`) (#52)

One run of each condition can't tell the termbase's effect from the model's own variation.  `compare_runs(run,
termbase, reference, baseline, cleanedTermbase)` takes a run's ID or folder and reads the source, termbase, languages and
conditions from its `run.json`.  The two termbases are given only when they have moved.

- **The comparisons** (`RunsComparison`, #91): each condition with the one its record names, so `with` with `without`.
  With a `baseline`, every other condition is compared with that one instead.  A comparison uses every run that has both
  its files.  A condition whose partner isn't in the run is left out with a warning, and refused when no comparison is
  left; so is one without a run that has both files.  A run with one condition is refused, and an unknown baseline.
- **Corrected for one another** (`Statistics.Holm`, #91): with several comparisons, one can come out below p = 0.05 by
  chance.  The tests by entry of the comparisons made are corrected together by Holm's method: the smallest p is
  multiplied by how many there are, the next by one fewer, and so on, and none ends below the one before it.  A
  comparison in which no entry changed has no p, but counts.  The corrected p decides, and both are given.  Not corrected,
  as the report explains: the intervals, the sign tests of single runs, and another call with another baseline.  With one
  comparison nothing changes.
- **Each run**: `CompareCheck` on its pair, the baseline's file first: the terminology effect (section 4),
  the pairs that gained and lost the preferred term (`TermEffect`), and the exact sign test on those two counts (McNemar's test in
  its exact form).  It counts every pair as separate evidence, and the summary and report point that out.
- **Over the runs** (`Spread`): for each share (preferred, preferred or admitted, forbidden, consistent and mixed
  entries), the baseline's, the condition's and the change: the mean, lowest, highest and the mean's 95% confidence
  interval by Student's t over the runs, as there are too few runs to resample.  One run has no interval.  The interval
  covers this text and model only.
- **By entry** (`RunsComparison.ByEntry`, #77): section 4's figures with the runs added together: each entry's pairs and net
  changes are summed over the runs first, so more runs don't count as more entries.  The interval over the runs covers
  whether this model would do it again on this text, the one by entry whether other terms would show it too.  Where
  segments are untranslated, the change can differ slightly from the mean over the runs, which gives every run the same
  weight.
- **Run to run** (`Variation`): for every two runs of one condition, the share of segments whose text differs and of
  segment and entry pairs whose term outcome (rank, forbidden) differs, averaged; and the same between the two
  conditions of each run.  Segments untranslated in either are left out.
- **Added and extra terms** (`RunsComparison.Added`, `AddedOverRuns`, #92): the places of section 4 in a run, the mean,
  lowest and highest, for the baseline, the condition and the change.  How many places only one of the two conditions has
  in the same run, beside how many only one of two runs of the same condition has (each two runs, the mean of both ways
  round, in the segments compared in both).  The report lists every place with the number of runs of each condition that
  have it, those with the largest rise first; the answer has the first five with a rise.
- **Unrelated terms used** (`RunsComparison.Unrelated`, `UnrelatedUse`, #93): when one of the two conditions has a draw in
  `run.json`, how many of the entries sent to it have their preferred term in the translation, out of those sent in the
  segments translated on both sides.  They are among the added terms, with the same rules.  The other condition's figure is
  beside it: it wasn't sent them, so it has those that turn up by themselves.  The line ends with how many were sent,
  as gpt-5.5 left that number out when it came first.
- **Wrong entries** (`RunsComparison.Wrong`, `WrongUse`, #95): when one of the two conditions has wrong entries in
  `run.json`.  Over their places in a run, the segments they are in that are translated on both sides: the share with the
  entry's own preferred term, and the share with a preferred term of the entry whose terms it was given, found as an added
  or extra term.  Then the share of the preferred term over the places of the entries that aren't wrong in that run, and
  how many of those entries changed over the runs.  Each has the mean, the range and the interval of the other shares, for
  both conditions and the change.  The other condition wasn't sent the wrong terms, so it has those that turn up by
  themselves.  The places where a wrong entry still has its right term are listed (`WrongUse.StillRight`), with the number
  of runs and the form found (`DocumentCheck.FormOf`), those found only inflected first.  The stemmer takes "drucken" for a
  form of "Drucker": in the first run with gpt-5.5 that was the whole share of the right term, 20%, and no wrong entry had
  it.  The answer has the first five, the report all, with the texts.  The line of the right term's share ends with these
  forms as well, as gpt-5.5 passed on the share and left the list out.  With two `wrong` conditions, the entries are those of the larger share.  An entry can have its right term from
  a longer one of another entry, and a place both terms or neither.
- **Entries with a forbidden term** (`RunsComparison.Forbidden`, `ForbiddenUse`, #96): when one of the two conditions has
  `forbidden` in `run.json`, for the entries listed there.  Over their places translated on both sides: the share with a
  forbidden term of the entry, and the share with its preferred term.  "With a forbidden term" has every place in it, so
  for a text where a third of them can have one, a difference is a third of its size there.  The change in the first
  share is tested by entry as the preferred term's is (`EntryEffect`).  That is a test of its own, outside Holm's
  correction, which is for the preferred term's share in all the comparisons.  The places with a forbidden term are listed with
  the runs of each side and the forms found, the largest difference first: five in the answer, all in the report.  As for
  the wrong entries, the share's line ends with the forms that were found only inflected.  When the other condition is
  `with` and has none, the line ends with a note that the run can't show whether leaving them out helps.
- **Entries with a definition or a note** (`RunsComparison.Definitions`, `DefinitionUse`, #97): when one of the two
  conditions has `definitions` in `run.json`, for the entries listed there: the share of their places with the preferred
  term, and the change by entry with a test of its own, as for the forbidden terms.  A note explains the figure's limits:
  - An entry left out because its sense doesn't fit counts as without its preferred term, so a lower share can be right.
  - Two entries for one source term are both counted in each place, where usually one fits.  Choosing the other one leaves
    the share as it was: one entry gains and the other loses.  The number of entries that changed shows it, and the blind
    review shows which choice is right.  The short answer has this in bold: on a made-up text with two senses of "cover" and
    of "key", gpt-5.5 chose the right one every time, and the share was 56.3%, the most that is possible there.
- **The forms of the preferred terms** (`RunsComparison.Inflection`, `InflectionUse`, #98): when one of the two conditions has
  `examples` in `run.json`.  A term in another form already counts as used, so the preferred term's share can't show what the
  examples do.  Over the places where both translations have the preferred term, it gives how often it is in another form than
  the termbase's (`TermOutcome.Inflected`), and the change by entry with a test of its own.
  - Only those places are compared, so that a term that is used more or less often doesn't change the share.
  - A segment with the term in both forms counts as having the termbase's, as in the after check.
  - It shows whether the forms changed, not whether they are right: the blind review does, and the short answer has that in bold.
  - In a language without a stemmer (section 3) other forms aren't found, so there is no share.  The answers to `run_translations`
    and `compare_runs` have a sentence about it.
- **A cleaned termbase** (`RunsComparison.Cleaned`, `CleanedUse`, #125): a comparison with `cleaned` is checked against the cleaned
  termbase, as that is what the person now takes to be right.  All the figures above are then against that one, and it is the
  test in Holm's correction.  Every other comparison is checked against the original, so `with` against `without` has the figures of a
  run without `cleaned`.  `with` can so have two shares in one answer, and each comparison names its termbase.
  - **The entries that differ** (`run.json`): the share of their places with the preferred term and the change by entry with a
    test of its own, as for the forbidden terms, against the cleaned termbase.
  - **Against the original**: the same files are checked against that one too, for the five shares over all the entries and the
    preferred term's share of those that differ, without a test.  An entry that is only in the original has figures only there.
  - **What it favours**: `with` wasn't sent a changed target term, so the check against the cleaned termbase favours `cleaned` there,
    and the one against the original `with`.  The share shows whether the model followed the changes, and the blind review which
    translation is better.  The answers and the report have that sentence, the short answer in bold, when `with` is one of the two.
  - **Which comparisons**: `cleaned` with `with`, and with a baseline also with `without`.  With any other condition, both the
    termbase and the method would differ, so that comparison is left out with a warning, whichever of the two is the
    baseline.  `score_translations` makes the same comparisons.
- **The segments sent again** (`RunsComparison.Repair`, `RepairUse`, #99): when one of the two conditions has `corrects` in
  `run.json`.  Its draft, the run's file of the condition named there, is checked too, and each of the two conditions is counted
  against it (only one of them when the other is the draft).  In a run, as mean, lowest and highest:
  - the segments sent again, and the places without their preferred term in the draft;
  - of those places, the ones with it now and still without it, and the places that had it and lost it;
  - the segments whose text changed, and how close the segments sent again stay to the draft (chrF, section 8, from the counts of
    those segments together).
  - The places and segments are those translated in all three, so both conditions are counted over the same ones.
  - A translation that changes less isn't necessarily better: the blind review shows which is, and the short answer has that in
    bold.  Against `without`, it has the head start (section 7, "Correcting a translation") in bold in its place.
- **Warnings**: a language whose inflected terms can't be recognised (section 3), which comes first; a condition whose
  partner isn't in the run; a run without both files or with nothing translated in one (left out), and one of several
  comparisons that has no run left; untranslated segments; a run not finished; a termbase whose SHA-256 isn't the
  record's, with which of the two it is in a run with `cleaned`; and more than one model name returned.  The short answer also has a note there when there is one run only.
- **Beside a reference** (`RunsComparison.Reference`): section 4's table for all the runs, when one is given.
- **Report**: `runs_<run ID>_<yyyyMMdd-HHmmss>.md`.  With several comparisons, a table with all of them comes first
  (shares, change, entries changed, p, corrected p, result), and then each one's figures.  `with` against `without` is
  worded as the termbase's effect; other conditions have their names.
- **Names beside the figures** (`Report.SideBySide`, #93): in the answer with several comparisons, each figure has its
  condition's name.  A title such as "'unrelated' against 'with'" names the condition first and the figures give the
  baseline first, and gpt-5.5 passed on "unrelated vs with: 1.5 / 1.0" without the heading that gives their order.  With
  one comparison the full text gives the shares, the added terms, the reference and each run without names, in the order
  its headings give.  A condition's own figures (above) and the short answer always have the names, and the report's
  tables have them in their columns.
- **The short answer** (`Report.ShortAnswer`, `ShortAnswer.cs`, #109): the tool's result has two parts.  The first is
  written for the person and marked for them (`annotations.audience`: user and assistant); vocabula 0.1.9 and later
  shows it word for word under the tool's step.  The second is the full text, not marked, for the model.
  - Each comparison has the preferred term's shares, change and result by entry, the share with a forbidden term, and
    the terms the source doesn't have.  Then come its condition's own lines: the unrelated terms used; for `whole`
    against `with`, unless a change is shown, the interval by entry and that the run doesn't prove it does as well; the
    three shares of the wrong entries; the entries with a forbidden term, in place of the share over all the places, and
    what the run can't show; the entries with a definition or a note, that such entries can share a source term, and,
    when an entry has its preferred term less often with them, why that isn't necessarily worse; how often the
    preferred term is in another form, and that this doesn't show whether the form is right; the entries that differ
    between two termbases, the shares against the original, and what the check favours; or the segments sent again,
    what became of their terms and how much of the text changed, and that fewer changes aren't necessarily better.  A reference's shares
    and terms follow.  The warnings and the report's path come last.
  - The reason: the Assistant is told to reply briefly and chose from about 90 lines.  It left out figures that the
    description asked for, and not the same ones each time.  With `noforbidden`, the note on what the run can't show was
    put in the description, on the figure's line and in the list at the top, and it was still left out or given in part.
    So the description has one rule in place of those: give the short answer word for word, unless the person has
    already seen it.  A program that doesn't show marked parts depends on that rule.
  - The report on disk doesn't have it, as it has every figure.  An error is one part without a mark, as for the other
    tools.  `compare_translations` (section 4), `check_termbase` (section 9), `check_edits` (section 10),
    `write_results_pack` (section 11), `plant_errors` (section 12) and `check_planted_errors` (section 13) have one too.
  - In the code, `CompareTools.CompareRunsForPerson` is the tool, and `CompareRuns` gives the full text by itself.

It measures terminology only.  The blind review (section 5) is of one run's pair, chosen before the figures are read.

**Tests** (`RunsCheckTests`, `TranslationTests`): the short answer word for word for two comparisons with a reference,
and each condition's own lines against values worked out by hand (also in `UnrelatedTermsTests`, `WrongTermsTests`,
`ForbiddenTermsTests`, `DefinitionsTests`, `InflectionTests`, `CleanedTermbaseTests` and `RepairTests`), its warnings, the results by entry, no entry to compare, the mark and an
error; three runs against figures worked out by hand, run to run and between the conditions; the change by entry over
the runs; Student's t against published tables; untranslated segments, a missing file, a failed condition, a changed
model, termbase and state; one run; a run made by `run_translations`; the tool by ID and by folder; three conditions
against figures worked out by hand, the report with two comparisons, another baseline, a partner or a file that is
missing, and one condition only.  The December 2026 runs give the answers and reports they gave before #91, and a new
run sends the requests it sent.

### Planning an experiment (`lab/Checks/PlanCheck.cs`, `PlanReport.cs`; tool `plan_experiment`) (#90)

An experiment on a text where the model already gets nearly every term right can't show an effect, and that used to come
out only after the translations were paid for.  `plan_experiment(source, termbase, translations, sourceLanguage,
targetLanguage, comparisons)` counts beforehand what could change.  It calls no service.

- **The text**: the before check (`DocumentCheck`) without term candidates: the segments and those without a term, the
  entries that can be checked (those with a preferred target term), how many are in two or more segments, and the places,
  a place being a segment and an entry in it.  `DocumentCheckResult.Text` keeps the segments for the matching.
- **The translations**, optional: the after check (`AfterCheck`) on each, its segments found by source text
  (`ReferenceSegments`, section 8).  Segments not in a translation, or untranslated in it, are left out of its figures and
  counted.  An entry with no translated segment is counted apart: nothing is known about it.
- **Room to improve**: a place without the preferred term, so Admitted or Not used, the outcomes the test by entry
  (section 4) counts as a gain when they change.  An entry has room when any translation has such a place.
- **Several translations** are added together by entry, as `compare_runs` adds up the runs.  One gives too low a figure for
  an experiment of several runs: in the December 2026 experiment, four of the five MiCA runs had 4 or 5 entries with room
  by themselves, all five together had 8, and the change was shown.
- **The result** (`PlanResult`): the text is too small (fewer than `ExperimentPlan.Fewest`, 6, entries that can be
  checked); not known, without a translation; nothing to improve; too few entries with room (fewer than 6); only just
  enough (6 to 8, as one that gets worse then takes eight that improve); or enough (`ExperimentPlan.FewestWithOneWorse`, 9,
  or more).  These hold for changes of the same size: an entry with many places weighs more in the test.
- **Several comparisons** (`comparisons`, 1 to 20, #91): the figures 6 and 9 are for one.  As their tests are corrected
  for one another (above), the one with the smallest p needs more entries (`EntryEffect.Fewest`, worked out from the
  test), and the result uses those:

  | Comparisons | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 |
  |---|---|---|---|---|---|---|---|---|
  | Fewest entries, none worse | 6 | 7 | 7 | 8 | 8 | 8 | 9 | 9 |
  | With one worse | 9 | 10 | 11 | 11 | 12 | 12 | 12 | 13 |

  Translations made without the termbase show the room for the comparison with `without` only.
- **The smallest change** that can be shown: the fewest entries better in one place each and none worse, in points over the
  places checked in all the translations, or over the text's places when none is given.  No chance of success is given,
  as that needs a guess at how many entries the model will correct.
- **Refused**: comparisons outside 1 to 20, no source or target language where the source doesn't give it, a source
  without text, a translation given twice, one that the after check can't read, one that is no translation of this text,
  and one whose translated segments have no term that can be checked.
- **Report**: `plan_<source file>_<yyyyMMdd-HHmmss>.md`, with every entry with room and what the translations have there
  instead.

**Tests** (`PlanCheckTests`): the text alone; 0, 5, 6, 8 and 9 entries with room; the bands against the exact test; two
translations together; 2, 4 and 20 comparisons; fewer than six entries, and none, that can be checked; segments missing, untranslated and repeated;
an admitted term; an `.sdlxliff` source; each refusal; the tool; and in `ProjectTests` a Studio project as the source.
Checked by hand on the December translations.

## 8. Automatic scores (`lab/Checks/ScoreCheck.cs`, `ChrF.cs`, `CometScores.cs`, `ScoreReport.cs`; tool `score_translations`) (#53)

`score_translations(reference, run | first and second, sourceLanguage, targetLanguage, firstLabel, secondLabel,
cometFile, baseline)` scores two translations, or every run of a translation run, against a person's translation of the
same source.  No termbase is read.

- **Matching** (`ReferenceSegments`, shared with section 4): by source text with its white space evened out, repeats in
  order; a text repeated more often than in the reference takes the reference's last translation of it.  Segments
  without a reference, not translated in both or in one file only are left out of both translations' figures and
  counted, with the first 10 of each kind named.  An untranslated segment of the reference keeps its place among the
  repeats.  A run's locales are read from its TMX files, as the record names the termbase's languages, which can be
  another region.  An unfinished run and a changed model name are warnings, as in `compare_runs`.
- **chrF** (`ChrF`): character sequences of 1 to 6, spaces left out, recall weighing twice precision (β = 2), the orders
  one text is too short for left out, characters outside the basic plane counted as one.  It gives sacreBLEU 2.6.0's
  scores with its default settings (`chrF|nc:6|nw:0|space:no|eff:yes|case:mixed`).  A file's score comes from the counts of all its
  segments, not the mean of theirs.  BLEU and TER aren't given: they score whole words, so a German compound or
  inflection close to the reference counts as wrong.
- **COMET** (`CometScores`): the Lab runs no model.  Without a `cometFile` it writes `source.txt`, `reference.txt` and a
  file per translation (`first.txt` and `second.txt`, or `run<n>-<condition>.txt`, each once), a segment a line,
  in a folder with the report's name and `_comet`, and gives the `comet-score … --to_json comet.json` command.  That
  JSON (per translation file, a list of `src`, `mt`, `ref`, `COMET`) is the format read back.  A score is found by its
  texts, not its place; one without a score for both translations is left out and counted.
- **Figures**: each file's scores; by segment, the second's score minus the first's, with the bootstrap interval and
  sign test of the blind review (section 5).  With several runs a segment's scores are averaged over its runs first,
  as the runs of one segment aren't independent, and the files' scores are given over the runs as in section 7.
- **Several conditions** (`RunScores`, #91): the comparisons are those of `compare_runs` (`RunsCheck.Files`), with the same
  `baseline`.  The sign tests of one score, chrF or COMET, are corrected for one another as in section 7, and all the
  comparisons come first, side by side.  In each one's own part the scores have their conditions' names beside them, as in
  section 7 (`SideBySide`, #93).
- **Report**: `scores_<run ID>_<yyyyMMdd-HHmmss>.md`, or `scores_<first>_<second>_<yyyyMMdd-HHmmss>.md` for two files.

**Tests** (`ScoreTests`): chrF against sacreBLEU's values by segment and file; paired figures worked out by hand; what
is left out; repeats; the refusals; COMET's files written and read back through the tool, for two files, for a run and for
three conditions, with their corrected tests and another baseline.
The COMET file in the tests is made by them, in the format in COMET's own source.  By hand, `comet-score` was run on the
December 2026 translations and its file read back.

## 9. A termbase against texts (`lab/Checks/Texts.cs`, `TermbaseCheck.cs`, `TermbaseReport.cs`, `TermbaseWorkbook.cs`, `MissingTerms.cs`, `ShortAnswer.cs`; tool `check_termbase`) (#122, #123, #124)

`check_termbase(termbase, texts, language, targetLanguage?, missingTerms?)` shows which entries a collection of texts uses
in one of the termbase's languages, how often, which it never uses, and which terms of the texts no entry covers.  With a
target language, it also shows how often the translations use each entry's preferred term, and suggests translations for
the missing terms; without one, the results have nothing about translations.  It is a tool of its own and not a mode of
`check_document`: it takes many texts and one language, and its results are about the termbase.  It calls no service.

**The texts** (`Texts`): files, folders with their subfolders, and Studio projects and packages, in any mix.  They are read
one at a time.  Only the segments' text is kept, for the missing terms, and with `missingTerms` `none` not even that.

- **The side**: a bilingual file or project is read on the side whose locale is the language's, then on the side of the
  language whatever the region, the source before a target.  A project with two targets of the language, neither its
  locale, isn't read, and is named.  Segments without a translation are left out and counted.
- **A project** is read from its `.sdlproj`: the newest version of each file it lists.  In a folder that has one, the
  files in its language folders and in `Reports` aren't read by themselves.  For the source side, each file is read once,
  from the first target language that has it, as Studio segments the source text there.
- **Each document once**: the order is projects, SDLXLIFF files, then the other files.  A file isn't read when an earlier
  bilingual file has the same document name (a.docx for a.docx.sdlxliff) and at least 80% of a sample of up to 200 of its
  segments, by characters, are in the file, white space left out.  Not all of them, as a document can be edited after it
  was converted.  A document with the text of the bilingual file's other side is left out too: it is its original or its
  translation, in the other language, and a document doesn't name its own language.  Documents aren't compared with each
  other, nor the files of one project, so two different files called index.html are both read.
- **What isn't read**: a file that its reader refuses for any reason, one without text in the language, a path that isn't
  there and a file that a project lists but isn't there are named with the reason, and the check goes on.  Files of other
  kinds in a folder are counted by extension.  With no text at all, the check is refused, with the first five reasons.
- **With a target language**, a project is read in that language first, and of the files of one document (a.docx.sdlxliff in
  French and in German) the one translated into it.  Its locale is chosen as the side's is.  A text without translations
  from the language into it counts for the terms only, and the report has the reason: a document, a file translated in the
  other direction or into another language, two target languages of which neither is the termbase's locale, or a project
  that lacks the file.

**The counts** (`TermbaseCheck`):

- A term is found as `check_document` finds it (`DocumentCheck.Places`: words, capitals, separators, the stemmer), and
  then every occurrence in the segment counts (`DocumentCheck.Occurrences`), as it is or in another form.  Repeated
  segments count each time, as they are in the texts, and the answer gives how many there are.
- **One place counts once for an entry.**  Where one of its terms is inside a longer one, the place is the longer one's: a
  text with "printing ink" doesn't use the forbidden "ink".  Another entry's "ink" is found there.
- **Spellings** that differ only in case or separators are one term, as in section 3.  A forbidden spelling is a term of
  its own beside the others.  A place found for both goes to the spelling the text has, then to that spelling whatever its
  case, then to the forbidden one.  `target_only` (section 3) always takes the forbidden one.
- **Statuses** are those of `TargetOnlyCheck.Statuses`.
- **By entry and by term**: occurrences as they are and in another form, segments, texts and the first place.
- **Over the termbase**: the entries by how often they are found (never, once, 2 to 9, 10 to 99, 100 or more), those found
  only in another form, those found only by a forbidden term, and the forbidden terms in use with how often the entry's
  preferred terms are.  An entry without a term in the language isn't counted.
- **Rare** is the limit of [Warburton 2014](https://aclanthology.org/L14-1394/), by term: at most 10 occurrences in 4
  million words, in proportion to the texts' words (`TermKey.Words`).  Below 400,000 words one occurrence is above the
  limit, so only the share never found is given, with the reason.  The words of Chinese, Japanese, Thai, Lao, Khmer and
  Burmese can't be counted, so it isn't given for them either.
- **What unused entries have in common**: the share never found by the words in the entry's shortest term and by its number
  of terms; for the entries whose every term has a capital, a digit, or a bracket, slash or comma, beside all the others;
  and by the values of the part of speech, subject field and term type fields (`DataCategories.OfField`), at any level of
  the entry.  An entry with several values is in each of their groups.
- The Lab can't recognise words of the general language, so the answer has the most frequent entries for the person to
  look through.

**The translations** (`EntryTranslations`), with a target language:

- **A place** is a translated segment and an entry in it, however often the entry's term is there.  `AfterCheck.Judge`
  gives its outcome: the preferred term as it is, the preferred term in another form, an admitted term or none.  Those with
  none are divided into those with a forbidden term and those without.  The five add up to the entry's translated segments.
  A forbidden term beside a preferred or admitted one has a count of its own.  For one text whose translated segments all
  count, the figures are those of `check_document` after translation.
- **The segments that count** are vocabula's for pairing terms (`TermPairing.Counts`, `TranslatedOrLocked`): translated,
  approved, signed off, or locked whatever the status, and every one of a TMX file.  Drafts and rejected segments are left
  out and counted, and so are segments without a translation.  `check_document` counts drafts too, as it checks a
  translation that is still being made.
- **The share** is that of the preferred term, as it is or in another form.  The admitted terms' figure is beside it and
  not in it, as an entry whose translators use the admitted term is one to look at.
- **Not checked**: an entry without a preferred target term has only its number of segments and the reason, from
  `DocumentCheck.Targets`.
- **To review**: an entry whose share is below 50% in at least 5 translated segments, the lowest share first, then the most
  segments.  Both limits are constants.  Each has its first three segments without the preferred term.
- **Two hints** are beside each entry and change neither its share nor its place in the list: in how many segments the
  source has it only in another form, which can be another word, and the other entries with the same source term, which the
  text can mean instead.
- **Refused**: a target language that is the language of the texts, and one in which no entry with a term in that language
  has a term.  `FormWarnings` has the warning for a target language whose inflected terms aren't recognised.

**The missing terms** (`MissingTerms`), the terms the texts have and no entry covers:

- They are found as `check_document` finds them (section 3): the same extraction, the same rule for what a term of the
  termbase covers, and the same order.  For one document the two lists are the same.  The extraction counts over all the
  texts, so every text's segments are kept until the last one is read.  A text is told from another by its place in the
  collection, as two folders can each have a file of one name.
- **Two lists**, terms of one word and of two or more, each with the most occurrences first.  In one list, the first ones
  are nearly all words of the general language: on the texts below "shall, Article, may, Annex, accordance", where the
  longer terms start "State aid, EEA Agreement, EFTA States, Norwegian authorities, fair value".  A language written
  without spaces has one list, as a term's words can't be counted there.
- **Suggested translations**, with a target language: vocabula's pairing (`TermPairing.Pair`, its defaults) over the
  segments whose translation counts, up to three for each term, the best first.  Each has the number of translated
  segments with both, out of the term's translated segments.  A term in fewer than two of those has none.  The number is
  there because a suggestion can be wrong: in a trial, "países participantes" was suggested for "one", in 10 of 57.
- **`missingTerms`**: `frequent`, the default, has the terms that occur at least twice.  `once` also has those that occur
  once, apart from the others and only in the workbook, with their number in the answer.  `none` has no missing terms.
- **Those that occur once** come from a second extraction, with sequences of up to five words from which those of up to
  three are kept: 17,799 on the texts below.  With sequences of up to three words only there were 110,452, many of them
  parts of a longer sequence ("Union must pay").  Extraction leaves out a sequence that is only inside a longer one, so a
  term that occurs once in a running sentence can be missing: of the 8,626 words that occur once there and that no entry
  covers, 4,897 are in a listed term.  These terms have no suggested translations, as pairing needs two segments.
- Repeated segments count each time, as for the entries, so parts of a sentence that is repeated are listed too: 2,097 of the
  80,871 terms on the texts below are in one repeated sentence only, none of them among the first 100.
- Neither the terms nor the suggestions are judged, and the answer, the report and the workbook explain that.  Missing
  terms by keyword, as in Warburton 2014, would need a reference word list for each language.
- A term in capitals in the termbase covers the ordinary word too ("aid" with "AIDS"), as in `check_document`: the rule is
  vocabula's, for term extraction as well.

**Speed**: the entries are read and made ready once, on several threads.  For each text, `DocumentCheck.Index` gives its
words, and an index from word to entries gives the entries it can have, which are then looked for on several threads.  An
entry is on one thread at a time, so its counts need no lock.  Measured on 27 December 2026 with 37,759 English entries of
an IATE termbase and 51,107 segments (1.1 million words), report and workbook included: 12 seconds for one TMX file and 23
for the same text as 2,000 files.  On battery, where the computer ran at 60% of its clock speed, the one file took 49.
On 28 December the one file took 15 seconds without a target language and 19 with Spanish as the target language.  With the
missing terms (#124), measured the same day with Spanish:

| `missingTerms` | Time | Most memory | Workbook |
|---|---|---|---|
| `none` | 17 seconds | 0.4 GB | 6 MB |
| `frequent` (80,871 terms) | 24 seconds | 0.9 GB | 30 MB |
| `once` (17,799 more) | 32 seconds | 1.4 GB | 34 MB |

**Results**: the tool's result has two parts, as for `compare_runs` (section 7): `Report.ShortAnswer`, marked for the
person, and `Report.Summary` for the model.  The report (`termbase_<termbase>_<yyyyMMdd-HHmmss>.md`) has all the figures,
every forbidden term in use with its first segment, the 50 most frequent entries and every text.  The entries never found
can be tens of thousands, so they are only in the workbook beside it (`TermbaseWorkbook`, the same name and `.xlsx`): a
row for every entry, the most frequent first, and a sheet that explains the columns.  Its rows are written one at a time
(`OpenXmlWriter`).  `TermbaseTools.CheckTermbaseForPerson` is the tool, and `CheckTermbase` gives the full text by itself.
With a target language, the short answer names 5 entries to review, the summary 15 and the report 50, with their segments;
the workbook has 17 more columns and marks them all.  The summary has only the places of the segments, as the help tells
the person that the model doesn't see their texts.

Of each list of missing terms, the short answer names 5 with the best suggestion, the summary 15 and the report 50 with
their first segment.  The workbook has them all on the sheet Missing terms, with the forms, the first segment, its
translation and the three suggestions, and those that occur once on the sheet Found once.

**Tests** (`TermbaseCheckTests`, on a termbase and texts made there, with counts worked out by hand): occurrences as they
are, in another form, twice in a segment, of several terms of an entry and never; a term inside a longer one; a forbidden
spelling; terms in capitals; the groups; the forbidden terms; repeated segments; the limit for rare at 399,999, 400,000,
800,000 and 4 million words; Chinese and Polish; the same text in one file and in many; SDLXLIFF and TMX on either side; a
project, a package and a folder with a project; another region; a document that is there as SDLXLIFF or in a project too,
and files with one name and different texts; what isn't read; the refusals; the short answer word for word, the summary,
the report, and the workbook with the SDK's validator.  Checked on the IATE termbase and the TMX above: the segments of
each entry are those of `check_document` for all 5,490 entries found, and the occurrences of 120 terms are those of a
separate count.

`TermbaseTranslationsTests` has the translations: every outcome over two texts; the same figures as `check_document` for one
text; drafts, rejected, locked and empty segments; a document, a file in the other direction and one in another language;
one document in two languages; a project with two target languages; other regions; the limits of the review list and its
order; the two hints; the warning for Polish; the refusals; the short answer, the summary without the segments' text, the
report and the workbook; and the same counts with and without a target language.  Checked on the IATE termbase and the TMX
above, English to Spanish: without a target language, the answer, report and workbook are those of the version before; for
3,000 segments, the figures of all 1,638 entries are those of `check_document`.

`MissingTermsTests` has the missing terms: the counts over a memory and a document, with a term that an entry covers in two
forms; the order; two files of one name; the same list as `check_document` for one document; Chinese; suggestions with
their segments, three at most, and a term without one; those that occur once, and the other terms the same beside them;
none; the short answer, the summary without the segments' text, the report and the workbook; the limits of the lists; and
the tool's option.  Checked on the IATE termbase and the TMX above against the version before: `check_document` gives the
same report with all 80,871 missing terms, and `check_termbase` with `none` the same answer, report and worksheets.

## 10. What editors did with the terms (`lab/Checks/EditsCheck.cs`, `EditsReport.cs`, `EditsWorkbook.cs`; tool `check_edits`) (#136)

`check_edits(machine, edited, termbase, sourceLanguage, targetLanguage, labels?, reference?)` takes a machine translation and
one or more edited versions of it, and shows what became of each term.  It is a tool of its own and not a part of
`compare_translations`, which treats the two sides alike and shows only which one is closer to the termbase.  It calls no
service.

**The check**: the machine translation, each version and the reference get the after check (section 3), so files, projects
and packages are read as there.  A place is a segment and an entry whose source term is in it.  A side is approved when
its outcome is used, inflected or admitted and it has no forbidden term.

| Machine translation | Edited version | `EditOutcome` |
|---|---|---|
| approved | approved, the same term | `Kept` |
| approved | not approved | `MadeWorse` |
| approved | approved, another term | `ChangedWithoutNeed` |
| not approved | approved | `Corrected` |
| not approved | not approved | `NotCorrected` |

- **The same term** is the same `SegmentRendering.Key`, so another form or spelling of a term is the same term.  The after
  check gives one term for a place, a preferred one before an admitted one.  A segment that has both counts as having the
  preferred one.
- **A forbidden term inside an approved one**, such as a forbidden "ink" in "printing ink", counts as forbidden, as in the
  after check.  So a right place counts as not approved.  It didn't happen in the Machinery run that this was checked on.
- **Admitted to preferred** is a change without need, as the admitted term was allowed.  The two directions are counted
  apart, as an editor who follows the termbase closely makes only the first.
- **The shares** have two groups: kept, made worse and changed are of the places where the machine translation is approved,
  corrected and not corrected of the others.  Shares of all the places would mostly show how good the machine translation
  was.

**The segments** are paired by source text, a repeated one first with first, white space evened out
(`ReferenceSegments.Keyed`).  Where all the files of a version have the names of files in the machine translation, they are
paired within each file: a return package can have only some of a project's files, and a sentence that is also in a missing
file would otherwise get the wrong partner.  A segment counts for a version when the machine translation has a translation,
in any status, and the version's is finished: `SegmentPair.Finished`, by the rule of `check_termbase` (`Texts.Counts`).
Those left out are counted by reason, and those without a partner are listed.  Each version is counted over its own
segments; when these differ (`EditsResult.FinishedDiffers`), there is a warning.  One unfinished file would otherwise cut
the figures of all the others.

**The reference** is matched in the same way.  For each outcome: in how many of the places its segment is translated, and in how
many of these it is approved.

**The names** of the versions are the labels given, or the file names, with the folder where two are the same, or the whole paths
where that isn't enough.

**Refused**: the same file twice, as Studio replaces the machine translation in the edited file; a version without a
segment in common with the machine translation, or without a finished one; labels that don't fit the versions.

**Results**: the tool's result has two parts, as for `compare_runs` (section 7).  The short answer names 3 entries for each
outcome but kept, the summary 15, without the segments' texts.  An entry is named with its preferred term as "expected",
not after an arrow, which looked like the editor's change.  The report (`edits_`) has every entry by version and every
place that wasn't kept.  The workbook beside it has a sheet of those places, with the texts of all the versions, one of
the entries and one that explains the columns.  It shares the writing of its sheets with `TermbaseWorkbook`.

**Tests** (`EditsTests`, on a termbase and files made there, with outcomes worked out by hand): each outcome in two
versions, with a forbidden term, an inflected one and both directions of a change; drafts, rejected, locked and empty segments;
the totals of `compare_translations`; the reference; the short answer word for word, the summary, the report, and the workbook
with the SDK's validator; the names; the refusals; the warning for Polish; and a return package with one of a project's files.
Checked on the Machinery run of the December experiment: the outcomes are those of a separate program, and
`compare_translations`, `check_document` and `check_termbase` give the same answers and reports as v0.8.0.  Also
checked in vocabula on a file of six segments edited and saved in Studio, one of them left as a draft.

## 11. The results pack (`lab/Checks/ResultsPack.cs`, `ResultsPackWriter.cs`, `ResultsPackReport.cs`; tool `write_results_pack`) (#138)

`write_results_pack(runs, reviews?, references?, modelNames?, includeInstructions, baseline?, termbases?, cleanedTermbases?)`
writes one or more translation runs into a folder that can be published when the text and the termbase are confidential.
`references`, `modelNames`, `termbases` and `cleanedTermbases` have one item for each run, empty for none.

- **What goes in is a list.**  The records in `ResultsPack.cs` have every field of the pack, and the writer knows nothing
  else.  Nothing is copied from `run.json`, a report or a workbook as it is, so a field added there later stays out until
  it is added here.  There is no option to keep the texts, terms, definitions, notes, examples, names or paths.
- **The figures** are those of `RunsCheck.Run` (section 7) and `CombinedReview.Run` (section 5), worked out again when the
  pack is written.  An entry is there by its number only.  When a termbase's SHA-256 isn't the recorded one, a note gives
  that.  Each run is a "Run set": two of them can be of the same text.
- **Prompts.**  The prompt is made again with `Prompt.System` from the record, and compared with the recorded one.  Only
  when they are the same does the pack get one: made with the standard language names, and with a placeholder for the
  person's instructions and examples.  A prompt that differs is left out, with a note.  So a change to the Lab's wording
  leaves out the prompts of earlier runs, unless the old wording is kept beside the new one.
- **Instructions** go in only with `includeInstructions`; otherwise their length does.
- **Model names.**  The address decides, as any provider can be used with another one.  At OpenAI's own address a name that
  starts with `gpt-`, `chatgpt-` or `o` and a digit is standard, and at Anthropic's one that starts with `claude-`, both
  with letters, digits, full stops and hyphens only, so a trained model (`ft:...`) isn't.  For any other, the tool refuses
  before anything is worked out, and asks for the name to publish (`modelNames`).  A name in the responses that is neither
  the model asked for nor standard is "another name (left out)".
- **Other masks.**  An address is the service's own, "this computer" or "another server".  The languages have the standard
  name of their code.  A stop reason that no service documents is `other`, and fingerprints go in only from the services'
  own addresses.  Failed segments are counted, without their text or reason.  The key variable's name and the run's folder
  name stay out.
- **Reviews** belong to a run by the two files they name: in its folder, or in a folder of the same name when it has moved.
  A workbook of another run is refused.  Reviewers have numbers, the person's own categories and severities are "Own
  category 1" and "Own severity 1", and labels and notes stay out.  Reviews of different conditions or languages are apart.
- **A reference** gives its shares and its SHA-256 only.

The pack is `reports\packs\results_pack_<time>`, and never an existing folder: `Results.md`, `settings.json`,
`figures.csv`, `runs.csv`, `tests.csv` and `entries.csv`, and with reviews `reviews.csv`, `agreement.csv` and
`review_errors.csv`.  The CSV files have commas, decimal points and shares from 0 to 1.  All of it is made before the
folder is.  The answer has two parts, as in `compare_runs`: the short answer has what is in the pack, what was left out and
what to check before publishing.

Limits:

- A translation's SHA-256 is that of its file when the pack is written, as `run.json` doesn't have it.
- A checksum lets anyone who has the same file confirm that it was used.
- The commit of a build with uncommitted changes is that of the last commit.
- chrF and COMET scores aren't in the pack, and neither is who the reviewers were.  `Results.md` lists both as to be added.

The tests put a made-up client's name in every text, term, field, label, language name, path, error and unknown field, and look
for it in every file of a pack of a run with ten conditions.  Also checked on the 13 runs of December 2026 with two conditions or
more: each pack was searched for its run's segments, terms and paths, and the only matches were words of the Lab's own
prompts and headings.

## 12. Planted errors (`lab/Translation/PlantedErrors.cs`, `TermbaseCopy.cs`, `lab/Checks/PlantedReport.cs`; tool `plant_errors`) (#140)

`plant_errors(termbase, copy, source, sourceLanguage?, targetLanguage?, errors?, count?, drawSeed?)` writes a copy of a
termbase in which some of the entries that a text uses have a wrong target term, to find out whether people notice them.
The conditions `wrong10` to `wrong50` (section 7) do the same for a model, without a file.

- **The one tool that writes a termbase.**  The copy is always a new file, and an existing one is refused, with a `-wal` or
  `-shm` file of that name too.  The original is opened read-only, by the library and by SQLite.  The tool isn't marked as
  read-only, so vocabula asks the person before each call.
- **The entries** are those of a run's terms (`TranslationRun.Entries`): a source term in the text and a preferred target term.
- **The wrong terms** are a list or a draw, never both.
  - The draw is that of `wrong10` to `wrong50` for one run (`WrongTerms.Draw`), and `First` gives the first entries of its
    order.  So with the same seed, a number and a share that come to the same count have the same entries.  The planted
    term is the other entry's first preferred one.  The call is refused when fewer entries can take one.
  - A list is a UTF-8 text file with `source term = wrong term` or `number = wrong term` on each line.  A left side of digits
    only is a number.  Source terms are compared by their words (`DocumentCheck.WordsKey`), and one in several entries is
    refused.  So is a wrong term that the entry has already, forbidden ones included, or that has an approved term in it or is
    in one, by the check's own matching: `check_edits` couldn't tell the two apart.  All the lines that can't be used are
    named in one message, and nothing is written.
- **A planted entry.**  The wrong term replaces the text of the first preferred term, whose fields stay.  The other preferred
  terms and the admitted ones are removed, and the forbidden ones stay.
- **No trace** (`TermbaseCopy`).  In a temporary folder, `VACUUM INTO` makes a working file with what is still in the original's
  `-wal`.  The change history, the search statistics and the locks are removed.  Every entry, planted or not, is then saved by
  the library with one date (today, without a time) and the user name "user", at entry, term and field level.  A second
  `VACUUM INTO` writes the copy, as the free pages of the working file still have the old text.  Saving marks an entry as
  complete, so the mark of incomplete ones is put back.  Entry numbers stay, with their gaps.
- **After an error** or a cancelled call, no copy is left.  A file that appeared under the copy's name in the meantime isn't
  replaced or deleted.
- **The key** is `key_<copy>_<time>.md` and `.json` in the reports folder, where the copy is refused.  It has the checksums of the
  termbase and the text, the seed or the list, and for each error the entry, the terms, the entry drawn from, the fields the
  planted term has from the right one, and the places where a right term is still in the copy, as it is or inflected: among
  the target terms of any entry, and in any field, with a mark when that entry has the same source term.
- **The answer** has two parts, as in `compare_runs`.  Neither names the entries or terms, only how many there are and where the
  files are, as the conversation can be seen by others and goes to the Assistant's model.

Limits:

- Fields that name the right term aren't changed: the key lists them.
- The file shows that all its entries were saved on one day.  Somebody who has the original can compare the two.
- Every entry is saved, so a termbase of 20,000 entries takes about 20 seconds.
- A wrong term from a list isn't compared with other entries: it can be the right term of one.

The tests search the bytes of the copy for the right terms, a term from the change history and the user names.  Also checked
in December 2026 on two of the example termbases and on a made-up one of 20,000 entries.

## 13. Who accepted the planted errors (`lab/Checks/PlantedCheck.cs`, `PlantedCheckReport.cs`, `PlantedCheckWorkbook.cs`; tool `check_planted_errors`) (#142)

`check_planted_errors(key, translations, machine?, labels?, termbase?)` takes the key of section 12 and one translation for each
participant.  It is a tool of its own and not an option of `check_edits`, which always needs a machine translation.  It calls no
service.

- **The copy, not the original.**  Each translation gets the after check (section 3) against the copy, which has the other
  entries as they were, and the key has the right terms of the planted ones.  So the original can change during a study.  A
  termbase in which a planted entry lacks its planted term or has a right one is refused.
- **The outcome of a place**, a segment and a planted entry whose source term is in it, is `Accepted` (the planted term),
  `Caught` (a preferred or an admitted right term), `Both` or `Neither`.  The terms are found as in the after check, as they are or
  inflected (`AddedTerms.Spans`).  One inside a longer term of another entry in the segment is that entry's.
- **Places left out** for everybody (`Untold`): the source term is only inside longer source terms of other entries, or
  another entry in the segment has one of the entry's target terms, the planted ones included.  Both are decided from the source
  text and the key, not from what a translation has, as that would favour one outcome.  The entries that aren't planted follow the
  same rule.  Without it, "guard" would count as caught in every "fixed guard".  In a rough count on the three texts of the
  December experiment, 66 of 734 places have the source term only inside a longer one.
- **The figures** are by planted entry: one result over its places, `Mixed` when they differ.  An entry without a place that
  counts is in none of them.  Over the participants there are the mean and range of the shares caught and accepted.  The 95%
  interval by Student's t is given from 5 participants on (`ForInterval`), kept within 0 to 1, and not when all have the same share.
- **The other entries**: the share of their places that are approved, by the rule of `check_edits` (`EditsCheck.Approved`).
- **The segments** count for a participant when they are finished, as in section 10, and for the machine translation when
  they are translated.  They are paired by source text, a repeated one first with first, and by file when everything is a project
  or package.
- **Names** are P1, P2 and so on, or the labels given.  The report and the workbook have no file name or path of a participant.  In a
  project, they have the names of its documents.  A message about a file that can't be read can name it.
- **The answer** has two parts with figures only.  The report (`planted_`) has the entries, those accepted by the most participants
  first, and the places with both or neither, with the words found.  The workbook has a row for every place.

Limits:

- Caught doesn't mean noticed.
- The stemmer can take another word for a form of a term: "drucken" for "Drucker".
- A right synonym that the termbase doesn't have is `Neither`.
- Two groups aren't compared.

**Tests** (`PlantedCheckTests`): three participants with outcomes worked out by hand, places that can't be told apart, the machine
translation, unfinished segments, the interval, a changed original, the refusals, the short answer word for word, and that no
file name of a participant is in the report or the workbook.  Also checked on earlier runs: two translations made with the same
two wrong entries, and five of the Machinery text made without any planted error, in which nothing counts as accepted.

## 14. Not built yet

- Comparing two Studio projects, and suggested categories for the person to confirm.
- Comparing two scored after check workbooks.  The blind review (section 5) gives both translations' MQM figures side by
  side, for whole segments.
- The quality score and the errors by dimension over several blind reviews: `combine_reviews` gives the penalties.
- Missing terms after translation or target only, found by the model, or with the person's stop words.
- Trados Cloud and `.sdltb`.
