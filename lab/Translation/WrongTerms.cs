using System.Globalization;
using Vocabula.Terminology.Search.Stemming;
using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>An entry, and the one whose target terms it is sent with when it is wrong.</summary>
public sealed record GivenTerms(int Entry, int From);

/// <summary>The wrong entries of one run, which is given by its number.</summary>
public sealed record WrongInRun(int Run, IReadOnlyList<int> Entries);

/// <summary>
/// A condition's wrong entries as <c>run.json</c> has them: the draw's seed, the share in per cent, the entries in the
/// text, how many of them are wrong in each run and how many short of the share that is, as too few have another entry to
/// take terms from, whose terms each one is sent with, and those of each run.
/// </summary>
public sealed record WrongRecord(int Seed, int Share, int InText, int Wrong, int Missing, IReadOnlyList<GivenTerms> Given, IReadOnlyList<WrongInRun> Runs);

/// <summary>
/// The entries of the conditions <c>wrong10</c>, <c>wrong25</c> and <c>wrong50</c> (#95): a share of those found in the
/// text is sent with the target terms of another entry, in memory only.  An entry has the same wrong terms whenever it is
/// wrong, from an entry that is in none of its segments, when neither of the two has a target term that is, or has inside
/// it, one of the other's.
/// <para>
/// Every run has another set, as the same few in all of them would be too few for the test by entry.  The entries are in a
/// random order; each run starts further on in it, evenly spaced over the runs, and takes the share from there, so in
/// every run the entries of a smaller share are among those of a larger one.
/// </para>
/// </summary>
public sealed class WrongTerms
{
    private readonly int _runs;
    private readonly IReadOnlyList<int> _order;
    private readonly IReadOnlyDictionary<int, SegmentTerm> _from;

    private WrongTerms(int seed, int runs, int inText, IReadOnlyList<int> order, IReadOnlyDictionary<int, SegmentTerm> from) =>
        (Seed, _runs, InText, _order, _from) = (seed, runs, inText, order, from);

    public int Seed { get; }

    /// <summary>The entries found in the text, which the shares are of.</summary>
    public int InText { get; }

    /// <summary>The entries found in the text that can be wrong, as there is another one to take terms from.</summary>
    public int CanBeWrong => _order.Count;

    /// <summary>
    /// Puts the entries found in the text in their order and draws the one each takes its terms from, one that no other
    /// entry has while there is one.  The same seed gives the same draw, whichever shares are asked for.
    /// </summary>
    internal static WrongTerms Draw(IReadOnlyList<UnrelatedTerms.Candidate> entries, int runs, int seed, CultureInfo targetCulture,
        Stemmer? targetStemmer, CancellationToken cancel)
    {
        var random = new Random(seed);
        var related = new UnrelatedTerms.Related(entries, targetCulture, targetStemmer);
        var found = Enumerable.Range(0, entries.Count).Where(e => entries[e].Segments.Count > 0).ToArray();
        random.Shuffle(found);

        var order = new List<int>();
        var from = new Dictionary<int, SegmentTerm>();
        var taken = new HashSet<int>();
        foreach (var e in found)
        {
            cancel.ThrowIfCancellationRequested();
            var others = Enumerable.Range(0, entries.Count).Where(o => !entries[o].Segments.Overlaps(entries[e].Segments) && !related.To(e).Contains(o)).ToLookup(taken.Contains);

            // One at random that has no target term inside one of this entry's.
            int? Pick(List<int> pool)
            {
                while (pool.Count > 0)
                {
                    var at = random.Next(pool.Count);
                    if (!related.To(pool[at]).Contains(e)) return pool[at];
                    pool.RemoveAt(at);
                }
                return null;
            }
            if ((Pick(others[false].ToList()) ?? Pick(others[true].ToList())) is not { } other) continue;
            taken.Add(other);
            order.Add(entries[e].Term.Entry);
            from[entries[e].Term.Entry] = entries[other].Term;
        }
        return new WrongTerms(seed, runs, found.Length, order, from);
    }

    /// <summary>A share of the entries in the text, rounded, and at least one.</summary>
    private int Asked(int share) => Math.Max(1, (InText * share + 50) / 100);

    /// <summary>The entries that are wrong in a run, by its number, for a share in per cent.</summary>
    internal IReadOnlySet<int> In(int run, int share)
    {
        var first = (run - 1) * _order.Count / _runs;
        return Enumerable.Range(first, Math.Min(Asked(share), _order.Count)).Select(i => _order[i % _order.Count]).ToHashSet();
    }

    /// <summary>
    /// The first entries of the order, as many as asked for or as there are, each with the entry it takes its terms from: in
    /// a draw for one run, a share's entries are the first ones too.
    /// </summary>
    internal IReadOnlyList<(int Entry, SegmentTerm From)> First(int count) => _order.Take(count).Select(e => (e, _from[e])).ToList();

    /// <summary>A segment's terms with those of the wrong entries replaced.</summary>
    internal IReadOnlyList<SegmentTerm> Replace(IReadOnlyList<SegmentTerm> terms, IReadOnlySet<int> wrong) =>
        terms.Select(t => wrong.Contains(t.Entry) ? _from[t.Entry] with { Entry = t.Entry, Source = t.Source } : t).ToList();

    public WrongRecord Record(int share)
    {
        var runs = Enumerable.Range(1, _runs).Select(r => new WrongInRun(r, In(r, share).Order().ToList())).ToList();
        var each = runs[0].Entries.Count;
        return new WrongRecord(Seed, share, InText, each, Asked(share) - each,
            runs.SelectMany(r => r.Entries).Distinct().Order().Select(e => new GivenTerms(e, _from[e].Entry)).ToList(), runs);
    }
}
