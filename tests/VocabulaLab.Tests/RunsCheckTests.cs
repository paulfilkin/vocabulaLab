using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>compare_runs on a run folder made here, against figures worked out by hand.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class RunsCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private static readonly string[] Sources = ["The printer is ready.", "Connect the power cable.", "Switch the printer off.", "Close the lid."];

    public RunsCheckTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(_termbase, def);
        Add(tb, "printer", ("Drucker", "preferred"), ("Printer", "deprecated"));
        Add(tb, "power cable", ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static void Add(TtbTermbase tb, string en, params (string Term, string Status)[] de)
    {
        var e = Entry.New();
        e.AddLanguage("English", "EN-GB").AddTerm(en);
        var german = e.AddLanguage("German", "DE-DE");
        foreach (var (term, status) in de) german.AddTerm(term).AddField("Status", status);
        tb.AddEntry(e, "test");
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>A run's file from the three terms used in its three segments with one; a null leaves the segment untranslated.</summary>
    private static void Tmx(string folder, int run, bool with, params string?[] terms)
    {
        string?[] texts = [terms[0] is { } a ? $"Der {a} ist bereit." : null, terms[1] is { } b ? $"Schließen Sie das {b} an." : null,
            terms[2] is { } c ? $"Schalten Sie den {c} aus." : null, "Schließen Sie den Deckel."];
        TmxWriter.Write(Path.Combine(folder, TranslationRun.FileName(run, with)), "en-GB", "de-DE",
            Sources.Select((s, i) => new SourceUnit(i + 1, $"{i + 1}", s, [])).ToList(),
            texts.Select((t, i) => (t, i)).Where(x => x.t is not null).ToDictionary(x => x.i + 1, x => x.t!), "test", "1");
    }

    private void Record(string folder, int runs, string state = "done", Func<string, string>? model = null, string? sha = null, params string[] without)
    {
        var files = new JsonArray();
        for (var r = 1; r <= runs; r++)
            foreach (var name in new[] { TranslationRun.FileName(r, false), TranslationRun.FileName(r, true) }.Except(without))
                files.Add(new JsonObject { ["file"] = name, ["translated"] = 4, ["modelsReturned"] = new JsonObject { [model?.Invoke(name) ?? "model-a"] = 1 } });
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), new JsonObject
        {
            ["state"] = state, ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = runs, ["source"] = "guide.txt",
            ["termbase"] = _termbase, ["termbaseSha256"] = sha ?? TranslationRun.Sha256(_termbase),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)", ["files"] = files,
        }.ToJsonString());
    }

    /// <summary>
    /// Three runs.  Preferred of 3 pairs, without then with: 1 and 3; 2 and 2 (one gained, one lost); 0 and 3.
    /// </summary>
    private string ThreeRuns()
    {
        var folder = Path.Combine(_folder, "runs", "three");
        Directory.CreateDirectory(folder);
        Tmx(folder, 1, false, "Printer", "Stromkabel", "Drucker");
        Tmx(folder, 1, true, "Drucker", "Netzkabel", "Drucker");
        Tmx(folder, 2, false, "Drucker", "Stromkabel", "Drucker");
        Tmx(folder, 2, true, "Drucker", "Netzkabel", "Kasten");
        Tmx(folder, 3, false, "Printer", "Stromkabel", "Printer");
        Tmx(folder, 3, true, "Drucker", "Netzkabel", "Drucker");
        Record(folder, 3);
        return folder;
    }

    [Fact]
    public void Each_run_and_the_figures_over_them_match_values_worked_out_by_hand()
    {
        var r = RunsCheck.Run(ThreeRuns(), cancel: Cancel);

        Assert.Empty(r.Warnings);
        Assert.Equal([(2, 0), (1, 1), (3, 0)], r.Runs.Select(x => (x.Gained, x.Lost)));
        Assert.Equal([0.5, 1, 0.25], r.Runs.Select(x => Math.Round(x.P!.Value, 6)));

        var preferred = r.Figures[0];
        Assert.Equal(1.0 / 3, preferred.Without!.Mean, 6);
        Assert.Equal(0, preferred.Without.Low, 6);
        Assert.Equal(2.0 / 3, preferred.Without.High, 6);
        Assert.Equal(8.0 / 9, preferred.With!.Mean, 6);
        // Changes 2/3, 0 and 1: mean 5/9, deviation 0.50918, t(2) 4.30265, so a margin of 1.26487.
        Assert.Equal(5.0 / 9, preferred.Change!.Mean, 6);
        Assert.Equal(5.0 / 9 - 1.26487, preferred.Change.Interval!.Value.Low, 4);
        Assert.Equal(5.0 / 9 + 1.26487, preferred.Change.Interval.Value.High, 4);
        Assert.Equal((2, 0, 1), r.Direction);

        // Forbidden (Printer) without: 1/3, 0 and 2/3; never with.
        Assert.Equal(1.0 / 3, r.Figures[2].Without!.Mean, 6);
        Assert.Equal(0, r.Figures[2].With!.Mean, 6);

        // Only the printer is in two segments.  Without: mixed, consistent, never; with: consistent, mixed, consistent.
        var (consistent, mixed) = (r.Figures[3], r.Figures[4]);
        Assert.Equal(("Consistent entries", "Mixed entries"), (consistent.Name, mixed.Name));
        Assert.Equal((1.0 / 3, 2.0 / 3, 1.0 / 3), (consistent.Without!.Mean, consistent.With!.Mean, consistent.Change!.Mean), Close);
        Assert.Equal((1.0 / 3, 1.0 / 3, 0), (mixed.Without!.Mean, mixed.With!.Mean, mixed.Change!.Mean), Close);
        Assert.Contains("| 1 | 4 | 0 / 0 | 3 | 33.3% / 100.0% | +66.7 points | 66.7% / 100.0% | 33.3% / 0.0% | 0.0% / 100.0% | 100.0% / 0.0% | 2 | 0 | 0.5 |", Report.Markdown(r));

        static bool Close((double A, double B, double C) x, (double A, double B, double C) y) =>
            Math.Abs(x.A - y.A) < 1e-6 && Math.Abs(x.B - y.B) < 1e-6 && Math.Abs(x.C - y.C) < 1e-6;
    }

    [Fact]
    public void The_change_by_entry_adds_the_runs_together()
    {
        var r = RunsCheck.Run(ThreeRuns(), cancel: Cancel);
        var e = r.ByEntry;

        // The printer +1, -1 and +2 of two pairs each time, the power cable +1 of one each time.
        Assert.Equal((3, 9), (e.Runs, e.Pairs));
        Assert.Equal([("printer", 6, 2), ("power cable", 3, 3)], e.Entries.Select(x => (x.SourceTerms[0], x.Pairs, x.Net)));
        Assert.Equal(["power cable", "printer"], e.Changed.Select(x => x.SourceTerms[0]));
        // With nothing untranslated, the change is the mean of the runs.
        Assert.Equal(r.Figures[0].Change!.Mean * 100, e.Change!.Value, 9);
        // The printer twice gives 2 of 6, the cable twice 3 of 3; of ±2 ±3, 5 and -5 are as far from 0 as 5.
        Assert.Equal((100.0 / 3, 100), e.Interval);
        Assert.Equal(0.5, e.P!.Value, 12);

        var (text, summary) = (Report.Markdown(r), Report.Summary(r, null));
        foreach (var output in new[] { text, summary })
        {
            Assert.Contains("the 3 runs added together", output);
            Assert.Contains("- Change: +55.6 points; 95% interval +33.3 to +100.0 points; exact sign-flip test p = 0.5.", output);
            Assert.Contains("- Too few entries to tell: 2 changed", output);
            Assert.Contains("the interval by entry, whether other terms would show it too", output);
            Assert.Contains("It counts every pair as separate evidence", output);
        }
        Assert.Contains("## By entry", text);
        Assert.Contains("| Entry | Source terms | Pairs, all runs | Net change in pairs | Part of the change |", text);
        Assert.Contains("| power cable | 3 | +3 | +33.3 points |", text);
        Assert.Contains("| printer | 6 | +2 | +22.2 points |", text);
        Assert.Contains("(power cable) +33.3 points, net +3 of 3 pairs; entry", summary);
    }

    [Fact]
    public void Runs_of_one_condition_are_set_beside_the_two_conditions()
    {
        var r = RunsCheck.Run(ThreeRuns(), cancel: Cancel);

        // Without: runs 1 and 2 differ in 1 of 4 texts, 1 and 3 in 1, 2 and 3 in 2; of 3 pairs, 1, 1 and 2.
        Assert.Equal(3, r.WithoutToWithout.Comparisons);
        Assert.Equal(1.0 / 3, r.WithoutToWithout.Text!.Value, 6);
        Assert.Equal(4.0 / 9, r.WithoutToWithout.Terms!.Value, 6);
        // With: runs 1 and 3 are the same, and run 2 differs from each in one.
        Assert.Equal(1.0 / 6, r.WithToWith.Text!.Value, 6);
        Assert.Equal(2.0 / 9, r.WithToWith.Terms!.Value, 6);
        // Between the conditions: 2, 2 and 3 of 4 texts; 2, 2 and 3 of 3 pairs.
        Assert.Equal(7.0 / 12, r.Between.Text!.Value, 6);
        Assert.Equal(7.0 / 9, r.Between.Terms!.Value, 6);
    }

    [Fact]
    public void Untranslated_segments_and_missing_files_are_reported_and_left_out()
    {
        var folder = ThreeRuns();
        Tmx(folder, 1, false, null, "Stromkabel", "Drucker");
        File.Delete(Path.Combine(folder, "run2-with.tmx"));
        var r = RunsCheck.Run(folder, cancel: Cancel);

        Assert.Equal([1, 3], r.Runs.Select(x => x.Run));
        Assert.Equal((1, 0, 2), (r.Runs[0].UntranslatedWithout, r.Runs[0].UntranslatedWith, r.Runs[0].Effect.Compared));
        Assert.Contains(r.Warnings, w => w.Contains("Run 2 is left out: there is no run2-with.tmx"));
        Assert.Contains(r.Warnings, w => w.StartsWith("Run 1 has untranslated segments (without the termbase 1, with it 0, of 4)", StringComparison.Ordinal));
        Assert.Equal(1, r.WithToWith.Comparisons);
        // By entry the pairs are pooled, 4 of 5; the runs' mean gives each run the same weight, (1/2 + 1) / 2.
        Assert.Equal((2, 80.0), (r.ByEntry.Runs, Math.Round(r.ByEntry.Change!.Value, 9)));
        Assert.Equal(0.75, r.Figures[0].Change!.Mean, 9);
    }

    [Fact]
    public void A_change_of_model_a_changed_termbase_and_an_unfinished_run_are_warnings()
    {
        var folder = ThreeRuns();
        Record(folder, 3, "stopped", n => n == "run3-with.tmx" ? "model-b" : "model-a", sha: "00", without: "run2-without.tmx");
        var r = RunsCheck.Run(folder, cancel: Cancel);

        Assert.Contains(r.Warnings, w => w.Contains("more than one model name") && w.Contains("model-b (run3-with.tmx)"));
        Assert.Contains(r.Warnings, w => w.Contains("The termbase has changed"));
        Assert.Contains(r.Warnings, w => w.Contains("The run isn't finished (stopped)"));
        // The file is on disk, but the record doesn't have it: it may be half of an interrupted run.
        Assert.Contains(r.Warnings, w => w.Contains("Run 2 is left out"));
    }

    [Fact]
    public void One_run_has_no_interval_and_no_run_to_run_figures()
    {
        var folder = Path.Combine(_folder, "one");
        Directory.CreateDirectory(folder);
        Tmx(folder, 1, false, "Printer", "Stromkabel", "Drucker");
        Tmx(folder, 1, true, "Drucker", "Netzkabel", "Drucker");
        Record(folder, 1);
        var r = RunsCheck.Run(folder, cancel: Cancel);
        Assert.Null(r.Figures[0].Change!.Interval);
        Assert.Equal((0, null, null), (r.WithToWith.Comparisons, r.WithToWith.Text, r.WithToWith.Terms));
        Assert.Contains("With one run there is no confidence interval", Report.Summary(r, null));
    }

    [Theory] // Two-sided 95% points of Student's t, from published tables.
    [InlineData(1, 12.7062)]
    [InlineData(2, 4.302653)]
    [InlineData(3, 3.18245)]
    [InlineData(4, 2.77645)]
    [InlineData(9, 2.26216)]
    [InlineData(10, 2.22814)]
    [InlineData(30, 2.04227)]
    [InlineData(49, 2.00958)]
    public void Students_t_matches_the_tables(int degrees, double expected) => Assert.Equal(expected, Statistics.StudentT975(degrees), 4);

    [Fact]
    public void The_tool_takes_an_id_or_a_folder_and_writes_a_report()
    {
        var folder = ThreeRuns();
        DocumentTools.ReportFolder = _folder;
        foreach (var run in new[] { "three", folder })
        {
            var text = CompareTools.CompareRuns(run, cancellationToken: Cancel);
            Assert.Contains("Runs compared: 3 of 3.", text);
            Assert.Contains("change +55.6 points (0.0 to +100.0; CI -70.9 to +182.0)", text);
            Assert.Contains("run 3: 0.0% / 100.0% (+100.0 points); gained 3, lost 0, sign test p = 0.25", text);
        }
        var report = File.ReadAllText(Directory.GetFiles(_folder, "runs_three_*.md").First());
        Assert.Contains("| Two runs without the termbase | 3 | 33.3% | 44.4% |", report);
        Assert.Contains("- model-a: run1-without.tmx, run1-with.tmx", report);

        Assert.Contains("There is no run.json", Assert.Throws<McpException>(() => CompareTools.CompareRuns("no-such-run", cancellationToken: Cancel)).Message);
        Assert.Contains("There is no termbase", Assert.Throws<McpException>(() => CompareTools.CompareRuns("three", Path.Combine(_folder, "none.ttb"), cancellationToken: Cancel)).Message);
    }

    /// <summary>A person's translation of the runs' text: the terms, or a null for an untranslated segment.</summary>
    private string Reference(params string?[] terms)
    {
        var folder = Path.Combine(_folder, "person");
        Directory.CreateDirectory(folder);
        Tmx(folder, 1, false, terms);
        return Path.Combine(folder, TranslationRun.FileName(1, false));
    }

    [Fact]
    public void The_runs_are_set_beside_a_reference()
    {
        var folder = ThreeRuns();
        var plain = RunsCheck.Run(folder, cancel: Cancel);
        var r = RunsCheck.Run(folder, referencePath: Reference("Drucker", "Stromkabel", "Drucker"), cancel: Cancel);
        var b = r.Reference!;

        Assert.Null(plain.Reference);
        Assert.Equal((3, 3), (b.Runs, b.Pairs));
        // The reference has 2 of 3 in every run; the translations' figures are those of the runs, as every segment is in it.
        Assert.Equal(2.0 / 3, b.Figures[0].Reference!.Value, 9);
        Assert.Equal(r.Figures.Select(f => (f.Name, f.Without, f.With)), b.Figures.Select(f => (f.Name, f.First, f.Second)));
        Assert.Equal(plain.Figures, r.Figures);
        Assert.Equal((false, true), (b.Figures[0].FirstHigher, b.Figures[0].SecondHigher)); // 1/3 and 8/9

        // The cable's one segment counts once for the reference and three times for the runs.
        var cable = Assert.Single(b.Without);
        Assert.Equal(("power cable", 1, 3, 0, 3), (cable.SourceTerms[0], cable.Segments.Count, cable.Pairs, cable.First, cable.Second));
        Assert.Equal(("Stromkabel", 1), (cable.Instead.Renderings[0].Term, cable.Instead.Renderings[0].Segments));

        foreach (var output in new[] { Report.Summary(r, null), Report.Markdown(r) })
        {
            // The mean of the runs against the reference's.
            Assert.Contains("- Higher than the reference: with the termbase (preferred term 88.9% against 66.7%).  That isn't necessarily better", output);
            Assert.Contains("- The reference has no preferred term in 1 of the 3 pairs.  In those pairs, the 3 runs added together, the translations have it: without the termbase 0 of 3; with the termbase 3 of 3.", output);
        }
        Assert.Contains("over the 3 segment and entry pairs translated in all three, the mean of the 3 runs:\n- Preferred term: 33.3% / 88.9% / 66.7%", Report.Summary(r, null));
        Assert.Contains("| | Without the termbase | With the termbase | Reference |", Report.Markdown(r));
        Assert.DoesNotContain("reference", Report.Markdown(plain), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_references_share_leaves_out_what_a_run_left_untranslated()
    {
        var folder = ThreeRuns();
        Tmx(folder, 1, false, null, "Stromkabel", "Drucker");
        var b = RunsCheck.Run(folder, referencePath: Reference("Drucker", "Stromkabel", "Drucker"), cancel: Cancel).Reference!;

        // 1 of 2 in run 1 and 2 of 3 in the others.
        Assert.Equal((1.0 / 2 + 2.0 / 3 + 2.0 / 3) / 3, b.Figures[0].Reference!.Value, 9);
        Assert.Equal(3, b.Pairs);

        // Untranslated in the reference: left out of every run and listed once.
        b = RunsCheck.Run(folder, referencePath: Reference("Drucker", null, "Drucker"), cancel: Cancel).Reference!;
        Assert.Equal((2, 1.0), (b.Pairs, b.Figures[0].Reference));
        Assert.Single(b.Untranslated);
        Assert.Empty(b.Absent);
    }

    [Fact]
    public void The_runs_tool_takes_a_reference_and_refuses_a_run_file()
    {
        var folder = ThreeRuns();
        DocumentTools.ReportFolder = _folder;
        Assert.Contains("- Preferred term: 33.3% / 88.9% / 66.7%", CompareTools.CompareRuns("three", reference: Reference("Drucker", "Stromkabel", "Drucker"), cancellationToken: Cancel));
        Assert.Contains("is one of the translations compared",
            Assert.Throws<McpException>(() => CompareTools.CompareRuns("three", reference: Path.Combine(folder, "run2-with.tmx"), cancellationToken: Cancel)).Message);
    }
}
