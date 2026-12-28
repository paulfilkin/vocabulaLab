using System.Text;
using VocabulaLab.Translation;

namespace VocabulaLab.Checks;

/// <summary>
/// The figures across runs (<see cref="RunsCheck"/>) as a summary and as Markdown.  A run with one comparison has its
/// figures only; one with several has them side by side first, and then each one's figures.
/// </summary>
public static partial class Report
{
    private static string RunsNote(RunsResult r) => $"The term figures are counted from the term statuses, not a judgement of the translation.  The confidence interval is Student's t over the runs: it covers how the model varies from run to run on this text, not other texts.  {(r.Comparisons is [var only] && Sides.OfTermbase(only) ? "The termbase's" : "A condition's")} effect stands out from that variation when the change's interval leaves out 0 and the conditions differ by more than two runs of the same condition do.";

    private const string SeveralNote = "With several comparisons, one can come out below p = 0.05 by chance.  The corrected p takes all of them into account (Holm's method), and decides which are shown.  The intervals and the sign tests of single runs aren't corrected, and neither is another report on the same run with another baseline.";

    private const string RunsEntriesNote = "Consistent and mixed entries are shares of the entries in two or more segments.  " + ConsistentNote + "  " + MixedNote + "  compare_translations lists one run's mixed entries.";

    private const string TwoIntervalsNote = "The interval over the runs covers whether this model would do it again on this text; the interval by entry, whether other terms would show it too.";

    private const string PairsTestNote = "It counts every pair as separate evidence, also the pairs of one entry; the figures by entry don't.";

    private const string OneRunNote = "With one run there is no confidence interval and no run to run variation: make at least three.";

    /// <summary>Saves the runs' Markdown report, named runs_ and the run's ID and the time; returns its path.</summary>
    public static string Write(RunsResult r, string? folder = null, DateTime? now = null) =>
        Save("runs_" + Path.GetFileName(Path.TrimEndingDirectorySeparator(r.Folder)) + ".x", Markdown(r), folder, now);

    /// <summary>The figures over the runs, the change by entry, each run's preferred-term share, the run to run variation and the warnings.</summary>
    public static string Summary(RunsResult r, string? reportPath)
    {
        var sb = new StringBuilder();
        RunsHeading(sb, r, "\n");
        if (r.Comparisons is [var only]) ComparisonSummary(sb, only, null);
        else
        {
            sb.Append(Invariant, $"\nThe {r.Comparisons.Count} comparisons, by the preferred term's share (the mean of the runs) and the test by entry:\n");
            foreach (var c in r.Comparisons)
                sb.Append(Invariant, $"- {Title(c)}{Against(r, c)}: {SideBySide((c.Baseline, c.Condition), Rate(c.Figures[0].First?.Mean), Rate(c.Figures[0].Second?.Mean))}; change {Points(c.Figures[0].Change)}; entries changed {c.ByEntry.Changed.Count}; {TestText(c.ByEntry)}: {Verdict(c.ByEntry)}\n");
            sb.Append("- ").Append(SeveralNote).Append('\n');
            foreach (var c in r.Comparisons)
            {
                sb.Append(Invariant, $"\n=== {Title(c)} ===\n");
                RunsCompared(sb, r, c, "\n");
                ComparisonSummary(sb, c, (c.Baseline, c.Condition));
            }
        }
        if (r.Warnings.Count > 0) sb.Append("\nWarnings:\n");
        foreach (var w in r.Warnings) sb.Append("- ").Append(w).Append('\n');
        sb.Append('\n').Append(RunsNote(r)).Append('\n');
        if (reportPath is not null) sb.Append(Invariant, $"\nThe full report: {reportPath}\n");
        return sb.ToString();
    }

