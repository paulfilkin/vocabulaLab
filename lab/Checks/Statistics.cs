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

/// <summary>Statistics over a few runs.  The figures over many segments are in <see cref="CompareReview"/>.</summary>
public static class Statistics
{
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
