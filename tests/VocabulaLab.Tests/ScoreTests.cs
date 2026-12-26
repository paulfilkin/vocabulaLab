using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>score_translations: chrF against sacreBLEU's values, the paired figures against values worked out by hand, and COMET's files.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class ScoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private static readonly string[] Sources = ["The printer is ready.", "Connect the power cable.", "Switch it off.", "Close the lid."];
    private static readonly string?[] References = ["Der Drucker ist bereit.", "Schließen Sie das Netzkabel an.", "Schalten Sie ihn aus.", "Schließen Sie den Deckel."];

    public ScoreTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Tmx(string name, IReadOnlyList<string?> texts, IReadOnlyList<string>? sources = null, string? folder = null)
    {
        var path = Path.Combine(folder ?? _folder, name);
        TmxWriter.Write(path, "en-GB", "de-DE", (sources ?? Sources).Select((s, i) => new SourceUnit(i + 1, $"{i + 1}", s, [])).ToList(),
            texts.Select((t, i) => (t, i)).Where(x => x.t is not null).ToDictionary(x => x.i + 1, x => x.t!), "test", "1");
        return path;
    }

    private ScoreResult Score(string first, string second, string reference, string? comet = null) =>
        ScoreCheck.Run("pair", [new ScoreCheck.Input("pair", first, second)], reference, "en", "de", "a", "b", comet, cancel: Cancel);

    private static string Summary(ScoreResult r) => Report.Summary(new RunScores(r.Name, [r], []), null);

    // sacreBLEU 2.6.0, chrF|nc:6|nw:0|space:no|eff:yes|case:mixed.
    public static readonly TheoryData<string, string, double> Known = new()
    {
        { "Der Drucker ist bereit.", "Der Drucker ist bereit.", 100 },
        { "Der Printer ist bereit.", "Der Drucker ist bereit.", 59.85666781332416 },
        { "Schließen Sie das Stromkabel an.", "Schließen Sie das Netzkabel an.", 72.87449775172115 },
        { "abc", "abcdefgh", 32.250580046403705 },
        { "xyz", "abc", 0 },
        { "ab", "ab", 100 },
        { "Größe 😀 passt", "Größe 😀 passt nicht", 67.43033470401954 },
        { "a b  c d e f", "a b c d e f g", 77.57103344229319 },
        { "Le traitement réduit la glycémie à jeun.", "Le traitement diminue la glycémie à jeun de 12 %.", 62.01521485389059 },
        { "印表機已就緒。", "打印機已就緒。", 49.28571428571429 },
    };

    [Theory]
    [MemberData(nameof(Known))]
    public void ChrF_of_a_segment_is_sacrebleus(string translation, string reference, double expected) =>
        Assert.Equal(expected, ChrF.Segment(translation, reference), 9);

    [Fact]
    public void ChrF_of_a_file_is_sacrebleus_corpus_score() =>
        Assert.Equal(68.08073299414247, ChrF.File(Known.Select(r => (r.Data.Item1, r.Data.Item2))), 9);

    [Fact]
    public void The_paired_figures_match_values_worked_out_by_hand()
    {
        // The second is the reference in three segments, one of them the same in both, and worse in the fourth.
        var first = Tmx("a.tmx", ["Der Printer ist bereit.", "Schließen Sie das Stromkabel an.", "Schalten Sie ihn aus.", "Schließen Sie den Deckel."]);
        var second = Tmx("b.tmx", ["Der Drucker ist bereit.", "Schließen Sie das Netzkabel an.", "Schalten Sie ihn aus.", "xqz"]);
        var r = Score(first, second, Tmx("ref.tmx", References));

        double[] differences = [100 - 59.85666781332416, 100 - 72.87449775172115, 0, -100];
        Assert.Equal((4, 2, 1, 1), (r.ChrF.Segments, r.ChrF.Better, r.ChrF.Worse, r.ChrF.Same));
        Assert.Equal(differences.Average(), r.ChrF.Mean, 9);
        Assert.Equal(1, r.ChrF.P); // 2 against 1 of 3
        var interval = r.ChrF.Interval!.Value;
        var expected = CompareReview.Bootstrap(differences)!.Value;
        Assert.Equal(expected.Low, interval.Low, 9);
        Assert.Equal(expected.High, interval.High, 9);
        Assert.InRange(r.ChrF.Mean, interval.Low, interval.High);
        Assert.Null(r.Comet);
        Assert.Null(r.ChrFRuns);
    }

    [Fact]
    public void Segments_without_a_reference_a_translation_or_a_partner_are_left_out_and_listed()
    {
        var first = Tmx("a.tmx", ["Der Drucker ist bereit.", null, "Schalten Sie ihn aus.", "Schließen Sie den Deckel."]);
        var second = Tmx("b.tmx", ["Der Drucker ist bereit.", "Schließen Sie das Netzkabel an.", "Schalten Sie ihn aus.", "Anders."], [.. Sources[..3], "Something else."]);
        var r = Score(first, second, Tmx("ref.tmx", [References[0], References[1], null, null]));

        var pair = Assert.Single(r.Pairs);
        Assert.Equal((1, 1, 1, 2), (pair.Segments.Count, pair.NoReference.Count, pair.Untranslated.Count, pair.Unpaired.Count));
        var text = Summary(r);
        Assert.Contains("1 segment without a reference", text);
        Assert.Contains("1 segment not translated in both", text);
        Assert.Contains("2 segments in one file only", text);
    }

    [Fact]
    public void A_repeated_source_takes_the_references_in_order()
    {
        string[] sources = ["Print", "Print", "Print"];
        var first = Tmx("a.tmx", ["Drucken", "Druck", "Druck"], sources);
        var r = Score(first, first, Tmx("ref.tmx", ["Drucken", "Druck"], sources[..2]));
        Assert.Equal(["Drucken", "Druck", "Druck"], r.Pairs[0].Segments.Select(s => s.Reference));
        Assert.All(r.Pairs[0].Segments, s => Assert.Equal(100, s.ChrFFirst));
    }

    [Fact]
    public void An_untranslated_repeat_in_the_reference_keeps_its_place()
    {
        string[] sources = ["Print", "Print"];
        var first = Tmx("a.tmx", ["Drucken", "Druck"], sources);
        var r = Score(first, first, Tmx("ref.tmx", [null, "Druck"], sources));
        Assert.Equal("2", Assert.Single(r.Pairs[0].Segments).Location);
        Assert.Equal(["1"], r.Pairs[0].NoReference);
        Assert.Contains("no translated text", Assert.Throws<CheckException>(() => Score(first, first, Tmx("none.tmx", [" ", " "], sources))).Message);
    }

    [Fact]
    public void Repeats_at_the_same_place_in_two_files_each_have_a_line_for_comet()
    {
        // As two files of a Studio project have: the same location, source and reference.
        SegmentScore Segment(int occurrence, string text) => new("1", occurrence, "Print", "Druck", text, text, 0, 0, null, null);
        var pair = new PairScores("pair", [Segment(0, "Eins"), Segment(1, "Zwei")], [], [], []);
        var result = new ScoreResult("x", "a", "b", "ref", null, [pair], MetricDifference.Of("chrF", [(0, 0)])!, null, null, null, 0, []);
        var folder = Path.Combine(_folder, "comet");
        ScoreCheck.ExportComet([(result, [("first.txt", "second.txt")])], folder);
        Assert.Equal(["Eins", "Zwei"], File.ReadAllLines(Path.Combine(folder, "first.txt")));
        Assert.Equal(["Druck", "Druck"], File.ReadAllLines(Path.Combine(folder, "reference.txt")));
    }

    [Fact]
    public void A_runs_files_give_the_locales_and_its_record_the_warnings()
    {
        // The termbase is de-DE and the run was asked for de-AT; the reference has both.
        var run = Path.Combine(_folder, "run");
        Directory.CreateDirectory(run);
        foreach (var name in new[] { "run1-without.tmx", "run1-with.tmx" })
            File.WriteAllText(Path.Combine(run, name), File.ReadAllText(Tmx("x.tmx", References)).Replace("de-DE", "de-AT", StringComparison.Ordinal));
        JsonObject Made(string name, string model) => new() { ["file"] = name, ["translated"] = 4, ["modelsReturned"] = new JsonObject { [model] = 1 } };
        File.WriteAllText(Path.Combine(run, "run.json"), new JsonObject
        {
            ["state"] = "stopped", ["runs"] = 1, ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
            ["files"] = new JsonArray(Made("run1-without.tmx", "m-1"), Made("run1-with.tmx", "m-2")),
        }.ToJsonString());

        var files = RunsCheck.Files(run);
        Assert.Equal(("en-GB", "de-AT"), (files.SourceLocale, files.TargetLocale));
        Assert.Contains(files.Warnings, w => w.Contains("isn't finished (stopped)", StringComparison.Ordinal));
        Assert.Contains(files.Warnings, w => w.Contains("m-1 (run1-without.tmx); m-2 (run1-with.tmx)", StringComparison.Ordinal));
    }

    [Fact]
    public void Refusals_name_what_to_give()
    {
        var a = Tmx("a.tmx", References);
        string Message(Action run) => Assert.Throws<CheckException>(run).Message;
        Assert.Contains("must be of the same source text", Message(() => Score(a, a, Tmx("other.tmx", ["x"], ["Another text."]))));
        Assert.Contains("There is no file at", Message(() => Score(a, a, Path.Combine(_folder, "none.tmx"))));
        Assert.Contains("needs the source language", Message(() => ScoreCheck.Run("x", [new("x", a, a)], a, null, null, "a", "b", cancel: Cancel)));
        var text = Path.Combine(_folder, "ref.txt");
        File.WriteAllText(text, "Der Drucker ist bereit.");
        Assert.Contains("no source and translation side by side", Message(() => Score(a, a, text)));
        foreach (var (json, why) in new[] { ("nope", "it isn't JSON"), ("[]", "no translation files"), ("{\"a\":[{\"src\":\"x\"}]}", "lacks its src, mt or COMET"), ("{}", "has no scores") })
        {
            var comet = Path.Combine(_folder, "bad.json");
            File.WriteAllText(comet, json);
            Assert.Contains(why, Message(() => Score(a, a, a, comet)));
        }
    }

    /// <summary>
    /// What comet-score --to_json writes for the text files: each file's lines with their texts and a score, here 0.8
    /// for the reference's own text and 0.5 for any other.  A line that <paramref name="without"/> is true for has none.
    /// </summary>
    private static string CometJson(string folder, Func<string, bool>? without = null)
    {
        var (sources, references) = (File.ReadAllLines(Path.Combine(folder, "source.txt")), File.ReadAllLines(Path.Combine(folder, "reference.txt")));
        var json = new JsonObject();
        foreach (var file in Directory.GetFiles(folder, "*.txt").Select(Path.GetFileName).Where(f => f is not ("source.txt" or "reference.txt")))
        {
            var lines = File.ReadAllLines(Path.Combine(folder, file!));
            Assert.Equal(sources.Length, lines.Length);
            json[file!] = new JsonArray([.. lines.Select((l, i) => (l, i)).Where(x => without?.Invoke(x.l) != true)
                .Select(x => (JsonNode)new JsonObject { ["src"] = sources[x.i], ["mt"] = x.l, ["ref"] = references[x.i], ["COMET"] = x.l == references[x.i] ? 0.8 : 0.5 })]);
        }
        var path = Path.Combine(folder, "comet.json");
        File.WriteAllText(path, json.ToJsonString());
        return path;
    }

    [Fact]
    public void The_tool_writes_comets_files_and_reads_its_scores_back()
    {
        // A line break in a segment must not move the lines after it.
        string[] sources = ["The printer\nis ready.", .. Sources[1..]];
        var first = Tmx("a.tmx", ["Der Printer\nist bereit.", "Schließen Sie das Stromkabel an.", "Schalten Sie ihn aus.", "Deckel zu."], sources);
        var second = Tmx("b.tmx", References, sources);
        var reference = Tmx("ref.tmx", ["Der Drucker\nist bereit.", .. References[1..]], sources);
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");

        var text = ScoreTools.ScoreTranslations(reference, first: first, second: second, sourceLanguage: "en", targetLanguage: "de", cancellationToken: Cancel);
        var folder = Assert.Single(Directory.GetDirectories(DocumentTools.ReportFolder));
        Assert.Contains("comet-score -s source.txt -r reference.txt -t first.txt second.txt --to_json comet.json", text);
        Assert.Equal("The printer is ready.", File.ReadAllLines(Path.Combine(folder, "source.txt"))[0]);
        Assert.NotEqual(0xEF, File.ReadAllBytes(Path.Combine(folder, "source.txt"))[0]);

        // First 0.5, 0.5, 0.8 and no score for the fourth; second 0.8 throughout.
        var comet = CometJson(folder, l => l == "Deckel zu.");
        text = ScoreTools.ScoreTranslations(reference, first: first, second: second, sourceLanguage: "en", targetLanguage: "de", cometFile: comet, cancellationToken: Cancel);
        Assert.Contains("COMET 0.6000 / 0.8000 (+0.2000)", text);
        Assert.Contains("COMET, 3 segments: mean +0.2000", text);
        Assert.Contains("better 2, worse 0, the same 1; sign test p = 0.5", text);
        Assert.Contains("1 segment without a COMET score", text);

        // Scores of other texts aren't taken for these.
        var other = Score(first, second, reference, comet);
        Assert.Equal(1, other.WithoutComet);
        Assert.Contains("No score in comet.json is for these", Assert.Throws<CheckException>(() => Score(first, second, Tmx("ref2.tmx", ["Eins", "Zwei", "Drei", "Vier"], sources), comet)).Message);
    }

    [Fact]
    public void A_runs_scores_are_averaged_by_segment_and_taken_over_the_runs()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        var run = Path.Combine(TranslateTools.RunsFolder, "20261223-1200_gpt-5.5");
        Directory.CreateDirectory(run);
        var files = new JsonArray();
        for (var n = 1; n <= 3; n++)
        {
            Tmx($"run{n}-without.tmx", ["Der Printer ist bereit.", n == 1 ? null : "Schließen Sie das Stromkabel an.", References[2], References[3]], folder: run);
            Tmx($"run{n}-with.tmx", References, folder: run);
            foreach (var c in new[] { "without", "with" }) files.Add(new JsonObject { ["file"] = $"run{n}-{c}.tmx", ["translated"] = 4 });
        }
        File.WriteAllText(Path.Combine(run, "run.json"), new JsonObject
        {
            ["state"] = "done", ["runs"] = 4, ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)", ["files"] = files,
        }.ToJsonString());
        var reference = Tmx("ref.tmx", References);

        var text = ScoreTools.ScoreTranslations(reference, run: "20261223-1200_gpt-5.5", cancellationToken: Cancel);
        Assert.Contains("chrF, 4 segments: mean +16.8", text); // (40.143 + 27.126 + 0 + 0) / 4
        Assert.Contains("better 2, worse 0, the same 2; sign test p = 0.5", text);
        Assert.Contains("Run 1: 1 segment not translated in both", text);
        Assert.Contains("Run 4 is left out", text);
        Assert.Contains("over the runs, chrF:", text);
        Assert.Contains("-t run1-without.txt run1-with.txt run2-without.txt run2-with.txt run3-without.txt run3-with.txt", text);
        Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "scores_20261223-1200_gpt-5.5_*.md"));

        // COMET's files have a line for every segment in every file, an empty one where a run left it out.
        var folder = Assert.Single(Directory.GetDirectories(DocumentTools.ReportFolder), d => d.EndsWith("_comet", StringComparison.Ordinal));
        Assert.Equal("", File.ReadAllLines(Path.Combine(folder, "run1-without.txt")).Order().First());
        var comet = CometJson(folder);
        text = ScoreTools.ScoreTranslations(reference, run: run, cometFile: comet, cancellationToken: Cancel);
        // Without: run 1's three segments 0.5, 0.8, 0.8; the others' four 0.5, 0.5, 0.8, 0.8.
        Assert.Contains("over the runs, COMET: 0.6667 (0.6500 to 0.7000; CI ", text);
        Assert.Contains("COMET, 4 segments: mean +0.1500", text);
    }

    [Fact]
    public void Three_conditions_are_scored_with_their_partners_and_corrected_for_one_another()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        var run = Path.Combine(TranslateTools.RunsFolder, "three");
        Directory.CreateDirectory(run);
        // Seven segments.  'with' has the reference in all of them, and 'without' in none: seven better.
        string[] sources = [.. Enumerable.Range(1, 7).Select(i => $"Source {i}.")], texts = [.. Enumerable.Range(1, 7).Select(i => $"Übersetzung Nummer {i}.")];
        Tmx("run1-without.tmx", [.. texts.Select(t => "Anders: " + t)], sources, run);
        Tmx("run1-with.tmx", texts, sources, run);
        // The third is worse in six segments, and has none for the seventh.
        Tmx("run1-noforbidden.tmx", [.. texts.Take(6).Select(t => "Falsch: " + t), null], sources, run);
        var files = new JsonArray([.. new[] { "without", "with", "noforbidden" }.Select(c => (JsonNode)new JsonObject { ["file"] = $"run1-{c}.tmx", ["translated"] = 7 })]);
        JsonObject Named(string name, string? partner) => new() { ["name"] = name, ["comparedWith"] = partner };
        File.WriteAllText(Path.Combine(run, "run.json"), new JsonObject
        {
            ["state"] = "done", ["runs"] = 2, ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)", ["files"] = files,
            ["conditions"] = new JsonArray(Named("without", null), Named("with", "without"), Named("noforbidden", "with")),
        }.ToJsonString());
        var reference = Tmx("ref.tmx", texts, sources);

        var scores = ScoreCheck.Run(RunsCheck.Files(run), reference, cancel: Cancel);
        Assert.Equal([("without", "with"), ("with", "noforbidden")], scores.Comparisons.Select(c => (c.FirstLabel, c.SecondLabel)));
        Assert.Equal([(7, 0), (0, 6)], scores.Comparisons.Select(c => (c.ChrF.Better, c.ChrF.Worse)));
        // 2 of 2^7 and 2 of 2^6: the smaller is doubled, to 2 of 2^6, and the other keeps its own.
        Assert.Equal([2.0 / 128, 2.0 / 64], scores.Comparisons.Select(c => Math.Round(c.ChrF.P!.Value, 12)));
        Assert.Equal([2.0 / 64, 2.0 / 64], scores.Comparisons.Select(c => Math.Round(c.ChrF.CorrectedP!.Value, 12)));

        var text = ScoreTools.ScoreTranslations(reference, run: "three", cancellationToken: Cancel);
        Assert.Contains("- 'with' against 'without', chrF, 7 segments: mean +", text);
        Assert.Contains("better 7, worse 0, the same 0; sign test p = 0.0156, corrected for the 2 comparisons = 0.0313", text);
        // The titles name the condition first and the figures give the baseline first, so each figure has its name.
        var third = text[text.IndexOf("=== 'noforbidden' against 'with' ===\n\nWhole files:\n", StringComparison.Ordinal)..];
        Assert.Contains("- Run 1: chrF 'with' 100.0, 'noforbidden' ", third);
        Assert.Contains("\nBy segment, the score of 'noforbidden' minus that of 'with':\n- chrF, 6 segments: mean -", third);
        Assert.DoesNotMatch(@"(?m)^- .*\d\)? / [-\d]", text);
        // The run left out is a warning of each comparison, given once with its name.
        Assert.Contains("- 'with' against 'without': run 2 is left out", text);
        Assert.Contains("- 'noforbidden' against 'with': run 2 is left out", text);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(DocumentTools.ReportFolder, "scores_three_*.md")));
        Assert.Contains("| 'noforbidden' against 'with' | chrF | 6 |", report);
        Assert.Contains("| 0 | 6 | 0 | 0.0313 | 0.0313 |", report);
        Assert.Contains("### Segments: Run 1", report);

        // COMET gets the file of 'with' once, whole, though the comparison with the third leaves its last segment out.
        Assert.Contains("-t run1-without.txt run1-with.txt run1-noforbidden.txt --to_json", text);
        var folder = Assert.Single(Directory.GetDirectories(DocumentTools.ReportFolder), d => d.EndsWith("_comet", StringComparison.Ordinal));
        Assert.Equal(texts, File.ReadAllLines(Path.Combine(folder, "run1-with.txt")));
        Assert.Equal("", File.ReadAllLines(Path.Combine(folder, "run1-noforbidden.txt"))[6]);
        text = ScoreTools.ScoreTranslations(reference, run: "three", cometFile: CometJson(folder), cancellationToken: Cancel);
        Assert.Contains("- 'with' against 'without', COMET, 7 segments: mean +0.3000", text);
        Assert.Contains("- 'noforbidden' against 'with', COMET, 6 segments: mean -0.3000", text);
        Assert.Matches(@"- Run 1: chrF 'with' 100\.0, 'noforbidden' \d+\.\d \(-\d+\.\d\), COMET 'with' \d\.\d{4}, 'noforbidden' \d\.\d{4} \(-0\.3000\)\n", text);
        Assert.DoesNotMatch(@"(?m)^- .*\d\)? / [-\d]", text);

        // Another baseline, for all of them.
        text = ScoreTools.ScoreTranslations(reference, run: "three", baseline: "without", cancellationToken: Cancel);
        Assert.Contains("- 'noforbidden' against 'without', chrF, 6 segments:", text);
        Assert.Contains("no condition 'other'", Assert.Throws<McpException>(() => ScoreTools.ScoreTranslations(reference, run: "three", baseline: "other", cancellationToken: Cancel)).Message);
        Assert.Contains("The baseline is a condition of a run", Assert.Throws<McpException>(() =>
            ScoreTools.ScoreTranslations(reference, first: reference, second: reference, baseline: "without", cancellationToken: Cancel)).Message);
    }

    [Fact]
    public void The_scores_over_the_runs_have_the_names_of_their_conditions()
    {
        DocumentTools.ReportFolder = Path.Combine(_folder, "reports");
        var run = Path.Combine(TranslateTools.RunsFolder, "two");
        Directory.CreateDirectory(run);
        var files = new JsonArray();
        for (var r = 1; r <= 2; r++)
            foreach (var (name, prefix) in new[] { ("without", "Anders: "), ("with", ""), ("noforbidden", "Falsch: ") })
            {
                Tmx($"run{r}-{name}.tmx", [prefix + "Übersetzung Nummer 1."], ["Source 1."], run);
                files.Add(new JsonObject { ["file"] = $"run{r}-{name}.tmx", ["translated"] = 1 });
            }
        JsonObject Named(string name, string? partner) => new() { ["name"] = name, ["comparedWith"] = partner };
        File.WriteAllText(Path.Combine(run, "run.json"), new JsonObject
        {
            ["state"] = "done", ["runs"] = 2, ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)", ["files"] = files,
            ["conditions"] = new JsonArray(Named("without", null), Named("with", "without"), Named("noforbidden", "with")),
        }.ToJsonString());

        var text = ScoreTools.ScoreTranslations(Tmx("ref.tmx", ["Übersetzung Nummer 1."], ["Source 1."]), run: "two", cancellationToken: Cancel);
        Assert.Contains("- over the runs, chrF: 'with' 100.0 (100.0 to 100.0; CI 100.0 to 100.0), 'noforbidden' ", text);
        Assert.Contains("), 'with' 100.0 (100.0 to 100.0; CI 100.0 to 100.0); change +", text);
        Assert.DoesNotMatch(@"(?m)^- .*\d\)? / [-\d]", text);
    }

    [Fact]
    public void The_tool_needs_a_run_or_two_files()
    {
        var a = Tmx("a.tmx", References);
        foreach (var call in new Action[]
        {
            () => ScoreTools.ScoreTranslations(a, cancellationToken: Cancel),
            () => ScoreTools.ScoreTranslations(a, first: a, cancellationToken: Cancel),
            () => ScoreTools.ScoreTranslations(a, run: "x", first: a, cancellationToken: Cancel),
        })
            Assert.Contains("either run, or both first and second", Assert.Throws<McpException>(call).Message);
    }
}
