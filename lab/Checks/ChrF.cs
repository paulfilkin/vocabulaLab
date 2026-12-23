using System.Text;

namespace VocabulaLab.Checks;

/// <summary>
/// chrF (Popović 2015): how much of a translation's text is in the reference and the reverse, counted in sequences of
/// 1 to 6 characters without the spaces, recall weighing twice as much as precision.  0 to 100.  The orders one of
/// the texts is too short for are left out, as in sacreBLEU 2 with its default settings, so the scores are the same.
/// </summary>
public static class ChrF
{
    private const int MaxOrder = 6;
    private const double Beta = 2;

    /// <summary>The counts a score is made of, for each order: the translation's sequences, the reference's and those in both.</summary>
    public sealed class Counts
    {
        internal readonly long[] Translation = new long[MaxOrder], Reference = new long[MaxOrder], Both = new long[MaxOrder];

        public double Score
        {
            get
            {
                double precision = 0, recall = 0;
                var orders = 0;
                for (var i = 0; i < MaxOrder; i++)
                {
                    if (Translation[i] == 0 || Reference[i] == 0) continue;
                    precision += (double)Both[i] / Translation[i];
                    recall += (double)Both[i] / Reference[i];
                    orders++;
                }
                if (orders == 0 || precision + recall == 0) return 0;
                (precision, recall) = (precision / orders, recall / orders);
                return 100 * (1 + Beta * Beta) * precision * recall / (Beta * Beta * precision + recall);
            }
        }
    }

    public static double Segment(string translation, string reference) => Count(translation, reference).Score;

    /// <summary>A whole file's score: from the counts of all its segments together, not the mean of their scores.</summary>
    public static double File(IEnumerable<(string Translation, string Reference)> segments)
    {
        var total = new Counts();
        foreach (var (translation, reference) in segments)
        {
            var c = Count(translation, reference);
            for (var i = 0; i < MaxOrder; i++)
            {
                total.Translation[i] += c.Translation[i];
                total.Reference[i] += c.Reference[i];
                total.Both[i] += c.Both[i];
            }
        }
        return total.Score;
    }

    private static Counts Count(string translation, string reference)
    {
        var (a, b) = (Characters(translation), Characters(reference));
        var counts = new Counts();
        for (var order = 1; order <= MaxOrder; order++)
        {
            var (x, y) = (Sequences(a, order), Sequences(b, order));
            // A translation's sequences don't count where the reference is too short to have any.
            counts.Translation[order - 1] = y.Count == 0 ? 0 : x.Values.Sum();
            counts.Reference[order - 1] = y.Values.Sum();
            counts.Both[order - 1] = x.Sum(s => Math.Min(s.Value, y.GetValueOrDefault(s.Key)));
        }
        return counts;
    }

    /// <summary>The text's characters without its spaces; one outside the basic plane is one character.</summary>
    private static string[] Characters(string text) =>
        text.EnumerateRunes().Where(r => !Rune.IsWhiteSpace(r)).Select(r => r.ToString()).ToArray();

    private static Dictionary<string, int> Sequences(string[] characters, int order)
    {
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i + order <= characters.Length; i++)
        {
            var s = string.Concat(characters.AsSpan(i, order));
            found[s] = found.GetValueOrDefault(s) + 1;
        }
        return found;
    }
}
