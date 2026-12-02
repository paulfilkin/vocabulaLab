# vocabulaLab - technical design

## 1. Purpose

A private MCP server for terminology research on vocabula's termbases.  The research stays out of vocabula's public
repository; vocabula reaches it as it reaches any other MCP server (vocabula TDD 12.9).  The server does the measuring
itself and deterministically; the AI model only calls it and talks about the results.

## 2. The server (`lab/Program.cs`)

- A .NET 10 console program (x64) with the official MCP C# SDK (`ModelContextProtocol`) in a
  `Microsoft.Extensions.Hosting` host: the stdio transport, the tools found in the assembly
  (`[McpServerToolType]`), server name `vocabulaLab`.  It agrees the protocol version with the client (vocabula's is
  2025-06-18).
- Logging only to standard error: standard output carries MCP.
- `Vocabula.Terminology` by project reference to the vocabula checkout beside this one.

## 3. Document check (`lab/Checks/DocumentCheck.cs`, `Report.cs`; tool `check_document`)

Modes: `before` (a document prepared for translation) is built; `after` (a translated document, its segment pairs)
and `target_only` (the translation alone) are refused as not built yet.

**Before translation.**

- **Inputs**: the document's and the termbase's paths (`.ttb` only, opened read-only), the source language and
  optionally the target language, each by index name, locale or language code (`Language`: exact name or locale
  first, then the same culture, or a neutral code's language, when only one index has it; otherwise a sentence naming
  the termbase's languages).
- **Segments**: vocabula's extraction readers by `SourceFiles.KindOf`: `DocumentReader` (`.docx`, `.xlsx`, `.pptx`,
  `.txt`, HTML, XML), `SdlxliffReader`, `TmxReader` (the source language's text, by culture name, then by language).
  Empty segments are left out.  Studio projects and Trados Cloud aren't read yet.
- **Matching**: vocabula's `TranslationCheck.Contains`: folded as searching folds (case, widths, dashes, accents
  counting), whole words (anywhere in scripts without spaces), and with the source language's Snowball stemmer for
  inflected forms.  Each segment is folded and its words stemmed once, into an index from word (stem) to segments; a
  term is tried only in segments holding all its words (every segment for an unspaced script).  A segment counts once
  per term: as it is when it has the term's words in order, whatever separates them (a space or a hyphen: `Contains`
  with a stemmer that leaves words as they are), otherwise inflected.  An unspaced script is searched as it is.
- **Spellings**: an entry's source terms with the same words after folding (MistJet and Mistjet, photo printer and
  photo-printer) are one term, searched once and reported with all its spellings (`TermHit.Spellings`).
- **Per entry** used: each source term found with its segments (exact, inflected), the segments any of its terms is in,
  and with a target language its preferred terms as the translation check takes them (`TranslationCheck.Item`: by the
  status field's meaning; without a status field the first target term), or a note: no target term, or none marked
  preferred.
- **Readiness**: `TtbTermbase.CheckReadiness(among)` on the entries used only; none when no entry is used.
- **Result**: segments read, segments with at least one term (coverage), entries in the termbase, entries used (most
  segments first), the readiness report.

**Report** (`Report`): `Summary` (the tool's answer: the headline figures, the 15 most used entries, the report's path),
`Markdown` (every entry in a table, the readiness findings in sentences: `Describe`), `Write` (to
`%LOCALAPPDATA%\vocabulaLab\reports\<document>_<yyyyMMdd-HHmmss>.md`, UTF-8 without a byte order mark).

**Errors**: `CheckException` (no file, not a `.ttb`, unknown language, a file kind not read, a mode not built) and
the library's `SourceException` and `TermbaseException` become `McpException` with a sentence, so the client shows it
as the tool's error.

**Tests** (`DocumentCheckTests`): entries found as they are and inflected, synonyms in one entry, segment and entry
counts and order; spellings that differ in case or separator as one term; the region finding with the language's own
code; preferred targets and the no-target note; readiness on the entries used only, and none without
them; languages by name, locale and code, and an unknown one; refusals; TMX; the report file; the tool's summary and
its errors.

## 4. Not built yet

- `after` and `target_only` modes, and an Excel report with category and severity columns for review.
- Terms the document has that the termbase lacks (vocabula's extraction candidates).
- `compare_translations` and `summarise_review`.
- Studio projects, Trados Cloud and `.sdltb`.
