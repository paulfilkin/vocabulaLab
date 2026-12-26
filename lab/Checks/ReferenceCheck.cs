namespace VocabulaLab.Checks;

/// <summary>
/// A reference's segments, found by source text (<see cref="ReferenceSegments.Keyed"/>).  A text repeated more often than
/// in the reference takes the reference's last translation of it.  An untranslated segment (null) keeps its place, so a
/// later repeat of its text isn't taken for it.
/// </summary>
internal sealed class ReferenceSegments<T> where T : class
{
    private readonly Dictionary<string, List<T?>> _byText = new(StringComparer.Ordinal);

    public ReferenceSegments(IEnumerable<(string Source, T? Translation)> segments)
    {
        foreach (var (source, translation) in segments)
        {
            var key = CometScores.Line(source);
            if (!_byText.TryGetValue(key, out var list)) _byText[key] = list = [];
            list.Add(translation);
        }
    }

    public bool AnyTranslated => _byText.Values.Any(l => l.Any(t => t is not null));

    /// <summary>The source text is in the reference, translated or not.</summary>
    public bool Has((string Text, int Occurrence) key) => _byText.ContainsKey(key.Text);

    /// <summary>The reference's translation; null when the text isn't in it or isn't translated there.</summary>
    public T? Of((string Text, int Occurrence) key) => !_byText.TryGetValue(key.Text, out var list) ? null
        : key.Occurrence < list.Count ? list[key.Occurrence] : list.FindLast(t => t is not null);
}

internal static class ReferenceSegments
{
    /// <summary>Each segment with its key: its source text, the white space evened out, and how many segments before it have the same.</summary>
    public static List<((string Text, int Occurrence) Key, T Segment)> Keyed<T>(IEnumerable<T> segments, Func<T, string> source)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        return segments.Select(s =>
        {
            var text = CometScores.Line(source(s));
            var n = seen.GetValueOrDefault(text);
            seen[text] = n + 1;
            return ((text, n), s);
        }).ToList();
    }
}

/// <summary>
/// A pair translated on both sides and in the reference: its segment's place in the first translation, the pair, and the
/// reference's side of it.
/// </summary>
public sealed record ReferencePair(int Segment, CompareFinding Finding, CompareSide Reference);

/// <summary>
/// Two translations beside the reference: the paired segments that aren't in the reference and those untranslated in it,
/// by their places in the first translation, and the pairs translated in all three, which every share here is of.
/// </summary>
public sealed record ReferenceComparison(string Path, IReadOnlyList<string> Absent, IReadOnlyList<string> Untranslated, IReadOnlyList<ReferencePair> Pairs)
{
    public SideRates First { get; } = Rates(Pairs, p => p.Finding.First);
    public SideRates Second { get; } = Rates(Pairs, p => p.Finding.Second);
    public SideRates Reference { get; } = Rates(Pairs, p => p.Reference);

    /// <summary>The added and extra terms of all three (<see cref="AddedTerms"/>), over the segments translated in all three.</summary>
    public required AddedBeside Added { get; init; }

    private static SideRates Rates(IReadOnlyList<ReferencePair> pairs, Func<ReferencePair, CompareSide> side) =>
        SideRates.Of(pairs.Select(side).ToList(), EntryConsistency.OfEach(pairs.Select(p => (p.Finding.Entry, side(p).Rendering!))));
}

/// <summary>
/// A person's translation of the same source (#79), given the same after check as the translations.  It is read when the
/// first comparison needs it, so that what is wrong with a translation or the termbase is found there, and only once for
/// several runs.
/// </summary>
public sealed class ReferenceTranslation
{
    private readonly string _path, _termbase, _source;
    private readonly string? _target;
    private ReferenceSegments<Checked>? _segments;

    /// <summary>A translated segment of the reference: its findings by entry, and its added and extra terms.</summary>
    private sealed record Checked(Dictionary<int, AfterFinding> Findings, List<AddedPlace> Added);

    private ReferenceTranslation(string path, string termbase, string source, string? target) =>
        (_path, _termbase, _source, _target) = (path, termbase, source, target);

