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

/// <summary>A share worked out from a sample, and its 95% interval.  Low and high are the share itself when every place was looked at.</summary>
public sealed record Estimate(double Share, double Low, double High);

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
    /// The p values of several tests corrected for being several, by Holm's method: the smallest is multiplied by how
    /// many tests there are, the next by one fewer, and so on, and none is corrected to less than the one before it or
    /// more than 1.  A test in which nothing changed has no p: it stays null, and counts as one of the tests.
    /// </summary>
    public static IReadOnlyList<double?> Holm(IReadOnlyList<double?> values)
    {
        var corrected = new double?[values.Count];
        double before = 0;
        var left = values.Count;
        foreach (var i in Enumerable.Range(0, values.Count).Where(i => values[i] is not null).OrderBy(i => values[i]))
            corrected[i] = before = Math.Max(before, Math.Min(1, values[i]!.Value * left--));
        return corrected;
    }

    /// <summary>
    /// A share over groups sampled apart, each weighted by its size (stratified sampling), with its 95% interval.  Each
    /// group has the places found, those looked at and its size; empty groups are left out.  Null while a group has no
    /// place looked at, or when all are empty.  A group's interval is Wilson's, with the number looked at raised for a
    /// finite group (n (N - 1) / (N - n)).  The groups' distances to their limits are put together as the root of their
    /// weighted squares (Zou and Donner's MOVER), so a group in which nothing was found still widens the interval, which
    /// the usual normal interval doesn't do.  The whole is never beyond what the places looked at settle.  That limit is
    /// for the total only: on each group it makes the interval too narrow when several are near theirs.
    /// </summary>
    public static Estimate? Combine(IReadOnlyList<(int Found, int LookedAt, int Size)> groups)
    {
        var used = groups.Where(g => g.Size > 0).ToList();
        if (used.Count == 0 || used.Any(g => g.LookedAt == 0)) return null;
        double total = used.Sum(g => g.Size), share = 0, below = 0, above = 0;
        foreach (var (found, lookedAt, size) in used)
        {
            var weight = size / total;
            var p = (double)found / lookedAt;
            var (low, high) = Wilson(found, lookedAt, size);
            share += weight * p;
            below += weight * (p - low) * (weight * (p - low));
            above += weight * (high - p) * (weight * (high - p));
        }
        var known = used.Sum(g => g.Found) / total;
        var possible = 1 - used.Sum(g => g.LookedAt - g.Found) / total;
        // Not Math.Clamp: known and possible can pass the share by rounding when nearly every place was looked at.
        return new Estimate(share, Math.Min(share, Math.Max(known, share - Math.Sqrt(below))), Math.Max(share, Math.Min(possible, share + Math.Sqrt(above))));
    }

    private static (double Low, double High) Wilson(int found, int lookedAt, int size)
    {
        const double z = 1.959963984540054;
        var p = (double)found / lookedAt;
        if (lookedAt >= size) return (p, p);
        var n = lookedAt * (size - 1.0) / (size - lookedAt);
        var centre = (p + z * z / (2 * n)) / (1 + z * z / n);
        var margin = z * Math.Sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / (1 + z * z / n);
        return (Math.Max(0, centre - margin), Math.Min(1, centre + margin));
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
