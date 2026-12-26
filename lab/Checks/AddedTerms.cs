using System.Globalization;
using Vocabula.Terminology.Exchange;
using Vocabula.Terminology.Search.Stemming;

namespace VocabulaLab.Checks;

/// <summary>
/// A preferred target term as the count of added terms takes it: its words (<see cref="DocumentCheck.WordsKey"/>), the
/// term, and the entries that have it as a preferred or admitted term, with all their source terms.
/// </summary>
public sealed record AddedTerm(string Key, string Term, IReadOnlyList<int> Entries, IReadOnlyList<string> SourceTerms);

/// <summary>
/// A segment whose target has a preferred term that its source doesn't account for: the segment's place in
/// <see cref="AfterCheckResult.Pairs"/>, how often the source has the term's source terms and the target the term, and
/// the forms found.  <see cref="Inflected"/> when none of them is the term as it is.
/// </summary>
public sealed record AddedPlace(int Segment, AddedTerm Term, int InSource, int InTarget, IReadOnlyList<string> Found, bool Inflected)
{
    /// <summary>The source has the term, but less often than the target; otherwise the source doesn't have it, and the term is added.</summary>
    public bool Extra => InSource > 0;
}

/// <summary>How many places a translation has where a term is added, and where it is extra.</summary>
public sealed record AddedCounts(int Added, int Extra)
{
    public int All => Added + Extra;

    internal static AddedCounts Of(IEnumerable<AddedPlace?> places)
    {
        var list = places.OfType<AddedPlace>().ToList();
        return new AddedCounts(list.Count(p => !p.Extra), list.Count(p => p.Extra));
    }
}

/// <summary>A place in a segment translated on both sides, and what each side has there; null for a side that doesn't have it.</summary>
public sealed record ComparedPlace(int Segment, ComparePair Pair, AddedPlace? First, AddedPlace? Second)
{
    // Both sides have the same source, so the term is added, or extra, on both.
    private AddedPlace Either => First ?? Second!;

    public AddedTerm Term => Either.Term;
    public bool Extra => Either.Extra;
    public int InSource => Either.InSource;
}

/// <summary>
/// The places of two translations and of the reference, over the segments translated in all three, and how many are
/// translated in the two, <paramref name="Compared"/>.
/// </summary>
public sealed record AddedBeside(int Segments, int Compared, AddedCounts First, AddedCounts Second, AddedCounts Reference);

/// <summary>
/// The preferred terms a translation has where its source doesn't have them (#92).  The term check asks whether a term is
/// used where the source has it; this counts the other direction, over every translated segment: a term is <b>added</b>
/// when none of its source terms is in the segment, and <b>extra</b> when the target has it more often than the source
/// has them.  They are places to look at, not errors.
/// <para>
/// Each term counts once in a segment.  Entries that share a term are taken together, and a term inside an approved term
/// of another entry whose source term is in the segment is that entry's, and isn't counted.
/// </para>
/// </summary>
internal static class AddedTerms
{
    /// <summary>An entry that can be checked: its target terms, its source terms, and the segments one of them is in.</summary>
    internal sealed record Checkable(TranslationTestItem Item, IReadOnlyList<string> SourceTerms, IReadOnlySet<int> Segments)
    {
        public IEnumerable<string> Approved => Item.Preferred.Concat(Item.Admitted);
    }