    /// <summary>The reference at a path; null without one.</summary>
    public static ReferenceTranslation? At(string? path, string termbasePath, string sourceLanguage, string? targetLanguage) =>
        string.IsNullOrWhiteSpace(path) ? null : new ReferenceTranslation(path.Trim(), termbasePath, sourceLanguage, targetLanguage);

    /// <summary>Refuses a reference that is one of the translations: it would be compared with itself.</summary>
    internal void MustDiffer(params string[] translations)
    {
        var full = Path.GetFullPath(_path);
        if (translations.Any(t => string.Equals(Path.GetFullPath(t), full, StringComparison.OrdinalIgnoreCase)))
            throw new CheckException($"{Path.GetFileName(_path)} is one of the translations compared.  The reference is a person's translation of the same source in another file: give that, or leave the reference out.");
    }

    /// <summary>
    /// The reference beside a comparison: <paramref name="first"/> is every segment of the first translation,
    /// <paramref name="paired"/> the places of those compared and whether both translations have them,
    /// <paramref name="findings"/> the pairs, each with its place, and <paramref name="added"/> the added and extra terms.
    /// </summary>
    internal ReferenceComparison Beside(IReadOnlyList<SegmentPair> first, IReadOnlyList<(int Segment, bool Translated)> paired,
        IReadOnlyList<(int Segment, CompareFinding Finding)> findings, IReadOnlyList<ComparedPlace> added, CancellationToken cancel)
    {
        var reference = Segments(cancel);
        var keys = ReferenceSegments.Keyed(first, p => p.Source);
        List<string> Locations(Func<(string, int), bool> test) => paired.Where(p => test(keys[p.Segment].Key)).Select(p => first[p.Segment].Location).ToList();
        var absent = Locations(k => !reference.Has(k));
        var untranslated = Locations(k => reference.Has(k) && reference.Of(k) is null);
        if (absent.Count + untranslated.Count == paired.Count)
            throw new CheckException($"No segment that is in both translations is translated in {Path.GetFileName(_path)}: the reference must be of the same source text, with the same segments.");
        var pairs = new List<ReferencePair>();
        foreach (var (segment, finding) in findings)
            if (finding.First.Outcome is not null && finding.Second.Outcome is not null
                && reference.Of(keys[segment].Key)?.Findings.GetValueOrDefault(finding.Entry) is { } found)
                pairs.Add(new ReferencePair(segment, finding, CompareCheck.Side(found)));
        var inAll = paired.Where(p => p.Translated).Select(p => (p.Segment, Reference: reference.Of(keys[p.Segment].Key)))
            .Where(s => s.Reference is not null).ToDictionary(s => s.Segment, s => s.Reference!);
        var here = added.Where(p => inAll.ContainsKey(p.Segment)).ToList();
        return new ReferenceComparison(_path, absent, untranslated, pairs)
        {
            Added = new AddedBeside(inAll.Count, paired.Count(p => p.Translated), AddedCounts.Of(here.Select(p => p.First)), AddedCounts.Of(here.Select(p => p.Second)), AddedCounts.Of(inAll.Values.SelectMany(s => s.Added))),
        };
    }

    /// <summary>The reference's segments with what the after check found in them.</summary>
    private ReferenceSegments<Checked> Segments(CancellationToken cancel)
    {
        if (_segments is not null) return _segments;
        AfterCheckResult check;
        try { check = AfterCheck.Run(_path, _termbase, _source, _target, cancel); }
        catch (CheckException ex) { throw new CheckException($"The reference can't be used.  {ex.Message}"); }
        var bySegment = check.Findings.ToLookup(f => f.Segment);
        var added = check.Added.ToLookup(p => p.Segment);
        return _segments = new(check.Pairs.Select((p, i) => (p.Source, p.Translated ? new Checked(bySegment[i].ToDictionary(f => f.Entry), [.. added[i]]) : null)));
    }
}

/// <summary>
/// A share of the two translations and of the reference, over the runs when there are several.  The reference's is the
/// mean: it doesn't vary with the model, only with the segments a run left untranslated.
/// </summary>
public sealed record ReferenceFigure(string Name, bool Approved, Spread? First, Spread? Second, double? Reference)
{
    public bool FirstHigher => Higher(First);
    public bool SecondHigher => Higher(Second);

