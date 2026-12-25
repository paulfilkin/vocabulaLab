namespace VocabulaLab.Checks;

/// <summary>
/// An entry over the pairs compared: its source terms, how many pairs it is in, and in how many more of them the second
/// translation has the preferred term than the first (below 0, in how many fewer).
/// </summary>
public sealed record EntryChange(int Entry, IReadOnlyList<string> SourceTerms, int Pairs, int Net);

/// <summary>
/// The change in the preferred term's share taken by entry, as the segments one entry is in aren't separate evidence
/// (#77): every entry in the pairs translated on both sides, the 95% interval in points from resampling entries, each
/// with all its pairs, and the exact sign-flip test on their net changes.  Several runs are added together entry by
/// entry first.  There is no interval with one entry only, and neither interval nor test when no entry changed.
/// </summary>
public sealed record EntryEffect(IReadOnlyList<EntryChange> Entries, int Runs, (double Low, double High)? Interval, double? P)
{
    /// <summary>With five entries changed, all in one direction, p is 2 of the 2⁵ sign patterns, 0.0625; six are the fewest that can give less than 0.05.</summary>
    public const int FewestToTell = 6;

    public int Pairs => Entries.Sum(e => e.Pairs);

    /// <summary>The entries with a net change, the largest first.</summary>
    public IReadOnlyList<EntryChange> Changed { get; } =
        Entries.Where(e => e.Net != 0).OrderByDescending(e => Math.Abs(e.Net)).ThenBy(e => e.Entry).ToList();

    /// <summary>The change in the share over all the pairs, in points; null without pairs.</summary>
    public double? Change => Pairs == 0 ? null : 100.0 * Entries.Sum(e => e.Net) / Pairs;

    /// <summary>An entry's part of the change, in points: the parts add up to <see cref="Change"/>.</summary>
    public double Part(EntryChange entry) => 100.0 * entry.Net / Pairs;

    /// <summary>Entries changed, but too few for the test to reach p = 0.05.</summary>
    public bool TooFew => Changed.Count is > 0 and < FewestToTell;

    /// <summary>The test gives p below 0.05.  The test decides, not the interval, which can leave out 0 when few entries changed.</summary>
    public bool Shown => P < 0.05;

    internal static EntryEffect Of(IReadOnlyList<EntryChange> entries, int runs) => new(entries, runs,
        Statistics.BootstrapEntries(entries.Select(e => (e.Pairs, e.Net)).ToList()), Statistics.SignFlip(entries.Select(e => e.Net)));

    /// <summary>One comparison, or a run's comparisons added together.</summary>
    internal static EntryEffect Of(IReadOnlyList<CompareResult> results)
    {
        var terms = results.SelectMany(r => r.Entries).GroupBy(e => e.Entry).ToDictionary(g => g.Key, g => g.First().SourceTerms);
        // In entry order, so the same translations give the same resamples.
        return Of(results.SelectMany(r => r.TranslatedOnBoth()).GroupBy(f => f.Entry).OrderBy(g => g.Key)
            .Select(g => new EntryChange(g.Key, terms[g.Key], g.Count(), g.Count(f => f.Second.Rank == 3) - g.Count(f => f.First.Rank == 3))).ToList(), results.Count);
    }
}
