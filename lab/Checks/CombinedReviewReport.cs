using System.Text;

namespace VocabulaLab.Checks;

/// <summary>Several blind reviews put together (<see cref="CombinedReview"/>) as a summary and as Markdown.</summary>
public static partial class Report
{
    private const string CombinedNote = "The difference is the second translation's penalty minus the first's per segment: below 0, the second has fewer or lighter errors.  When the 95% interval includes 0, the reviews don't show a difference.  A segment counts once: its penalty is the mean of its reviewers, and then of its text's runs.  The interval resamples the segments within each text, so it covers these texts, not others.";

    private const string AgreementNote = "The verdict on a segment is whether the second translation is better, worse or the same.  Kappa is Cohen's: 1 is full agreement, 0 no more than chance.  Where the two translations are identical, the verdicts can't differ.  Agreement doesn't show that the reviewers are right.";

    /// <summary>Saves the combined review's Markdown report, named combined_reviews_ and the time; returns its path.</summary>
    public static string Write(CombinedReviewResult r, string? folder = null, DateTime? now = null) => Save("combined_reviews.x", Markdown(r), folder, now);

    /// <summary>How the workbooks were grouped, the figures, the reviewers' agreement and what was left out.</summary>
    public static string Summary(CombinedReviewResult r, string? reportPath, int top = 15)
    {
        var sb = new StringBuilder();
        CombinedHeading(sb, r, "\n");
        sb.Append("\nHow the workbooks were grouped:\n");
        foreach (var line in GroupLines(r)) sb.Append("- ").Append(line).Append('\n');
        sb.Append(Invariant, $"\nPenalty difference per segment ({r.SecondLabel} minus {r.FirstLabel}):\n");
        foreach (var f in r.Figures) sb.Append(Invariant, $"- {f.Name}, {Segments(f.All.Segments)}: {FigureText(f.All)}\n");
        sb.Append("\nThe same without the terminology errors:\n");
        foreach (var f in r.Figures) sb.Append(Invariant, $"- {f.Name}: {FigureText(f.WithoutTerminology)}\n");
        DependenceSummary(sb, r.ByEntry, r.EntryNotes);
        if (r.Agreements.Count > 0)
        {
            sb.Append("\nAgreement between reviewers:\n");
            foreach (var a in r.Agreements)
                sb.Append(Invariant, $"- {a.Comparison}, {a.First} and {a.Second}: the same verdict on {a.SameVerdict} of {Segments(a.Segments)} ({Rate((double)a.SameVerdict / a.Segments)}), kappa {KappaText(a.Kappa)}; both saw a difference in {a.BothDiffer}, in the same direction in {a.SameDirection}; identical translations: {a.Identical}\n");
        }
        if (r.LeftOut.Count > 0)
            sb.Append(Invariant, $"\nStill to classify, and left out for every reviewer of that comparison ({r.LeftOut.Count}): {string.Join("; ", r.LeftOut.Take(top))}{(r.LeftOut.Count > top ? "; ..." : "")}\n");
        sb.Append('\n').Append(CombinedNote).Append('\n');
        if (r.Agreements.Count > 0) sb.Append(AgreementNote).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    public static string Markdown(CombinedReviewResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Combined blind reviews: {Cell(r.FirstLabel)} and {Cell(r.SecondLabel)}\n\n");
        CombinedHeading(sb, r, "  \n");
        sb.Append('\n').Append(CombinedNote).Append("\n\n## How the workbooks were grouped\n\nWorkbooks of the same two translations are reviewers of one comparison.  Comparisons that share most of their source segments are runs of one text.\n\n");
        foreach (var line in GroupLines(r)) sb.Append("- ").Append(Cell(line)).Append('\n');

        Figures("All errors", f => f.All);
        Figures("Without the terminology errors", f => f.WithoutTerminology);
        sb.Append('\n');
        DependenceMarkdown(sb, r.ByEntry, r.EntryNotes);

        if (r.Agreements.Count > 0)
        {
            sb.Append("## Agreement between reviewers\n\n").Append(AgreementNote).Append("\n\n");
            sb.Append("| Comparison | Reviewers | Segments | Same verdict | Kappa | Both saw a difference | In the same direction | Identical translations |\n|---|---|---|---|---|---|---|---|\n");
            foreach (var a in r.Agreements)
                sb.Append(Invariant, $"| {Cell(a.Comparison)} | {Cell(a.First)}, {Cell(a.Second)} | {a.Segments} | {a.SameVerdict} ({Rate((double)a.SameVerdict / a.Segments)}) | {KappaText(a.Kappa)} | {a.BothDiffer} | {a.SameDirection} | {a.Identical} |\n");
            sb.Append('\n');
        }

        sb.Append("## Severity weights\n\n| Severity | Weight |\n|---|---|\n");
        foreach (var (name, weight) in r.Severities) sb.Append(Invariant, $"| {Cell(name)} | {weight:0.##} |\n");

        if (r.LeftOut.Count > 0)
        {
            sb.Append("\n## Still to classify\n\nThese segments are left out for every reviewer of that comparison.\n\n");
            foreach (var l in r.LeftOut) sb.Append("- ").Append(Cell(l)).Append('\n');
        }
        return sb.ToString();

        void Figures(string title, Func<CombinedFigure, PenaltyFigure> of)
        {
            sb.Append(Invariant, $"\n## {title}\n\n| | Segments | Words | Penalty: {Cell(r.FirstLabel)} | Penalty: {Cell(r.SecondLabel)} | Mean difference per segment | 95% interval | Better | Worse | Same | p |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var row in r.Figures)
            {
                var f = of(row);
                sb.Append(Invariant, $"| {Cell(row.Name)} | {f.Segments} | {f.Words} | {f.FirstPenalty:0.##} | {f.SecondPenalty:0.##} | {Signed(f.Mean)} | {RangeText(f.Interval)} | {f.Better} | {f.Worse} | {f.Same} | {(f.P is { } p ? PValue(p) : "n/a")} |\n");
            }
        }
    }

    private static void CombinedHeading(StringBuilder sb, CombinedReviewResult r, string end)
    {
        var runs = r.Texts.SelectMany(t => t.Runs).ToList();
        sb.Append(Invariant, $"Review workbooks: {runs.Sum(c => c.Reviewers.Count)}; comparisons: {runs.Count}; texts: {r.Texts.Count}.{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
        foreach (var w in r.Warnings) sb.Append(w).Append(end);
    }

    /// <summary>A line for each comparison: its text, translations, reviewers and segments.</summary>
    private static IEnumerable<string> GroupLines(CombinedReviewResult r) => r.Texts.SelectMany(t => t.Runs.Select(c => string.Create(Invariant,
        $"{c.Name} (\"{Shorten(t.Begins)}\"): {c.FirstLabel} ({c.First}) and {c.SecondLabel} ({c.Second}), termbase {c.Termbase}; reviewed in {string.Join(", ", c.Reviewers)}; {c.Scored} of {Segments(c.Segments)} classified{(c.Reviewers.Count > 1 ? " by every reviewer" : "")}.")));

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..60].TrimEnd() + "...";

    private static string FigureText(PenaltyFigure f) => string.Create(Invariant,
        $"mean {Signed(f.Mean)}, 95% interval {RangeText(f.Interval)}; penalty {f.FirstPenalty:0.##} / {f.SecondPenalty:0.##}; better {f.Better}, worse {f.Worse}, the same {f.Same}; {(f.P is null ? "no segment differs" : SignText(f.P))}");

    private static string Signed(double value) => value.ToString("+0.000;-0.000;0.000", Invariant);

    private static string RangeText((double Low, double High)? i) => i is { } x ? $"{Signed(x.Low)} to {Signed(x.High)}" : "n/a";

    private static string KappaText(double? kappa) => kappa is { } k ? k.ToString("0.00", Invariant) : "n/a";
}
