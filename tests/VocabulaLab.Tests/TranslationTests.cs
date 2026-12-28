using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using Vocabula.Terminology.Definition;
using Vocabula.Terminology.Extraction;
using Vocabula.Terminology.Model;
using Vocabula.Terminology.Storage;
using VocabulaLab.Checks;
using VocabulaLab.Tools;
using VocabulaLab.Translation;
using Xunit;

namespace VocabulaLab.Tests;

/// <summary>run_translations and translation_status against a stand-in for each service; no real service is called.</summary>
[Collection("DocumentTools")] // DocumentTools.ReportFolder is shared: these classes don't run side by side.
public sealed class TranslationTests : IDisposable
{
    private const string Key = "test-key-not-a-real-one-7f3a";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "VocabulaLabTests", Guid.NewGuid().ToString("N"));
    private readonly string _termbase;
    private readonly string _source;

    public TranslationTests()
    {
        Directory.CreateDirectory(_folder);
        _termbase = Path.Combine(_folder, "Office.ttb");
        var def = new TermbaseDefinition { Name = "Office" };
        def.Languages.Add(new IndexDefinition("English", "EN-GB"));
        def.Languages.Add(new IndexDefinition("German", "DE-DE"));
        var status = new FieldDefinition { Name = "Status", Type = FieldType.Picklist };
        status.Picklist.AddRange(["preferred", "admitted", "deprecated"]);
        def.Fields.Add(status);
        using (var tb = TtbTermbase.Create(_termbase, def))
        {
            Add(tb, "printer", ("Drucker", "preferred"), ("Printer", "deprecated"));
            Add(tb, "power cable", ("Netzkabel", "preferred"), ("Stromkabel", "admitted"));
            Add(tb, "paper tray", ("Papierfach", "preferred"));
        }
        _source = TestFiles.Sdlxliff(_folder, "guide.sdlxliff", "en-GB", "de-DE",
            ("The printer is ready.", null),
            ("Connect the power cable.", null),
            ("Close the lid.", null),
            ("Open the paper tray.", null),
            ("Press the button.", null));
    }

    public void Dispose()
    {
        TranslateTools.Handler = null;
        TranslateTools.Delay = null;
        TranslateTools.KeySource = null;
        DocumentTools.ReportFolder = null;
        Condition.Added = [];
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

    private static readonly Func<int, TimeSpan?, TimeSpan> NoWait = (_, _) => TimeSpan.Zero;

    private static RunSettings Settings(Provider provider = Provider.Anthropic, int runs = 1, int batch = 10, double? temperature = null,
        int? seed = null, string? keyVariable = "ANTHROPIC_API_KEY", string? address = null) =>
        new(provider, "test-model", TranslationRun.Address(provider, address), keyVariable, temperature, seed, batch, runs, null);

    private PreparedRun Prepare(RunSettings settings) =>
        TranslationRun.Prepare(_source, _termbase, null, null, settings, _ => Key);

    private string RunFolder() => Path.Combine(_folder, "run-" + Guid.NewGuid().ToString("N")[..8]);

    private static Task<RunRecord> Execute(PreparedRun run, StandIn service, string folder) =>
        TranslationRun.Execute(run, ModelClient.For(run.Settings.Provider, run.Settings.Model, run.Settings.Address, run.Key,
            run.Settings.Temperature, run.Settings.Seed, service, NoWait), folder, cancel: TestContext.Current.CancellationToken);

    [Fact]
    public async Task Each_run_and_condition_is_a_tmx_file_that_compare_translations_reads()
    {
        var service = new StandIn();
        var folder = RunFolder();
        var record = await Execute(Prepare(Settings(runs: 2, batch: 2)), service, folder);

        Assert.Equal("done", record.State);
        // Run 1 goes without the termbase first, run 2 with it first.
        Assert.Equal(["run1-without.tmx", "run1-with.tmx", "run2-with.tmx", "run2-without.tmx"], record.Files.Select(f => f.File));
        Assert.All(record.Files, f => Assert.Equal(5, f.Translated));
        Assert.All(record.Files, f => Assert.Equal(3, f.Requests)); // 5 segments in batches of 2

        var compared = CompareCheck.Run(Path.Combine(folder, "run1-without.tmx"), Path.Combine(folder, "run1-with.tmx"), _termbase, "en", "de",
            "without", "with", TestContext.Current.CancellationToken);
        Assert.Equal(5, compared.Pairs.Count(p => p.Translated));
        // The stand-in uses the preferred term only when it is given one.
        var printer = compared.Pairs.Single(p => p.Source == "The printer is ready.");
        Assert.Contains("Printer", printer.FirstTarget);
        Assert.Contains("Drucker", printer.SecondTarget);
    }

    [Fact]
    public async Task Compare_runs_reads_a_finished_run()
    {
        var folder = RunFolder();
        await Execute(Prepare(Settings(runs: 3, batch: 2)), new StandIn(), folder);
        var r = RunsCheck.Run(folder, cancel: TestContext.Current.CancellationToken);
        var c = Assert.Single(r.Comparisons);
        Assert.Equal([1, 2, 3], c.Runs.Select(x => x.Run));
        Assert.Empty(r.Warnings);
        // The stand-in gives the preferred term only when it is sent it, the same each time.
        Assert.Equal((0, 1), (c.Figures[0].First!.Mean, c.Figures[0].Second!.Mean));
        Assert.Equal((0, 0), (c.WithinBaseline.Text, c.WithinCondition.Text));
        Assert.Equal(["test-model"], r.ModelsReturned.Keys);
    }

    [Fact]
    public async Task Compare_runs_leaves_out_a_run_with_nothing_translated_with_a_warning()
    {
        // The first run's first condition fails throughout; the second run is whole.
        var folder = RunFolder();
        await Execute(Prepare(Settings(runs: 2)), new StandIn { Fail = (n, _) => n <= ModelClient.Attempts ? HttpStatusCode.InternalServerError : null }, folder);
        var r = RunsCheck.Run(folder, cancel: TestContext.Current.CancellationToken);
        var c = Assert.Single(r.Comparisons);
        Assert.Equal(2, Assert.Single(c.Runs).Run);
        Assert.Contains("Run 1 is left out: no segment was translated in run1-without.tmx.", r.Warnings);
        Assert.Null(c.Figures[0].Change!.Interval);
    }

    /// <summary>A third condition, made here: it is sent only the printer's terms, and is compared with 'with'.</summary>
    private static readonly Condition PrinterOnly = new("printer-only", "with", "Only the terms of the printer are given.",
        unit => unit.Terms.Where(t => t.Source == "printer").ToList());

    /// <summary>Starts a run through the tool, waits for it and returns the tool's answer and the run's ID.</summary>
    private async Task<(string Answer, string Id)> Started(StandIn service, int runs, params string[] conditions)
    {
        DocumentTools.ReportFolder = _folder;
        TranslateTools.Handler = service;
        TranslateTools.Delay = NoWait;
        TranslateTools.KeySource = _ => Key;
        var answer = TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model", runs: runs, batchSize: 2, conditions: conditions);
        var id = answer.Split(' ')[2].TrimEnd(':');
        await TranslationJobs.Wait(TranslationJobs.Find(id)!);
        return (answer, id);
    }

    [Fact]
    public async Task Three_conditions_go_through_the_tools()
    {
        Condition.Added = [PrinterOnly];
        var service = new StandIn();
        var (answer, id) = await Started(service, 3, "without", "with", " Printer-Only ");

        // 5 segments and 3 requests, in 3 conditions and 3 runs.
        Assert.Contains("Runs: 3, each in 3 conditions (without, with, printer-only): 45 segment translations in about 27 requests.", answer);
        Assert.Contains("compare_translations on two files of one run, the baseline first", answer);
        Assert.Equal(27, service.Requests.Count);
        var status = TranslateTools.TranslationStatus(id);
        Assert.Contains("Segments done: 45 of 45.", status);
        Assert.Contains("- run3-printer-only.tmx: 5 translated, 0 failed, 3 requests", status);

        // Each run starts one further on, and the others keep their order.
        var folder = Path.Combine(TranslateTools.RunsFolder, id);
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, TranslationRun.RecordName)))!;
        Assert.Equal(
            ["run1-without.tmx", "run1-with.tmx", "run1-printer-only.tmx", "run2-with.tmx", "run2-printer-only.tmx", "run2-without.tmx", "run3-printer-only.tmx", "run3-without.tmx", "run3-with.tmx"],
            record["files"]!.AsArray().Select(f => f!["file"]!.GetValue<string>()));
        Assert.Equal([("without", null), ("with", "without"), ("printer-only", "with")],
            record["conditions"]!.AsArray().Select(c => (c!["name"]!.GetValue<string>(), c["comparedWith"]?.GetValue<string>())));

        // The prompts differ in the condition's paragraph only, and the record's are the ones sent.
        var prompts = record["conditions"]!.AsArray().Select(c => c!["systemPrompt"]!.GetValue<string>()).ToList();
        Assert.Equal(prompts.Order(), service.Requests.Select(r => r.Body["system"]!.GetValue<string>()).Distinct().Order());
        Assert.Contains(PrinterOnly.Paragraph!, prompts[2]);
        Assert.Equal(prompts[1].Replace(Condition.With.Paragraph!, "", StringComparison.Ordinal), prompts[2].Replace(PrinterOnly.Paragraph!, "", StringComparison.Ordinal));
        var sent = service.Requests.Where(r => r.Body["system"]!.GetValue<string>() == prompts[2]).Select(r => r.User).ToList();
        Assert.Contains(sent, u => u.Contains("\"Drucker\"", StringComparison.Ordinal));
        Assert.DoesNotContain(sent, u => u.Contains("Netzkabel", StringComparison.Ordinal));

        // Of the three terms, 'without' has none, 'with' all and the third the printer's.
        var compared = CompareTools.CompareRuns(id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("- 'with' against 'without': 'without' 0.0%, 'with' 100.0%; change +100.0 points", compared);
        Assert.Contains("- 'printer-only' against 'with': 'with' 100.0%, 'printer-only' 33.3%; change -66.7 points", compared);
        compared = CompareTools.CompareRuns(id, baseline: "without", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("- 'printer-only' against 'without': 'without' 0.0%, 'printer-only' 33.3%; change +33.3 points", compared);

        var reference = TestFiles.Sdlxliff(_folder, "reference.sdlxliff", "en-GB", "de-DE", ("The printer is ready.", "DE The Drucker is ready."),
            ("Connect the power cable.", "DE Connect the Netzkabel."), ("Close the lid.", "DE Close the lid."), ("Open the paper tray.", "DE Open the Papierfach."), ("Press the button.", "DE Press the button."));
        var scored = ScoreTools.ScoreTranslations(reference, run: id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("- 'with' against 'without', chrF, 5 segments: mean +", scored);
        Assert.Contains("better 3, worse 0, the same 2; sign test p = 0.25, corrected for the 2 comparisons = 0.5", scored);
        Assert.Contains("better 0, worse 2, the same 3; sign test p = 0.5, corrected for the 2 comparisons = 0.5", scored);
    }

    [Fact]
    public async Task Unrelated_entries_go_through_the_tools()
    {
        var service = new StandIn();
        var (answer, id) = await Started(service, 2, "without", "with", "unrelated");
        // Requests of two segments: the printer and the cable have only the tray to draw from, and the tray one of those two.
        Assert.Contains("Unrelated entries: 3 drawn for 3 segments, the same in every run, with seed ", answer);
        Assert.DoesNotContain("missing", answer);

        var folder = TranslateTools.FolderOf(id);
        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, TranslationRun.RecordName)))!;
        var conditions = record["conditions"]!.AsArray();
        Assert.Equal([("without", null), ("with", "without"), ("unrelated", "with")], conditions.Select(c => (c!["name"]!.GetValue<string>(), c["comparedWith"]?.GetValue<string>())));
        // The prompt is that of 'with', and only the condition that draws has a draw.
        Assert.Equal(conditions[1]!["systemPrompt"]!.GetValue<string>(), conditions[2]!["systemPrompt"]!.GetValue<string>());
        Assert.Equal([false, false, true], conditions.Select(c => c!.AsObject().ContainsKey("drawn")));
        var drawn = conditions[2]!["drawn"]!;
        Assert.Equal(["seed", "needed", "missing", "segmentsShort", "segments"], drawn.AsObject().Select(p => p.Key));
        Assert.Contains($"with seed {drawn["seed"]}.", answer);
        Assert.Equal((3, 0, 0), (drawn["needed"]!.GetValue<int>(), drawn["missing"]!.GetValue<int>(), drawn["segmentsShort"]!.GetValue<int>()));
        var segments = drawn["segments"]!.AsArray().Select(s => (s!["segment"]!.GetValue<int>(), s["entries"]!.AsArray().Select(e => e!.GetValue<int>()).Single())).ToList();
        Assert.Equal([1, 2, 4], segments.Select(s => s.Item1));
        using (var tb = TtbTermbase.Open(_termbase, readOnly: true))
            Assert.Equal(["paper tray", "paper tray"], segments.Take(2).Select(s => tb.GetEntry(s.Item2)!.Language("English")!.Terms.Single().Text));

        // Both runs send the same: 'Papierfach' with the first two segments, where only this condition sends it.
        var sent = service.Requests.Select(r => r.User).Where(u => u.Contains("The printer is ready.", StringComparison.Ordinal) && u.Contains("Papierfach", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, sent.Count);
        Assert.Equal(sent[0], sent[1]);
        Assert.DoesNotContain("Drucker", sent[0]);

        // The stand-in uses a term only where the segment has its source term, so none of the unrelated ones.
        var compared = CompareTools.CompareRuns(id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("- 'unrelated' against 'with': 'with' 100.0%, 'unrelated' 0.0%; change -100.0 points", compared);
        Assert.Equal(2, compared.Split("Unrelated terms used: ").Length);
        Assert.Contains("- Unrelated terms used: 'with' 0.0 (0 to 0), 'unrelated' 0.0 (0 to 0); 'unrelated' was sent 3 in a run\n", compared);

        // The seed draws the same entries again, for another model.
        var again = TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model", batchSize: 2, conditions: ["with", "unrelated"], drawSeed: drawn["seed"]!.GetValue<int>());
        var second = again.Split(' ')[2].TrimEnd(':');
        await TranslationJobs.Wait(TranslationJobs.Find(second)!);
        var repeated = JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.FolderOf(second), TranslationRun.RecordName)))!["conditions"]![1]!["drawn"]!;
        Assert.Equal(drawn.ToJsonString(), repeated.ToJsonString());
    }

    [Fact]
    public async Task Missing_unrelated_entries_are_in_the_answer()
    {
        DocumentTools.ReportFolder = _folder;
        TranslateTools.Handler = new StandIn();
        TranslateTools.KeySource = _ => Key;
        var source = TestFiles.Sdlxliff(_folder, "short.sdlxliff", "en-GB", "de-DE", ("Connect the power cable to the printer.", null), ("Open the paper tray.", null));
        var longer = TestFiles.Sdlxliff(_folder, "longer.sdlxliff", "en-GB", "de-DE", ("Connect the power cable to the printer.", null), ("Close the lid.", null), ("Open the paper tray.", null));
        async Task<string> Answer(int batch, string source)
        {
            var answer = TranslateTools.RunTranslations(source, _termbase, "anthropic", "test-model", batchSize: batch, conditions: ["with", "unrelated"]);
            await TranslationJobs.Wait(TranslationJobs.Find(answer.Split(' ')[2].TrimEnd(':'))!);
            return answer;
        }
        Assert.Matches(@"Unrelated entries: 2 drawn for 2 segments, the same in every run, with seed \d+\.  1 of the 3 needed is missing, in 1 segment: the termbase has too few entries that have nothing to do with the request\.\r?\n", await Answer(1, source));
        Assert.Contains("nothing to do with the request.  A smaller batch size leaves more to draw from.", await Answer(2, longer));
        // With both segments in one request there is none, and nothing is sent.
        Assert.Contains("There is no entry to draw for the condition 'unrelated'", (await Assert.ThrowsAsync<McpException>(() => Answer(2, source))).Message);
    }

    [Fact]
    public async Task The_whole_termbase_goes_through_the_tools()
    {
        var service = new StandIn();
        var (answer, id) = await Started(service, 2, "without", "with", "whole");
        // 5 segments in requests of two, twice.
        Assert.Contains("Whole termbase: 3 entries with each of the 6 requests of 'whole': 3 in the text, 0 not in it.  So the run can't show whether entries that aren't in the text get in the way.", answer);

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.FolderOf(id), TranslationRun.RecordName)))!;
        var conditions = record["conditions"]!.AsArray();
        Assert.Equal([("without", null), ("with", "without"), ("whole", "with")], conditions.Select(c => (c!["name"]!.GetValue<string>(), c["comparedWith"]?.GetValue<string>())));
        Assert.Equal([false, false, true], conditions.Select(c => c!.AsObject().ContainsKey("whole")));
        var whole = conditions[2]!["whole"]!;
        Assert.Equal(["entries", "inText", "terms"], whole.AsObject().Select(p => p.Key));
        Assert.Equal((3, 3), (whole["entries"]!.GetValue<int>(), whole["inText"]!.GetValue<int>()));

        // Each of its requests has the terms of the record, once and before the segments, which have none.
        var prompt = conditions[2]!["systemPrompt"]!.GetValue<string>();
        Assert.Contains(Condition.Whole.Paragraph!, prompt);
        var sent = service.Requests.Where(r => r.Body["system"]!.GetValue<string>() == prompt).Select(r => JsonNode.Parse(r.User)!.AsObject()).ToList();
        Assert.Equal(6, sent.Count);
        Assert.All(sent, m =>
        {
            Assert.Equal(["terms", "segments"], m.Select(p => p.Key));
            Assert.True(JsonNode.DeepEquals(whole["terms"], m["terms"]));
            Assert.All(m["segments"]!.AsArray(), s => Assert.Equal(["id", "text"], s!.AsObject().Select(p => p.Key)));
        });
        // No other request has terms for all the segments.
        Assert.Equal(12, service.Requests.Count(r => !JsonNode.Parse(r.User)!.AsObject().ContainsKey("terms")));

        // The stand-in uses the terms wherever they are, so 'whole' does as well as 'with'.
        var compared = CompareTools.CompareRuns(id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("- 'whole' against 'with': 'with' 100.0%, 'whole' 100.0%; change 0.0 points", compared);
        compared = CompareTools.CompareRuns(id, baseline: "without", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("- 'whole' against 'without': 'without' 0.0%, 'whole' 100.0%; change +100.0 points", compared);
    }

    [Fact]
    public async Task Wrong_entries_go_through_the_tools_and_leave_the_termbase_as_it_is()
    {
        var before = TranslationRun.Sha256(_termbase);
        var service = new StandIn();
        var (answer, id) = await Started(service, 2, "without", "with", "wrong10", "wrong50");
        // Three entries, each in a segment of its own: one is the least, and half of them is two.  The runs start at the first and the second.
        Assert.Contains("Wrong entries, of the 3 in the text: 1 in each run of 'wrong10' (2 different over the 2 runs), 2 in each run of 'wrong50' (3 different over the 2 runs).  Each has the target terms of another entry, every run has another set, drawn with seed ", answer);
        Assert.DoesNotContain("short of its share", answer);

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.FolderOf(id), TranslationRun.RecordName)))!;
        Assert.Equal((before, before), (record["termbaseSha256"]!.GetValue<string>(), TranslationRun.Sha256(_termbase)));
        var conditions = record["conditions"]!.AsArray();
        Assert.Equal([("without", null), ("with", "without"), ("wrong10", "with"), ("wrong50", "with")], conditions.Select(c => (c!["name"]!.GetValue<string>(), c["comparedWith"]?.GetValue<string>())));
        Assert.Equal([false, false, true, true], conditions.Select(c => c!.AsObject().ContainsKey("wrong")));
        Assert.Single(conditions.Skip(1).Select(c => c!["systemPrompt"]!.GetValue<string>()).Distinct());
        var wrong = conditions[3]!["wrong"]!;
        Assert.Equal(["seed", "share", "inText", "wrong", "missing", "given", "runs"], wrong.AsObject().Select(p => p.Key));
        Assert.Contains($"drawn with seed {wrong["seed"]}.", answer);
        Assert.Equal((50, 3, 2, 0), (wrong["share"]!.GetValue<int>(), wrong["inText"]!.GetValue<int>(), wrong["wrong"]!.GetValue<int>(), wrong["missing"]!.GetValue<int>()));

        // The segments of the wrong entries are sent with the terms of the entry the record gives, and only in the runs it gives.
        using (var tb = TtbTermbase.Open(_termbase, readOnly: true))
        {
            string Term(int entry, string language) => tb.GetEntry(entry)!.Language(language)!.Terms.First().Text;
            var given = wrong["given"]!.AsArray().ToDictionary(g => g!["entry"]!.GetValue<int>(), g => g!["from"]!.GetValue<int>());
            Assert.Equal(3, given.Count);
            var expected = new List<(string, string)>();
            foreach (var c in conditions.Skip(1))
                foreach (var run in new[] { 0, 1 })
                {
                    var set = c!["wrong"]?["runs"]![run]!["entries"]!.AsArray().Select(e => e!.GetValue<int>()).ToList() ?? [];
                    expected.AddRange(given.Keys.Select(e => (Term(e, "English"), Term(set.Contains(e) ? given[e] : e, "German"))));
                }
            var sent = service.Requests.SelectMany(r => JsonNode.Parse(r.User)!["segments"]!.AsArray()).SelectMany(s => s!["terms"]?.AsArray() ?? [])
                .Select(t => (t!["source"]!.GetValue<string>(), t["preferred"]![0]!.GetValue<string>()));
            Assert.Equal(expected.Order(), sent.Order());
        }

        // The stand-in uses the terms it is sent, so the wrong entries have the wrong ones and the others the right ones.
        var compared = CompareTools.CompareRuns(id, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("- 'wrong10' against 'with': 'with' 100.0%, 'wrong10' 66.7%; change -33.3 points", compared);
        Assert.Contains("- 'wrong50' against 'with': 'with' 100.0%, 'wrong50' 33.3%; change -66.7 points", compared);
        Assert.Matches(@"- Wrong entries, with the right term: 'with' 100\.0% \([^)]+\), 'wrong50' 0\.0% \([^)]+\); change -100\.0 points", compared);
        Assert.Matches(@"- Wrong entries, with the wrong term: 'with' 0\.0% \([^)]+\), 'wrong50' 100\.0% \([^)]+\); change \+100\.0 points", compared);
        Assert.Matches(@"- Other entries, with the preferred term: 'with' 100\.0% \([^)]+\), 'wrong50' 100\.0% \([^)]+\); change 0\.0 points \([^)]+\); 0 of 2 entries changed\n", compared);
        Assert.Contains("- 'wrong50' has 2 wrong entries in a run, in 2 places, and 3 different ones over the runs\n", compared);
        // 'with' against 'without' has none.
        Assert.Equal(3, compared.Split("\nWrong entries, the share of their places").Length);

        // The seed makes the same entries wrong again, whatever other shares there are, and one run has no other set.
        var again = TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model", batchSize: 2, runs: 2, conditions: ["wrong50"], drawSeed: wrong["seed"]!.GetValue<int>());
        var second = again.Split(' ')[2].TrimEnd(':');
        await TranslationJobs.Wait(TranslationJobs.Find(second)!);
        Assert.Equal(wrong.ToJsonString(), JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.FolderOf(second), TranslationRun.RecordName)))!["conditions"]![0]!["wrong"]!.ToJsonString());
        var single = TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model", conditions: ["with", "wrong50"], drawSeed: 7);
        await TranslationJobs.Wait(TranslationJobs.Find(single.Split(' ')[2].TrimEnd(':'))!);
        Assert.Contains("Wrong entries, of the 3 in the text: 2 in 'wrong50'.  Each has the target terms of another entry, drawn with seed 7.", single);
    }

    [Fact]
    public async Task Entries_missing_from_a_share_are_in_the_answer()
    {
        DocumentTools.ReportFolder = _folder;
        TranslateTools.Handler = new StandIn();
        TranslateTools.KeySource = _ => Key;
        var termbase = Path.Combine(_folder, "Five.ttb");
        File.Copy(_termbase, termbase);
        using (var tb = TtbTermbase.Open(termbase))
        {
            Add(tb, "lid", ("Deckel", "preferred"));
            Add(tb, "fuse", ("Sicherung", "preferred"));
        }
        // Three of the five are with all the others, so only the lid and the tray can take each other's terms.
        var source = TestFiles.Sdlxliff(_folder, "five.sdlxliff", "en-GB", "de-DE",
            ("The printer, the power cable and the fuse are beside the lid.", null), ("The printer, the power cable and the fuse are beside the paper tray.", null));
        var answer = TranslateTools.RunTranslations(source, termbase, "anthropic", "test-model", conditions: ["with", "wrong25", "wrong50"]);
        await TranslationJobs.Wait(TranslationJobs.Find(answer.Split(' ')[2].TrimEnd(':'))!);
        Assert.Matches(@"Wrong entries, of the 5 in the text: 1 in 'wrong25', 2 in 'wrong50'\.  Each has the target terms of another entry, drawn with seed \d+\.  'wrong50' is 1 short of its share, as the others have no entry to take terms from\.\r?\n", answer);
    }

    [Fact]
    public async Task Leaving_out_the_forbidden_terms_goes_through_the_tools()
    {
        var service = new StandIn();
        var (answer, id) = await Started(service, 2, "without", "with", "noforbidden");
        Assert.Contains("Forbidden terms: 1 of the 3 entries in the text has one, in 1 of the 3 places (a segment with an entry).  'noforbidden' isn't sent them.  With fewer than 6 such entries, the test by entry can't show a difference in how often they are used.", answer);

        var record = JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.RunsFolder, id, TranslationRun.RecordName)))!;
        var conditions = record["conditions"]!.AsArray();
        Assert.Equal([("without", null), ("with", "without"), ("noforbidden", "with")], conditions.Select(c => (c!["name"]!.GetValue<string>(), c["comparedWith"]?.GetValue<string>())));
        Assert.Null(conditions[1]!["forbidden"]);
        var forbidden = conditions[2]!["forbidden"]!;
        Assert.Equal((3, 3, 1, 1), (forbidden["inText"]!.GetValue<int>(), forbidden["inTextPlaces"]!.GetValue<int>(), forbidden["entries"]!.AsArray().Count, forbidden["places"]!.GetValue<int>()));
        // Its requests have the terms of 'with' and nothing on terms not to use.
        var prompt = conditions[2]!["systemPrompt"]!.GetValue<string>();
        Assert.DoesNotContain("doNotUse", prompt);
        var sent = service.Requests.Where(r => r.Body["system"]!.GetValue<string>() == prompt).ToList();
        Assert.Equal(6, sent.Count);
        Assert.All(sent, r => Assert.DoesNotContain("doNotUse", r.User));
        Assert.Contains(sent, r => r.User.Contains("Drucker", StringComparison.Ordinal));
        Assert.Contains(service.Requests, r => r.User.Contains("doNotUse", StringComparison.Ordinal));

        // The stand-in uses the preferred terms it is given, so neither has the forbidden one.
        var compared = CompareTools.CompareRuns(id, cancellationToken: TestContext.Current.CancellationToken);
        // 'with' has none, so the figure's own line ends with what the run can't show, whichever side 'with' is on.
        const string CantShow = "; 'with' has none, so this run can't show whether leaving them out helps\n";
        Assert.Matches(@"\n- Entries that have a forbidden term, with that term: 'with' 0\.0%[^\n]+" + CantShow, compared);
        // The list of comparisons at the top has the preferred term's share only.
        Assert.Matches(@"\n- 'noforbidden' against 'with': [^\n]+: no entry changed\n", compared);
        Assert.Matches(@"\n- Entries that have a forbidden term, with that term: 'noforbidden' 0\.0%[^\n]+" + CantShow, CompareTools.CompareRuns(id, baseline: "noforbidden", cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains("- The change in the share with the forbidden term, by entry: Entries: 1; with a change in their share: 0 (higher 0, lower 0).  No entry's share of the forbidden term changed, so there is nothing to test.", compared);
        Assert.Contains("- Neither 'with' nor 'noforbidden' has a forbidden term of these entries in any run\n", compared);
        Assert.DoesNotContain("Places with a forbidden term", compared);
    }

    [Fact]
    public async Task Definitions_and_notes_go_through_the_tools()
    {
        using (var tb = TtbTermbase.Open(_termbase))
            foreach (var (de, definition) in new[] { ("Deckel", "The top of a device."), ("Augenlid", "Part of the eye.") })
            {
                var e = Entry.New();
                e.AddField("Definition", definition);
                e.AddLanguage("English", "EN-GB").AddTerm("lid");
                e.AddLanguage("German", "DE-DE").AddTerm(de).AddField("Status", "preferred");
                tb.AddEntry(e, "test");
            }
        var service = new StandIn();
        var (answer, id) = await Started(service, 2, "without", "with", "definitions");
        Assert.Contains("Definitions and notes: 2 of the 5 entries in the text have one (2 a definition, 0 a note), in 2 of the 5 places (a segment with an entry).  They add 36 characters to the requests of each run of 'definitions', and the service gets them as they are in the termbase.  2 entries in the text share a source term with another one.  With fewer than 6 entries that have one, the test by entry can't show a difference in how often their preferred terms are used.", answer);

        var conditions = JsonNode.Parse(File.ReadAllText(Path.Combine(TranslateTools.RunsFolder, id, TranslationRun.RecordName)))!["conditions"]!.AsArray();
        Assert.Equal("with", conditions[2]!["comparedWith"]!.GetValue<string>());
        Assert.Null(conditions[1]!["definitions"]);
        var texts = conditions[2]!["definitions"]!;
        Assert.Equal((5, 5, 2, 0, 2, 2, 2, 36), (texts["inText"]!.GetValue<int>(), texts["inTextPlaces"]!.GetValue<int>(), texts["withDefinition"]!.GetValue<int>(), texts["withNotes"]!.GetValue<int>(),
            texts["withEither"]!.GetValue<int>(), texts["places"]!.GetValue<int>(), texts["sharingSource"]!.GetValue<int>(), texts["characters"]!.GetValue<int>()));
        Assert.Equal([("lid", "The top of a device."), ("lid", "Part of the eye.")], texts["entries"]!.AsArray().Select(e => (e!["source"]!.GetValue<string>(), e["definition"]!.GetValue<string>())));

        // Only its own requests have them, one in each run.
        var prompt = conditions[2]!["systemPrompt"]!.GetValue<string>();
        var sent = service.Requests.Where(r => r.User.Contains("Part of the eye.", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, sent.Count);
        Assert.All(sent, r => Assert.Equal(prompt, r.Body["system"]!.GetValue<string>()));
        Assert.Contains("\n- Entries that have a definition or a note, with the preferred term: 'with' ", CompareTools.CompareRuns(id, cancellationToken: TestContext.Current.CancellationToken));

        // Without a shared source term, the answer tells what the run can't show.
        var source = TestFiles.Sdlxliff(_folder, "one.sdlxliff", "en-GB", "de-DE", ("The paper tray is new.", null));
        using (var tb = TtbTermbase.Open(_termbase))
        {
            var e = Entry.New();
            e.AddField("Remark", "Not a tray for food.");
            e.AddLanguage("English", "EN-GB").AddTerm("new");
            e.AddLanguage("German", "DE-DE").AddTerm("neu").AddField("Status", "preferred");
            tb.AddEntry(e, "test");
        }
        answer = TranslateTools.RunTranslations(source, _termbase, "anthropic", "test-model", conditions: ["with", "definitions"]);
        await TranslationJobs.Wait(TranslationJobs.Find(answer.Split(' ')[2].TrimEnd(':'))!);
        Assert.Contains("Definitions and notes: 1 of the 2 entries in the text has one (0 a definition, 1 a note), in 1 of the 2 places", answer);
        Assert.Contains("  No entry in the text shares its source term with another one, so the run can't show whether definitions help the model to choose between entries.", answer);
    }

    [Fact]
    public async Task Six_entries_with_a_forbidden_term_are_enough_for_the_test_by_entry()
    {
        DocumentTools.ReportFolder = _folder;
        TranslateTools.Handler = new StandIn();
        TranslateTools.KeySource = _ => Key;
        var termbase = Path.Combine(_folder, "Six.ttb");
        File.Copy(_termbase, termbase);
        string[] parts = ["lid", "fuse", "button", "lever", "cover"];
        using (var tb = TtbTermbase.Open(termbase))
            foreach (var part in parts) Add(tb, part, ($"Teil {part}", "preferred"), ($"Ding {part}", "deprecated"));
        // With the printer that is six, and the paper tray has none.
        var source = TestFiles.Sdlxliff(_folder, "six.sdlxliff", "en-GB", "de-DE", ("The printer and the paper tray.", null), ("The lid, the fuse, the button, the lever and the cover of the printer.", null));
        var answer = TranslateTools.RunTranslations(source, termbase, "anthropic", "test-model", conditions: ["with", "noforbidden"]);
        await TranslationJobs.Wait(TranslationJobs.Find(answer.Split(' ')[2].TrimEnd(':'))!);
        Assert.Matches(@"Forbidden terms: 6 of the 7 entries in the text have one, in 7 of the 8 places \(a segment with an entry\)\.  'noforbidden' isn't sent them\.\r?\n", answer);
    }

    [Fact]
    public async Task A_termbase_above_the_limit_is_sent_only_when_it_is_raised()
    {
        var service = new StandIn();
        DocumentTools.ReportFolder = _folder;
        TranslateTools.Handler = service;
        TranslateTools.KeySource = _ => Key;
        string Run(int? limit) => TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model", batchSize: 2, runs: 2, conditions: ["with", "whole"], maxEntries: limit);

        Assert.Contains("The condition 'whole' would send 3 entries with each of its 6 requests, and the limit is 2,", Assert.Throws<McpException>(() => Run(2)).Message);
        Assert.Contains("(maxEntries) must be at least 1", Assert.Throws<McpException>(() => Run(0)).Message);
        Assert.Empty(service.Requests);
        Assert.False(Directory.Exists(TranslateTools.RunsFolder));
        foreach (var limit in new int?[] { 3, null })
        {
            var answer = Run(limit);
            Assert.Contains("Whole termbase: 3 entries", answer);
            await TranslationJobs.Wait(TranslationJobs.Find(answer.Split(' ')[2].TrimEnd(':'))!);
        }
    }

    [Fact]
    public async Task A_condition_that_fails_leaves_the_others_to_compare()
    {
        Condition.Added = [PrinterOnly];
        // The third fails in every run.
        var service = new StandIn { Fail = (_, seen) => seen.Body["system"]!.GetValue<string>().Contains(PrinterOnly.Paragraph!, StringComparison.Ordinal) ? HttpStatusCode.InternalServerError : null };
        var (_, id) = await Started(service, 2, "without", "with", "printer-only");
        Assert.Contains("- run1-printer-only.tmx: 0 translated, 5 failed", TranslateTools.TranslationStatus(id));

        var r = RunsCheck.Run(TranslateTools.FolderOf(id), cancel: TestContext.Current.CancellationToken);
        Assert.Equal(("without", "with", 2, 1), r.Comparisons.Select(c => (c.Baseline, c.Condition, c.Runs.Count, c.ByEntry.Comparisons)).Single());
        Assert.Contains("'printer-only' against 'with': run 1 is left out: no segment was translated in run1-printer-only.tmx.", r.Warnings);
        Assert.Contains("'printer-only' against 'with': not compared, as no run has both files translated.", r.Warnings);
    }

    [Fact]
    public async Task The_condition_without_the_termbase_alone_is_for_the_planner()
    {
        var service = new StandIn();
        var (answer, id) = await Started(service, 2, "without");
        Assert.Contains("Runs: 2, each in one condition (without): 10 segment translations in about 6 requests.", answer);
        Assert.Contains("Then give its files to plan_experiment", answer);
        Assert.DoesNotContain(service.Requests, r => r.Body["system"]!.GetValue<string>().Contains("termbase", StringComparison.Ordinal));

        var folder = TranslateTools.FolderOf(id);
        Assert.Equal(["run1-without.tmx", "run2-without.tmx"], Directory.GetFiles(folder, "*.tmx").Select(Path.GetFileName).Order());
        foreach (var call in new Action[]
        {
            () => CompareTools.CompareRuns(id, cancellationToken: TestContext.Current.CancellationToken),
            () => ScoreTools.ScoreTranslations(_source, run: id, cancellationToken: TestContext.Current.CancellationToken),
        })
            Assert.Contains("has one condition only (without), so there is nothing to compare.  Its files are for plan_experiment.", Assert.Throws<McpException>(call).Message);
        // Two translations of three entries, none of which has the preferred term.
        var plan = PlanTools.PlanExperiment(_source, _termbase, Directory.GetFiles(folder, "*.tmx"), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("- Entries right everywhere: 0; with room to improve: 3.", plan);
    }

    [Fact]
    public void Conditions_that_cannot_be_run_are_refused_before_anything_is_sent()
    {
        var service = new StandIn();
        DocumentTools.ReportFolder = _folder;
        TranslateTools.Handler = service;
        TranslateTools.KeySource = _ => Key;
        string Refused(params string[] conditions) => Assert.Throws<McpException>(() =>
            TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model", conditions: conditions)).Message;

        Assert.Contains("There is no condition 'other'.  The conditions are: without, with, unrelated, whole, wrong10, wrong25, wrong50, noforbidden, definitions, inflected, repair, cleaned.", Refused("without", "other"));
        Assert.Contains("The condition 'with' is named twice", Refused("with", "without", "WITH"));
        Assert.Empty(service.Requests);
        Assert.False(Directory.Exists(TranslateTools.RunsFolder));
        // None named are the two there have always been.
        foreach (var none in new IReadOnlyList<string>?[] { null, [], [" "] })
            Assert.Equal(["without", "with"], Condition.Named(none).Select(c => c.Name));
    }

    [Fact]
    public async Task Anthropic_requests_have_its_shape_and_no_sampling_settings()
    {
        var service = new StandIn();
        await Execute(Prepare(Settings()), service, RunFolder());

        var request = service.Requests[0];
        Assert.Equal("https://api.anthropic.com/v1/messages", request.Uri);
        Assert.Equal(Key, request.Headers["x-api-key"]);
        Assert.Equal("2026-10-21", request.Headers["anthropic-version"]);
        Assert.False(request.Headers.ContainsKey("Authorization"));
        Assert.Equal("test-model", request.Body["model"]!.GetValue<string>());
        Assert.Equal(AnthropicClient.MaxTokens, request.Body["max_tokens"]!.GetValue<int>());
        Assert.Null(request.Body["temperature"]);
        Assert.Null(request.Body["seed"]);
        Assert.Contains("from English (EN-GB) into German (DE-DE)", request.Body["system"]!.GetValue<string>());
    }

    [Fact]
    public async Task OpenAi_requests_send_the_temperature_and_seed_only_when_given()
    {
        var service = new StandIn();
        await Execute(Prepare(Settings(Provider.OpenAi, temperature: 0.3, seed: 7, keyVariable: "OPENAI_API_KEY")), service, RunFolder());
        var given = service.Requests[0];
        Assert.Equal("https://api.openai.com/v1/chat/completions", given.Uri);
        Assert.Equal($"Bearer {Key}", given.Headers["Authorization"]);
        Assert.Equal(0.3, given.Body["temperature"]!.GetValue<double>());
        Assert.Equal(7, given.Body["seed"]!.GetValue<int>());
        Assert.Equal("system", given.Body["messages"]![0]!["role"]!.GetValue<string>());

        service = new StandIn();
        await Execute(Prepare(Settings(Provider.OpenAi, keyVariable: "OPENAI_API_KEY")), service, RunFolder());
        Assert.Null(service.Requests[0].Body["temperature"]);
        Assert.Null(service.Requests[0].Body["seed"]);
    }

    [Fact]
    public async Task A_compatible_service_without_a_key_variable_is_sent_no_key()
    {
        var service = new StandIn();
        var run = Prepare(Settings(Provider.OpenAiCompatible, keyVariable: null, address: "http://localhost:11434/v1"));
        Assert.Null(run.Key);
        await Execute(run, service, RunFolder());
        Assert.Equal("http://localhost:11434/v1/chat/completions", service.Requests[0].Uri);
        Assert.False(service.Requests[0].Headers.ContainsKey("Authorization"));
        Assert.Throws<CheckException>(() => TranslationRun.Address(Provider.OpenAiCompatible, null));
    }

    [Fact]
    public async Task Only_the_condition_with_the_termbase_has_terms_and_only_those_found_in_each_segment()
    {
        var service = new StandIn();
        await Execute(Prepare(Settings()), service, RunFolder());

        var without = service.Requests.Single(r => !r.Body["system"]!.GetValue<string>().Contains("termbase"));
        var with = service.Requests.Single(r => r.Body["system"]!.GetValue<string>().Contains("termbase"));
        Assert.DoesNotContain("\"terms\"", without.User);

        var segments = JsonNode.Parse(with.User)!["segments"]!.AsArray();
        Assert.Null(segments[2]!["terms"]); // Close the lid.
        Assert.Null(segments[4]!["terms"]);
        var printer = segments[0]!["terms"]!.AsArray().Single()!;
        Assert.Equal("printer", printer["source"]!.GetValue<string>());
        Assert.Equal("Drucker", printer["preferred"]![0]!.GetValue<string>());
        Assert.Equal("Printer", printer["doNotUse"]![0]!.GetValue<string>());
        var cable = segments[1]!["terms"]!.AsArray().Single()!;
        Assert.Equal("Stromkabel", cable["admitted"]![0]!.GetValue<string>());
        Assert.Null(cable["doNotUse"]);
    }

    [Fact]
    public async Task A_reply_missing_a_segment_is_retried_then_sent_segment_by_segment()
    {
        // Batches of more than one segment always lose their last; single segments are answered.
        var service = new StandIn { Drop = batch => batch.Count > 1 ? batch[^1] : null };
        var record = await Execute(Prepare(Settings(batch: 5)), service, RunFolder());

        var file = record.Files[0];
        Assert.Equal(5, file.Translated);
        Assert.Empty(file.Failures);
        Assert.Equal(2 + 5, file.Requests); // the batch twice, then each segment
    }

    [Fact]
    public async Task A_segment_that_keeps_failing_is_untranslated_and_listed()
    {
        var service = new StandIn { Drop = batch => batch.FirstOrDefault(s => s == "Close the lid.") };
        var folder = RunFolder();
        var record = await Execute(Prepare(Settings(batch: 5)), service, folder);

        var file = record.Files[0];
        Assert.Equal(4, file.Translated);
        var failure = Assert.Single(file.Failures);
        Assert.Equal("Close the lid.", failure.Source);
        Assert.Equal(3, failure.Segment);
        Assert.Equal(2 + 5 + 1, file.Requests); // the batch twice, each segment, the failing one again

        var read = TmxReader.Read(Path.Combine(folder, file.File), "en-GB", "de-DE").ToList();
        Assert.Equal(5, read.Count);
        Assert.Null(read.Single(s => s.Source == "Close the lid.").Target);
    }

    [Fact]
    public async Task Server_errors_are_retried_and_a_batch_that_keeps_failing_is_left_untranslated()
    {
        var once = new StandIn { Fail = (n, _) => n == 1 ? HttpStatusCode.TooManyRequests : null };
        var record = await Execute(Prepare(Settings()), once, RunFolder());
        Assert.Equal(5, record.Files[0].Translated);

        var always = new StandIn { Fail = (_, _) => HttpStatusCode.InternalServerError };
        record = await Execute(Prepare(Settings()), always, RunFolder());
        Assert.Equal("done", record.State);
        Assert.All(record.Files, f => Assert.Equal(5, f.Failed));
        Assert.Equal(ModelClient.Attempts * 2, always.Requests.Count);
    }

    [Fact]
    public async Task A_refused_key_stops_the_run_and_says_so()
    {
        var service = new StandIn { Fail = (_, _) => HttpStatusCode.Unauthorized };
        var record = await Execute(Prepare(Settings()), service, RunFolder());
        Assert.Equal("failed", record.State);
        Assert.Contains("refused the key", record.Error);
        Assert.Contains("invalid x-api-key", record.Error);
        Assert.Single(service.Requests);
    }

    [Fact]
    public void Settings_that_cannot_work_are_refused_up_front()
    {
        var missing = Assert.Throws<CheckException>(() => TranslationRun.Prepare(_source, _termbase, null, null, Settings(), _ => null, TestContext.Current.CancellationToken));
        Assert.Contains("ANTHROPIC_API_KEY", missing.Message);
        Assert.Throws<CheckException>(() => Prepare(Settings(temperature: 0.5)));
        Assert.Throws<CheckException>(() => Prepare(Settings(seed: 1)));
        Assert.Throws<CheckException>(() => Prepare(Settings() with { Model = " " }));
        Assert.Throws<CheckException>(() => Prepare(Settings(runs: 0)));
        Assert.Throws<CheckException>(() => Prepare(Settings(batch: 51)));
    }

    [Fact]
    public async Task The_record_has_the_models_returned_the_prompts_and_the_hashes_and_no_file_has_the_key()
    {
        var service = new StandIn { Model = "test-model-2026" };
        var folder = RunFolder();
        await Execute(Prepare(Settings()), service, folder);

        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, TranslationRun.RecordName)))!;
        Assert.Equal("done", json["state"]!.GetValue<string>());
        Assert.Equal(1, json["files"]![0]!["modelsReturned"]!["test-model-2026"]!.GetValue<int>());
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(_source))).ToLowerInvariant(),
            json["sourceSha256"]!.GetValue<string>());
        Assert.Equal(64, json["termbaseSha256"]!.GetValue<string>().Length);
        Assert.Equal(["without", "with"], json["conditions"]!.AsArray().Select(c => c!["name"]!.GetValue<string>()));
        Assert.DoesNotContain("termbase", json["conditions"]![0]!["systemPrompt"]!.GetValue<string>());
        Assert.Contains("termbase", json["conditions"]![1]!["systemPrompt"]!.GetValue<string>());
        Assert.Equal("ANTHROPIC_API_KEY", json["keyVariable"]!.GetValue<string>());
        foreach (var file in Directory.GetFiles(folder))
            Assert.DoesNotContain(Key, File.ReadAllText(file));
    }

    [Fact]
    public async Task The_tools_start_a_run_in_the_background_and_report_it()
    {
        DocumentTools.ReportFolder = _folder;
        TranslateTools.Handler = new StandIn();
        TranslateTools.Delay = NoWait;
        TranslateTools.KeySource = _ => Key;

        var started = TranslateTools.RunTranslations(_source, _termbase, "anthropic", "test-model");
        Assert.Contains("Runs: 1, each without and with the termbase: 10 segment translations in about 2 requests.", started);
        var id = started.Split(' ')[2].TrimEnd(':');
        var job = TranslationJobs.Find(id)!;
        await TranslationJobs.Wait(job);

        var status = TranslateTools.TranslationStatus(id);
        Assert.Contains("done", status);
        Assert.Contains("Segments done: 10 of 10", status);
        Assert.Contains("run1-without.tmx: 5 translated, 0 failed", status);
        Assert.True(File.Exists(Path.Combine(TranslateTools.RunsFolder, id, "run1-with.tmx")));
        Assert.Contains(id, TranslateTools.TranslationStatus());

        Assert.Throws<McpException>(() => TranslateTools.RunTranslations(_source, _termbase, "elsewhere", "test-model"));
        Assert.Throws<McpException>(() => TranslateTools.TranslationStatus("no-such-run"));
    }

    /// <summary>
    /// A stand-in for the services: answers Anthropic's and OpenAI's requests in their shapes, with each segment
    /// "translated" by marking it and using the first preferred term it was given (otherwise the deprecated one,
    /// as a model unaware of the termbase might).  It records every request.
    /// </summary>
    private sealed class StandIn : HttpMessageHandler
    {
        public sealed record Seen(string Uri, Dictionary<string, string> Headers, JsonNode Body, string User);

        public List<Seen> Requests { get; } = [];
        public string Model { get; init; } = "test-model";
        /// <summary>The segment source to leave out of a reply to a batch of these sources, or null.</summary>
        public Func<IReadOnlyList<string>, string?>? Drop { get; init; }
        /// <summary>The status to fail request n (from 1) with, or null to answer.</summary>
        public Func<int, Seen, HttpStatusCode?>? Fail { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            var anthropic = request.RequestUri!.AbsolutePath.EndsWith("/v1/messages", StringComparison.Ordinal);
            var user = anthropic ? body["messages"]![0]!["content"]!.GetValue<string>() : body["messages"]![1]!["content"]!.GetValue<string>();
            var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value));
            var seen = new Seen(request.RequestUri.ToString(), headers, body, user);
            Requests.Add(seen);
            if (Fail?.Invoke(Requests.Count, seen) is { } status)
                return new HttpResponseMessage(status)
                {
                    Content = new StringContent("""{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""", Encoding.UTF8, "application/json"),
                };

            var message = JsonNode.Parse(user)!;
            var segments = message["segments"]!.AsArray();
            var dropped = Drop?.Invoke(segments.Select(s => s!["text"]!.GetValue<string>()).ToList());
            var reply = new JsonObject();
            foreach (var s in segments)
            {
                var text = s!["text"]!.GetValue<string>();
                if (text == dropped) continue;
                var translated = "DE " + text;
                var terms = s["terms"] ?? message["terms"]; // Its own, or those for all the segments.
                foreach (var t in terms?.AsArray() ?? [])
                    translated = translated.Replace(t!["source"]!.GetValue<string>(), t["preferred"]![0]!.GetValue<string>(), StringComparison.Ordinal);
                if (terms is null) translated = translated.Replace("printer", "Printer", StringComparison.Ordinal);
                reply[s["id"]!.GetValue<string>()] = translated;
            }
            var text1 = "```json\n" + reply.ToJsonString() + "\n```";
            var answer = anthropic
                ? new JsonObject
                {
                    ["model"] = Model,
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "thinking", ["thinking"] = "" }, new JsonObject { ["type"] = "text", ["text"] = text1 }),
                    ["stop_reason"] = "end_turn",
                    ["usage"] = new JsonObject { ["input_tokens"] = 100, ["output_tokens"] = 50 },
                }
                : new JsonObject
                {
                    ["model"] = Model,
                    ["system_fingerprint"] = "fp_test",
                    ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text1 }, ["finish_reason"] = "stop" }),
                    ["usage"] = new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 50 },
                };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }
}
