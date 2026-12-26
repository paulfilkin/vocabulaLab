using System.Text;

namespace VocabulaLab.Checks;

/// <summary>Automatic scores (<see cref="ScoreCheck"/>) as a summary and as Markdown.</summary>
public static partial class Report
{
    private const string ScoresNote = "The scores measure how close a translation is to the reference, not whether it is right.  A reference that uses the termbase's terms raises the scores of a translation that uses them, by the terms alone.  The blind review is the measure of quality; these show whether every segment points the same way.";

    private const string SeveralScoresNote = "With several comparisons, one can come out below p = 0.05 by chance.  The corrected p takes the comparisons of the same score into account (Holm's method).  The intervals aren't corrected.";

    /// <summary>Saves the scores' Markdown report, named scores_ and the run or files; returns its path.</summary>
    public static string Write(RunScores r, string? folder = null, DateTime? now = null) => Save("scores_" + r.Name + ".x", Markdown(r), folder, now);

    /// <summary>
    /// The scores, their differences and what was left out; for several comparisons, the differences side by side first.
    /// <paramref name="comet"/> is the command and folder for COMET, when its files were written.
    /// </summary>
    public static string Summary(RunScores r, string? reportPath, (string Folder, string Command)? comet = null)
    {
        var sb = new StringBuilder();
        if (r.Comparisons is [var only])
        {
            sb.Append(Invariant, $"First: {only.FirstLabel}; second: {only.SecondLabel}\n");
            ScoreHeading(sb, only, "\n");
            ScoreSummary(sb, only, null);
        }
        else
        {
            ScoreHeading(sb, r.Comparisons[0], "\n");
            sb.Append(Invariant, $"\nThe {r.Comparisons.Count} comparisons by segment, the condition's score minus its baseline's:\n");
            foreach (var c in r.Comparisons)
                foreach (var d in Differences(c)) sb.Append(Invariant, $"- {Title(c)}, {d.Metric}, {Segments(d.Segments)}: {DifferenceText(d)}\n");
            sb.Append("- ").Append(SeveralScoresNote).Append('\n');
            foreach (var c in r.Comparisons)
            {
                sb.Append(Invariant, $"\n=== {Title(c)} ===\n");
                ScoreSummary(sb, c, (c.FirstLabel, c.SecondLabel));
            }
            if (r.Warnings.Count > 0) sb.Append("\nWarnings:\n");
            foreach (var w in r.Warnings) sb.Append("- ").Append(w).Append('\n');
        }
        if (comet is { } files)
            sb.Append(Invariant, $"\nFor COMET scores, run this in {files.Folder}, where COMET is installed, then score again with {Path.Combine(files.Folder, CometScores.Output)} as the COMET file:\n{files.Command}\n");
        sb.Append('\n').Append(ScoresNote).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    private static string Title(ScoreResult r) => $"'{r.SecondLabel}' against '{r.FirstLabel}'";

    /// <summary>One comparison's scores, each with its condition's name when it is one of several (<see cref="SideBySide"/>).</summary>
    private static void ScoreSummary(StringBuilder sb, ScoreResult r, (string First, string Second)? names)
    {
        sb.Append(Invariant, $"\nWhole files{(names is null ? ", first / second" : "")}:\n");
        foreach (var p in r.Pairs) sb.Append(Invariant, $"- {p.Name}: {PairText(p, names)}\n");
        foreach (var f in RunRows(r)) sb.Append(Invariant, $"- over the runs, {f.Name}: {SideBySide(names, ScoreText(f.Name, f.First), ScoreText(f.Name, f.Second))}; change {ScoreText(f.Name, f.Change, sign: true)}\n");
        sb.Append(Invariant, $"\nBy segment, {(names is { } n ? $"the score of '{n.Second}' minus that of '{n.First}'" : "the second's score minus the first's")}:\n");
        foreach (var d in Differences(r)) sb.Append(Invariant, $"- {d.Metric}, {Segments(d.Segments)}: {DifferenceText(d)}\n");
        var left = LeftOut(r).ToList();
        if (left.Count > 0) sb.Append("\nLeft out or to note:\n");
        foreach (var l in left) sb.Append("- ").Append(l).Append('\n');
    }

    public static string Markdown(RunScores r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Scores against a reference: {Cell(r.Name)}\n\n");
        if (r.Comparisons is [var only])
        {
            sb.Append(Invariant, $"First: {only.FirstLabel}; second: {only.SecondLabel}  \n");
            ScoreHeading(sb, only, "  \n");
            sb.Append('\n').Append(ScoresNote).Append('\n');
            ScoreMarkdown(sb, only, "##");
            return sb.ToString();
        }

        ScoreHeading(sb, r.Comparisons[0], "  \n");
        sb.Append('\n').Append(ScoresNote).Append('\n');
        if (r.Warnings.Count > 0) sb.Append("\n## Warnings\n\n");
        foreach (var w in r.Warnings) sb.Append("- ").Append(Cell(w)).Append('\n');
        sb.Append(Invariant, $"\n## The comparisons\n\nThe condition's score minus its baseline's by segment.  {SeveralScoresNote}\n\n");
        sb.Append("| Comparison | Score | Segments | Mean difference | 95% interval | Better | Worse | Same | p | Corrected p |\n|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var c in r.Comparisons)
            foreach (var d in Differences(c))
                sb.Append(Invariant, $"| {Cell(Title(c))} | {d.Metric} | {d.Segments} | {Score(d.Metric, d.Mean, true)} | {IntervalText(d)} | {d.Better} | {d.Worse} | {d.Same} | {(d.P is { } p ? PValue(p) : "n/a")} | {(d.CorrectedP is { } corrected ? PValue(corrected) : "n/a")} |\n");
        foreach (var c in r.Comparisons)
        {
            sb.Append(Invariant, $"\n## {Cell(Title(c))}\n\nFirst: {Cell(c.FirstLabel)}; second: {Cell(c.SecondLabel)}\n");
            ScoreMarkdown(sb, c, "###");
        }
        return sb.ToString();
    }

    private static void ScoreMarkdown(StringBuilder sb, ScoreResult r, string level)
    {
        sb.Append(Invariant, $"\n{level} Whole files\n\n");
        sb.Append(Invariant, $"chrF is 0 to 100; COMET is on its model's own scale, usually 0 to 1.  Higher is closer to the reference.\n\n| | Segments | chrF: {Cell(r.FirstLabel)} | chrF: {Cell(r.SecondLabel)} | Change | COMET: {Cell(r.FirstLabel)} | COMET: {Cell(r.SecondLabel)} | Change |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var p in r.Pairs)
            sb.Append(Invariant, $"| {Cell(p.Name)} | {p.Segments.Count} | {Score("chrF", p.ChrFFirst)} | {Score("chrF", p.ChrFSecond)} | {Score("chrF", p.ChrFSecond - p.ChrFFirst, true)} | {Score("COMET", p.CometFirst)} | {Score("COMET", p.CometSecond)} | {Score("COMET", p.CometSecond - p.CometFirst, true)} |\n");
        if (RunRows(r).Any())
        {
            sb.Append(Invariant, $"\n{level} Over the runs\n\nEach figure is the mean, the lowest and highest run, and the mean's 95% confidence interval.\n\n");
            sb.Append(Invariant, $"| | {Cell(r.FirstLabel)} | {Cell(r.SecondLabel)} | Change |\n|---|---|---|---|\n");
            foreach (var f in RunRows(r)) sb.Append(Invariant, $"| {f.Name} | {ScoreText(f.Name, f.First)} | {ScoreText(f.Name, f.Second)} | {ScoreText(f.Name, f.Change, sign: true)} |\n");
        }
        sb.Append(Invariant, $"\n{level} By segment\n\nThe second translation's score minus the first's{(r.Pairs.Count > 1 ? ", each segment's scores averaged over the runs" : "")}.  The interval is a 95% bootstrap over the segments; p is the exact sign test on the better and worse segments.\n\n");
        sb.Append("| | Segments | First | Second | Mean difference | 95% interval | Better | Worse | Same | p |\n|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var d in Differences(r))
            sb.Append(Invariant, $"| {d.Metric} | {d.Segments} | {Score(d.Metric, d.First)} | {Score(d.Metric, d.Second)} | {Score(d.Metric, d.Mean, true)} | {IntervalText(d)} | {d.Better} | {d.Worse} | {d.Same} | {(d.P is { } p ? PValue(p) : "n/a")} |\n");
        var left = LeftOut(r).ToList();
        if (left.Count > 0) sb.Append(Invariant, $"\n{level} Left out or to note\n\n");
        foreach (var l in left) sb.Append("- ").Append(Cell(l)).Append('\n');

        foreach (var p in r.Pairs)
        {
            sb.Append(Invariant, $"\n{level} Segments: {Cell(p.Name)}\n\n| Segment | Source | Reference | {Cell(r.FirstLabel)} | {Cell(r.SecondLabel)} | chrF | COMET |\n|---|---|---|---|---|---|---|\n");
            foreach (var s in p.Segments)
                sb.Append(Invariant, $"| {Cell(s.Location)} | {Cell(s.Source)} | {Cell(s.Reference)} | {Cell(s.First)} | {Cell(s.Second)} | {Score("chrF", s.ChrFFirst)} / {Score("chrF", s.ChrFSecond)} | {Score("COMET", s.CometFirst)} / {Score("COMET", s.CometSecond)} |\n");
        }
    }

    private static void ScoreHeading(StringBuilder sb, ScoreResult r, string end)
    {
        sb.Append(Invariant, $"Reference: {r.Reference}{end}");
        sb.Append(Invariant, $"COMET file: {r.CometFile ?? "none"}{(r.CometFile is null ? "" : " (it doesn't name the COMET model: note which one was used)")}{end}");
    }

    private static IEnumerable<FigureAcrossRuns> RunRows(ScoreResult r) => new[] { r.ChrFRuns, r.CometRuns }.OfType<FigureAcrossRuns>();

    private static IEnumerable<MetricDifference> Differences(ScoreResult r) => new[] { r.ChrF, r.Comet }.OfType<MetricDifference>();

    private static IEnumerable<string> LeftOut(ScoreResult r)
    {
        foreach (var w in r.Warnings) yield return w;
        foreach (var p in r.Pairs)
        {
            if (p.NoReference.Count > 0) yield return $"{p.Name}: {Segments(p.NoReference.Count)} without a reference: {Some(p.NoReference)}.";
            if (p.Untranslated.Count > 0) yield return $"{p.Name}: {Segments(p.Untranslated.Count)} not translated in both: {Some(p.Untranslated)}.";
            if (p.Unpaired.Count > 0) yield return $"{p.Name}: {Segments(p.Unpaired.Count)} in one file only: {Some(p.Unpaired)}.";
        }
        if (r.WithoutComet > 0) yield return $"{Segments(r.WithoutComet)} without a COMET score for both translations in the COMET file, left out of the COMET figures.";
    }

    private static string Some(IReadOnlyList<string> list) => string.Join(", ", list.Take(10)) + (list.Count > 10 ? $" and {list.Count - 10} more" : "");

    private static string PairText(PairScores p, (string First, string Second)? names) => string.Create(Invariant, $"chrF {SideBySide(names, Score("chrF", p.ChrFFirst), Score("chrF", p.ChrFSecond))} ({Score("chrF", p.ChrFSecond - p.ChrFFirst, true)})")
        + (p.CometFirst is null ? "" : string.Create(Invariant, $", COMET {SideBySide(names, Score("COMET", p.CometFirst), Score("COMET", p.CometSecond))} ({Score("COMET", p.CometSecond - p.CometFirst, true)})"));

    private static string DifferenceText(MetricDifference d) => string.Create(Invariant,
        $"mean {Score(d.Metric, d.Mean, true)}, 95% interval {IntervalText(d)}; better {d.Better}, worse {d.Worse}, the same {d.Same}; {SignText(d.P)}{CorrectedText(d.Comparisons, d.CorrectedP)}");

    private static string IntervalText(MetricDifference d) => d.Interval is { } i ? $"{Score(d.Metric, i.Low, true)} to {Score(d.Metric, i.High, true)}" : "n/a";

    private static string ScoreText(string metric, Spread? s, bool sign = false) => s is null ? "n/a"
        : Score(metric, s.Mean, sign) + (s.Interval is { } i ? $" ({Score(metric, s.Low, sign)} to {Score(metric, s.High, sign)}; CI {Score(metric, i.Low, sign)} to {Score(metric, i.High, sign)})" : "");

    /// <summary>A score or a difference: chrF to one decimal, COMET to four.</summary>
    private static string Score(string metric, double? value, bool sign = false) => value is not { } v ? "n/a"
        : v.ToString((metric, sign) switch { ("chrF", false) => "0.0", ("chrF", true) => "+0.0;-0.0;0.0", (_, false) => "0.0000", _ => "+0.0000;-0.0000;0.0000" }, Invariant);
}
