using System.Globalization;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>A target term's status, as vocabula's translation check reads it.</summary>
public enum TermStatus
{
    Preferred,
    /// <summary>Admitted, or no status.</summary>
    Admitted,
    /// <summary>Deprecated or superseded.</summary>
    Forbidden,
}

/// <summary>One of an entry's terms found in the translation, with its spellings found there, its status and its segments.</summary>
public sealed record TargetTermHit(string Term, IReadOnlyList<string> Spellings, TermStatus Status, int Segments, int Exact, int Inflected);

/// <summary>An entry whose terms the translation uses: the terms found and the segments any of them is in.</summary>
public sealed record TargetEntry(int Entry, IReadOnlyList<TargetTermHit> Terms, int Segments)
{
    /// <summary>Found with more than one of its terms.</summary>
    public bool Inconsistent => Terms.Count > 1;

    /// <summary>The segments with one of its forbidden terms.</summary>
    public int ForbiddenSegments { get; init; }
}

/// <summary>A forbidden term found: where, the segment's text, the entry, the term and the file.</summary>
public sealed record ForbiddenFinding(string Location, string Text, int Entry, string Term, string File);

/// <summary>
/// A file's figures in a target-only check: its segments with text, those without (left out), those with a term, the
/// segments counted for terms of each status (summed over the terms found) and the segments with a forbidden term.
/// </summary>
public sealed record TargetFile(string File, int Segments, int Untranslated, int WithTerms, int Preferred, int Admitted, int Forbidden, int ForbiddenSegments);

/// <summary>A translation checked against a termbase without its source.</summary>
public sealed record TargetOnlyResult(
    string Document,
    string Termbase,
    string Language,
    int SegmentsRead,
    int Untranslated,
    int SegmentsWithTerms,
    int EntriesInTermbase,
    IReadOnlyList<TargetEntry> Entries,
    IReadOnlyList<ForbiddenFinding> Forbidden,
    ReadinessReport? Readiness,
    ProjectInput? Project = null,
    IReadOnlyList<TargetFile>? Files = null)
{
    /// <summary>The share of segments with at least one of the termbase's terms, 0 to 1.</summary>
    public double Coverage => SegmentsRead == 0 ? 0 : (double)SegmentsWithTerms / SegmentsRead;

    /// <summary>The segments counted for the terms of a status, summed over the terms found.</summary>
    public int Count(TermStatus status) => Entries.SelectMany(e => e.Terms).Where(t => t.Status == status).Sum(t => t.Segments);

    /// <summary>Where the input's locale differs by region from the termbase's, the line saying so (<see cref="Inputs.Regions"/>).</summary>
    public string? Regions { get; init; }

    /// <summary>The warning for a language whose inflected terms can't be recognised (<see cref="WordForms"/>); empty when there is none.</summary>
    public IReadOnlyList<string> FormWarnings { get; init; } = [];
}

/// <summary>
/// Checks a translation without its source: which of the termbase's terms in the document's language it uses, by their
/// status (preferred, admitted, forbidden), found as before translation (<see cref="DocumentCheck"/>) with that
/// language's stemmer.  Without the source, a term the translation should have used and didn't can't be counted.
/// </summary>
public static class TargetOnlyCheck
{
    public static TargetOnlyResult Run(string documentPath, string termbasePath, string? targetLanguage, CancellationToken cancel = default)
    {
        DocumentCheck.MustExist(documentPath, termbasePath);
        // A Studio project or an SDLXLIFF file names its target language, so it can be left out for one.
        var targetAsked = Inputs.TargetOf(documentPath, targetLanguage,
            "The target_only mode needs the translation's language as the target language: its name in the termbase (German), its locale (DE-DE) or a language code (de).")!;

        using var termbase = TtbTermbase.Open(termbasePath, readOnly: true);
        var target = DocumentCheck.Language(termbase, targetAsked);
        var culture = DocumentCheck.CultureOf(target.Locale) ?? CultureInfo.InvariantCulture;
        var stemmer = Stemmers.For(culture);

        var (all, project, fileLanguage) = Segments(documentPath, DocumentCheck.Wanted(targetAsked, target), target.Locale);
        var segments = all.Where(s => s.Text is not null).Select(s => (s.Location, Text: s.Text!, s.File)).ToList();
        var untranslated = all.Count - segments.Count;
        var texts = segments.Select(s => s.Text).ToList();
        var byStatus = new int[segments.Count, 3];
        var postings = DocumentCheck.Index(texts, culture, stemmer);
        var status = termbase.Definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == DataCategories.AdministrativeStatus)?.Name;

