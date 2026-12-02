using System.Globalization;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Languages;
using Vocabula.Terminology.Search;
using Vocabula.Terminology.Search.Stemming;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>What the document is being checked for.</summary>
public enum CheckMode
{
    /// <summary>A document being prepared for translation: its source text against the termbase.</summary>
    Before,
    /// <summary>A translated document: whether its translations use the termbase's terms (<see cref="AfterCheck"/>).</summary>
    After,
    /// <summary>A translated document without its source: the target text alone (<see cref="TargetOnlyCheck"/>).</summary>
    TargetOnly,
}

/// <summary>A check that can't be run, with a sentence for the model or the person saying why.</summary>
public sealed class CheckException(string message) : Exception(message);

/// <summary>
/// One source term of an entry found in the document, with its other spellings in the entry (the same words after
/// folding, such as MistJet and Mistjet, or photo printer and photo-printer): the segments it is in, as it is or
/// inflected.  <see cref="Term"/> is the first spelling.
/// </summary>
public sealed record TermHit(string Term, IReadOnlyList<string> Spellings, int Segments, int Exact, int Inflected);

/// <summary>
/// An entry whose source terms the document uses: the terms found, the segments any of them is in, and, when a target
/// language was given, its preferred target terms or why there are none.
/// </summary>
public sealed record EntryUse(int Entry, IReadOnlyList<TermHit> Terms, int Segments, IReadOnlyList<string> Preferred, string? TargetNote);

/// <summary>A document checked against a termbase.</summary>
public sealed record DocumentCheckResult(
    CheckMode Mode,
    string Document,
    string Termbase,
    string SourceLanguage,
    string? TargetLanguage,
    int SegmentsRead,
    int SegmentsWithTerms,
    int EntriesInTermbase,
    IReadOnlyList<EntryUse> Entries,
    ReadinessReport? Readiness,
    ProjectInput? Project = null,
    IReadOnlyList<FileFigures>? Files = null)
{
    /// <summary>The share of segments with at least one of the termbase's terms, 0 to 1.</summary>
    public double Coverage => SegmentsRead == 0 ? 0 : (double)SegmentsWithTerms / SegmentsRead;
}

