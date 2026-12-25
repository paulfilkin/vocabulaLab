using VocabulaLab.Checks;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>The change by entry: the interval from resampling entries and the exact sign-flip test, against values worked out by hand.</summary>
public sealed class EntryEffectTests
{
    /// <summary>Entries numbered from 1 with their pairs and net changes.</summary>
    private static EntryEffect Effect(params (int Pairs, int Net)[] entries) =>
        EntryEffect.Of(entries.Select((e, i) => new EntryChange(i + 1, [$"term {i + 1}"], e.Pairs, e.Net)).ToList(), 1);

    private static string Lines(EntryEffect e) => string.Join("\n", Report.EntryLines(e));

    [Fact]
    public void The_test_counts_the_sign_patterns_at_least_as_far_from_0()
    {
        // 3, -1 and 2 add up to 4; the eight patterns give 6, 4, 2, 0, 0, -2, -4 and -6: four are as far from 0.
        Assert.Equal(0.5, Statistics.SignFlip([3, -1, 2])!.Value, 12);
        // 5 and 1: 6, 4, -4 and -6.
        Assert.Equal(0.5, Statistics.SignFlip([5, 1])!.Value, 12);
        Assert.Equal(1, Statistics.SignFlip([5, -1])!.Value, 12);
        Assert.Equal(1, Statistics.SignFlip([2, -2])!.Value, 12);
        Assert.Equal(1, Statistics.SignFlip([3])!.Value, 12);
    }

    [Fact]
    public void Changes_of_0_are_left_out_of_the_test()
    {
        Assert.Equal(Statistics.SignFlip([3, -1, 2]), Statistics.SignFlip([0, 3, 0, -1, 2, 0]));
        Assert.Null(Statistics.SignFlip([0, 0]));
        Assert.Null(Statistics.SignFlip([]));
    }

    [Fact]
    public void Changes_of_one_pair_each_give_the_sign_test()
    {
        int[] changes = [1, 1, 1, 1, 1, 1, 1, -1, -1, -1];
        Assert.Equal(CompareReview.SignTest(3, 7)!.Value, Statistics.SignFlip(changes)!.Value, 12);
    }

    [Fact]
    public void The_test_matches_trying_every_pattern()
    {
        var random = new Random(7);
        for (var n = 1; n <= 12; n++)
        {
            var changes = Enumerable.Range(0, n).Select(_ => random.Next(-9, 10)).ToArray();
            if (changes.All(c => c == 0)) continue;
            var observed = Math.Abs(changes.Sum());
            var far = Enumerable.Range(0, 1 << n).Count(p => Math.Abs(changes.Select((c, i) => (p >> i & 1) == 0 ? c : -c).Sum()) >= observed);
            Assert.Equal((double)far / (1 << n), Statistics.SignFlip(changes)!.Value, 12);
        }
    }

    [Fact]
    public void The_interval_resamples_entries_with_all_their_pairs()
    {
        // Two entries: the first twice gives 2 of 2, both give 1 of 5, the second twice -2 of 6, each at least a quarter of the time.
        var (low, high) = Statistics.BootstrapEntries([(2, 2), (3, -1)])!.Value;
        Assert.Equal(-100.0 / 3, low, 9);
        Assert.Equal(100, high, 9);
        // The same share in every entry leaves nothing to vary.
        Assert.Equal((50.0, 50.0), Statistics.BootstrapEntries([(2, 1), (4, 2), (6, 3)]));
    }

    [Fact]
    public void One_entry_has_no_interval()
    {
        var e = Effect((5, 3));

        Assert.Null(e.Interval);
        Assert.Equal((60, 1), (e.Change!.Value, e.P!.Value));
        Assert.True(e.TooFew);
        Assert.Contains("Change: +60.0 points; no interval, as there is only one entry; exact sign-flip test p = 1.", Lines(e));
    }

    [Fact]
    public void Without_an_entry_that_changed_there_is_nothing_to_test()
    {
        var e = Effect((5, 0), (2, 0));

        Assert.Equal((0, null, null), (e.Change!.Value, e.Interval, e.P));
        Assert.Empty(e.Changed);
        Assert.False(e.TooFew);
        Assert.False(e.Shown);
        Assert.Equal("Entries: 2; with a change in their share: 0 (higher 0, lower 0).\nNo entry's share of the preferred term changed, so there is nothing to test.", Lines(e));
    }

    [Fact]
    public void Without_entries_there_is_no_change()
    {
        var e = Effect();
        Assert.Equal((0, null, null, null), (e.Pairs, e.Change, e.Interval, e.P));
    }

    [Fact]
    public void Five_entries_that_changed_are_too_few_to_tell_and_six_are_enough()
    {
        var five = Effect((4, 4), (3, 3), (2, 2), (2, 1), (1, 1), (6, 0));
        Assert.Equal(2.0 / 32, five.P!.Value, 12);
        Assert.True(five.TooFew);
        Assert.False(five.Shown);
        Assert.Contains("Too few entries to tell: 5 changed, and with fewer than 6 the test can't reach p = 0.05.", Lines(five));

        var six = Effect((4, 4), (3, 3), (2, 2), (2, 1), (1, 1), (6, 1));
        Assert.Equal(2.0 / 64, six.P!.Value, 12);
        Assert.False(six.TooFew);
        Assert.True(six.Shown);
        Assert.Contains("The change is shown by entry: p is below 0.05.", Lines(six));
    }

    [Fact]
    public void Gains_and_losses_together_can_leave_the_change_not_shown()
    {
        // 3, 2, 1, 1, -1 and -2 add up to 4, and 34 of the 64 patterns are at least as far from 0.
        var e = Effect((3, 3), (2, 2), (4, 1), (1, 1), (5, -1), (5, -2));

        Assert.Equal(20, e.Change!.Value, 9);
        Assert.Equal(34.0 / 64, e.P!.Value, 12);
        Assert.False(e.TooFew);
        Assert.False(e.Shown);
        Assert.Contains("with a change in their share: 6 (higher 4, lower 2)", Lines(e));
        Assert.Contains("The change isn't shown by entry: p isn't below 0.05.  That doesn't show that there is none.", Lines(e));
    }

    [Fact]
    public void The_parts_add_up_to_the_change_and_the_largest_come_first()
    {
        var e = Effect((3, 1), (6, -3), (4, 0), (4, 3), (3, 1));

        Assert.Equal([2, 4, 1, 5], e.Changed.Select(c => c.Entry));
        Assert.Equal([-15, 15, 5, 5], e.Changed.Select(e.Part), (a, b) => Math.Abs(a - b) < 1e-9);
        Assert.Equal(e.Change!.Value, e.Changed.Sum(e.Part), 9);
    }

    [Fact]
    public void The_same_entries_give_the_same_figures()
    {
        (int, int)[] entries = [(4, 4), (3, -1), (2, 2), (2, 1), (1, 1), (6, 0), (9, 5)];
        var (one, two) = (Effect(entries), Effect(entries));
        Assert.Equal((one.Interval, one.P), (two.Interval, two.P));
        Assert.True(one.Interval!.Value.Low < one.Change && one.Change < one.Interval.Value.High);
    }
}