    /// <summary>
    /// The places, in the order of the segments, then of the entries.  <paramref name="segments"/> are the translated ones,
    /// each with its place in the document; the entries' segments are places in that list.
    /// </summary>
    public static List<AddedPlace> Find(IReadOnlyList<Checkable> entries, IReadOnlyList<(int Place, string Source, string Target)> segments,
        CultureInfo sourceCulture, Stemmer? sourceStemmer, CultureInfo targetCulture, Stemmer? targetStemmer, CancellationToken cancel)
    {
        var targets = segments.Select(s => s.Target).ToList();
        var postings = DocumentCheck.Index(targets, targetCulture, targetStemmer);
        var owners = entries.SelectMany(e => e.Approved.Select(t => (Key: DocumentCheck.WordsKey(t, targetCulture), Entry: e)))
            .GroupBy(x => x.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Select(x => x.Entry).Distinct().ToList(), StringComparer.Ordinal);
        var inSegment = entries.SelectMany(e => e.Segments.Select(i => (i, e))).ToLookup(x => x.i, x => x.e);

        var places = new List<(int Segment, int Order, AddedPlace Place)>();
        var terms = entries.SelectMany(e => e.Item.Preferred).DistinctBy(t => DocumentCheck.WordsKey(t, targetCulture), StringComparer.Ordinal).ToList();
        for (var order = 0; order < terms.Count; order++)
        {
            cancel.ThrowIfCancellationRequested();
            var key = DocumentCheck.WordsKey(terms[order], targetCulture);
            var (exact, inflected) = DocumentCheck.Find(terms[order], targets, postings, targetCulture, targetStemmer);
            if (exact.Count + inflected.Count == 0) continue;
            var shared = owners[key];
            var term = new AddedTerm(key, terms[order], shared.Select(e => e.Item.Entry).ToList(), shared.SelectMany(e => e.SourceTerms).Distinct(StringComparer.Ordinal).ToList());
            foreach (var i in exact.Concat(inflected))
            {
                var (place, source, target) = segments[i];
                // The search of the source has been made already: only a segment it found the term in has any to count.
                var inSource = shared.Any(e => e.Segments.Contains(i)) ? Spans(source, term.SourceTerms, sourceCulture, sourceStemmer).Count : 0;
                var found = Spans(target, [term.Term], targetCulture, targetStemmer);
                if (found.Count <= inSource) continue;
                var others = inSegment[i].Where(e => !shared.Contains(e)).SelectMany(e => Spans(target, e.Approved, targetCulture, targetStemmer)).ToList();
                var free = found.Where(f => !others.Any(o => o.Start <= f.Start && o.End >= f.End)).ToList();
                if (free.Count <= inSource) continue;
                places.Add((i, order, new AddedPlace(place, term, inSource, free.Count,
                    free.Select(f => target[f.Start..f.End]).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), !free.Any(f => f.AsItIs))));
            }
        }
        return places.OrderBy(p => p.Segment).ThenBy(p => p.Order).Select(p => p.Place).ToList();
    }

    /// <summary>
    /// Where any of the terms is in a text, as it is or inflected, none overlapping: at one place the longest counts, so
    /// two of an entry's terms in the same words are one.
    /// </summary>
    private static List<(int Start, int End, bool AsItIs)> Spans(string text, IEnumerable<string> terms, CultureInfo culture, Stemmer? stemmer)
    {
        var all = new List<(int Start, int End, bool AsItIs)>();
        foreach (var term in terms)
        {
            all.AddRange(DocumentCheck.Occurrences(text, term, culture, DocumentCheck.AsItIs(term, culture)).Select(o => (o.Start, o.End, true)));
            if (stemmer is not null) all.AddRange(DocumentCheck.Occurrences(text, term, culture, stemmer).Select(o => (o.Start, o.End, false)));
        }
        var spans = new List<(int Start, int End, bool AsItIs)>();
        foreach (var o in all.OrderBy(o => o.Start).ThenByDescending(o => o.End).ThenByDescending(o => o.AsItIs))
            if (spans.Count == 0 || o.Start >= spans[^1].End) spans.Add(o);
        return spans;
    }
}

/// <summary>A count of places over the runs: the baseline's, the condition's and the change in each run.</summary>
public sealed record AddedFigure(string Name, Spread First, Spread Second, Spread Change);

/// <summary>
/// How many places, on average, only one of two translations has: of the second and not the first, of the first and not
/// the second, and of one of two runs of the first, and of the second.  Null for a condition with one run.
/// </summary>
public sealed record AddedOnly(double Second, double First, double? WithinFirst, double? WithinSecond);

/// <summary>A place over the runs: a segment and a term, how many runs of the baseline and of the condition have it, and one of them.</summary>
public sealed record PlaceOverRuns(ComparedPlace Place, int First, int Second, IReadOnlyList<string> Found, bool Inflected);

