using System.Globalization;
using System.Text.Json.Serialization;
using Vocabula.Terminology.Search.Stemming;
using VocabulaLab.Checks;

namespace VocabulaLab.Translation;

/// <summary>The entries drawn for a segment, which is given by its number in the run.</summary>
public sealed record DrawnEntries(int Segment, IReadOnlyList<int> Entries);

/// <summary>
/// A draw as <c>run.json</c> has it: its seed, the entries it needed, how many of them are missing and in how many
/// segments, as there were too few to draw from, and the entries drawn for each segment.
/// </summary>
public sealed record DrawRecord(int Seed, int Needed, int Missing, int SegmentsShort, IReadOnlyList<DrawnEntries> Segments)
{
    [JsonIgnore]
    public int Drawn => Needed - Missing;
}

/// <summary>
/// The terms of the condition <c>unrelated</c> (#93): for each segment as many entries as are found in it, drawn at
/// random from those that have nothing to do with the request it is sent in.  An entry is left out of a request's draw
/// when it is found in one of its segments, as the model would have the right term after all, or when one of its target
/// terms is, or has inside it, a target term of an entry that is.
/// </summary>
internal static class UnrelatedTerms
{
    /// <summary>An entry that can be sent, as it is sent when its source term isn't in the segment, and the places of the segments it is found in.</summary>
    internal sealed record Candidate(SegmentTerm Term, IReadOnlySet<int> Segments);

    /// <summary>
    /// Draws for each of the <paramref name="segments"/> segments, which are sent in requests of <paramref name="batchSize"/>;
    /// returns the draw and each segment's terms, in the entries' order as in <c>with</c>.  The same seed draws the same
    /// entries; a random one otherwise.
    /// </summary>
    public static (DrawRecord Record, IReadOnlyList<IReadOnlyList<SegmentTerm>> Terms) Draw(IReadOnlyList<Candidate> entries, int segments,
        int batchSize, int? seed, CultureInfo targetCulture, Stemmer? targetStemmer, CancellationToken cancel)
    {
        var used = seed ?? Random.Shared.Next();
        var random = new Random(used);

        var found = Enumerable.Range(0, segments).Select(_ => new List<int>()).ToList();
        foreach (var (e, entry) in entries.Index())
            foreach (var i in entry.Segments) found[i].Add(e);

        var targets = entries.SelectMany((entry, e) => TargetsOf(entry).Select(t => (Entry: e, Text: t))).ToList();
        var texts = targets.Select(t => t.Text).ToList();
        var postings = DocumentCheck.Index(texts, targetCulture, targetStemmer);
        var related = new Dictionary<int, HashSet<int>>();

        // An entry and those with one of its target terms, as it is, inflected or inside a longer term.
        HashSet<int> Related(int e)
        {
            if (related.TryGetValue(e, out var known)) return known;
            var set = new HashSet<int> { e };
            foreach (var term in TargetsOf(entries[e]))
            {
                var (exact, inflected) = DocumentCheck.Find(term, texts, postings, targetCulture, targetStemmer);
                set.UnionWith(exact.Concat(inflected).Select(t => targets[t].Entry));
            }
            return related[e] = set;
        }

        var terms = new List<IReadOnlyList<SegmentTerm>>();
        var drawn = new List<DrawnEntries>();
        int needed = 0, missing = 0, segmentsShort = 0;
        foreach (var request in Enumerable.Range(0, segments).Chunk(batchSize))
        {
            cancel.ThrowIfCancellationRequested();
            var barred = request.SelectMany(i => found[i]).Distinct().SelectMany(Related).ToHashSet();
            var pool = Enumerable.Range(0, entries.Count).Where(e => !barred.Contains(e)).ToArray();
            foreach (var i in request)
            {
                var take = Math.Min(found[i].Count, pool.Length);
                needed += found[i].Count;
                missing += found[i].Count - take;
                if (take < found[i].Count) segmentsShort++;
                // The first places of a shuffle, as far as they are needed.
                for (var k = 0; k < take; k++)
                {
                    var other = random.Next(k, pool.Length);
                    (pool[k], pool[other]) = (pool[other], pool[k]);
                }
                var sent = pool.Take(take).Order().Select(e => entries[e].Term).ToList();
                terms.Add(sent);
                if (sent.Count > 0) drawn.Add(new DrawnEntries(i + 1, sent.Select(t => t.Entry).ToList()));
            }
        }
        return (new DrawRecord(used, needed, missing, segmentsShort, drawn), terms);
    }

    private static IEnumerable<string> TargetsOf(Candidate entry) => entry.Term.Preferred.Concat(entry.Term.Admitted).Concat(entry.Term.DoNotUse);
}
