using System.Globalization;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>What a segment's target did with an entry whose source term is in its source.</summary>
public enum TermOutcome
{
    /// <summary>A preferred term's words are there in order, whatever separates them.</summary>
    Used,
    /// <summary>A preferred term is there only in another form (the target language's stemmer).</summary>
    Inflected,
    /// <summary>An admitted term is there, and no preferred one.</summary>
    Admitted,
    /// <summary>None of the entry's preferred or admitted terms is there.</summary>
    NotUsed,
}

/// <summary>
/// One segment and one entry whose source term is in it: where the segment is, its texts, the entry's source term
/// found, the preferred terms expected, the outcome, the target term found (null for none), the deprecated or
/// superseded terms found, the segment's place in <see cref="AfterCheckResult.Pairs"/>, its file, and what the entry
/// was rendered by there.
/// </summary>
public sealed record AfterFinding(string Location, string Source, string Target, int Entry, string SourceTerm,
    IReadOnlyList<string> Expected, TermOutcome Outcome, string? Found, IReadOnlyList<string> Forbidden, int Segment, string File,
    SegmentRendering Rendering);

/// <summary>A segment pair as read: where it is, its source, whether it has target text, its file and its target text.</summary>
public sealed record SegmentPair(string Location, string Source, bool Translated, string File, string? Target = null)
{
    /// <summary>Translated, and neither a draft nor rejected in Studio unless it is locked (<see cref="Texts.Counts"/>).  Only <see cref="EditsCheck"/> asks.</summary>
    public bool Finished { get; init; }
}

/// <summary>A file's figures after translation: its segments, the untranslated ones, those with a term, the outcomes and the segments with a forbidden term.</summary>
public sealed record AfterFile(string File, int Segments, int Untranslated, int WithTerms, int Used, int Inflected, int Admitted, int NotUsed, int Forbidden);

/// <summary>
/// An entry whose source terms the translated segments use: its source terms found, its preferred target terms, the
/// segments, the outcome counts, the segments with a forbidden term and how it was rendered over the segments.  An
/// entry that can't be checked has <see cref="Unchecked"/> (why), no outcomes and no renderings.
/// </summary>
public sealed record AfterEntry(int Entry, IReadOnlyList<string> SourceTerms, IReadOnlyList<string> Preferred, int Segments,
    int Used, int Inflected, int Admitted, int NotUsed, int ForbiddenSegments, EntryConsistency? Consistency, string? Unchecked)
{
    /// <summary>Its admitted target terms, and its deprecated or superseded ones.</summary>
    public IReadOnlyList<string> AdmittedTerms { get; init; } = [];
    public IReadOnlyList<string> DeprecatedTerms { get; init; } = [];

    /// <summary>The preferred and admitted terms it was rendered by.</summary>
    public IReadOnlyList<Rendering> Renderings => Consistency?.Renderings.Where(r => r.Approved).ToList() ?? [];

    /// <summary>In two or more segments, with two approved terms or with one in some segments and none in others.</summary>
    public bool Mixed => Consistency is { Mixed: true };
}

