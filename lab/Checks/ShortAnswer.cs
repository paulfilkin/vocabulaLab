using System.Text;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// The short answer to a comparison over the runs (#109), of two translations (#111) and to a termbase checked against
/// texts (#122): the figures a person needs, for a comparison each with the name of the condition or translation it is of,
/// what the run can't show, the warnings and the report's path, in Markdown.  compare_runs, compare_translations and
/// check_termbase mark it as meant for the person, as a model that passes the summary on leaves out some of them, and not
/// the same ones each time.
/// </summary>
public static partial class Report
{
    public static string ShortAnswer(RunsResult r, string? reportPath)
    {
        var sb = new StringBuilder();
        foreach (var c in r.Comparisons)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(Invariant, $"**{Title(c)}** ({(c.Runs.Count == r.RunsAsked ? "" : string.Create(Invariant, $"{c.Runs.Count} of "))}{r.RunsAsked} run{(r.RunsAsked == 1 ? "" : "s")}{(r.CleanedTermbase is not { } second ? "" : c.Cleaned is null ? $", against the original termbase {Path.GetFileName(r.Termbase)}" : $", against the cleaned termbase {Path.GetFileName(second)}")})\n");
            // The forms found end with "…" when there are more, which needs no full stop.
            foreach (var line in ShortLines(c)) sb.Append("- ").Append(line.Replace("….", "…", StringComparison.Ordinal)).Append('\n');
        }
        ShortWarnings(sb, r.Comparisons.Any(c => c.Runs.Count == 1) ? [OneRunNote, .. r.Warnings] : r.Warnings);
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    public static string ShortAnswer(CompareResult r, string? reportPath, string? workbookPath = null)
    {
        var (names, effect) = ((r.FirstLabel, r.SecondLabel), r.Effect);
        var toReview = CompareWorkbook.ToReview(r).Count;
        var sb = new StringBuilder();
        sb.Append(Invariant, $"**'{r.SecondLabel}' against '{r.FirstLabel}'** ({Segments(toReview)})\n");
        var lines = ShortShares(names, (effect.First.Preferred, effect.Second.Preferred), Change(effect.First.Preferred, effect.Second.Preferred),
                (effect.First.Forbidden, effect.Second.Forbidden), r.ByEntry())
            .Append($"Terms the source doesn't have: {string.Join("; ", AddedRows(r.AddedIn(first: true), r.AddedIn(first: false)).Select(((string Name, int First, int Second) x) => $"{Lower(x.Name)} {SideBySide(names, x.First.ToString(Invariant), x.Second.ToString(Invariant))}"))}.")
            .Concat(ShortReference(names, r.Beside()));
        foreach (var line in lines) sb.Append("- ").Append(line).Append('\n');

        // How many segments of each file, only the files that have any.
        string? Counted(string what, int first, int second) => first + second == 0 ? null
            : $"{what}: {string.Join(", ", new[] { (first, r.FirstLabel), (second, r.SecondLabel) }.Where(x => x.Item1 > 0).Select(x => $"{Segments(x.Item1)} in '{x.Item2}'"))}.";
        ShortWarnings(sb, r.FormWarnings.Concat(new[]
        {
            Counted("Not compared, as they are in one of the files only", r.OnlyInFirst.Count, r.OnlyInSecond.Count),
            Counted("Left out, as they are untranslated", r.Pairs.Count(p => string.IsNullOrWhiteSpace(p.FirstTarget)), r.Pairs.Count(p => string.IsNullOrWhiteSpace(p.SecondTarget))),
        }.OfType<string>()).ToList());
        // A reviewer who has seen the figures can be influenced by them, and the report names the translations.
        if (workbookPath is not null && toReview > 0)
            sb.Append(Invariant, $"\nThe review workbook: {workbookPath}.  **Give the reviewer the workbook only, not this answer or the report.**\n");
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    public static string ShortAnswer(TermbaseCheckResult r, string? reportPath, string? workbookPath = null)
    {
        const int filesNamed = 5;
        var sb = new StringBuilder();
        sb.Append(Invariant, $"**'{Path.GetFileName(r.Termbase)}' against {Many(r.Texts.Count, "text")}, {r.Language}** ({Size(r)})\n");
        foreach (var line in TermbaseFigures(r)) sb.Append("- ").Append(line).Append('\n');
        if (r.MostFrequent is { Count: > 0 } most)
            sb.Append(Invariant, $"- Most frequent entries: {string.Join("; ", most.Take(5).Select(e => $"{FoundNames(e)} {Times(e.Occurrences)}{(e.OtherForm == 0 ? "" : $" ({Thousands(e.AsItIs)} as it is)")}"))}.  {GeneralNote}\n");
        sb.Append("- ").Append(RepeatedLine(r)).Append('\n');
        if (r.Untranslated > 0) sb.Append("- ").Append(UntranslatedLine(r)).Append('\n');
        if (r.LeftOut.Count > 0) sb.Append(Invariant, $"- {LeftOutTitle}: {Many(r.LeftOut.Count, "file")}.\n");
        sb.Append("- ").Append(NotFoundNote).Append('\n');
        if (r.Missing is not null)
        {
            sb.Append("\n**Terms not in the termbase**\n");
            foreach (var line in MissingFigures(r)) sb.Append("- ").Append(line).Append('\n');
        }
        if (r.TargetLanguage is not null)
        {
            sb.Append(Invariant, $"\n**The translations into {r.TargetLanguage}**\n");
            foreach (var line in TranslationFigures(r)) sb.Append("- ").Append(line).Append('\n');
        }

        var notRead = r.NotRead.Take(filesNamed).Select(f => $"Not read: {f.Name}.  {f.Reason}")
            .Concat(r.NotRead.Count > filesNamed ? [$"{Many(r.NotRead.Count - filesNamed, "more file")} not read.  The report lists them."] : Array.Empty<string>());
        ShortWarnings(sb, r.FormWarnings.Concat(notRead).ToList());
        if (workbookPath is not null) sb.Append(Invariant, $"\nThe workbook, with a row for every entry{(r.Missing is null ? "" : " and for every term not in the termbase")}: {workbookPath}\n");
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    private static void ShortWarnings(StringBuilder sb, IReadOnlyList<string> warnings)
    {
        if (warnings.Count == 0) return;
        sb.Append("\n**Warnings**\n");
        foreach (var w in warnings) sb.Append("- ").Append(w).Append('\n');
    }

    private static IEnumerable<string> ShortLines(RunsComparison c)
    {
        string Shares(FigureAcrossRuns f) => SideBySide((c.Baseline, c.Condition), Rate(f.First?.Mean), Rate(f.Second?.Mean));
        var (share, used) = (c.Figures[0], c.Figures[2]);
        // 'noforbidden' has the share of the entries that have a forbidden term instead: over all the places, a difference looks smaller.
        foreach (var line in ShortShares((c.Baseline, c.Condition), (share.First?.Mean, share.Second?.Mean), Points(share.Change),
                     c.Forbidden is null ? (used.First?.Mean, used.Second?.Mean) : null, c.ByEntry)) yield return line;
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
        if (c.Definitions is { } sent)
        {
            yield return string.Create(Invariant, $"Entries with a definition or a note ({sent.Entries}), with the preferred term: {Shares(sent.Preferred)}.  {ShortTest(sent.ByEntry)}");
            if (sent.SharingSource > 0) yield return SharingNote(sent);
            if (sent.SomeLower) yield return LowerNote(sent);
        }
        if (c.Inflection is { } forms)
            foreach (var line in ShortInflection(forms, c)) yield return line;
        if (c.Repair is { } repair)
            foreach (var line in ShortRepair(repair, c)) yield return line;
        if (c.Cleaned is { } cleaned)
            foreach (var line in ShortCleaned(cleaned, c)) yield return line;
        foreach (var line in ShortReference((c.Baseline, c.Condition), c.Reference)) yield return line;
    }

    /// <summary>The shares with the preferred and with a forbidden term, the second left out when null, and the result by entry.</summary>
    private static IEnumerable<string> ShortShares((string First, string Second) names, (double? First, double? Second) preferred, string change,
        (double? First, double? Second)? forbidden, EntryEffect byEntry)
    {
        if (byEntry.Entries.Count == 0)
        {
            yield return "No entry of the termbase is in the segments translated on both sides, so there are no shares to compare.";
            yield break;
        }
        yield return $"Preferred term: {SideBySide(names, Rate(preferred.First), Rate(preferred.Second))}; {(byEntry.Changed.Count == 0 ? "no change" : $"change {change}")}.  {ShortTest(byEntry)}";
        if (forbidden is { } f) yield return $"Forbidden term: {SideBySide(names, Rate(f.First), Rate(f.Second))}.";
    }

    /// <summary>The reference's share and terms beside the two; nothing without a reference.</summary>
    private static IEnumerable<string> ShortReference((string First, string Second) names, BesideReference? r)
    {
        if (r is null) yield break;
        var share = r.Figures[0];
        yield return $"Beside the reference, preferred term: {SideBySide(names, Rate(share.First?.Mean), Rate(share.Second?.Mean), Rate(share.Reference))}."
            + (share.FirstHigher || share.SecondHigher ? "  Higher than the reference isn't necessarily better." : "");
        yield return string.Create(Invariant, $"Terms the source doesn't have, in the reference: added {r.Added[0].Reference:0.#}; extra {r.Added[1].Reference:0.#}")
            + (r.Segments < r.Compared ? string.Create(Invariant, $", in {r.Segments} of the {r.Compared} segments.") : ".");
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