        var entries = new List<TargetEntry>();
        var forbidden = new List<(int Segment, ForbiddenFinding Finding)>();
        var covered = new HashSet<int>();
        var ids = termbase.EntryIds();
        foreach (var id in ids)
        {
            cancel.ThrowIfCancellationRequested();
            if (termbase.GetEntry(id) is not { } entry) continue;
            var statuses = Statuses(entry, target.Name, status);
            if (statuses.Count == 0) continue;

            var statusOf = statuses.ToDictionary(s => s.Term, s => s.Status, StringComparer.Ordinal);
            var hits = new List<TargetTermHit>();
            var inEntry = new HashSet<int>();
            var forbiddenIn = new HashSet<int>();
            foreach (var spellings in DocumentCheck.Spellings(statuses.Select(s => s.Term).ToList(), culture))
            {
                // Spellings of one term with different statuses: at each place, of those found there, forbidden wins, then
                // preferred.  One in capitals isn't found where the others are, so Aids isn't forbidden because AIDS is.
                var places = spellings.SelectMany(s => DocumentCheck.Places([s], texts, postings, culture, stemmer)).GroupBy(p => p.Segment)
                    .Select(g => (Segment: g.Key, Found: g.ToList(), Status: Strongest([.. g.Select(p => statusOf[p.Spelling])]))).ToList();
                foreach (var same in places.GroupBy(p => p.Status).OrderBy(g => g.Min(p => p.Segment)))
                {
                    var found = spellings.Where(s => same.Any(p => p.Found.Any(f => f.Spelling == s))).ToList();
                    // Named by the first spelling with the status, as another one can be there too.
                    var term = found.First(s => statusOf[s] == same.Key);
                    var exact = same.Count(p => p.Found.Any(f => f.AsItIs));
                    hits.Add(new TargetTermHit(term, found, same.Key, same.Count(), exact, same.Count() - exact));
                    foreach (var i in same.Select(p => p.Segment))
                    {
                        inEntry.Add(i);
                        byStatus[i, (int)same.Key]++;
                        if (same.Key != TermStatus.Forbidden) continue;
                        forbiddenIn.Add(i);
                        forbidden.Add((i, new ForbiddenFinding(segments[i].Location, segments[i].Text, id, term, segments[i].File)));
                    }
                }
            }
            if (hits.Count == 0) continue;
            covered.UnionWith(inEntry);
            entries.Add(new TargetEntry(id, hits, inEntry.Count) { ForbiddenSegments = forbiddenIn.Count });
        }