    /// <summary>
    /// Two translations' figures, and the reference's, side by side; each with whose it is when <paramref name="names"/> are
    /// given.  One of several comparisons has them, as its title names the condition before its baseline, the other way round
    /// than the figures, and a model that passes the figures on leaves out the heading with their order.
    /// </summary>
    private static string SideBySide((string First, string Second)? names, string first, string second, string? reference = null) => names is { } n
        ? $"'{n.First}' {first}, '{n.Second}' {second}{(reference is null ? "" : $", the reference {reference}")}"
        : $"{first} / {second}{(reference is null ? "" : $" / {reference}")}";

    private static void ComparisonSummary(StringBuilder sb, RunsComparison r, (string First, string Second)? names)
    {
        var sides = Sides.Of(r);
        sb.Append(Invariant, $"\nOver the runs, {sides.Both}, and the change (mean; lowest to highest; 95% confidence interval):\n");
        foreach (var f in r.Figures) sb.Append(Invariant, $"- {f.Name}: {SideBySide(names, ShareText(f.First), ShareText(f.Second))}; change {PointsText(f.Change)}\n");
        sb.Append(Invariant, $"- {DirectionText(r, sides)}\n");
        sb.Append(Invariant, $"- {RunsEntriesNote}\n");
        ByEntrySummary(sb, r.ByEntry);
        if (r.ByEntry.Changed.Count > 0) sb.Append("- ").Append(TwoIntervalsNote).Append('\n');
        WrongSummary(sb, r);
        ForbiddenSummary(sb, r);
        DefinitionSummary(sb, r);
        InflectionSummary(sb, r);
        CleanedSummary(sb, r);
        RepairSummary(sb, r);
        AddedSummary(sb, r, sides, names);
        ReferenceSummary(sb, r.Reference, sides.First, sides.Second, names);
        sb.Append(Invariant, $"\nEach run, preferred term {sides.Both}, with the exact sign test on the pairs gained and lost.  ").Append(PairsTestNote).Append('\n');
        foreach (var x in r.Runs) sb.Append(Invariant, $"- run {x.Run}: {SideBySide(names, Rate(x.Effect.First.Preferred), Rate(x.Effect.Second.Preferred))} ({Change(x.Effect.First.Preferred, x.Effect.Second.Preferred)}); gained {x.Gained}, lost {x.Lost}, {SignText(x.P)}\n");
        sb.Append("\nRun to run (segments whose text differs; segment and entry pairs whose term outcome differs):\n");
        foreach (var (name, v) in VariationRows(r, sides)) sb.Append(Invariant, $"- {name}: {Rate(v.Text)}; {Rate(v.Terms)} ({Comparisons(v)})\n");
    }