/// <summary>
/// A translated document checked against a termbase.  <see cref="Findings"/> holds every segment and entry,
/// <see cref="Pairs"/> every segment pair read, translated or not.
/// </summary>
public sealed record AfterCheckResult(
    string Document,
    string Termbase,
    string SourceLanguage,
    string TargetLanguage,
    int SegmentsRead,
    int Untranslated,
    int SegmentsWithTerms,
    int EntriesInTermbase,
    IReadOnlyList<AfterEntry> Entries,
    IReadOnlyList<AfterFinding> Findings,
    ReadinessReport? Readiness,
    IReadOnlyList<SegmentPair> Pairs,
    ProjectInput? Project = null)
{
    /// <summary>Each file's figures, in the order read.</summary>
    public IReadOnlyList<AfterFile> Files => Pairs.Select(p => p.File).Distinct(StringComparer.Ordinal).Select(file =>
    {
        var pairs = Pairs.Where(p => p.File == file).ToList();
        var found = Findings.Where(f => f.File == file).ToList();
        return new AfterFile(file, pairs.Count, pairs.Count(p => !p.Translated), found.Select(f => f.Segment).Distinct().Count(),
            found.Count(f => f.Outcome == TermOutcome.Used), found.Count(f => f.Outcome == TermOutcome.Inflected),
            found.Count(f => f.Outcome == TermOutcome.Admitted), found.Count(f => f.Outcome == TermOutcome.NotUsed),
            found.Where(f => f.Forbidden.Count > 0).Select(f => f.Segment).Distinct().Count());
    }).ToList();

    /// <summary>The segments with target text.</summary>
    public int Translated => SegmentsRead - Untranslated;

    /// <summary>The share of translated segments with at least one of the termbase's source terms, 0 to 1.</summary>
    public double Coverage => Translated == 0 ? 0 : (double)SegmentsWithTerms / Translated;

    public int Count(TermOutcome outcome) => Findings.Count(f => f.Outcome == outcome);

    /// <summary>Where the input's locales differ by region from the termbase's, the line saying so (<see cref="Inputs.Regions"/>).</summary>
    public string? Regions { get; init; }

    /// <summary>The warnings for a language whose inflected terms can't be recognised (<see cref="WordForms"/>); empty when there are none.</summary>
    public IReadOnlyList<string> FormWarnings { get; init; } = [];

    /// <summary>The source language's culture.</summary>
    public CultureInfo SourceCulture { get; init; } = CultureInfo.InvariantCulture;

    /// <summary>The culture the target terms were found with.</summary>
    public CultureInfo TargetCulture { get; init; } = CultureInfo.InvariantCulture;

    /// <summary>The preferred terms the targets have where the source doesn't (<see cref="AddedTerms"/>), worked out when a comparison asks for them.</summary>
    public IReadOnlyList<AddedPlace> Added => AddedWhenAsked.Value;

    internal Lazy<List<AddedPlace>> AddedWhenAsked { get; init; } = new([]);
}

