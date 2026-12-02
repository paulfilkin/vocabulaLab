using Vocabula.Terminology.Storage;

namespace VocabulaLab.Checks;

/// <summary>One side of a paired segment and entry: the outcome (null when the segment is untranslated), the term found and the forbidden terms.</summary>
public sealed record CompareSide(TermOutcome? Outcome, string? Found, IReadOnlyList<string> Forbidden, string? Target)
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

/// <summary>An entry in the paired segments: its terms, both sides' counts, and how many segments differ and which side is closer.</summary>
public sealed record CompareEntry(int Entry, IReadOnlyList<string> SourceTerms, IReadOnlyList<string> Preferred, int Segments,
    SideCounts First, SideCounts Second, int Differing, int FirstCloser, int SecondCloser);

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
    ReadinessReport? Readiness)
{
    public SideCounts FirstTotals => SideCounts.Of(Findings.Select(f => f.First));
    public SideCounts SecondTotals => SideCounts.Of(Findings.Select(f => f.Second));

    /// <summary>Entries found with more than one target term on a side.</summary>
    public int Inconsistent(bool first) => Findings.GroupBy(f => f.Entry)
        .Count(g => g.Select(f => (first ? f.First : f.Second).Found).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1);
}

/// <summary>
/// Compares two translations of one source against a termbase: the after check (<see cref="AfterCheck"/>) on each,
/// segments paired by source text (a repeated sentence first with first), and each paired segment and entry ranked on
/// both sides.  Segments without a partner are listed, not compared.
/// </summary>
public static class CompareCheck
{
    public static CompareResult Run(string first, string second, string termbasePath, string sourceLanguage, string? targetLanguage,
        string? firstLabel = null, string? secondLabel = null, CancellationToken cancel = default)
    {
        if (Inputs.IsProject(first) || Inputs.IsProject(second))
            throw new CheckException("compare_translations compares two files, not Studio projects: give an .sdlxliff or .tmx file for each translation.");
        var a = AfterCheck.Run(first, termbasePath, sourceLanguage, targetLanguage, cancel);
        var b = AfterCheck.Run(second, termbasePath, sourceLanguage, targetLanguage, cancel);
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
        var findings = new List<CompareFinding>();
        foreach (var (i, j) in pairs.OrderBy(p => p.A))
        {
            cancel.ThrowIfCancellationRequested();
            var fa = byA[i].ToDictionary(f => f.Entry);
            var fb = byB[j].ToDictionary(f => f.Entry);
            foreach (var entry in fa.Keys.Union(fb.Keys).Order())
                findings.Add(new CompareFinding(a.Pairs[i].Location, b.Pairs[j].Location, a.Pairs[i].Source, entry,
                    Side(fa.GetValueOrDefault(entry)), Side(fb.GetValueOrDefault(entry))));
        }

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
        return new CompareResult(first, second, labelA, labelB, termbasePath, a.SourceLanguage, a.TargetLanguage, pairs.Count,
            onlyInFirst, onlyInSecond, entries, findings, uncheckedEntries, readiness);
    }

    /// <summary>A side from its after-check finding; none means the segment is untranslated there.</summary>
    private static CompareSide Side(AfterFinding? f) =>
        f is null ? new CompareSide(null, null, [], null) : new CompareSide(f.Outcome, f.Found, f.Forbidden, f.Target);

    /// <summary>The labels given, or the file names (with "first" and "second" when the names are the same).</summary>
    private static (string, string) Labels(string first, string second, string? firstLabel, string? secondLabel)
    {
        var a = string.IsNullOrWhiteSpace(firstLabel) ? Path.GetFileName(first) : firstLabel.Trim();
        var b = string.IsNullOrWhiteSpace(secondLabel) ? Path.GetFileName(second) : secondLabel.Trim();
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? ($"{a} (first)", $"{b} (second)") : (a, b);
    }
}
