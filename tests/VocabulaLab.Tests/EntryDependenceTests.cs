using VocabulaLab.Checks;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The blind review's difference without each termbase entry's segments, on differences and entries given here.</summary>
public sealed class EntryDependenceTests
{
    private const string Machines = @"C:\Termbases\Machines.ttb", Kitchen = @"C:\Termbases\Kitchen.ttb";

    private static ReviewedEntry Entry(int number, string termbase = Machines) => new(termbase, number, $"term {number} → Term {number}");

    private static (double, IReadOnlyList<ReviewedEntry>) Segment(double difference, params ReviewedEntry[] entries) => (difference, entries);

    private static EntryDependence Of(params (double, IReadOnlyList<ReviewedEntry>)[][] texts) => EntryDependence.Of(texts)!;

    [Fact]
    public void An_entry_that_carries_the_result_stands_out()
    {
        // Four of 40 segments have the entry, and all of the difference: one set of four in 91,390 does as much.
        var d = Of([.. Enumerable.Repeat(Segment(-5, Entry(1)), 4), .. Enumerable.Repeat(Segment(0, Entry(2)), 6), .. Enumerable.Repeat(Segment(0), 30)]);

        Assert.Equal((40, -0.5), (d.Segments, d.Mean));
        Assert.False(EntryDependence.IncludesZero(d.Interval));
        var first = d.Entries[0];
        Assert.Equal((1, 4, 36, 0.0), (first.Entry.Number, first.Segments, first.Left, first.Mean));
        Assert.Equal((0.0, 0.0), first.Interval);
        Assert.Equal(0, first.AsFar);
        Assert.True(d.StandsOut(first) && d.ChangesZero(first));

        // −20 / 34 without the other, as without any six of the 36 segments of 0.
        var second = d.Entries[1];
        Assert.Equal((6, 34), (second.Segments, second.Left));
        Assert.Equal(-20.0 / 34, second.Mean!.Value, 9);
        Assert.False(d.StandsOut(second) || d.ChangesZero(second));
    }

    [Fact]
    public void No_entry_stands_out_when_the_segments_are_alike()
    {
        var d = Of([.. Enumerable.Repeat(Segment(-1, Entry(1)), 5), .. Enumerable.Repeat(Segment(-1, Entry(2)), 5), .. Enumerable.Repeat(Segment(-1), 10)]);

        Assert.All(d.Entries, e => Assert.Equal((5, 15, -1.0, 0.0, (int?)EntryDependence.Sets), (e.Segments, e.Left, e.Mean!.Value, d.Moved(e), e.AsFar)));
        Assert.Empty(d.Named());
    }

    [Fact]
    public void Nothing_is_left_without_an_entry_in_every_segment()
    {
        var d = Of([Segment(-2, Entry(1)), Segment(0, Entry(1), Entry(2)), Segment(1, Entry(1))]);

        Assert.Equal([2, 1], d.Entries.Select(e => e.Entry.Number!.Value));
        Assert.Equal(new WithoutEntry(Entry(1), 3, 0, null, null, null), d.Entries[1]);
        Assert.False(d.StandsOut(d.Entries[1]) || d.ChangesZero(d.Entries[1]));
        Assert.DoesNotContain(d.Entries[1], d.Named());
        Assert.Null(EntryDependence.Of([[]]));
        Assert.Empty(Of([Segment(-2), Segment(1)]).Entries);
    }

    [Fact]
    public void A_segment_is_left_out_with_each_of_its_entries()
    {
        // −4 (1), −2 (1 and 2), 0 (2) and +2: 1 without the first, −1 without the second, which is the mean of all.
        var d = Of([Segment(-4, Entry(1)), Segment(-2, Entry(1), Entry(2)), Segment(0, Entry(2)), Segment(2)]);

        Assert.Equal([(1, 2, 2, 1.0), (2, 2, 2, -1.0)], d.Entries.Select(e => (e.Entry.Number!.Value, e.Segments, e.Left, e.Mean!.Value)));
        // Of the six pairs, −4 and −2 or 0 and 2 move it by 2.
        Assert.InRange(d.Entries[0].AsFar!.Value, 3100, 3560);
        Assert.Equal(EntryDependence.Sets, d.Entries[1].AsFar);
    }

    [Fact]
    public void Random_sets_come_from_the_entrys_own_text()
    {
        // Every segment of the first text is −6, so any one of them does as much as the entry's; one of all six wouldn't.
        var d = Of([Segment(-6, Entry(1)), Segment(-6)], [Segment(0), Segment(0), Segment(0), Segment(0)]);

        var e = Assert.Single(d.Entries);
        Assert.Equal((1, 5, -1.2), (e.Segments, e.Left, e.Mean));
        Assert.Equal(EntryDependence.Sets, e.AsFar);
    }

    [Fact]
    public void An_entry_is_known_by_its_termbase_and_number()
    {
        // The same termbase in two texts, whatever its slashes and case, and the same number in another.
        var d = Of([Segment(-1, Entry(1)), Segment(0)], [Segment(-2, Entry(1, "c:/termbases/MACHINES.ttb")), Segment(3, Entry(1, Kitchen)), Segment(0)]);
        Assert.Equal([1, 2], d.Entries.Select(e => e.Segments).Order());
        Assert.True(d.SeveralTermbases);

        // By its terms where a workbook has no numbers, in that termbase only.
        var older = new ReviewedEntry(Machines, null, Entry(1).Terms);
        d = Of([Segment(-1, older), Segment(0, Entry(1)), Segment(0, Entry(2)), Segment(3, Entry(1, Kitchen) with { Terms = "" }), Segment(1, Entry(2, Kitchen) with { Terms = "" })]);
        Assert.Equal(4, d.Entries.Count);
        Assert.Equal(2, d.Entries.Single(e => e.Entry == Entry(1)).Segments);
    }

    [Fact]
    public void Names_the_five_that_move_the_difference_most()
    {
        var d = Of([.. Enumerable.Range(1, 7).Select(i => Segment(i, Entry(i)))]);

        // Without 1 or 7 the mean moves by 0.5, without 2 or 6 by a third, without 3 or 5 by a sixth, and without 4 not at all.
        Assert.Equal(5, d.Named().Count);
        Assert.Equal([1, 2, 6, 7], d.Named(4).Select(e => e.Entry.Number!.Value).Order());
        Assert.Equal(4, d.Entries[^1].Entry.Number);
        Assert.Equal(6, d.Named(7).Count);
    }

    [Fact]
    public void Random_sets_match_values_worked_out_by_hand()
    {
        // Leaving out three of −4, 0, 0 and 0 leaves the −4, 3 from the mean of −1, once in four; 0 is 1 from it.
        Assert.InRange(Statistics.SetsAsFar([[-4, 0, 0, 0]], [3], -3), 2300, 2700);
        Assert.Equal(1000, Statistics.SetsAsFar([[-4, 0, 0, 0]], [3], 1, sets: 1000));
        // One of each group, from a mean of 3: without 2 and 10 it is 0, and without the two of 0 it is 6, half of the four sets.
        Assert.InRange(Statistics.SetsAsFar([[2, 0], [10, 0]], [1, 1], -3), 4800, 5200);
        Assert.Equal(0, Statistics.SetsAsFar([[2, 0], [10, 0]], [1, 1], 3.1));
        Assert.Equal(Statistics.SetsAsFar([[1, 2, 3, 9]], [2], 1), Statistics.SetsAsFar([[1, 2, 3, 9]], [2], 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Statistics.SetsAsFar([[1, 2]], [2], 1));
    }
}