/// <summary>
/// Checks a translated document's segment pairs (.sdlxliff, .tmx) against a termbase.  The source side is matched as
/// before translation (<see cref="DocumentCheck"/>); in each segment's target, each entry found is Used, Inflected,
/// Admitted or Not used, in that order, by the target terms vocabula's translation check takes from the status field
/// (<see cref="TranslationCheck.Item"/>), with the deprecated and superseded terms found alongside.
/// </summary>
public static class AfterCheck
{
    public static AfterCheckResult Run(string documentPath, string termbasePath, string? sourceLanguage, string? targetLanguage,
        CancellationToken cancel = default)
    {
        DocumentCheck.MustExist(documentPath, termbasePath);
        var kind = SourceFiles.KindOf(documentPath);
        if (kind is not (SourceKind.Sdlxliff or SourceKind.Tmx) && !Inputs.IsProject(documentPath))
            throw new CheckException($"The after mode reads translated segment pairs: give an .sdlxliff or .tmx file or a Studio project (.sdlproj, .sdlppx, .sdlrpx), not {Path.GetFileName(documentPath)}.");
        // A Studio project or an SDLXLIFF file names its languages, so either can be left out for one.
        var sourceAsked = Inputs.SourceOf(documentPath, sourceLanguage,
            "The after mode needs the source language: its name in the termbase (English), its locale (EN-GB) or a language code (en).");
        var targetAsked = Inputs.TargetOf(documentPath, targetLanguage,
            "The after mode needs the target language: its name in the termbase (German), its locale (DE-DE) or a language code (de).")!;

        using var termbase = TtbTermbase.Open(termbasePath, readOnly: true);
        var source = DocumentCheck.Language(termbase, sourceAsked);
        var target = DocumentCheck.Language(termbase, targetAsked);
        var sourceCulture = DocumentCheck.CultureOf(source.Locale) ?? CultureInfo.InvariantCulture;
        var targetCulture = DocumentCheck.CultureOf(target.Locale) ?? CultureInfo.InvariantCulture;
        var sourceStemmer = Stemmers.For(sourceCulture);
        var targetStemmer = Stemmers.For(targetCulture);

        List<SourceSegment> read;
        ProjectInput? project = null;
        string? regions;
        if (Inputs.IsProject(documentPath))
        {
            (read, project) = Inputs.Project(documentPath, sourceCulture, DocumentCheck.Wanted(targetAsked, target), needTarget: true);
            regions = Inputs.Regions(project.SourceLanguage, project.Language, source, target);
        }
        else if (kind == SourceKind.Sdlxliff)
        {
            var (fileSource, fileTarget) = SdlxliffReader.Languages(documentPath);
            if (!Matches(fileSource, sourceCulture) || fileTarget is null || !Matches(fileTarget, targetCulture))
                throw new CheckException($"{Path.GetFileName(documentPath)} is {fileSource} to {fileTarget ?? "no target language"}, not {source.Locale} to {target.Locale}.  Give the languages the file has.");
            read = SdlxliffReader.Read(documentPath).ToList();
            regions = Inputs.Regions(fileSource, fileTarget, source, target);
        }
        else
        {
            var tmxSource = DocumentCheck.TmxLanguage(documentPath, DocumentCheck.Wanted(sourceAsked, source));
            var tmxTarget = DocumentCheck.TmxLanguage(documentPath, DocumentCheck.Wanted(targetAsked, target));
            read = TmxReader.Read(documentPath, tmxSource, tmxTarget).ToList();
            regions = Inputs.Regions(tmxSource, tmxTarget, source, target);
        }

        var pairs = read.Where(s => s.Source.Length > 0).ToList();
        var translated = pairs.Where(s => !string.IsNullOrWhiteSpace(s.Target)).ToList();
        var pairOf = pairs.Select((s, i) => (s, i)).Where(x => !string.IsNullOrWhiteSpace(x.s.Target)).Select(x => x.i).ToList();
        if (translated.Count == 0)
            throw new CheckException($"{Path.GetFileName(documentPath)} has no target text.  The after mode checks a translation: give a translated file, or use mode before.");

        var sources = translated.Select(s => s.Source).ToList();
        var postings = DocumentCheck.Index(sources, sourceCulture, sourceStemmer);
        var status = termbase.Definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == DataCategories.AdministrativeStatus)?.Name;

