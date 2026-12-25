using System.Globalization;

namespace VocabulaLab.Checks;

/// <summary>
/// What one segment has for an entry: the approved (preferred or admitted) term found, otherwise the first forbidden
/// term found, otherwise none (null).  <see cref="Key"/> is the term's words after folding, so that two spellings of a
/// term are one rendering; it is empty for none.
/// </summary>
public sealed record SegmentRendering(string? Term, bool Approved, string Key)
{
    internal static SegmentRendering Of(string? found, IReadOnlyList<string> forbidden, CultureInfo culture)
    {
        var term = found ?? forbidden.FirstOrDefault();
        return new SegmentRendering(term, found is not null, term is null ? "" : DocumentCheck.WordsKey(term, culture));
    }
}

/// <summary>A target term an entry was rendered by, approved or forbidden, and in how many segments; no term for the segments where none was found.</summary>
public sealed record Rendering(string? Term, int Segments, bool Approved);

/// <summary>
/// How an entry was rendered over its translated segments, the most frequent rendering first.  An entry in two or more
/// segments is consistent, mixed or never rendered by an approved term; in one segment there is nothing to compare, so
/// it is none of the three.
/// </summary>
public sealed record EntryConsistency(int Entry, int Segments, IReadOnlyList<Rendering> Renderings)
{
    /// <summary>In two or more segments.</summary>
    public bool Repeated => Segments > 1;

    /// <summary>The same one approved term in every segment.</summary>
    public bool Consistent => Repeated && Renderings is [{ Approved: true }];

    /// <summary>Two approved terms or more, or an approved term in some segments and none in others.</summary>
    public bool Mixed => Repeated && !Consistent && Renderings.Any(r => r.Approved);

    /// <summary>No approved term in any segment.</summary>
    public bool Never => Repeated && !Renderings.Any(r => r.Approved);

    /// <summary>
    /// The sum of the renderings' squared shares (Itagaki et al. 2007): 1 when every segment has the same one, lower the
    /// more evenly they are split.  None found is one rendering, as the wording there isn't known, so the index can be
    /// too high.
    /// </summary>
    public double Index => Renderings.Sum(r => Math.Pow((double)r.Segments / Segments, 2));

    internal static EntryConsistency Of(int entry, IEnumerable<SegmentRendering> segments)
    {
        var renderings = segments.GroupBy(s => (s.Approved, s.Key))
            .Select(g => new Rendering(g.First().Term, g.Count(), g.Key.Approved))
            .OrderByDescending(r => r.Segments).ToList();
        return new EntryConsistency(entry, renderings.Sum(r => r.Segments), renderings);
    }

    /// <summary>Each entry's consistency, in the order the entries come.</summary>
    internal static IReadOnlyList<EntryConsistency> OfEach(IEnumerable<(int Entry, SegmentRendering Rendering)> segments) =>
        segments.GroupBy(s => s.Entry).Select(g => Of(g.Key, g.Select(s => s.Rendering))).ToList();
}
