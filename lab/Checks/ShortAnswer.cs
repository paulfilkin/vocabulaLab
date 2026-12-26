using System.Text;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// The short answer to a comparison over the runs (#109): the figures a person needs of each comparison, each with the name
/// of the condition it is of, what the run can't show, the warnings and the report's path, in Markdown.  compare_runs marks
/// it as meant for the person, as a model that passes the summary on leaves out some of them, and not the same ones each time.
/// </summary>
public static partial class Report
{
    public static string ShortAnswer(RunsResult r, string? reportPath)
    {
        var sb = new StringBuilder();
        foreach (var c in r.Comparisons)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(Invariant, $"**{Title(c)}** ({(c.Runs.Count == r.RunsAsked ? "" : string.Create(Invariant, $"{c.Runs.Count} of "))}{r.RunsAsked} run{(r.RunsAsked == 1 ? "" : "s")})\n");
            // The forms found end with "…" when there are more, which needs no full stop.
            foreach (var line in ShortLines(c)) sb.Append("- ").Append(line.Replace("….", "…", StringComparison.Ordinal)).Append('\n');
        }
        var warnings = r.Comparisons.Any(c => c.Runs.Count == 1) ? r.Warnings.Prepend(OneRunNote) : r.Warnings;
        if (warnings.Any()) sb.Append("\n**Warnings**\n");
        foreach (var w in warnings) sb.Append("- ").Append(w).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    private static IEnumerable<string> ShortLines(RunsComparison c)
    {
        string Shares(FigureAcrossRuns f) => SideBySide((c.Baseline, c.Condition), Rate(f.First?.Mean), Rate(f.Second?.Mean));
        if (c.ByEntry.Entries.Count == 0) yield return "No entry of the termbase is in the segments translated on both sides, so there are no shares to compare.";
        else
        {
            yield return $"Preferred term: {Shares(c.Figures[0])}; {(c.ByEntry.Changed.Count == 0 ? "no change" : $"change {Points(c.Figures[0].Change)}")}.  {ShortTest(c.ByEntry)}";
            // 'noforbidden' has the share of the entries that have a forbidden term instead: over all the places, a difference looks smaller.
            if (c.Forbidden is null) yield return $"Forbidden term: {Shares(c.Figures[2])}.";
        }
        yield return $"Terms the source doesn't have, in a run: {string.Join("; ", c.Added.Figures.Select(f => $"{Lower(f.Name)} {SideBySide((c.Baseline, c.Condition), Places(f.First), Places(f.Second))}"))}.";

        if (c.Unrelated is { } unrelated)
            yield return string.Create(Invariant, $"Unrelated terms used, in a run: {SideBySide((c.Baseline, c.Condition), Places(unrelated.First), Places(unrelated.Second))}, of the {unrelated.Sent.Mean:0.#} that '{unrelated.Condition}' was sent.");
        if (WholeAgainstWith(c) && !c.ByEntry.Shown)
            yield return (c.ByEntry.Interval is { } i ? string.Create(Invariant, $"By entry, the change can be anything from {i.Low:+0.0;-0.0;0.0} to {i.High:+0.0;-0.0;0.0} points (95% interval).  ") : "")
                + $"**This doesn't prove that '{Condition.Whole.Name}' does as well as '{Condition.With.Name}': other terms could show a difference.**";
        if (c.Wrong is { } wrong)
        {
            yield return string.Create(Invariant, $"Wrong entries ({wrong.InRun} in a run) with the right term: {Shares(wrong.Right)}{OtherForms(wrong.StillRight.Where(p => p.Inflected).Select(p => p.Found), wrong.StillRight.Count, $"in '{wrong.Condition}' ")}.");
            yield return $"Wrong entries with the wrong term: {Shares(wrong.Wrong)}.";
            yield return $"Other entries with the preferred term: {Shares(wrong.Others)}.";
        }
        if (c.Forbidden is { } forbidden)
        {
            yield return string.Create(Invariant, $"Entries with a forbidden term ({forbidden.Entries}), with that term: {Shares(forbidden.Forbidden)}{OtherForms(forbidden.Found.Where(p => p.Inflected).Select(p => p.Found), forbidden.Found.Count)}.  {ShortTest(forbidden.ByEntry)}");
            yield return $"The same entries with the preferred term: {Shares(forbidden.Preferred)}.";
            if (NoneInWith(forbidden, c)) yield return $"**This run can't show whether leaving the forbidden terms out helps, as '{Condition.With.Name}' used none.**";
        }
        if (c.Reference is { } reference)
        {
            var share = reference.Figures[0];
            yield return $"Beside the reference, preferred term: {SideBySide((c.Baseline, c.Condition), Rate(share.First?.Mean), Rate(share.Second?.Mean), Rate(share.Reference))}."
                + (share.FirstHigher || share.SecondHigher ? "  Higher than the reference isn't necessarily better." : "");
            yield return string.Create(Invariant, $"Terms the source doesn't have, in the reference: added {reference.Added[0].Reference:0.#}; extra {reference.Added[1].Reference:0.#}")
                + (reference.Segments < reference.Compared ? string.Create(Invariant, $", in {reference.Segments} of the {reference.Compared} segments.") : ".");
        }
    }

    private static string Places(Spread s) => s.Mean.ToString("0.0", Invariant);

    private static bool WholeAgainstWith(RunsComparison c) => (c.Baseline, c.Condition) == (Condition.With.Name, Condition.Whole.Name)
        || (c.Baseline, c.Condition) == (Condition.Whole.Name, Condition.With.Name);

    /// <summary>The result by entry in a few words, with the p that decides.</summary>
    private static string ShortTest(EntryEffect e)
    {
        if (e.P is not { } p) return "By entry: none changed.";
        var changed = string.Create(Invariant, $"By entry: {e.Changed.Count} changed");
        if (e.TooFew) return changed + ", too few to tell.";
        static string Is(double x) => (x < 0.0001 ? "" : "= ") + PValue(x);
        var decides = e.Comparisons > 1 && e.CorrectedP is { } corrected ? $"corrected p {Is(corrected)}" : $"p {Is(p)}";
        return e.Shown ? $"{changed}, and the change is shown ({decides})."
            : e.P < 0.05 ? $"{changed}, and the change isn't shown once corrected for {e.Comparisons} comparisons (p {Is(p)}, {decides})."
            : $"{changed}, and the change isn't shown ({decides}), which doesn't prove that there is none.";
    }
}
