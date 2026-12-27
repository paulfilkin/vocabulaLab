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

/// <summary>
/// A term candidate the document uses that no entry's source term covers (vocabula's extraction): as it is shown, its
/// forms in the text, its occurrences, segments and files, and the first segment it is in.
/// </summary>
public sealed record MissingTerm(string Term, IReadOnlyList<string> Forms, int Occurrences, int Segments, int Files,
    string SampleFile, string SampleLocation, string Sample);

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

    /// <summary>The most frequent candidates the termbase lacks, up to the cap; null when the cap was 0.</summary>
    public IReadOnlyList<MissingTerm>? Missing { get; init; }

    /// <summary>The candidates extraction found, and those the termbase's source terms already cover.</summary>
    public int CandidatesFound { get; init; }
    public int CandidatesKnown { get; init; }

    /// <summary>Where the input's locales differ by region from the termbase's, the line saying so (<see cref="Inputs.Regions"/>).</summary>
    public string? Regions { get; init; }

    /// <summary>The warnings for a language whose inflected terms can't be recognised (<see cref="WordForms"/>); empty when there are none.</summary>
    public IReadOnlyList<string> FormWarnings { get; init; } = [];

    /// <summary>The one for the target language, which this check doesn't look for terms in, for a plan (<see cref="PlanCheck"/>); null when there is none.</summary>
    internal string? TargetFormWarning { get; init; }

    /// <summary>The segments read, in order.</summary>
    public IReadOnlyList<SourceSegment> Text { get; init; } = [];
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
    public static DocumentCheckResult Run(string documentPath, string termbasePath, string? sourceLanguage, string? targetLanguage,
        CheckMode mode = CheckMode.Before, CancellationToken cancel = default, int candidates = DefaultCandidates)
    {
        if (mode != CheckMode.Before)
            throw new CheckException($"The {mode} mode has its own check: AfterCheck or TargetOnlyCheck.");
        if (candidates < 0)
            throw new CheckException("The number of missing terms to list can't be negative: give 0 to leave them out, or a number such as 30.");
        MustExist(documentPath, termbasePath);
        // A Studio project or an SDLXLIFF file names its languages, so either can be left out for one.
        var sourceAsked = Inputs.SourceOf(documentPath, sourceLanguage,
            "The before mode needs the source language: its name in the termbase (English), its locale (EN-GB) or a language code (en).");
        var targetAsked = Inputs.TargetOf(documentPath, targetLanguage, refusal: null);

        using var termbase = TtbTermbase.Open(termbasePath, readOnly: true);
        var source = Language(termbase, sourceAsked);
        // The target is optional here: one taken from the input that the termbase lacks is left out, as if not given.
        var target = targetAsked is null ? null
            : string.IsNullOrWhiteSpace(targetLanguage) ? TryLanguage(termbase, targetAsked) : Language(termbase, targetAsked);
        var culture = CultureOf(source.Locale) ?? CultureInfo.InvariantCulture;
        var stemmer = Stemmers.For(culture);

        ProjectInput? project = null;
        List<SourceSegment> read;
        string? regions = null;
        if (Inputs.IsProject(documentPath))
        {
            (read, project) = Inputs.Project(documentPath, culture, target is null ? null : Wanted(targetAsked!, target), needTarget: false);
            regions = Inputs.Regions(project.SourceLanguage, target is null ? null : project.Language, source, target);
        }
        else
        {
            read = Segments(documentPath, Wanted(sourceAsked, source)).ToList();
            regions = SourceFiles.KindOf(documentPath) switch
            {
                SourceKind.Sdlxliff when SdlxliffReader.Languages(documentPath) is var (s, t) => Inputs.Regions(s, t, source, target),
                SourceKind.Tmx => Inputs.Regions(TmxLanguage(documentPath, Wanted(sourceAsked, source)), null, source, null),
                _ => null,
            };
        }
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
                var places = Places(spellings, segments, postings, culture, stemmer);
                if (places.Count == 0) continue;
                var exact = places.Count(p => p.AsItIs);
                hits.Add(new TermHit(spellings[0], spellings, places.Count, exact, places.Count - exact));
                inEntry.UnionWith(places.Select(p => p.Segment));
            }
            if (hits.Count == 0) continue;
            covered.UnionWith(inEntry);
            var (preferred, note) = target is null ? ([], null) : Targets(entry, source.Name, target.Name, status);
            entries.Add(new EntryUse(id, hits, inEntry.Count, preferred, note));
        }

        var readiness = entries.Count == 0 ? null : termbase.CheckReadiness(entries.Select(e => e.Entry).ToHashSet(), cancel: cancel);
        var files = read.Select((s, i) => (s.Document, i)).GroupBy(x => x.Document, StringComparer.Ordinal)
            .Select(g => new FileFigures(g.Key, g.Count(), g.Count(x => covered.Contains(x.i)))).ToList();
        var result = new DocumentCheckResult(mode, documentPath, termbasePath, Name(source), target is null ? null : Name(target),
            segments.Count, covered.Count, ids.Count, entries.OrderByDescending(e => e.Segments).ThenBy(e => e.Entry).ToList(), readiness,
            project, files)
        {
            Regions = regions, Text = read, FormWarnings = WordForms.Of(WordForms.InSource(source)),
            TargetFormWarning = target is null ? null : WordForms.InTarget(target),
        };
        return candidates == 0 ? result : Candidates(result, read, termbase, source, culture, candidates, cancel);
    }

    /// <summary>How many missing terms the before check lists unless told otherwise.</summary>
    public const int DefaultCandidates = 30;

    /// <summary>
    /// The document's term candidates (vocabula's extraction, its defaults) that no source term covers
    /// (<see cref="CandidateExtractor.MarkKnown"/>: the candidate folded, or its words in another form in the same
    /// order), most occurrences first, then segments, then C-value.
    /// </summary>
    private static DocumentCheckResult Candidates(DocumentCheckResult result, List<SourceSegment> read, TtbTermbase termbase,
        TermIndex source, CultureInfo culture, int cap, CancellationToken cancel)
    {
        if (read.Count == 0) return result with { Missing = [] };
        var found = CandidateExtractor.Extract(read, culture, cancel: cancel);
        CandidateExtractor.MarkKnown(found, termbase.TermList(source.Id).SearchIndex(matchAccents: true));
        var missing = found.Where(c => c.Known is null)
            .OrderByDescending(c => c.Frequency).ThenByDescending(c => c.Segments).ThenByDescending(c => c.CValue).ThenBy(c => c.Text, StringComparer.Ordinal)
            .Take(cap)
            .Select(c =>
            {
                var sample = read[c.Occurrences.Min(o => o.Segment)];
                return new MissingTerm(c.Text, c.Forms.Select(f => f.Form).ToList(), c.Frequency, c.Segments, c.Documents,
                    sample.Document, sample.Location, sample.Source);
            }).ToList();
        return result with { Missing = missing, CandidatesFound = found.Count, CandidatesKnown = found.Count(c => c.Known is not null) };
    }

    /// <summary>Refuses a document or termbase that isn't there, and a termbase that isn't a .ttb.</summary>
    internal static void MustExist(string documentPath, string termbasePath)
    {
        if (!File.Exists(documentPath)) throw new CheckException($"There is no document at {documentPath}.");
        TermbaseMustExist(termbasePath);
    }

    /// <summary>Refuses a termbase that isn't there or isn't a .ttb.</summary>
    internal static void TermbaseMustExist(string termbasePath)
    {
        if (!File.Exists(termbasePath)) throw new CheckException($"There is no termbase at {termbasePath}.");
        if (!string.Equals(Path.GetExtension(termbasePath), ".ttb", StringComparison.OrdinalIgnoreCase))
            throw new CheckException("Only .ttb termbases can be checked; save an .sdltb as .ttb in vocabula first.");
    }

    internal static string Name(TermIndex index) => $"{index.Name} ({index.Locale})";

    /// <summary>
    /// The termbase's language named by its index name, its locale (EN-GB), or a language code (en) when only one of its
    /// languages has it.  A locale whose region the termbase lacks (en-GB against EN-US) is the termbase's only index of
    /// that language in the same script (<see cref="SameLanguage"/>): zh-TW isn't ZH-CN.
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
                    || (culture.IsNeutralCulture && SameLanguage(c, culture)))).ToList();
            if (same.Count == 1) return same[0];
            if (same.Count == 0 && !culture.IsNeutralCulture)
            {
                var language1 = termbase.Indexes.Where(i => CultureOf(i.Locale) is { } c && SameLanguage(c, culture)).ToList();
                if (language1.Count == 1) return language1[0];
            }
            // The language is there, only in another script: the message names it, as its codes look like another region's.
            var scripts = termbase.Indexes.Where(i => CultureOf(i.Locale) is { } c && c.TwoLetterISOLanguageName == culture.TwoLetterISOLanguageName).ToList();
            if (scripts.Count > 0 && !scripts.Any(i => SameLanguage(CultureOf(i.Locale)!, culture)))
                throw new CheckException($"The termbase has no language '{language}': its {string.Join(", ", scripts.Select(Name))} is in another script, so its terms wouldn't be found.  Its languages: {string.Join(", ", termbase.Indexes.Select(Name))}.");
        }
        var all = string.Join(", ", termbase.Indexes.Select(Name));
        throw new CheckException($"The termbase has no language '{language}', or more than one matches it.  Its languages: {all}.");
    }

    /// <summary>The termbase's index for a language, as <see cref="Language"/> finds it, or null when there is none.</summary>
    internal static TermIndex? TryLanguage(TtbTermbase termbase, string language)
    {
        try { return Language(termbase, language); }
        catch (CheckException) { return null; }
    }

    /// <summary>
    /// The locale to look for in a file: the one asked for when it is a full locale of the index's language (de-AT for a
    /// DE-DE index), so a project or TMX with both has the one asked for read; otherwise the index's own.
    /// </summary>
    internal static CultureInfo Wanted(string asked, TermIndex index)
    {
        var own = CultureOf(index.Locale) ?? CultureInfo.InvariantCulture;
        return CultureOf(asked.Trim()) is { IsNeutralCulture: false } c && SameLanguage(c, own) ? c : own;
    }

    /// <summary>
    /// Two cultures of the same language, whatever the region, unless both have a script and the scripts differ
    /// (Traditional and Simplified Chinese, Serbian in Latin and in Cyrillic): text in one isn't found in the other.
    /// </summary>
    internal static bool SameLanguage(CultureInfo a, CultureInfo b) =>
        a.TwoLetterISOLanguageName == b.TwoLetterISOLanguageName
        && (Script(a) is not { } x || Script(b) is not { } y || string.Equals(x, y, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A culture's script: the one in its name or its parent's (zh-TW is under zh-Hant), or the usual one for a language
    /// written in more than one whose locale names none (sr-RS); null when neither gives one, as for a bare zh or sr.
    /// </summary>
    internal static string? Script(CultureInfo culture)
    {
        for (var c = culture; c.Name.Length > 0; c = c.Parent)
            if (c.Name.Split('-').Skip(1).FirstOrDefault(p => p.Length == 4 && p.All(char.IsAsciiLetter)) is { } script) return script;
        if (culture.IsNeutralCulture) return null;
        return culture.Name switch
        {
            "sr-ME" => "Latn",
            "pa-PK" => "Arab",
            _ => culture.TwoLetterISOLanguageName switch { "sr" => "Cyrl", "az" or "bs" or "uz" => "Latn", "pa" => "Guru", _ => null },
        };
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
        SourceKind.Sdlxliff => SdlxliffReader.Read(InScript(path, source)),
        SourceKind.Tmx => TmxReader.Read(path, TmxLanguage(path, source), null),
        _ => throw new CheckException($"{Path.GetFileName(path)} isn't a document that can be read: .docx, .xlsx, .pptx, .txt, HTML, XML, .sdlxliff, .tmx, or a Studio project (.sdlproj, .sdlppx, .sdlrpx)."),
    };

    /// <summary>An SDLXLIFF file's path, refused when its source is the language asked for in another script.</summary>
    private static string InScript(string path, CultureInfo source)
    {
        var (file, _) = SdlxliffReader.Languages(path);
        if (CultureOf(file) is { } c && c.TwoLetterISOLanguageName == source.TwoLetterISOLanguageName && !SameLanguage(c, source))
            throw new CheckException($"{Path.GetFileName(path)} is from {file}, which is in another script than the termbase's {source.Name}, so its terms wouldn't be found.  Use a termbase with {file}.");
        return path;
    }

    /// <summary>The TMX file's spelling of a language, by culture name and then by language in the same script.</summary>
    internal static string TmxLanguage(string path, CultureInfo language)
    {
        var languages = TmxReader.Languages(path);
        return languages.FirstOrDefault(l => string.Equals(l, language.Name, StringComparison.OrdinalIgnoreCase))
            ?? languages.FirstOrDefault(l => CultureOf(l) is { } c && SameLanguage(c, language))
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
    /// case, widths or what separates the words are one group, one term with several spellings (<see cref="Places"/>).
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

    /// <summary>A segment a term is in: the spelling found there, and whether it is there as it is, not only inflected.</summary>
    internal readonly record struct TermPlace(int Segment, string Spelling, bool AsItIs);

    /// <summary>
    /// The segments any of a term's spellings is in, in order.  Each spelling is searched (#126): one in capitals is found
    /// only in capitals (<see cref="TranslationCheck.Contains"/>), so AIDS isn't found where Aids is.  A segment with more
    /// than one of them has the first that is there as it is, otherwise the first inflected.
    /// </summary>
    internal static List<TermPlace> Places(IReadOnlyList<string> spellings, IReadOnlyList<string> segments,
        Dictionary<string, HashSet<int>> postings, CultureInfo culture, Stemmer? stemmer)
    {
        var places = new SortedDictionary<int, TermPlace>();
        foreach (var spelling in spellings)
        {
            var (exact, inflected) = Find(spelling, segments, postings, culture, stemmer);
            foreach (var i in exact)
                if (!places.TryGetValue(i, out var place) || !place.AsItIs) places[i] = new TermPlace(i, spelling, true);
            foreach (var i in inflected) places.TryAdd(i, new TermPlace(i, spelling, false));
        }
        return [.. places.Values];
    }

    /// <summary>The words of a text that a term is found as: as it is, otherwise inflected; null when it isn't in the text.</summary>
    internal static string? FormOf(string term, string text, CultureInfo culture, Stemmer? stemmer) =>
        TranslationCheck.Contains(text, term, culture, AsItIs(term, culture)) ?? (stemmer is null ? null : TranslationCheck.Contains(text, term, culture, stemmer));

    /// <summary>
    /// Each place a term is in a text, from the start, none overlapping: by the stemmer, or as it is with
    /// <see cref="AsItIs"/>'s (null for an exact search).
    /// </summary>
    internal static List<(int Start, int End)> Occurrences(string text, string term, CultureInfo culture, Stemmer? stemmer)
    {
        var places = new List<(int Start, int End)>();
        var from = 0;
        while (from < text.Length && TranslationCheck.Contains(text[from..], term, culture, stemmer) is { Length: > 0 } found)
        {
            var at = text.IndexOf(found, from, StringComparison.Ordinal);
            // Where it is a whole word, as the same letters can come earlier inside another one (guard in safeguard or guardrail).
            bool Whole(int i) => (i == from || !char.IsLetterOrDigit(text[i - 1])) && (i + found.Length == text.Length || !char.IsLetterOrDigit(text[i + found.Length]));
            if (stemmer is not null)
                for (var i = at; i >= 0; i = text.IndexOf(found, i + 1, StringComparison.Ordinal))
                    if (Whole(i)) { at = i; break; }
            places.Add((at, at + found.Length));
            from = at + found.Length;
        }
        return places;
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
