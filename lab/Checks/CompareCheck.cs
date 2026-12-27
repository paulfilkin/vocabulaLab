using System.Globalization;
using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>
/// One side of a paired segment and entry: the outcome (null when the segment is untranslated), the term found, the
/// forbidden terms, the target and what the entry was rendered by (null when untranslated).
/// </summary>
public sealed record CompareSide(TermOutcome? Outcome, string? Found, IReadOnlyList<string> Forbidden, string? Target, SegmentRendering? Rendering)
{
    /// <summary>Preferred (as it is or inflected) 3, admitted 2, not used 1, untranslated 0.</summary>
    public int Rank => Outcome switch
    {
        TermOutcome.Used or TermOutcome.Inflected => 3,
        TermOutcome.Admitted => 2,
        TermOutcome.NotUsed => 1,
        _ => 0,
    };
}

/// <summary>
/// A paired segment and an entry whose source term is in it: both sides' locations and outcomes.  They differ when
/// the ranks differ or a forbidden term is on one side only.
/// </summary>
public sealed record CompareFinding(string FirstLocation, string SecondLocation, string Source, int Entry, CompareSide First, CompareSide Second)
{
    public bool Differs => First.Rank != Second.Rank || First.Forbidden.Count > 0 != Second.Forbidden.Count > 0;

    /// <summary>1 when the first is closer to the termbase, 2 when the second is, 0 when they don't differ.</summary>
    public int Closer => !Differs ? 0
        : First.Rank != Second.Rank ? (First.Rank > Second.Rank ? 1 : 2)
        : First.Forbidden.Count == 0 ? 1 : 2;
}

/// <summary>One side's counts over the paired segments.</summary>
public sealed record SideCounts(int Used, int Inflected, int Admitted, int NotUsed, int Untranslated, int Forbidden)
{
    internal static SideCounts Of(IEnumerable<CompareSide> sides)
    {
        var list = sides.ToList();
        return new SideCounts(list.Count(s => s.Outcome == TermOutcome.Used), list.Count(s => s.Outcome == TermOutcome.Inflected),
            list.Count(s => s.Outcome == TermOutcome.Admitted), list.Count(s => s.Outcome == TermOutcome.NotUsed),
            list.Count(s => s.Outcome is null), list.Count(s => s.Forbidden.Count > 0));
    }
}

/// <summary>
/// One side's rates over the pairs translated on both sides, 0 to 1: the preferred term (as it is or inflected),
/// accepted (preferred or admitted), a forbidden term, and of the entries in two or more of those segments, the
/// consistent and the mixed ones (<see cref="EntryConsistency"/>); the rest have no approved term in any segment.  Null
/// when there is nothing to divide by.
/// </summary>
public sealed record SideRates(double? Preferred, double? Accepted, double? Forbidden, double? Consistent, double? Mixed)
{
    /// <summary>The five shares with their names, and whether each is a share of approved terms or of consistent entries, which a termbase should raise.</summary>
    internal static IReadOnlyList<(string Name, bool Approved, Func<SideRates, double?> Rate)> All { get; } =
    [
        ("Preferred term", true, s => s.Preferred), ("Preferred or admitted", true, s => s.Accepted),
        ("With a forbidden term", false, s => s.Forbidden), ("Consistent entries", true, s => s.Consistent),
        ("Mixed entries", false, s => s.Mixed),
    ];

    internal static SideRates Of(IReadOnlyList<CompareSide> sides, IReadOnlyList<EntryConsistency> entries)
    {
        double? Share(Func<CompareSide, bool> test) => sides.Count == 0 ? null : (double)sides.Count(test) / sides.Count;
        // Every repeated entry counts, found or not: both sides then have the same entries, and one that the second
        // side starts to use can't lower its share.
        var repeated = entries.Where(e => e.Repeated).ToList();
        double? OfEntries(Func<EntryConsistency, bool> test) => repeated.Count == 0 ? null : (double)repeated.Count(test) / repeated.Count;
        return new SideRates(
            Share(s => s.Rank == 3),
            Share(s => s.Rank >= 2),
            Share(s => s.Forbidden.Count > 0),
            OfEntries(e => e.Consistent),
            OfEntries(e => e.Mixed));
    }
}

