using System.Text;

namespace VocabulaLab.Checks;

/// <summary>A results pack (<see cref="ResultsPack"/>) in words: the pack's own Results.md, and the answer for the person who made it.</summary>
public static partial class Report
{
    private const string EntryNumbersNote = "Entries are given by their number in the termbase, which means something only to someone who has it.";

    /// <summary>What a pack never has, for the pack and the answer.</summary>
    private static readonly string[] PackLeavesOut =
    [
        "The source text and the translations, also of segments that failed.",
        "The termbase's terms, definitions and notes, and the examples sent to the model.",
        "File names, folders, the names of the runs, error messages, and the name of the variable with the service's key.",
        "The termbase's own names for its languages: the standard names stand for them, also in the prompts.",
    ];

    private static readonly string[] PackToAdd =
    [
        "Who the reviewers were, such as their languages and experience, and whether they were people or a model.",
        "Automatic scores (chrF and COMET), which are in the report of score_translations.",
        "What the text and the termbase are, as far as that can be published.",
    ];

    /// <summary>The answer for the person: where the pack is, what is in it, and what to look at before it is published.</summary>
    public static string ShortAnswer(ResultsPackResult r, string folder)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"**Results pack written** ({Many(r.Runs.Count, "run set")}, {(r.Reviews.Count == 0 ? "no reviews" : Many(r.Reviews.Sum(v => v.Comparisons.Sum(c => c.Reviewers)), "review workbook"))})\n\n");
        foreach (var s in r.Runs)
            sb.Append(Invariant, $"- {s.Name}: {s.SourceLanguage} to {s.TargetLanguage}, {Segments(s.Segments)}, {Many(s.Runs, "run")}, {string.Join(", ", s.Conditions.Select(c => $"'{c.Name}'"))}; model: {s.Model}\n");
        sb.Append("\n**Left out**\n");
        foreach (var line in PackLeavesOut) sb.Append("- ").Append(line).Append('\n');
        if (r.Runs.Any(s => s.InstructionsLength > 0 && s.Instructions is null)) sb.Append("- Your own instructions to the model.  The pack gives their length.\n");

        sb.Append("\n**Before you publish it**\n");
        if (r.Runs.Any(s => s.Instructions is not null)) sb.Append("- Your own instructions are in it, as you asked: check that they name nothing confidential.\n");
        sb.Append("- Read Results.md, and check the names of the models.\n");
        sb.Append("- Add what the pack doesn't have: who the reviewers were, and any automatic scores.\n");
        if (r.Runs.Where(s => s.Notes.Count > 0).ToList() is { Count: > 0 } noted)
        {
            sb.Append("\n**Notes**\n");
            foreach (var s in noted) foreach (var n in s.Notes) sb.Append(Invariant, $"- {s.Name}: {n}\n");
        }
        sb.Append(Invariant, $"\nThe pack: {folder}\n");
        return sb.ToString();
    }

    /// <summary>For the model, beside the short answer: the pack's folder and files, and the main figure of each comparison.</summary>
    public static string Summary(ResultsPackResult r, string folder)
    {
        var sb = new StringBuilder();
        sb.Append(Invariant, $"The pack: {folder}\nFiles: {string.Join(", ", ResultsPackWriter.Files(r).Select(f => f.Name))}.\n\nThe preferred term's share, the mean of the runs:\n");
        foreach (var s in r.Runs)
            foreach (var c in s.Comparisons)
                sb.Append(Invariant, $"- {s.Name}, '{c.Baseline}' {Rate(c.Figures[0].Value(ResultsPack.OfBaseline)?.Mean)}, '{c.Condition}' {Rate(c.Figures[0].Value(ResultsPack.OfCondition)?.Mean)}; by entry {PackTest(c.Tests[0])}\n");
        foreach (var v in r.Reviews)
            sb.Append(Invariant, $"\nBlind review of '{v.Condition}' against '{v.Baseline}', all errors: {FigureText(v.Figures[0].All)}\n");
        return sb.ToString();
    }

    public static string Markdown(ResultsPackResult r)
    {
        var sb = new StringBuilder("# Results of a translation experiment\n\n");
        sb.Append(Invariant, $"Made with vocabulaLab {r.Lab}{CommitText(r.LabCommit)}, with vocabula's terminology library{CommitText(r.VocabulaCommit)}.\n\n");
        sb.Append("Each run set is one text, translated several times by a model in each of its conditions.  The term figures count how often the translations have the termbase's terms.  They don't judge the translation.\n\n");
        sb.Append("## What is left out\n\nThis pack can be published when the text and the termbase are confidential, so it doesn't have:\n\n");
        foreach (var line in PackLeavesOut) sb.Append("- ").Append(line).Append('\n');
        if (r.Runs.Any(s => s.InstructionsLength > 0 && s.Instructions is null)) sb.Append("- The person's own instructions to the model.  Their length is given with the settings.\n");
        sb.Append("\nStill to be added by the person who publishes it:\n\n");
        foreach (var line in PackToAdd) sb.Append("- ").Append(line).Append('\n');

        foreach (var s in r.Runs) RunSet(sb, s);
        for (var i = 0; i < r.Reviews.Count; i++) PackReview(sb, r.Reviews[i], r.Reviews.Count > 1);

        sb.Append("\n## How to read it\n\n");
        foreach (var line in new[]
        {
            EntryNumbersNote,
            RunsEntriesNote.Replace("  compare_translations lists one run's mixed entries.", "", StringComparison.Ordinal),
            "A pair is a segment and an entry whose source term is in it, translated in both conditions.",
            $"Preferred terms the source doesn't have.  {AddedMeans}  {AddedNote}",
            "The intervals over the runs are Student's t: they cover how the model varies from run to run on this text, not other texts.",
            $"By entry, the interval resamples entries and the test is an exact sign-flip test on their net changes.  {ByEntryNote}",
            $"p in the table of runs is an exact sign test on the pairs gained and lost.  {PairsTestNote}",
            "A checksum doesn't reveal a text.  Someone who has the same file can confirm with it that the file was used.  The translations' checksums are of the files as they were when this pack was made.",
            "A commit is the last one the program was built from.  Changes that weren't committed don't show.",
            "The CSV files have all the figures: shares from 0 to 1, changes of shares the same way, and changes by entry in percentage points.",
        }) sb.Append("- ").Append(line).Append('\n');
        return sb.ToString();
    }

    private static string CommitText(string? commit) => commit is null ? "" : $" (commit {commit[..10]})";

    private static void RunSet(StringBuilder sb, PackedRun s)
    {
        sb.Append(Invariant, $"\n## {s.Name}\n\n");
        foreach (var n in s.Notes) sb.Append("- ").Append(n).Append('\n');
        if (s.Notes.Count > 0) sb.Append('\n');
        sb.Append("| Setting | Value |\n|---|---|\n");
        void Row(string name, string? value) => sb.Append(Invariant, $"| {name} | {Cell(value ?? "not recorded")} |\n");
        Row("Languages", $"{s.SourceLanguage} to {s.TargetLanguage}");
        Row("Segments", string.Create(Invariant, $"{s.Segments}, {s.SegmentsWithTerms} with a termbase term"));
        Row("Service", $"{s.Provider}, {s.Address}");
        Row("Model", s.Model + (s.ModelRenamed ? " (a name given for this publication)" : ""));
        var models = s.Files.SelectMany(f => f.Models).GroupBy(m => m.Key).Select(g => $"{g.Key} ({Many(g.Sum(m => m.Value), "response")})").ToList();
        Row("Model named in the responses", models.Count == 0 ? "none" : string.Join(", ", models));
        Row("Temperature", s.Temperature?.ToString("0.###", Invariant) ?? "not sent");
        Row("Seed", s.Seed?.ToString(Invariant) ?? "not sent");
        Row("Segments in a request", s.BatchSize.ToString(Invariant));
        Row("Runs", s.Runs.ToString(Invariant));
        Row("The person's own instructions", s.InstructionsLength == 0 ? "none" : string.Create(Invariant, $"{s.InstructionsLength} characters{(s.Instructions is null ? ", left out" : ", below")}"));
        Row("Started", s.Started?.ToString("yyyy-MM-dd HH:mm 'UTC'", Invariant));
        Row("Finished", s.Finished?.ToString("yyyy-MM-dd HH:mm 'UTC'", Invariant));
        Row("Made with", $"vocabulaLab {s.Lab ?? "(version not recorded)"}{(s.LabCommit is null ? ", commit not recorded" : CommitText(s.LabCommit))}");
        Row("Source, SHA-256", s.SourceSha256);
        Row("Termbase, SHA-256", s.TermbaseSha256);
        if (s.CleanedSha256 is not null) Row("Cleaned termbase, SHA-256", s.CleanedSha256);
        if (s.ReferenceSha256 is not null) Row("Reference translation, SHA-256", s.ReferenceSha256);

        sb.Append("\n### Conditions and prompts\n");
        foreach (var c in s.Conditions)
        {
            sb.Append(Invariant, $"\n**'{c.Name}'**{(c.ComparedWith is null ? "" : $", meant to be compared with '{c.ComparedWith}'")}\n\n{ConditionText(c.Name)}\n\n");
            if (c.Counts.Count > 0) sb.Append(string.Join("; ", c.Counts.Select(x => string.Create(Invariant, $"{x.Name}: {x.Value}")))).Append(".\n\n");
            if (c.Prompt is null) sb.Append("The prompt is left out: it isn't in this version's own wording.\n");
            else sb.Append("```text\n").Append(c.Prompt).Append("\n```\n");
        }
        if (s.Instructions is { } instructions) sb.Append("\nThe person's own instructions, at the end of every prompt:\n\n").Append(Quoted(instructions));

        foreach (var c in s.Comparisons) PackComparison(sb, c);

        sb.Append("\n### The translations\n\n| Run | Condition | Translated | Failed | Requests | Input tokens | Output tokens | SHA-256 |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var f in s.Files)
            sb.Append(Invariant, $"| {f.Run} | {f.Condition} | {f.Translated} | {f.Failed} | {f.Requests} | {f.InputTokens} | {f.OutputTokens} | {f.Sha256 ?? "the file is gone"} |\n");
    }

    /// <summary>What a condition sends, for a reader who doesn't know the Lab: several have the same prompt and differ in the terms only.</summary>
    internal static string ConditionText(string name) => name switch
    {
        "without" => "No terminology is sent.",
        "with" => "Each segment is sent with the termbase entries whose source term is in it: their preferred, admitted and forbidden terms.",
        "unrelated" => "A control: each segment is sent with as many entries as in 'with', but ones that have nothing to do with it.",
        "whole" => "Every entry of the termbase is sent once with each request, and none with a segment.",
        "noforbidden" => "As 'with', but without the forbidden terms and the instruction not to use them.",
        "definitions" => "As 'with', and each entry also has its definition and notes.",
        "inflected" => "As 'with', and the prompt also has examples of terms fitted into sentences.",
        "repair" => "The translation of 'without' is corrected: only the segments where a preferred term is missing are sent again, with their terms and that translation.",
        "cleaned" => "As 'with', but with the terms of a second termbase, such as the same one after a clean-up.",
        _ when name.StartsWith("wrong", StringComparison.Ordinal) => $"As 'with', but {name["wrong".Length..]}% of the entries in the text are sent with the target terms of another entry.",
        _ => "",
    };

    private static string Quoted(string text) => string.Concat(text.ReplaceLineEndings("\n").Split('\n').Select(l => $"> {l}\n"));

    private static void PackComparison(StringBuilder sb, PackedComparison c)
    {
        sb.Append(Invariant, $"\n### '{c.Condition}' against '{c.Baseline}'\n\nRuns compared: {c.Runs.Count}.  Each figure is the mean, the lowest and highest run, and the mean's 95% confidence interval.{(c.AgainstCleaned ? "  Checked against the cleaned termbase, except where the original one is named." : "")}\n");
        foreach (var group in c.Figures.GroupBy(f => f.Group))
        {
            var sides = new[] { ResultsPack.OfBaseline, ResultsPack.OfCondition, ResultsPack.OfChange, ResultsPack.OfReference, ResultsPack.OfBetween }
                .Where(of => group.Any(f => f.Value(of) is not null)).ToList();
            sb.Append(Invariant, $"\n**{group.Key}**\n\n| | {string.Join(" | ", sides.Select(Head))} |\n|---|{string.Concat(sides.Select(_ => "---|"))}\n");
            foreach (var f in group)
                sb.Append(Invariant, $"| {f.Name}{(f.Unit == ResultsPack.Share ? "" : $" ({f.Unit})")} | {string.Join(" | ", sides.Select(of => PackValue(f, of)))} |\n");
        }
        string Head(string of) => of == ResultsPack.OfBaseline ? $"'{c.Baseline}'" : of == ResultsPack.OfCondition ? $"'{c.Condition}'"
            : of == ResultsPack.OfBetween ? "Between the two in one run" : Upper(of);

        foreach (var t in c.Tests)
        {
            sb.Append(Invariant, $"\n**By entry: {Lower(t.Group)}, {Lower(t.Measure)}**\n\n{EntryCount(t.Entries.Count)} in {Many(t.Pairs, "pair")} over the runs; {PackTest(t)}.\n");
            if (t.Changed == 0) continue;
            sb.Append("\n| Entry | Pairs | Net change | Points |\n|---|---|---|---|\n");
            foreach (var e in t.Entries.Where(e => e.Net != 0).OrderByDescending(e => Math.Abs(e.Net)).ThenBy(e => e.Number))
                sb.Append(Invariant, $"| Entry {e.Number} | {e.Pairs} | {e.Net:+0;-0;0} | {e.Points:+0.0;-0.0;0.0} |\n");
        }

        sb.Append(Invariant, $"\n**Each run** ('{c.Baseline}' / '{c.Condition}')\n\n| Run | Pairs | Untranslated segments | Preferred term | Forbidden | Gained | Lost | p |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var x in c.Runs)
            sb.Append(Invariant, $"| {x.Run} | {x.Effect.Compared} | {x.UntranslatedFirst} / {x.UntranslatedSecond} | {Rate(x.Effect.First.Preferred)} / {Rate(x.Effect.Second.Preferred)} | {Rate(x.Effect.First.Forbidden)} / {Rate(x.Effect.Second.Forbidden)} | {x.Gained} | {x.Lost} | {(x.P is { } p ? PValue(p) : "n/a")} |\n");
    }

    private static string PackValue(PackedFigure f, string of) => f.Value(of) is not { } v ? ""
        : f.Unit != ResultsPack.Share ? string.Create(Invariant, $"{(of == ResultsPack.OfChange ? $"{v.Mean:+0.0;-0.0;0.0}" : $"{v.Mean:0.0}")}")
            + (v.Interval is { } i ? string.Create(Invariant, $" ({v.Low:0.#} to {v.High:0.#}; CI {i.Low:0.0} to {i.High:0.0})") : "")
        : of == ResultsPack.OfChange ? PointsText(v) : ShareText(v);

    private static string EntryCount(int n) => n == 1 ? "1 entry" : $"{Thousands(n)} entries";

    private static string PackTest(PackedTest t) => t.P is not { } p ? "no entry changed"
        : string.Create(Invariant, $"{EntryCount(t.Changed)} changed; change {t.Change:+0.0;-0.0;0.0} points{(t.Interval is { } i ? $", 95% interval {i.Low.ToString("+0.0;-0.0;0.0", Invariant)} to {i.High.ToString("+0.0;-0.0;0.0", Invariant)}" : "")}; p {(p < 0.0001 ? "" : "= ")}{PValue(p)}{CorrectedText(t.Comparisons, t.CorrectedP)}");

    private static void PackReview(StringBuilder sb, PackedReview v, bool several)
    {
        sb.Append(Invariant, $"\n## Blind review: '{v.Condition}' against '{v.Baseline}'{(several ? $", {v.SourceLanguage} to {v.TargetLanguage}" : "")}\n\nThe first translation is that of '{v.Baseline}' and the second that of '{v.Condition}'.  {CombinedNote}\n\n");
        sb.Append("Reviewer 1 and Reviewer 2 are those of one run.  They aren't always the same people in another one.\n\n| Reviewed | Reviewers | Segments | Classified by all of them |\n|---|---|---|---|\n");
        foreach (var c in v.Comparisons) sb.Append(Invariant, $"| {c.Name} | {c.Reviewers} | {c.Segments} | {c.Scored} |\n");
        foreach (var (title, of) in new (string, Func<PackedPenalty, PenaltyFigure>)[] { ("All errors", f => f.All), ("Without the terminology errors", f => f.WithoutTerminology) })
        {
            sb.Append(Invariant, $"\n**{title}**\n\n| | Segments | Words | Penalty: '{v.Baseline}' | Penalty: '{v.Condition}' | Mean difference per segment | 95% interval | Better | Worse | Same | p |\n|---|---|---|---|---|---|---|---|---|---|---|\n");
            foreach (var row in v.Figures)
            {
                var f = of(row);
                sb.Append(Invariant, $"| {row.Name} | {f.Segments} | {f.Words} | {f.FirstPenalty:0.##} | {f.SecondPenalty:0.##} | {Signed(f.Mean)} | {RangeText(f.Interval)} | {f.Better} | {f.Worse} | {f.Same} | {(f.P is { } p ? PValue(p) : "n/a")} |\n");
            }
        }
        if (v.Agreements.Count > 0)
        {
            sb.Append(Invariant, $"\n**Agreement between reviewers**\n\n{AgreementNote}\n\n| | Reviewers | Segments | Same verdict | Kappa | Both saw a difference | In the same direction | Identical translations |\n|---|---|---|---|---|---|---|---|\n");
            foreach (var a in v.Agreements)
                sb.Append(Invariant, $"| {a.Comparison} | {a.First}, {a.Second} | {a.Segments} | {a.SameVerdict} ({Rate((double)a.SameVerdict / a.Segments)}) | {KappaText(a.Kappa)} | {a.BothDiffer} | {a.SameDirection} | {a.Identical} |\n");
        }
        if (v.WithoutEntries.Count > 0)
        {
            sb.Append("\n**The mean difference without one entry's segments**\n\nThe entries that move the mean most, and those that stand out from random sets of as many segments.\n\n| Of | Entry | Segments | Mean without it | 95% interval | Random sets that move it as far |\n|---|---|---|---|---|---|\n");
            foreach (var (name, entries) in v.WithoutEntries)
                foreach (var e in entries)
                    sb.Append(Invariant, $"| {name} | {e.Entry} | {e.Segments} | {(e.Mean is { } m ? Signed(m) : "n/a")} | {RangeText(e.Interval)} | {(e.AsFar is { } n ? $"{n} of {EntryDependence.Sets}" : "n/a")} |\n");
        }
        if (v.EntriesWithoutNumbers) sb.Append("\nSome workbooks are from an earlier version and have no entry numbers, so what the result depends on by entry is left out or not complete.\n");

        sb.Append("\nreview_errors.csv has the errors each reviewer marked, by category and severity.\n");
        sb.Append(Invariant, $"\nSeverity weights: {string.Join(", ", v.Severities.Select(x => string.Create(Invariant, $"{x.Name} {x.Weight:0.##}")))}.\n");
    }
}