        var readiness = entries.Count == 0 ? null : termbase.CheckReadiness(entries.Select(e => e.Entry).ToHashSet(), cancel: cancel);
        var forbiddenSegments = forbidden.Select(f => f.Segment).ToHashSet();
        var files = all.Select(s => s.File).Distinct(StringComparer.Ordinal).Select(file =>
        {
            var at = Enumerable.Range(0, segments.Count).Where(i => segments[i].File == file).ToList();
            int Sum(TermStatus s) => at.Sum(i => byStatus[i, (int)s]);
            return new TargetFile(file, at.Count, all.Count(s => s.File == file && s.Text is null), at.Count(covered.Contains),
                Sum(TermStatus.Preferred), Sum(TermStatus.Admitted), Sum(TermStatus.Forbidden), at.Count(forbiddenSegments.Contains));
        }).ToList();
        return new TargetOnlyResult(documentPath, termbasePath, DocumentCheck.Name(target), segments.Count, untranslated, covered.Count, ids.Count,
            entries.OrderByDescending(e => e.Segments).ThenBy(e => e.Entry).ToList(),
            forbidden.OrderBy(f => f.Segment).ThenBy(f => f.Finding.Entry).Select(f => f.Finding).ToList(), readiness, project, files)
        { Regions = Inputs.Regions(null, fileLanguage, null, target), FormWarnings = WordForms.Of(WordForms.Alone(target)) };
    }

    /// <summary>The status that counts where spellings with different ones are at one place: forbidden, then preferred.</summary>
    private static TermStatus Strongest(IReadOnlyList<TermStatus> found) => found.Contains(TermStatus.Forbidden) ? TermStatus.Forbidden
        : found.Contains(TermStatus.Preferred) ? TermStatus.Preferred : TermStatus.Admitted;

    /// <summary>
    /// An entry's terms in a language with their status, as vocabula's translation check reads them
    /// (<see cref="TranslationCheck.Item"/>): by the status field's meaning, a term without one admitted; without a
    /// status field, or with no term's status set, the first term preferred and the rest admitted.
    /// </summary>
    internal static List<(string Term, TermStatus Status)> Statuses(Entry entry, string language, string? statusField)
    {
        var terms = entry.Language(language)?.Terms.Where(t => t.Text.Trim().Length > 0).ToList() ?? [];
        string? Meaning(TermGroup t) => statusField is null ? null
            : t.Fields.FirstOrDefault(f => f.Type == statusField)?.Value.Trim() is { Length: > 0 } v ? DataCategories.ToPicklist(DataCategories.AdministrativeStatus, v) : null;
        var meanings = terms.Select(Meaning).ToList();
        var result = new List<(string, TermStatus)>();
        var anySet = meanings.Any(m => m is not null);
        for (var i = 0; i < terms.Count; i++)
        {
            var text = terms[i].Text.Trim();
            if (result.Any(r => r.Item1 == text)) continue;
            var s = !anySet ? (i == 0 ? TermStatus.Preferred : TermStatus.Admitted)
                : meanings[i] switch
                {
                    "preferredTerm-admn-sts" => TermStatus.Preferred,
                    "deprecatedTerm-admn-sts" or "supersededTerm-admn-sts" => TermStatus.Forbidden,
                    _ => TermStatus.Admitted,
                };
            result.Add((text, s));
        }
        return result;
    }

    /// <summary>
    /// The translation's segments, each with its text in the language, or null for a bilingual segment without a
    /// translation (counted and left out); the file each is in; the project, for a Studio project; and the input's
    /// own locale for the language, where it names one.
    /// </summary>
    private static (List<(string Location, string? Text, string File)>, ProjectInput?, string?) Segments(string path, CultureInfo culture, string locale)
    {
        if (Inputs.IsProject(path))
        {
            var (read, project) = Inputs.Project(path, null, culture, needTarget: true);
            return (Translated(read, path), project, project.Language);
        }
        switch (SourceFiles.KindOf(path))
        {
            case SourceKind.Document:
                return (DocumentReader.Read(path).Where(s => s.Source.Length > 0).Select(s => (s.Location, (string?)s.Source, s.Document)).ToList(), null, null);
            case SourceKind.Tmx:
                var tmx = DocumentCheck.TmxLanguage(path, culture);
                return (TmxReader.Read(path, tmx, null).Where(s => s.Source.Length > 0).Select(s => (s.Location, (string?)s.Source, s.Document)).ToList(), null, tmx);
            case SourceKind.Sdlxliff:
                var (fileSource, fileTarget) = SdlxliffReader.Languages(path);
                if (fileTarget is null || !AfterCheck.Matches(fileTarget, culture))
                    throw new CheckException($"{Path.GetFileName(path)} is {fileSource} to {fileTarget ?? "no target language"}, not into {locale}.  Give the language the file is translated into.");
                return (Translated(SdlxliffReader.Read(path), path), null, fileTarget);
            default:
                throw new CheckException($"{Path.GetFileName(path)} isn't a document that can be read: .docx, .xlsx, .pptx, .txt, HTML, XML, .sdlxliff, .tmx, or a Studio project (.sdlproj, .sdlppx, .sdlrpx).");
        }
    }

    /// <summary>Bilingual segments as their targets, null where untranslated; refuses when none is translated.</summary>
    private static List<(string Location, string? Text, string File)> Translated(IEnumerable<SourceSegment> read, string path)
    {
        var all = read.Where(s => s.Source.Length > 0)
            .Select(s => (s.Location, string.IsNullOrWhiteSpace(s.Target) ? null : s.Target, s.Document)).ToList();
        if (all.All(s => s.Item2 is null))
            throw new CheckException($"{Path.GetFileName(path)} has no translated text.  The target_only mode checks a translation: give a translated file.");
        return all;
    }
}
