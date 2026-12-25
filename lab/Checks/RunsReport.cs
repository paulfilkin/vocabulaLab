using System.Text;

namespace VocabulaLab.Checks;

/// <summary>The figures across runs (<see cref="RunsCheck"/>) as a summary and as Markdown.</summary>
public static partial class Report
{
    private const string RunsNote = "The term figures are counted from the term statuses, not a judgement of the translation.  The confidence interval is Student's t over the runs: it covers how the model varies from run to run on this text, not other texts.  The termbase's effect stands out from that variation when the change's interval leaves out 0 and the conditions differ by more than two runs of the same condition do.";

    private const string RunsEntriesNote = "Consistent and mixed entries are shares of the entries in two or more segments.  " + ConsistentNote + "  " + MixedNote + "  compare_translations lists one run's mixed entries.";

    private const string TwoIntervalsNote = "The interval over the runs covers whether this model would do it again on this text; the interval by entry, whether other terms would show it too.";

    private const string PairsTestNote = "It counts every pair as separate evidence, also the pairs of one entry; the figures by entry don't.";

    /// <summary>Saves the runs' Markdown report, named runs_ and the run's ID and the time; returns its path.</summary>
    public static string Write(RunsResult r, string? folder = null, DateTime? now = null) =>
        Save("runs_" + Path.GetFileName(Path.TrimEndingDirectorySeparator(r.Folder)) + ".x", Markdown(r), folder, now);