    public static string Markdown(RunsResult r)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"# Figures across runs: {Cell(Path.GetFileName(Path.TrimEndingDirectorySeparator(r.Folder)))}\n\n");
        RunsHeading(sb, r, "  \n");
        sb.Append('\n').Append(RunsNote(r)).Append("\n\n");
        if (r.Warnings.Count > 0)
        {
            sb.Append("## Warnings\n\n");
            foreach (var w in r.Warnings) sb.Append("- ").Append(Cell(w)).Append('\n');
            sb.Append('\n');
        }

        if (r.Comparisons is [var only]) ComparisonMarkdown(sb, only, "##");
        else
        {
            sb.Append(Invariant, $"## The comparisons\n\nThe preferred term's share, the mean of the runs, and the test by entry.  {SeveralNote}\n\n");
            sb.Append("| Comparison | Runs | Baseline | Condition | Change | Entries changed | p | Corrected p | Result |\n|---|---|---|---|---|---|---|---|---|\n");
            foreach (var c in r.Comparisons)
                sb.Append(Invariant, $"| {Cell(Title(c) + Against(r, c))} | {c.Runs.Count} of {r.RunsAsked} | {Rate(c.Figures[0].First?.Mean)} | {Rate(c.Figures[0].Second?.Mean)} | {Points(c.Figures[0].Change)} | {c.ByEntry.Changed.Count} | {(c.ByEntry.P is { } p ? PValue(p) : "n/a")} | {(c.ByEntry.CorrectedP is { } corrected ? PValue(corrected) : "n/a")} | {Verdict(c.ByEntry)} |\n");
            foreach (var c in r.Comparisons)
            {
                sb.Append(Invariant, $"\n## {Cell(Title(c))}\n\n");
                RunsCompared(sb, r, c, "  \n");
                sb.Append('\n');
                ComparisonMarkdown(sb, c, "###");
            }
        }

        sb.Append("\n## Models returned\n\n");
        if (r.ModelsReturned.Count == 0) sb.Append("The service's responses named no model.\n");
        foreach (var (model, files) in r.ModelsReturned) sb.Append(Invariant, $"- {Cell(model)}: {string.Join(", ", files)}\n");
        return sb.ToString();
    }

    private static void ComparisonMarkdown(StringBuilder sb, RunsComparison r, string level)
    {
        var sides = Sides.Of(r);
        sb.Append(Invariant, $"{level} Over the runs\n\nEach figure is the mean, the lowest and highest run, and the mean's 95% confidence interval.\n\n");
        sb.Append(Invariant, $"| | {Cell(Upper(sides.First))} | {Cell(Upper(sides.Second))} | Change |\n|---|---|---|---|\n");
        foreach (var f in r.Figures) sb.Append(Invariant, $"| {f.Name} | {ShareText(f.First)} | {ShareText(f.Second)} | {PointsText(f.Change)} |\n");
        sb.Append('\n').Append(DirectionText(r, sides)).Append("\n\n").Append(RunsEntriesNote).Append("\n\n");
        ByEntryMarkdown(sb, r.ByEntry, level, TwoIntervalsNote);
        WrongMarkdown(sb, r, level);
        ForbiddenMarkdown(sb, r, level);
        DefinitionMarkdown(sb, r, level);
        InflectionMarkdown(sb, r, level);
        CleanedMarkdown(sb, r, level);
        RepairMarkdown(sb, r, level);
        AddedMarkdown(sb, r, sides, level);
        ReferenceMarkdown(sb, r.Reference, sides.First, sides.Second, level);

        sb.Append(Invariant, $"{level} Each run\n\nEach rate is {sides.Both}.  Gained and lost are the segment and entry pairs that have the preferred term {sides.Gained}; p is the exact sign test on them (McNemar's test).  ").Append(PairsTestNote).Append("\n\n");
        sb.Append("| Run | Segments | Untranslated | Pairs | Preferred term | Change | Preferred or admitted | Forbidden | Consistent | Mixed | Gained | Lost | p |\n|---|---|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var x in r.Runs)
        {
            var (a, b) = (x.Effect.First, x.Effect.Second);
            sb.Append(Invariant, $"| {x.Run} | {x.Segments} | {x.UntranslatedFirst} / {x.UntranslatedSecond} | {x.Effect.Compared} | {Rate(a.Preferred)} / {Rate(b.Preferred)} | {Change(a.Preferred, b.Preferred)} | {Rate(a.Accepted)} / {Rate(b.Accepted)} | {Rate(a.Forbidden)} / {Rate(b.Forbidden)} | {Rate(a.Consistent)} / {Rate(b.Consistent)} | {Rate(a.Mixed)} / {Rate(b.Mixed)} | {x.Gained} | {x.Lost} | {(x.P is { } p ? PValue(p) : "n/a")} |\n");
        }

        sb.Append(Invariant, $"\n{level} Run to run\n\nHow much two translations of the same text differ, averaged over the comparisons.\n\n");
        sb.Append("| Compared | Comparisons | Segments whose text differs | Pairs whose term outcome differs |\n|---|---|---|---|\n");
        foreach (var (name, v) in VariationRows(r, sides)) sb.Append(Invariant, $"| {name} | {v.Comparisons} | {Rate(v.Text)} | {Rate(v.Terms)} |\n");
    }

    /// <summary>
    /// What a comparison's two sides are called: with the termbase against without it in words, and any other condition
    /// by its name.
    /// </summary>
    private sealed record Sides(string First, string Second, string Both, string Higher, string Gained, string FirstTwice, string SecondTwice, string Between)
    {
        public static bool OfTermbase(RunsComparison c) => c.Baseline == Condition.Without.Name && c.Condition == Condition.With.Name;

        public static Sides Of(RunsComparison c)
        {
            if (OfTermbase(c))
                return new("without the termbase", "with the termbase", "without / with the termbase", "Runs with a higher preferred-term share with the termbase",
                    "only with, and only without, the termbase", "Two runs without the termbase", "Two runs with the termbase", "Without and with, in the same run");
            var (a, b) = ($"'{c.Baseline}'", $"'{c.Condition}'");
            return new(a, b, $"{a} / {b}", $"Runs with a higher preferred-term share in {b} than in {a}", $"only in {b}, and only in {a}",
                $"Two runs of {a}", $"Two runs of {b}", $"{a} and {b}, in the same run");
        }
    }

    private static string Title(RunsComparison c) => $"'{c.Condition}' against '{c.Baseline}'";

    private static string Points(Spread? s) => s is null ? "n/a" : string.Create(Invariant, $"{s.Mean * 100:+0.0;-0.0;0.0} points");

    /// <summary>The test by entry of one of several comparisons, its p and the corrected one.</summary>
    private static string TestText(EntryEffect e) => e is { P: { } p, CorrectedP: { } corrected }
        ? $"p {(p < 0.0001 ? "" : "= ")}{PValue(p)}, corrected {(corrected < 0.0001 ? "" : "= ")}{PValue(corrected)}" : "no test";

    private static string Verdict(EntryEffect e) => e.P is null ? "no entry changed"
        : e.TooFew ? "too few entries to tell"
        : e.Shown ? "shown"
        : e.P < 0.05 ? "not shown once corrected"
        : "not shown";

    private static void RunsHeading(StringBuilder sb, RunsResult r, string end)
    {
        sb.Append(Invariant, $"Run folder: {r.Folder}{end}");
        sb.Append(Invariant, $"Model: {r.Provider} {r.Model}; returned: {(r.ModelsReturned.Count == 0 ? "no name" : string.Join(", ", r.ModelsReturned.Keys))}{end}");
        sb.Append(Invariant, $"Source: {r.Source}{end}");
        if (r.Comparisons[0].Reference is { } reference) sb.Append(Invariant, $"Reference: {reference.Path}{end}");
        sb.Append(Invariant, $"{(r.CleanedTermbase is null ? "Termbase" : "Original termbase")}: {r.Termbase}{end}");
        if (r.CleanedTermbase is { } cleaned) sb.Append(Invariant, $"Cleaned termbase: {cleaned}{end}");
        sb.Append(Invariant, $"Source language: {r.SourceLanguage}; target language: {r.TargetLanguage}{end}");
        if (r.Comparisons is [var only]) RunsCompared(sb, r, only, end);
    }

    private static void RunsCompared(StringBuilder sb, RunsResult r, RunsComparison c, string end)
    {
        sb.Append(Invariant, $"Runs compared: {c.Runs.Count} of {r.RunsAsked}.{end}");
        if (c.Runs.Count == 1) sb.Append(Invariant, $"{OneRunNote}{end}");
        if (r.CleanedTermbase is not null) sb.Append(Invariant, $"Checked against: the {(c.Cleaned is null ? "original" : "cleaned")} termbase.{end}");
    }

    private static IEnumerable<(string, Variation)> VariationRows(RunsComparison r, Sides sides) =>
    [
        (sides.FirstTwice, r.WithinBaseline),
        (sides.SecondTwice, r.WithinCondition),
        (sides.Between, r.Between),
    ];

    private static string Comparisons(Variation v) => v.Comparisons == 1 ? "1 comparison" : string.Create(Invariant, $"{v.Comparisons} comparisons");

    private static string DirectionText(RunsComparison r, Sides sides)
    {
        var (higher, lower, same) = r.Direction;
        return string.Create(Invariant, $"{sides.Higher}: {higher}; lower: {lower}; the same: {same}.");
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
