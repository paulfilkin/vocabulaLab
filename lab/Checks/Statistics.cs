namespace VocabulaLab.Checks;

/// <summary>A figure over several runs: how many, the mean, the lowest and highest, and the mean's 95% confidence interval (null for one run).</summary>
public sealed record Spread(int Count, double Mean, double Low, double High, (double Low, double High)? Interval)
{
    /// <summary>The spread of the values that aren't null; null when none is left.</summary>
    public static Spread? Of(IEnumerable<double?> values)
    {
        var list = values.OfType<double>().ToList();
        if (list.Count == 0) return null;
        var mean = list.Average();
        if (list.Count == 1) return new Spread(1, mean, mean, mean, null);
        var deviation = Math.Sqrt(list.Sum(v => (v - mean) * (v - mean)) / (list.Count - 1));
        var margin = Statistics.StudentT975(list.Count - 1) * deviation / Math.Sqrt(list.Count);
        return new Spread(list.Count, mean, list.Min(), list.Max(), (mean - margin, mean + margin));
    }
}

/// <summary>Statistics over a few runs and over termbase entries.  The figures over many segments are in <see cref="CompareReview"/>.</summary>
public static class Statistics
{
    /// <summary>
    /// The 95% percentile bootstrap interval, in points, of the change in a share over all the pairs, resampling entries
    /// and not pairs: an entry drawn brings all its pairs and its net change.  The resamples and seed are those of
    /// <see cref="CompareReview.Bootstrap"/>.  Null with fewer than two entries, or when none changed.
    /// </summary>
    public static (double Low, double High)? BootstrapEntries(IReadOnlyList<(int Pairs, int Net)> entries,
        int resamples = CompareReview.Resamples, int seed = CompareReview.BootstrapSeed)
    {
        if (entries.Count < 2 || entries.All(e => e.Net == 0)) return null;
        var random = new Random(seed);
        var changes = new double[resamples];
        for (var i = 0; i < resamples; i++)
        {
            long pairs = 0, net = 0;
            for (var j = 0; j < entries.Count; j++)
            {
                var entry = entries[random.Next(entries.Count)];
                pairs += entry.Pairs;
                net += entry.Net;
            }
            changes[i] = 100.0 * net / pairs;
        }
        Array.Sort(changes);
        return (changes[(int)Math.Floor(0.025 * (resamples - 1))], changes[(int)Math.Ceiling(0.975 * (resamples - 1))]);
    }

    /// <summary>
    /// Of a number of random sets, how many move the mean of all the values at least as far as given, in either direction,
    /// when they are left out.  Each set has the given number of values from each group, each value at most once.  The
    /// seed is fixed, so the same values give the same count.
    /// </summary>
    public static int SetsAsFar(IReadOnlyList<IReadOnlyList<double>> groups, IReadOnlyList<int> sizes, double moved,
        int sets = CompareReview.Resamples, int seed = CompareReview.BootstrapSeed)
    {
        var left = groups.Sum(g => g.Count) - sizes.Sum();
        ArgumentOutOfRangeException.ThrowIfLessThan(left, 1);
        var pools = groups.Select(g => g.ToArray()).ToList();
        var totals = pools.Select(p => p.Sum()).ToList();
        var mean = totals.Sum() / pools.Sum(p => p.Length);
        var random = new Random(seed);
        var count = 0;
        for (var i = 0; i < sets; i++)
        {
            double rest = 0;
            for (var g = 0; g < pools.Count; g++)
            {
                // The smaller part is drawn: the values left out, or those that stay.  Each draw goes to the front, so it can't come twice.
                var pool = pools[g];
                var stay = pool.Length - sizes[g];
                double drawn = 0;
                for (var j = 0; j < Math.Min(sizes[g], stay); j++)
                {
                    var k = random.Next(j, pool.Length);
                    (pool[j], pool[k]) = (pool[k], pool[j]);
                    drawn += pool[j];
                }
                rest += sizes[g] <= stay ? totals[g] - drawn : drawn;
            }
            if (Math.Abs(rest / left - mean) >= Math.Abs(moved) - 1e-9) count++;
        }
        return count;
    }

    /// <summary>
    /// The exact two-sided sign-flip test: the chance of a sum at least as far from 0 if each change were as likely to be
    /// up as down (those of 0 left out).  The sums are counted by adding one change at a time, not by trying every
    /// pattern, so any number of changes is exact.  Null when nothing changed.
    /// </summary>
    public static double? SignFlip(IEnumerable<int> changes)
    {
        var list = changes.Where(c => c != 0).ToList();
        if (list.Count == 0) return null;
        var sizes = list.Select(Math.Abs).Order().ToList();
        var most = sizes.Sum();
        // chance[most + s] is the chance of the sum s after the changes added so far.
        var chance = new double[2 * most + 1];
        chance[most] = 1;
        var reach = 0;
        foreach (var size in sizes)
        {
            var next = new double[chance.Length];
            for (var s = -reach; s <= reach; s++)
            {
                if (chance[most + s] == 0) continue;
                next[most + s + size] += chance[most + s] / 2;
                next[most + s - size] += chance[most + s] / 2;
            }
            chance = next;
            reach += size;
        }
        var observed = Math.Abs(list.Sum());
        double sum = 0;
        for (var s = -most; s <= most; s++)
            if (Math.Abs(s) >= observed) sum += chance[most + s];
        return Math.Min(1, sum);
    }

    /// <summary>
    /// The value Student's t is below with probability 0.975, for a 95% interval: found by halving on the exact
    /// distribution, so any number of runs works without a table.
    /// </summary>
    public static double StudentT975(int degrees)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(degrees, 1);
        double low = 0, high = 13; // 12.706 for one degree of freedom, and less for more
        for (var i = 0; i < 60; i++)
        {
            var middle = (low + high) / 2;
            if (Central(middle, degrees) < 0.95) low = middle; else high = middle;
        }
        return (low + high) / 2;
    }

    /// <summary>The chance that |T| is at most t, for whole degrees of freedom (Abramowitz and Stegun 26.7.3 and 26.7.4).</summary>
    private static double Central(double t, int degrees)
    {
        var angle = Math.Atan(t / Math.Sqrt(degrees));
        var (sin, cos) = (Math.Sin(angle), Math.Cos(angle));
        if (degrees == 1) return 2 * angle / Math.PI;
        double term, sum;
        if (degrees % 2 == 1)
        {
            term = sum = cos;
            for (var k = 3; k <= degrees - 2; k += 2) sum += term *= cos * cos * (k - 1) / k;
            return 2 / Math.PI * (angle + sin * sum);
        }
        term = sum = 1;
        for (var k = 2; k <= degrees - 2; k += 2) sum += term *= cos * cos * (k - 1) / k;
        return sin * sum;
    }
}