    /// <summary>The figures over the runs, the change by entry, each run's preferred-term share, the run to run variation and the warnings.</summary>
    public static string Summary(RunsResult r, string? reportPath)
    {
        var sb = new StringBuilder();
        RunsHeading(sb, r, "\n");
        sb.Append("\nOver the runs, without / with the termbase, and the change (mean; lowest to highest; 95% confidence interval):\n");
        foreach (var f in r.Figures) sb.Append(Invariant, $"- {f.Name}: {ShareText(f.Without)} / {ShareText(f.With)}; change {PointsText(f.Change)}\n");
        sb.Append(Invariant, $"- {DirectionText(r)}\n");
        sb.Append(Invariant, $"- {RunsEntriesNote}\n");
        ByEntrySummary(sb, r.ByEntry);
        if (r.ByEntry.Changed.Count > 0) sb.Append("- ").Append(TwoIntervalsNote).Append('\n');
        ReferenceSummary(sb, r.Reference, "without the termbase", "with the termbase");
        sb.Append("\nEach run, preferred term without / with the termbase, with the exact sign test on the pairs gained and lost.  ").Append(PairsTestNote).Append('\n');
        foreach (var x in r.Runs) sb.Append(Invariant, $"- run {x.Run}: {Rate(x.Effect.First.Preferred)} / {Rate(x.Effect.Second.Preferred)} ({Change(x.Effect.First.Preferred, x.Effect.Second.Preferred)}); gained {x.Gained}, lost {x.Lost}, {SignText(x.P)}\n");
        sb.Append("\nRun to run (segments whose text differs; segment and entry pairs whose term outcome differs):\n");
        foreach (var (name, v) in VariationRows(r)) sb.Append(Invariant, $"- {name}: {Rate(v.Text)}; {Rate(v.Terms)} ({Comparisons(v)})\n");
        if (r.Warnings.Count > 0) sb.Append("\nWarnings:\n");
        foreach (var w in r.Warnings) sb.Append("- ").Append(w).Append('\n');
        sb.Append('\n').Append(RunsNote).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    public static string Markdown(RunsResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Figures across runs: {Cell(Path.GetFileName(Path.TrimEndingDirectorySeparator(r.Folder)))}\n\n");
        RunsHeading(sb, r, "  \n");
        sb.Append('\n').Append(RunsNote).Append("\n\n");
        if (r.Warnings.Count > 0)
        {
            sb.Append("## Warnings\n\n");
            foreach (var w in r.Warnings) sb.Append("- ").Append(Cell(w)).Append('\n');
            sb.Append('\n');
        }

        sb.Append("## Over the runs\n\nEach figure is the mean, the lowest and highest run, and the mean's 95% confidence interval.\n\n");
        sb.Append("| | Without the termbase | With the termbase | Change |\n|---|---|---|---|\n");
        foreach (var f in r.Figures) sb.Append(Invariant, $"| {f.Name} | {ShareText(f.Without)} | {ShareText(f.With)} | {PointsText(f.Change)} |\n");
        sb.Append('\n').Append(DirectionText(r)).Append("\n\n").Append(RunsEntriesNote).Append("\n\n");
        ByEntryMarkdown(sb, r.ByEntry, "##", TwoIntervalsNote);
        ReferenceMarkdown(sb, r.Reference, "without the termbase", "with the termbase");

        sb.Append("## Each run\n\nEach rate is without / with the termbase.  Gained and lost are the segment and entry pairs that have the preferred term only with, and only without, the termbase; p is the exact sign test on them (McNemar's test).  ").Append(PairsTestNote).Append("\n\n");
        sb.Append("| Run | Segments | Untranslated | Pairs | Preferred term | Change | Preferred or admitted | Forbidden | Consistent | Mixed | Gained | Lost | p |\n|---|---|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var x in r.Runs)
        {
            var (a, b) = (x.Effect.First, x.Effect.Second);
            sb.Append(Invariant, $"| {x.Run} | {x.Segments} | {x.UntranslatedWithout} / {x.UntranslatedWith} | {x.Effect.Compared} | {Rate(a.Preferred)} / {Rate(b.Preferred)} | {Change(a.Preferred, b.Preferred)} | {Rate(a.Accepted)} / {Rate(b.Accepted)} | {Rate(a.Forbidden)} / {Rate(b.Forbidden)} | {Rate(a.Consistent)} / {Rate(b.Consistent)} | {Rate(a.Mixed)} / {Rate(b.Mixed)} | {x.Gained} | {x.Lost} | {(x.P is { } p ? PValue(p) : "n/a")} |\n");
        }

        sb.Append("\n## Run to run\n\nHow much two translations of the same text differ, averaged over the comparisons.\n\n");
        sb.Append("| Compared | Comparisons | Segments whose text differs | Pairs whose term outcome differs |\n|---|---|---|---|\n");
        foreach (var (name, v) in VariationRows(r)) sb.Append(Invariant, $"| {name} | {v.Comparisons} | {Rate(v.Text)} | {Rate(v.Terms)} |\n");

        sb.Append("\n## Models returned\n\n");
        if (r.ModelsReturned.Count == 0) sb.Append("The service's responses named no model.\n");
        foreach (var (model, files) in r.ModelsReturned) sb.Append(Invariant, $"- {Cell(model)}: {string.Join(", ", files)}\n");
        return sb.ToString();
    }

    private static void RunsHeading(StringBuilder sb, RunsResult r, string end)
    {
        sb.Append(Invariant, $"Run folder: {r.Folder}{end}");
        sb.Append(Invariant, $"Model: {r.Provider} {r.Model}; returned: {(r.ModelsReturned.Count == 0 ? "no name" : string.Join(", ", r.ModelsReturned.Keys))}{end}");
        sb.Append(Invariant, $"Source: {r.Source}{end}");
        if (r.Reference is { } reference) sb.Append(Invariant, $"Reference: {reference.Path}{end}");
        sb.Append(Invariant, $"Termbase: {r.Termbase}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
        sb.Append(Invariant, $"Runs compared: {r.Runs.Count} of {r.RunsAsked}.{end}");
        if (r.Runs.Count == 1) sb.Append(Invariant, $"With one run there is no confidence interval and no run to run variation: make at least three.{end}");
    }

    private static IEnumerable<(string, Variation)> VariationRows(RunsResult r) =>
    [
        ("Two runs without the termbase", r.WithoutToWithout),
        ("Two runs with the termbase", r.WithToWith),
        ("Without and with, in the same run", r.Between),
    ];

    private static string Comparisons(Variation v) => v.Comparisons == 1 ? "1 comparison" : string.Create(Invariant, $"{v.Comparisons} comparisons");

    private static string DirectionText(RunsResult r)
    {
        var (higher, lower, same) = r.Direction;
        return string.Create(Invariant, $"Runs with a higher preferred-term share with the termbase: {higher}; lower: {lower}; the same: {same}.");
    }

    private static string SignText(double? p) => p is { } x ? $"sign test p {(x < 0.0001 ? "" : "= ")}{PValue(x)}" : "no pair changed";

    private static string PValue(double p) => p < 0.0001 ? "< 0.0001" : p.ToString("0.####", Invariant);

    /// <summary>A share over the runs; its interval is kept to what a share can be.</summary>
    private static string ShareText(Spread? s) => s is null ? "n/a"
        : string.Create(Invariant, $"{s.Mean * 100:0.0}%") + (s.Interval is { } i
            ? string.Create(Invariant, $" ({s.Low * 100:0.0} to {s.High * 100:0.0}; CI {Math.Max(0, i.Low) * 100:0.0} to {Math.Min(1, i.High) * 100:0.0})") : "");

    private static string PointsText(Spread? s) => s is null ? "n/a"
        : string.Create(Invariant, $"{s.Mean * 100:+0.0;-0.0;0.0} points") + (s.Interval is { } i
            ? string.Create(Invariant, $" ({s.Low * 100:+0.0;-0.0;0.0} to {s.High * 100:+0.0;-0.0;0.0}; CI {i.Low * 100:+0.0;-0.0;0.0} to {i.High * 100:+0.0;-0.0;0.0})") : "");
}