        var entries = new List<AfterEntry>();
        var findings = new List<(int Segment, AfterFinding Finding)>();
        var covered = new HashSet<int>();
        var checkable = new List<AddedTerms.Checkable>();
        var ids = termbase.EntryIds();
        foreach (var id in ids)
        {
            cancel.ThrowIfCancellationRequested();
            if (termbase.GetEntry(id) is not { } entry) continue;
            var terms = entry.Language(source.Name)?.Terms.Select(t => t.Text.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (terms is null || terms.Count == 0) continue;

            // The segments each of the entry's source terms is in; a segment's first term found names it.
            var termIn = new SortedDictionary<int, string>();
            var found = new List<string>();
            foreach (var spellings in DocumentCheck.Spellings(terms, sourceCulture))
            {
                var places = DocumentCheck.Places(spellings, sources, postings, sourceCulture, sourceStemmer);
                if (places.Count == 0) continue;
                found.Add(spellings[0]);
                foreach (var p in places) termIn.TryAdd(p.Segment, p.Spelling);
            }
            var item = TranslationCheck.Item(entry, source.Name, target.Name, status, null);
            // Also an entry whose source term is in no segment: a target can have its term all the same.
            if (item is not null) checkable.Add(new AddedTerms.Checkable(item, terms, termIn.Keys.ToHashSet()));
            if (termIn.Count == 0) continue;
            covered.UnionWith(termIn.Keys);

            if (item is null)
            {
                var (_, note) = DocumentCheck.Targets(entry, source.Name, target.Name, status);
                entries.Add(new AfterEntry(id, found, [], termIn.Count, 0, 0, 0, 0, 0, null, note ?? "no preferred target term"));
                continue;
            }

            var renderings = new List<SegmentRendering>();
            var forbiddenSegments = 0;
            var outcomes = new int[4];
            foreach (var (i, sourceTerm) in termIn)
            {
                var text = translated[i].Target!;
                var (outcome, term) = Judge(item, text, targetCulture, targetStemmer);
                var forbidden = item.Forbidden.Where(f => Has(text, f, targetCulture, targetStemmer)).ToList();
                outcomes[(int)outcome]++;
                if (forbidden.Count > 0) forbiddenSegments++;
                var rendering = SegmentRendering.Of(term, forbidden, targetCulture);
                renderings.Add(rendering);
                findings.Add((i, new AfterFinding(translated[i].Location, translated[i].Source, text, id, sourceTerm, item.Preferred, outcome, term, forbidden, pairOf[i], translated[i].Document, rendering)));
            }
            entries.Add(new AfterEntry(id, found, item.Preferred, termIn.Count, outcomes[0], outcomes[1], outcomes[2], outcomes[3], forbiddenSegments,
                EntryConsistency.Of(id, renderings), null) { AdmittedTerms = item.Admitted, DeprecatedTerms = item.Forbidden });
        }

        var readiness = entries.Count == 0 ? null : termbase.CheckReadiness(entries.Select(e => e.Entry).ToHashSet(), cancel: cancel);
        return new AfterCheckResult(documentPath, termbasePath, DocumentCheck.Name(source), DocumentCheck.Name(target), pairs.Count,
            pairs.Count - translated.Count, covered.Count, ids.Count,
            entries.OrderByDescending(e => e.Segments).ThenBy(e => e.Entry).ToList(),
            findings.OrderBy(f => f.Segment).ThenBy(f => f.Finding.Entry).Select(f => f.Finding).ToList(), readiness,
            pairs.Select(s => new SegmentPair(s.Location, s.Source, !string.IsNullOrWhiteSpace(s.Target), s.Document, s.Target) { Finished = Texts.Counts(s) }).ToList(), project)
        {
            Regions = regions, SourceCulture = sourceCulture, TargetCulture = targetCulture,
            FormWarnings = WordForms.Of(WordForms.InSource(source), WordForms.InTarget(target)),
            AddedWhenAsked = new(() => AddedTerms.Find(checkable, translated.Select((s, i) => (pairOf[i], s.Source, s.Target!)).ToList(),
                sourceCulture, sourceStemmer, targetCulture, targetStemmer, cancel)),
        };
    }

    /// <summary>The outcome in one target text, and the target term found: preferred as it is, preferred inflected, admitted.</summary>
    internal static (TermOutcome, string?) Judge(TranslationTestItem item, string text, CultureInfo culture, Stemmer? stemmer)
    {
        foreach (var p in item.Preferred)
            if (TranslationCheck.Contains(text, p, culture, DocumentCheck.AsItIs(p, culture)) is not null) return (TermOutcome.Used, p);
        if (stemmer is not null)
            foreach (var p in item.Preferred)
                if (TranslationCheck.Contains(text, p, culture, stemmer) is not null) return (TermOutcome.Inflected, p);
        foreach (var a in item.Admitted)
            if (Has(text, a, culture, stemmer)) return (TermOutcome.Admitted, a);
        return (TermOutcome.NotUsed, null);
    }

    /// <summary>A term in a text as it is or, with a stemmer, inflected.</summary>
    internal static bool Has(string text, string term, CultureInfo culture, Stemmer? stemmer) =>
        TranslationCheck.Contains(text, term, culture, DocumentCheck.AsItIs(term, culture)) is not null
        || (stemmer is not null && TranslationCheck.Contains(text, term, culture, stemmer) is not null);

    /// <summary>A file's language code against the termbase's: the same language, whatever the region (en-GB and EN-US), in the same script.</summary>
    internal static bool Matches(string code, CultureInfo culture) =>
        DocumentCheck.CultureOf(code) is { } c && DocumentCheck.SameLanguage(c, culture);

    /// <summary>A file's language code against a culture: the same culture, region included.</summary>
    internal static bool SameCulture(string code, CultureInfo culture) =>
        DocumentCheck.CultureOf(code) is { } c && string.Equals(c.Name, culture.Name, StringComparison.OrdinalIgnoreCase);
}