    /// <summary>A share of approved terms above the reference's, by more than rounding.</summary>
    private bool Higher(Spread? share) => Approved && share?.Mean > Reference + 1e-9;
}

/// <summary>
/// An entry the reference has no preferred term for in some segments: the segments, what the reference has there instead,
/// the pairs that makes over the runs, and in how many of them each translation has the preferred term.
/// </summary>
public sealed record ReferenceEntry(int Entry, IReadOnlyList<string> SourceTerms, IReadOnlyList<string> Preferred, IReadOnlyList<string> Segments,
    EntryConsistency Instead, int Pairs, int First, int Second);

/// <summary>
/// Two translations, or all the runs of a translation run, beside the reference: how many pairs are translated in all
/// three (in any run), the segments left out, the shares, and the entries without the preferred term in the reference,
/// those in the most segments first.
/// </summary>
public sealed record BesideReference(string Path, int Runs, int Pairs, IReadOnlyList<string> Absent, IReadOnlyList<string> Untranslated,
    IReadOnlyList<ReferenceFigure> Figures, IReadOnlyList<ReferenceEntry> Without)
{
    /// <summary>The added and extra terms, how many a run: those of the two translations and the reference's (<see cref="AddedTerms"/>).</summary>
    public required IReadOnlyList<ReferenceFigure> Added { get; init; }

    /// <summary>The segments they are counted in, translated in all three in any run, and those translated in the two.</summary>
    public required int Segments { get; init; }
    public required int Compared { get; init; }

    /// <summary>One comparison, or a run's comparisons together; null when they have no reference.</summary>
    internal static BesideReference? Of(IReadOnlyList<CompareResult> results)
    {
        var runs = results.Select(r => r.Reference).OfType<ReferenceComparison>().ToList();
        if (runs.Count == 0) return null;
        var known = results.SelectMany(r => r.Entries).GroupBy(e => e.Entry).ToDictionary(g => g.Key, g => g.First());
        var figures = SideRates.All.Select(s => new ReferenceFigure(s.Name, s.Approved, Spread.Of(runs.Select(r => s.Rate(r.First))),
            Spread.Of(runs.Select(r => s.Rate(r.Second))), Spread.Of(runs.Select(r => s.Rate(r.Reference)))?.Mean)).ToList();
        var pairs = runs.SelectMany(r => r.Pairs).ToList();
        var without = pairs.Where(p => p.Reference.Rank < 3).GroupBy(p => p.Finding.Entry).Select(g =>
        {
            // The runs have the same source, so a segment has the same place in each, and the reference counts once.
            var once = g.DistinctBy(p => p.Segment).OrderBy(p => p.Segment).ToList();
            return new ReferenceEntry(g.Key, known[g.Key].SourceTerms, known[g.Key].Preferred, once.Select(p => p.Finding.FirstLocation).ToList(),
                EntryConsistency.Of(g.Key, once.Select(p => p.Reference.Rendering!)), g.Count(), g.Count(p => p.Finding.First.Rank == 3), g.Count(p => p.Finding.Second.Rank == 3));
        }).OrderByDescending(e => e.Segments.Count).ThenBy(e => e.Entry).ToList();
        ReferenceFigure Added(string name, Func<AddedCounts, int> count) => new(name, Approved: false, Spread.Of(runs.Select(r => (double?)count(r.Added.First))),
            Spread.Of(runs.Select(r => (double?)count(r.Added.Second))), Spread.Of(runs.Select(r => (double?)count(r.Added.Reference)))?.Mean);
        return new BesideReference(runs[0].Path, runs.Count, pairs.DistinctBy(p => (p.Segment, p.Finding.Entry)).Count(), runs[0].Absent, runs[0].Untranslated, figures, without)
        {
            Added = [Added("Added terms", c => c.Added), Added("Extra terms", c => c.Extra)],
            Segments = runs.Max(r => r.Added.Segments), Compared = runs.Max(r => r.Added.Compared),
        };
    }
}