/// <summary>
/// The termbase's effect, the first translation being the baseline: both sides' rates over the pairs translated on
/// both sides, how many of those pairs the second improved, made worse or left the same, and how many entries are in two
/// or more of those segments (<see cref="Repeated"/>), which the consistent and mixed rates are of.  Pairs untranslated
/// on either side are left out and counted.
/// </summary>
public sealed record TermEffect(int Compared, int UntranslatedFirst, int UntranslatedSecond, SideRates First, SideRates Second,
    int Improved, int Worse, int Same, int Repeated)
{
    public int Net => Improved - Worse;

    /// <summary>The pairs that have the preferred term in the second translation and not in the first, and the other way round.</summary>
    public int Gained { get; init; }
    public int Lost { get; init; }

    /// <summary>The second rate minus the first, in percentage points; null when either is.</summary>
    public static double? Points(double? first, double? second) => first is null || second is null ? null : (second - first) * 100;
}

/// <summary>An entry in the paired segments: its terms, both sides' counts, and how many segments differ and which side is closer.</summary>
public sealed record CompareEntry(int Entry, IReadOnlyList<string> SourceTerms, IReadOnlyList<string> Preferred, int Segments,
    SideCounts First, SideCounts Second, int Differing, int FirstCloser, int SecondCloser);

/// <summary>A paired segment: both locations, the source, and each side's target (null when untranslated there).</summary>
public sealed record ComparePair(string FirstLocation, string SecondLocation, string Source, string? FirstTarget, string? SecondTarget)
{
    public bool Translated => !string.IsNullOrWhiteSpace(FirstTarget) && !string.IsNullOrWhiteSpace(SecondTarget);
}

/// <summary>Two translations of one source checked against a termbase and compared segment by segment.</summary>
public sealed record CompareResult(
    string First,
    string Second,
    string FirstLabel,
    string SecondLabel,
    string Termbase,
    string SourceLanguage,
    string TargetLanguage,
    int Paired,
    IReadOnlyList<string> OnlyInFirst,
    IReadOnlyList<string> OnlyInSecond,
    IReadOnlyList<CompareEntry> Entries,
    IReadOnlyList<CompareFinding> Findings,
    IReadOnlyList<AfterEntry> Unchecked,
    ReadinessReport? Readiness,
    IReadOnlyList<ComparePair> Pairs)
{
    /// <summary>The two translations beside a person's; null when no reference was given.</summary>
    public ReferenceComparison? Reference { get; init; }

    /// <summary>The culture the target terms were found with.</summary>
    internal CultureInfo TargetCulture { get; init; } = CultureInfo.InvariantCulture;

    /// <summary>The warnings for a language whose inflected terms can't be recognised (<see cref="WordForms"/>); empty when there are none.</summary>
    public IReadOnlyList<string> FormWarnings { get; init; } = [];

    public SideCounts FirstTotals => SideCounts.Of(Findings.Select(f => f.First));
    public SideCounts SecondTotals => SideCounts.Of(Findings.Select(f => f.Second));

    /// <summary>The termbase's effect, the first translation being the baseline.</summary>
    public TermEffect Effect
    {
        get
        {
            var both = TranslatedOnBoth();
            var (first, second) = (Consistency(both, f => f.First), Consistency(both, f => f.Second));
            return new TermEffect(both.Count, Findings.Count(f => f.First.Outcome is null), Findings.Count(f => f.Second.Outcome is null),
                SideRates.Of(both.Select(f => f.First).ToList(), first), SideRates.Of(both.Select(f => f.Second).ToList(), second),
                both.Count(f => f.Closer == 2), both.Count(f => f.Closer == 1), both.Count(f => !f.Differs), first.Count(e => e.Repeated))
            {
                Gained = both.Count(f => f.First.Rank < 3 && f.Second.Rank == 3),
                Lost = both.Count(f => f.First.Rank == 3 && f.Second.Rank < 3),
            };
        }
    }

    /// <summary>
    /// The places where a side has a preferred term that the source doesn't have, or has it more often than the source
    /// does (<see cref="AddedTerms"/>), in the segments translated on both sides and in their order.
    /// </summary>
    public IReadOnlyList<ComparedPlace> Added { get; init; } = [];

    /// <summary>How many of those places one side has.</summary>
    public AddedCounts AddedIn(bool first) => AddedCounts.Of(Added.Select(p => first ? p.First : p.Second));

    /// <summary>The entries mixed on either side over the pairs translated on both, with how each side rendered them; the most segments first.</summary>
    public IReadOnlyList<(EntryConsistency First, EntryConsistency Second)> Mixed()
    {
        // The same pairs on both sides, so the same entries in the same order.
        var both = TranslatedOnBoth();
        return Consistency(both, f => f.First).Zip(Consistency(both, f => f.Second)).Where(e => e.First.Mixed || e.Second.Mixed)
            .OrderByDescending(e => e.First.Segments).ThenBy(e => e.First.Entry).ToList();
    }

    /// <summary>The change in the preferred term's share by entry, over the pairs translated on both sides.</summary>
    public EntryEffect ByEntry() => EntryEffect.Of([this]);

    /// <summary>The shares beside the reference's, and where the reference has no preferred term; null without a reference.</summary>
    public BesideReference? Beside() => BesideReference.Of([this]);

    internal List<CompareFinding> TranslatedOnBoth() => Findings.Where(f => f.First.Outcome is not null && f.Second.Outcome is not null).ToList();

    private static IReadOnlyList<EntryConsistency> Consistency(List<CompareFinding> pairs, Func<CompareFinding, CompareSide> side) =>
        EntryConsistency.OfEach(pairs.Select(p => (p.Entry, side(p).Rendering!)));
}

