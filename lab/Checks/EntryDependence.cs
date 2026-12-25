using System.Globalization;

namespace VocabulaLab.Checks;

/// <summary>
/// A termbase entry in a reviewed segment: its termbase's path, its number (null when the workbook has only its terms)
/// and its terms as the Review sheet has them.
/// </summary>
public sealed record ReviewedEntry(string Termbase, int? Number, string Terms);

/// <summary>
/// A blind review's difference without the segments of one entry: how many segments it is in and how many are left, the
/// mean difference over those with its 95% interval, and how many of <see cref="EntryDependence.Sets"/> random sets of
/// as many segments, from the same texts, move the mean at least as far.  No figures when nothing is left.
/// </summary>
public sealed record WithoutEntry(ReviewedEntry Entry, int Segments, int Left, double? Mean, (double Low, double High)? Interval, int? AsFar);

/// <summary>
/// Whether a blind review's result depends on one termbase entry (#78): the mean difference and its interval over all the
/// scored segments, and without each entry's in turn, the entries that move the mean most first.
/// </summary>
public sealed record EntryDependence(int Segments, double Mean, (double Low, double High) Interval, IReadOnlyList<WithoutEntry> Entries)
{
    /// <summary>The random sets each entry is compared with, and how few of them may move the mean as far for it to stand out: 1 in 100.</summary>
    public const int Sets = CompareReview.Resamples, Few = Sets / 100;

    private const double Rounding = 1e-9;

    /// <summary>How far the mean moves without the entry; 0 when nothing is left without it.</summary>
    public double Moved(WithoutEntry e) => e.Mean is { } mean && Math.Abs(mean - Mean) >= Rounding ? mean - Mean : 0;

    /// <summary>Fewer than 1 in 100 random sets move the mean as far, so the entry's segments differ from the others.</summary>
    public bool StandsOut(WithoutEntry e) => e.AsFar < Few;

    /// <summary>The interval includes 0 without the entry and not with it, or the other way round.</summary>
    public bool ChangesZero(WithoutEntry e) => e.Interval is { } i && IncludesZero(i) != IncludesZero(Interval);

    public static bool IncludesZero((double Low, double High) interval) => interval.Low <= Rounding && interval.High >= -Rounding;

    /// <summary>The entries to name: those that move the mean most, those that stand out, and those that change whether the interval includes 0.</summary>
    public IReadOnlyList<WithoutEntry> Named(int top = 5) =>
        Entries.Where((e, i) => (i < top && Moved(e) != 0) || StandsOut(e) || ChangesZero(e)).ToList();

    /// <summary>The entries come from more than one termbase, so their numbers need its name.</summary>
    public bool SeveralTermbases => Entries.Select(e => Base(e.Entry)).Distinct().Count() > 1;

    private static string Base(ReviewedEntry e) => e.Termbase.Replace('\\', '/').ToUpperInvariant();

    /// <summary>
    /// From the scored segments of each text, their differences and entries.  An entry is known by its termbase and
    /// number, or by its terms in a termbase whose workbooks don't all have numbers.  Null without segments.
    /// </summary>
    internal static EntryDependence? Of(IReadOnlyList<IReadOnlyList<(double Difference, IReadOnlyList<ReviewedEntry> Entries)>> texts)
    {
        var all = texts.SelectMany(t => t).ToList();
        var differences = texts.Select(t => t.Select(s => s.Difference).ToList()).ToList();
        if (CompareReview.BootstrapWithin(differences) is not { } interval) return null;
        var mean = all.Average(s => s.Difference);

        var byTerms = all.SelectMany(s => s.Entries).Where(e => e.Number is null).Select(Base).ToHashSet();
        (string, string) Id(ReviewedEntry e) => (Base(e), e.Number is { } n && !byTerms.Contains(Base(e)) ? n.ToString(CultureInfo.InvariantCulture) : e.Terms);
        var ids = texts.Select(t => t.Select(s => s.Entries.Select(Id).ToHashSet()).ToList()).ToList();

        var entries = all.SelectMany(s => s.Entries).GroupBy(Id).Select(g =>
        {
            var entry = g.FirstOrDefault(e => e.Number is not null) ?? g.First();
            var rest = differences.Select((t, i) => t.Where((_, j) => !ids[i][j].Contains(g.Key)).ToList()).ToList();
            var left = rest.Sum(t => t.Count);
            if (left == 0) return new WithoutEntry(entry, all.Count, 0, null, null, null);
            var without = rest.Sum(t => t.Sum()) / left;
            return new WithoutEntry(entry, all.Count - left, left, without, CompareReview.BootstrapWithin(rest),
                Statistics.SetsAsFar(differences, differences.Select((t, i) => t.Count - rest[i].Count).ToList(), without - mean));
        }).ToList();
        var result = new EntryDependence(all.Count, mean, interval, entries);
        return result with { Entries = entries.OrderByDescending(e => Math.Abs(result.Moved(e))).ThenBy(e => e.AsFar ?? int.MaxValue).ToList() };
    }
}
