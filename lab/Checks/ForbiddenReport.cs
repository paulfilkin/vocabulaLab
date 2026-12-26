using System.Text;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>The entries with a forbidden term in a comparison over the runs (<see cref="ForbiddenUse"/>), in its summary and its Markdown, each figure with the name of the condition it is of.</summary>
public static partial class Report
{
    private static void ForbiddenSummary(StringBuilder sb, RunsComparison r, int top = 5)
    {
        if (r.Forbidden is not { } forbidden) return;
        sb.Append("\nEntries that have a forbidden term, the share of their places (mean; lowest to highest; 95% confidence interval):\n");
        foreach (var line in ForbiddenLines(forbidden, r)) sb.Append("- ").Append(line).Append('\n');
        if (forbidden.Found.Count > 0)
            sb.Append(Invariant, $"- Places with a forbidden term ({forbidden.Found.Count}{(forbidden.Found.Count > top ? $", the first {top}" : "")}): ")
                .AppendJoin("; ", forbidden.Found.Take(top).Select(p => string.Create(Invariant,
                    $"{string.Join("; ", p.SourceTerms)}, segment {p.Location}, found as {string.Join("; ", p.Found)}, in {p.First} run{(p.First == 1 ? "" : "s")} of '{r.Baseline}' and {p.Second} of '{r.Condition}'"))).Append(".\n");
        sb.Append("- ").Append(ForbiddenNote(forbidden, r)).Append('\n');
    }

    private static void ForbiddenMarkdown(StringBuilder sb, RunsComparison r, string level)
    {
        if (r.Forbidden is not { } forbidden) return;
        sb.Append(Invariant, $"{level} Entries with a forbidden term\n\nEach share is the mean, the lowest and highest run, and the mean's 95% confidence interval.\n\n");
        foreach (var line in ForbiddenLines(forbidden, r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append('\n').Append(ForbiddenNote(forbidden, r)).Append("\n\n");
        if (forbidden.Found.Count == 0) return;
        sb.Append(Invariant, $"Every place with a forbidden term, with the number of the {r.Runs.Count} runs that have it.  The target is that of one of them, of {Cell($"'{r.Condition}'")} where it has one.\n\n");
        sb.Append(Invariant, $"| Entry | Source terms | Segment | Runs {Cell($"'{r.Baseline}'")} | Runs {Cell($"'{r.Condition}'")} | Found | Source | Target |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var p in forbidden.Found)
            sb.Append(Invariant, $"| {p.Entry} | {Cell(string.Join("; ", p.SourceTerms))} | {Cell(p.Location)} | {p.First} | {p.Second} | {Cell(FoundText(p.Found, p.Inflected))} | {Cell(p.Source)} | {Cell(p.Target)} |\n");
        sb.Append('\n');
    }

    private static IEnumerable<string> ForbiddenLines(ForbiddenUse f, RunsComparison r)
    {
        string Line(string what, FigureAcrossRuns x) => $"{what}: {SideBySide((r.Baseline, r.Condition), ShareText(x.First), ShareText(x.Second))}; change {PointsText(x.Change)}";
        yield return Line("Entries that have a forbidden term, with that term", f.Forbidden)
            + OtherForms(f.Found.Where(p => p.Inflected).Select(p => p.Found), f.Found.Count) + NoneToSave(f, r);
        yield return Line("Entries that have a forbidden term, with the preferred term", f.Preferred);
        if (f.ByEntry.Entries.Count > 0)
            yield return $"The change in the share with the forbidden term, by entry: {string.Join("  ", EntryLines(f.ByEntry, "forbidden"))}  This is a test of its own: it isn't corrected for other comparisons.";
        if (f.Found.Count == 0) yield return $"Neither '{r.Baseline}' nor '{r.Condition}' has a forbidden term of these entries in any run";
    }

    /// <summary>For the list of several comparisons, which a client passes on more often than the lines further down: the preferred term's share there isn't what this condition is about.</summary>
    private static string ForbiddenShares(RunsComparison r) => r.Forbidden is not { } f ? ""
        : $"; of the entries that have a forbidden term, with that term: {SideBySide((r.Baseline, r.Condition), Rate(f.Forbidden.First?.Mean), Rate(f.Forbidden.Second?.Mean))}{NoneToSave(f, r)}";

    /// <summary>On the figure's own line, so that a client can pass it on with the figure: with none in 'with', the run can't show that leaving the terms out helps.</summary>
    private static string NoneToSave(ForbiddenUse f, RunsComparison r)
    {
        var (other, share) = f.Condition == r.Condition ? (r.Baseline, f.Forbidden.First) : (r.Condition, f.Forbidden.Second);
        return other == Condition.With.Name && share is { Mean: 0 } ? $"; '{other}' has none, so leaving them out can only do the same or worse here" : "";
    }

    private static string ForbiddenNote(ForbiddenUse f, RunsComparison r)
    {
        var other = f.Condition == r.Condition ? r.Baseline : r.Condition;
        return string.Create(Invariant, $"'{f.Condition}' wasn't sent the forbidden terms of {f.Entries} entr{(f.Entries == 1 ? "y" : "ies")}, in {f.Places.Mean:0.#} places")
            + (other == Condition.With.Name ? $"; '{other}' was, as terms not to use." : other == Condition.Without.Name ? $"; '{other}' was sent no terms at all." : ".");
    }
}