/// <summary>
/// The entries sent to a condition that have nothing to do with their segments (#93), over the runs: how many in a run, in
/// the segments translated on both sides, and how many of them each side has the preferred term of there.  The side that
/// wasn't sent them has those that turn up by themselves.
/// </summary>
public sealed record UnrelatedUse(string Condition, Spread Sent, Spread First, Spread Second)
{
    /// <summary>From the entries drawn for each segment, by its number in the run.  A term is used where it is one of the places of <see cref="AddedTerms"/>.</summary>
    internal static UnrelatedUse Of(string condition, IReadOnlyDictionary<int, IReadOnlySet<int>> drawn, IReadOnlyList<CompareResult> runs)
    {
        // A run's files have every segment in order, translated or not, so a segment's place gives its number.
        static int Number(int place) => place + 1;
        int Sent(CompareResult r) => r.Pairs.Index().Where(p => p.Item.Translated).Sum(p => drawn.TryGetValue(Number(p.Index), out var sent) ? sent.Count : 0);
        int Used(CompareResult r, bool first) => r.Added.Where(p => (first ? p.First : p.Second) is not null && drawn.ContainsKey(Number(p.Segment)))
            .SelectMany(p => p.Term.Entries.Where(drawn[Number(p.Segment)].Contains).Select(e => (p.Segment, e))).Distinct().Count();
        Spread Over(Func<CompareResult, int> count) => Spread.Of(runs.Select(r => (double?)count(r)))!;
        return new UnrelatedUse(condition, Over(Sent), Over(r => Used(r, first: true)), Over(r => Used(r, first: false)));
    }
}

/// <summary>The added and extra terms of a comparison over its runs, the places that the condition has in the most runs more than its baseline first.</summary>
public sealed record AddedOverRuns(IReadOnlyList<AddedFigure> Figures, AddedOnly Only, IReadOnlyList<PlaceOverRuns> Places)
{
    internal static AddedOverRuns Of(IReadOnlyList<CompareResult> runs)
    {
        var counts = runs.Select(r => (First: r.AddedIn(first: true), Second: r.AddedIn(first: false))).ToList();
        AddedFigure Figure(string name, Func<AddedCounts, int> count) => new(name, Mean(counts.Select(c => (double)count(c.First)))!,
            Mean(counts.Select(c => (double)count(c.Second)))!, Mean(counts.Select(c => (double)count(c.Second) - count(c.First)))!);

        var first = runs.Select(r => new Version(r, first: true)).ToList();
        var second = runs.Select(r => new Version(r, first: false)).ToList();
        var only = new AddedOnly(second.Zip(first).Average(p => p.First.NotIn(p.Second)), first.Zip(second).Average(p => p.First.NotIn(p.Second)), Within(first), Within(second));

        var places = runs.SelectMany(r => r.Added).GroupBy(p => (p.Pair.FirstLocation, p.Term.Key)).Select(g =>
        {
            // A run of the condition for the text shown, as that is the side the place is looked up for.
            var sides = g.SelectMany(p => new[] { p.Second, p.First }).OfType<AddedPlace>().ToList();
            return new PlaceOverRuns(g.FirstOrDefault(p => p.Second is not null) ?? g.First(), g.Count(p => p.First is not null), g.Count(p => p.Second is not null),
                sides.SelectMany(s => s.Found).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), sides.All(s => s.Inflected));
        }).OrderByDescending(p => p.Second - p.First).ThenByDescending(p => p.Second).ThenBy(p => p.Place.Segment).ThenBy(p => p.Place.Term.Entries[0]).ToList();
        return new AddedOverRuns([Figure("Added", c => c.Added), Figure("Extra", c => c.Extra)], only, places);
    }

    private static Spread? Mean(IEnumerable<double> values) => Spread.Of(values.Select(v => (double?)v));

    /// <summary>For every two runs of one condition, the places one has and the other hasn't, the mean of the two.</summary>
    private static double? Within(List<Version> runs)
    {
        var pairs = runs.SelectMany((a, i) => runs.Skip(i + 1).Select(b => (a.NotIn(b) + b.NotIn(a)) / 2.0)).ToList();
        return pairs.Count == 0 ? null : pairs.Average();
    }

    /// <summary>One translation's places, and the segments it was compared in.</summary>
    private sealed class Version(CompareResult result, bool first)
    {
        private readonly HashSet<(string Location, string Term)> _places =
            result.Added.Where(p => (first ? p.First : p.Second) is not null).Select(p => (p.Pair.FirstLocation, p.Term.Key)).ToHashSet();
        private readonly HashSet<string> _segments = result.Pairs.Where(p => p.Translated).Select(p => p.FirstLocation).ToHashSet(StringComparer.Ordinal);

        /// <summary>The places that another translation doesn't have, in the segments compared in both.</summary>
        public int NotIn(Version other) => _places.Count(p => other._segments.Contains(p.Location) && !other._places.Contains(p));
    }
}