/// <summary>
/// Compares two translations of one source against a termbase: the after check (<see cref="AfterCheck"/>) on each,
/// segments paired by source text (a repeated sentence first with first), and each paired segment and entry ranked on
/// both sides.  Segments without a partner are listed, not compared.
/// </summary>
public static class CompareCheck
{
    public static CompareResult Run(string first, string second, string termbasePath, string sourceLanguage, string? targetLanguage,
        string? firstLabel = null, string? secondLabel = null, CancellationToken cancel = default) =>
        Run(first, second, termbasePath, sourceLanguage, targetLanguage, firstLabel, secondLabel, null, cancel);

    /// <summary>With a <paramref name="reference"/>, a person's translation, its shares are worked out too; nothing else changes.</summary>
    public static CompareResult Run(string first, string second, string termbasePath, string sourceLanguage, string? targetLanguage,
        string? firstLabel, string? secondLabel, ReferenceTranslation? reference, CancellationToken cancel = default)
    {
        if (Inputs.IsProject(first) || Inputs.IsProject(second))
            throw new CheckException("compare_translations compares two files, not Studio projects: give an .sdlxliff or .tmx file for each translation.");
        var a = AfterCheck.Run(first, termbasePath, sourceLanguage, targetLanguage, cancel);
        var b = AfterCheck.Run(second, termbasePath, sourceLanguage, targetLanguage, cancel);
        reference?.MustDiffer(first, second);
        var (labelA, labelB) = Labels(first, second, firstLabel, secondLabel);

        // Pair by source text, in order.
        var waiting = new Dictionary<string, Queue<int>>(StringComparer.Ordinal);
        for (var i = 0; i < a.Pairs.Count; i++)
        {
            if (!waiting.TryGetValue(a.Pairs[i].Source, out var q)) waiting[a.Pairs[i].Source] = q = new Queue<int>();
            q.Enqueue(i);
        }
        var pairs = new List<(int A, int B)>();
        var onlyInSecond = new List<string>();
        for (var j = 0; j < b.Pairs.Count; j++)
        {
            if (waiting.TryGetValue(b.Pairs[j].Source, out var q) && q.Count > 0) pairs.Add((q.Dequeue(), j));
            else onlyInSecond.Add(b.Pairs[j].Location);
        }
        var pairedA = pairs.Select(p => p.A).ToHashSet();
        var onlyInFirst = Enumerable.Range(0, a.Pairs.Count).Where(i => !pairedA.Contains(i)).Select(i => a.Pairs[i].Location).ToList();

        var byA = a.Findings.ToLookup(f => f.Segment);
        var byB = b.Findings.ToLookup(f => f.Segment);
        var placed = new List<(int Segment, CompareFinding Finding)>();
        foreach (var (i, j) in pairs.OrderBy(p => p.A))
        {
            cancel.ThrowIfCancellationRequested();
            var fa = byA[i].ToDictionary(f => f.Entry);
            var fb = byB[j].ToDictionary(f => f.Entry);
            foreach (var entry in fa.Keys.Union(fb.Keys).Order())
                placed.Add((i, new CompareFinding(a.Pairs[i].Location, b.Pairs[j].Location, a.Pairs[i].Source, entry,
                    Side(fa.GetValueOrDefault(entry)), Side(fb.GetValueOrDefault(entry)))));
        }
        var findings = placed.Select(p => p.Finding).ToList();

        var known = a.Entries.Concat(b.Entries).GroupBy(e => e.Entry).ToDictionary(g => g.Key, g => g.First());
        var entries = findings.GroupBy(f => f.Entry).Select(g =>
        {
            var e = known[g.Key];
            return new CompareEntry(g.Key, e.SourceTerms, e.Preferred, g.Count(), SideCounts.Of(g.Select(f => f.First)), SideCounts.Of(g.Select(f => f.Second)),
                g.Count(f => f.Differs), g.Count(f => f.Closer == 1), g.Count(f => f.Closer == 2));
        }).OrderByDescending(e => e.Differing).ThenByDescending(e => e.Segments).ThenBy(e => e.Entry).ToList();
        var uncheckedEntries = known.Values.Where(e => e.Unchecked is not null).OrderBy(e => e.Entry).ToList();

        ReadinessReport? readiness = null;
        var used = entries.Select(e => e.Entry).Concat(uncheckedEntries.Select(e => e.Entry)).ToHashSet();
        if (used.Count > 0)
        {
            using var termbase = TtbTermbase.Open(termbasePath, readOnly: true);
            readiness = termbase.CheckReadiness(used, cancel: cancel);
        }
        var inOrder = pairs.OrderBy(p => p.A).Select(p => (p.A, p.B, Pair: new ComparePair(a.Pairs[p.A].Location, b.Pairs[p.B].Location, a.Pairs[p.A].Source,
            a.Pairs[p.A].Target, b.Pairs[p.B].Target))).ToList();
        var (addedA, addedB) = (a.Added.ToLookup(p => p.Segment), b.Added.ToLookup(p => p.Segment));
        var added = inOrder.Where(p => p.Pair.Translated).SelectMany(p =>
        {
            var (inA, inB) = (addedA[p.A].ToDictionary(x => x.Term.Key), addedB[p.B].ToDictionary(x => x.Term.Key));
            return inA.Keys.Union(inB.Keys).Select(key => new ComparedPlace(p.A, p.Pair, inA.GetValueOrDefault(key), inB.GetValueOrDefault(key)))
                .OrderBy(x => x.Term.Entries[0]);
        }).ToList();
        return new CompareResult(first, second, labelA, labelB, termbasePath, a.SourceLanguage, a.TargetLanguage, pairs.Count,
            onlyInFirst, onlyInSecond, entries, findings, uncheckedEntries, readiness, inOrder.Select(p => p.Pair).ToList())
        {
            Added = added,
            TargetCulture = a.TargetCulture,
            FormWarnings = a.FormWarnings,
            Reference = reference?.Beside(a.Pairs, inOrder.Select(p => (p.A, p.Pair.Translated)).ToList(), placed, added, cancel),
        };
    }

    /// <summary>A side from its after-check finding; none means the segment is untranslated there.</summary>
    internal static CompareSide Side(AfterFinding? f) =>
        f is null ? new CompareSide(null, null, [], null, null) : new CompareSide(f.Outcome, f.Found, f.Forbidden, f.Target, f.Rendering);

    /// <summary>The labels given, or the file names (with "first" and "second" when the names are the same).</summary>
    internal static (string, string) Labels(string first, string second, string? firstLabel, string? secondLabel)
    {
        var a = string.IsNullOrWhiteSpace(firstLabel) ? Path.GetFileName(first) : firstLabel.Trim();
        var b = string.IsNullOrWhiteSpace(secondLabel) ? Path.GetFileName(second) : secondLabel.Trim();
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? ($"{a} (first)", $"{b} (second)") : (a, b);
    }
}
