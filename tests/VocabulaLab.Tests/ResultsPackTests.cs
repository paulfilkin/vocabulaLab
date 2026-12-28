using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>
/// write_results_pack (#138).  Every confidential text in these tests, from the terms to the names of the files, has
/// <see cref="Secret"/> in it, so a pack with that anywhere has something it mustn't have.
/// </summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class ResultsPackTests : IDisposable
{
    private const string Secret = "zorv", Instructions = "Zorvex wants a formal style.\nNever name Zorvex.", Published = "a model trained on client data";

    private static readonly string[] Every = ["without", "with", "unrelated", "whole", "wrong50", "noforbidden", "definitions", "inflected", "repair", "cleaned"];

    private static readonly string[] Parts = ["printer", "cable", "tray", "lid", "button", "toner", "drum", "fuser"];

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", $"{Secret}-{Guid.NewGuid():N}");
    private readonly string _termbase, _source;

    public ResultsPackTests()
    {
        Directory.CreateDirectory(_folder);
        DocumentTools.ReportFolder = _folder;
        TranslateTools.Handler = new StandIn();
        TranslateTools.Delay = (_, _) => TimeSpan.Zero;
        TranslateTools.KeySource = _ => "test-key-not-a-real-one";
        _termbase = Termbase("zorvex.ttb", "drucker");
        // A segment for each term, one with two of them, and one the stand-in never translates.
        _source = Source("zorvex-guide.sdlxliff", [.. Parts.Select(p => $"Check the zorv{p} now."), "The zorvprinter has a zorvcable.", "This failing zorvtray stays."]);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        TranslateTools.Handler = null;
        TranslateTools.Delay = null;
        TranslateTools.KeySource = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Source(string name, params string[] sources) => TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", sources.Select(s => (s, (string?)null)).ToArray());

    /// <summary>A termbase whose languages have a client's name: an entry for each part, 1 to 8, and eight that aren't in the text.</summary>
    private string Termbase(string name, string ending)
    {
        var path = Path.Combine(_folder, name);
        var def = new TermbaseDefinition { Name = "Zorvex" };
        def.Languages.Add(new IndexDefinition("Zorvex English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("Zorvex German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated", "superseded"]);
        def.Fields.Add(status);
        foreach (var field in new[] { "Definition", "Note" }) def.Fields.Add(new FieldDefinition { Name = field });
        using var tb = TtbTermbase.Create(path, def);
        foreach (var (part, i) in Parts.Concat(Enumerable.Range(1, 8).Select(n => $"other{(char)('a' + n)}x")).Select((p, i) => (p, i)))
        {
            var e = Entry.New();
            var en = e.AddLanguage("Zorvex English", "EN-GB");
            en.AddField("Definition", $"Zorvex: {part}.");
            en.AddField("Note", "Zorvex only.");
            en.AddTerm("zorv" + part);
            var de = e.AddLanguage("Zorvex German", "DE-DE");
            de.AddTerm($"Zorv{i}{ending}").AddField("Status", "preferred");
            de.AddTerm($"Zorv{i}verboten").AddField("Status", "deprecated");
            tb.AddEntry(e, "test");
        }
        return path;
    }

    /// <summary>A run through the tool; returns its ID.</summary>
    private async Task<string> Run(int runs, string[] conditions, string? source = null, string? instructions = null, string model = "gpt-5.5", string? address = null)
    {
        var examples = Path.Combine(_folder, "zorvex-examples.txt");
        File.WriteAllText(examples, "the zorvprinter: des Zorv0druckers\n\nthe zorvlid: dem Zorv3drucker");
        var answer = TranslateTools.RunTranslations(source ?? _source, _termbase, address is null ? "openai" : "openai_compatible", model, runs: runs, batchSize: 3, instructions: instructions,
            address: address, keyVariable: "ZORVEX_KEY", conditions: conditions, drawSeed: 5, examples: conditions.Contains("inflected") ? examples : null,
            cleanedTermbase: conditions.Contains("cleaned") ? Termbase("zorvex-cleaned.ttb", "gerät") : null);
        var id = answer.Split(' ')[2].TrimEnd(':');
        await TranslationJobs.Wait(TranslationJobs.Find(id)!);
        Assert.Equal("done", Record(id)["state"]!.GetValue<string>());
        return id;
    }

    private static string RecordPath(string id) => Path.Combine(TranslateTools.FolderOf(id), TranslationRun.RecordName);

    private static JsonObject Record(string id) => JsonNode.Parse(File.ReadAllText(RecordPath(id)))!.AsObject();

    private static void Change(string id, Action<JsonObject> change)
    {
        var record = Record(id);
        change(record);
        File.WriteAllText(RecordPath(id), record.ToJsonString());
    }

    private static string Text(CallToolResult r, int part) => ((TextContentBlock)r.Content[part]).Text;

    /// <summary>A pack through the tool: its files by name.  None may have the secret, or a part of a path.</summary>
    private Dictionary<string, string> Pack(string[] runs, string[]? reviews = null, string[]? references = null, string[]? names = null, bool instructions = false)
    {
        var answer = PackTools.WriteResultsPackForPerson(runs, reviews, references, names, instructions, cancellationToken: TestContext.Current.CancellationToken);
        var folder = Text(answer, 0).Split("\nThe pack: ")[1].TrimEnd();
        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetFileName(f)!, File.ReadAllText);
        Assert.StartsWith("results_pack_", Path.GetFileName(folder));
        if (!instructions)
            foreach (var (name, text) in files)
                foreach (var hidden in new[] { Secret, "VocabulaLabTests", Path.GetTempPath(), Path.GetFileName(TranslateTools.FolderOf(runs[0])), ".sdlxliff", ".ttb", ".xlsx", ".tmx" })
                    Assert.False(text.Contains(hidden, StringComparison.OrdinalIgnoreCase), $"{name} has '{hidden}': {Around(text, hidden)}");
        return files;
    }

    private static string Around(string text, string hidden)
    {
        var at = text.IndexOf(hidden, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? "" : text[Math.Max(0, at - 60)..Math.Min(text.Length, at + 60)];
    }

    private static List<Dictionary<string, string>> Rows(string csv)
    {
        static List<string> Fields(string line)
        {
            var fields = new List<string>();
            var (field, quoted) = (new StringBuilder(), false);
            foreach (var c in line)
                if (c == '"') quoted = !quoted;
                else if (c == ',' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
                else field.Append(c);
            fields.Add(field.ToString());
            return fields;
        }
        var lines = csv.TrimEnd('\n').Split('\n').Select(Fields).ToList();
        return lines.Skip(1).Select(l => { Assert.Equal(lines[0].Count, l.Count); return lines[0].Zip(l).ToDictionary(p => p.First, p => p.Second); }).ToList();
    }

    private static double Value(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    [Fact]
    public async Task A_pack_of_every_condition_has_none_of_the_texts_terms_and_names()
    {
        var id = await Run(2, Every, instructions: Instructions, model: "zorvex-model", address: "https://zorvex.example/v1/");
        // What a service's error, a longer record of a later version and a Studio user can add.
        Change(id, r =>
        {
            r["error"] = "The service at https://zorvex.example/v1/ couldn't be reached.";
            r["later"] = "Zorvex";
            r["conditions"]![1]!["later"] = new JsonObject { ["entries"] = new JsonArray("Zorvex") };
            r["files"]![0]!["later"] = "Zorvex";
        });
        var record = File.ReadAllText(RecordPath(id));
        foreach (var there in new[] { "Zorvex wants", "Zorvex English", "Zorvex only.", "Zorvex: printer.", "des Zorv0druckers", "This failing zorvtray stays.", "zorvex-model-2", "zorv_stop", "fp_zorv", "ZORVEX_KEY" })
            Assert.Contains(there, record);
        var reference = TestFiles.Sdlxliff(_folder, "zorvex-reference.sdlxliff", "en-GB", "de-DE", ("Check the zorvprinter now.", "Zorv0drucker jetzt."), ("Check the zorvcable now.", "Zorvding jetzt."));

        var files = Pack([id], references: [reference], names: [Published]);

        Assert.Equal(["Results.md", "entries.csv", "figures.csv", "runs.csv", "settings.json", "tests.csv"], files.Keys.Order(StringComparer.Ordinal));
        var run = JsonNode.Parse(files["settings.json"])!["runSets"]![0]!;
        Assert.Equal(Published, run["model"]!.GetValue<string>());
        Assert.True(run["modelNameReplaced"]!.GetValue<bool>());
        Assert.Equal(ResultsPack.AnotherServer, run["address"]!.GetValue<string>());
        Assert.Equal(("English (United Kingdom)", "German (Germany)"), (run["sourceLanguage"]!.GetValue<string>(), run["targetLanguage"]!.GetValue<string>()));
        Assert.Equal(Instructions.Length, run["instructionsCharacters"]!.GetValue<int>());
        Assert.Equal(TranslationRun.Sha256(_source), run["sha256"]!["source"]!.GetValue<string>());
        Assert.Equal(TranslationRun.Sha256(_termbase), run["sha256"]!["termbase"]!.GetValue<string>());
        Assert.Equal(TranslationRun.Sha256(reference), run["sha256"]!["reference"]!.GetValue<string>());

        // Every prompt is there, in the Lab's own wording, and shows where something was left out.
        var conditions = run["conditions"]!.AsArray();
        Assert.Equal(Every, conditions.Select(c => c!["name"]!.GetValue<string>()));
        Assert.All(conditions, c => Assert.EndsWith("\n" + ResultsPack.InstructionsLeftOut, c!["systemPrompt"]!.GetValue<string>()));
        Assert.All(conditions, c => Assert.Contains("from English (United Kingdom) into German (Germany).", c!["systemPrompt"]!.GetValue<string>()));
        Assert.Contains($"\n<examples>\n{ResultsPack.ExamplesLeftOut}\n</examples>", conditions[7]!["systemPrompt"]!.GetValue<string>());
        Assert.Equal(2, conditions[7]!["counts"]!["Examples sent"]!.GetValue<int>());
        Assert.Equal((16, 8), (conditions[3]!["counts"]!["Entries sent with each request"]!.GetValue<int>(), conditions[3]!["counts"]!["Of those, in the text"]!.GetValue<int>()));

        // The segment that failed is counted, and what the service sent back under names of its own is replaced.
        var first = run["translations"]![0]!;
        Assert.Equal((9, 1), (first["translated"]!.GetValue<int>(), first["failed"]!.GetValue<int>()));
        Assert.Equal([ResultsPack.AnotherName], first["modelsReturned"]!.AsObject().Select(m => m.Key));
        Assert.Equal(["other"], first["stopReasons"]!.AsArray().Select(s => s!.GetValue<string>()));
        Assert.Empty(first["fingerprints"]!.AsArray());
        Assert.Contains("| Entry 1 |", files["Results.md"]);
        Assert.All(Every, name => Assert.Contains($"\n\n{Report.ConditionText(name)}\n\n", files["Results.md"]));
        Assert.All(Condition.Named(["without", "with", "unrelated", "whole", "wrong10", "wrong25", "wrong50", "noforbidden", "definitions", "inflected", "repair", "cleaned"]), c => Assert.NotEmpty(Report.ConditionText(c.Name)));

        var groups = Rows(files["figures.csv"]).Select(r => r["group"]).Distinct().ToList();
        foreach (var group in new[] { "All entries", "Run to run", "Unrelated entries", "Wrong entries", "Entries that aren't wrong", "Entries with a forbidden term", "Entries with a definition or a note",
            "Places where both have the preferred term", "Against the translation that was corrected", "Entries that differ between the termbases", "All entries, against the original termbase", "Beside the reference" })
            Assert.Contains(group, groups);
    }

    [Fact]
    public async Task The_figures_are_those_of_compare_runs()
    {
        var id = await Run(3, ["without", "with", "noforbidden", "cleaned"]);
        var files = Pack([id]);
        var expected = RunsCheck.Run(TranslateTools.FolderOf(id), cancel: TestContext.Current.CancellationToken);
        var (figures, runs, tests, entries) = (Rows(files["figures.csv"]), Rows(files["runs.csv"]), Rows(files["tests.csv"]), Rows(files["entries.csv"]));
        Assert.Equal(3, expected.Comparisons.Count);
        Assert.Contains(expected.Comparisons, c => c.Figures[0].First!.Mean != c.Figures[0].Second!.Mean);
        foreach (var c in expected.Comparisons)
        {
            bool Mine(Dictionary<string, string> r) => r["baseline"] == c.Baseline && r["condition"] == c.Condition;
            foreach (var f in c.Figures)
                foreach (var (of, spread) in new[] { ("baseline", f.First), ("condition", f.Second), ("change", f.Change) })
                {
                    var row = figures.SingleOrDefault(r => Mine(r) && r["group"] == "All entries" && r["figure"] == f.Name && r["of"] == of);
                    Assert.Equal(spread is null, row is null);
                    if (spread is null) continue;
                    Assert.Equal((spread.Mean, spread.Low, spread.High), (Value(row!["mean"]), Value(row["low"]), Value(row["high"])), Close);
                }
            foreach (var x in c.Runs)
            {
                var row = runs.Single(r => Mine(r) && r["run"] == $"{x.Run}");
                Assert.Equal((x.Effect.First.Preferred!.Value, x.Effect.Second.Preferred!.Value, x.P ?? -1), (Value(row["preferred_baseline"]), Value(row["preferred_condition"]), row["p"] is "" ? -1 : Value(row["p"])), Close);
                Assert.Equal(($"{x.Gained}", $"{x.Lost}", $"{x.Effect.Compared}"), (row["gained"], row["lost"], row["pairs"]));
            }
            var test = tests.Single(r => Mine(r) && r["group"] == "All entries");
            Assert.Equal((c.ByEntry.Change!.Value, c.ByEntry.P ?? -1, c.ByEntry.CorrectedP ?? -1),
                (Value(test["change_points"]), test["p"] is "" ? -1 : Value(test["p"]), test["corrected_p"] is "" ? -1 : Value(test["corrected_p"])), Close);
            Assert.Equal(c.ByEntry.Entries.Select(e => $"{e.Entry} {e.Pairs} {e.Net}"),
                entries.Where(r => Mine(r) && r["group"] == "All entries").Select(r => $"{r["entry"]} {r["pairs"]} {r["net_change"]}"));
        }
    }

    private static bool Close((double A, double B, double C) x, (double A, double B, double C) y) =>
        Math.Abs(x.A - y.A) < 1e-6 && Math.Abs(x.B - y.B) < 1e-6 && Math.Abs(x.C - y.C) < 1e-6;

    [Theory]
    [InlineData("openai", "https://api.openai.com/v1/", "gpt-5.5-2026-04-23", false, "https://api.openai.com/v1/")]
    [InlineData("openai", "https://api.openai.com/v1/", "o3", false, "https://api.openai.com/v1/")]
    [InlineData("anthropic", "https://api.anthropic.com/", "claude-opus-5-6", false, "https://api.anthropic.com/")]
    [InlineData("openai", "https://api.openai.com/v1/", "ft:gpt-5.5:zorvex::x1", true, "https://api.openai.com/v1/")]
    [InlineData("openai", "https://api.openai.com/v1/", "gpt-5.5:zorvex", true, "https://api.openai.com/v1/")]
    [InlineData("openai", "https://api.openai.com/v1/", "claude-zorvex", true, "https://api.openai.com/v1/")]
    [InlineData("openai", "https://zorvex.example/v1/", "gpt-5.5", true, ResultsPack.AnotherServer)] // The address decides, not the provider.
    [InlineData("openai_compatible", "http://192.168.1.20:11434/v1/", "gpt-5.5", true, ResultsPack.AnotherServer)]
    [InlineData("openai_compatible", "http://localhost:11434/v1/", "zorvex-8b", true, ResultsPack.ThisComputer)]
    [InlineData("openai_compatible", "http://127.0.0.1:11434/v1/", "zorvex-8b", true, ResultsPack.ThisComputer)]
    public async Task A_model_that_can_name_a_client_is_asked_about_first(string provider, string address, string model, bool asks, string published)
    {
        var id = await Run(1, ["without", "with"]);
        Change(id, r =>
        {
            (r["provider"], r["address"], r["model"]) = (provider, address, model);
            foreach (var f in r["files"]!.AsArray()) f!["modelsReturned"] = new JsonObject { [model] = 4 };
        });
        if (asks)
        {
            var message = Assert.Throws<McpException>(() => Pack([id])).Message;
            Assert.StartsWith("No pack was written, as a model's name can identify a client.", message);
            Assert.Contains($"the model is '{model}'", message);
            Assert.False(Directory.Exists(Path.Combine(_folder, "packs")));
        }
        var run = JsonNode.Parse(Pack([id], names: asks ? [Published] : null)["settings.json"])!["runSets"]![0]!;
        Assert.Equal((asks ? Published : model, published), (run["model"]!.GetValue<string>(), run["address"]!.GetValue<string>()));
        Assert.Equal([asks ? Published : model], run["translations"]![0]!["modelsReturned"]!.AsObject().Select(m => m.Key));
    }

    [Fact]
    public async Task The_instructions_go_in_only_when_asked_for()
    {
        var id = await Run(1, ["without", "with"], instructions: Instructions);
        var without = Pack([id]);
        Assert.Contains($"| {Instructions.Length} characters, left out |", without["Results.md"]);
        Assert.Contains("- The person's own instructions to the model.", without["Results.md"]);

        var with = Pack([id], instructions: true);
        Assert.Contains("> Zorvex wants a formal style.\n> Never name Zorvex.\n", with["Results.md"]);
        Assert.DoesNotContain("- The person's own instructions to the model.", with["Results.md"]);
        var run = JsonNode.Parse(with["settings.json"])!["runSets"]![0]!;
        Assert.Equal(Instructions, run["instructions"]!.GetValue<string>());
        Assert.EndsWith(ResultsPack.InstructionsLeftOut, run["conditions"]![0]!["systemPrompt"]!.GetValue<string>());
        Assert.DoesNotContain("zorvprinter", with["Results.md"]);
    }

    [Fact]
    public async Task A_prompt_that_isnt_the_labs_own_is_left_out()
    {
        var id = await Run(1, ["without", "with"]);
        Change(id, r => r["conditions"]![1]!["systemPrompt"] = r["conditions"]![1]!["systemPrompt"]!.GetValue<string>() + "\nZorvex wants more.");
        var files = Pack([id]);
        var run = JsonNode.Parse(files["settings.json"])!["runSets"]![0]!;
        Assert.NotNull(run["conditions"]![0]!["systemPrompt"]);
        Assert.Null(run["conditions"]![1]!["systemPrompt"]);
        Assert.Contains("- A prompt that isn't in this version's own wording is left out", files["Results.md"]);
    }

    [Fact]
    public async Task A_run_from_before_the_conditions_had_names_gives_the_same()
    {
        var id = await Run(2, ["without", "with"]);
        var now = Pack([id]);
        Change(id, r =>
        {
            r["systemPromptWithout"] = r["conditions"]![0]!["systemPrompt"]!.DeepClone();
            r["systemPromptWith"] = r["conditions"]![1]!["systemPrompt"]!.DeepClone();
            r.Remove("conditions");
        });
        Assert.Equal(now, Pack([id]));
    }

    [Fact]
    public async Task The_record_has_the_commits_the_program_was_built_from()
    {
        var record = Record(await Run(1, ["without", "with"]));
        Assert.Equal((TranslationRun.LabCommit, TranslationRun.VocabulaCommit), (record["labCommit"]?.GetValue<string>(), record["vocabulaCommit"]?.GetValue<string>()));
        Assert.All(new[] { TranslationRun.LabCommit, TranslationRun.VocabulaCommit }.OfType<string>(), c => Assert.Matches("^[0-9a-f]{40}$", c));
    }

    private const string Own = "Zorvex: house style", Clean = ReviewWorkbook.NotAnError, WrongTerm = "Terminology: wrong term";

    /// <summary>A blind workbook of one run, with the person's own labels, a category and severity of their own and a note, filled in with a wrong term in segment 1 of 'without' and one of the person's own errors in segment 2 of 'with'.</summary>
    private string Review(string id, int run, string file, bool first = true, string? termbase = null)
    {
        string At(string condition) => Path.Combine(TranslateTools.FolderOf(id), TranslationRun.FileName(run, condition));
        var result = CompareCheck.Run(At("without"), At("with"), termbase ?? _termbase, "en", "de", "Zorvex old", "Zorvex new", TestContext.Current.CancellationToken);
        var path = CompareWorkbook.Write(result, Path.Combine(_folder, file), 7);
        uint Setting(string name) => CompareReviewTests.Rows(path, ReviewWorkbook.SettingsSheet).Single(r => r.Cells[0] == name).Row;
        CompareReviewTests.Set(path, ReviewWorkbook.SettingsSheet, $"A{Setting("Style: awkward style")}", Own);
        CompareReviewTests.Set(path, ReviewWorkbook.SettingsSheet, $"A{Setting("Minor")}", "Zorvex minor");
        foreach (var segment in CompareReviewTests.Rows(path, ReviewWorkbook.ReviewSheet).Skip(1).Select(r => r.Cells[0]).Distinct().ToList())
        {
            CompareReviewTests.Classify(path, segment, true, segment == "1" ? (WrongTerm, "Major") : (Clean, null));
            CompareReviewTests.Classify(path, segment, false, segment == "2" && first ? (Own, "Zorvex minor") : (Clean, null));
        }
        CompareReviewTests.Set(path, ReviewWorkbook.ReviewSheet, "L2", "Zorvex told me so.");
        return path;
    }

    [Fact]
    public async Task The_reviews_have_figures_but_no_names_labels_or_notes()
    {
        var one = await Run(2, ["without", "with"]);
        var other = await Run(1, ["without", "with"], Source("zorvex-other.sdlxliff", "A zorvlid is open.", "The zorvdrum turns.", "Zorvex is ready."));
        string[] books = [Review(other, 1, "zorvex-anna-other.xlsx", termbase: Termbase("zorvex-other.ttb", "drucker")), Review(one, 1, "zorvex-anna.xlsx"), Review(one, 1, "zorvex-ben.xlsx", first: false), Review(one, 2, "zorvex-anna-2.xlsx")];
        var files = Pack([one, other], books);

        var expected = CombinedReview.Run(books);
        var reviews = Rows(files["reviews.csv"]);
        Assert.Equal(["Overall", "Run set 2, run 1", "Run set 1, all runs reviewed", "Run set 1, run 1", "Run set 1, run 1, Reviewer 1", "Run set 1, run 1, Reviewer 2", "Run set 1, run 2"],
            reviews.Where(r => r["errors"] == "all").Select(r => r["of"]));
        Assert.Equal(expected.Figures.SelectMany(f => new[] { f.All, f.WithoutTerminology }).Select(f => (f.Mean, f.FirstPenalty, f.SecondPenalty)),
            reviews.Select(r => (Value(r["mean_difference"]), Value(r["penalty_baseline"]), Value(r["penalty_condition"]))), Close);

        var agreement = Assert.Single(Rows(files["agreement.csv"]));
        Assert.Equal(("Run set 1, run 1", "Reviewer 1", "Reviewer 2"), (agreement["of"], agreement["reviewer_1"], agreement["reviewer_2"]));
        Assert.Equal(Assert.Single(expected.Agreements).Kappa!.Value, Value(agreement["kappa"]), 6);

        // A name of the Lab's own list stays, and the person's own ones get a number.
        var errors = Rows(files["review_errors.csv"]);
        Assert.Contains(errors, e => (e["of"], e["reviewer"], e["translation"], e["category"], e["severity"], e["errors"]) == ("Run set 1, run 1", "Reviewer 1", "baseline", WrongTerm, "Major", "1"));
        Assert.Contains(errors, e => (e["translation"], e["category"], e["severity"]) == ("condition", "Own category 1", "Own severity 1"));
        Assert.Contains("Own severity 1 1", files["Results.md"]);
        // The two run sets have their own termbase, so a number needs its run set; with one termbase it doesn't.
        Assert.Contains("| Overall | Entry 1 (Run set 1) | ", files["Results.md"]);
        Assert.Contains("| Overall | Entry 4 (Run set 2) | ", files["Results.md"]);
        Assert.Contains("| Overall | Entry 1 | ", Pack([one], books[1..])["Results.md"]);
        Assert.Contains("| Run set 1, run 1 | 2 | ", files["Results.md"]);
    }

    [Fact]
    public async Task A_review_belongs_to_a_run_also_when_its_folder_has_moved()
    {
        var one = await Run(1, ["without", "with"]);
        var book = Review(one, 1, "zorvex-anna.xlsx");
        var moved = Path.Combine(_folder, "zorvex-archive", one);
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(TranslateTools.FolderOf(one), moved);
        Assert.Contains("Run set 1, run 1", Pack([moved], [book])["Results.md"]);

        var other = await Run(1, ["without", "with"], model: "gpt-5");
        var refused = Assert.Throws<McpException>(() => Pack([other], [book])).Message;
        Assert.StartsWith("zorvex-anna.xlsx isn't a review of one of the runs in this pack", refused);
    }

    [Fact]
    public async Task What_doesnt_fit_together_is_refused_and_no_pack_is_replaced()
    {
        var id = await Run(1, ["without", "with"]);
        string Refused(Action act) => Assert.Throws<McpException>(act).Message;
        Assert.Contains("is given twice", Refused(() => Pack([id, id])));
        Assert.Contains("at least one run", Refused(() => PackTools.WriteResultsPackForPerson([])));
        Assert.Contains("There are 1 runs and 2 references", Refused(() => Pack([id], references: ["", ""])));
        Assert.Contains("nothing to compare", Refused(() => Pack([Run(1, ["without"]).GetAwaiter().GetResult()])));

        var pack = ResultsPack.Run([TranslateTools.FolderOf(id)], cancel: TestContext.Current.CancellationToken);
        var now = new DateTime(2026, 12, 28, 12, 0, 0);
        Assert.Equal(["results_pack_20261228-120000", "results_pack_20261228-120000-2"],
            new[] { ResultsPackWriter.Write(pack, _folder, now), ResultsPackWriter.Write(pack, _folder, now) }.Select(p => Path.GetFileName(p)!));
    }

    /// <summary>
    /// A service that puts the first preferred term of each entry it is sent into the source, leaves out a failing
    /// segment, and names its model, its reasons for stopping and its fingerprint after a client when its address does.
    /// </summary>
    private sealed class StandIn : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            var own = request.RequestUri!.Host.Contains(Secret, StringComparison.Ordinal);
            var reply = new JsonObject();
            foreach (var s in JsonNode.Parse(body["messages"]![1]!["content"]!.GetValue<string>())!["segments"]!.AsArray())
            {
                var text = s!["text"]!.GetValue<string>();
                if (text.Contains("failing", StringComparison.Ordinal)) continue;
                foreach (var t in s["terms"]?.AsArray() ?? [])
                    text = text.Replace(t!["source"]!.GetValue<string>(), t["preferred"]![0]!.GetValue<string>(), StringComparison.Ordinal);
                reply[s["id"]!.GetValue<string>()] = text;
            }
            var answer = new JsonObject
            {
                ["model"] = body["model"]!.GetValue<string>() + (own ? "-2" : ""),
                ["system_fingerprint"] = own ? "fp_zorv" : "fp_0a1b",
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = reply.ToJsonString() }, ["finish_reason"] = own ? "zorv_stop" : "stop",
                }),
                ["usage"] = new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 50 },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }
}
