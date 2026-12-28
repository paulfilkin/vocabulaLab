using System.Text;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// The entries that differ between the original and the cleaned termbase in a comparison over the runs
/// (<see cref="CleanedUse"/>), and the shares against the original one, in its summary, its Markdown and the short answer.
/// Each figure has the name of the condition it is of, and each comparison of such a run the termbase it is checked against.
/// </summary>
public static partial class Report
{
    private const string CleanedNote = "Checking against the cleaned termbase favours 'cleaned' wherever a target term has changed, as 'with' wasn't sent the new one.  So the share shows whether the model followed the changes, not whether the translation is better: the blind review shows that.";

    /// <summary>Which of a run's two termbases a comparison is checked against, to follow its title; nothing in a run with one.</summary>
    private static string Against(RunsResult r, RunsComparison c) => r.CleanedTermbase is null ? "" : $" ({(c.Cleaned is null ? "original" : "cleaned")} termbase)";

    private static void CleanedSummary(StringBuilder sb, RunsComparison r)
    {
        if (r.Cleaned is not { } cleaned) return;
        sb.Append("\nEntries that differ between the two termbases, the share of their places (mean; lowest to highest; 95% confidence interval):\n");
        sb.Append("- ").Append(DifferingText(cleaned)).Append('\n');
        foreach (var line in CleanedLines(cleaned, r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append("\nThe same translations against the original termbase, without a test (mean; lowest to highest; 95% confidence interval):\n");
        foreach (var line in OriginalLines(cleaned, r)) sb.Append("- ").Append(line).Append('\n');
        if (AgainstWith(r)) sb.Append("- ").Append(CleanedNote).Append('\n');
    }

    private static void CleanedMarkdown(StringBuilder sb, RunsComparison r, string level)
    {
        if (r.Cleaned is not { } cleaned) return;
        sb.Append(Invariant, $"{level} Entries that differ between the two termbases\n\n{DifferingText(cleaned)}  Each share is the mean, the lowest and highest run, and the mean's 95% confidence interval.\n\n");
        foreach (var line in CleanedLines(cleaned, r)) sb.Append("- ").Append(line).Append('\n');
        foreach (var (what, entries) in new[] { ("Changed", cleaned.Changed), ("Only in the original", cleaned.OnlyOriginal), ("Only in the cleaned one", cleaned.OnlyCleaned) })
            if (entries.Count > 0) sb.Append("- ").Append(what).Append(", by entry number: ").AppendJoin(", ", entries).Append(".\n");
        sb.Append(Invariant, $"\n{level} Against the original termbase\n\nThe same translations, without a test.\n\n");
        foreach (var line in OriginalLines(cleaned, r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append('\n');
        if (AgainstWith(r)) sb.Append(CleanedNote).Append("\n\n");
    }

    private static string DifferingText(CleanedUse c)
    {
        var parts = new[] { (c.Changed.Count, "changed"), (c.OnlyOriginal.Count, "only in the original"), (c.OnlyCleaned.Count, "only in the cleaned one") }
            .Where(p => p.Item1 > 0).Select(p => string.Create(Invariant, $"{p.Item1} {p.Item2}"));
        return string.Create(Invariant, $"Entries in the text that differ: {c.Differing} ({string.Join(", ", parts)}).")
            + (c.OnlyOriginal.Count == 0 ? "" : "  Those only in the original have figures only against it.");
    }

    private static IEnumerable<string> CleanedLines(CleanedUse c, RunsComparison r)
    {
        if (c.ByEntry.Entries.Count == 0)
        {
            yield return NoneInCleaned;
            yield break;
        }
        yield return $"Entries that differ, with the cleaned termbase's preferred term: {FigureText(c.Preferred, r)}";
        yield return $"The change in their share, by entry: {string.Join("  ", EntryLines(c.ByEntry))}  This is a test of its own: it isn't corrected for other comparisons.";
    }

    private const string NoneInCleaned = "None of the entries that differ is in the cleaned termbase and in a segment translated on both sides, so they have no share against it.";

    private static IEnumerable<string> OriginalLines(CleanedUse c, RunsComparison r) =>
        c.Original.Select(f => $"{f.Name}: {FigureText(f, r)}")
            .Append($"Entries that differ, with the original termbase's preferred term: {FigureText(c.PreferredInOriginal, r)}");

    private static string FigureText(FigureAcrossRuns f, RunsComparison r) =>
        $"{SideBySide((r.Baseline, r.Condition), ShareText(f.First), ShareText(f.Second))}; change {PointsText(f.Change)}";

    /// <summary>For the short answer: the entries that differ, the shares against the original termbase, and what the check against the cleaned one favours.</summary>
    private static IEnumerable<string> ShortCleaned(CleanedUse c, RunsComparison r)
    {
        string Shares(FigureAcrossRuns f) => SideBySide((r.Baseline, r.Condition), Rate(f.First?.Mean), Rate(f.Second?.Mean));
        yield return DifferingText(c);
        yield return c.ByEntry.Entries.Count == 0 ? NoneInCleaned : $"Entries that differ, with the cleaned termbase's preferred term: {Shares(c.Preferred)}.  {ShortTest(c.ByEntry)}";
        yield return $"Against the original termbase, preferred term: {Shares(c.Original[0])}; of the entries that differ: {Shares(c.PreferredInOriginal)}.";
        if (AgainstWith(r)) yield return $"**{CleanedNote}**";
    }

    /// <summary>Whether the other condition was sent the original's terms: only then does the check against the cleaned termbase favour one of the two for its new terms.</summary>
    private static bool AgainstWith(RunsComparison r) => r.Baseline == Condition.With.Name || r.Condition == Condition.With.Name;
}
