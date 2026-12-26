using System.Text;

namespace VocabulaLab.Checks;

/// <summary>The wrong entries of a comparison over the runs (<see cref="WrongUse"/>) in its summary and its Markdown, each figure with the name of the condition it is of.</summary>
public static partial class Report
{
    private static void WrongSummary(StringBuilder sb, RunsComparison r, int top = 5)
    {
        if (r.Wrong is not { } wrong) return;
        sb.Append("\nWrong entries, the share of their places (mean; lowest to highest; 95% confidence interval):\n");
        foreach (var line in WrongLines(wrong, r)) sb.Append("- ").Append(line).Append('\n');
        if (wrong.StillRight is { Count: > 0 } right)
            sb.Append(Invariant, $"- Places where '{wrong.Condition}' still has the right term of a wrong entry ({right.Count}{(right.Count > top ? $", the first {top}" : "")}): ")
                .AppendJoin("; ", right.Take(top).Select(p => string.Create(Invariant, $"{string.Join("; ", p.SourceTerms)}, segment {p.Location}{(p.Inflected ? $", found as {string.Join("; ", p.Found)}" : "")}, {p.Runs} run{(p.Runs == 1 ? "" : "s")}")))
                .Append('.').Append(StillRightNote(right)).Append('\n');
        sb.Append("- ").Append(WrongNote(wrong, r)).Append('\n');
    }

    private static void WrongMarkdown(StringBuilder sb, RunsComparison r, string level)
    {
        if (r.Wrong is not { } wrong) return;
        sb.Append(Invariant, $"{level} Wrong entries\n\nEach share is the mean, the lowest and highest run, and the mean's 95% confidence interval.\n\n");
        foreach (var line in WrongLines(wrong, r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append('\n').Append(WrongNote(wrong, r)).Append("\n\n");
        if (wrong.StillRight.Count == 0) return;
        sb.Append(Invariant, $"The places where {Cell($"'{wrong.Condition}'")} still has the right term of a wrong entry, with the number of the {r.Runs.Count} runs that have it.  The target is that of one of them.").Append(StillRightNote(wrong.StillRight)).Append("\n\n");
        sb.Append("| Entry | Source terms | Segment | Runs | Found | Source | Target |\n|---|---|---|---|---|---|---|\n");
        foreach (var p in wrong.StillRight)
            sb.Append(Invariant, $"| {p.Entry} | {Cell(string.Join("; ", p.SourceTerms))} | {Cell(p.Location)} | {p.Runs} | {Cell(FoundText(p.Found, p.Inflected))} | {Cell(p.Source)} | {Cell(p.Target)} |\n");
        sb.Append('\n');
    }

    /// <summary>
    /// The end of a share's line: in how many of its places the term was found only as another form, and the first of
    /// those; empty when there are none.  It is there as well as in the list of places, as the model left the list out and
    /// passed on a share that was another word.
    /// </summary>
    private static string OtherForms(IEnumerable<IReadOnlyList<string>> inflected, int places, string where = "", int top = 5)
    {
        var other = inflected.ToList();
        if (other.Count == 0) return "";
        var forms = other.SelectMany(f => f).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return string.Create(Invariant, $"; {where}found only as another form in {other.Count} of {places} place{(places == 1 ? "" : "s")}, which can be another word: ")
            + string.Join(", ", forms.Take(top)) + (forms.Count > top ? ", …" : "");
    }

    private static string StillRightNote(IReadOnlyList<RightPlace> places) => places.Any(p => p.Inflected)
        ? "  A form found can be another word with the same stem, and then the right term isn't there: those found only as another form come first." : "";

    private static IEnumerable<string> WrongLines(WrongUse w, RunsComparison r)
    {
        string Line(string what, FigureAcrossRuns f) => $"{what}: {SideBySide((r.Baseline, r.Condition), ShareText(f.First), ShareText(f.Second))}; change {PointsText(f.Change)}";
        yield return Line("Wrong entries, with the right term", w.Right) + OtherForms(w.StillRight.Where(p => p.Inflected).Select(p => p.Found), w.StillRight.Count, $"in '{w.Condition}' ");
        yield return Line("Wrong entries, with the wrong term", w.Wrong);
        yield return Line("Other entries, with the preferred term", w.Others) + string.Create(Invariant, $"; {w.OthersChanged} of {w.OtherEntries} entries changed");
        yield return string.Create(Invariant, $"'{w.Condition}' has {w.InRun} wrong entr{(w.InRun == 1 ? "y" : "ies")} in a run, in {w.Places.Mean:0.#} places")
            + (r.Runs.Count > 1 ? string.Create(Invariant, $", and {w.Entries} different one{(w.Entries == 1 ? "" : "s")} over the runs") : "");
    }

    private static string WrongNote(WrongUse w, RunsComparison r)
    {
        var other = w.Condition == r.Condition ? r.Baseline : r.Condition;
        return (w.InBoth ? $"'{other}' was sent the wrong terms of some of these entries too." : $"'{other}' wasn't sent the wrong terms: its share with them is how often they turn up by themselves.")
            + (r.Runs.Count > 1 ? $"  Every run has another set of wrong entries, so two runs of '{w.Condition}' differ by them as well as by the model." : "")
            + "  A place can have both terms, or neither.  The added terms below include the wrong ones that were used.";
    }
}
