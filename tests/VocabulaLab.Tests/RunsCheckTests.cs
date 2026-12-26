using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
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
    private static void Tmx(string folder, int run, bool with, params string?[] terms) => Tmx(folder, run, with ? "with" : "without", terms);

    private static void Tmx(string folder, int run, string condition, string?[] terms, string last = "Schließen Sie den Deckel.")
    {
        string?[] texts = [terms[0] is { } a ? $"Der {a} ist bereit." : null, terms[1] is { } b ? $"Schließen Sie das {b} an." : null,
            terms[2] is { } c ? $"Schalten Sie den {c} aus." : null, last];
        TmxWriter.Write(Path.Combine(folder, TranslationRun.FileName(run, condition)), "en-GB", "de-DE",
            Sources.Select((s, i) => new SourceUnit(i + 1, $"{i + 1}", s, [])).ToList(),
            texts.Select((t, i) => (t, i)).Where(x => x.t is not null).ToDictionary(x => x.i + 1, x => x.t!), "test", "1");
    }

    private void Record(string folder, int runs, string state = "done", Func<string, string>? model = null, string? sha = null, params string[] without) =>
        Record(folder, runs, null, state, model, sha, without);

    /// <summary>A run's record.  Without conditions it is one from before they had names, which has no list of them.</summary>
    private void Record(string folder, int runs, (string Name, string? ComparedWith)[]? conditions, string state = "done", Func<string, string>? model = null, string? sha = null, params string[] without)
    {
        var files = new JsonArray();
        for (var r = 1; r <= runs; r++)
            foreach (var name in (conditions?.Select(c => c.Name) ?? ["without", "with"]).Select(c => TranslationRun.FileName(r, c)).Except(without))
                files.Add(new JsonObject { ["file"] = name, ["translated"] = 4, ["modelsReturned"] = new JsonObject { [model?.Invoke(name) ?? "model-a"] = 1 } });
        var record = new JsonObject
        {
            ["state"] = state, ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = runs, ["source"] = "guide.txt",
            ["termbase"] = _termbase, ["termbaseSha256"] = sha ?? TranslationRun.Sha256(_termbase),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)", ["files"] = files,
        };
        if (conditions is not null)
            record["conditions"] = new JsonArray([.. conditions.Select(c => (JsonNode)new JsonObject { ["name"] = c.Name, ["comparedWith"] = c.ComparedWith, ["systemPrompt"] = "" })]);
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), record.ToJsonString());
    }

    /// <summary>A run's one comparison, that of the termbase, with its result for the report.</summary>
    private RunsComparison Only(string folder, out RunsResult result, string? reference = null)
    {
        result = RunsCheck.Run(folder, referencePath: reference, cancel: Cancel);
        var only = Assert.Single(result.Comparisons);
        Assert.Equal(("without", "with", 1), (only.Baseline, only.Condition, only.ByEntry.Comparisons));
        return only;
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
        var r = Only(ThreeRuns(), out var result);

        Assert.Empty(result.Warnings);
        Assert.Equal([(2, 0), (1, 1), (3, 0)], r.Runs.Select(x => (x.Gained, x.Lost)));
        Assert.Equal([0.5, 1, 0.25], r.Runs.Select(x => Math.Round(x.P!.Value, 6)));

        var preferred = r.Figures[0];
        Assert.Equal(1.0 / 3, preferred.First!.Mean, 6);
        Assert.Equal(0, preferred.First.Low, 6);
        Assert.Equal(2.0 / 3, preferred.First.High, 6);
        Assert.Equal(8.0 / 9, preferred.Second!.Mean, 6);
        // Changes 2/3, 0 and 1: mean 5/9, deviation 0.50918, t(2) 4.30265, so a margin of 1.26487.
        Assert.Equal(5.0 / 9, preferred.Change!.Mean, 6);
        Assert.Equal(5.0 / 9 - 1.26487, preferred.Change.Interval!.Value.Low, 4);
        Assert.Equal(5.0 / 9 + 1.26487, preferred.Change.Interval.Value.High, 4);
        Assert.Equal((2, 0, 1), r.Direction);

        // Forbidden (Printer) without: 1/3, 0 and 2/3; never with.
        Assert.Equal(1.0 / 3, r.Figures[2].First!.Mean, 6);
        Assert.Equal(0, r.Figures[2].Second!.Mean, 6);

        // Only the printer is in two segments.  Without: mixed, consistent, never; with: consistent, mixed, consistent.
        var (consistent, mixed) = (r.Figures[3], r.Figures[4]);
        Assert.Equal(("Consistent entries", "Mixed entries"), (consistent.Name, mixed.Name));
        Assert.Equal((1.0 / 3, 2.0 / 3, 1.0 / 3), (consistent.First!.Mean, consistent.Second!.Mean, consistent.Change!.Mean), Close);
        Assert.Equal((1.0 / 3, 1.0 / 3, 0), (mixed.First!.Mean, mixed.Second!.Mean, mixed.Change!.Mean), Close);
        Assert.Contains("| 1 | 4 | 0 / 0 | 3 | 33.3% / 100.0% | +66.7 points | 66.7% / 100.0% | 33.3% / 0.0% | 0.0% / 100.0% | 100.0% / 0.0% | 2 | 0 | 0.5 |", Report.Markdown(result));

        static bool Close((double A, double B, double C) x, (double A, double B, double C) y) =>
            Math.Abs(x.A - y.A) < 1e-6 && Math.Abs(x.B - y.B) < 1e-6 && Math.Abs(x.C - y.C) < 1e-6;
    }

    [Fact]
    public void The_change_by_entry_adds_the_runs_together()
    {
        var r = Only(ThreeRuns(), out var result);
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

        var (text, summary) = (Report.Markdown(result), Report.Summary(result, null));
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
        var r = Only(ThreeRuns(), out _);

        // Without: runs 1 and 2 differ in 1 of 4 texts, 1 and 3 in 1, 2 and 3 in 2; of 3 pairs, 1, 1 and 2.
        Assert.Equal(3, r.WithinBaseline.Comparisons);
        Assert.Equal(1.0 / 3, r.WithinBaseline.Text!.Value, 6);
        Assert.Equal(4.0 / 9, r.WithinBaseline.Terms!.Value, 6);
        // With: runs 1 and 3 are the same, and run 2 differs from each in one.
        Assert.Equal(1.0 / 6, r.WithinCondition.Text!.Value, 6);
        Assert.Equal(2.0 / 9, r.WithinCondition.Terms!.Value, 6);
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
        var r = Only(folder, out var result);

        Assert.Equal([1, 3], r.Runs.Select(x => x.Run));
        Assert.Equal((1, 0, 2), (r.Runs[0].UntranslatedFirst, r.Runs[0].UntranslatedSecond, r.Runs[0].Effect.Compared));
        Assert.Contains(result.Warnings, w => w.Contains("Run 2 is left out: there is no run2-with.tmx"));
        Assert.Contains(result.Warnings, w => w.StartsWith("Run 1 has untranslated segments (without the termbase 1, with it 0, of 4)", StringComparison.Ordinal));
        Assert.Equal(1, r.WithinCondition.Comparisons);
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
        var r = Only(folder, out var result);
        Assert.Null(r.Figures[0].Change!.Interval);
        Assert.Equal((0, null, null), (r.WithinCondition.Comparisons, r.WithinCondition.Text, r.WithinCondition.Terms));
        Assert.Contains("With one run there is no confidence interval", Report.Summary(result, null));
    }

    private static readonly (string, string?)[] ThreeConditions = [("without", null), ("with", "without"), ("noforbidden", "with")];

    /// <summary>
    /// The three runs with a third condition, compared with 'with': of the printer's two and the cable's one, it has the
    /// printer once and the cable in run 1, all three in run 2 and none in run 3.
    /// </summary>
    private string ThreeWithAThird((string, string?)[]? conditions = null, params string[] without)
    {
        var folder = ThreeRuns();
        Tmx(folder, 1, "noforbidden", ["Drucker", "Netzkabel", "Kasten"]);
        Tmx(folder, 2, "noforbidden", ["Drucker", "Netzkabel", "Drucker"]);
        Tmx(folder, 3, "noforbidden", ["Kasten", "Stromkabel", "Kasten"]);
        Record(folder, 3, conditions ?? ThreeConditions, without: without);
        return folder;
    }

    [Fact]
    public void Each_condition_is_compared_with_its_own_partner_and_the_tests_are_corrected_together()
    {
        var folder = ThreeWithAThird();
        var r = RunsCheck.Run(folder, cancel: Cancel);

        Assert.Empty(r.Warnings);
        Assert.Equal([("without", "with"), ("with", "noforbidden")], r.Comparisons.Select(c => (c.Baseline, c.Condition)));
        // The first is the same as for a run with two conditions, but for the correction.
        var (termbase, third) = (r.Comparisons[0], r.Comparisons[1]);
        Assert.Equal(1.0 / 3, termbase.Figures[0].First!.Mean, 6);
        Assert.Equal(8.0 / 9, termbase.Figures[0].Second!.Mean, 6);
        Assert.Equal((2, 0.5, 1.0), (termbase.ByEntry.Comparisons, termbase.ByEntry.P!.Value, termbase.ByEntry.CorrectedP!.Value));
        // Against 'with': 2 of 3 for 3, 3 for 2 and 0 for 3.  The printer -1, +1 and -2 and the cable 0, 0 and -1.
        Assert.Equal(8.0 / 9, third.Figures[0].First!.Mean, 6);
        Assert.Equal(5.0 / 9, third.Figures[0].Second!.Mean, 6);
        Assert.Equal([("printer", -2), ("power cable", -1)], third.ByEntry.Entries.Select(e => (e.SourceTerms[0], e.Net)));
        Assert.Equal((0.5, 1.0), (third.ByEntry.P!.Value, third.ByEntry.CorrectedP!.Value));
        Assert.Equal((1, 2, 0), third.Direction);
        // Runs 1 and 2 differ in 1 of 4 texts, 1 and 3 in 2, 2 and 3 in 3.
        Assert.Equal(0.5, third.WithinCondition.Text!.Value, 6);
        Assert.Equal(termbase.WithinCondition.Text, third.WithinBaseline.Text);
    }

    [Fact]
    public void Several_comparisons_are_side_by_side_first_and_then_each_on_its_own()
    {
        var r = RunsCheck.Run(ThreeWithAThird(), referencePath: Reference("Drucker", "Stromkabel", "Drucker"), cancel: Cancel);
        var (text, summary) = (Report.Markdown(r), Report.Summary(r, null));

        Assert.Contains("The 2 comparisons, by the preferred term's share", summary);
        Assert.Contains("- 'with' against 'without': 'without' 33.3%, 'with' 88.9%; change +55.6 points; entries changed 2; p = 0.5, corrected = 1: too few entries to tell", summary);
        Assert.Contains("- 'noforbidden' against 'with': 'with' 88.9%, 'noforbidden' 55.6%; change -33.3 points; entries changed 2; p = 0.5, corrected = 1: too few entries to tell", summary);
        Assert.Contains("=== 'noforbidden' against 'with' ===\nRuns compared: 3 of 3.", summary);
        Assert.Contains("Over the runs, without / with the termbase, and the change", summary);
        Assert.Contains("Over the runs, 'with' / 'noforbidden', and the change", summary);
        Assert.Contains("- Runs with a higher preferred-term share in 'noforbidden' than in 'with': 1; lower: 2; the same: 0.", summary);
        // The titles name the condition first and the figures give the baseline first, so each figure has its name.
        var third = summary[summary.IndexOf("=== 'noforbidden' against 'with' ===", StringComparison.Ordinal)..];
        Assert.Contains("- Preferred term: 'with' 88.9% (66.7 to 100.0; CI ", third);
        Assert.Contains("), 'noforbidden' 55.6% (0.0 to 100.0; CI ", third);
        Assert.Contains("- Added: 'with' 0.0 (0 to 0), 'noforbidden' 0.0 (0 to 0); change 0.0; the reference has 0\n", third);
        Assert.Contains("- Preferred term: 'with' 88.9%, 'noforbidden' 55.6%, the reference 66.7%\n", third);
        Assert.Contains("- Added terms: 'with' 0, 'noforbidden' 0, the reference 0; Extra terms: 'with' 0, 'noforbidden' 0, the reference 0, in the 4 segments", third);
        Assert.Contains("- run 3: 'with' 100.0%, 'noforbidden' 0.0% (-100.0 points)", third);
        Assert.DoesNotMatch(@"(?m)^- .*\d[%)]? / [-\d]", summary);
        // With one comparison the figures are as they were.
        Assert.Contains("- Added: 0.0 (0 to 0) / 0.0 (0 to 0); change 0.0\n", Report.Summary(One(), null));
        Assert.Contains("- run 3: 0.0% / 100.0% (+100.0 points)", Report.Summary(One(), null));

        Assert.Contains("| 'with' against 'without' | 3 of 3 | 33.3% | 88.9% | +55.6 points | 2 | 0.5 | 1 | too few entries to tell |", text);
        Assert.Contains("| 'noforbidden' against 'with' | 3 of 3 | 88.9% | 55.6% | -33.3 points | 2 | 0.5 | 1 | too few entries to tell |", text);
        Assert.Contains("exact sign-flip test p = 0.5, corrected for the 2 comparisons = 1.", text);
        Assert.Contains("| | 'with' | 'noforbidden' | Reference |", text);
        Assert.Contains("| Two runs of 'noforbidden' | 3 | 50.0% |", text);
        // One heading of the report, one for each comparison and those under them, each once a comparison.
        var headings = text.Split('\n').Where(l => l.StartsWith('#')).ToList();
        Assert.Equal(["## The comparisons", "## 'with' against 'without'", "## 'noforbidden' against 'with'", "## Models returned"], headings.Where(h => h.StartsWith("## ", StringComparison.Ordinal)));
        Assert.Equal(["### Over the runs", "### By entry", "### Added and extra terms", "### Beside the reference", "### Each run", "### Run to run"],
            headings.Where(h => h.StartsWith("### ", StringComparison.Ordinal)).Take(6));
        Assert.Equal(12, headings.Count(h => h.StartsWith("### ", StringComparison.Ordinal)));
        foreach (var output in new[] { text, summary }) Assert.Contains("Holm's method", output);
        // With one comparison there is nothing to correct for.
        foreach (var output in new[] { Report.Markdown(One()), Report.Summary(One(), null) }) Assert.DoesNotContain("orrected", output);

        RunsResult One()
        {
            Only(ThreeRuns(), out var one);
            return one;
        }
    }

    [Fact]
    public void Another_baseline_is_compared_with_every_other_condition()
    {
        var folder = ThreeWithAThird();
        var r = RunsCheck.Run(folder, baseline: " Without ", cancel: Cancel);
        Assert.Equal([("without", "with"), ("without", "noforbidden")], r.Comparisons.Select(c => (c.Baseline, c.Condition)));
        Assert.Equal(2.0 / 9, r.Comparisons[1].Figures[0].Change!.Mean, 6); // 1 to 2, 2 to 3 and 0 to 0 of 3

        // The other way round for two conditions.
        r = RunsCheck.Run(ThreeRuns(), baseline: "with", cancel: Cancel);
        Assert.Equal(("with", "without"), (Assert.Single(r.Comparisons).Baseline, r.Comparisons[0].Condition));
        Assert.Equal(-5.0 / 9, r.Comparisons[0].Figures[0].Change!.Mean, 6);
        Assert.Contains("Over the runs, 'with' / 'without', and the change", Report.Summary(r, null));

        Assert.Contains("has no condition 'other' to compare the others with.  It has: without, with, noforbidden.",
            Assert.Throws<CheckException>(() => RunsCheck.Run(ThreeWithAThird(), baseline: "other", cancel: Cancel)).Message);
    }

    [Fact]
    public void A_condition_whose_partner_isnt_in_the_run_needs_a_baseline()
    {
        var folder = ThreeWithAThird([("without", null), ("noforbidden", "with")]);
        Assert.Contains("Name the baseline to compare the others with: without, noforbidden.", Assert.Throws<CheckException>(() => RunsCheck.Run(folder, cancel: Cancel)).Message);
        Assert.Equal(("without", "noforbidden"), RunsCheck.Run(folder, baseline: "without", cancel: Cancel).Comparisons.Select(c => (c.Baseline, c.Condition)).Single());

        // With another comparison to make, it is a warning.
        folder = ThreeWithAThird([("without", null), ("with", "without"), ("noforbidden", "missing")]);
        var r = RunsCheck.Run(folder, cancel: Cancel);
        Assert.Equal("with", Assert.Single(r.Comparisons).Condition);
        Assert.Contains("'noforbidden' isn't compared: the run doesn't have 'missing', which it is compared with.  Name another baseline to compare it.", r.Warnings);
        Assert.Equal(1, r.Comparisons[0].ByEntry.Comparisons);
    }

    [Fact]
    public void A_condition_missing_in_a_run_leaves_the_other_comparisons_whole()
    {
        // The third isn't in run 2, so only its own comparison is without that run.
        var r = RunsCheck.Run(ThreeWithAThird(without: "run2-noforbidden.tmx"), cancel: Cancel);
        Assert.Equal([3, 2], r.Comparisons.Select(c => c.Runs.Count));
        Assert.Equal("'noforbidden' against 'with': run 2 is left out: there is no run2-noforbidden.tmx.", Assert.Single(r.Warnings));

        // In no run at all, it isn't compared or corrected for.
        r = RunsCheck.Run(ThreeWithAThird(without: ["run1-noforbidden.tmx", "run2-noforbidden.tmx", "run3-noforbidden.tmx"]), cancel: Cancel);
        Assert.Equal(("with", 1, 0.5), (Assert.Single(r.Comparisons).Condition, r.Comparisons[0].ByEntry.Comparisons, r.Comparisons[0].ByEntry.CorrectedP));
        Assert.Contains("'noforbidden' against 'with': not compared, as no run has both files translated.", r.Warnings);
    }

    [Fact]
    public void A_run_with_one_condition_has_nothing_to_compare()
    {
        var folder = ThreeRuns();
        Record(folder, 3, [("without", null)]);
        Assert.Contains("has one condition only (without), so there is nothing to compare.  Its files are for plan_experiment.",
            Assert.Throws<CheckException>(() => RunsCheck.Run(folder, cancel: Cancel)).Message);
        Assert.Contains("one condition only (without)", Assert.Throws<CheckException>(() => RunsCheck.Files(folder)).Message);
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

    [Fact]
    public void The_short_answer_has_the_figures_of_each_comparison_and_the_path()
    {
        var folder = ThreeWithAThird();
        Assert.Equal("""
            **'with' against 'without'** (3 runs)
            - Preferred term: 'without' 33.3%, 'with' 88.9%; change +55.6 points.  By entry: 2 changed, too few to tell.
            - Forbidden term: 'without' 33.3%, 'with' 0.0%.
            - Terms the source doesn't have, in a run: added 'without' 0.0, 'with' 0.0; extra 'without' 0.0, 'with' 0.0.
            - Beside the reference, preferred term: 'without' 33.3%, 'with' 88.9%, the reference 66.7%.  Higher than the reference isn't necessarily better.
            - Terms the source doesn't have, in the reference: added 0; extra 0.

            **'noforbidden' against 'with'** (3 runs)
            - Preferred term: 'with' 88.9%, 'noforbidden' 55.6%; change -33.3 points.  By entry: 2 changed, too few to tell.
            - Forbidden term: 'with' 0.0%, 'noforbidden' 0.0%.
            - Terms the source doesn't have, in a run: added 'with' 0.0, 'noforbidden' 0.0; extra 'with' 0.0, 'noforbidden' 0.0.
            - Beside the reference, preferred term: 'with' 88.9%, 'noforbidden' 55.6%, the reference 66.7%.  Higher than the reference isn't necessarily better.
            - Terms the source doesn't have, in the reference: added 0; extra 0.

            The full report: C:\reports\runs.md

            """.ReplaceLineEndings("\n"),
            Report.ShortAnswer(RunsCheck.Run(folder, referencePath: Reference("Drucker", "Stromkabel", "Drucker"), cancel: Cancel), @"C:\reports\runs.md"));

        // The added and extra terms: 1 in 3 runs without and 2 in 3 with; none and 1 in 3.  The reference has one extra, and not the first segment.
        var added = Report.ShortAnswer(RunsCheck.Run(ThreeWithAddedTerms(), referencePath: Reference(null, "Netzkabel", "Drucker neben dem Drucker"), cancel: Cancel), null);
        Assert.Contains("; no change.  By entry: none changed.\n", added);
        Assert.Contains("\n- Terms the source doesn't have, in a run: added 'without' 0.3, 'with' 0.7; extra 'without' 0.0, 'with' 0.3.\n", added);
        // As high as the reference isn't higher.
        Assert.Contains("\n- Beside the reference, preferred term: 'without' 100.0%, 'with' 100.0%, the reference 100.0%.\n", added);
        Assert.EndsWith("\n- Terms the source doesn't have, in the reference: added 0; extra 1, in 3 of the 4 segments.\n", added);
    }

    [Fact]
    public void The_short_answer_has_the_warnings_and_the_runs_compared()
    {
        var r = RunsCheck.Run(ThreeWithAThird(without: "run2-noforbidden.tmx"), cancel: Cancel);
        var text = Report.ShortAnswer(r, null);
        Assert.Contains("**'with' against 'without'** (3 runs)\n", text);
        Assert.Contains("\n\n**'noforbidden' against 'with'** (2 of 3 runs)\n", text);
        Assert.EndsWith("\n\n**Warnings**\n- 'noforbidden' against 'with': run 2 is left out: there is no run2-noforbidden.tmx.\n", text);

        var folder = Path.Combine(_folder, "one");
        Directory.CreateDirectory(folder);
        Tmx(folder, 1, false, "Printer", "Stromkabel", "Drucker");
        Tmx(folder, 1, true, "Drucker", "Netzkabel", "Drucker");
        Record(folder, 1);
        text = Report.ShortAnswer(RunsCheck.Run(folder, cancel: Cancel), null);
        Assert.StartsWith("**'with' against 'without'** (1 run)\n", text);
        Assert.EndsWith("\n\n**Warnings**\n- With one run there is no confidence interval and no run to run variation: make at least three.\n", text);
        Assert.DoesNotContain("Warnings", Report.ShortAnswer(RunsCheck.Run(ThreeRuns(), cancel: Cancel), null));
    }

    [Fact]
    public void The_short_answer_tells_when_no_entry_can_be_compared()
    {
        var other = Path.Combine(_folder, "Other.ttb");
        var def = new TermbaseDefinition { Name = "Other" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Fields.Add(new FieldDefinition { Name = "Status", Type = FieldType.Picklist });
        using (var tb = TtbTermbase.Create(other, def)) Add(tb, "toner", ("Toner", "preferred"));

        var text = Report.ShortAnswer(RunsCheck.Run(ThreeRuns(), other, cancel: Cancel), null);
        Assert.Contains("** (3 runs)\n- No entry of the termbase is in the segments translated on both sides, so there are no shares to compare.\n- Terms the source doesn't have,", text);
        Assert.DoesNotContain("n/a", text);
        Assert.Contains("\n- The termbase has changed since the translations were made", text);
    }

    /// <summary>
    /// Against 'with', which has the printer in 5 of 6 places and the cable in all 3, 'whole' has the printer in one more and
    /// the cable in none.  Of the two entries drawn again, a quarter are the cable twice, -100 points, and a quarter the
    /// printer twice, +1 of 6.
    /// </summary>
    [Fact]
    public void The_short_answer_of_the_whole_termbase_has_the_interval_and_what_it_doesnt_prove()
    {
        const string Unproven = "**This doesn't prove that 'whole' does as well as 'with': other terms could show a difference.**\n";
        var folder = ThreeRuns();
        foreach (var run in new[] { 1, 2, 3 }) Tmx(folder, run, "whole", ["Drucker", "Stromkabel", "Drucker"]);
        Record(folder, 3, [("without", null), ("with", "without"), ("whole", "with")]);
        var r = RunsCheck.Run(folder, cancel: Cancel);
        var text = Report.ShortAnswer(r, null);
        Assert.Contains("- Preferred term: 'with' 88.9%, 'whole' 66.7%; change -22.2 points.  By entry: 2 changed, too few to tell.\n", text);
        Assert.EndsWith("\n- By entry, the change can be anything from -100.0 to +16.7 points (95% interval).  " + Unproven, text);

        // The other way round it is the same question.  Not for the termbase against none, or once a change is shown.
        Assert.Contains("from -16.7 to +100.0 points (95% interval).  " + Unproven, Report.ShortAnswer(RunsCheck.Run(folder, baseline: "whole", cancel: Cancel), null));
        Assert.DoesNotContain("prove", Report.ShortAnswer(RunsCheck.Run(folder, baseline: "without", cancel: Cancel), null));
        var shown = r.Comparisons[1] with { ByEntry = Changed(6, 0) };
        Assert.DoesNotContain("prove", Report.ShortAnswer(r with { Comparisons = [shown] }, null));
        // Without any change there is no interval, and nothing is proved either.
        var same = r.Comparisons[1] with { ByEntry = Changed(0, 0) };
        Assert.EndsWith("\n- " + Unproven, Report.ShortAnswer(r with { Comparisons = [same] }, null));
    }

    /// <summary>The change by entry with this many entries better in one place and this many worse, and one that is the same.</summary>
    private static EntryEffect Changed(int better, int worse) => EntryEffect.Of([.. Enumerable.Repeat(1, better).Concat(Enumerable.Repeat(-1, worse)).Append(0)
        .Select((net, i) => new EntryChange(i + 1, [$"term {i + 1}"], 1, net))], runs: 3);

    [Theory] // Six better: 2 of 64 sign patterns.  Seven of eight better: 18 of 256.
    [InlineData(0, 0, 1, "none changed.")]
    [InlineData(5, 0, 1, "5 changed, too few to tell.")]
    [InlineData(6, 0, 1, "6 changed, and the change is shown (p = 0.0313).")]
    [InlineData(7, 1, 1, "8 changed, and the change isn't shown (p = 0.0703), which doesn't prove that there is none.")]
    [InlineData(7, 0, 2, "7 changed, and the change is shown (corrected p = 0.0313).")]
    [InlineData(6, 0, 2, "6 changed, and the change isn't shown once corrected for 2 comparisons (p = 0.0313, corrected p = 0.0625).")]
    [InlineData(7, 1, 2, "8 changed, and the change isn't shown (corrected p = 0.1406), which doesn't prove that there is none.")]
    [InlineData(20, 0, 1, "20 changed, and the change is shown (p < 0.0001).")]
    public void The_short_answer_has_the_result_by_entry_and_the_p_that_decides(int better, int worse, int comparisons, string expected)
    {
        var r = RunsCheck.Run(ThreeRuns(), cancel: Cancel);
        var effect = Changed(better, worse);
        effect = effect with { Comparisons = comparisons, CorrectedP = effect.P * comparisons };
        Assert.Contains($"  By entry: {expected}\n- Forbidden term:", Report.ShortAnswer(r with { Comparisons = [r.Comparisons[0] with { ByEntry = effect }] }, null));
    }

    [Fact]
    public void The_tool_marks_the_short_answer_for_the_person_and_nothing_else()
    {
        var folder = ThreeRuns();
        DocumentTools.ReportFolder = _folder;
        var result = CompareTools.CompareRunsForPerson(folder, cancellationToken: Cancel);
        var report = Assert.Single(Directory.GetFiles(_folder, "runs_three_*.md"));
        var parts = result.Content.Cast<TextContentBlock>().ToList();
        Assert.Equal(2, parts.Count);
        Assert.Equal([Role.User, Role.Assistant], parts[0].Annotations!.Audience!);
        Assert.Null(parts[1].Annotations);
        Assert.NotEqual(true, result.IsError);

        var runs = RunsCheck.Run(folder, cancel: Cancel);
        Assert.Equal(Report.ShortAnswer(runs, report), parts[0].Text);
        Assert.Equal(Report.Summary(runs, report), parts[1].Text);
        // Both are of one report, which hasn't the short answer.
        Assert.EndsWith($"\nThe full report: {report}\n", parts[0].Text);
        Assert.DoesNotContain("too few to tell", File.ReadAllText(report));

        // It is the tool that clients call.
        Assert.Equal("compare_runs", typeof(CompareTools).GetMethod(nameof(CompareTools.CompareRunsForPerson))!.GetCustomAttribute<McpServerToolAttribute>()!.Name);
        Assert.Null(typeof(CompareTools).GetMethod(nameof(CompareTools.CompareRuns))!.GetCustomAttribute<McpServerToolAttribute>());
        // An error is thrown as before, so it has no mark.
        Assert.Contains("There is no run.json", Assert.Throws<McpException>(() => CompareTools.CompareRunsForPerson("no-such-run", cancellationToken: Cancel)).Message);
    }

    /// <summary>A person's translation of the runs' text: the terms, or a null for an untranslated segment.</summary>
    private string Reference(params string?[] terms)
    {
        var folder = Path.Combine(_folder, "person");
        Directory.CreateDirectory(folder);
        Tmx(folder, 1, false, terms);
        return Path.Combine(folder, TranslationRun.FileName(1, "without"));
    }

    [Fact]
    public void The_runs_are_set_beside_a_reference()
    {
        var folder = ThreeRuns();
        var plain = Only(folder, out var plainResult);
        var r = Only(folder, out var result, Reference("Drucker", "Stromkabel", "Drucker"));
        var b = r.Reference!;

        Assert.Null(plain.Reference);
        Assert.Equal((3, 3), (b.Runs, b.Pairs));
        // The reference has 2 of 3 in every run; the translations' figures are those of the runs, as every segment is in it.
        Assert.Equal(2.0 / 3, b.Figures[0].Reference!.Value, 9);
        Assert.Equal(r.Figures.Select(f => (f.Name, f.First, f.Second)), b.Figures.Select(f => (f.Name, f.First, f.Second)));
        Assert.Equal(plain.Figures, r.Figures);
        Assert.Equal((false, true), (b.Figures[0].FirstHigher, b.Figures[0].SecondHigher)); // 1/3 and 8/9

        // The cable's one segment counts once for the reference and three times for the runs.
        var cable = Assert.Single(b.Without);
        Assert.Equal(("power cable", 1, 3, 0, 3), (cable.SourceTerms[0], cable.Segments.Count, cable.Pairs, cable.First, cable.Second));
        Assert.Equal(("Stromkabel", 1), (cable.Instead.Renderings[0].Term, cable.Instead.Renderings[0].Segments));

        foreach (var output in new[] { Report.Summary(result, null), Report.Markdown(result) })
        {
            // The mean of the runs against the reference's.
            Assert.Contains("- Higher than the reference: with the termbase (preferred term 88.9% against 66.7%).  That isn't necessarily better", output);
            Assert.Contains("- The reference has no preferred term in 1 of the 3 pairs.  In those pairs, the 3 runs added together, the translations have it: without the termbase 0 of 3; with the termbase 3 of 3.", output);
        }
        Assert.Contains("over the 3 segment and entry pairs translated in all three, the mean of the 3 runs:\n- Preferred term: 33.3% / 88.9% / 66.7%", Report.Summary(result, null));
        Assert.Contains("| | Without the termbase | With the termbase | Reference |", Report.Markdown(result));
        Assert.DoesNotContain("reference", Report.Markdown(plainResult), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Three runs with the preferred terms in every segment, so that only the added and extra ones differ.  The last
    /// segment, "Close the lid.", has Drucker added in run 3 without and in runs 1 and 2 with; the first has it twice in run 3 with.
    /// </summary>
    private string ThreeWithAddedTerms()
    {
        var folder = Path.Combine(_folder, "runs", "added");
        Directory.CreateDirectory(folder);
        const string Added = "Schließen Sie den Deckel am Drucker.", Plain = "Schließen Sie den Deckel.";
        string?[] terms = ["Drucker", "Netzkabel", "Drucker"], twice = ["Drucker neben dem Drucker", "Netzkabel", "Drucker"];
        Tmx(folder, 1, "without", terms, Plain);
        Tmx(folder, 1, "with", terms, Added);
        Tmx(folder, 2, "without", terms, Plain);
        Tmx(folder, 2, "with", terms, Added);
        Tmx(folder, 3, "without", terms, Added);
        Tmx(folder, 3, "with", twice, Plain);
        Record(folder, 3);
        return folder;
    }

    [Fact]
    public void Added_and_extra_terms_over_the_runs_match_values_worked_out_by_hand()
    {
        var r = Only(ThreeWithAddedTerms(), out var result, Reference("Drucker", "Netzkabel", "Drucker neben dem Drucker"));
        var a = r.Added;

        // Added: 0, 0, 1 without; 1, 1, 0 with; so changes of 1, 1 and -1.  Extra: none without; 0, 0, 1 with.
        Assert.Equal(["Added", "Extra"], a.Figures.Select(f => f.Name));
        Assert.Equal((1.0 / 3, 2.0 / 3, 1.0 / 3), (a.Figures[0].First.Mean, a.Figures[0].Second.Mean, a.Figures[0].Change.Mean), Close);
        Assert.Equal((0, 1.0 / 3, 1.0 / 3), (a.Figures[1].First.Mean, a.Figures[1].Second.Mean, a.Figures[1].Change.Mean), Close);
        Assert.Equal((0, 1), (a.Figures[0].First.Low, a.Figures[0].First.High));

        // In the same run, each run with has one place that the one without hasn't, and run 3 without has one.
        Assert.Equal(1, a.Only.Second, 9);
        Assert.Equal(1.0 / 3, a.Only.First, 9);
        // Without: runs 1 and 2 are the same, and 3 has one more than each: 0, 1/2 and 1/2.  With: 1 and 2 are the same, and 3 differs from each both ways: 0, 1 and 1.
        Assert.Equal(1.0 / 3, a.Only.WithinFirst!.Value, 9);
        Assert.Equal(2.0 / 3, a.Only.WithinSecond!.Value, 9);

        Assert.Equal([("4", false, 1, 2), ("1", true, 0, 1)], a.Places.Select(p => (Number(p), p.Place.Extra, p.First, p.Second)));
        string Number(PlaceOverRuns p) => $"{Array.IndexOf(Sources, p.Place.Pair.Source) + 1}";

        // The reference has one extra and none added, the same in every run.
        var beside = r.Reference!;
        Assert.Equal(4, beside.Segments);
        Assert.Equal([0, 1], beside.Added.Select(f => f.Reference!.Value));
        Assert.Equal(a.Figures.Select(f => (f.First, f.Second)), beside.Added.Select(f => (f.First!, f.Second!)));

        var (summary, report) = (Report.Summary(result, null), Report.Markdown(result));
        Assert.Contains("- Added: 0.3 (0 to 1) / 0.7 (0 to 1); change +0.3; the reference has 0\n- Extra: 0.0 (0 to 0) / 0.3 (0 to 1); change +0.3; the reference has 1\n", summary);
        // Without the first segment in the reference.
        Only(ThreeWithAddedTerms(), out var partly, Reference(null, "Netzkabel", "Drucker neben dem Drucker"));
        Assert.Contains("change +0.3; the reference has 1, in 3 of the 4 segments\n", Report.Summary(partly, null));
        const string only = "Places that only one of the two has, in the same run: with the termbase 1.0, without the termbase 0.3.  That only one of two runs of the same condition has: with the termbase 0.7, without the termbase 0.3.";
        foreach (var output in new[] { summary, report }) Assert.Contains(only, output);
        Assert.Contains("- In more runs with the termbase than without the termbase (2): Drucker (printer), segment ", summary);
        Assert.Contains(", added, 2 runs against 1; ", summary);
        Assert.Contains(", extra, 1 run against 0.", summary);
        Assert.Contains("- Added terms 0.3 / 0.7 / 0; Extra terms 0 / 0.3 / 1, in the 4 segments translated in all three.", summary);
        Assert.Contains("| Added | 0.3 (0 to 1) | 0.7 (0 to 1) | +0.3 |", report);
        Assert.Contains("| Added | 1 | 2 | Drucker | Close the lid. | Schließen Sie den Deckel am Drucker. |", report);
        Assert.Contains("| Extra: 2 for 1 | 0 | 1 | Drucker | The printer is ready. | Der Drucker neben dem Drucker ist bereit. |", report);
    }

    private static readonly EqualityComparer<(double, double, double)> Close = EqualityComparer<(double, double, double)>.Create(
        (x, y) => Math.Abs(x.Item1 - y.Item1) < 1e-9 && Math.Abs(x.Item2 - y.Item2) < 1e-9 && Math.Abs(x.Item3 - y.Item3) < 1e-9);

    [Fact]
    public void One_run_has_no_second_run_to_set_the_added_terms_beside()
    {
        var folder = ThreeWithAddedTerms();
        Record(folder, 1);
        var a = Only(folder, out var result).Added;
        Assert.Equal((null, null), (a.Only.WithinFirst, a.Only.WithinSecond));
        var summary = Report.Summary(result, null);
        Assert.Contains("- Added: 0.0 / 1.0; change +1.0", summary);
        Assert.Contains("with the termbase 1.0, without the termbase 0.0.\n", summary);
        Assert.DoesNotContain("two runs of the same condition has", summary);
    }

    [Fact]
    public void The_references_share_leaves_out_what_a_run_left_untranslated()
    {
        var folder = ThreeRuns();
        Tmx(folder, 1, false, null, "Stromkabel", "Drucker");
        var b = Only(folder, out _, Reference("Drucker", "Stromkabel", "Drucker")).Reference!;

        // 1 of 2 in run 1 and 2 of 3 in the others.
        Assert.Equal((1.0 / 2 + 2.0 / 3 + 2.0 / 3) / 3, b.Figures[0].Reference!.Value, 9);
        Assert.Equal(3, b.Pairs);

        // Untranslated in the reference: left out of every run and listed once.
        b = Only(folder, out _, Reference("Drucker", null, "Drucker")).Reference!;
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