/// <summary>
/// Checks a document against a termbase.  Before translation: which entries' source terms the document uses and how
/// often, as they are or inflected (by the language's stemmer), the share of segments they cover, the preferred target
/// terms, and the readiness findings for the entries used.  Matching is vocabula's (<see cref="TranslationCheck.Contains"/>),
/// with each segment folded and stemmed once and an index from stems to segments, so only segments holding every word
/// of a term are tried.
/// </summary>
public static class DocumentCheck
{
    public static DocumentCheckResult Run(string documentPath, string termbasePath, string sourceLanguage, string? targetLanguage,
        CheckMode mode = CheckMode.Before, CancellationToken cancel = default)
    {
        if (mode != CheckMode.Before)
            throw new CheckException($"The {mode} mode has its own check: AfterCheck or TargetOnlyCheck.");
        MustExist(documentPath, termbasePath);

        using var termbase = TtbTermbase.Open(termbasePath, readOnly: true);
        var source = Language(termbase, sourceLanguage);
        var target = targetLanguage is null ? null : Language(termbase, targetLanguage);
        var culture = CultureOf(source.Locale) ?? CultureInfo.InvariantCulture;
        var stemmer = Stemmers.For(culture);

        ProjectInput? project = null;
        List<SourceSegment> read;
        if (Inputs.IsProject(documentPath))
            (read, project) = Inputs.Project(documentPath, culture, target is null ? null : CultureOf(target.Locale), needTarget: false);
        else read = Segments(documentPath, culture).ToList();
        read = read.Where(s => s.Source.Length > 0).ToList();
        var segments = read.Select(s => s.Source).ToList();
        var postings = Index(segments, culture, stemmer);

        var status = termbase.Definition.Fields.FirstOrDefault(f => DataCategories.OfField(f.Name) == DataCategories.AdministrativeStatus)?.Name;
        var entries = new List<EntryUse>();
        var covered = new HashSet<int>();
        var ids = termbase.EntryIds();
        foreach (var id in ids)
        {
            cancel.ThrowIfCancellationRequested();
            if (termbase.GetEntry(id) is not { } entry) continue;
            var terms = entry.Language(source.Name)?.Terms.Select(t => t.Text.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (terms is null || terms.Count == 0) continue;
            var hits = new List<TermHit>();
            var inEntry = new HashSet<int>();
            foreach (var spellings in Spellings(terms, culture))
            {
                var (exact, inflected) = Find(spellings[0], segments, postings, culture, stemmer);
                if (exact.Count + inflected.Count == 0) continue;
                hits.Add(new TermHit(spellings[0], spellings, exact.Count + inflected.Count, exact.Count, inflected.Count));
                inEntry.UnionWith(exact);
                inEntry.UnionWith(inflected);
            }
            if (hits.Count == 0) continue;
            covered.UnionWith(inEntry);
            var (preferred, note) = target is null ? ([], null) : Targets(entry, source.Name, target.Name, status);
            entries.Add(new EntryUse(id, hits, inEntry.Count, preferred, note));
        }

        var readiness = entries.Count == 0 ? null : termbase.CheckReadiness(entries.Select(e => e.Entry).ToHashSet(), cancel: cancel);
        var files = read.Select((s, i) => (s.Document, i)).GroupBy(x => x.Document, StringComparer.Ordinal)
            .Select(g => new FileFigures(g.Key, g.Count(), g.Count(x => covered.Contains(x.i)))).ToList();
        return new DocumentCheckResult(mode, documentPath, termbasePath, Name(source), target is null ? null : Name(target),
            segments.Count, covered.Count, ids.Count, entries.OrderByDescending(e => e.Segments).ThenBy(e => e.Entry).ToList(), readiness,
            project, files);
    }

    /// <summary>Refuses a document or termbase that isn't there, and a termbase that isn't a .ttb.</summary>
    internal static void MustExist(string documentPath, string termbasePath)
    {
        if (!File.Exists(documentPath)) throw new CheckException($"There is no document at {documentPath}.");
        if (!File.Exists(termbasePath)) throw new CheckException($"There is no termbase at {termbasePath}.");
        if (!string.Equals(Path.GetExtension(termbasePath), ".ttb", StringComparison.OrdinalIgnoreCase))
            throw new CheckException("Only .ttb termbases can be checked; save an .sdltb as .ttb in vocabula first.");
    }

    internal static string Name(TermIndex index) => $"{index.Name} ({index.Locale})";

    /// <summary>
    /// The termbase's language named by its index name, its locale (EN-GB), or a language code (en) when only one of its
    /// languages has it.
    /// </summary>
    internal static TermIndex Language(TtbTermbase termbase, string language)
    {
        var asked = language.Trim();
        var exact = termbase.Indexes.Where(i => string.Equals(i.Name, asked, StringComparison.OrdinalIgnoreCase)
            || string.Equals(i.Locale, asked, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1) return exact[0];
        if (CultureOf(asked) is { } culture)
        {
            var same = termbase.Indexes.Where(i => CultureOf(i.Locale) is { } c
                && (string.Equals(c.Name, culture.Name, StringComparison.OrdinalIgnoreCase)
                    || (culture.IsNeutralCulture && c.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName))).ToList();
            if (same.Count == 1) return same[0];
        }
        var all = string.Join(", ", termbase.Indexes.Select(Name));
        throw new CheckException($"The termbase has no language '{language}', or more than one matches it.  Its languages: {all}.");
    }

    internal static CultureInfo? CultureOf(string code)
    {
        if (MultiTermLocales.ToCulture(code) is { } c) return c;
        try { return CultureInfo.GetCultureInfo(code); }
        catch (CultureNotFoundException) { return null; }
    }

    /// <summary>The document's segments: any document vocabula's extraction reads, an SDLXLIFF file or a TMX file.</summary>
    internal static IEnumerable<SourceSegment> Segments(string path, CultureInfo source) => SourceFiles.KindOf(path) switch
    {
        SourceKind.Document => DocumentReader.Read(path),
        SourceKind.Sdlxliff => SdlxliffReader.Read(path),
        SourceKind.Tmx => TmxReader.Read(path, TmxLanguage(path, source), null),
        _ => throw new CheckException($"{Path.GetFileName(path)} isn't a document that can be read: .docx, .xlsx, .pptx, .txt, HTML, XML, .sdlxliff, .tmx, or a Studio project (.sdlproj, .sdlppx, .sdlrpx)."),
    };

    /// <summary>The TMX file's spelling of a language, by culture name and then by language.</summary>
    internal static string TmxLanguage(string path, CultureInfo language)
    {
        var languages = TmxReader.Languages(path);
        return languages.FirstOrDefault(l => string.Equals(l, language.Name, StringComparison.OrdinalIgnoreCase))
            ?? languages.FirstOrDefault(l => CultureOf(l)?.TwoLetterISOLanguageName == language.TwoLetterISOLanguageName)
            ?? throw new CheckException($"The TMX file has no {language.Name} text.  Its languages: {string.Join(", ", languages)}.");
    }

    /// <summary>Which segments hold each word, folded as searching folds it and stemmed where the language has a stemmer.</summary>
    internal static Dictionary<string, HashSet<int>> Index(IReadOnlyList<string> segments, CultureInfo culture, Stemmer? stemmer)
    {
        var postings = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        for (var i = 0; i < segments.Count; i++)
            foreach (var word in Words(segments[i], culture, stemmer))
            {
                if (!postings.TryGetValue(word, out var list)) postings[word] = list = [];
                list.Add(i);
            }
        return postings;
    }

    private static IEnumerable<string> Words(string text, CultureInfo culture, Stemmer? stemmer)
    {
        var folded = TermKey.Fold(text, culture, matchAccents: true, compact: false).Text;
        return TermKey.Words(folded).Select(w => folded.Substring(w.Start, w.Length)).Select(w => stemmer?.Stem(w) ?? w);
    }

    /// <summary>
    /// An entry's terms grouped by their words after folding, in the entry's order: spellings that differ only in
    /// case, widths or what separates the words are one group, searched once.
    /// </summary>
    internal static List<List<string>> Spellings(IReadOnlyList<string> terms, CultureInfo culture)
    {
        var groups = new List<List<string>>();
        var byWords = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var term in terms)
        {
            var key = WordsKey(term, culture);
            if (byWords.TryGetValue(key, out var group)) { group.Add(term); continue; }
            byWords[key] = group = [term];
            groups.Add(group);
        }
        return groups;
    }

    /// <summary>A term's words after folding, joined by spaces: the same for spellings that differ only in case, widths or separators.</summary>
    internal static string WordsKey(string term, CultureInfo culture)
    {
        var words = Words(term, culture, null).ToList();
        return words.Count == 0 ? TermKey.Fold(term, culture, matchAccents: true, compact: false).Text.Trim() : string.Join(' ', words);
    }

    /// <summary>
    /// The stemmer that finds a term as it is: its words in order, whatever separates them, or null (an exact search)
    /// for a term in a script written without spaces or with no words.
    /// </summary>
    internal static Stemmer? AsItIs(string term, CultureInfo culture)
    {
        var key = TermKey.Fold(term, culture, matchAccents: true, compact: false).Text.Trim();
        return TermKey.HasUnspacedScript(key) || TermKey.Words(key).Count == 0 ? null : SameWords.Instance;
    }

    /// <summary>
    /// The segments a term is in as it is (its words in order, whatever separates them), and those it is in only
    /// inflected (by the language's stemmer).  Scripts written without spaces are searched as they are.
    /// </summary>
    internal static (List<int> Exact, List<int> Inflected) Find(string term, IReadOnlyList<string> segments,
        Dictionary<string, HashSet<int>> postings, CultureInfo culture, Stemmer? stemmer)
    {
        var key = TermKey.Fold(term, culture, matchAccents: true, compact: false).Text.Trim();
        var words = Words(term, culture, stemmer).Distinct().ToList();
        var asItIs = AsItIs(term, culture);
        IEnumerable<int> candidates;
        if (words.Count == 0 || TermKey.HasUnspacedScript(key)) candidates = Enumerable.Range(0, segments.Count);
        else
        {
            HashSet<int>? common = null;
            foreach (var w in words)
            {
                if (!postings.TryGetValue(w, out var list)) return ([], []);
                if (common is null) common = [.. list];
                else common.IntersectWith(list);
            }
            candidates = common!.Order();
        }
        var exact = new List<int>();
        var inflected = new List<int>();
        foreach (var i in candidates)
        {
            if (TranslationCheck.Contains(segments[i], term, culture, asItIs) is not null) exact.Add(i);
            else if (stemmer is not null && TranslationCheck.Contains(segments[i], term, culture, stemmer) is not null) inflected.Add(i);
        }
        return (exact, inflected);
    }

    /// <summary>
    /// A "stemmer" that leaves each word as it is, so <see cref="TranslationCheck.Contains"/> matches a term's words in
    /// order whatever separates them (a space or a hyphen), without inflected forms.
    /// </summary>
    private sealed class SameWords : Stemmer
    {
        public static readonly SameWords Instance = new();
        public override string Stem(string word) => word;
    }

    /// <summary>An entry's preferred target terms (as the translation check takes them), or why it has none.</summary>
    internal static (IReadOnlyList<string>, string?) Targets(Vocabula.Terminology.Model.Entry entry, string source, string target, string? statusField)
    {
        if (TranslationCheck.Item(entry, source, target, statusField, null) is { } item) return (item.Preferred, null);
        var any = entry.Language(target)?.Terms.Any(t => t.Text.Trim().Length > 0) == true;
        return ([], any ? "no target term marked preferred" : "no target term");
    }
}
