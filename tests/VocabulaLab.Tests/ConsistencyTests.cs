using System.Globalization;
using VocabulaLab.Checks;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The three groups an entry in two or more segments can be in, and the consistency index, against values worked out by hand.</summary>
public sealed class ConsistencyTests
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private static SegmentRendering Approved(string term) => SegmentRendering.Of(term, [], German);
    private static SegmentRendering Forbidden(string term) => SegmentRendering.Of(null, [term], German);
    private static SegmentRendering None => SegmentRendering.Of(null, [], German);

    private static EntryConsistency Of(params (SegmentRendering Rendering, int Segments)[] renderings) =>
        EntryConsistency.Of(1, renderings.SelectMany(r => Enumerable.Repeat(r.Rendering, r.Segments)));

    /// <summary>Consistent, mixed, never: at most one of them.</summary>
    private static (bool Consistent, bool Mixed, bool Never) Group(EntryConsistency c) => (c.Consistent, c.Mixed, c.Never);

    [Fact]
    public void One_approved_term_throughout_is_consistent()
    {
        var c = Of((Approved("Drucker"), 3));
        Assert.Equal((true, false, false), Group(c));
        Assert.Equal(1, c.Index, 6);
    }

    [Fact]
    public void An_approved_term_in_some_segments_and_none_in_others_is_mixed()
    {
        var c = Of((None, 1), (Approved("Drucker"), 2));
        Assert.Equal((false, true, false), Group(c));
        // (2/3)² + (1/3)²
        Assert.Equal(5.0 / 9, c.Index, 6);
        Assert.Equal([new Rendering("Drucker", 2, true), new Rendering(null, 1, false)], c.Renderings);
    }

    [Fact]
    public void Two_approved_terms_are_mixed()
    {
        var c = Of((Approved("Netzkabel"), 2), (Approved("Stromkabel"), 2));
        Assert.Equal((false, true, false), Group(c));
        Assert.Equal(0.5, c.Index, 6);
    }

    [Fact]
    public void A_forbidden_term_in_some_segments_is_mixed_and_a_rendering_of_its_own()
    {
        var c = Of((Approved("Drucker"), 11), (None, 10), (Forbidden("Printer"), 1));
        Assert.Equal((false, true, false), Group(c));
        // (11² + 10² + 1²) / 22²
        Assert.Equal(222.0 / 484, c.Index, 6);
        Assert.Equal([("Drucker", true), (null, false), ("Printer", false)], c.Renderings.Select(r => (r.Term, r.Approved)));
    }

    [Fact]
    public void An_approved_term_counts_before_a_forbidden_one_in_the_same_segment()
    {
        var both = SegmentRendering.Of("Drucker", ["Printer"], German);
        Assert.Equal(("Drucker", true), (both.Term, both.Approved));
        Assert.True(Of((Approved("Drucker"), 1), (both, 1)).Consistent);
    }

    [Fact]
    public void An_entry_without_an_approved_term_in_any_segment_is_neither()
    {
        Assert.Equal((false, false, true), Group(Of((None, 2))));
        Assert.Equal((false, false, true), Group(Of((Forbidden("Printer"), 2))));
        Assert.Equal((false, false, true), Group(Of((None, 1), (Forbidden("Printer"), 1))));
    }

    [Fact]
    public void An_entry_in_one_segment_isnt_counted()
    {
        Assert.Equal((false, false, false), Group(Of((Approved("Drucker"), 1))));
        Assert.Equal((false, false, false), Group(Of((None, 1))));
    }

    [Fact]
    public void Spellings_of_one_term_are_one_rendering()
    {
        var c = Of((Approved("E-Mail"), 1), (Approved("E Mail"), 1), (Approved("e-mail"), 1));
        Assert.True(c.Consistent);
        Assert.Equal(new Rendering("E-Mail", 3, true), Assert.Single(c.Renderings));
    }
}
