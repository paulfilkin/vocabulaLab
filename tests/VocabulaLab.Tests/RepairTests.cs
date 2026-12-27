using System.Net;
using System.Text;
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

/// <summary>The condition 'repair' (#99): which segments are sent again and with what, what becomes of each, the runs that can't be corrected, and what it did to the draft, against values worked out by hand.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class RepairTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase, _source;
    private readonly int _printer, _cable, _lid, _tray;

    private const string Printer = "The printer is ready.", Cable = "Connect the cable to the printer.", Lid = "Close the lid.", Tray = "Open the paper tray.", Start = "Press start.", Lids = "Check the lids.";
    private static readonly string[] Sources = [Printer, Cable, Lid, Tray, Start];

    /// <summary>The first passes, the second lacks one of its two terms, the third has an admitted term, the fourth lacks its term and the fifth has none.</summary>
    private static readonly Dictionary<string, string> Drafts = new()
    {
        [Printer] = "Der Drucker ist bereit.", [Cable] = "Schließen Sie die Leitung an den Drucker an.", [Lid] = "Schließen Sie den Deckel.",
        [Tray] = "Öffnen Sie die Kassette.", [Start] = "Drücken Sie auf Start.",
    };

    /// <summary>The second gets one term and loses the other, the third gets its term, and the fourth still lacks it.</summary>
    private static readonly Dictionary<string, string> Corrections = new()
    {
        [Cable] = "Schließen Sie das Kabel an das Gerät an.", [Lid] = "Schließen Sie die Klappe.", [Tray] = "Öffnen Sie die Schublade.",
    };

    public RepairTests()
    {
        Directory.CreateDirectory(_folder);
        DocumentTools.ReportFolder = _folder;
        TranslateTools.KeySource = _ => "test-key-not-a-real-one";
        TranslateTools.Delay = NoWait;
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        def.Languages.Add(new IndexDefinition("Polish", "PL-PL"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using var tb = TtbTermbase.Create(_termbase, def);
        int Add(string en, string pl, params (string Term, string Status)[] de)
        {
            var e = Entry.New();
            e.AddLanguage("English", "EN-GB").AddTerm(en);
            var german = e.AddLanguage("German", "DE-DE");
            foreach (var (term, use) in de) german.AddTerm(term).AddField("Status", use);
            e.AddLanguage("Polish", "PL-PL").AddTerm(pl).AddField("Status", "preferred");
            return tb.AddEntry(e, "test");
        }
        _printer = Add("printer", "drukarka", ("Drucker", "preferred"), ("Printer", "deprecated"));
        _cable = Add("cable", "kabel", ("Kabel", "preferred"));
        _lid = Add("lid", "pokrywa", ("Klappe", "preferred"), ("Deckel", "admitted"));
        _tray = Add("paper tray", "podajnik papieru", ("Papierfach", "preferred"));
        _source = Guide("guide.sdlxliff", Sources);
    }

    public void Dispose()
    {
        DocumentTools.ReportFolder = null;
        TranslateTools.Handler = null;
        TranslateTools.KeySource = null;
        TranslateTools.Delay = null;
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private static readonly Func<int, TimeSpan?, TimeSpan> NoWait = (_, _) => TimeSpan.Zero;
    private static readonly Condition[] Three = [Condition.Without, Condition.With, Condition.Repair];

    private string Guide(string name, params string[] sources) => TestFiles.Sdlxliff(_folder, name, "en-GB", "de-DE", [.. sources.Select(s => (s, (string?)null))]);

    private PreparedRun Prepare(string? source = null, int runs = 1, int batch = 10, params Condition[] conditions) =>
        TranslationRun.Prepare(source ?? _source, _termbase, null, null,
            new RunSettings(Provider.Anthropic, "test-model", TranslationRun.Address(Provider.Anthropic, null), null, null, null, batch, runs, null)
            { Conditions = conditions.Length > 0 ? conditions : Three }, _ => null);

    private async Task<(RunRecord Record, string Folder)> Execute(PreparedRun run, StandIn service)
    {
        var folder = Path.Combine(_folder, "run-" + Guid.NewGuid().ToString("N")[..8]);
        var record = await TranslationRun.Execute(run, ModelClient.For(run.Settings.Provider, run.Settings.Model, run.Settings.Address, "test-key-not-a-real-one", null, null, service, NoWait),
            folder, cancel: TestContext.Current.CancellationToken);
        return (record, folder);
    }

    private static RunFile Repair(RunRecord record, int run = 1) => record.Files.Single(f => f.Run == run && f.Condition == "repair");

    /// <summary>A file's translations by source; null for a segment without one.</summary>
    private Dictionary<string, string?> Texts(string folder, string name) =>
        AfterCheck.Run(Path.Combine(folder, name), _termbase, "English", "German", TestContext.Current.CancellationToken).Pairs.ToDictionary(p => p.Source, p => p.Target);

    [Fact]
    public async Task Only_the_segments_without_a_preferred_term_are_sent_again_with_their_terms_and_the_translation()
    {
        var service = new StandIn();
        var (record, folder) = await Execute(Prepare(Guide("six.sdlxliff", [.. Sources, Lids])), service); // The last has no draft.

        Assert.Equal("done", record.State);
        var file = Repair(record);
        Assert.Equal([(2, _cable), (3, _lid), (4, _tray)], file.SentAgain!.Select(s => (s.Segment, s.Missing.Single())));
        Assert.All(record.Files.Where(f => f.Condition != "repair"), f => Assert.Null(f.SentAgain));

        // One request, with all the terms of each segment and what is to be corrected.
        var sent = JsonNode.Parse(Assert.Single(service.Requests, r => r.Kind == "repair").User)!["segments"]!.AsArray();
        Assert.Equal(1, file.Requests);
        Assert.Equal([("2", Cable, Drafts[Cable]), ("3", Lid, Drafts[Lid]), ("4", Tray, Drafts[Tray])], sent.Select(s => (s!["id"]!.GetValue<string>(), s["text"]!.GetValue<string>(), s["translation"]!.GetValue<string>())));
        Assert.Equal(["Drucker", "Kabel"], sent[0]!["terms"]!.AsArray().Select(t => t!["preferred"]![0]!.GetValue<string>()));
        Assert.Equal("Printer", sent[0]!["terms"]![0]!["doNotUse"]![0]!.GetValue<string>());
        Assert.Equal("Deckel", sent[1]!["terms"]![0]!["admitted"]![0]!.GetValue<string>());
        Assert.All(service.Requests.Where(r => r.Kind != "repair"), r => Assert.DoesNotContain("\"translation\"", r.User));

        // What wasn't sent is as it was, and each correction is taken, also the one that lost a term.
        Assert.Equal((5, 1), (file.Translated, file.Failed));
        var texts = Texts(folder, file.File);
        Assert.Equal(new Dictionary<string, string?> { [Printer] = Drafts[Printer], [Cable] = Corrections[Cable], [Lid] = Corrections[Lid], [Tray] = Corrections[Tray], [Start] = Drafts[Start], [Lids] = null }, texts);
        Assert.Equal((6, Lids, "There is no translation in run1-without.tmx to correct."), file.Failures.Select(f => (f.Segment, f.Source, f.Reason)).Single());
    }

    [Fact]
    public void The_prompt_is_the_others_with_a_paragraph_of_its_own()
    {
        string System(Condition c) => Prompt.System("English", "German", c, "Be brief.");
        Assert.Equal("with", Condition.Repair.ComparedWith);
        Assert.Equal(System(Condition.With).Replace(Condition.With.Paragraph!, Condition.Repair.Paragraph!, StringComparison.Ordinal), System(Condition.Repair));
        Assert.Contains("Each segment already has a \"translation\", which lacks some of the approved terminology", Condition.Repair.Paragraph!);
        Assert.Contains("keep the rest of the translation as it is.", Condition.Repair.Paragraph!);
    }

    [Theory]
    [InlineData("without with repair", "without with repair", "with without repair", "without repair with")]
    [InlineData("repair without", "without repair", "without repair")]
    [InlineData("with repair whole without", "with whole without repair", "whole without repair with", "whole without with repair", "without with repair whole")]
    [InlineData("without with whole", "without with whole", "with whole without", "whole without with")]
    public void The_corrections_come_after_the_translation_they_start_from(string conditions, params string[] runs)
    {
        var named = Condition.Named(conditions.Split(' '));
        foreach (var (i, expected) in runs.Index())
            Assert.Equal(expected, string.Join(' ', TranslationRun.Order(named, i + 1).Select(c => c.Name)));
    }

    [Fact]
    public async Task Each_run_corrects_its_own_translation()
    {
        // In the second run, only the first segment lacks its term.
        var service = new StandIn { Draft = (run, source) => run == 1 ? Drafts[source] : source == Printer ? "Das Gerät ist bereit." : StandIn.Right[source] };
        var (record, folder) = await Execute(Prepare(runs: 2), service);
        Assert.Equal(["run1-without.tmx", "run1-with.tmx", "run1-repair.tmx", "run2-with.tmx", "run2-without.tmx", "run2-repair.tmx"], record.Files.Select(f => f.File));
        Assert.Equal([2, 3, 4], Repair(record).SentAgain!.Select(s => s.Segment));
        Assert.Equal((1, _printer), Repair(record, 2).SentAgain!.Select(s => (s.Segment, s.Missing.Single())).Single());
        Assert.Equal(StandIn.Right[Printer], Texts(folder, "run2-repair.tmx")[Printer]);
    }

    [Fact]
    public async Task A_run_whose_translation_failed_has_nothing_to_correct()
    {
        var service = new StandIn { Fail = r => r.Kind == "without" && r.Number <= ModelClient.Attempts };
        var (record, folder) = await Execute(Prepare(runs: 2), service);
        Assert.Equal("done", record.State);
        var file = Repair(record);
        Assert.Equal((0, 5, 0, 0), (file.Translated, file.Failed, file.Requests, file.SentAgain!.Count));
        Assert.All(file.Failures, f => Assert.Equal("There is no translation in run1-without.tmx to correct.", f.Reason));
        Assert.Equal((5, 3), (Repair(record, 2).Translated, Repair(record, 2).SentAgain!.Count));

        // The comparison goes on with the other run.
        var r = RunsCheck.Run(folder, cancel: TestContext.Current.CancellationToken);
        Assert.Contains("'repair' against 'with': run 1 is left out: no segment was translated in run1-repair.tmx.", r.Warnings);
        Assert.Equal((3.0, 1), (r.Comparisons.Single(c => c.Condition == "repair").Repair!.Sent.Mean, r.Comparisons.Single(c => c.Condition == "repair").Repair!.Sent.Count));
    }

    [Fact]
    public async Task A_correction_that_does_not_come_back_leaves_the_segment_untranslated()
    {
        var service = new StandIn { Drop = (kind, source) => kind == "repair" && source == Lid };
        var (record, folder) = await Execute(Prepare(), service);
        var file = Repair(record);
        Assert.Equal((4, 1), (file.Translated, file.Failed));
        Assert.Equal((3, Lid), file.Failures.Select(f => (f.Segment, f.Source)).Single());
        Assert.Equal(2 + 3 + 1, file.Requests); // The batch twice, each segment, and the failing one again.
        Assert.Null(Texts(folder, file.File)[Lid]);
        Assert.Equal(Corrections[Cable], Texts(folder, file.File)[Cable]);
    }

    [Fact]
    public async Task Nothing_is_sent_when_every_segment_passes()
    {
        TranslateTools.Handler = new StandIn { Draft = (_, source) => StandIn.Right[source] };
        var (_, id) = await Started(_source);
        var folder = TranslateTools.FolderOf(id);
        Assert.Equal(File.ReadAllText(Path.Combine(folder, "run1-without.tmx")), File.ReadAllText(Path.Combine(folder, "run1-repair.tmx")));
        Assert.Contains("- run1-repair.tmx: 5 translated (0 sent again, the others as in 'without'), 0 failed, 0 requests, 0 input and 0 output tokens; model returned: none, as nothing was sent.", TranslateTools.TranslationStatus(id));
        var brief = Report.ShortAnswer(RunsCheck.Run(folder, cancel: TestContext.Current.CancellationToken), null);
        Assert.Contains("\n- Sent again, in a run: 0.0 of the 5 segments.\n- Of the 0.0 places without their preferred term in 'without', with it now: 'with' 0.0, 'repair' 0.0.", brief);
        Assert.Contains("(chrF, 100 is the same text): 'with' n/a, 'repair' n/a.\n", brief);
    }

    [Fact]
    public async Task A_termbase_that_is_gone_stops_the_run_with_the_reason()
    {
        var termbase = Path.Combine(_folder, "Moved.ttb");
        SqliteConnection.ClearAllPools();
        File.Copy(_termbase, termbase);
        var run = Prepare() with { Termbase = termbase };
        var service = new StandIn { Seen = r => { if (r.Kind == "with") { SqliteConnection.ClearAllPools(); File.Delete(termbase); } } };
        var (record, folder) = await Execute(run, service);
        Assert.Equal(("failed", $"There is no termbase at {termbase}."), (record.State, record.Error));
        Assert.Equal(["run1-without.tmx", "run1-with.tmx"], record.Files.Select(f => f.File));
        Assert.True(File.Exists(Path.Combine(folder, "run1-without.tmx")));
    }

    [Fact]
    public void A_run_that_cannot_be_corrected_is_refused()
    {
        Assert.Equal("The condition 'repair' corrects the translation of 'without' in the same run, and this run doesn't have it: name 'without' in conditions too, and 'with' to compare it with.",
            Assert.Throws<CheckException>(() => Prepare(conditions: [Condition.With, Condition.Repair])).Message);
        Assert.Equal("No segment of none.sdlxliff has a termbase term, so the condition 'repair' has nothing to correct: leave it out.",
            Assert.Throws<CheckException>(() => Prepare(Guide("none.sdlxliff", Start))).Message);
        Assert.Contains("name 'without' in conditions too", Assert.Throws<McpException>(() =>
            TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model", conditions: ["with", "repair"])).Message);
    }

    private async Task<(string Answer, string Id)> Started(string source, int runs = 1, string? target = null)
    {
        TranslateTools.Handler ??= new StandIn();
        var answer = TranslateTools.RunTranslations(source, _termbase, "anthropic", "test-model", runs: runs, targetLanguage: target, batchSize: 2, conditions: ["without", "with", "repair"]);
        var id = answer.Split(' ')[2].TrimEnd(':');
        await TranslationJobs.Wait(TranslationJobs.Find(id)!);
        return (answer, id);
    }

    [Fact]
    public async Task The_condition_goes_through_the_tools()
    {
        var (answer, id) = await Started(_source, 2);
        // Five segments in three requests twice, and at most the four with a term in two, in each of two runs.
        Assert.Contains("Runs: 2, each in 3 conditions (without, with, repair): at most 28 segment translations in about 16 requests.", answer);
        Assert.Contains("Repair: 'repair' sends again only the segments of 'without' where a preferred term is missing, at most the 4 with a termbase term in each run, so it may need fewer requests.  Each is corrected once, and compare_runs gives how many there were.", answer);
        Assert.DoesNotContain("Warning", answer);
        var status = TranslateTools.TranslationStatus(id);
        Assert.Contains("Segments done: 30 of 30.", status);
        Assert.Contains("- run1-repair.tmx: 5 translated (3 sent again, the others as in 'without'), 0 failed, 2 requests, ", status);
        Assert.Contains("- run1-with.tmx: 5 translated, 0 failed, 3 requests, ", status);

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.FolderOf(id), TranslationRun.RecordName)))!;
        Assert.Equal([null, null, "without"], record["conditions"]!.AsArray().Select(c => c!["corrects"]?.GetValue<string>()));
        var files = record["files"]!.AsArray();
        Assert.Equal([(2, _cable), (3, _lid), (4, _tray)], files.First(f => f!["file"]!.GetValue<string>() == "run1-repair.tmx")!["sentAgain"]!.AsArray().Select(s => (s!["segment"]!.GetValue<int>(), s["missing"]![0]!.GetValue<int>())));
        Assert.Null(files[0]!["sentAgain"]);

        // compare_runs finds the same places as those that were sent again.
        var compared = RunsCheck.Run(TranslateTools.FolderOf(id), cancel: TestContext.Current.CancellationToken).Comparisons;
        Assert.Equal([("without", "with"), ("with", "repair")], compared.Select(c => (c.Baseline, c.Condition)));
        Assert.Null(compared[0].Repair);
        Assert.Equal((3.0, 3.0), (compared[1].Repair!.Sent.Mean, compared[1].Repair!.Missing.Mean));
        // The scores take it as they do the others.
        Assert.Contains("'repair'", ScoreTools.ScoreTranslations(TestFiles.Sdlxliff(_folder, "reference.sdlxliff", "en-GB", "de-DE", [.. Sources.Select(s => (s, (string?)StandIn.Right[s]))]),
            run: id, cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task In_a_language_whose_inflected_terms_cannot_be_recognised_a_right_segment_is_sent_again()
    {
        TranslateTools.Handler = new StandIn { Draft = (_, _) => "Wyłącz drukarkę.", Correction = _ => "Wyłącz drukarkę." };
        var source = TestFiles.Sdlxliff(_folder, "polish.sdlxliff", "en-GB", "pl-PL", ("Switch off the printer.", null));
        var (answer, id) = await Started(source);
        Assert.Contains("\nWarning for 'repair': a segment whose term is right but inflected counts as without it, so it is sent again too.  That costs requests, and the model may change a term that was right.", answer.ReplaceLineEndings("\n"));
        Assert.Contains("- run1-repair.tmx: 1 translated (1 sent again, ", TranslateTools.TranslationStatus(id));
    }

    /// <summary>Two runs of the three conditions, and the segments sent again; <paramref name="untranslated"/> is one of the first run's that 'with' lacks.</summary>
    private string TwoRuns(int? untranslated = null)
    {
        var folder = Path.Combine(_folder, "runs", "two");
        Directory.CreateDirectory(folder);
        string[] draft1 = [.. Sources.Select(s => Drafts[s])], right = [.. Sources.Select(s => StandIn.Right[s])];
        string[] draft2 = ["Das Gerät ist bereit.", .. right[1..]];
        var files = new Dictionary<string, string[]>
        {
            ["run1-without"] = draft1, ["run2-without"] = draft2,
            // The first run has all its terms and other words in the last segment; the second lost the cable.
            ["run1-with"] = [right[0], "Verbinden Sie das Kabel mit dem Drucker.", right[2], right[3], "Drücken Sie Start."],
            ["run2-with"] = [right[0], Drafts[Cable], right[2], right[3], "Drücken Sie Start."],
            ["run1-repair"] = [draft1[0], Corrections[Cable], Corrections[Lid], Corrections[Tray], draft1[4]],
            ["run2-repair"] = [right[0], .. draft2[1..]],
        };
        foreach (var (name, texts) in files)
            TmxWriter.Write(Path.Combine(folder, name + ".tmx"), "en-GB", "de-DE", Sources.Select((s, i) => new SourceUnit(i + 1, $"place {i + 1}", s, [])).ToList(),
                texts.Index().Where(t => name != "run1-with" || t.Index + 1 != untranslated).ToDictionary(t => t.Index + 1, t => t.Item), "test", "1");

        JsonObject Named(string name, string? partner, string? corrects = null) => new() { ["name"] = name, ["comparedWith"] = partner, ["systemPrompt"] = "", ["corrects"] = corrects };
        JsonObject Filed(string name)
        {
            var file = new JsonObject { ["file"] = name + ".tmx", ["translated"] = 5, ["modelsReturned"] = new JsonObject { ["model-a"] = 1 } };
            if (name.EndsWith("repair", StringComparison.Ordinal))
                file["sentAgain"] = new JsonArray([.. (name == "run1-repair" ? new[] { 2, 3, 4 } : [1]).Select(n => (JsonNode)new JsonObject { ["segment"] = n, ["missing"] = new JsonArray() })]);
            return file;
        }
        File.WriteAllText(Path.Combine(folder, TranslationRun.RecordName), new JsonObject
        {
            ["state"] = "done", ["provider"] = "anthropic", ["model"] = "model-a", ["runs"] = 2, ["source"] = "guide.txt",
            ["termbase"] = _termbase, ["termbaseSha256"] = TranslationRun.Sha256(_termbase),
            ["sourceLanguage"] = "English (EN-GB)", ["targetLanguage"] = "German (DE-DE)",
            ["conditions"] = new JsonArray(Named("without", null), Named("with", "without"), Named("repair", "with", "without")),
            ["files"] = new JsonArray([.. files.Keys.Select(n => (JsonNode)Filed(n))]),
        }.ToJsonString());
        return folder;
    }

    private static (double Gained, double Still, double Lost, double Changed) Means(RepairSide s) => (s.Gained.Mean, s.Still.Mean, s.Lost.Mean, s.Changed.Mean);

    [Fact]
    public void What_the_corrections_did_matches_values_worked_out_by_hand()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var comparisons = RunsCheck.Run(folder, cancel: cancel).Comparisons;
        Assert.Null(comparisons[0].Repair);
        var u = comparisons[1].Repair!;
        // Run 1 sent three segments for three places, and run 2 one for one.
        Assert.Equal(("repair", "without", 5, 2.0, 2.0), (u.Condition, u.Draft, u.Segments, u.Sent.Mean, u.Missing.Mean));
        Assert.Equal(["with", "repair"], u.Sides.Select(s => s.Condition));
        // 'with' got 3 and 1, lost the cable in run 2, and has other words in 4 and 3 segments.
        Assert.Equal((2, 0, 0.5, 3.5), Means(u.Sides[0]));
        // 'repair' got 2 and 1, still lacks the tray and lost the printer in run 1, and changed the 3 and 1 it was sent.
        Assert.Equal((1.5, 0.5, 0.5, 2), Means(u.Sides[1]));
        var first = ChrF.File([(Corrections[Cable], Drafts[Cable]), (Corrections[Lid], Drafts[Lid]), (Corrections[Tray], Drafts[Tray])]);
        var second = ChrF.File([("Der Drucker ist bereit.", "Das Gerät ist bereit.")]);
        Assert.Equal((first + second) / 2, u.Sides[1].Likeness!.Mean, 10);
        first = ChrF.File([("Verbinden Sie das Kabel mit dem Drucker.", Drafts[Cable]), (Corrections[Lid], Drafts[Lid]), (StandIn.Right[Tray], Drafts[Tray])]);
        Assert.Equal((first + second) / 2, u.Sides[0].Likeness!.Mean, 10);

        // With the draft as the baseline, the draft itself has no figures; the other way round, the order is the comparison's.
        u = RunsCheck.Run(folder, baseline: "without", cancel: cancel).Comparisons.Single(c => c.Condition == "repair").Repair!;
        Assert.Equal((1.5, 0.5, 0.5, 2), Means(Assert.Single(u.Sides)));
        u = RunsCheck.Run(folder, baseline: "repair", cancel: cancel).Comparisons.Single(c => c.Condition == "with").Repair!;
        Assert.Equal(["repair", "with"], u.Sides.Select(s => s.Condition));
        Assert.Equal((2, 0, 0.5, 3.5), Means(u.Sides[1]));

        // A segment that one of them lacks counts for neither: the lid's place, which both had got.
        u = RunsCheck.Run(TwoRuns(untranslated: 3), cancel: cancel).Comparisons.Single(c => c.Condition == "repair").Repair!;
        Assert.Equal((2.0, 1.5), (u.Sent.Mean, u.Missing.Mean));
        Assert.Equal((1.5, 0, 0.5, 3), Means(u.Sides[0]));
        Assert.Equal((1, 0.5, 0.5, 1.5), Means(u.Sides[1]));
    }

    [Fact]
    public void The_answer_and_the_report_have_the_figures_of_both_and_what_they_cannot_show()
    {
        var cancel = TestContext.Current.CancellationToken;
        var folder = TwoRuns();
        var answer = CompareTools.CompareRuns(folder, cancellationToken: cancel);
        var report = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "runs_two_*.md")));
        foreach (var text in new[] { answer, report })
        {
            Assert.Contains("What 'repair' did to the translation of 'without', in a run (mean; lowest to highest)", text);
            Assert.Contains("\n- Segments sent again: 2.0 (1 to 3), of 5\n", text);
            Assert.Contains("\n- Places without their preferred term in 'without': 2.0 (1 to 3).  Of those, with it now: 'with' 2.0 (1 to 3), 'repair' 1.5 (1 to 2); still without it: 'with' 0.0 (0 to 0), 'repair' 0.5 (0 to 1)\n", text);
            Assert.Contains("\n- Places that had their preferred term in 'without' and lost it: 'with' 0.5 (0 to 1), 'repair' 0.5 (0 to 1)\n", text);
            Assert.Contains("\n- Segments whose text changed from 'without': 'with' 3.5 (3 to 4), 'repair' 2.0 (1 to 3)\n", text);
            Assert.Matches(@"\n- How close the segments sent again stay to 'without' \(chrF, 100 is the same text\): 'with' \d+\.\d \(\d+\.\d to \d+\.\d\), 'repair' \d+\.\d \(\d+\.\d to \d+\.\d\)\n", text);
            Assert.Contains("Fewer changes aren't necessarily better: the blind review shows which translation is.  To see each place, give compare_translations the files of 'without' and 'repair' of one run.\n", text);
        }
        Assert.Equal(2, report.Split("\n### The segments sent again\n").Length);

        var brief = Report.ShortAnswer(RunsCheck.Run(folder, cancel: cancel), null);
        const string Blind = "\n- **Fewer changes aren't necessarily better.  The blind review shows which translation is.**\n";
        Assert.Matches(@"\n- Sent again, in a run: 2\.0 of the 5 segments\.\n- Of the 2\.0 places without their preferred term in 'without', with it now: 'with' 2\.0, 'repair' 1\.5\.  Places that lost it: 'with' 0\.5, 'repair' 0\.5\.\n- Segments whose text changed from 'without': 'with' 3\.5, 'repair' 2\.0\.  How close those sent again stay to it \(chrF, 100 is the same text\): 'with' \d+\.\d, 'repair' \d+\.\d\.\n", brief);
        Assert.Equal(2, brief.Split(Blind).Length);

        // Against the draft, the second try at the failures is a head start.
        const string HeadStart = "Only the segments without a preferred term got a second try, so part of the change from 'without' to 'repair' can be the model's own variation, not the terms.";
        Assert.DoesNotContain(HeadStart, answer);
        Assert.Contains("  " + HeadStart + "  To see each place, ", CompareTools.CompareRuns(folder, baseline: "without", cancellationToken: cancel));
        brief = Report.ShortAnswer(RunsCheck.Run(folder, baseline: "without", cancel: cancel), null);
        Assert.Contains($"\n- **{HeadStart}**\n", brief);
        Assert.DoesNotContain(Blind, brief);
    }

    /// <summary>A service with a translation for each condition, and what it was sent; a segment it has none for is left out of the reply.</summary>
    private sealed class StandIn : HttpMessageHandler
    {
        /// <summary>A request: the condition it is for, its number among that condition's, and the user message.</summary>
        public sealed record Request(string Kind, int Number, string User);

        /// <summary>The translations that have all their terms.</summary>
        public static readonly Dictionary<string, string> Right = new()
        {
            [Printer] = "Der Drucker ist bereit.", [Cable] = "Schließen Sie das Kabel an den Drucker an.", [Lid] = "Schließen Sie die Klappe.",
            [Tray] = "Öffnen Sie das Papierfach.", [Start] = "Drücken Sie auf Start.",
        };

        public List<Request> Requests { get; } = [];
        /// <summary>The translation without the termbase, by the number of the request, which is the run's when all the segments go in one.</summary>
        public Func<int, string, string?> Draft { get; init; } = (_, source) => Drafts.GetValueOrDefault(source);
        public Func<string, string?> Correction { get; init; } = source => Corrections.GetValueOrDefault(source) ?? Right.GetValueOrDefault(source);
        public Func<string, string, bool> Drop { get; init; } = (_, _) => false;
        public Func<Request, bool> Fail { get; init; } = _ => false;
        public Action<Request> Seen { get; init; } = _ => { };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            var (system, user) = (body["system"]!.GetValue<string>(), body["messages"]![0]!["content"]!.GetValue<string>());
            var kind = system.Contains("Correct it:", StringComparison.Ordinal) ? "repair" : system.Contains("termbase", StringComparison.Ordinal) ? "with" : "without";
            var seen = new Request(kind, Requests.Count(r => r.Kind == kind) + 1, user);
            Requests.Add(seen);
            Seen(seen);
            if (Fail(seen)) return new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };

            var reply = new JsonObject();
            foreach (var s in JsonNode.Parse(user)!["segments"]!.AsArray())
            {
                var source = s!["text"]!.GetValue<string>();
                var text = kind switch { "repair" => Correction(source), "with" => Right.GetValueOrDefault(source) ?? "Prüfen Sie die Klappen.", _ => Draft(seen.Number, source) };
                if (text is not null && !Drop(kind, source)) reply[s["id"]!.GetValue<string>()] = text;
            }
            var answer = new JsonObject
            {
                ["model"] = "test-model",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = reply.ToJsonString() }),
                ["stop_reason"] = "end_turn",
                ["usage"] = new JsonObject { ["input_tokens"] = 100, ["output_tokens"] = 50 },
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }
}
